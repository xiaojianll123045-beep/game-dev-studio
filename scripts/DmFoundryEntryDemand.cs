using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record DmFoundryEntryRequest(IndustryRivalFirm Firm, string Order, IndustryHardwareProduct Product,
        int MissingUnits, HardwareEngineeringWafer Wafer, string Destination, double BaseInvoice);

    [Flags]
    internal enum FoundryInquiryLimits { None = 0, Capacity = 1, Materials = 2, Packaging = 4, Payment = 8, Outage = 16 }

    internal readonly record struct FoundryInquiryResources(decimal Budget, double SiteLoad, double NodeLoad, double Packages, double MaterialLoad);
    internal readonly record struct FoundryInquiryScenario(int Affordable, int Offered, int Allocated, FoundryInquiryLimits Limits,
        FoundryInquiryResources Before, FoundryInquiryResources After);
#if DEBUG
    internal sealed record FoundryInquiryObservation(int Month, int BuyerOrdinal, int OrderOrdinal, string Site, int Process,
        int Requested, FoundryInquiryScenario Baseline, FoundryInquiryScenario Expanded);
    internal Action<FoundryInquiryObservation> FoundryInquiryObserver { get; set; }
    internal Action<bool> FoundryInquiryBoundaryObserver { get; set; }
#endif

    private sealed class FoundryInquiryProjection
    {
        internal readonly Dictionary<(string Supplier, int Process), double> Load = new();
        internal readonly Dictionary<int, decimal> Spending = new();
    }
    private void SealDmFoundryInquiryPressure(RegionalFoundry[] sites,
        IReadOnlyDictionary<(int Buyer, string Order), (DmFoundryEntryRequest Request, int Delay)> requests)
    {
#if DEBUG
        FoundryInquiryBoundaryObserver?.Invoke(true);
#endif
        SealDmFoundryInquiryPressureCore(sites, requests);
#if DEBUG
        FoundryInquiryBoundaryObserver?.Invoke(false);
#endif
    }

    private void SealDmFoundryInquiryPressureCore(RegionalFoundry[] sites,
        IReadOnlyDictionary<(int Buyer, string Order), (DmFoundryEntryRequest Request, int Delay)> requests)
    {
        if (!HasIndustryCampaign || GameMonth <= 0) return;
        var baseSites = FoundryMarketRules.Config.Value.Available(WorldTechnology.IsAvailable)
            .ToDictionary(site => site.Id, StringComparer.Ordinal);
        var totals = new Dictionary<(string Site, int Process), long>();
        var baseline = new FoundryInquiryProjection();
        var expanded = new FoundryInquiryProjection();
#if DEBUG
        var buyerOrdinals = new Dictionary<int, int>();
        int orderOrdinal = 0;
#endif
        foreach (var pair in requests) {
            int buyer = pair.Key.Buyer;
            var (request, delay) = pair.Value;
            var firm = request.Firm;
            if (request.MissingUnits <= 0 || !IndependentRival(firm) || !PopulationDeviceMaker(firm) ||
                !F17IndependentCompany(firm.Name) || CourtFrozen(buyer) ||
                PopulationById(buyer) is not { InRestructuring: false } company || company.Name != firm.Name ||
                RivalStudio(firm.Name) is not { } studio) continue;

            var product = request.Product;
            var board = product.Blueprint;
            int process = B08FoundryLane(product, FoundryProcess(board));
            if (process is < 0 or > 8 || request.Wafer is not { GoodPerWafer: > 0 }) continue;
            decimal budget = studio.Wallet.Available;
            decimal IndicativeUnit(RegionalFoundry site) => (decimal)(request.BaseInvoice * site.PriceFactor);
            var reachable = sites.Where(site => B08FoundryNodeCapacity(site, process) > 0 &&
                AffordableFoundryInquiryUnits(request, site, IndicativeUnit(site), budget) > 0);
            var target = RankSpotFoundries(reachable, board.Bid, site => FoundrySpotLead(product, site, delay),
                site => site.PriceFactor).FirstOrDefault();
            if (target == null) continue;

            // Only the selected site receives the inquiry and responds at its current quote.
            int requested = AffordableFoundryInquiryUnits(request, target, IndicativeUnit(target), budget);
            decimal quote = SiliconSpotPrice(product, target, IndicativeUnit(target));
            int standardLine = Math.Clamp(baseSites[target.Id].MonthlyUnits / 5, 1, 500);
            var ordinary = ProjectFoundryInquiry(baseline, request, target, process, buyer, budget, quote, requested, 0);
            var extra = ProjectFoundryInquiry(expanded, request, target, process, buyer, budget, quote, requested, standardLine);
            long units = (long)extra.Allocated - ordinary.Allocated;
            var key = (target.Id, process);
            totals[key] = totals.GetValueOrDefault(key) + units;
#if DEBUG
            if (buyerOrdinals.TryAdd(buyer, buyerOrdinals.Count + 1)) { }
            var observation = new FoundryInquiryObservation(GameMonth, buyerOrdinals[buyer], ++orderOrdinal, target.Id, process,
                requested, ordinary, extra);
            FoundryInquiryObserver?.Invoke(observation);
            TraceDmFoundryInquiryResponse(observation);
#endif
        }
        var sitesById = sites.ToDictionary(site => site.Id, StringComparer.Ordinal);
        HardwareDevelopment.SealFoundryInquiryPressure(GameMonth, totals.Select(row => new FoundryInquiryPressureRow(
            row.Key.Site, row.Key.Process, FoundryInquiryVolumeBand(row.Value), FoundryInquiryHighUtilization(sitesById[row.Key.Site]))));
    }

    private int AffordableFoundryInquiryUnits(DmFoundryEntryRequest request, RegionalFoundry site, decimal quote, decimal budget)
    {
        if (quote <= 0 || budget <= 0) return 0;
        return FixF14Foundry.Affordable(request.MissingUnits, budget, quantity => FoundryInquiryPayment(request, site, quote, quantity));
    }

    private decimal FoundryInquiryPayment(DmFoundryEntryRequest request, RegionalFoundry site, decimal quote, int quantity)
    {
        decimal currentUnit = F21FoundryUnit(site.Region, quote, F21SpotForeignUnit(site.Region, request.Destination, quote, GameMonth), GameMonth);
        var (portFee, _) = FoundryPort(request.Product, site, GameMonth);
        return RegionalFoundryPayment(request.Product.Blueprint, site, request.Destination, true, currentUnit, 0, portFee, quantity, 0);
    }

    private FoundryInquiryScenario ProjectFoundryInquiry(FoundryInquiryProjection projection, DmFoundryEntryRequest request,
        RegionalFoundry site, int process, int buyer, decimal wallet, decimal quote, int requested, int added)
    {
        var product = request.Product;
        var wafer = request.Wafer;
        var lane = (site.Id, process);
        var packagingLane = (site.Id, -1);
        double load = process == 0 ? 1 : B08FoundryLoad(wafer);
        double cut = SiliconCutRatio(product, wafer);
        var supplier = site with { MonthlyUnits = site.MonthlyUnits + Math.Min(added, int.MaxValue - site.MonthlyUnits) };
        double running = Math.Clamp(1 - FoundryOutage(site, GameMonth), 0, 1);
        var material = process == 0 ? null : SiliconFoundryMonth(site, GameMonth);
        var (reserved, nodeReserved, reservedPackages) = B08FoundryReserved(site, process, GameMonth);
        var spot = spotFoundryMonth == GameMonth ? spotFoundryStarts : null;
        double legacyPaid = spot?.GetValueOrDefault(lane) ?? 0;
        double extraSpot = spot?.Where(row => row.Key.Supplier == site.Id && row.Key.Process > 0).Sum(row => row.Value) ?? 0;
        double actualTotal = material == null ? legacyPaid : Math.Max(material.StartedWafers * SiliconWaferScale,
            Math.Min(supplier.MonthlyUnits, reserved) * running + material.SpotWafers * SiliconWaferScale + extraSpot);
        double nodeCapacity = B08FoundryNodeCapacity(supplier, process);
        double actualNode = material == null ? legacyPaid : Math.Max(material.NodeWafers.GetValueOrDefault(process) * SiliconWaferScale,
            Math.Min(nodeCapacity, nodeReserved) * running + material.SpotNodeWafers.GetValueOrDefault(process) * SiliconWaferScale + legacyPaid);
        FoundryInquiryResources Remaining()
        {
            double planned = process == 0 ? projection.Load.GetValueOrDefault(lane) : projection.Load
                .Where(row => row.Key.Supplier == site.Id && row.Key.Process > 0).Sum(row => row.Value);
            double nodePlanned = projection.Load.GetValueOrDefault(lane);
            double packages = int.MaxValue, materialLoad = int.MaxValue;
            if (material != null) {
                double physical = SiliconPackagingCapacity(site, process) * running;
                packages = Math.Min(physical - material.Packages, physical - reservedPackages * running - material.SpotPackages)
                    - projection.Load.GetValueOrDefault(packagingLane);
                double reservedStarts = Math.Min(reserved * running / SiliconWaferScale, material.OpeningWafers);
                materialLoad = Math.Min(material.Wafers, Math.Max(0, material.OpeningWafers - reservedStarts - material.SpotWafers))
                    * SiliconWaferScale - planned;
            }
            return new(Math.Max(0, wallet - projection.Spending.GetValueOrDefault(buyer)),
                Math.Max(0, supplier.MonthlyUnits * running - actualTotal - planned),
                Math.Max(0, nodeCapacity * running - actualNode - nodePlanned), Math.Max(0, packages), Math.Max(0, materialLoad));
        }
        var before = Remaining();
        int affordable = AffordableFoundryInquiryUnits(request, site, quote, before.Budget);
        int capacity = B08FoundryUnits(Math.Min(before.SiteLoad, before.NodeLoad), load);
        int materials = material == null ? requested : B08FoundryUnits(before.MaterialLoad, load);
        long Tested(int units) => SiliconSupplyRules.TestedPackages(units, cut, product.BinBook.Fraction);
        int packages = material == null ? requested : FixF14Foundry.Affordable(
            Math.Min(requested, B08FoundryUnits(before.Packages, 1 + cut)), (decimal)before.Packages, units => Tested(units));
        int offered = Math.Min(requested, Math.Min(capacity, Math.Min(materials, packages)));
        int allocated = Math.Min(affordable, offered);
        var limits = FoundryInquiryLimits.None;
        if (capacity < requested) limits |= FoundryInquiryLimits.Capacity;
        if (materials < requested) limits |= FoundryInquiryLimits.Materials;
        if (packages < requested) limits |= FoundryInquiryLimits.Packaging;
        if (affordable < requested) limits |= FoundryInquiryLimits.Payment;
        if (running < 1 && offered < requested) limits |= FoundryInquiryLimits.Outage;
        if (allocated > 0) {
            projection.Load[lane] = projection.Load.GetValueOrDefault(lane) + allocated * load;
            if (material != null) projection.Load[packagingLane] = projection.Load.GetValueOrDefault(packagingLane)
                + Math.Max(allocated * (1 + cut), Tested(allocated));
            projection.Spending[buyer] = projection.Spending.GetValueOrDefault(buyer) + FoundryInquiryPayment(request, site, quote, allocated);
        }
        return new(affordable, offered, allocated, limits, before, Remaining());
    }

    private bool FoundryInquiryHighUtilization(RegionalFoundry site)
    {
        double started = HardwareDevelopment.SiliconSupply.TryGetValue("vendor/" + site.Id, out var book) && book.Month == GameMonth
            ? book.StartedWafers * SiliconWaferScale : 0;
        if (spotFoundryMonth == GameMonth)
            started += spotFoundryStarts.GetValueOrDefault((site.Id, 0));
        return site.MonthlyUnits > 0 && started >= site.MonthlyUnits * .75;
    }

    internal static int FoundryInquiryPressureUnits(int requested, int affordable, int offered, int incremental) =>
        Math.Max(0, Math.Min(incremental, Math.Min(requested, affordable) - offered));

    internal static int FoundryInquiryVolumeBand(long units) => units switch {
        >= 1000 => 4, >= 100 => 3, >= 10 => 2, >= 1 => 1, _ => 0
    };

#if DEBUG
    private static void TraceDmFoundryInquiryResponse(FoundryInquiryObservation response)
    {
        if (Godot.OS.GetEnvironment("GDT_DM_FOUNDRY_INQUIRIES") != "1") return;
        var ordinary = response.Baseline;
        var expanded = response.Expanded;
        Godot.GD.Print($"FOUNDRY_INQUIRY month={response.Month} site={response.Site} process={response.Process} " +
            $"requested={response.Requested} affordable={ordinary.Affordable} quoted={ordinary.Offered} " +
            $"incremental={Math.Max(0, expanded.Offered - ordinary.Offered)} pressure={Math.Max(0, expanded.Allocated - ordinary.Allocated)} " +
            $"limits={ordinary.Limits.ToString().Replace(", ", "|")}");
    }
#endif
}
