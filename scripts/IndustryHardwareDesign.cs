using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    public IndustryHardwareState Hardware { get; set; } = new();
}

public enum IndustryDevice { Peripheral, Coprocessor, GraphicsCard, Arcade, Home, Handheld, Desktop, Touch, BaseStation }
public enum IndustryMedium { Cartridge, Disc, Disk, SolidState, Digital, Cassette }
public enum IndustryCompatibility { CleanBreak, LegacyChip, Translation }
public enum IndustryAccelerator { None, Graphics, Tensor }
public enum IndustryTooling { Assembly, Cartridge, Disc }
public enum IndustryBid { Economy, Priority }

public sealed record IndustryHardwareBlueprint : IJsonOnDeserialized
{
    public int F13PeripheralTarget { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OfficeComputerBuild OfficeBuild { get; set; }
    public IndustryDevice Form { get; set; }
    public int Architecture { get; set; } = 1;
    public bool Risc { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string ChipId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool B08CutChip { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IndustryHardwarePreload Preload { get; set; }
    public IndustryAccelerator Accelerator { get; set; }
    public int Process { get; set; } = 1;
    // Existing blueprints omit the override and keep the original tier-to-mask mapping.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? IntermediateMaskIndex { get; set; }
    internal int MaskIndex => IntermediateMaskIndex ?? HardwareEngineeringBalance.DefaultMaskIndex(Process);
    internal int NodeNm => (int)HardwareEngineeringBalance.At("nodeNm", MaskIndex);
    internal bool ValidMask => IntermediateMaskIndex is not int index || Asic && Process is >= 2 and <= 8 &&
        index > HardwareEngineeringBalance.DefaultMaskIndex(Process - 1) && index < HardwareEngineeringBalance.DefaultMaskIndex(Process);
    internal double PhysicalProcessGrade {
        get {
            if (IntermediateMaskIndex is not int index) return Process;
            int prior = HardwareEngineeringBalance.DefaultMaskIndex(Process - 1);
            return Process - 1 + (double)(index - prior) / (HardwareEngineeringBalance.DefaultMaskIndex(Process) - prior);
        }
    }
    public bool Asic { get; set; }
    public int Memory { get; set; } = 1;
    public IndustryMedium Medium { get; set; }
    public IndustryCompatibility Compatibility { get; set; }
    public bool SecurityChip { get; set; }
    public double Price { get; set; } = 69;
    public bool FirmwareLock { get; set; }
    public bool Workstation { get; set; }
    public bool LaunchBundle { get; set; }
    public bool Slim { get; set; }
    public IndustryBid Bid { get; set; }
    public int SpareGroups { get; set; }
    public bool RiskProduction { get; set; }
    public int FabTier { get; set; }
    public bool Binning { get; set; }
    public double? CutRetail { get; set; }
    [JsonIgnore] internal double CutPrice => CutRetail ?? HardwareEngineeringBalance.Get("cutRetailPrice");
    public bool Chiplet { get; set; }
    public int Vf { get; set; } = 1;
    public int BusTier { get; set; } = 1;
    public int IsaStreak { get; set; } = 1;
    public int MaskRevision { get; set; } = 1;
    public HardwareEngineeringKernel Kernel { get; set; }
    public HardwareEngineeringPlugin Plugins { get; set; }
    public int AbiDepth { get; set; }
    public void OnDeserialized() {
        if (F13PeripheralTarget < 0) throw new System.Text.Json.JsonException("Invalid peripheral compatibility target");
        if (!ValidMask || CutRetail is {} price && (!double.IsFinite(price) || price is < 0 or > 10000) || SpareGroups is < 0 or > 3 || FabTier is < 0 or > 3 || Vf is < 0 or > 2 || BusTier is < 1 or > 4 ||
            IsaStreak is < 0 or > 5 || MaskRevision < 1 || AbiDepth is < 0 or > 12 || !Enum.IsDefined(Kernel) || ((int)Plugins & ~1023) != 0)
            throw new System.Text.Json.JsonException("Invalid hardware engineering blueprint");
    }
    internal string LearningKey => $"{Architecture}/{(Risc ? 1 : 0)}/{(int)Accelerator}/{Process}" +
        (IntermediateMaskIndex.HasValue ? FormattableString.Invariant($"/{NodeNm}nm") : "");
    internal bool SameCore(IndustryHardwareBlueprint other) => Architecture == other.Architecture && Risc == other.Risc && Accelerator == other.Accelerator && ChipId == other.ChipId;
}

public sealed class IndustryHardwareLine
{
    public int CapitalId { get; set; }
    // Preserve pre-auction rival line charges. Both the awarded tool and its installation were already paid in cash.
    public double? PreAuctionRivalCharge { get; set; }
    [JsonIgnore] public double RivalMonthlyCashCharge => PreAuctionRivalCharge ?? Depreciation;
    // Station indices follow manufacturing order. Cell indices run across a four-column floor.
    public int[] Cells { get; set; } = Standard();
    public int Process { get; set; } = 1;
    public IndustryTooling Tooling { get; set; }
    public int RetoolUntil { get; set; }
    internal bool Fits(IndustryHardwareBlueprint b) => (b.ChipId != null || Process >= b.Process) && Tooling == IndustryTooling.Assembly;
    public bool RentIdle { get; set; }
    public int Reserved { get; set; }
    public double StaffCapacity { get; set; } = 1;
    public int Expansions { get; set; }
    public int LastBuilt { get; set; }
    public int LastRented { get; set; }
    internal static int[] Standard() => [0, 1, 2, 7, 4, 5];
    internal static bool Valid(int[] cells) => cells is { Length: 6 } && cells.All(c => c is >= 0 and < 12) && cells.Distinct().Count() == 6;
    // Cells are retained solely for pre-engineering saves and their existing validation.
    [JsonIgnore] public double Efficiency => 1;
    [JsonIgnore] public int Capacity => (int)Math.Round(180 * (1 + .25 * (Process - 1)) * StaffCapacity * (1 + .25 * Expansions) * (Tooling == IndustryTooling.Assembly ? 1 : 1.30));
    [JsonIgnore] public double Depreciation => 825 * Math.Pow(1.55, Process - 1) * (1 + .25 * Expansions);
}

public sealed class IndustryHardwareSale
{
    public int Month { get; set; }
    public int PerformancePool { get; set; }
    public int ExperiencePool { get; set; }
    public double PerformanceShare { get; set; }
    public double ExperienceShare { get; set; }
    public double PerformanceWait { get; set; }
    public double ExperienceWait { get; set; }
    public int NeutralOrders { get; set; }
    public int PriceEffect { get; set; }
    public int SdkEffect { get; set; }
    public int FatigueEffect { get; set; }
    public int Orders { get; set; }
    public int CutOrders { get; set; }
    public int Built { get; set; }
    public int External { get; set; }
    public int Units { get; set; }
    public int Players { get; set; }
    public int PaidCopies { get; set; }
    public double Alpha { get; set; }
    public double Beta { get; set; }
    public double Tie { get; set; }
    public double HardwareGross { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? HardwareBasis { get; set; }
    public double SoftwareNet { get; set; }
    public double ProductionCost { get; set; }
    public double WriteDown { get; set; }
    public double NetCash => HardwareGross + SoftwareNet - ProductionCost;
}

public sealed class IndustryHardwareProduct
{
    public FixF13Components F13Components { get; set; } = new();
    public FixF13HardwareService F13Service { get; set; } = new();
    private double? techRestorationGrade;
    // Old SKUs have no snapshot and retain their original full specification.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TechRestorationGrade {
        get => techRestorationGrade;
        set => techRestorationGrade = value == null || value is > 0 and <= 1 ? value :
            throw new System.Text.Json.JsonException("Invalid hardware implementation grade");
    }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string MaskResearchProjectId { get; set; }
    public IndustryLaunchBundle Bundle { get; set; }
    public HardwareEngineeringBinBook BinBook { get; set; } = new();
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public IndustryHardwareBlueprint Blueprint { get; set; } = new();
    public double OriginalMaskNre { get; set; }
    public int PaidMaskRepairs { get; set; }
    public int LastNotifiedMaskRepair { get; set; }
    public double RespinDue { get; set; }
    public int RespinMonths { get; set; }
    public int RiskUntil { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? ProductionStartMonth { get; set; }
    public double VerifiedProductionWafers { get; set; }
    public Dictionary<string, int> QualifiedFoundries { get; set; }
    public int LaunchMonth { get; set; }
    public int GenerationMonth { get; set; }
    public double LaunchFatigue { get; set; }
    // Commissioning fixes lineage. Later launches or renames cannot manufacture an earlier first.
    public int SourceProductId { get; set; }
    public int PredecessorId { get; set; }
    public int PortableBenchmarkYear { get; set; }
    public double FirstShipmentBom { get; set; }
    public bool CrossArchitecture { get; set; }
    public bool Runout { get; set; }
    public bool Retired { get; set; }
    public bool Overflow { get; set; } = true;
    public int StockTarget { get; set; }
    public List<IndustryHardwareLot> InTransit { get; set; } = new();
    public string ClearanceError { get; set; } = "";
    public List<F24SafetyAssessment> F24Safety { get; set; }
    public double InventoryUnitBom { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<FixF21HardwareOrigin> StockOrigins { get; set; }
    internal void ReceiveStock(int count, double invoice, string origin = null, string clearedRegion = null)
    {
        if (count <= 0) return;
        double basis = InventoryUnitBom > 0 ? InventoryUnitBom * Inventory : InventoryValue;
        if (origin != null || clearedRegion != null || StockOrigins != null) {
            StockOrigins ??= Inventory > 0 ? [new(null, Inventory)] : [];
            if (StockOrigins.LastOrDefault() is { } last && last.Origin == origin && last.ClearedRegion == clearedRegion)
                StockOrigins[^1] = last with { Units = last.Units + count };
            else StockOrigins.Add(new(origin, count, clearedRegion));
        }
        Inventory += count;
        InventoryValue += invoice;
        InventoryUnitBom = (basis + invoice) / Inventory;
    }
    public int Inventory { get; set; }
    public double InventoryValue { get; set; }
    public long ShippedUnits { get; set; }
    public long PlayerUnits { get; set; }
    public IndustryHardwareSale FirstSale { get; set; }
    public IndustryHardwareSale LastSale { get; set; } = new();
}

public sealed record IndustryFoundryPurchase([property: JsonRequired] int OrderedMonth, [property: JsonRequired] decimal Invoice);

public sealed record IndustryHardwareLot(int DueMonth, int Units, double Cost)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string Origin { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string ClearedRegion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool OwnLine { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IndustryFoundryPurchase FoundryPurchase { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double LearningWafers { get; init; }

    internal bool ValidFoundryPurchase(int latestOrder) => FixF21HardwareOrigin.ValidRegion(Origin) && FixF21HardwareOrigin.ValidRegion(ClearedRegion) && (FoundryPurchase == null ||
        !OwnLine && FoundryPurchase.OrderedMonth >= 0 && FoundryPurchase.OrderedMonth < DueMonth &&
        FoundryPurchase.OrderedMonth <= latestOrder && FoundryPurchase.Invoice > 0);
}

public sealed class IndustryHardwareState : IJsonOnDeserialized
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int AcquiredProductIdFloor { get; set; }
    internal int NextProductId => checked(AcquiredProductIdFloor + Products.Count + 1);
    public HardwareEngineeringState Engineering { get; set; } = new();
    public IndustryHardwareDevelopmentState Development { get; set; } = new();
    public IndustryHardwareBlueprint Draft { get; set; } = new();
    public string DraftName { get; set; } = "";
    public List<IndustryHardwareProduct> Products { get; set; } = new();
    public List<IndustryHardwareLine> Lines { get; set; } = new();
    public HashSet<string> DisclosedProcesses { get; set; } = new();
    public Dictionary<string, long> ProcessShipments { get; set; } = new();
    public Dictionary<string, int> ProductionPriority { get; set; } = new(StringComparer.Ordinal);
    public int LastMonth { get; set; } = -1;
    public double DepreciationDue { get; set; }
    public double LastLineFees { get; set; }
    public double LastRent { get; set; }
    public double LastMarketShare { get; set; }
    public double PeakPerformance { get; set; }
    [JsonIgnore] public long ShippedUnits => Products.Sum(p => p.ShippedUnits);
    internal long Experience(IndustryHardwareBlueprint b) => ProcessShipments.GetValueOrDefault(b.LearningKey);
    public void OnDeserialized()
    {
        if (Development == null || Products == null || Development.Systems == null) return;
        Development.RestoreChipBoards(Products.Select(row => row?.Blueprint)
            .Concat(Development.Systems.Select(row => row?.Blueprint)).Append(Draft));
    }
}

internal readonly record struct IndustryHardwareLimits(int Architecture, int Process, double Sdk, double Maturity, double YieldFactor,
    double BomFactor = 1, double HeatFactor = 1, double ComputeFactor = 1, double RetentionFactor = 1);
internal readonly record struct IndustryDeviceEnvelope(double Price, double Watts, double Volume, double Chassis, double TdpFactor);
internal sealed record IndustryHardwareQuote(double RawPerformance, double Performance, double Watts, double Volume, double Yield,
    double IdealBom, double Extras, double UnitBom, double OutsourcedBom, double Nre, double GuardPrice, double Alpha, double Beta,
    double Retention, double DesignScale, IndustryDeviceEnvelope Envelope, double Retail)
{
    internal double RestorationGrade { get; init; } = 1;
    internal HardwareEngineeringWafer Wafer { get; init; }
    internal HardwareEngineeringWafer Foundry { get; init; }
    internal double FabInvoice { get; init; }
    internal double FoundryInvoice { get; init; }
    internal bool ThermalBlocked => Watts > Envelope.Watts;
    internal bool VolumeBlocked => Volume > Envelope.Volume;
    internal bool CostBlocked => UnitBom > 1.65 * Envelope.Price;
}

internal static class IndustryHardwareDesign
{
    // Accessible retail price, heat limit, board envelope, enclosure cost and SoC power scaling by device class.
    private static readonly IndustryDeviceEnvelope[] Envelopes = [new(69, 18, 12, 5, .50), new(95, 24, 10, 6, .68),
        new(165, 190, 24, 12, 1), new(1450, 950, 120, 180, 1.05), new(249, 250, 45, 34, 1),
        new(169, 10, 11, 23, .84), new(649, 800, 70, 70, 1), new(449, 8, 9, 35, .67)];
    internal static IndustryDeviceEnvelope Envelope(IndustryDevice form) => Envelopes[(int)(form == IndustryDevice.BaseStation ? IndustryDevice.Desktop : form)];
    // Historical fallback for rival save records which predate explicit model media.
    internal static int MediumYear(IndustryMedium medium) => medium switch {
        IndustryMedium.Disc => 1991, IndustryMedium.Disk => 1989, IndustryMedium.SolidState => 2000, IndustryMedium.Digital => 2008, _ => 1986 };
    internal static double BidPremium(IndustryBid bid) => bid == IndustryBid.Priority ? 1.42 : 1.20;
    internal static int BidCapacity(IndustryBid bid) => bid == IndustryBid.Priority ? 360 : 100;
    internal static int LeadMonths(IndustryBid bid) => bid == IndustryBid.Priority ? 3 : 6;
    private static double PowerDraw(IndustryHardwareBlueprint b, IndustryDeviceEnvelope envelope, double scale,
        double shrink, double accelerator, double frequency, bool oldChip, double heatFactor)
    {
        double watts = (10 * Math.Pow(scale, 1.60) * accelerator * envelope.TdpFactor * (b.Risc ? .83 : 1) / shrink + b.Memory * .7) *
            (b.Asic ? .68 : 1) + (oldChip ? 9 : 0) + (b.SecurityChip ? 1.2 : 0);
        return watts * (heatFactor * Math.Pow(frequency, frequency > 1 ? 3 : 1.2));
    }

    private static double AcceleratorScale(IndustryAccelerator accelerator) => accelerator switch {
        IndustryAccelerator.Graphics => 1.35, IndustryAccelerator.Tensor => 1.65, _ => 1
    };

    internal static double MaskNre(IndustryHardwareBlueprint b, int tiles, double scale) => b.Asic || b.Chiplet
        ? HardwareEngineeringBalance.At("maskNre", b.MaskIndex) * tiles *
            (1 + HardwareEngineeringBalance.Get("revisionMultiplier") * (b.MaskRevision - 1))
        : 1200 * Math.Sqrt(scale) * b.Process;

    internal static double MaskNre(IndustryHardwareBlueprint b)
    {
        if (!b.Asic && !b.Chiplet) return MaskNre(b, 1, Math.Pow(1.62, b.Architecture - 1));
        var die = HardwareEngineeringPhysics.Areas(b);
        int tiles = HardwareEngineeringPhysics.RequiredTiles(die.Fixed + die.Repairable * (1 + .05 * b.SpareGroups));
        return MaskNre(b, tiles, 1);
    }

    internal static bool RivalMaskThermalBlocked(IndustryHardwareBlueprint b)
    {
        var envelope = Envelope(b.Form);
        return PowerDraw(b, envelope, Math.Pow(1.62, b.Architecture - 1), 1 + 1.33 * Math.Log(b.PhysicalProcessGrade),
            AcceleratorScale(b.Accelerator), HardwareEngineeringBalance.At("frequency", b.Vf), false, 1) > envelope.Watts;
    }

    internal static IndustryHardwareQuote Quote(IndustryHardwareBlueprint b, double waferStarts, double unusedLineEfficiency, IndustryHardwareLimits tech,
        bool cross = false, double service = 0, bool drm = false, double sharedStarts = 0, bool risk = false, double utilization = 1, double packaging = 0, double memoryLoad = 1, double memoryPrice = 1, double retention = 1, double standardCostFactor = 1, double usedD0 = 0, double? transferredDensity = null, double restorationGrade = 1,
        (double Cpu, double Ram)? preloadOverhead = null, double ownedDefectDensityMultiplier = 1)
        => FinishQuote(b, tech, MeasureBoard(b, waferStarts, tech, cross, drm, sharedStarts, risk, utilization, packaging,
            memoryLoad, standardCostFactor, usedD0, transferredDensity, restorationGrade, preloadOverhead, ownedDefectDensityMultiplier),
            service, drm, packaging, memoryPrice, retention, standardCostFactor, restorationGrade);

    internal readonly record struct BoardPhysics(IndustryDeviceEnvelope Envelope, double Scale, double Raw, double Performance,
        double Watts, double Volume, double Media, double Retain, bool OldChip, HardwareEngineeringWafer Wafer, HardwareEngineeringWafer Foundry);

    internal static BoardPhysics MeasureBoard(IndustryHardwareBlueprint b, double waferStarts, IndustryHardwareLimits tech,
        bool cross, bool drm, double sharedStarts, bool risk, double utilization, double packaging, double memoryLoad,
        double standardCostFactor, double usedD0, double? transferredDensity, double restorationGrade,
        (double Cpu, double Ram)? preloadOverhead, double ownedDefectDensityMultiplier)
    {
        var e = Envelope(b.Form);
        double scale = Math.Pow(1.62, b.Architecture - 1), shrink = 1 + 1.33 * Math.Log(b.PhysicalProcessGrade);
        double accelerator = AcceleratorScale(b.Accelerator);
        double raw = 12 * scale * accelerator * (b.Risc ? 1.1 : 1);
        double translate = cross && b.Compatibility == IndustryCompatibility.Translation ? .25 - .10 * tech.Maturity : 0;
        double retain = cross ? b.Compatibility switch { IndustryCompatibility.CleanBreak => .45, IndustryCompatibility.Translation => .88, _ => 1 } : 1;
        bool oldChip = cross && b.Compatibility == IndustryCompatibility.LegacyChip;
        double media = b.Medium switch { IndustryMedium.Disc => 14, IndustryMedium.Disk => 24, IndustryMedium.SolidState => 32, IndustryMedium.Digital => 2, _ => 5 };
        double volume = 2 + 2.4 * Math.Sqrt(scale) * accelerator / shrink * (b.Asic ? .65 : 1) + b.Memory + (oldChip ? 2 : 0) + media / 18;
        double frequency = HardwareEngineeringBalance.At("frequency", b.Vf);
        raw *= frequency;
        double watts = PowerDraw(b, e, scale, shrink, accelerator, frequency, oldChip, tech.HeatFactor);
        double utilized = Math.Max(.10, utilization);
        double idleCost = Math.Max(1, HardwareEngineeringBalance.Get("baseUtilization") / utilized);
        var wafer = QuoteOwnedWafer(b, waferStarts, risk, tech.YieldFactor, idleCost * tech.BomFactor * standardCostFactor,
            packaging, usedD0, transferredDensity, ownedDefectDensityMultiplier);
        var foundry = HardwareEngineeringPhysics.Evaluate(b, sharedStarts, true, risk, tech.YieldFactor, tech.BomFactor * standardCostFactor, packaging);
        wafer = HardwareEngineeringPhysics.ApplyRestorationYield(wafer, restorationGrade);
        foundry = HardwareEngineeringPhysics.ApplyRestorationYield(foundry, restorationGrade);
        double performance = HardwareEngineeringStack.Profile(b, HardwareEngineeringStack.Typical(b), raw, tech.ComputeFactor,
            translate, memoryLoad: memoryLoad, preloadOverhead: preloadOverhead).Effective * (drm ? .94 : 1);
        // Apply the penalty after the bandwidth cap so effective performance follows the grade.
        return new(e, scale, raw * restorationGrade, performance * restorationGrade, watts, volume, media, retain, oldChip, wafer, foundry);
    }

    internal static IndustryHardwareQuote FinishQuote(IndustryHardwareBlueprint b, IndustryHardwareLimits tech, BoardPhysics physics,
        double service, bool drm, double packaging, double memoryPrice, double retention, double standardCostFactor, double restorationGrade)
    {
        var (e, scale, raw, performance, watts, volume, media, retain, oldChip, wafer, foundry) = physics;
        double extras = ((e.Chassis + b.Memory * 3 * memoryPrice + media * memoryPrice + (oldChip ? 18 : 0) +
            (b.SecurityChip ? 8 : 0) + (b.FirmwareLock ? 1 : 0) + 2 * (b.BusTier - 1)) * (b.Slim ? .80 : 1) * standardCostFactor);
        double bom = wafer.Packaged + extras, ideal = wafer.WaferCost / Math.Max(1, wafer.Dies) + extras;
        double nre = MaskNre(b, wafer.Chiplets, scale);
        double guard = Math.Min(4 * e.Price, .48 * e.Price * raw / (12 * Math.Max(1, Math.Pow(1.47, tech.Architecture - 1))));
        double alpha = b.Form is IndustryDevice.Peripheral or IndustryDevice.Coprocessor or IndustryDevice.GraphicsCard or IndustryDevice.Arcade or IndustryDevice.BaseStation ? 0 :
            Math.Clamp(1 - b.Price / guard, 0, .88) * (b.FirmwareLock ? .24 : 1) * (b.Workstation ? .48 : 1) * (1 - .3 * service);
        double piracy = MediumPiracy(b.Medium);
        if (b.Form == IndustryDevice.Desktop) piracy += .17;
        double packageFactor = 1 + HardwareEngineeringBalance.At("packageRatio", b.FabTier) + packaging;
        double vendorFactor = b.Bid == IndustryBid.Priority ? 1.12 : 1;
        var quote = OfficeComputerCatalog.Configure(b, new(raw, performance, watts, volume, wafer.Yield, ideal, extras, bom,
            foundry.Packaged * (b.Bid == IndustryBid.Priority ? 1.12 : 1) + extras, nre,
            guard, alpha, piracy * (b.Plugins.HasFlag(HardwareEngineeringPlugin.Ring) ? .7 : 1) * (b.SecurityChip ? .44 : 1) * (drm ? .55 : 1) * (1 - .62 * service), Math.Clamp(retain * tech.RetentionFactor * retention, .15, 1), b.Memory * 8 * scale * (b.Medium switch { IndustryMedium.Disc => 4, IndustryMedium.Disk => 8, IndustryMedium.SolidState or IndustryMedium.Digital => 16, _ => 1 }), e, b.Price) { Wafer = wafer, Foundry = foundry,
                FabInvoice = extras + packageFactor * wafer.WaferCost / Math.Max(1e-9, wafer.GoodPerWafer),
                FoundryInvoice = extras + packageFactor * vendorFactor * foundry.WaferCost / Math.Max(1e-9, foundry.GoodPerWafer) }, standardCostFactor, memoryPrice);
        return restorationGrade == 1 ? quote : quote with {
            Watts = RestorationPower(quote.Watts, restorationGrade), RestorationGrade = restorationGrade
        };
    }

    private static HardwareEngineeringWafer QuoteOwnedWafer(IndustryHardwareBlueprint board, double starts, bool risk,
        double yieldFactor, double costFactor, double packaging, double usedD0, double? transferredDensity, double defectDensityMultiplier)
    {
        if (defectDensityMultiplier == 1)
            return HardwareEngineeringPhysics.Evaluate(board, starts, false, risk, yieldFactor, costFactor, packaging, usedD0, transferredDensity);

        // Apply the company multiplier to the physical defect density before calculating saleable dies and cost.
        double density = HardwareEngineeringPhysics.Density(board.Process, starts, false, risk, yieldFactor, transferredDensity);
        density = Math.Min(HardwareEngineeringBalance.Get("dMax"), density + usedD0) * defectDensityMultiplier;
        var die = HardwareEngineeringPhysics.Areas(board);
        return HardwareEngineeringPhysics.Slice(die.Fixed, die.Repairable, board.SpareGroups, board.FabTier, density,
            board.Binning, board.Vf, board.Chiplet, costFactor, packaging,
            board.CutPrice - HardwareEngineeringBalance.Get("cutVariableCost"));
    }

    internal static double RestorationPower(double watts, double grade) => watts / grade;

    internal static double MediumPiracy(IndustryMedium medium) => medium switch {
        IndustryMedium.Cartridge => .045, IndustryMedium.Disc => .32, IndustryMedium.Disk => .26, IndustryMedium.SolidState => .14, _ => .10 };

    internal static bool IsPlatform(IndustryDevice form) => form is IndustryDevice.Home or IndustryDevice.Handheld or IndustryDevice.Desktop or IndustryDevice.Touch;
    internal static bool HasPlayerInstallBase(IndustryDevice form) => IsPlatform(form) || form == IndustryDevice.Arcade;
    internal static bool IsGeneralPurpose(IndustryDevice form) => form is IndustryDevice.Desktop or IndustryDevice.Touch;
    internal static double Fatigue(int gap) => Math.Clamp((54 - gap) / 54.0, 0, 1);
    internal static double RemainingFatigue(IndustryHardwareProduct p, int month)
    {
        int first = p.FirstSale?.Month ?? (p.ShippedUnits > 0 ? p.LaunchMonth : month);
        return p.LaunchFatigue * Math.Clamp(1 - (month - first) / 36.0, 0, 1);
    }
}
