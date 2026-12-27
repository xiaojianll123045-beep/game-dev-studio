using System;
using System.Collections.Generic;
using System.Linq;

internal enum SiliconSupplyBottleneck { None, Node, Reservations, Materials, Packaging }

internal readonly record struct SiliconSupplyOffer(int SpotUnits, int ContractUnits, double MaterialCover,
    double SpotMultiplier, double SpotUnitPrice, double DieMm2, double GoodPerWafer, double Nre,
    double PackagingAndTestPerUnit, SiliconSupplyBottleneck Binding);

public sealed partial class IndustryHardwareDevelopmentState
{
    public Dictionary<string, SiliconMaterialBook> SiliconSupply { get; set; } = new(StringComparer.Ordinal);
}

public partial class GameManager
{
    private double SiliconWaferScale => HardwareEngineeringBalance.Get("b08FoundryReferenceGoodPerWafer");

    private SiliconMaterialBook SiliconMonth(string key, int month, double capacity, double disruption)
    {
        HardwareDevelopment.SiliconSupply.TryGetValue(key, out var saved);
        return SiliconSupplyRules.Project(saved, month, capacity, disruption);
    }

    private SiliconMaterialBook SiliconFoundryMonth(RegionalFoundry foundry, int month) =>
        SiliconMonth("vendor/" + foundry.Id, month, foundry.MonthlyUnits / SiliconWaferScale,
            SiliconSupplyRules.InputDisruption(FoundryOutage(foundry, month)));

    private static double SiliconCutRatio(IndustryHardwareProduct product, HardwareEngineeringWafer wafer) =>
        product.Blueprint.Binning && wafer is { Flagship: > 0 } ? wafer.Cut / wafer.Flagship : 0;

    private void SiliconRecordFoundry(RegionalFoundry foundry, int month, int process, int units, long packages,
        HardwareEngineeringWafer wafer, decimal invoice, bool spot, AIStudio payer)
    {
        if (process == 0) return;
        var open = SiliconFoundryMonth(foundry, month);
        double starts = IndustryHardwareFactory.WaferStarts(units, wafer);
        HardwareDevelopment.SiliconSupply["vendor/" + foundry.Id] = SiliconSupplyRules.Consume(open, starts, packages,
            invoice, process, spot);
        if (spot) {
            if (process is >= 1 and <= 8) RecordDmFoundryPaidSpot(month, foundry, invoice, payer);
            EcoPayFoundryOperators(foundry, invoice);
        }
    }

    private double SiliconPackagingCapacity(RegionalFoundry foundry, int process) =>
        process == 0 ? double.PositiveInfinity : Math.Ceiling(foundry.MonthlyUnits * SiliconSupplyRules.PackageSlotsPerReferenceUnit);

    private double SiliconSpotMultiplier(RegionalFoundry foundry, int process, int month)
    {
        if (process == 0) return 1;
        var (total, node, packages) = B08FoundryReserved(foundry, process, month);
        var materials = SiliconFoundryMonth(foundry, month);
        double running = Math.Clamp(1 - FoundryOutage(foundry, month), 0, 1);
        double waferCapacity = foundry.MonthlyUnits / SiliconWaferScale;
        double nodeCapacity = B08FoundryNodeCapacity(foundry, process);
        double usedNode = materials.SpotNodeWafers.GetValueOrDefault(process) * SiliconWaferScale;
        return SiliconSupplyRules.SpotMultiplier(
            waferCapacity, materials.OpeningWafers, materials.SpotWafers + total / SiliconWaferScale, running,
            nodeCapacity, node + usedNode, SiliconPackagingCapacity(foundry, process), packages + (double)materials.SpotPackages);
    }

    private double SiliconOfferFactor(RegionalFoundry foundry, int process, int month) =>
        foundry.PriceFactor * SiliconSpotMultiplier(foundry, process, month);

    private decimal SiliconSpotPrice(IndustryHardwareProduct product, RegionalFoundry foundry, decimal baseUnitPrice) =>
        decimal.Round(baseUnitPrice * (decimal)SiliconSpotMultiplier(foundry, B08FoundryLane(product, FoundryProcess(product.Blueprint)), GameMonth), 2);

    private decimal SiliconContractPrice(RegionalFoundry foundry, int process, decimal baseUnitPrice) =>
        decimal.Round(baseUnitPrice * (decimal)SiliconSupplyRules.ContractMultiplier(SiliconSpotMultiplier(foundry, process, GameMonth)), 2);

    internal SiliconSupplyOffer PreviewSiliconSupply(IndustryHardwareProduct product, RegionalFoundry foundry)
    {
        if (product?.Blueprint == null || foundry == null) return default;
        var board = product.Blueprint;
        var quote = ApplyProductionRamp(HardwareQuote(board, 1, product.CrossArchitecture), product);
        int process = B08FoundryLane(product, FoundryProcess(board));
        double load = process == 0 ? 1 : B08FoundryLoad(quote.Foundry);
        var capacity = B08SpotBalance(foundry, GameMonth, process);
        int waferLimit = B08FoundryUnits(capacity.Load, load);
        double packageLoad = 1 + SiliconCutRatio(product, quote.Foundry);
        int packageLimit = B08FoundryUnits(capacity.Packages, packageLoad);
        int spot = Math.Min(waferLimit, packageLimit);
        var book = SiliconFoundryMonth(foundry, GameMonth);
        double cover = book.Wafers / (foundry.MonthlyUnits / SiliconWaferScale);
        double multiplier = SiliconSpotMultiplier(foundry, process, GameMonth);
        double packagingRate = quote.Foundry.Silicon > 0 ? quote.Foundry.Packaged / quote.Foundry.Silicon - 1 : 0;
        double price = Math.Round(quote.FoundryInvoice * foundry.PriceFactor * multiplier, 2);
        double packaging = Math.Max(0, price - quote.Extras * foundry.PriceFactor * multiplier) * packagingRate / (1 + packagingRate);
        return new(spot, B08FoundryContractRoom(foundry, process, GameMonth + 1, GameMonth + 2, (load, packageLoad)), cover,
            multiplier, price,
            process == 0 ? 0 : HardwareEngineeringPhysics.Areas(board).Total, process == 0 ? 0 : quote.Foundry.GoodPerWafer,
            quote.Nre, process == 0 ? 0 : Math.Max(0, packaging),
            packageLimit < waferLimit ? SiliconSupplyBottleneck.Packaging : capacity.Binding);
    }

    private double SiliconOwnedAvailable(string owner, double capacity, int month)
    {
        if (capacity <= 0) return 0;
        var book = SiliconMonth("owned/" + owner, month, capacity, SiliconOwnedDisruption(owner, month));
        return book.Wafers;
    }

    private double SiliconOwnedDisruption(string owner, int month)
    {
        var firm = owner == PlayerTechCompany ? null : MarketRivals.Firms.Find(f => RivalTechCompany(f.Name) == owner);
        string region = firm == null ? EngineeringFabRegion : F21RivalFactoryRegion(firm);
        return SiliconSupplyRules.InputDisruption(SiliconRegionalOutage(region, month));
    }

    private double SiliconRegionalOutage(string region, int month) =>
        (double)(Industry?.Economy?.Published?.Next.Incidents.FirstOrDefault(i => i.Area == EconomyArea(region) &&
            i.Kind == WorldEconomy.EconomyIncidentKind.FactoryFire && i.Start <= month && month <= i.Until)?.Impact ?? 0);

    private void SiliconRecordOwned(string owner, double starts)
    {
        double capacity = F15ChipRules.WaferCapacity(ChipFabTier(owner), 1);
        if (capacity <= 0 || starts <= 0) return;
        string key = "owned/" + owner;
        var open = SiliconMonth(key, GameMonth, capacity, SiliconOwnedDisruption(owner, GameMonth));
        HardwareDevelopment.SiliconSupply[key] = SiliconSupplyRules.Consume(open, starts, 0, 0);
    }
}
