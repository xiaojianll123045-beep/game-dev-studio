using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    // A forecast for a first-party publisher selling boxed/downloadable licenses, not a preload
    // commitment. The existing OS market is the only writer of installs and license receipts.
    private RivalNativeOsReturn? QuoteRivalFirstOsRetail(AIStudio studio, OsProjectProposal proposal, int firstSaleMonth,
        Action<int, long, RegionalMarketOrder> observeOrder = null)
    {
        if (studio is not { IsOperating: true } || proposal?.TargetHardware is not { Valid: true, RequiresCertifiedDriver: false } target ||
            proposal.HistoricalId != null || proposal.CompatibilityTargetId != null || proposal.AdditionalTargets is not { Length: 0 } ||
            proposal.License is not { Policy: OsLicensePolicy.Retail, UnitFee: > 0 } license ||
            !double.IsFinite(license.UnitFee) || license.UnitFee > FixF12OsRules.Balance.MaximumFee || firstSaleMonth <= GameMonth ||
            FindRivalFirm(studio.Name) is not { AcquiredPlayerHardware: false, Manufacturing: { } factory } firm || !PopulationDeviceMaker(firm) ||
            factory.Models.Find(p => p.Id == firm.ModelQuarter + 1 && RivalRegionalModel(firm, p) == target.Id) is not
                { Retired: false, Runout: false, ShippedUnits: > 0, Blueprint: { FirmwareLock: false } board } model ||
            !firm.ShippedModels.TryGetValue(model.Id - 1, out var receipt) || receipt.TotalShipped <= 0 ||
            OsTargetFromBlueprint(target.Id, board) != target || string.IsNullOrWhiteSpace(target.CpuFamily) ||
            (proposal.Design is { } design ? !design.SupportsHardware(target) :
                FixF12OsRules.HardwareShortfall(proposal.Architecture, proposal.GraphicalInterface, target) != 0)) return null;

        string publisher = CompetitorAI.IndustryStudioId(studio);
        string maker = RivalTechCompany(studio.Name);
        string channelOwner = B04SoftwareChannelOwner(studio);
        string home = StudioOfficeRegion(studio) ?? HomeRegion;
        if (channelOwner == null || OsProjects.Products.Any(os => os.CompanyId == publisher) ||
            !(proposal.Design == null ? OsProjects.TryQuoteRelease(publisher, proposal, CalendarYearAt(GameMonth), out var project) :
                TryQuoteOsProject(publisher, proposal, out project))) return null;

        var form = MarketForm(board.Form);
        var balance = FixF12OsRules.Balance;
        int months = balance.RivalFundingMonths;
        if (months <= 0 || firstSaleMonth > int.MaxValue - months) return null;
        var forecastProduct = new PressureProduct(publisher, PressureProductKind.System, proposal.Id, OpenSource: false);
        var hardware = target.Id;
        var eligible = HardwareDevelopment.HardwareSystemSales.Where(row => row.HardwareOwner == maker && row.HardwareId == hardware &&
            row.Form == board.Form && row.B06Workstation != true && row.Units > 0 && row.Month >= 0 && row.Month <= GameMonth &&
            row.EnterpriseAgreementId == null && row.InstallAt(GameMonth).SystemId == null);
        // The manufacturer knows its own regional shipment cohorts. Current unknowns are not future orders.
        // Ignore workstation/embedded pools: their production demand rules have no consumer retail share.
        if (board.Workstation || form is MarketDeviceForm.BaseStation or MarketDeviceForm.Arcade or MarketDeviceForm.Peripheral) return null;
        var catalog = new EcosystemCatalog(this, GameMonth, weightByUsers: false);
        var quality = proposal.Design != null ? OsProjectRules.DesignDeviceQuality(proposal.Design, project.Quality, target) :
            FixF12OsRules.DeviceQuality(project.Quality, proposal.Architecture, proposal.GraphicalInterface, target);
        double rating = RetailRating(quality);
        decimal grossLessChannel = 0, distributionReserve = 0;
        foreach (var area in eligible.GroupBy(row => row.Region).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            string region = area.Key;
            if (!RegionalMarket.Regions.Contains(region) || !Empire.Markets.ContainsKey(region) ||
                !MarketChannelOpen(channelOwner, MarketChannelKind.Software, region, GameMonth, home)) continue;
            var market = new PressureMarketKey(region, form.ToString(), "system");
            string buyer = PressureRecipient(publisher, PressureProductKind.System);
            var rights = B09LicenseEffects(forecastProduct, buyer, GameMonth, market, hardware);
            if (!rights.MandatoryAccess && F24ExclusiveAlternative(forecastProduct, buyer, market, GameMonth, hardware)) continue;
            double price = license.UnitFee * (1 + rights.ExtraRoyaltyPoints / 100d);
            if (!(price > 0) || !double.IsFinite(price) || price > balance.MaximumFee) continue;
            int year = CalendarYearAt(GameMonth);
            double interfaceQuality = Pressure.GetEffects(forecastProduct, buyer, GameMonth, market).InterfaceMultiplier;
            double growth = Pressure.InstallationGrowth(forecastProduct, GameMonth, year);
            double reputation = Pressure.AdjustReputation(publisher, GameMonth, 100);
            var offer = new RegionalMarketOffer(proposal.Id, Math.Max(.01, interfaceQuality * quality.Performance / 50), price,
                balance.OsFairPrice, 0, rating, reputation, reputation, 0) { Reach = growth };
            var competitors = RivalVisibleRetailOsOffers(publisher, market, board, hardware, catalog).ToArray();
            var shelves = Enumerable.Range(0, months).Select(age => competitors.Append(offer with { AgeMonths = age }).ToArray()).ToArray();
            decimal regionBenefit = 0;
            foreach (var cohort in area.Select((row, index) => (Row: row, Index: index, Key: BareOsStock(row, firstSaleMonth)))
                .GroupBy(entry => (entry.Key, Distinct: entry.Key.HasValue ? -1 : entry.Index)))
            {
                int shipmentMonth = cohort.First().Row.Month;
                long unconverted = cohort.Sum(entry => entry.Row.Units);
                for (int month = firstSaleMonth; month < firstSaleMonth + months && unconverted >= 1; month++)
                {
                    double retained = MarketDeviceLife.Retention(form, 0, month - shipmentMonth);
                    // Existing-device demand, never the new-shipments bucket. No future competitor
                    // launches, upgrades, contracts, build credits, or device sales are assumed.
                    long demand = OsPersonalStockDemand(unconverted, unconverted, retained, balance.PersonalShare);
                    if (demand <= 0) break;
                    var orders = RegionalMarket.Settle(region, CalendarYearAt(month), month, MarketBuyer.SoftwarePersonal, demand, shelves[month - firstSaleMonth]).Orders;
                    if (!orders.TryGetValue(proposal.Id, out var order)) continue;
                    observeOrder?.Invoke(month, demand, order);
                    double sold = Math.Min(demand, Math.Floor(order.PaidUnits));
                    // Model uncertainty: release delays, future competitor adoption and early support headwinds.
                    // Haircut value only; deplete the full modeled cohort so a purchaser cannot be sold twice.
                    unconverted -= Math.Min(unconverted, (long)Math.Ceiling(orders.Values.Sum(row => row.Units)));
                    regionBenefit += (decimal)sold * (decimal)order.Price * .5m;
                }
            }
            // No speculative foreign entry. Reserve one support horizon of current route rent and
            // reduce economic return by the same expense; home retail has no external route charge.
            decimal routeCost = region == home ? 0 : MarketChannelState.Quote(MarketChannelKind.Software, 1).Monthly * months;
            if (regionBenefit <= routeCost) continue;
            grossLessChannel += regionBenefit - routeCost;
            distributionReserve += routeCost;
        }
        // AI's common Native OS funding gate also covers development, Systems payroll/insurance,
        // hiring and maintenance. These are not receipts, shipments, or collateral.
        return grossLessChannel > 0 ? new(grossLessChannel, distributionReserve) : null;
    }

    private static double RetailRating(OsQuality q) => (q.Stability + q.Performance + q.Usability + q.Compatibility + q.Security) / 5;

    private IEnumerable<RegionalMarketOffer> RivalVisibleRetailOsOffers(string viewer, PressureMarketKey market,
        IndustryHardwareBlueprint board, string hardware, EcosystemCatalog catalog)
    {
        // Released consumer listings only. No rival payroll, projects, cash, or private demand.
        var studios = RivalResearchStudios();
        var form = MarketForm(board.Form);
        foreach (var product in OsProjects.Products)
        foreach (var version in product.Versions.Where(v => v.ReleasedMonth <= GameMonth && v.OnSale))
        {
            if (product.CompanyId != viewer && product.CompanyId != ProductResearchCompany &&
                (!studios.TryGetValue(product.CompanyId, out var owner) || !owner.IsOperating)) continue;
            string target = OsHardwareTargetId(product, version.Major, hardware);
            var quality = product.QualityOnHardware(target, version.Major, GameMonth);
            if (quality == null) continue;
            // Same shelf and placement deduplication as the bare-device consumer settlement.
            bool openSource = product.OfferFor(version).OpenSource;
            var channel = openSource ? OsDistributionChannel.OpenSource : OsDistributionChannel.Retail;
            if (!MarketOsChannelOpen(product, studios, channel, market.RegionId) ||
                QuoteOsChannel(product, version.Major, target, product.CompanyId, channel, market, GameMonth, board) is not { } quote) continue;
            var facts = B06OsPressureProduct(product, version);
            string distributor = PressureRecipient(product.CompanyId, PressureProductKind.System);
            var effects = Pressure.GetEffects(facts, distributor, GameMonth, market);
            double growth = Pressure.InstallationGrowth(facts, GameMonth, CalendarYearAt(GameMonth));
            double reputation = Pressure.AdjustReputation(product.CompanyId, GameMonth, product.Reputation);
            yield return new RegionalMarketOffer(FormattableString.Invariant($"{product.Id}/{version.Major}"),
                Math.Max(.01, effects.InterfaceMultiplier * quality.Performance / 50), quote.UnitFee, FixF12OsRules.Balance.OsFairPrice,
                catalog.Value(product.Id, version.Major, target, form, market.RegionId), RetailRating(quality), reputation, reputation,
                GameMonth - version.ReleasedMonth) { Reach = growth };
        }
    }
}
