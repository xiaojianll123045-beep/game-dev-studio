using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

internal enum SoftwareCategory { Office, DeveloperTools, Media, SystemTools, BusinessManagement, Communications }
internal enum SoftwareTool { None, Debugger, BuildTool, VersionControl, IntegratedEnvironment }
internal enum SoftwareObsolescence { System, Format, Hardware }

internal sealed class SoftwareLinePlan
{
    public string LanguageId { get; set; } = "";
    public List<string> ReserveLanguageIds { get; set; } = new();
    public string EngineId { get; set; }
    public string EngineVersionId { get; set; }
    public F07EngineDeal F07EngineDeal { get; set; }
    public SoftwareTool Tool { get; set; }
    public double MinimumPerformance { get; set; }
    public double MinimumMemoryMb { get; set; }
    public bool F11Debugger { get; set; }
    public bool F11BuildTool { get; set; } = true;
    public bool F11VersionControl { get; set; } = true;
    public int F11LanguageMajor { get; set; } = 1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<B04ToolLanguage> B04ClientLanguages { get; set; }
    public int RequiredSystemPermission { get; set; }
    public int PriceBand { get; set; }
    public RegionalPriceTier RegionalPrice { get; set; } = RegionalPriceTier.Parity;
    public string FormatId { get; set; } = "";
    public double MainProjectWorkMultiplier { get; set; } = 1;
    public HashSet<string> ExtensionLanguages { get; set; } = new(StringComparer.Ordinal);
    public SoftwareChannelChoice ChannelChoice { get; set; }
    public Dictionary<string, SoftwareComplianceProject> ComplianceProjects { get; set; } = new(StringComparer.Ordinal);
    public HashSet<string> ComplianceRegions { get; set; } = new(StringComparer.Ordinal);
    public List<SoftwareSystemSupport> Targets { get; set; } = new();
    public List<SoftwareIndependentPort> IndependentPorts { get; set; } = new();
}

internal sealed record SoftwareSystemSupport(string SystemId, int MajorVersion)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string DevelopmentLanguageId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? DevelopmentLanguageMajor { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string[] DevelopmentInstructionSets { get; init; }
    // Market and contract keys identify the OS version, independent of build metadata.
    public bool Equals(SoftwareSystemSupport other) => other is not null && SystemId == other.SystemId && MajorVersion == other.MajorVersion;
    public override int GetHashCode() => HashCode.Combine(SystemId, MajorVersion);

}
internal sealed record SoftwareIndependentPort(SoftwareSystemSupport System, double RemainingPersonMonths)
{
    public HashSet<int> Workers { get; set; } = new();
    public string[] ImplementationSystemIds { get; init; } = [];
    public bool WaitsForMainProject { get; init; }
}
internal sealed record SoftwareAdaptationTarget(AdaptationTarget Target, int MajorVersion, int OpenPermission);

internal sealed class SoftwareLineRelease
{
    public int LaunchMonth { get; set; }
    public int MajorVersion { get; set; } = 1;
    public int MinorVersion { get; set; }
    public int ContentUpdates { get; set; }
    public int UpgradePrice { get; set; }
    public int LastMajorMonth { get; set; } = -1;
    public int LastMajorRating { get; set; }
    public int RetiredDay { get; set; }
    public double HardwareBaseline { get; set; }
    public double DemandRetention { get; set; } = 1;
    public double RetailCarry { get; set; }
    public double PirateCarry { get; set; }
    public double RetailMoneyCarry { get; set; }
    public long RetailOrders { get; set; }
    public long PirateOrders { get; set; }
    public long RetailGross { get; set; }
    public long UnpaidBreachCharges { get; set; }
    public bool DisableHostedOutlet { get; set; }
    public long ShelfSpend { get; set; }
    public long HostingSpend { get; set; }
    public long LaunchCost { get; set; }
    public long ComplianceCost { get; set; }
    public SoftwareDistributionContract DistributionContract { get; set; }
    public long ContractReceipts { get; set; }
    public long UpgradeReceipts { get; set; }
    public long RemainingUpgradeSeats { get; set; }
    public double ActiveRetailUsers { get; set; }
    public List<SoftwareSystemSupport> SupportedSystems { get; set; } = new();
    public bool? AllowOsStore { get; set; }
    public HashSet<string> CompatibleFormats { get; set; } = new(StringComparer.Ordinal);
    public List<SoftwareBatchContract> Contracts { get; set; } = new();
    public Dictionary<string, SoftwareRegionLedger> Regions { get; set; } = new(StringComparer.Ordinal);
    public List<FixF10PreinstallContract> PreinstallContracts { get; set; } = new();
    public HashSet<string> ImportFormats { get; set; } = new(StringComparer.Ordinal);
    public SoftwareMaintenanceWork Work { get; set; }

    [JsonIgnore] public bool Retired => RetiredDay > 0;
    internal bool Supports(string system, int major) => SupportedSystems.Contains(new(system, major));
    internal bool Reads(string format) => string.IsNullOrEmpty(format) || CompatibleFormats.Contains(format);
}

internal sealed record SoftwareMaintenanceWork(SoftwareSystemSupport System = null, string FormatId = null,
    double HardwareBaseline = 0)
{
    public bool BuildsImporter { get; init; }
}

internal static class SoftwareProductLine
{
    internal const int CategoryCount = 6;

    // Numeric §5.1: earliest regional launch. The regional market further gates each region.
    internal static int FirstYear(SoftwareCategory category) => InstitutionalCategory(category)
        ? FixF10SoftwareBalance.Current.InstitutionalFirstYear : RetailFirstYear(category);
    internal static bool InstitutionalCategory(SoftwareCategory category) => category is SoftwareCategory.DeveloperTools or SoftwareCategory.SystemTools;
    private static int RetailFirstYear(SoftwareCategory category) => category == SoftwareCategory.Communications ? 1994 : 1979;
    // §1.2 gives the category profiles. These weights and attachment rates are initial tuning values.
    private static readonly int[,] Weights = { {55,16,23,6}, {76,6,16,2}, {32,34,18,16}, {78,8,12,2}, {61,13,23,3}, {57,13,23,7} };
    private static readonly (double Ceiling, int Years, int Content)[] Categories =
        { (.64, 12, 4), (.09, 15, 3), (.30, 15, 3), (.46, 10, 3), (.24, 17, 4), (.30, 10, 2) };
    internal static int Weight(SoftwareCategory category, int axis) => Weights[(int)category, axis];
    internal static int MajorThreshold(SoftwareCategory category) => Categories[(int)category].Content;
    internal static double Adoption(SoftwareCategory category, string region, int year, int monthOfYear, double historicalRating)
    {
        bool network = category == SoftwareCategory.Communications;
        int start = RetailFirstYear(category) + (EconomicRegionCatalog.LegacyId(region) == "EM" ? network ? 4 : 7 : region == "EA" ? 1 : 0);
        return AdoptionSince(category, (year - start) * 12 + monthOfYear - 1, historicalRating);
    }

    internal static double AdoptionSince(SoftwareCategory category, int elapsedMonths, double historicalRating)
    {
        if (elapsedMonths < 0) return 0;
        var (ceiling, years, _) = Categories[(int)category];
        double elapsed = elapsedMonths / 12d;
        double growth = category == SoftwareCategory.Communications ? .50 : .35;
        return ceiling * Math.Clamp(.75 + historicalRating / 200, .75, 1) /
            (1 + Math.Exp(-growth * (elapsed - years * .5)));
    }

    internal static string CategoryKey(SoftwareCategory category) => "software.line.category." + category;
    internal static bool AllowsNoEngine(SoftwareCategory category) =>
        (int)category is >= 0 and < CategoryCount;

    internal static string DevelopmentLanguage(SoftwareLinePlan line, SoftwareSystemSupport target) =>
        target?.DevelopmentLanguageId ?? line.LanguageId;

    internal static int DevelopmentLanguageMajor(SoftwareLinePlan line, SoftwareSystemSupport target) =>
        target?.DevelopmentLanguageMajor ?? line.F11LanguageMajor;

    internal static bool ValidDevelopmentChoices(SoftwareLinePlan line) => line.ReserveLanguageIds != null &&
        line.ReserveLanguageIds.All(id => !string.IsNullOrWhiteSpace(id)) &&
        line.ReserveLanguageIds.Distinct(StringComparer.Ordinal).Count() == line.ReserveLanguageIds.Count;

    internal static bool ValidDevelopmentTarget(SoftwareLinePlan line, SoftwareSystemSupport target) =>
        target is { MajorVersion: >= 0 } && !string.IsNullOrWhiteSpace(target.SystemId) &&
        (target.DevelopmentInstructionSets == null || target.DevelopmentInstructionSets.All(id => !string.IsNullOrWhiteSpace(id))) &&
        (target.DevelopmentLanguageId == null ? target.DevelopmentLanguageMajor == null :
            !string.IsNullOrWhiteSpace(target.DevelopmentLanguageId) && target.DevelopmentLanguageMajor is null or > 0 &&
            (target.DevelopmentLanguageId == line.LanguageId || line.ReserveLanguageIds.Contains(target.DevelopmentLanguageId)));

    internal static string ValidatePlan(SoftwareProject plan, int year)
    {
        if (plan == null || !SoftwareProject.ValidTitle(plan.Name) || plan.Genre is < 0 or >= CategoryCount ||
            plan.Platform is < 0 or > 4 || !plan.HasValidPrices)
            return "software.line.invalid_plan";
        var category = (SoftwareCategory)plan.Genre;
        var line = plan.ProductLine;
        if (line != null && !ValidDevelopmentChoices(line)) return "software.line.invalid_plan";
        if (line == null || string.IsNullOrWhiteSpace(line.LanguageId) || line.Targets == null ||
            line.Targets.Count == 0 || line.Targets.Any(t => t == null || string.IsNullOrWhiteSpace(t.SystemId) || t.MajorVersion < 0) ||
            line.Targets.Select(t => t.SystemId).Distinct(StringComparer.Ordinal).Count() != line.Targets.Count)
            return "software.line.route_required";
        if (string.IsNullOrWhiteSpace(line.EngineId) && !AllowsNoEngine(category)) return "software.line.engine_required";
        if (!double.IsFinite(line.MinimumPerformance) || line.MinimumPerformance < 0 ||
            !double.IsFinite(line.MinimumMemoryMb) || line.MinimumMemoryMb < 0 || line.RequiredSystemPermission is < 0 or > 3 ||
            (category != SoftwareCategory.SystemTools && line.RequiredSystemPermission != 0) || line.PriceBand is < 0 or > 2 || !Enum.IsDefined(line.RegionalPrice) || !double.IsFinite(line.MainProjectWorkMultiplier) ||
            line.MainProjectWorkMultiplier <= 0 || line.IndependentPorts == null || line.ExtensionLanguages == null ||
            line.ComplianceRegions == null || line.ComplianceProjects == null || !Enum.IsDefined(line.ChannelChoice)) return "software.line.invalid_plan";
        if (line.F11LanguageMajor < 1 || line.Targets.Any(t => !ValidDevelopmentTarget(line, t)) ||
            line.IndependentPorts.Any(p => p == null || !ValidDevelopmentTarget(line, p.System) || p.Workers == null ||
                p.RemainingPersonMonths < 0 || !double.IsFinite(p.RemainingPersonMonths) || p.ImplementationSystemIds == null ||
                p.ImplementationSystemIds.Any(id => string.IsNullOrWhiteSpace(id) || id == p.System.SystemId)) ||
            line.Targets.Concat(line.IndependentPorts.Select(p => p.System)).Select(t => t.SystemId)
                .Distinct(StringComparer.Ordinal).Count() != line.Targets.Count + line.IndependentPorts.Count) return "software.line.invalid_plan";
        if (!B04SoftwareTools.B04ValidTargets(line.B04ClientLanguages) ||
            line.B04ClientLanguages != null && category != SoftwareCategory.DeveloperTools) return "software.line.invalid_plan";
        if (!Enum.IsDefined(line.Tool) || (line.Tool != SoftwareTool.None) != (category == SoftwareCategory.DeveloperTools))
            return "software.line.tool_required";
        return null;
    }

    // Baseline SoftwareStudio.BaseSoftwareRate: person-days at unit capacity per stage.
    internal static double BaseProjectDays(SoftwareProject plan, int stage)
    {
        double days = plan.Scope switch { 0 => 82, 1 => 150, _ => 275 };
        return days * 1.08 * (1 + .08 * SoftwareMarket.Count(plan.Features)) * (1 + .12 * (plan.Effort[stage] - 2)) *
            (1 + .04 * plan.Platform) * (1 - .0018 * plan.Ai);
    }

    internal static double ProjectCapacity(double stageSkill, double leadShare, double helpers, bool multithread,
        bool updating, double weightedLeadLevel = 0)
    {
        double capacity = leadShare * (1 + Math.Max(-.12, (stageSkill - 45) * .007)) + Math.Min(2, helpers * .14);
        if (multithread) capacity *= 1.2;
        if (updating) capacity *= helpers == 0 ? .6 : .85;
        return capacity * (1 + .03 * weightedLeadLevel);
    }

    private static readonly int[,] StageWeights = { {37,9,41,8}, {62,13,13,12}, {55,22,14,9} };
    private static readonly int[] BaseAllocation = { 28,28,28,16 };
    internal static double ProjectMetricGain(SoftwareProject plan, int stage, int axis, double skill, double points,
        double rate, double time, bool polishing, double axisLeadLevel = 0)
    {
        double allocation = (double)plan.Allocation[axis] / BaseAllocation[axis];
        double gain = (.105 + .00325 * skill + .03 * (plan.Effort[stage] - 2) + .0002 * plan.Ai) *
            (.86 + .0055 * StageWeights[stage,axis]) * allocation;
        if (polishing) gain = plan.Focus == 0 ? 0 : Math.Min(gain * rate * .10,
            Math.Max(0, 9 + .64 * skill - plan.Metrics[axis]) * .023 * allocation) * time;
        else gain *= points * (plan.Focus == 1 ? 1.08 : plan.Focus == 2 ? .94 : 1);
        return gain * (1 + .03 * axisLeadLevel);
    }

    internal static double ProjectDefectDelta(SoftwareProject plan, int stage, double programmingSkill, double points,
        double time, bool polishing, double leadShare, double helpers, bool memoryTech)
    {
        if ((stage == 2 || polishing) && plan.Focus != 0)
            return -time * Math.Min(1, leadShare + .14 * helpers) * (plan.Focus == 2 ? .65 : .30);
        return points * (.06 + .014 * plan.Scope + .012 * SoftwareMarket.Count(plan.Features) + .00035 * plan.Ai) *
            Math.Max(.45, 1.25 - .006 * programmingSkill) * (plan.Focus == 2 ? .45 : 1) * (memoryTech ? .8 : 1);
    }

    internal static void AdvanceProject(SoftwareProject plan, double progress, double[] metrics, double defects)
    {
        if (plan.LaunchDay != 0 || metrics is not { Length: 4 } || !metrics.All(double.IsFinite) ||
            !double.IsFinite(progress) || progress < 0 || !double.IsFinite(defects)) return;
        for (int i = 0; i < 4; i++) plan.Metrics[i] = Math.Clamp(plan.Metrics[i] + metrics[i], 0, 100);
        plan.Defects = Math.Clamp(plan.Defects + defects, 0, 100);
        plan.Progress = Math.Min(100, plan.Progress + progress);
    }

    internal static bool AdvanceIndependentPort(SoftwareProject plan, SoftwareRelease release, string systemId, double personMonths)
    {
        if (plan.ProductLine is not { } line || personMonths <= 0 || !double.IsFinite(personMonths) ||
            release != null && (!ReferenceEquals(release.Plan.ProductLine, line) || release.ProductLine is not { Retired: false })) return false;
        int index = line.IndependentPorts.FindIndex(p => p.System.SystemId == systemId);
        if (index < 0) return false;
        var port = line.IndependentPorts[index];
        bool waiting = (port.WaitsForMainProject && plan.Progress < 100) ||
            port.ImplementationSystemIds.Any(id => !line.Targets.Any(target => target.SystemId == id));
        if (personMonths < port.RemainingPersonMonths || waiting)
            line.IndependentPorts[index] = port with { RemainingPersonMonths = Math.Max(0, port.RemainingPersonMonths - personMonths) };
        else
        {
            line.IndependentPorts.RemoveAt(index);
            line.Targets.Add(port.System);
            if (release != null && !release.ProductLine.SupportedSystems.Contains(port.System))
                release.ProductLine.SupportedSystems.Add(port.System);
        }
        return true;
    }

    internal static SoftwareRelease CreateRelease(SoftwareProject plan, int day, int rating, int launchMonth = 0)
    {
        if (ValidatePlan(plan, plan.Year) != null || day <= 0 || plan.Progress < 100 || plan.LaunchDay > day) return null;
        var release = new SoftwareRelease
        {
            Plan = plan.LaunchPreview(day), Rating = Math.Clamp(rating, 0, 100), Bugs = plan.Bugs,
            LastTradeDay = day
        };
        InitializeRelease(release, launchMonth);
        return release;
    }

    internal static void InitializeRelease(SoftwareRelease release, int launchMonth)
    {
        if (release.Plan.ProductLine is not { } plan || release.ProductLine != null) return;
        release.ProductLine = new() { LaunchMonth = launchMonth, SupportedSystems = new(plan.Targets) };
        if (!string.IsNullOrWhiteSpace(plan.FormatId)) release.ProductLine.CompatibleFormats.Add(plan.FormatId);
    }

    // Numeric §1.1–1.5. The history/deployment/licensing layer resolves support flags before evaluation.
    internal static AdaptationEstimate EstimateAdaptation(SoftwareProject plan, IReadOnlyList<SoftwareAdaptationTarget> targets,
        AdaptationProjectSize size)
    {
        if (plan?.ProductLine is not { } line || string.IsNullOrWhiteSpace(line.LanguageId) ||
            string.IsNullOrWhiteSpace(line.EngineId) && !AllowsNoEngine((SoftwareCategory)plan.Genre)) return null;
        var allowed = targets.Select(t => PermissionBlockKey(plan, t) == null ? t.Target : t.Target with { Selected = false }).ToArray();
        var estimate = ProjectAdaptationRules.Evaluate(line.LanguageId, string.IsNullOrWhiteSpace(line.EngineId) ? null : line.EngineId,
            allowed, size with { ProductKind = AdaptationProductKind.Software });
        var rows = estimate.Targets.Select((row, i) => PermissionBlockKey(plan, targets[i]) is { } block
            ? row with { Status = AdaptationStatus.HardwareInsufficient, ReasonKeys = new[] { block } }
            : row).ToArray();
        return estimate with { Targets = rows };
    }

    internal static string PermissionBlockKey(SoftwareProject plan, SoftwareAdaptationTarget target) =>
        (SoftwareCategory)plan.Genre == SoftwareCategory.SystemTools && target.OpenPermission < plan.ProductLine.RequiredSystemPermission
            ? "software.line.system_permission" : null;

    internal static bool TryStartAdaptation(SoftwareState state, SoftwareRelease release, SoftwareAdaptationTarget source,
        SoftwareAdaptationTarget target, AdaptationProjectSize size, int day, int daysPerMonth, bool otherUpdateReserved)
    {
        var line = release.ProductLine;
        if (line == null || daysPerMonth <= 0 || source.Target.SystemId == target.Target.SystemId ||
            !line.Supports(source.Target.SystemId, source.MajorVersion) || line.Supports(target.Target.SystemId, target.MajorVersion)) return false;
        var requested = new[] { source with { Target = source.Target with { Selected = true, IsMain = true } },
            target with { Target = target.Target with { Selected = true, IsMain = false } } };
        var estimate = EstimateAdaptation(release.Plan, requested, size);
        var sourceResult = estimate?.Targets.FirstOrDefault(t => t.SystemId == source.Target.SystemId);
        var result = estimate?.Targets.FirstOrDefault(t => t.SystemId == target.Target.SystemId);
        if (sourceResult == null || !sourceResult.Included || result == null || !result.Included || result.IsMain || result.PersonMonths <= 0) return false;
        if (!ProjectAdaptationRules.CanStartPostReleaseAdaptation(result, otherUpdateReserved)) return false;
        double days = Math.Ceiling((result.IndependentMonths + estimate.LowMigrationMonths + estimate.SequentialRewriteMonths) * daysPerMonth);
        if (days <= 0 || days > int.MaxValue) return false;
        return TrySchedule(state, release, SoftwareUpdate.AdaptSystem, day, (int)days,
            new(System: new(target.Target.SystemId, target.MajorVersion)), otherUpdateReserved);
    }

    internal static bool TrySchedule(SoftwareState state, SoftwareRelease release, SoftwareUpdate kind, int day, int days,
        SoftwareMaintenanceWork work, bool otherUpdateReserved) =>
        TrySchedule(state.Library, release, kind, day, days, work, otherUpdateReserved);

    internal static bool TrySchedule(IReadOnlyCollection<SoftwareRelease> library, SoftwareRelease release, SoftwareUpdate kind,
        int day, int days, SoftwareMaintenanceWork work, bool otherUpdateReserved)
    {
        if (otherUpdateReserved || !library.Contains(release) || release.ProductLine?.Retired == true ||
            day <= 0 || days <= 0 || day > int.MaxValue - days || !Enum.IsDefined(kind) || kind is SoftwareUpdate.None ||
            release.MaintenanceDue > 0) return false;
        if ((int)kind >= (int)SoftwareUpdate.AdaptSystem && release.ProductLine == null) return false;
        bool validWork = kind switch
        {
            SoftwareUpdate.AdaptSystem => work?.System is { MajorVersion: >= 0 } system &&
                !string.IsNullOrWhiteSpace(system.SystemId) && !release.ProductLine.Supports(system.SystemId, system.MajorVersion),
            SoftwareUpdate.FormatCompatibility => !string.IsNullOrWhiteSpace(work?.FormatId) &&
                (work.BuildsImporter ? !release.ProductLine.ImportFormats.Contains(work.FormatId) : !release.ProductLine.Reads(work.FormatId)),
            SoftwareUpdate.HardwareOptimization => work != null && double.IsFinite(work.HardwareBaseline) && work.HardwareBaseline > release.ProductLine.HardwareBaseline,
            SoftwareUpdate.Compatibility => work?.System == null || release.ProductLine != null &&
                release.ProductLine.SupportedSystems.Any(s => s.SystemId == work.System.SystemId && s.MajorVersion < work.System.MajorVersion),
            _ => work == null
        };
        if (!validWork) return false;
        if (release.ProductLine != null) release.ProductLine.Work = work;
        release.Maintenance = kind;
        release.MaintenanceDue = day + days;
        return true;
    }

    internal static void CompleteUpdate(SoftwareRelease release, int day, bool tester)
    {
        if (release.Maintenance == SoftwareUpdate.None || day < release.MaintenanceDue) return;
        var kind = release.Maintenance;
        int fixes = kind == SoftwareUpdate.Stability ? 6 : kind == SoftwareUpdate.Compatibility ? 2 : 0;
        if (fixes > 0 && tester) fixes += 2;
        release.Bugs = Math.Max(0, release.Bugs - fixes);
        release.Rating = Math.Min(100, release.Rating + (kind == SoftwareUpdate.Content ? 4 : kind == SoftwareUpdate.Compatibility ? 1 : 0));
        if (release.ProductLine is { } line)
        {
            line.MinorVersion++;
            if (kind == SoftwareUpdate.Content) line.ContentUpdates++;
            if (line.Work?.System is { } system && !line.SupportedSystems.Contains(system)) line.SupportedSystems.Add(system);
            if (line.Work?.FormatId is { } format)
            {
                line.CompatibleFormats.Add(format);
                if (line.Work.BuildsImporter) line.ImportFormats.Add(format);
            }
            if (line.Work?.HardwareBaseline > 0) line.HardwareBaseline = line.Work.HardwareBaseline;
            line.Work = null;
        }
        release.Updates++;
        release.LastUpdate = kind;
        release.UpdatedDay = day;
        release.Maintenance = SoftwareUpdate.None;
        release.MaintenanceDue = 0;
        release.F06MaintenancePersonDays = null;
    }

    internal static bool CanPublishMajorVersion(SoftwareRelease release, int serialMonth, int upgradePrice, int contentThreshold,
        double recoveryFraction, int mediaRating) => release.ProductLine is { Retired: false } line && release.MaintenanceDue == 0 &&
        serialMonth >= line.LaunchMonth && serialMonth > line.LastMajorMonth && contentThreshold > 0 && line.ContentUpdates >= contentThreshold &&
        (upgradePrice == 0 || ProductPricing.Valid(upgradePrice)) && double.IsFinite(recoveryFraction) && recoveryFraction is >= 0 and <= 1 &&
        mediaRating is >= 0 and <= 100;

    internal static bool PublishMajorVersion(SoftwareRelease release, int serialMonth, int upgradePrice, int contentThreshold,
        double recoveryFraction, int mediaRating, string newFormat = null)
    {
        if (!CanPublishMajorVersion(release, serialMonth, upgradePrice, contentThreshold, recoveryFraction, mediaRating)) return false;
        var line = release.ProductLine;
        foreach (var account in line.Regions.Values)
        {
            if (release.Plan.Mode == SoftwareMode.Buyout) FixF10SoftwareUpgrades.Licenses(account, line.MajorVersion);
            account.UpgradeCarry = 0;
        }
        line.MajorVersion++;
        line.MinorVersion = 0;
        line.ContentUpdates = 0;
        line.UpgradePrice = upgradePrice;
        line.RemainingUpgradeSeats = line.Regions.Values.Sum(a => FixF10SoftwareUpgrades.Eligible(a, line.MajorVersion));
        line.LastMajorMonth = serialMonth;
        line.LastMajorRating = release.Rating;
        line.DemandRetention += (1 - line.DemandRetention) * recoveryFraction;
        release.Rating = Math.Max(release.Rating, mediaRating);
        if (!string.IsNullOrWhiteSpace(newFormat))
        {
            release.Plan.ProductLine.FormatId = newFormat;
            line.CompatibleFormats.Add(newFormat);
        }
        return true;
    }

    internal static bool StopMaintenance(SoftwareRelease release, int day)
    {
        if (release.ProductLine is not { Retired: false } line || day <= 0 || release.MaintenanceDue > 0) return false;
        line.RetiredDay = day;
        return true;
    }

    internal static IEnumerable<SoftwareObsolescence> Obsolescence(SoftwareRelease release, string systemId,
        int currentSystemMajor, string standardFormat, double mainHardwarePerformance)
    {
        var line = release.ProductLine;
        if (line == null) yield break;
        if (!line.Supports(systemId, currentSystemMajor) && line.SupportedSystems.Any(s => s.SystemId == systemId))
            yield return SoftwareObsolescence.System;
        if (!line.Reads(standardFormat)) yield return SoftwareObsolescence.Format;
        if (HardwareOutdated(line, mainHardwarePerformance)) yield return SoftwareObsolescence.Hardware;
    }

    // Software design §1.4: obsolete when mainstream device performance doubles.
    internal static bool HardwareOutdated(SoftwareLineRelease line, double performance) =>
        line.HardwareBaseline > 0 && performance >= 2 * line.HardwareBaseline;
}
