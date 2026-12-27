using System;
using System.Collections.Generic;
using System.Linq;

public sealed record DmFirmVentureProject(int Buyer, string Project, int Started, EmpireKind Industry);
public sealed record DmFirmVentureEvidence(int ObservedMonth, DmFirmVentureProject Project = null, long Cents = 0);

public partial class GameManager
{
    private sealed record VentureProjectDemand(DmFirmVentureProject Key, string Region, string BuyerEconomy, long Price);

    private VentureProjectDemand ReadVentureProject(EcoProductJob job, AIStudio buyer, long price)
    {
        if (job is not { Signed: false, Delivered: false } || price <= 0 || !F17BuyerCanFund(buyer, price) ||
            EcoProductTarget(job) == null) return null;
        var company = PopulationCompany(buyer.Name);
        string region = company?.RegisteredOffice?.Region;
        if (company is not { Id: > 0 } || !EconomicRegionCatalog.IsActive(region)) return null;
        var registration = DynamicMarket.Enterprise?.Units.RegisteredCountries.GetValueOrDefault(company.Id);
        string economy = registration?.Region == region ? registration.Economy : null;
        return new(new(company.Id, job.Project, job.Started, job.Kind), region, economy, price);
    }

    private static bool VentureRegistrationValid(string region, string economy, DateOnly on) =>
        economy == null || EconomicRegionCatalog.CanonicalEconomy(economy) == economy &&
        EconomicRegionCatalog.ForEconomy(economy) == region &&
        WorldAnnualRegistration.Loaded?.TryGetEvidence(region, economy, on, out _) == true &&
        EconomyTrade.Policy(economy, on.Year).Startup > 0;

    private static double VentureProjectAccess(string domicile, VentureProjectDemand demand, int year)
    {
        if (domicile == null || demand.BuyerEconomy == null) return 1; // Existing regional procurement route.
        var route = EconomyTrade.Route(domicile, demand.BuyerEconomy, year, demand.Key.Industry == EmpireKind.OS ? "os" : "software");
        return route.Blocked ? 0 : route.Access;
    }

    private static bool TryChooseVentureDomicile(VentureProjectDemand demand, MonthlyGameTeam team, DateOnly signedOn, out string domicile)
    {
        // The office quote serves this region. Only a founder with an explicit location in that
        // region can specialize it to a country. Buyer domicile informs access, never eligibility.
        var sites = team.Founders.Where(person => person.Region != null && !EconomicRegionCatalog.IsActive(person.Region))
            .Select(person => EconomicRegionCatalog.CanonicalEconomy(person.Region))
            .Where(economy => economy != null && VentureRegistrationValid(demand.Region, economy, signedOn))
            .Distinct(StringComparer.Ordinal).ToArray();
        domicile = sites.Select(economy => (Economy: economy, Access: VentureProjectAccess(economy, demand, signedOn.Year)))
            .Where(site => site.Access > 0).OrderByDescending(site => site.Access * demand.Price / team.Cash *
                EconomyTrade.Policy(site.Economy, signedOn.Year).Startup)
            .ThenBy(site => site.Economy, StringComparer.Ordinal).Select(site => site.Economy).FirstOrDefault();
        return sites.Length == 0 || domicile != null;
    }

    private IEnumerable<VentureProjectDemand> ReadVentureProjects(int observed)
    {
        // Use a live, unfilled procurement offer with a real payer. Multiple listings for the
        // same underlying work and renewals of its offer have the same venture claim key.
        var offers = OutsourceTaskPool.Where(task => !task.Accepted && task.F17Work < 0 &&
                task.F17OfferMonth >= observed && task.F17OfferMonth <= GameMonth &&
                double.IsFinite(task.Reward) && task.Reward > 0 && task.Reward < long.MaxValue)
            .GroupBy(task => task.F17Work).ToDictionary(group => group.Key, group => (long)Math.Floor(group.Min(task => task.Reward)));
        foreach (var (work, job) in Industry.EcoProductJobs.OrderBy(pair => pair.Key))
        {
            if (!offers.TryGetValue(work, out long price) || job.Signed || job.Delivered ||
                !F17IndependentCompany(job.Buyer) || RivalStudio(job.Buyer) is not { IsOperating: true } buyer ||
                CompetitorAI.IndustryStudioId(buyer) != job.CompanyId) continue;
            // A posted offer with an executable supplier is not an unmet supply gap.
            int months = EcoProductTerms(job.Kind).Months;
            if (EcoProductBid(job, buyer) is { } bid && bid.Fee <= price &&
                EcoVendorAccepts(RivalStudio(bid.F17Vendor), bid.F17Escrow, months)) continue;
            if (ReadVentureProject(job, buyer, price) is { } demand) yield return demand;
        }
    }

    private Dictionary<string, long> VentureGameShortages(int observed)
    {
        var gaps = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var title in _competitor.Studios.SelectMany(studio => studio.Releases))
        {
            if (title.MarketSales is not { FreeToPlay: false, Account.Receipts: { Count: > 0 } receipts } ||
                receipts[^1].Month != observed || receipts[^1].Trade?.Lines is not { } lines) continue;
            foreach (var row in lines)
            {
                if (row is not { Route: GameTradeRoute.DirectPhysical, Paid: > 0, Stockout: > 0, Preorders: 0, ImportSource: null } ||
                    row.ConsumerPaymentShortfall > 0 || !EconomicRegionCatalog.IsActive(row.Region) ||
                    !TryVentureTicketCents(row.Price, out long ticket)) continue;
                var wallet = ClosedConsumerDemand(row.Region, observed)?.Parts[(int)HouseholdUse.Games];
                if (wallet == null) continue;
                long remaining = Math.Max(0L, wallet.BudgetCents - wallet.GrossCents + wallet.ImmediateRefundCents);
                long funded = Math.Min(row.Stockout, remaining / ticket) * ticket;
                // Without a unique buyer key across titles, use the largest single evidence line.
                gaps[row.Region] = Math.Max(gaps.GetValueOrDefault(row.Region), funded);
            }
        }
        return gaps;
    }

    private static bool TryVentureTicketCents(double price, out long cents)
    {
        // Match direct checkout: evidence needs a positive, exactly representable minor-unit price.
        cents = 0;
        if (!double.IsFinite(price) || price <= 0 || price > int.MaxValue) return false;
        decimal exact = (decimal)price * 100;
        if (exact != decimal.Truncate(exact)) return false;
        cents = (long)exact;
        return cents > 0;
    }

    private bool HardwareVentureGapFits(HardwareEntryAnalysis analysis, int observed,
        Dictionary<(string Region, IndustryDevice Device), long> reservations)
    {
        int form = DistributionForm(analysis.Device);
        foreach (var claim in analysis.Claims)
        {
            if (!Empire.Markets.TryGetValue(claim.Region, out var market) || market.Books.LastOrDefault()?.Month != observed)
                return false;
            long fresh = Math.Max(0L, (long)market.StockoutBuyers[form] - market.RetryingBuyers[form]);
            if (claim.Units > fresh - reservations.GetValueOrDefault((claim.Region, analysis.Device))) return false;
        }
        return true;
    }

    private sealed class VentureEvidenceReservations(GameManager game)
    {
        private readonly Dictionary<(string Region, IndustryDevice Device), long> _hardware = new();
        private readonly Dictionary<string, long> _gameCents = new(StringComparer.Ordinal);
        private readonly HashSet<DmFirmVentureProject> _projects = new();
        private Dictionary<string, long> _gameGaps;
        private Dictionary<DmFirmVentureProject, VentureProjectDemand> _liveProjects;

        internal IEnumerable<VentureProjectDemand> Projects(int observed) =>
            (_liveProjects ??= game.ReadVentureProjects(observed).DistinctBy(row => row.Key).ToDictionary(row => row.Key)).Values;

        internal long GameGap(string region, int observed)
        {
            _gameGaps ??= game.VentureGameShortages(observed);
            return _gameGaps.GetValueOrDefault(region) - _gameCents.GetValueOrDefault(region);
        }

        internal bool Fits(CompetitorVentureOrder order, HardwareEntryAnalysis hardware = null)
        {
            if (order.Evidence is not { } evidence) return true; // Saved legacy order.
            if (hardware != null) return game.HardwareVentureGapFits(hardware, evidence.ObservedMonth, _hardware);
            if (order.Sector == VentureGames) return evidence.Cents > 0 && evidence.Cents <= GameGap(order.GameRegion, evidence.ObservedMonth);
            _ = Projects(evidence.ObservedMonth);
            return evidence.Project is { } key && !_projects.Contains(key) &&
                game.Population.ClaimedVentureProjects?.Contains(key) != true &&
                _liveProjects.TryGetValue(key, out var demand) && demand.Region == order.StartupRegion &&
                VentureProjectAccess(order.StartupEconomy, demand, game.CalendarYearAt(game.GameMonth)) > 0 &&
                game.VentureProjectBuyerCanStillPay(key.Buyer, demand.Price);
        }

        internal void Reserve(CompetitorVentureOrder order, HardwareEntryAnalysis hardware = null, bool incorporated = false)
        {
            if (order.Evidence is not { } evidence) return;
            if (hardware != null)
                foreach (var claim in hardware.Claims)
                {
                    var key = (claim.Region, hardware.Device);
                    _hardware[key] = checked(_hardware.GetValueOrDefault(key) + claim.Units);
                }
            else if (order.Sector == VentureGames)
                _gameCents[order.GameRegion] = checked(_gameCents.GetValueOrDefault(order.GameRegion) + evidence.Cents);
            else if (evidence.Project is { } project)
            {
                _projects.Add(project);
                if (incorporated) (game.Population.ClaimedVentureProjects ??= new()).Add(project);
            }
        }
    }

    private bool VentureProjectBuyerCanStillPay(int id, long price) =>
        PopulationById(id) is { InRestructuring: false } company && !CourtFrozen(id) &&
        RivalStudio(company.Name) is { IsOperating: true } buyer && F17BuyerCanFund(buyer, price);
}
