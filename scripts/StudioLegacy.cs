using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed class StudioLegacy
{
    internal const int SecondsPerPoint = 600;
    internal const int MaxRank = 3;
    private const int TotalCost = 3 * (1 + 2 + 3);
    internal enum Branch
    {
        Production = 0, Creativity = 1, Premises = 2,
        HardwareSystem = 3, ChipDesign = 4, ProcessYield = 5,
        OperatingSystem = 6, CommercialSoftware = 7, PlatformEcosystem = 8
    }

    internal readonly record struct AutoUpgrade(Branch Branch, int NewRank);
    internal readonly record struct AnnualUpgradeStatus(int Year, int LastSettledMonth, int LastAutoUpgradeYear, int LastAutoUpgradeMonth)
    {
        internal bool UpgradedThisYear => Year > 0 && Year == LastAutoUpgradeYear;
    }

    public sealed class PracticeState
    {
        public int Year { get; set; }
        public int LastSettledMonth { get; set; }
        public int LastAutoUpgradeYear { get; set; }
        public int LastAutoUpgradeMonth { get; set; }
        public Dictionary<string, double> Work { get; set; } = new(StringComparer.Ordinal);
        public int PendingWorkMonth { get; set; } = -1;
        public Dictionary<string, double> PendingWork { get; set; } = new(StringComparer.Ordinal);
        // Each automatic rank in a legacy branch waives its marginal point cost permanently.
        public int ProductionCredit { get; set; }
        public int CreativityCredit { get; set; }
        public int PremisesCredit { get; set; }
    }

    private const double MinimumWork = .75;
    private const double MaximumMonthlyWork = 12;
    private const double MaximumAnnualWork = 12 * MaximumMonthlyWork;
    private static readonly Branch[] Branches = Enum.GetValues<Branch>();

    public double PlaySeconds { get; set; }
    public int Generation { get; set; } = 1;
    public int Production { get; set; }
    public int Creativity { get; set; }
    public int Premises { get; set; }
    public int HardwareSystem { get; set; }
    public int ChipDesign { get; set; }
    public int ProcessYield { get; set; }
    public int OperatingSystem { get; set; }
    public int CommercialSoftware { get; set; }
    public int PlatformEcosystem { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PracticeState Practice { get; set; }

    internal int LastAutoUpgradeYear => Practice?.LastAutoUpgradeYear ?? 0;
    internal int LastAutoUpgradeMonth => Practice?.LastAutoUpgradeMonth ?? 0;

    internal int Earned => (int)(PlaySeconds / SecondsPerPoint);
    internal int Available => Earned - Cost(Production) - Cost(Creativity) - Cost(Premises) +
        (Practice?.ProductionCredit ?? 0) + (Practice?.CreativityCredit ?? 0) + (Practice?.PremisesCredit ?? 0);
    internal bool Complete => Earned == TotalCost;
    internal int SecondsUntilNext => Complete ? 0 : (int)Math.Ceiling((Earned + 1) * SecondsPerPoint - PlaySeconds);
    internal float ProductionMultiplier => 1f + Bonus(Branch.Production, Production) / 100f;
    internal int MonthlyInspiration => Bonus(Branch.Creativity, Creativity);
    internal float RentDiscount => Bonus(Branch.Premises, Premises) / 100f;

    internal static int Bonus(Branch branch, int rank) => rank * (branch switch
    {
        Branch.Production => 5,
        Branch.Creativity => 2,
        Branch.Premises => 4,
        Branch.ProcessYield => 2,
        _ when IsIndustryBranch(branch) => 3,
        _ => 0
    });

    private static int Cost(int rank) => rank * (rank + 1) / 2;

    internal int Rank(Branch branch) => branch switch
    {
        Branch.Production => Production,
        Branch.Creativity => Creativity,
        Branch.Premises => Premises,
        Branch.HardwareSystem => HardwareSystem,
        Branch.ChipDesign => ChipDesign,
        Branch.ProcessYield => ProcessYield,
        Branch.OperatingSystem => OperatingSystem,
        Branch.CommercialSoftware => CommercialSoftware,
        Branch.PlatformEcosystem => PlatformEcosystem,
        _ => 0
    };

    internal static bool IsIndustryBranch(Branch branch) => branch is >= Branch.HardwareSystem and <= Branch.PlatformEcosystem;
    internal bool IsIndustryBranchUnlocked(Branch branch) => IsIndustryBranch(branch) && Rank(branch) > 0;

    internal static string BranchId(Branch branch) => branch switch
    {
        Branch.Production => "production",
        Branch.Creativity => "creativity",
        Branch.Premises => "premises",
        Branch.HardwareSystem => "hardware_system",
        Branch.ChipDesign => "chip_design",
        Branch.ProcessYield => "process_yield",
        Branch.OperatingSystem => "operating_system",
        Branch.CommercialSoftware => "commercial_software",
        Branch.PlatformEcosystem => "platform_ecosystem",
        _ => throw new ArgumentOutOfRangeException(nameof(branch))
    };

    internal static bool TryGetBranch(string id, out Branch branch)
    {
        foreach (Branch candidate in Branches)
            if (string.Equals(BranchId(candidate), id, StringComparison.Ordinal))
            {
                branch = candidate;
                return true;
            }
        branch = default;
        return false;
    }

    private static string IndustryBranchKey(Branch branch) => "legacy.industry." + (branch switch
    {
        Branch.HardwareSystem => "hw_system",
        Branch.ChipDesign => "chip",
        Branch.ProcessYield => "yield",
        Branch.OperatingSystem => "os",
        Branch.CommercialSoftware => "software",
        Branch.PlatformEcosystem => "platform",
        _ => throw new ArgumentOutOfRangeException(nameof(branch))
    });

    internal static string BranchNameKey(Branch branch) => IsIndustryBranch(branch)
        ? IndustryBranchKey(branch) + ".name" : "legacy.branch." + BranchId(branch);

    internal static string BranchEffectKey(Branch branch) => IsIndustryBranch(branch)
        ? IndustryBranchKey(branch) + ".effect" : "legacy.branch." + BranchId(branch) + ".bonus";
    internal double GetHardwareSystemBonus() => Bonus(Branch.HardwareSystem, HardwareSystem) / 100d;
    internal double GetChipDesignBonus() => Bonus(Branch.ChipDesign, ChipDesign) / 100d;
    internal double GetProcessYieldMultiplier() => 1 - Bonus(Branch.ProcessYield, ProcessYield) / 100d;
    internal double GetOperatingSystemBonus() => Bonus(Branch.OperatingSystem, OperatingSystem) / 100d;
    internal double GetCommercialSoftwareBonus() => Bonus(Branch.CommercialSoftware, CommercialSoftware) / 100d;
    internal double GetPlatformEcosystemBonus() => Bonus(Branch.PlatformEcosystem, PlatformEcosystem) / 100d;

    internal bool Unlock(Branch branch, int rank)
    {
        if (!Enum.IsDefined(branch) || IsIndustryBranch(branch) || rank != Rank(branch) + 1 || rank > MaxRank || rank > Available)
            return false;
        SetRank(branch, rank);
        return true;
    }

    private void SetRank(Branch branch, int rank)
    {
        switch (branch)
        {
            case Branch.Production: Production = rank; break;
            case Branch.Creativity: Creativity = rank; break;
            case Branch.Premises: Premises = rank; break;
            case Branch.HardwareSystem: HardwareSystem = rank; break;
            case Branch.ChipDesign: ChipDesign = rank; break;
            case Branch.ProcessYield: ProcessYield = rank; break;
            case Branch.OperatingSystem: OperatingSystem = rank; break;
            case Branch.CommercialSoftware: CommercialSoftware = rank; break;
            case Branch.PlatformEcosystem: PlatformEcosystem = rank; break;
        }
    }

    internal double GetActivityWeight(Branch branch) => Practice != null && Enum.IsDefined(branch) &&
        Practice.Work.TryGetValue(BranchId(branch), out double work) ? work : 0;

    internal AnnualUpgradeStatus GetAnnualUpgradeStatus() => new(Practice?.Year ?? 0, Practice?.LastSettledMonth ?? 0,
        LastAutoUpgradeYear, LastAutoUpgradeMonth);

    internal void RecordPendingPractice(Branch branch, int workMonth, double work)
    {
        if (workMonth < 0 || !Enum.IsDefined(branch) || !double.IsFinite(work) || work <= 0) return;
        var state = Practice ??= new();
        if (workMonth < state.PendingWorkMonth) return;
        if (workMonth > state.PendingWorkMonth)
        {
            state.PendingWorkMonth = workMonth;
            state.PendingWork.Clear();
        }
        string id = BranchId(branch);
        state.PendingWork[id] = Math.Min(MaximumMonthlyWork, state.PendingWork.GetValueOrDefault(id) + work);
    }

    internal IReadOnlyDictionary<Branch, double> TakePendingPractice(int workMonth)
    {
        var result = new Dictionary<Branch, double>();
        if (Practice is not { } state || state.PendingWorkMonth != workMonth) return result;
        foreach (var (id, work) in state.PendingWork)
            if (TryGetBranch(id, out Branch branch)) result[branch] = work;
        state.PendingWork.Clear();
        return result;
    }

    internal AutoUpgrade? SettlePracticeMonth(int seed, int year, int month, IReadOnlyDictionary<Branch, double> activity)
    {
        if (year <= 0 || month is < 1 or > 12) throw new ArgumentOutOfRangeException(year <= 0 ? nameof(year) : nameof(month));
        var state = Practice ??= new();
        if (year < state.Year || year == state.Year && month <= state.LastSettledMonth) return null;
        if (year > state.Year)
        {
            state.Year = year;
            state.Work.Clear();
        }
        state.LastSettledMonth = month;
        Span<double> weights = stackalloc double[Branches.Length];
        weights.Clear();
        double totalWeight = 0;
        foreach (Branch branch in Branches)
        {
            if (activity == null || !activity.TryGetValue(branch, out double current) || !double.IsFinite(current) || current <= 0) continue;
            current = Math.Min(current, MaximumMonthlyWork);
            string id = BranchId(branch);
            double annual = Math.Min(MaximumAnnualWork, state.Work.GetValueOrDefault(id) + current);
            state.Work[id] = annual;
            if (annual < MinimumWork || Rank(branch) >= MaxRank) continue;
            double weight = annual * Math.Min(1, current);
            weights[(int)branch] = weight;
            totalWeight += weight;
        }
        if (state.LastAutoUpgradeYear == year || PracticeRoll(seed, year, month, 0x51D7u) >= PracticeChance(totalWeight))
            return null;

        double pick = PracticeRoll(seed, year, month, 0x9AC3u) * totalWeight;
        foreach (Branch branch in Branches)
        {
            double weight = weights[(int)branch];
            if (weight <= 0) continue;
            pick -= weight;
            if (pick >= 0) continue;
            int rank = Rank(branch) + 1;
            SetRank(branch, rank);
            switch (branch)
            {
                case Branch.Production: state.ProductionCredit += rank; break;
                case Branch.Creativity: state.CreativityCredit += rank; break;
                case Branch.Premises: state.PremisesCredit += rank; break;
            }
            state.LastAutoUpgradeYear = year;
            state.LastAutoUpgradeMonth = month;
            return new(branch, rank);
        }
        return null;
    }

    internal static double PracticeChance(double weight) => weight > 0 ? .34 * (1 - Math.Exp(-weight / 5)) : 0;

    // Counter-based; neither UI queries nor other simulation draws affect the two monthly rolls.
    internal static double PracticeRoll(int seed, int year, int month, uint salt)
    {
        unchecked
        {
            uint value = (uint)seed ^ (uint)year * 0x9E3779B9u ^ (uint)month * 0x85EBCA6Bu ^ salt;
            value = (value ^ (value >> 16)) * 0x7FEB352Du;
            value = (value ^ (value >> 15)) * 0x846CA68Bu;
            return (value ^ (value >> 16)) / 4294967296d;
        }
    }

    internal bool Advance(double seconds)
    {
        if (Complete || !double.IsFinite(seconds) || seconds <= 0) return false;
        int before = Earned;
        PlaySeconds = Math.Min(PlaySeconds + seconds, TotalCost * SecondsPerPoint);
        return Earned > before;
    }

    internal StudioLegacy NextGeneration()
    {
        var next = (StudioLegacy)MemberwiseClone();
        if (next.Generation < int.MaxValue) next.Generation++;
        if (Practice != null)
        {
            next.Practice = new PracticeState
            {
                Year = Practice.Year,
                LastSettledMonth = Practice.LastSettledMonth,
                LastAutoUpgradeYear = Practice.LastAutoUpgradeYear,
                LastAutoUpgradeMonth = Practice.LastAutoUpgradeMonth,
                Work = new Dictionary<string, double>(Practice.Work, StringComparer.Ordinal),
                PendingWorkMonth = Practice.PendingWorkMonth,
                PendingWork = new Dictionary<string, double>(Practice.PendingWork, StringComparer.Ordinal),
                ProductionCredit = Practice.ProductionCredit,
                CreativityCredit = Practice.CreativityCredit,
                PremisesCredit = Practice.PremisesCredit
            };
        }
        return next;
    }

    // A rebirth restarts the calendar. Carry this season's work and used breakthrough slot to the opening year.
    internal void RebasePracticeCalendar(int openingYear)
    {
        if (Practice is not { } state) return;
        bool slotUsed = state.LastAutoUpgradeYear > 0 && state.LastAutoUpgradeYear == state.Year;
        state.Year = openingYear;
        state.LastSettledMonth = 0;
        // Pending practice belongs to the just-abandoned career's unfinished month.
        state.PendingWorkMonth = -1;
        state.PendingWork.Clear();
        state.LastAutoUpgradeYear = slotUsed ? openingYear : 0;
        if (!slotUsed) state.LastAutoUpgradeMonth = 0;
    }

    private bool ValidPractice()
    {
        if (Practice is not { } state) return true;
        if (state.Year < 0 || state.LastSettledMonth is < 0 or > 12 || state.Year == 0 && state.LastSettledMonth != 0 ||
            state.PendingWorkMonth < -1 || state.LastAutoUpgradeYear < 0 ||
            state.LastAutoUpgradeYear > state.Year || state.LastAutoUpgradeMonth is < 0 or > 12 ||
            (state.LastAutoUpgradeYear == 0) != (state.LastAutoUpgradeMonth == 0) ||
            state.ProductionCredit < 0 || state.ProductionCredit > Cost(Production) ||
            state.CreativityCredit < 0 || state.CreativityCredit > Cost(Creativity) ||
            state.PremisesCredit < 0 || state.PremisesCredit > Cost(Premises) || state.Work == null || state.PendingWork == null)
            return false;
        foreach (var (id, work) in state.Work)
            if (!TryGetBranch(id, out _) || !double.IsFinite(work) || work is < 0 or > MaximumAnnualWork) return false;
        foreach (var (id, work) in state.PendingWork)
            if (state.PendingWorkMonth < 0 || !TryGetBranch(id, out _) || !double.IsFinite(work) || work is < 0 or > MaximumMonthlyWork) return false;
        return true;
    }

    internal static StudioLegacy Read(JsonElement root)
    {
        if (!root.TryGetProperty("studioLegacy", out var value)) return new();
        var legacy = value.Deserialize<StudioLegacy>();
        if (legacy == null || !double.IsFinite(legacy.PlaySeconds) || legacy.PlaySeconds is < 0 or > TotalCost * SecondsPerPoint ||
            legacy.Generation < 1)
            throw new JsonException("Invalid studio talent tree");
        foreach (Branch branch in Branches)
            if (legacy.Rank(branch) is < 0 or > MaxRank)
                throw new JsonException("Invalid studio talent tree rank");
        if (!legacy.ValidPractice() || legacy.Available < 0)
            throw new JsonException("Invalid studio talent practice or point balance");
        return legacy;
    }
}
