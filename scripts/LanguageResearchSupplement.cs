#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

// One per career. The historic catalogue remains shared and read-only.
public sealed class LanguageResearchSupplement
{
    private readonly TechHistoryCatalog _history;
    private readonly Func<IEnumerable<LanguageResearchProject>> _projects;
    private readonly Func<string, TechHistorySystem?> _findSystem;
    private readonly Func<string, string, bool> _hasOpeningCompatibility;
    private readonly Func<string, string, int, string, TechSupportStatus>? _openingRoute;

    internal LanguageResearchSupplement(TechHistoryCatalog history, Func<IEnumerable<LanguageResearchProject>> projects,
        Func<string, TechHistorySystem?>? findSystem, Func<string, string, bool>? hasOpeningCompatibility,
        Func<string, string, int, string, TechSupportStatus>? openingRoute = null)
    {
        _history = history;
        _projects = projects;
        _findSystem = findSystem ?? history.FindSystem;
        _hasOpeningCompatibility = hasOpeningCompatibility ?? ((_, _) => false);
        _openingRoute = openingRoute;
    }

    public TechHistorySystem? FindSystem(string id) => string.IsNullOrWhiteSpace(id) ? null : _findSystem(id);

    public IEnumerable<LanguageResearchProject> PublishedLanguages => _projects().Where(project =>
        project.Plan != null && project.State == LanguageResearchState.Completed);

    public LanguageResearchProject? FindPublishedLanguage(string id) => _projects().FirstOrDefault(project =>
        project.Plan != null && project.LanguageId == id && project.State == LanguageResearchState.Completed);

    // A pending definition is visible to the industry registration call. It conveys no support until published.
    public LanguageResearchProject? FindLanguageDefinition(string id) => _projects().FirstOrDefault(project =>
        project.Plan != null && project.LanguageId == id && project.State is
            LanguageResearchState.AwaitingPublication or LanguageResearchState.Completed);

    public decimal? FindFirstVersionPersonYears(string languageId)
    {
        var custom = FindPublishedLanguage(languageId);
        return custom != null ? custom.RequiredPersonMonths / 12m : _history.FindLanguage(languageId)?.PersonYears;
    }

    internal bool HasBundledTool(string languageId, LanguageToolComponent component, int year)
    {
        var release = FindPublishedLanguage(languageId);
        if (release == null || release.CompletedYear > year || release.OpeningEcosystem) return false;
        return component switch
        {
            LanguageToolComponent.StandardLibrary => release.Plan!.Tier >= LanguageResearchTier.Standard,
            LanguageToolComponent.Optimizer or LanguageToolComponent.Debugger => release.Plan!.Tier == LanguageResearchTier.Complete,
            LanguageToolComponent.PortBackend => release.Plan!.InitialSystemId != null,
            _ => false
        };
    }

    public bool HasCompletedTool(string languageId, LanguageToolComponent component) =>
        ToolLevel(languageId, component, int.MaxValue) > 0;

    internal int ToolLevel(string languageId, LanguageToolComponent component, int year)
    {
        bool bundled = HasBundledTool(languageId, component, year);
        var delivered = _projects().Where(project => project.LanguageId == languageId && project.Component == component &&
            !project.OpeningThirdPartyLibrary && project.ToolPlan?.TargetInstructionSetId == null &&
            project.State == LanguageResearchState.Completed && project.CompletedYear <= year);
        return delivered.Any(project => project.ToolPlan!.Enhancement) ? 2 : bundled || delivered.Any() ? 1 : 0;
    }

    public bool HasCompletedIsaBackend(string languageId, string instructionSetId, int year, int month) =>
        !string.IsNullOrWhiteSpace(instructionSetId) && _projects().Any(project => project.LanguageId == languageId &&
            project.Component == LanguageToolComponent.PortBackend && project.ToolPlan!.TargetInstructionSetId == instructionSetId &&
            project.ToolPlan.IsaComponent == null && FinishedIsaTool(project, year, month));

    internal bool HasCompletedIsaTool(string languageId, string instructionSetId, IsaToolComponent component,
        int year, int month, IsaExtension extensions = IsaExtension.None) => _projects().Any(project =>
        project.LanguageId == languageId && project.ToolPlan?.TargetInstructionSetId == instructionSetId &&
        project.ToolPlan.IsaComponent == component && project.ToolPlan.RequiredExtensions == extensions &&
        FinishedIsaTool(project, year, month));

    private static bool FinishedIsaTool(LanguageResearchProject project, int year, int month) =>
        project.State == LanguageResearchState.Completed && (project.CompletedYear < year ||
            project.CompletedYear == year && project.CompletedMonth <= month);

    // Completed portfolio rows are the persisted runtime matrix supplement, not edits to history.
    // Match the same profile as the wizard for historically hosted/web languages.
    internal static string SystemProfile(string languageId) => languageId switch
    {
        "JS" => TechHistoryCatalog.WebProfile,
        "LUA" => TechHistoryCatalog.HostedProfile,
        _ => TechHistoryCatalog.NativeProfile
    };

    internal bool HasCompletedSystemBackend(string languageId, string systemId, int year) => _projects().Any(project =>
        project.LanguageId == languageId && project.ToolPlan?.TargetSystemId == systemId &&
        project.Component == LanguageToolComponent.PortBackend && project.State == LanguageResearchState.Completed &&
        project.CompletedYear <= year);

    // Count the four distinct capabilities, not the number of ports. Extra ports improve coverage instead.
    internal int ToolchainTier(string languageId, int year) => Enum.GetValues<LanguageToolComponent>()
        .Count(component => ToolLevel(languageId, component, year) > 0);

    // Relative simulation index: 100 = neutral implementation, not an observed cross-language benchmark.
    internal decimal RuntimeBenchmark(string languageId, int year) =>
        (decimal)(100 * RuntimeMultiplier(languageId, year));

    internal double RuntimeMultiplier(string languageId, int year)
    {
        var rules = FixF11Balance.Current;
        var release = FindPublishedLanguage(languageId);
        decimal? performance = release != null && release.CompletedYear <= year ? release.Plan!.Quality?.Performance : null;
        double optimizer = ToolLevel(languageId, LanguageToolComponent.Optimizer, year) switch { 1 => 1, 2 => 1.5, _ => 0 };
        return 1 + optimizer * rules.OptimizerPerformance + B06LanguageQuality.B06Axis(performance) * rules.LanguageQualityPerformance;
    }

    public TechSupportStatus QueryLanguageSystem(string languageId, string systemId, int year, string? targetProfile = null)
    {
        if (string.IsNullOrWhiteSpace(languageId) || FindSystem(systemId) is not { } system) return TechSupportStatus.Unsupported;
        return QueryKnownSystem(languageId, system.Id, year, targetProfile);
    }

    // A synchronous preview can index completed project facts once. Keep the same
    // first published definition and earliest qualifying backend as the live scans.
    internal sealed class SystemResearchIndex
    {
        private readonly Dictionary<string, (int Year, string? System)> _definitions = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Language, string System), int> _backends = new();

        internal SystemResearchIndex(IEnumerable<LanguageResearchProject> projects)
        {
            foreach (var project in projects)
            {
                if (project.State != LanguageResearchState.Completed || project.LanguageId is not { } language) continue;
                if (project.Plan is { } plan)
                    _definitions.TryAdd(language, (project.CompletedYear, plan.InitialSystemId));
                if (project.Component != LanguageToolComponent.PortBackend || project.ToolPlan?.TargetSystemId is not { } system)
                    continue;
                var key = (language, system);
                if (!_backends.TryGetValue(key, out int earliest) || project.CompletedYear < earliest)
                    _backends[key] = project.CompletedYear;
            }
        }

        internal bool HasInitialTarget(string language, string system, int year) =>
            _definitions.TryGetValue(language, out var definition) && definition.Year <= year && definition.System == system;

        internal bool HasBackend(string language, string system, int year) =>
            _backends.TryGetValue((language, system), out int earliest) && earliest <= year;
    }

    internal SystemResearchIndex BuildSystemResearchIndex() => new(_projects());

    internal TechSupportStatus QueryKnownSystem(string languageId, string systemId, int year, string? targetProfile,
        SystemResearchIndex? index = null)
    {
        if (string.IsNullOrWhiteSpace(languageId)) return TechSupportStatus.Unsupported;
        string nativeProfile = SystemProfile(languageId);
        string profile = targetProfile ?? nativeProfile;
        if (profile == nativeProfile)
        {
            bool initial = index != null ? index.HasInitialTarget(languageId, systemId, year) :
                FindPublishedLanguage(languageId) is { } custom && custom.CompletedYear <= year && custom.Plan!.InitialSystemId == systemId;
            if (initial) return TechSupportStatus.Supported;
            bool backend = index != null ? index.HasBackend(languageId, systemId, year) :
                HasCompletedSystemBackend(languageId, systemId, year);
            if (backend) return TechSupportStatus.Supported;
        }
        if (_openingRoute?.Invoke(languageId, systemId, year, profile) is { } opening && opening != TechSupportStatus.Unsupported)
            return opening;
        // A matching catalogue ID alone does not establish a compatible OS or language implementation.
        return _hasOpeningCompatibility(languageId, systemId)
            ? _history.QueryRuntimeLanguageSystem(languageId, systemId, profile)
            : TechSupportStatus.Unsupported;
    }
}
