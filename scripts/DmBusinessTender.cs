using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private void DmBusinessTender(DmBusinessState state, DmBusinessBuyer buyer, SoftwareCategory category,
        DmBusinessMandate mandate, DmBusinessLicense previous, IEnumerable<DmBusinessOffer> offers,
        IReadOnlyDictionary<string, AIStudio> roster, int month)
    {
        long budget = Math.Min(mandate?.CapCents ?? long.MaxValue, DmBusinessAvailable(state, buyer));
        long goal = Math.Min(buyer.Jobs, mandate?.SeatLimit ?? buyer.Jobs);
        if (goal == 0 || budget < 100) return;
        string id = FormattableString.Invariant($"dm-business/{month}/{buyer.Id}/{category}");
        if (state.Licenses.ContainsKey(id)) return;
        string format = previous == null ? GetSoftwareFormatStandard(category) : previous.Quote.RequiredFormat;
        int year = CalendarYearAt(month);
        (DmBusinessQuote Quote, double Score, DmBusinessOffer Offer) best = default;
        foreach (var offer in offers)
        {
            var listing = offer.Listing;
            var release = listing.Release;
            if (offer.Vendor == buyer.Id || !listing.CanSell || listing.VendorSurvival <= 0 ||
                listing.OpenRegions?.Contains(buyer.Region) == false ||
                offer.Player && !IndustryServiceLifeAcceptsOrders(release.Plan.DesktopId) ||
                listing.Deal is { Deal: SoftwareDeal.Sponsored } sponsor && sponsor.Region != buyer.Region &&
                    listing.LastSalesDay - release.Plan.LaunchDay + 1 <= sponsor.Days) continue;
            foreach (var devices in buyer.Devices.GroupBy(d => d.System))
            {
                var system = devices.Key;
                long maximum = Math.Min(goal, devices.Where(d => DmBusinessDeviceCompatible(offer, d)).Sum(d => d.Seats));
                if (maximum <= 0 || !SoftwareCanRunOn(release, system) ||
                    listing.Channels?.Invoke(system, buyer.Region, MarketDeviceForm.Computer)?.Count == 0) continue;
                var plan = release.Plan.ProductLine;
                var segment = new SoftwareMarketSegment(buyer.Region, category, buyer.Kind, system,
                    SoftwareMarket.Count(release.Plan.Features), plan.PriceBand, MarketDeviceForm.Computer);
                var profile = FixF09SoftwareBusiness.Request(segment, year, month, format);
                foreach (var pricing in new[] { profile.Pricing, SoftwareContractPricing.Seats }.Distinct())
                {
                    var request = profile with { Pricing = pricing };
                    var terms = DmBusinessFit(release, request, listing.PriceTier, id, month, maximum, budget);
                    if (terms == null) continue;
                    long cents = DmBusinessPrice(terms);
                    bool incumbent = previous?.Quote is { } old && old.ProductId == release.Plan.DesktopId &&
                        old.VendorId == offer.Vendor && old.SystemId == system.SystemId && old.SystemMajor == system.MajorVersion;
                    int deployment = incumbent && previous.End == DmBusinessEnd.Expired && previous.EndMonth == month &&
                        terms.Seats <= previous.Quote.Seats ? 0 : terms.Seats > 40 ? 2 : 1;
                    if ((long)month + deployment + terms.Years * 12L > int.MaxValue) continue;
                    int support = (int)terms.MinimumSupport;
                    var quote = new DmBusinessQuote(release.Plan.DesktopId, offer.Vendor, buyer.Economy, buyer.Region,
                        system.SystemId, system.MajorVersion, category.ToString(), terms.Seats, terms.Sites, month,
                        terms.Years * 12, deployment, support, FixF09SoftwareBusiness.Rules.SupportTiers[support].Target,
                        cents, request.RequiredFormat, request.ExtensionLanguage, request.RequiresCompliance);
                    double trust = DynamicMarketMonth.Trust?.Expect(new("enterprise", buyer.Economy, quote.Category, "procurement"),
                        [new(DmTrustSubjectKind.Company, offer.Vendor), new(DmTrustSubjectKind.Work, quote.ProductId)]).DecisionMultiplier ?? 1;
                    double annualSeat = cents / (100d * terms.Seats * terms.Years);
                    double capability = Math.Clamp(release.Rating / 100d, 0, 1);
                    double score = .42 * terms.Seats / goal + .27 * capability + .16 * Math.Clamp(listing.PeerRating / 100, 0, 1) * trust +
                        .27 * Math.Clamp(1 - annualSeat / (double)request.AnnualBudget, 0, 1) + .06 * (int)release.F09Support -
                        .045 * deployment + (incumbent ? .11 : 0);
                    if (score < .50 || (best.Quote != null && (score < best.Score || score == best.Score &&
                        StringComparer.Ordinal.Compare(DmBusinessQuoteKey(quote), DmBusinessQuoteKey(best.Quote)) >= 0))) continue;
                    best = (quote, score, offer);
                }
            }
        }
        if (best.Quote is not { } selected || !DmBusinessReserve(state, buyer, selected.PriceCents, id)) return;
        var row = new DmBusinessLicense
        {
            Id = id, BuyerId = buyer.Id, PreviousId = previous?.Id, Quote = selected, SignedMonth = month,
            StartMonth = checked(month + selected.DeploymentMonths),
            EndMonth = checked(month + selected.DeploymentMonths + selected.TermMonths), EscrowCents = selected.PriceCents
        };
        state.Licenses.Add(id, row);
        DmBusinessRecord(state, row, month, DmBusinessOutcome.Funded, selected.Seats, selected.PriceCents,
            previous == null ? "new" : previous.Quote.VendorId == selected.VendorId && previous.Quote.ProductId == selected.ProductId ? "renewed" : "retendered");
        DmBusinessSample(state, row, month, "demand", true);
        if (selected.DeploymentMonths == 0) DmBusinessSettle(state, row, buyer, best.Offer, roster, month);
    }

    private SoftwareBatchTerms DmBusinessFit(SoftwareRelease release, SoftwareProcurementRequest request,
        RegionalPriceTier tier, string id, int month, long maximum, long budget)
    {
        var one = FixF09SoftwareBusiness.Terms(release, request, tier, id, 1);
        decimal perSeat = FixF09SoftwareBusiness.Bid(release, request, tier);
        if (!B05SoftwareContracts.B05AcceptsOrder(release, one) || perSeat <= 0 || perSeat > request.AnnualBudget ||
            !SoftwareBatchContracts.Qualifies(release, one, request.RequiredFormat, SoftwareCanRunOn, month)) return null;
        SoftwareBatchTerms best = null;
        long low = 1, high = maximum;
        while (low <= high)
        {
            long seats = low + (high - low) / 2;
            var candidate = FixF09SoftwareBusiness.Terms(release, request, tier, id, seats);
            decimal price = FixF09SoftwareBusiness.ContractValue(candidate);
            if (price > budget / 100m) high = seats - 1;
            else
            {
                best = candidate;
                if (seats == high) break;
                low = seats + 1;
            }
        }
        if (best == null) return null;
        decimal total = FixF09SoftwareBusiness.ContractValue(best);
        if (total > best.Seats * request.AnnualBudget * request.Years && best.Sites > 1)
        {
            // A partial last site pays for a whole site, so the largest cash-feasible quantity
            // can exceed the buyer’s per-seat cap. Retry at the previous fully utilized site band.
            best = FixF09SoftwareBusiness.Terms(release, request, tier, id, (best.Sites - 1) * best.SeatsPerSite);
            total = FixF09SoftwareBusiness.ContractValue(best);
        }
        return total >= 1m && total <= best.Seats * request.AnnualBudget * request.Years ? best : null;
    }

    private static string DmBusinessQuoteKey(DmBusinessQuote quote) =>
        FormattableString.Invariant($"{quote.ProductId}/{quote.SystemId}/{quote.SystemMajor}/{quote.Sites}");

    private static long DmBusinessPrice(SoftwareBatchTerms terms) =>
        checked((long)(decimal.Floor(FixF09SoftwareBusiness.ContractValue(terms)) * 100));

    private long DmBusinessAvailable(DmBusinessState state, DmBusinessBuyer buyer)
    {
        if (state.Institutions.TryGetValue(buyer.Id, out var budget)) return budget.BudgetCents;
        decimal maximum = long.MaxValue / 100m;
        if (buyer.Id == PlayerTechCompany)
            return _gameOver || CourtFrozen(0) || PlayerFinanceFrozen ? 0 :
                (long)decimal.Floor(Math.Max(0, _res.AvailableForBank(maximum)) * 100m);
        var studio = buyer.Studio;
        if (studio == null || !studio.IsOperating || CourtFrozen(studio.Name)) return 0;
        // TechFreeCapital first deducts outstanding R&D commitments, wages, and senior debt. Only the remaining
        // unrestricted corporate cash can be placed in a distinct procurement escrow.
        return (long)decimal.Floor(Math.Clamp(TechFreeCapital(studio), 0, maximum) * 100m);
    }

    private bool DmBusinessReserve(DmBusinessState state, DmBusinessBuyer buyer, long cents, string id)
    {
        if (DmBusinessAvailable(state, buyer) < cents) return false;
        if (state.Institutions.TryGetValue(buyer.Id, out var budget))
        {
            budget.BudgetCents -= cents;
            budget.ReservedCents = checked(budget.ReservedCents + cents);
            return true;
        }
        return DmBusinessEscrowCash(buyer.Id, buyer.Studio, -cents, id + "/reserve");
    }

    private bool DmBusinessEscrowCash(string buyer, AIStudio studio, long cents, string receipt)
    {
        if (cents == 0) return true;
        decimal amount = cents / 100m;
        if (buyer == PlayerTechCompany)
        {
            if (!_res.PostExactCorporateCash(amount, amount < 0 ? "corporate_investment" : "corporate_recovery", detail: receipt)) return false;
            // Corporate postings track the actual wallet movement. Capital subtotals classify the escrow flow.
            if (amount < 0) _res.MonthlyCapitalOutflow -= (float)amount;
            else
            {
                _res.MonthlyExpense += (float)amount; // Reclassify recovery from a cash expense offset to inflow.
                _res.MonthlyIncome += (float)amount;
                _res.MonthlyCapitalInflow += (float)amount;
            }
        }
        else
        {
            if (studio == null || amount < 0 && studio.Wallet.Available < -amount) return false;
            studio.OpenOperatingBooks(StudioPostingMonth);
            studio.PostCash((double)amount, StudioCashKind.Escrow, receipt, exact: amount);
        }
        return true;
    }
}
