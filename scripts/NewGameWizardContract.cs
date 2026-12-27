using System;
using System.Collections.Generic;
using System.Linq;

// Per-open working copy. Never pass a live saved preference object to the form.
internal sealed class NewGameDraft
{
    public string Name = "", LanguageId = "", EngineId, TeamId = "", IPName = "";
    public GameGenre Genre;
    public GameTheme Theme;
    public DesignPhilosophy Philosophy = DesignPhilosophy.Balanced;
    public ProjectAllocation Design = ProjectAllocation.Design();
    public ProjectAllocation Resources = ProjectAllocation.Resources();
    public List<string> ReserveLanguageIds = new();
    public List<string> SystemIds = new();
    // An absent key means all published target architectures. Explicit choices are never narrowed by a route change.
    public Dictionary<string, HashSet<string>> TargetIsasBySystem = new(StringComparer.Ordinal);
    public List<string> MiddlewareIds = new();
    public HashSet<string> RewriteIds = new(StringComparer.Ordinal);
    public int BaseMonths;
    public bool StaggeredRelease;
    public bool RequireIsaExtensions;
    public long MarketingBudget;
    public float Scale; // 0..1, consistent with GameDevPopup
}

// All Label, Reason, Notice and quote strings have already been localized by the provider.
internal sealed record NewGameOption(string Id, string Label, string Reason = null);
internal enum NewGameSupport { NoTargets, Full, Partial, Unsupported }
internal sealed record NewGameLanguageCoverageRow(NewGameOption Option, NewGameSupport Status, double CoveredUnits,
    double? CoveragePercent, bool CanCompleteWithReserves, double? Efficiency, string Reason,
    double SignableUnits = 0, string LockReason = null);
internal sealed record NewGameSystemLanguage(NewGameOption Language, NewGameSupport Status,
    IReadOnlyList<string> SupportedIsaIds, double CoveredUnits, string Reason,
    double SignableUnits = 0, string LockReason = null, IReadOnlyList<string> SignableIsaIds = null);
internal sealed record NewGameReserveRecommendation(NewGameOption Language, IReadOnlyList<string> SystemIds,
    double AddedUnits, double? ExtraMonths, string EstimateReason, double? BaselineMonths = null, double? ResultMonths = null);
internal sealed record NewGameLanguageCoverage(double SelectedUnits, double CoveredUnits,
    IReadOnlyList<NewGameLanguageCoverageRow> Languages, IReadOnlyList<NewGameOption> UncoveredSystems,
    IReadOnlyList<NewGameReserveRecommendation> Recommendations);
internal sealed record NewGameSystem(string Label, AdaptationTarget Target, string LockedReason = null,
    string AssignedLanguageId = null, double ActiveUnits = 0, AdaptationTargetResult Adaptation = null);
internal sealed record NewGameIssue(string Field, string Message);
internal sealed record NewGameArchitecture(string IsaId, string IsaName, bool Selected, bool CanSelect,
    string DisabledReason, double ActiveUnits, double OsShare);
internal sealed record NewGameTargetArchitectures(string SystemId, string SystemName, string PublisherId,
    string PublisherName, int Major, string LanguageId, string LanguageName, string RouteId, string RouteName,
    IReadOnlyList<NewGameArchitecture> Architectures, bool IsBareMetal = false);
internal readonly record struct WizardTargetReach(double Native, double Compatibility)
{
    public double Total => Native + Compatibility;
}
internal readonly record struct WizardTargetReachDelta(string Region, WizardTargetReach Before, WizardTargetReach After);
internal sealed record NewGameQuote(string Duration = null, string Cost = null, string Quality = null,
    string DevelopmentCost = null, string MarketingCost = null, string Upfront = null, string Funds = null);

internal interface INewGameWizardHost
{
    NewGameDraft CreateDraft(out string fallbackNotice);
    IReadOnlyList<GameGenre> Genres { get; }
    IReadOnlyList<GameTheme> Themes { get; }
    string SuggestName(GameTheme theme);
    IReadOnlyList<NewGameOption> Languages(NewGameDraft draft);
    NewGameLanguageCoverage LanguageCoverage(NewGameDraft draft) => new(0, 0, [], [], []);
    IReadOnlyList<NewGameSystemLanguage> ReadSystemLanguages(NewGameDraft draft, string systemId) => [];
    IReadOnlyList<NewGameOption> Engines(NewGameDraft draft); // exclude the null/no-engine row
    IReadOnlyList<NewGameOption> Teams(NewGameDraft draft);
    // Include every visible system. Resolve Selected, IsMain, IndependentTeamSize from draft.
    IReadOnlyList<NewGameSystem> Systems(NewGameDraft draft);
    NewGameTargetArchitectures ReadTargetArchitectures(NewGameDraft draft, string systemId) => null;
    void EnsureDefaultTargetIsas(NewGameDraft draft, string systemId) { }
    NewGameIssue SetTargetIsaSelected(NewGameDraft draft, string systemId, string isaId, bool selected) => null;
    IReadOnlyList<WizardTargetReachDelta> ReadTargetReach(NewGameDraft draft, string systemId, string isaId = null) => [];
    string ResolveSystemName(string systemId) => systemId;
    string ResolvePublisherName(string publisherId) => publisherId;
    string ResolveIsaName(string isaId) => isaId;
    bool IsaOptimizedBuildAvailable(NewGameDraft draft) => false;
    AdaptationProjectSize ProjectSize(NewGameDraft draft);
    AdaptationEstimate Estimate(NewGameDraft draft, IReadOnlyList<NewGameSystem> systems = null)
    {
        var size = ProjectSize(draft);
        return size.TeamSize > 0 && double.IsFinite(size.BaseMonths) && size.BaseMonths > 0
            ? ProjectAdaptationRules.Evaluate(draft.LanguageId, draft.EngineId, (systems ?? Systems(draft)).Select(x => x.Target).ToArray(), size)
            : null;
    }
    NewGameQuote Quote(NewGameDraft draft, AdaptationEstimate estimate); // estimate null if no valid size
    // Pages 1–4 are design, market, technology and staffing. Fields: name, genre, theme, design, ip, language, engine, systems,
    // team, months, scale, budget, resources. Null means valid.
    NewGameIssue Validate(NewGameDraft draft, int page);
    // Revalidate live state and store successful preferences. Null means committed.
    NewGameIssue Submit(NewGameDraft draft);
}
