using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public enum HardwareEngineeringKernel { Monitor, Balanced, Full }
[Flags] public enum HardwareEngineeringPlugin { None = 0, Timer = 1, Preempt = 2, Paging = 4, Wide = 8, Hal = 16, Graphics = 32, Smp = 64, Sandbox = 128, Ring = 256, Virtual = 512 }
public enum HardwareEngineeringAbi { Preserve, Sunset }
public sealed record HardwareEngineeringNode(string Id, string Prereq, string Cap, string Name, string Zh)
{
    internal string TechnologyId { get; } = "os." + Id;
    internal HardwareEngineeringPlugin Flag => Enum.Parse<HardwareEngineeringPlugin>(Id);
    internal HardwareEngineeringPlugin Requires => Enum.Parse<HardwareEngineeringPlugin>(Prereq);
}

internal readonly record struct HardwareMaskVerification(double EdaMaturity, double FormalCoverage)
{
    internal double FailureChance(int architecture, int revision = 1) =>
        IndustryHardwareDevelopmentState.MaskFailure(architecture - 1, 3 * EdaMaturity, 100 * FormalCoverage, revision);
}

internal static class HardwareEngineeringBalance
{
    private sealed class BalanceValues
    {
        internal readonly JsonElement Source;
        internal readonly FrozenDictionary<string, double> Scalars;
        internal readonly FrozenDictionary<string, double[]> Tables;

        internal BalanceValues(JsonElement source)
        {
            Source = source;
            var scalars = new Dictionary<string, double>(StringComparer.Ordinal);
            var tables = new Dictionary<string, double[]>(StringComparer.Ordinal);
            foreach (var property in source.EnumerateObject()) {
                var value = property.Value;
                if (value.ValueKind == JsonValueKind.Number) scalars[property.Name] = value.GetDouble();
                else scalars.Remove(property.Name);
                if (value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(item => item.ValueKind == JsonValueKind.Number))
                    tables[property.Name] = value.EnumerateArray().Select(item => item.GetDouble()).ToArray();
                else tables.Remove(property.Name);
            }
            Scalars = scalars.ToFrozenDictionary(StringComparer.Ordinal);
            Tables = tables.ToFrozenDictionary(StringComparer.Ordinal);
        }
    }

    internal static void SetScenario(JsonElement data) => Data = new(() => new(data));
    private static Lazy<BalanceValues> Data = new(() => new(JsonSerializer.Deserialize<JsonElement>(
        Godot.FileAccess.GetFileAsString("res://scripts/HardwareEngineering/hw_os_balance.json"))));
    [ThreadStatic] private static BalanceValues _quoteSnapshot;
    private static BalanceValues Current => _quoteSnapshot ?? Data.Value;

    internal static object CaptureQuoteBalance()
    {
        _ = Nodes.Value;
        return Data.Value;
    }

    internal static T WithQuoteBalance<T>(object snapshot, Func<T> quote)
    {
        var prior = _quoteSnapshot;
        _quoteSnapshot = (BalanceValues)snapshot;
        try { return quote(); }
        finally { _quoteSnapshot = prior; }
    }

    internal static double Get(string key)
    {
        var data = Current;
        return data.Scalars.TryGetValue(key, out double value) ? value : data.Source.GetProperty(key).GetDouble();
    }
    internal static double? OptionalRate(string key) => Current.Source.TryGetProperty(key,out var v) && v.ValueKind != JsonValueKind.Null ? v.GetDouble() : null;
    internal static int Int(string key) => Current.Source.GetProperty(key).GetInt32();
    internal static double At(string key, int index) {
        var data = Current;
        if (data.Tables.TryGetValue(key, out var values)) return values[Math.Clamp(index, 0, values.Length - 1)];
        var array = data.Source.GetProperty(key);
        return array[Math.Clamp(index, 0, array.GetArrayLength() - 1)].GetDouble();
    }
    internal static int DefaultMaskIndex(int process) => (int)At("maskNodeByTier", process - 1);
    internal static double NodeValue(string key, int process) => At(key, DefaultMaskIndex(process));
    internal static readonly Lazy<HardwareEngineeringNode[]> Nodes = new(() => Data.Value.Source.GetProperty("osNodes").Deserialize<HardwareEngineeringNode[]>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true }));
}

// All mutable manufacturing history lives under the campaign. The same node can supply several models.
public sealed partial class HardwareEngineeringState : System.Text.Json.Serialization.IJsonOnDeserialized
{
    public Dictionary<int, double> WaferStarts { get; set; } = new();
    public Dictionary<int, double> FoundryStarts { get; set; } = new();
    public int InstalledTier { get; set; }
    public int LastBidYear { get; set; } = -1;
    public int EquipmentDue { get; set; } = -1;
    public int PdkDelay { get; set; }
    public int OrdersPlaced { get; set; }
    public double Utilization { get; set; } = 1;
    public int ContractStart { get; set; } = -1;
    public int ContractEnd { get; set; } = -1;
    public int ContractProduct { get; set; }
    public int ContractProcess { get; set; }
    public string LegacyContractFoundry { get; set; }
    public int LegacyContractUnits { get; set; }
    public double ContractUnit { get; set; }
    public double ContractArrears { get; set; }
    public int ContractUsed { get; set; }
    public int KernelLedgerVersion => 1;

    // Existing configuration views consume a flag set. Its only backing data is the campaign's world ledger.
    internal Func<HardwareEngineeringPlugin> ReadKernelPlugins { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public HardwareEngineeringPlugin Researched => ReadKernelPlugins?.Invoke() ?? HardwareEngineeringPlugin.None;
    public HardwareEngineeringAbi Abi { get; set; }
    public int AbiDepth { get; set; }
    public int LastAbiMonth { get; set; } = -1;
    public int LastOsGeneration { get; set; }
    public double EcosystemFactor { get; set; } = 1;
    public List<string> Pins { get; set; } = new();
    public string ResearchId { get; set; } = "";
    public int ResearchDue { get; set; } = -1;
    public string EquipmentRegion { get; set; } = "";
    public Dictionary<int, double> RivalDensity { get; set; } = new();
    public Dictionary<string, long> ObservedFoundryOrders { get; set; } = new();
    public bool OrdersInitialized { get; set; }
    public HashSet<int> SharedNodes { get; set; } = new();
    public Dictionary<int,double> PoachedProcess { get; set; } = new();
    public int LastDesignWinYear { get; set; } = -1;
    public int DesignWinProduct { get; set; }
    public int DesignWinUntil { get; set; } = -1;
    public List<IndustryHardwareLot> DesignWinTransit { get; set; } = new();
    public string DesignWinBuyer { get; set; } = "";
    public bool SecondSource { get; set; }
    public long DesignWinUnits { get; set; }
    public double DesignWinReceipts { get; set; }
    public int OsLicense { get; set; }
    public bool BundledServices { get; set; }
    public long OemUnits { get; set; }
    public double OemRevenue { get; set; }
    public double ForkShare { get; set; }
    // Lowest line utilisation seen after the studio first ran a line, for the "fab never stops" reading.
    public double UtilizationLow { get; set; } = 1;
    // Sticky evidence that the advanced tool quota actually blocked this studio once.
    public bool SanctionBlockSeen { get; set; }
    partial void ValidateEquipmentAuctions();
    public void OnDeserialized() {
        ValidateEquipmentAuctions();
        static bool ValidLedger(Dictionary<int,double> data) => data != null && data.All(p => p.Key is >= 1 and <= 8 && double.IsFinite(p.Value) && p.Value >= 0);
        if (FoundryCommitments == null || FoundryCommitments.Any(c => c?.Valid() != true) || DesignWinTransit == null || DesignWinTransit.Any(l => l == null || l.Units <= 0 || l.Cost < 0) || EquipmentRegion == null || !ValidLedger(WaferStarts) || !ValidLedger(FoundryStarts) || !ValidLedger(RivalDensity) || !ValidLedger(PoachedProcess) || SharedNodes == null || ObservedFoundryOrders == null || ObservedFoundryOrders.Values.Any(n => n < 0) ||
            InstalledTier is < 0 or > 3 || AbiDepth is < 0 or > 12 || !Enum.IsDefined(Abi) ||
            !double.IsFinite(Utilization) || Utilization is < 0 or > 1 || !double.IsFinite(ContractUnit) || ContractUnit < 0 || ContractArrears < 0 ||
            ContractUsed < 0 || Pins == null || Pins.Count > 5 || Pins.Any(string.IsNullOrWhiteSpace) || Pins.Distinct().Count() != Pins.Count ||
            OsLicense is < 0 or > 2 || ForkShare is < 0 or > 1 || ResearchDue >= 0 && (!Enum.TryParse<HardwareEngineeringPlugin>(ResearchId, out var node) || !Enum.IsDefined(node) || node == 0))
            throw new JsonException("Invalid hardware engineering campaign");
    }
    internal bool ContractActive(int month, int process) => month >= ContractStart && month < ContractEnd && process == ContractProcess;
}

internal readonly record struct HardwareEngineeringModule(string Id, double Area);
internal sealed record HardwareEngineeringDie(HardwareEngineeringModule[] Modules, double Fixed, double Repairable, double Spare)
{
    internal double Total => Fixed + Repairable + Spare;
}
internal sealed record HardwareEngineeringWafer(int Dies, int Cols, int Chiplets, double Defects, double FixedYield, double RepairYield,
    double Yield, double Flagship, double Cut, double Scrap, double WaferCost, double Silicon, double Packaged, double Credit, double GoodPerWafer);

internal static class HardwareEngineeringPhysics
{
    internal readonly record struct DieAreas(double Core, double Io, double Mmu, double Rom, double Cache, double Array, double Spare)
    {
        public double Fixed => Core + Io + Mmu + Rom;
        public double Repairable => Cache + Array;
        public double Total => Fixed + Repairable + Spare;
    }

    internal static DieAreas Areas(IndustryHardwareBlueprint b)
    {
        double scale = Math.Pow(HardwareEngineeringBalance.Get("generationGrowth"), b.Architecture - 1) *
            Math.Pow(HardwareEngineeringBalance.Get("nodeShrink"), b.PhysicalProcessGrade - 1) * (b.Asic ? HardwareEngineeringBalance.Get("asicArea") : 1);
        double core = HardwareEngineeringBalance.Get("coreArea") * scale * (b.Risc ? .86 : 1);
        double io = core * .18, mmu = HardwareEngineeringStack.HasCap(b, "Mmu") ? core * .07 : 0;
        double logic = core + io + mmu;
        double rom = logic * HardwareEngineeringBalance.At("decodeTax", b.IsaStreak);
        double cache = HardwareEngineeringBalance.Get("cacheArea") * scale * (1 + .12 * (b.Memory - 1));
        double array = b.Accelerator == IndustryAccelerator.None ? 0 : core * (b.Accelerator == IndustryAccelerator.Tensor ? .85 : .55);
        double spare = (cache + array) * Math.Clamp(b.SpareGroups, 0, 3) * .05;
        return new(core, io, mmu, rom, cache, array, spare);
    }

    internal static HardwareEngineeringDie Layout(IndustryHardwareBlueprint b)
    {
        var die = Areas(b);
        return new([new("core", die.Core), new("io", die.Io), new("mmu", die.Mmu), new("rom", die.Rom),
            new("cache", die.Cache), new("array", die.Array), new("spare", die.Spare)], die.Fixed, die.Repairable, die.Spare);
    }

    internal static int RequiredTiles(double area) => Math.Max(1, (int)Math.Ceiling(area / HardwareEngineeringBalance.Get("reticleMm2")));

    internal static double Density(int process, double starts, bool external, bool risk, double yieldFactor, double? transferredDensity = null)
    {
        double floor = HardwareEngineeringBalance.Get("dMin");
        double initial = HardwareEngineeringBalance.Get("dInitial") * (1 + .13 * (process - 1)) * (external ? HardwareEngineeringBalance.Get("foundryPdkPenalty") : 1);
        double exponent = HardwareEngineeringBalance.Get("learnExponent") * (external ? HardwareEngineeringBalance.Get("foundryLearningRatio") : 1);
        double learned = floor + (initial - floor) * Math.Pow(1 + Math.Max(0, starts) / HardwareEngineeringBalance.Get("referenceStarts"), -exponent);
        if (transferredDensity is double transferred) learned = Math.Min(learned, transferred);
        return Math.Clamp(learned * (risk ? HardwareEngineeringBalance.Get("riskMultiplier") : 1) / Math.Max(.1, yieldFactor), floor, HardwareEngineeringBalance.Get("dMax"));
    }

    internal static double Leak(double rivalD0, double playerD0, double poached, bool sharedSupply)
    {
        if (rivalD0 <= playerD0) return rivalD0;
        double gap = (rivalD0 - playerD0) / HardwareEngineeringBalance.Get("dInitial");
        double rate = Math.Min(HardwareEngineeringBalance.Get("leakCap"), (Math.Clamp(poached, 0, 1) + (sharedSupply ? HardwareEngineeringBalance.Get("leakRate") : 0)) * gap);
        return Math.Max(Math.Max(playerD0, HardwareEngineeringBalance.Get("dMin")), rivalD0 * (1 - rate));
    }

    internal static HardwareEngineeringWafer Slice(double fixedMm, double repairableMm, int groups, int tier, double d0,
        bool binning, int vf = 1, bool chiplet = false, double costFactor = 1, double extraPackaging = 0, double? cutMargin = null)
    {
        double repaired = repairableMm * (1 + .05 * groups), area = fixedMm + repaired;
        // Design [2.7]: splitting is a physical consequence of die area. Anything over the
        // 858 mm² reticle is forced into ceil(area/reticle) chiplets; a smaller die stays whole
        // even when the player ticks the advanced-packaging option.
        int tiles = RequiredTiles(area);
        double tileArea = area / tiles, diameter = HardwareEngineeringBalance.At("diameterInches", tier) * 25.4 - 2 * HardwareEngineeringBalance.Get("edgeMm");
        int cols = (int)(diameter / Math.Sqrt(tileArea));
        int dies = Math.Max(0, (int)Math.Floor(Math.PI * diameter * diameter / (4 * tileArea) - Math.PI * diameter / Math.Sqrt(2 * tileArea)));
        double lambda = fixedMm / (100 * tiles) * d0;
        double fixedYield = lambda < 1e-8 ? 1 - lambda : Math.Pow((1 - Math.Exp(-lambda)) / lambda, 2);
        lambda = repaired / (100 * tiles) * d0;
        double term = Math.Exp(-lambda), repairYield = term;
        for (int k = 1; k <= groups; k++) { term *= lambda / k; repairYield += term; }
        double standardYield = Math.Clamp(Math.Pow(fixedYield * repairYield, tiles) *
            (tiles > 1 ? HardwareEngineeringBalance.Get("assemblyYield") : 1), 0, 1);
        double overclockLoss = HardwareEngineeringBalance.Get("overclockLoss") * Math.Max(0, HardwareEngineeringBalance.At("frequency", vf) - 1);
        double full = Math.Max(0, standardYield - overclockLoss);
        double flag = full * (binning ? HardwareEngineeringBalance.Get("flagshipShare") : 1);
        // Chips rejected only at the overclocked frequency can still ship at a lower rating.
        double salvage = binning ? standardYield - full : 0;
        double cut = full - flag + salvage;
        double saleableYield = full + salvage;
        double waferCost = HardwareEngineeringBalance.At("waferCost", tier) * costFactor, packages = dies / (double)tiles;
        double minSilicon = HardwareEngineeringBalance.Get("minimumBlendedSiliconShare") * waferCost / Math.Max(1e-9, packages * saleableYield);
        double margin = cutMargin ?? HardwareEngineeringBalance.Get("cutRetailPrice") - HardwareEngineeringBalance.Get("cutVariableCost");
        double credit = Math.Min(Math.Max(0, waferCost - packages * flag * minSilicon), packages * cut * Math.Max(0, margin));
        double silicon = Math.Max(minSilicon, (waferCost - credit) / Math.Max(1e-9, packages * flag));
        return new(dies, cols, tiles, d0, fixedYield, repairYield, full, flag, cut, 1 - saleableYield, waferCost, silicon,
            silicon * (1 + HardwareEngineeringBalance.At("packageRatio", tier) + extraPackaging), credit, packages * flag);
    }

    internal static HardwareEngineeringWafer ApplyRestorationYield(HardwareEngineeringWafer wafer, double grade)
    {
        if (grade == 1) return wafer;
        return wafer with {
            Yield = wafer.Yield * grade,
            Flagship = wafer.Flagship * grade,
            Cut = wafer.Cut * grade,
            Scrap = 1 - (1 - wafer.Scrap) * grade,
            GoodPerWafer = wafer.GoodPerWafer * grade,
            Silicon = wafer.Silicon / grade,
            Packaged = wafer.Packaged / grade,
            Credit = wafer.Credit * grade
        };
    }

    internal static HardwareEngineeringWafer Evaluate(IndustryHardwareBlueprint b, double starts, bool external, bool risk, double yieldFactor, double costFactor, double packaging, double usedD0 = 0, double? transferredDensity = null)
    {
        var die = Areas(b);
        double d0 = Math.Min(HardwareEngineeringBalance.Get("dMax"), Density(b.Process, starts, external, risk, yieldFactor, transferredDensity) + usedD0);
        return Slice(die.Fixed, die.Repairable, b.SpareGroups, b.FabTier, d0, b.Binning, b.Vf, b.Chiplet, costFactor *
            (external ? 1 + HardwareEngineeringBalance.At("foundryMargin", b.Process - 1) : 1), packaging, b.CutPrice - HardwareEngineeringBalance.Get("cutVariableCost"));
    }
}
