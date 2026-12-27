using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record FoundrySpotRequest(string Owner, string Key, IndustryHardwareProduct Product, int Delay,
        int Priority, Func<RegionalFoundry, bool> Eligible, Action<RegionalFoundry> Settle, double B08Load, double PackageLoad,
        Func<DmFoundryEntryRequest> EntryRequest)
    {
        internal HashSet<string> B08Attempted { get; } = new(StringComparer.Ordinal);
    }

    private readonly List<FoundrySpotRequest> foundrySpotRequests = [];
    private int foundrySpotRequestMonth = -1;

    private void QueueFoundrySpot(string owner, string key, IndustryHardwareProduct product, int delay,
        int priority, Func<RegionalFoundry, bool> eligible, Action<RegionalFoundry> settle, double b08Load, double packageLoad = 1,
        Func<DmFoundryEntryRequest> entryRequest = null)
    {
        if (foundrySpotRequestMonth != GameMonth) {
            foundrySpotRequests.Clear();
            foundrySpotRequestMonth = GameMonth;
        }
        foundrySpotRequests.Add(new(owner, key, product, delay, priority, eligible, settle, b08Load, packageLoad, entryRequest));
#if DEBUG
        if (ActiveDmHardwareChannels != null && DmFoundrySpotFirm(owner) is { } firm)
            TraceAnnualFactory(firm, product.Id, "spot-queued", new { key, delay, priority, b08Load, packageLoad });
#endif
    }

    private bool FoundrySpotRelationship(FoundrySpotRequest request, RegionalFoundry supplier, HashSet<(string Owner, string Supplier)> contracts) =>
        contracts.Contains((request.Owner, supplier.Id)) ||
        request.Product.QualifiedFoundries?.TryGetValue(supplier.Id, out int ready) == true && ready <= GameMonth;

    private int FoundrySpotLead(IndustryHardwareProduct product, RegionalFoundry supplier, int delay) =>
        supplier.LeadMonths + delay + FoundryPort(product, supplier, GameMonth).Lead;

    private IOrderedEnumerable<RegionalFoundry> OrderSpotFoundries(IEnumerable<RegionalFoundry> foundries,
        IndustryBid bid, int process, int month, Func<RegionalFoundry, int> lead,
        Dictionary<(string Supplier, int Process), double> priceCache = null)
    {
        double Price(RegionalFoundry foundry)
        {
            if (priceCache == null) return SiliconOfferFactor(foundry, process, month);
            var key = (foundry.Id, process);
            if (!priceCache.TryGetValue(key, out double price))
                priceCache[key] = price = SiliconOfferFactor(foundry, process, month);
            return price;
        }
        return RankSpotFoundries(foundries, bid, lead, Price);
    }

    private static IOrderedEnumerable<RegionalFoundry> RankSpotFoundries(IEnumerable<RegionalFoundry> foundries,
        IndustryBid bid, Func<RegionalFoundry, int> lead, Func<RegionalFoundry, double> price) =>
        (bid == IndustryBid.Priority ? foundries.OrderBy(lead).ThenBy(price) : foundries.OrderBy(price).ThenBy(lead))
            .ThenBy(f => f.Id, StringComparer.Ordinal);

    private void ClearFoundrySpot()
    {
        if (foundrySpotRequestMonth != GameMonth || foundrySpotRequests.Count == 0) {
            if (HasIndustryCampaign && GameMonth > 0) HardwareDevelopment.SealFoundryInquiryPressure(GameMonth, []);
            return;
        }
        var inquiries = new Dictionary<(int Buyer, string Order), (DmFoundryEntryRequest Request, int Delay)>();
        var pending = foundrySpotRequests.ToList();
        foundrySpotRequests.Clear();
        var foundries = RegionalFoundries();
        var contracts = Engineering.FoundryCommitments.Where(c => c.Start <= GameMonth && GameMonth < c.End)
            .Select(c => (c.OwnerId ?? PlayerTechCompany, c.Foundry)).ToHashSet();
        foreach (var firm in MarketRivals.Firms) {
            if (firm.Manufacturing?.Contract is { } c && c.Start <= GameMonth && GameMonth < c.End && c.Foundry != null)
                contracts.Add((RivalTechCompany(firm.Name), c.Foundry));
        }
        if (Engineering.ContractActive(GameMonth, Engineering.ContractProcess) && LegacyPlayerContractProduct is { } product &&
            LegacyPlayerSupplier(product) is { } legacy)
            contracts.Add((PlayerTechCompany, legacy.Id));

        var capacity = new Dictionary<(string Supplier, int Process, double Load, double Packages), int>();
        var prices = new Dictionary<(string Supplier, int Process), double>();
#if DEBUG
        var balances = ActiveDmHardwareChannels != null
            ? new Dictionary<(string Supplier, int Process, double Load, double Packages), object>() : null;
        int round = 0;
#endif
        int SpotCapacity(RegionalFoundry supplier, int process, double load, double packageLoad)
        {
            var key = (supplier.Id, process, load, packageLoad);
            if (!capacity.TryGetValue(key, out int remaining))
                capacity[key] = remaining = B08RemainingSpotUnits(supplier, GameMonth, process, load, packageLoad: packageLoad
#if DEBUG
                    , observe: balances == null ? null : snapshot => balances[key] = snapshot
#endif
                    );
            return remaining;
        }

        // Re-rank against the next available offer if the preferred fab runs out.
        while (pending.Count > 0) {
#if DEBUG
            round++;
#endif
            var next = pending.Select(request => {
                var bid = request.Product.Blueprint.Bid;
                int process = B08FoundryLane(request.Product, FoundryProcess(request.Product.Blueprint));
#if DEBUG
                var observed = balances != null && DmFoundrySpotFirm(request.Owner) != null ? new DmFoundrySpotRound(process) : null;
#endif
                var offers = foundries.Where(f => {
                    if (request.B08Attempted.Contains(f.Id)) {
#if DEBUG
                        observed?.Add(f, "already_attempted", null, null);
#endif
                        return false;
                    }
                    int remaining = SpotCapacity(f, process, request.B08Load, request.PackageLoad);
                    bool eligible = remaining > 0 && (request.Eligible?.Invoke(f) ?? true);
#if DEBUG
                    observed?.Add(f, remaining <= 0 ? "no_capacity" : eligible ? "eligible" : "ineligible", remaining,
                        balances.GetValueOrDefault((f.Id, process, request.B08Load, request.PackageLoad)));
#endif
                    return eligible;
                });
                var supplier = OrderSpotFoundries(offers, bid, process, GameMonth,
                    f => FoundrySpotLead(request.Product, f, request.Delay), prices).FirstOrDefault();
                return (Request: request, Supplier: supplier
#if DEBUG
                    , Observed: observed
#endif
                    );
            }).OrderByDescending(offer => offer.Supplier != null)
                .ThenByDescending(offer => IndustryHardwareDesign.BidPremium(offer.Request.Product.Blueprint.Bid))
                .ThenByDescending(offer => offer.Supplier != null && FoundrySpotRelationship(offer.Request, offer.Supplier, contracts))
                .ThenBy(offer => offer.Supplier == null ? int.MaxValue : FoundrySpotLead(offer.Request.Product, offer.Supplier, offer.Request.Delay))
                .ThenBy(offer => RivalDraw(MarketRivals.Seed, GameMonth, "spot/" + offer.Request.Owner, int.MaxValue))
                .ThenBy(offer => offer.Request.Owner, StringComparer.Ordinal)
                .ThenByDescending(offer => offer.Request.Priority)
                .ThenBy(offer => offer.Request.Key, StringComparer.Ordinal).First();
#if DEBUG
            TraceDmFoundrySpotDecision(next.Request, next.Supplier, next.Observed, round);
#endif
            if (next.Supplier == null) pending.Remove(next.Request);
            else next.Request.B08Attempted.Add(next.Supplier.Id);
            next.Request.Settle(next.Supplier);
            if (next.Supplier == null && next.Request.EntryRequest?.Invoke() is {} entry) {
                int buyer = Industry.CompanyRegister.Find(IndustryReplay.StudioKey(entry.Firm.Name));
                if (buyer > 0) inquiries.TryAdd((buyer, entry.Order), (entry, next.Request.Delay));
            }
            capacity.Clear();
            prices.Clear();
#if DEBUG
            balances?.Clear();
#endif
        }
        SealDmFoundryInquiryPressure(foundries, inquiries);
    }

    private (int Units, double Cash) BuyFoundrySpot(IndustryHardwareProduct product, RegionalFoundry supplier, int requested,
        decimal unitPrice, int delay, HardwareEngineeringWafer wafer, AIStudio studio, string destination, string document, bool system, IndustryChipProject chip = null)
    {
        if (supplier == null || requested <= 0 || unitPrice <= 0) return default;
        int process = B08FoundryLane(product, FoundryProcess(product.Blueprint));
        double load = process == 0 ? 1 : B08FoundryLoad(wafer);
        int supply = B08RemainingSpotUnits(supplier, GameMonth, process, load, packageLoad: 1 + SiliconCutRatio(product, wafer));
        unitPrice = SiliconSpotPrice(product, supplier, unitPrice);
        var batch = BuyRegionalFoundry(product, GameMonth, supplier, Math.Min(requested, supply), unitPrice, 0,
            supplier.LeadMonths + delay, wafer, studio, destination, document, system, chip,
            F21SpotForeignUnit(supplier.Region, destination, unitPrice, GameMonth), spot: true);
        if (batch.Units > 0 && process == 0) B08RecordSpotFoundryStarts(supplier, GameMonth, process, batch.Units * load);
        return batch;
    }
}
