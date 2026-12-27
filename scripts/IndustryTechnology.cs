using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Godot;
using ResearchPortfolio;

public partial class IndustryCampaignData
{
    public IndustryTechnologyState Technology { get; set; } = new();
}

public partial class GameManager
{
    public IndustryTechnologyState IndustryTech {
        get {
            var tech = Industry.Technology ??= new();
            tech.World = WorldTechnology;
            tech.ReadPublishedCompiler ??= () => PublishedCompilerAvailable;
            tech.ReadPortfolioShare ??= area => ResearchNumber(ReadCurrentPortfolio().Policy.Domains
                .First(share => share.DomainId == PortfolioDomain(area)).Share);
            tech.ChangePortfolioPriority ??= ChangeLegacyResearchAllocation;
            return tech;
        }
    }
}

public sealed record SuspendedTechnologyRoute(int StartedMonth, int EarnedMonths, double? RemainingWork, double? SignedWork);

public sealed record IndustryTechDecision(string ProposalId, string RouteId, int StartedMonth, int CompletedMonth);
public sealed record IndustryTechSample(int Month, double Player, double Historical, double Rival, double GainPerThousand);
public sealed record IndustryTechContract(int Generation, bool Frontier, int StartedMonth, double LicensedPerformance, string Buyer = "", double BuyerTarget = 0, double LicensedSdk = 0)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? BuyerCompanyId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int TermMonths { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double MonthlyFee { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Exclusive { get; init; }
}
public sealed record IndustryFrontierInvestment(int Month, double Architecture, double Process, double Compiler);
public sealed record IndustryTechShipment(int Month, double Frontier);

public sealed partial class IndustryTechnologyState
{
    // Inherited industry capabilities precede the founder. Decisions are reserved for player projects.
    // The shared technology catalog includes building_transport as field 20 (building access and lifts).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int FoundingWallCount { get; set; }
    [JsonIgnore] internal int HistoryOffset { get; set; }
    private bool InheritedWall(string id) => FoundingWallCount > 0 && TechRoadmap.Walls.Take(FoundingWallCount).Any(w => w.Id == id);

    internal void InitializeHistoricalStart(StudioCalendar calendar)
    {
        HistoryOffset = calendar.HistoryMonth(0);
        FoundingWallCount = TechRoadmap.Walls.TakeWhile(wall =>
            World?.FirstEvidence("industry.wall." + wall.Id)?.Kind == WorldTechEvidenceKind.Snapshot).Count();
        if (FoundingWallCount == 0) return;
        ArchitecturePerformance = RivalPerformance = CeilingFor(FoundingWallCount) * .48;
        if (InheritedWall("assembly")) AssemblyPercent = 0;
    }
    internal void ValidateHistoricalStart()
    {
        if (FoundingWallCount < 0 || FoundingWallCount > TechRoadmap.Walls.Length ||
            Decisions.Any(d => InheritedWall(d.ProposalId)) || ActiveRouteId.Length > 0 &&
            TechRoadmap.ByRoute.TryGetValue(ActiveRouteId, out var active) && InheritedWall(active.Id))
            throw new System.Text.Json.JsonException("Invalid industry Technology.FoundingWallCount or overlapping research");
        if (SignedRoutePortfolioWork is double signed && (!double.IsFinite(signed) || signed <= 0 ||
            RoutePortfolioWork is not double remaining || remaining > signed))
            throw new System.Text.Json.JsonException("Invalid industry Technology.SignedRoutePortfolioWork");
        if (RouteEarnedMonths < 0 || RouteEarnedMonths > (TechRoadmap.Route(ActiveRouteId)?.Months ?? 0) ||
            SuspendedRoutes?.Any(entry => TechRoadmap.Route(entry.Key) is not { } route || entry.Key == ActiveRouteId ||
                entry.Value == null || entry.Value.StartedMonth < 0 || entry.Value.StartedMonth > LastSettledMonth ||
                entry.Value.EarnedMonths < 0 || entry.Value.EarnedMonths > route.Months ||
                entry.Value.RemainingWork is double work && (!double.IsFinite(work) || work < 0) ||
                entry.Value.SignedWork is double initial && (!double.IsFinite(initial) || initial <= 0 ||
                    entry.Value.RemainingWork is not double pending || pending > initial)) == true)
            throw new System.Text.Json.JsonException("Invalid suspended technology route.");
        if (DraftAssemblyMix?.Values.Any(percent => percent is < 0 or > 100 || percent % 10 != 0) == true)
            throw new System.Text.Json.JsonException("Invalid draft assembly ratio.");
        if (GenerationLicenses?.Any(contract => contract == null || contract.Generation < 1 || contract.StartedMonth < 0 ||
                contract.StartedMonth > LastSettledMonth || contract.TermMonths <= 0 || !double.IsFinite(contract.MonthlyFee) || contract.MonthlyFee <= 0 ||
                contract.BuyerCompanyId is not > 0 || !double.IsFinite(contract.BuyerTarget) || contract.BuyerTarget <= 0 ||
                !double.IsFinite(contract.LicensedPerformance) || contract.LicensedPerformance <= 0 || !double.IsFinite(contract.LicensedSdk)) == true ||
            GenerationLicenses?.GroupBy(contract => contract.Generation).Any(group => group.Count() > 1 &&
                (group.Any(c => c.Exclusive) || group.DistinctBy(c => c.BuyerCompanyId).Count() != group.Count())) == true)
            throw new System.Text.Json.JsonException("Invalid negotiated generation license.");
    }

    // Durable inputs and receipts. All derived figures below are recalculated on load.
    [JsonIgnore] internal double FrontierCeilingFactor { get; set; } = 1;
    public int LastSettledMonth { get; set; }
    public double ArchitecturePerformance { get; set; } = 16;
    public Dictionary<string, double> RivalDefects { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<int, double> ObservedFoundryStarts { get; set; } = new();
    public Dictionary<int, int> FirstSharedProduction { get; set; } = new();
    public Dictionary<string, double> DepartedProcessShare { get; set; } = new(StringComparer.Ordinal);
    public double ProcessMaturity { get; set; }
    public double CompilerMaturity { get; set; }
    public int AssemblyPercent { get; set; } = 100;
    public List<IndustryFrontierInvestment> RecentFunding { get; set; } = new();
    public int MonthlyFunding { get; set; }
    public string ResearchFocus { get; set; } = "balanced";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string SecondaryResearchFocus { get; set; }
    [JsonIgnore] internal Func<string, double> ReadPortfolioShare { get; set; }
    [JsonIgnore] internal Action<string, bool> ChangePortfolioPriority { get; set; }
    public string ActiveRouteId { get; set; } = "";
    public int RouteStartedMonth { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int RouteEarnedMonths { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, SuspendedTechnologyRoute> SuspendedRoutes { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? RoutePortfolioWork { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? SignedRoutePortfolioWork { get; set; }
    internal double RoutePortfolioProgress(TechRoute route, double outstanding) =>
        Math.Clamp(1 - outstanding / (SignedRoutePortfolioWork ?? route.Months * TechRoadmap.Balance.BudgetUnit), 0, 1);
    public List<IndustryTechDecision> Decisions { get; set; } = new();
    public List<IndustryTechSample> PerformanceHistory { get; set; } = new();
    public double RivalPerformance { get; set; } = 16;
    public IndustryTechContract License { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IndustryTechContract> GenerationLicenses { get; set; }
    public int LastLicensedGeneration { get; set; }
    public double TotalRoyalties { get; set; }
    public long ShippedUnits { get; set; }
    public long ManufacturedUnits { get; set; }
    public int ToolchainFlagships { get; set; }
    public HashSet<string> ToolchainReleaseIds { get; set; } = new(StringComparer.Ordinal);
    public List<IndustryTechShipment> PendingReverseEngineering { get; set; } = new();
    public int LastExposedGeneration { get; set; }
    public long AdvancedUnits { get; set; }
    public Dictionary<int, long> ObservedProductUnits { get; set; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int InfrastructureLeadMonths { get; set; }
    public int LastPortfolioCharge { get; set; }
    public string LastAnnouncedProposal { get; set; } = "";

    // Resolving the cartridge cost wall advances the research roadmap. Only a qualified core advances the hardware.
    [JsonIgnore] public int Generation => HasCompanyWideCore ? Math.Max(2, 1 + WallsCleared) : 1;
    [JsonIgnore] internal bool BankingWithoutWideCore => HasRoute("bank") && !HasCompanyWideCore;
    // Reconstruct the engineering generation of a previously signed project at its signing month.
    internal int HardwareGenerationAt(int month) => Decisions.Any(d => d.RouteId == "bank" && d.CompletedMonth <= month) &&
        !Decisions.Any(d => d.RouteId == "wide_after_bank" && d.CompletedMonth <= month) ? 1 :
        1 + FoundingWallCount + Decisions.Count(d => d.CompletedMonth <= month && TechRoadmap.WallIds.Contains(d.ProposalId));
    [JsonIgnore] public double PerformanceCeiling => CeilingFor(WallsCleared) * FrontierCeilingFactor;
    [JsonIgnore] public double WallProgress => Math.Clamp(ArchitecturePerformance / PerformanceCeiling, 0, 1);
    private TechProposal NextCompanyWall => TechRoadmap.Walls.FirstOrDefault(wall => !CompanyWall(wall));
    internal double ArchitectureGain(double effort, int month)
    {
        var balance = TechRoadmap.Balance;
        double ceiling = PerformanceCeiling;
        double headroom = Math.Max(0, 1 - ArchitecturePerformance / ceiling);
        double difficulty = IndustryFrontierResearch.ArchitectureWallDifficulty(World, NextCompanyWall, month);
        return ceiling * balance.BaselineRate / balance.ArchitectureGrowthMonths * effort *
            Math.Pow(headroom, balance.WallDamping) / difficulty;
    }
    [JsonIgnore] public string NextWallId => NextCompanyWall?.Id ?? "";
    [JsonIgnore] public string ActiveWallId => NextCompanyWall is { } wall && WallProgress >= wall.Threshold ? wall.Id : "";
    // Query the same live receipts as OS publication, including in project quote previews.
    [JsonIgnore] internal Func<bool> ReadPublishedCompiler { get; set; }
    [JsonIgnore] public bool CompilerAvailable => ReadPublishedCompiler?.Invoke() == true;
    internal bool CompilerTrialActive => ActiveRouteId == "compiler";
    // Prior engineering practice affects monthly learning only.
    private bool HasCompilerPractice => CompilerAvailable || CompilerTrialActive ||
        HasRoute("compiler") || HasRoute("disc") || HasRoute("risc") || ActiveWallId == "assembly";
    [JsonIgnore] public double CompilerLoss => Math.Max(TechRoadmap.Balance.CompilerLossFloor, TechRoadmap.Balance.CompilerInitialLoss - .00355 * CompilerMaturity);
    [JsonIgnore] public double AssemblyRatio => CompilerAvailable ? Math.Clamp(AssemblyPercent / 100.0, 0, 1) : 1;
    [JsonIgnore] public double EffectivePerformance => ArchitecturePerformance * ComputeFactor(AssemblyRatio);
    [JsonIgnore] public double HistoricalPerformance => HistoryAt(HistoryOffset + LastSettledMonth);
    [JsonIgnore] public int HistoricalGeneration => HistoricalGenerationAt(LastSettledMonth);
    internal int HistoricalGenerationAt(int campaignMonth) => 1 + HistoricalWallCount(HistoryOffset + campaignMonth);
    [JsonIgnore] public int GenerationLead => Generation - HistoricalGeneration;
    [JsonIgnore] public double DevelopmentSpeedMultiplier => SpeedFor(AssemblyRatio);
    [JsonIgnore] public double PortingCostMultiplier => PortingCostFor(SdkEase);
    internal double PortingCostFor(double sdk) => (1 - .72 * (1 - AssemblyRatio) * sdk) * Impact(TechMetric.Port) * (GraphicsApiFragmented ? 1.6 : 1) * (DriverMigration ? 1.35 : 1);
    [JsonIgnore] public double BugRateMultiplier => (1 - .45 * (1 - AssemblyRatio) * SdkEase) * Impact(TechMetric.Bugs);
    [JsonIgnore] public double SdkEase => SdkFromCompiler(CompilerMaturity, Impact(TechMetric.Sdk));
    internal static double SdkFromCompiler(double maturity, double routeFactor) =>
        Math.Clamp((.1 + maturity / 125) * routeFactor, .05, 1);

    internal static double AdvanceCompiler(double maturity, bool hasPractice, double effort) =>
        Math.Min(100, maturity + (hasPractice ? .23 : .035) * effort * (1 - maturity / 105));
    [JsonIgnore] public double EcosystemRetentionMultiplier => Impact(TechMetric.Retention) * (.85 + .3 * SdkEase) * (GraphicsApiFragmented ? .78 : 1) * (DriverMigration ? .75 : 1);
    [JsonIgnore] public double AddressWindowKB => AddressableMemoryKB;
    [JsonIgnore] public double GeometryThroughput => WallsCleared == 2 ? Math.Min(1, .8 / Math.Max(.8, WallProgress)) : 1;
    [JsonIgnore] public double ClockGHz => Math.Min(4, .004 * Math.Pow(6, Math.Min(3, WallsCleared)) * (1 + 5 * WallProgress));
    internal bool GraphicsApiFragmented => AtOsWall("graphics_api") && !HasClearedWall("graphics_api");
    internal bool DriverMigration => Decisions.Any(d => d.RouteId == "kernel64" && LastSettledMonth - d.CompletedMonth < 24);
    private bool AtOsWall(string id)
    {
        var review = TechRoadmap.Reviews.First(r => r.Id == id);
        return WallsCleared > review.Stage || WallsCleared == review.Stage && WallProgress >= review.Threshold;
    }
    internal const double FourGiBInKB = 4 * 1024 * 1024;
    internal const double EightBitWindowKB = 64;
    internal static double GenerationMemoryKB(int architecture)
    {
        double physical = HardwareEngineeringBalance.Get("ramBaseMb") * 1024 * Math.Pow(8, architecture - 1);
        return architecture >= 6 ? Math.Max(FourGiBInKB, physical) : physical;
    }
    internal static double AddressLimitKB(int architecture, bool wideKernel) => architecture == 1 ? EightBitWindowKB :
        wideKernel ? double.PositiveInfinity : FourGiBInKB;
    [JsonIgnore] public double AddressableMemoryKB {
        get {
            if (Generation == 1) return Math.Min(EightBitWindowKB, GenerationMemoryKB(Generation));
            double physical = GenerationMemoryKB(Generation) * Impact(TechMetric.Memory);
            if (AtOsWall("address64")) physical = Math.Max(physical, FourGiBInKB * (1 + WallProgress));
            return Available("kernel64") ? physical : Math.Min(FourGiBInKB, physical);
        }
    }
    [JsonIgnore] public double UsableMemoryKB => AddressableMemoryKB * (1 - (1 - AssemblyRatio) * CompilerLoss);
    [JsonIgnore] public double ComputeBudgetMultiplier => Math.Sqrt(ArchitecturePerformance / 16) * ComputeFactor(AssemblyRatio);
    [JsonIgnore] public double StorageBudgetMultiplier => Math.Pow(AddressableMemoryKB / EightBitWindowKB, .16) * (1 - (1 - AssemblyRatio) * CompilerLoss) * Impact(TechMetric.Storage) * Math.Pow(StorageBandwidthMultiplier / Math.Pow(1.5, Generation - 1), .5);
    [JsonIgnore] public double ComplexityBudgetMultiplier => (WallsCleared == 1 ? Math.Min(1.35, DevelopmentSpeedMultiplier) : DevelopmentSpeedMultiplier) *
        (1 + .14 * (Generation - 1)) * Impact(TechMetric.Complexity);
    [JsonIgnore] public double BomCostMultiplier => (1 + .12 * (Generation - 1)) / (1 + .024 * ProcessMaturity) * Impact(TechMetric.Bom) *
        (WallsCleared is 1 or 5 ? 1 + .35 * WallPressure : 1);
    [JsonIgnore] public double HeatMultiplier => (1 + .18 * (Generation - 1)) / (1 + .014 * ProcessMaturity) * Impact(TechMetric.Heat) *
        (WallsCleared is 3 or 5 ? 1 + .50 * WallPressure : 1);
    [JsonIgnore] public double YieldMultiplier => (1 + ProcessMaturity / 280) * Impact(TechMetric.Yield);
    [JsonIgnore] internal double CartridgeMapperStorageFactor => ImplementedRoute("bank") ? RouteFactor("bank", TechMetric.Storage) : 1;
    [JsonIgnore] internal double CartridgeMapperBomFactor => ImplementedRoute("bank") ? RouteFactor("bank", TechMetric.Bom) : 1;
    private static double RouteFactor(string routeId, TechMetric metric) =>
        1 + (TechRoadmap.Route(routeId)?.Effects.FirstOrDefault(e => e.Metric == metric)?.Percent ?? 0) / 100.0;
    [JsonIgnore] public double StorageBandwidthMultiplier => Math.Pow(1.5, Generation - 1) * Impact(TechMetric.Bandwidth) / (WallsCleared == 4 ? 1 + .60 * WallPressure : 1);
    [JsonIgnore] public int RemainingRouteMonths => TechRoadmap.Route(ActiveRouteId) is { } route ? Math.Max(0, RouteStartedMonth + route.Months - LastSettledMonth - RouteEarnedMonths) : 0;

    private double WallPressure => Math.Clamp((WallProgress - .65) / .35, 0, 1);
    internal int ResearchPriorityCount => TechRoadmap.Focuses.Count(HasResearchPriority);
    internal bool HasResearchPriority(string area) => ResearchShare(area) > 0;
    internal bool ValidResearchPriorities => ResearchFocus == "balanced" ? SecondaryResearchFocus == null :
        TechRoadmap.Focuses.Contains(ResearchFocus) && (SecondaryResearchFocus == null ||
        SecondaryResearchFocus != ResearchFocus && TechRoadmap.Focuses.Contains(SecondaryResearchFocus));

    internal void SetResearchPriority(string area, bool selected)
    {
        if (TechRoadmap.Focuses.Contains(area)) ChangePortfolioPriority?.Invoke(area, selected);
    }

    public double ResearchShare(string area) => TechRoadmap.Focuses.Contains(area)
        ? ReadPortfolioShare?.Invoke(area) ?? 1d / TechRoadmap.Focuses.Length : 0;
    public bool HasClearedWall(string wallId) => Available("industry.wall." + wallId);
    public bool HasRoute(string routeId) => Holds(TechRoadmap.DisplayRoute(routeId));
    public double ComputeFactor(double assemblyRatio) => (1 - (1 - Math.Clamp(assemblyRatio, 0, 1)) * CompilerLoss) * Impact(TechMetric.Compute) * GeometryThroughput *
        (HasRoute("multicore") ? .75 + .25 * SdkEase : 1);
    public double SpeedFor(double assemblyRatio) => (1 + (1 - Math.Clamp(assemblyRatio, 0, 1)) * (CompilerLoss <= TechRoadmap.Balance.CompilerSpeedThreshold ? 1.25 : .65)) * Impact(TechMetric.Speed);

    private bool ImplementedRoute(string id) => HasRoute(id) && Decisions.Any(d => d.RouteId == id);

    private double Impact(TechMetric metric)
    {
        double factor = 1;
        foreach (var decision in Decisions)
            if (HasRoute(decision.RouteId) && TechRoadmap.Route(decision.RouteId) is { } route)
                foreach (var effect in route.Effects)
                    if (effect.Metric == metric) factor *= 1 + effect.Percent / 100.0;
        return factor;
    }

    internal static double CeilingFor(int completed) => TechRoadmap.Balance.InitialCeiling * Math.Pow(TechRoadmap.Balance.CeilingGrowth, completed);
    // Benchmarks share one history epoch across careers. A scenario may place its first wall before that epoch.
    private static int FirstResearchYear => TechRoadmap.Walls.Length == 0 ? StudioCalendar.NewStartYear :
        Math.Min(StudioCalendar.NewStartYear, TechRoadmap.Walls[0].Benchmark - 1);
    private static int BenchmarkMonth(int year) => (year - StudioCalendar.NewStartYear) * 12;
    internal static int HistoricalWallCount(int month) => TechRoadmap.Walls.Count(w => month >= BenchmarkMonth(w.Benchmark));
    internal static double HistoryAt(int month)
    {
        int stage = HistoricalWallCount(month);
        int start = BenchmarkMonth(stage == 0 ? FirstResearchYear : TechRoadmap.Walls[stage - 1].Benchmark);
        int end = stage == TechRoadmap.Walls.Length ? start + 108 : BenchmarkMonth(TechRoadmap.Walls[stage].Benchmark);
        double initial = stage == 0 ? .25 : .48;
        double elapsed = Math.Max(0, month - start) / (double)(end - start);
        return CeilingFor(stage) * (1 - 1 / (1 / (1 - initial) + 6.5 * elapsed));
    }
}

public sealed partial class IndustryTechnologyState
{
    internal IEnumerable<TechProposal> Proposals()
    {
        // A rival can supply the prerequisites. The player still has to qualify a personal route.
        var walls = TechRoadmap.Walls;
        // A snapshot can document the direct prerequisite without recording earlier inventions.
        bool CanPropose(TechProposal proposal) => proposal.Stage >= 0 && proposal.Stage <= walls.Length &&
            (proposal.Stage == 0 || HasClearedWall(walls[proposal.Stage - 1].Id)) &&
            (proposal.Stage < walls.Length && HasClearedWall(walls[proposal.Stage].Id) || WallProgress >= proposal.Threshold) &&
            !OpeningImplementation(proposal.Id) && !Decisions.Any(d => d.ProposalId == proposal.Id);
        foreach (var wall in TechRoadmap.Walls)
            if (CanPropose(wall)) yield return wall;
        foreach (var review in TechRoadmap.Reviews)
            if ((review.Id != "wide_core" || BankingWithoutWideCore) && CanPropose(review)) yield return review;
    }

    internal int PrototypeCost(TechRoute route)
    {
        if (route.Id != "risc" || !(HasRoute("registers") || HasRoute("targets"))) return route.Cost;
        // A proven compiler backend lets architects reuse code generation when designing the instruction set.
        double reusable = TechRoadmap.Balance.RiscBackendCostShare * Math.Clamp(CompilerMaturity / 100, 0, 1);
        return (int)Math.Round(route.Cost * (1 - reusable));
    }

    internal bool StartRoute(string id, int month, Func<int, bool> pay)
    {
        var route = TechRoadmap.Route(id);
        if (route == null || ActiveRouteId.Length != 0 || month != LastSettledMonth || !RoutePrerequisitesAvailable(route) ||
            !Proposals().Contains(TechRoadmap.ByRoute[id]) ||
            SuspendedRoutes?.ContainsKey(id) != true && !pay(PrototypeCost(route))) return false;
        ActiveRouteId = id;
        RouteStartedMonth = month;
        if (SuspendedRoutes?.Remove(id, out var saved) == true)
        {
            RouteEarnedMonths = saved.EarnedMonths;
            RoutePortfolioWork = saved.RemainingWork;
            SignedRoutePortfolioWork = saved.SignedWork;
            if (saved.RemainingWork.HasValue) RouteStartedMonth = saved.StartedMonth;
        }
        return true;
    }

    internal bool SuspendRoute(string id, int month)
    {
        if (month != LastSettledMonth || id != ActiveRouteId || TechRoadmap.Route(id) is not { } route) return false;
        SuspendedRoutes ??= new(StringComparer.Ordinal);
        SuspendedRoutes[id] = new(RouteStartedMonth, route.Months - RemainingRouteMonths, RoutePortfolioWork, SignedRoutePortfolioWork);
        ActiveRouteId = "";
        RouteEarnedMonths = 0;
        RoutePortfolioWork = SignedRoutePortfolioWork = null;
        return true;
    }

    internal bool StartLicense(bool frontier, int month, string buyer, double buyerScale, int companyId)
    {
        int offered = Generation - (frontier ? 0 : 1);
        if (companyId <= 0 || License != null || !CanLicenseGeneration(frontier) || month != LastSettledMonth) return false;
        double performance = EffectivePerformance;
        if (!frontier)
        {
            double priorCeiling = CeilingFor(offered - 1) * ComputeFactor(AssemblyRatio);
            performance = Math.Min(priorCeiling, performance / Math.Sqrt(TechRoadmap.Balance.CeilingGrowth));
        }
        double target = performance * buyerScale;
        if (!(performance > 0 && target > 0 && double.IsFinite(target))) return false;
        License = new(offered, frontier, month, performance, buyer, target, SdkEase * (frontier ? 1 : .75)) { BuyerCompanyId = companyId };
        LastLicensedGeneration = offered;
        return true;
    }

    internal static int Royalty(int generation, bool frontier) => generation * (frontier ? 3600 : 1900);
    internal static int ContractMonths(bool frontier) => frontier ? 72 : 96;

    internal const int ManufacturingLearningLot = 1_000_000;

    internal static int CommercialLead(int architecture, int month) =>
        Math.Max(0, architecture - (HistoricalWallCount(month) + 1));

    internal void RecordProduction(int units, int architecture)
    {
        if (units <= 0) return;
        long previousLots = ManufacturedUnits / ManufacturingLearningLot;
        ManufacturedUnits += Math.Min(units, long.MaxValue - ManufacturedUnits);
        ProcessMaturity = Math.Min(100, ProcessMaturity + 5.0 * (ManufacturedUnits / ManufacturingLearningLot - previousLots));
        if (architecture > 1) AdvancedUnits += Math.Min(units, long.MaxValue - AdvancedUnits);
    }

    internal void ObserveShipments(long total, int generationOnSale, int month, double? architectureVisibility = null)
    {
        if (total <= ShippedUnits) return;
        ShippedUnits = total;
        if (generationOnSale <= 1 || generationOnSale < Generation || LastExposedGeneration >= Generation) return;
        LastExposedGeneration = Generation;
        PendingReverseEngineering.Add(new(month + TechRoadmap.Balance.ReverseEngineeringMonths,
            IndustryFrontierResearch.TeardownTarget(RivalPerformance, ArchitecturePerformance, architectureVisibility ?? 0)));
    }

    internal void ObserveToolchainReleases(int count)
    {
        if (count <= ToolchainFlagships) return;
        int batches = count / 3 - ToolchainFlagships / 3;
        CompilerMaturity = Math.Min(100, CompilerMaturity + 4 * batches);
        ToolchainFlagships = count;
    }

    private static double CloseLicensedGap(double actual, double target, bool frontier) =>
        actual + Math.Max(0, target - actual) * (frontier ? .045 : .012);

    internal static double ApplyLicensedTechnology(IndustryRivalFirm buyer, IndustryTechContract license)
    {
        buyer.Performance = CloseLicensedGap(buyer.Performance, license.BuyerTarget, license.Frontier);
        buyer.Sdk = CloseLicensedGap(buyer.Sdk, license.LicensedSdk, license.Frontier);
        return license.BuyerTarget > 0 ? buyer.Performance * (license.LicensedPerformance / license.BuyerTarget) : 0;
    }

    internal void AdvanceMonth(int month, Func<int, bool> fund, Func<IndustryTechContract, double, double?> settleLicense, Action<IndustryTechDecision> completed,
        double governanceArchitecture = 0, double governanceProcess = 0, double governanceCompiler = 0,
        double researchFactor = 1, double labInfra = 0,
        ResearchClose portfolio = null, Func<string, double> laneEffort = null, string routeDomain = null,
        bool renewNegotiatedLicenses = false)
    {
        if (month != LastSettledMonth + 1) return;
        int stage = WallsCleared;
        double old = ArchitecturePerformance;
        IndustryFrontierInvestment funding;
        if (portfolio == null) {
            // Kept for standalone consumers of the original technology simulator. Career months pass a posted portfolio.
            int commitment = TechRoadmap.FundingLevels.Contains(MonthlyFunding) ? MonthlyFunding : 0;
            LastPortfolioCharge = commitment > 0 && fund(commitment) ? commitment : 0;
            funding = new(month,LastPortfolioCharge*ResearchShare("architecture")+Math.Max(0,governanceArchitecture),
                LastPortfolioCharge*ResearchShare("process")+Math.Max(0,governanceProcess),
                LastPortfolioCharge*ResearchShare("compiler")+Math.Max(0,governanceCompiler));
        } else {
            LastPortfolioCharge = (int)Math.Min(int.MaxValue,portfolio.PortfolioPaid);
            double Paid(string domain) {
                var row=portfolio.Domains.First(d=>d.DomainId==domain);
                return row.PortfolioPaid + GameManager.ResearchNumber(row.GrantPaid);
            }
            funding = new(month,Paid("processor_architecture"),Paid("process_technology"),Paid("compilers_and_development_tools"));
        }
        RecentFunding.RemoveAll(r => r.Month <= month - 36);
        RecentFunding.Add(funding);
        double Effort(double released) => researchFactor * (Math.Pow(1 + released / TechRoadmap.Balance.BudgetUnit,
            TechRoadmap.Balance.BudgetExponent) - (portfolio == null ? 0 : 1));
        double architectureWork = portfolio == null ? funding.Architecture : laneEffort("architecture");
        double processWork = portfolio == null ? funding.Process : laneEffort("process");
        double compilerWork = portfolio == null ? funding.Compiler : laneEffort("compiler");
        ArchitecturePerformance = Math.Min(PerformanceCeiling, old + ArchitectureGain((1 + labInfra) * Effort(architectureWork), month));
        ProcessMaturity = Math.Min(100, ProcessMaturity + .14 * Effort(processWork) * (1 - ProcessMaturity / 105));
        CompilerMaturity = AdvanceCompiler(CompilerMaturity, HasCompilerPractice, Effort(compilerWork));
        LastSettledMonth = month;
        if (RoutePortfolioWork is double remaining && portfolio != null && routeDomain != null) {
            var row = portfolio.Domains.FirstOrDefault(d=>d.DomainId==routeDomain);
            if (row != null) RoutePortfolioWork = Math.Max(0,remaining-GameManager.ResearchNumber(row.EffectiveInvestment));
        }
        if (TechRoadmap.Route(ActiveRouteId) is { } route && (RoutePortfolioWork is double outstanding
                ? outstanding <= 0 : RemainingRouteMonths == 0))
        {
            var proposal = TechRoadmap.ByRoute[route.Id];
            var decision = new IndustryTechDecision(proposal.Id, route.Id, RouteStartedMonth, month);
            Decisions.Add(decision);
            completed(decision);
            if (TechRoadmap.WallIds.Contains(proposal.Id) && route.Id != "bank" || route.Id == "wide_after_bank")
                ArchitecturePerformance = Math.Max(ArchitecturePerformance, PerformanceCeiling * TechRoadmap.Balance.BreakthroughFloor);
            if (route.Id == "compiler") { CompilerMaturity = Math.Min(100, CompilerMaturity + 12); AssemblyPercent = 0; }
            if (route.Id == "risc") CompilerMaturity = Math.Max(0, CompilerMaturity - 8);
            ActiveRouteId = "";
            RouteEarnedMonths = 0;
            RoutePortfolioWork = null;
            SignedRoutePortfolioWork = null;
        }
        foreach (var exposure in PendingReverseEngineering.Where(x => x.Month <= month)) RivalPerformance = Math.Max(RivalPerformance, exposure.Frontier);
        PendingReverseEngineering.RemoveAll(x => x.Month <= month);
        if (License is { } license)
        {
            int term = ContractMonths(license.Frontier);
            int age = month - license.StartedMonth;
            int fee = Royalty(license.Generation, license.Frontier);
            // The buyer progressively substitutes its own silicon/toolchain over the final two years.
            if (age > term - 24) fee = fee * Math.Max(0, term - age) / 24;
            if (age > 0 && fee > 0 && settleLicense?.Invoke(license, fee) is double performance)
            {
                TotalRoyalties += fee;
                RivalPerformance = Math.Max(RivalPerformance, performance);
            }
            if (age >= term) License = null;
        }
        if (GenerationLicenses is { Count: > 0 })
        {
            for (int i = 0; i < GenerationLicenses.Count; i++)
            {
                var contract = GenerationLicenses[i];
                int age = month - contract.StartedMonth;
                if (age <= 0 || age > contract.TermMonths || settleLicense?.Invoke(contract, contract.MonthlyFee) is not double performance)
                    continue;
                TotalRoyalties += contract.MonthlyFee;
                RivalPerformance = Math.Max(RivalPerformance, performance);
                // The final invoice closes the old term. The replacement starts billing next close.
                if (renewNegotiatedLicenses && age == contract.TermMonths)
                    GenerationLicenses[i] = contract with { StartedMonth = month };
            }
            GenerationLicenses.RemoveAll(contract => month - contract.StartedMonth >= contract.TermMonths);
        }
        if (month % 3 == 0 || stage != WallsCleared)
        {
            double paid = portfolio == null ? LastPortfolioCharge + governanceArchitecture + governanceProcess + governanceCompiler :
                portfolio.PortfolioPaid + portfolio.Domains.Sum(d=>GameManager.ResearchNumber(d.GrantPaid));
            double gain = paid > 0 ? (ArchitecturePerformance - old) * 1000 / paid : 0;
            PerformanceHistory.Add(new(month, EffectivePerformance, HistoricalPerformance, RivalPerformance, gain));
            if (PerformanceHistory.Count > 400) PerformanceHistory.RemoveAt(0);
        }
    }
}

public partial class GameManager
{
    // Called when finished hardware enters inventory: paid factory output or an accepted foundry delivery.
    private void RecordIndustryTechnologyProduction(IndustryHardwareBlueprint blueprint, int units) =>
        IndustryTech.RecordProduction(units, blueprint.Architecture);

    // Only genuine market shipments expose a shipped design to reverse engineering.
    internal void RecordIndustryTechnologyShipments(long cumulativeUnits, int highestShippingGeneration)
    {
        var tech = IndustryTech;
        if (cumulativeUnits <= tech.ShippedUnits) return;
        var products = Industry.Hardware.Products;
        int highestNew = 0;
        double visibility = 0;
        foreach (var product in products)
        {
            long increase = product.ShippedUnits - tech.ObservedProductUnits.GetValueOrDefault(product.Id);
            if (increase <= 0) continue;
            tech.ObservedProductUnits[product.Id] = product.ShippedUnits;
            if (product.Blueprint.Architecture < highestNew) continue;
            if (product.Blueprint.Architecture > highestNew) visibility = 0;
            highestNew = product.Blueprint.Architecture;
            visibility = Math.Max(visibility, RivalArchitectureVisibility(product.Blueprint, GameMonth));
        }
        tech.ObserveShipments(cumulativeUnits, Math.Min(highestNew, highestShippingGeneration), GameMonth, visibility);
    }

    // The delegated delivery callback calls this without an explicit player choice, including on route resumption.
    private bool IndustryRouteKernelReady(TechRoute route, bool playerSelected = false) =>
        playerSelected && IndustryTech.RoutePrerequisitesAvailable(route);

    private void AuthorizeIndustryRoute(TechRoute route, int month)
    {
        if (_closingMonth || ModDecisionReadOnly || _gameOver || month != GameMonth || !IndustryRouteKernelReady(route, playerSelected: true)) return;
        bool resuming = IndustryTech.SuspendedRoutes?.ContainsKey(route.Id) == true;
        if (!IndustryTech.StartRoute(route.Id,month,cost=>GovernanceCash>=cost && PayIndustryRoute(route,cost))) return;
        var proposal = TechRoadmap.ByRoute[route.Id];
        double difficulty = TechRoadmap.WallIds.Contains(proposal.Id)
            ? IndustryFrontierResearch.ArchitectureWallDifficulty(WorldTechnology, proposal, month) : 1;
        if (!resuming)
        {
            IndustryTech.RoutePortfolioWork = route.Months * TechRoadmap.Balance.BudgetUnit * difficulty;
            IndustryTech.SignedRoutePortfolioWork = difficulty == 1 ? null : IndustryTech.RoutePortfolioWork;
        }
        RecordIndustryMilestone("technology-order:" + proposal.Id, "industry.tech.order." + TechRoadmap.DisplayRoute(route.Id));
    }

    private void RecordIndustryQualification(IndustryTechDecision decision)
    {
        var evidence = IndustryRouteEvidence(decision);
        RecordIndustryEvidence(WorldTechnology, evidence);
        if (decision.ProposalId == "compat") CompletePortfolioEngineering(evidence[0], decision.RouteId);
        int insertion = Industry.Milestones.Count;
        RecordIndustryMilestone("technology:" + decision.ProposalId, "industry.tech.record." + TechRoadmap.DisplayRoute(decision.RouteId),
            CalendarYearAt(decision.CompletedMonth).ToString(), TechRoadmap.ByRoute[decision.RouteId].Benchmark.ToString());
        if (decision.CompletedMonth == GameMonth || Industry.Milestones.Count == insertion) return;
        // Catch-up settlement can finish a contract before the current month. Preserve the actual qualification date.
        var entry = Industry.Milestones[insertion] with { Month = decision.CompletedMonth };
        Industry.Milestones.RemoveAt(insertion);
        int next = Industry.Milestones.FindIndex(m => m.Month > entry.Month);
        Industry.Milestones.Insert(next < 0 ? Industry.Milestones.Count : next, entry);
    }

    private bool PayIndustryRoute(TechRoute route, int cost)
    {
        double before = _res.Money;
        if (!_res.SpendMoney(cost, "research", null, "industry.tech.tx.prototype")) return false;
        var proposal = TechRoadmap.ByRoute[route.Id];
        string area = proposal.Id switch {
            "integration" or "packaging" => "process",
            "graphics_api" or "address64" or "assembly" or "backend" or "debug" or "parallel" => "compiler",
            _ when route.Id is "chiplets" or "ssd" => "process",
            _ when route.Id is "procedural" or "upscale" => "compiler",
            _ => "architecture"
        };
        RecordIndustryInvestment(area, before - _res.Money);
        return true;
    }

    private double? ObservedRivalMarketPerformance(int month)
    {
        var sales = Industry.MarketDeviceSales;
        int last = sales.FindLastIndex(s => s.Month <= month && s.Units > 0 && s.Performance is > 0);
        if (last < 0) return null;
        int close = sales[last].Month;
        double weighted = 0;
        long units = 0;
        for (int i = last; i >= 0 && sales[i].Month == close; i--) {
            var sale = sales[i];
            if (sale.Units <= 0 || sale.Performance is not double performance || performance <= 0) continue;
            weighted += performance * sale.Units;
            units += sale.Units;
        }
        return units > 0 ? weighted / units : null;
    }

    private double? SettleGenerationLicense(IndustryTechContract license, double fee) => SettleGenerationLicense(license, fee, null);

    private double? SettleGenerationLicense(IndustryTechContract license, double fee, AIStudio seller)
    {
        // Older contracts have only the signing name. Bind once against the existing company register.
        // A missing party stays unresolved, even if another studio later takes its name.
        int company = license.BuyerCompanyId ?? CompetitorCompanyId(license.Buyer);
        if (seller == null && !license.BuyerCompanyId.HasValue) IndustryTech.License = license with { BuyerCompanyId = company };
        if (company <= 0 || company > Industry.CompanyRegister.Companies.Count ||
            !(license.BuyerTarget > 0 && license.LicensedPerformance > 0)) return null;
        string key = Industry.CompanyRegister.Companies[company - 1];
        var firm = MarketRivals.Firms.Find(f => IndustryReplay.StudioKey(f.Name) == key);
        if (firm == null || RivalStudio(firm.Name) is not { } buyer || buyer.FoundedMonth > license.StartedMonth) return null;
        if (seller == null) {
            if (!IndependentRival(firm) || !CanOfferRivalTechnology(buyer) || !CanPayGenerationLicense(buyer, fee)) return null;
            buyer.PostCash(-(float)fee, StudioCashKind.Royalty, RivalPlayer);
            _res.EarnMoney((float)fee, "engine_license", buyer.Name, "industry.tech.tx.royalty");
        } else {
            if (buyer == seller || !buyer.IsOperating || CourtFrozen(buyer.Name) || !double.IsFinite(fee) || fee <= 0 ||
                fee > CompetitorInvestmentCash(buyer) || (decimal)fee > buyer.Wallet.Available - (decimal)PopRules.ReservePerWorker * buyer.EmployeeCount)
                return null;
            decimal exact = (decimal)fee;
            buyer.PostCash(-fee, StudioCashKind.Royalty, seller.Name, exact: -exact);
            seller.PostCash(fee, StudioCashKind.Royalty, "architecture-license/" + buyer.Name, exact: exact);
            RecordStudioGross(seller, fee);
        }
        buyer.QuarterLicenseExpense += (float)fee;
        return IndustryTechnologyState.ApplyLicensedTechnology(firm, license);
    }

    private double TechnologyBudgetAt(string area, int month)
    {
        if (month == GameMonth) return IndustryBudgetInvestment(area);
        // Both annual appropriations and supplements release their effective amount across the remaining fiscal months.
        double funding = 0;
        foreach (var receipt in Gov.Receipts)
        {
            int months = 12 - receipt.Month % 12;
            if (receipt.Area == area && month > receipt.Month && month <= receipt.Month + months) funding += receipt.Effective / months;
        }
        return funding;
    }

    private void TickIndustryTechnology()
    {
        var tech = IndustryTech;
        if (tech.LastSettledMonth >= GameMonth) return;
        ResolveIndustryBuildProfiles();
        var flagships = _devMgr.ReleasedGameSources().Where(p => !tech.ToolchainReleaseIds.Contains(p.DesktopId) &&
            IsIndustryToolchainFlagship(p)).OrderBy(p => p.OriginalReleaseMonth).ThenBy(p => p.DesktopId, StringComparer.Ordinal).ToArray();
        int nextRelease = 0;
        for (int month = tech.LastSettledMonth + 1; month <= GameMonth; month++)
        {
            while (nextRelease < flagships.Length && flagships[nextRelease].OriginalReleaseMonth <= month)
                RecordIndustryToolchainRelease(flagships[nextRelease++]);
            bool observed = month == GameMonth;
            var activeRoute = TechRoadmap.Route(tech.ActiveRouteId);
            string routeDomain = activeRoute == null || tech.RoutePortfolioWork == null ? null : PortfolioRouteDomain(activeRoute);
            if (routeDomain != null && HasCurrentResearchPriority(routeDomain)) routeDomain = null;
            string ProductTarget(string domain) => observed && domain != routeDomain
                ? PlayerProductResearchTargets(domain).FirstOrDefault(p => AllowsResearchTarget(domain, p.Id)).Id : null;
            string language = ProductTarget(PortfolioTools);
            string system = ProductTarget(PortfolioOs);
            bool ProductDomain(string domain) => domain == PortfolioTools && language != null || domain == PortfolioOs && system != null;
            var portfolio = CloseResearchPortfolio(month, observed, language != null, system != null);
            var osTargets = PortfolioOsTargets(routeDomain);
            foreach (string domain in osTargets.Keys.Where(ProductDomain).ToArray()) osTargets.Remove(domain);
            bool StudioTarget(string domain) => domain != routeDomain && !ProductDomain(domain) && !osTargets.ContainsKey(domain) && !PrioritizeCooling(domain) &&
                _techMgr.NextPortfolioStudioResearch(domain).HasValue;
            var studioWork = portfolio.Domains.Where(d=>StudioTarget(d.DomainId)).Select(d=>d.DomainId).ToHashSet(StringComparer.Ordinal);
            var softwareTargets = portfolio.Domains.Where(d => d.DomainId != routeDomain && !ProductDomain(d.DomainId) && !osTargets.ContainsKey(d.DomainId) &&
                    !studioWork.Contains(d.DomainId) && !PrioritizeCooling(d.DomainId))
                .Select(d => (d.DomainId, Target: NextPortfolioSoftware(d.DomainId))).Where(d => d.Target != null)
                .ToDictionary(d => d.DomainId, d => d.Target, StringComparer.Ordinal);
            double Lane(string bucket) {
                string domain = PortfolioDomain(bucket);
                return !ProductDomain(domain) && !studioWork.Contains(domain) && !softwareTargets.ContainsKey(domain) && domain != routeDomain && !osTargets.ContainsKey(domain)
                    ? ResearchNumber(portfolio.Domains.First(d=>d.DomainId==domain).EffectiveInvestment) : 0;
            }
            // Specialized product work reserves part of the same close. Finish its
            // postings first so qualification binds to the posted allocation, not a quote.
            if (observed) {
                var productPayments = AdvancePlayerProductResearch(portfolio, language, system);
                portfolio = FinalizeF19PortfolioClose(portfolio, language != null ? productPayments.Language : null,
                    system != null ? productPayments.System : null, productPayments.WorkedDomains);
            }
            if (observed && routeDomain != null && TechRoadmap.ByRoute[activeRoute.Id].Id == "compat") {
                var allocation = portfolio.Domains.First(row => row.DomainId == routeDomain);
                FundPortfolioProject("industry.wall.compat", portfolio, allocation, activeRoute.Id, tech.RouteStartedMonth);
            }
            if (observed && routeDomain != null && portfolio.Domains.Any(d => d.DomainId == routeDomain && d.EffectiveInvestment.Numerator.Sign > 0))
                AttestPortfolioResearchers("industry.wall." + TechRoadmap.ByRoute[activeRoute.Id].Id, portfolio, routeDomain);
            // Only the observed close has the buyer's cash and eligibility for that month.
            tech.AdvanceMonth(month, _ => false, observed ? SettleGenerationLicense : null,
                RecordIndustryQualification,
                portfolio:portfolio,laneEffort:Lane,routeDomain:routeDomain,
                renewNegotiatedLicenses: observed && Industry.RenewGenerationLicense);
            if (observed) {
                if (routeDomain != "cooling" && !studioWork.Contains("cooling") && !osTargets.ContainsKey("cooling") && !softwareTargets.ContainsKey("cooling"))
                    AdvanceClimateResearch(month,ResearchNumber(portfolio.Domains.First(d=>d.DomainId=="cooling").EffectiveInvestment));
                foreach (var allocation in portfolio.Domains.Where(d => d.PortfolioPaid > 0 && !ProductDomain(d.DomainId)))
                    F21RecordResearch(null, $"portfolio/{allocation.DomainId}", allocation.PortfolioPaid);
                AdvancePortfolioSoftware(portfolio, softwareTargets);
                AdvancePortfolioProjects(portfolio,studioWork,osTargets);
                SettleIndustryProcessTransfer();
            }
        }
        // ScanIndustryAlerts publishes every current proposal and tracks its inbox key.
    }
}
