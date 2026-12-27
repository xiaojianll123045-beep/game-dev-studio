using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed partial class NewGameWorkflow : INewGameWizardHost
{
    private readonly GameManager game;
    private readonly GameDevManager development;
    private readonly TeamManager staffing;
    private readonly WizardTechnology technology;
    private readonly Func<IReadOnlyList<GameGenre>> genreSource;
    private readonly Func<IReadOnlyList<GameTheme>> themeSource;
    private bool submitting;
    private GameProject created;
    private string suggestedName;
    internal readonly ProjectLeadership Leadership = new();
    internal string CashForecast { get; private set; }
    internal GameManager Game => game;

    internal Team SuggestedTeam(NewGameDraft draft) => FindTeam(draft);
    internal void EditLeads(NewGameDraft d, Label brief) => Leadership.Edit(game, FindTeam(d), false, brief);
    internal void AddProducerChoice(VBoxContainer body) => Leadership.AddPermit(body, game);

    internal NewGameWorkflow(GameManager game, Func<IReadOnlyList<GameGenre>> genres, Func<IReadOnlyList<GameTheme>> themes)
    {
        this.game = game;
        genreSource = genres;
        themeSource = themes;
        development = game.GetNode<GameDevManager>("GameDevManager");
        staffing = game.GetNode<TeamManager>("TeamManager");
        technology = new WizardTechnology(game);
    }

    internal void Open(Action<GameProject> success, Action cancel)
    {
        var panel = game.MakeWorkspaceWindow(Loc.Tr("newgame.flow.title"), new(1120, 648), new(360, 260));
        var window = game.GetWindow();
        var originalScale = window.ContentScaleMode;
        bool narrow = false;
        void FitNativeWindow()
        {
            if (!WindowLayoutStability.Ready(panel, FitNativeWindow)) return;
            bool compact = window.Size.X < 768;
            if (compact == narrow) return;
            narrow = compact;
            window.ContentScaleMode = compact ? Window.ContentScaleModeEnum.Disabled : originalScale;
            Callable.From(FitPanel).CallDeferred();
            void FitPanel()
            {
                if (!GodotObject.IsInstanceValid(panel) || !panel.IsInsideTree() || panel.IsQueuedForDeletion() ||
                    !WindowLayoutStability.Ready(panel, FitPanel)) return;
                var view = game.GetViewport().GetVisibleRect().Size;
                panel.Size = new Vector2(1120, 648).Min((view - new Vector2(12, 48)).Max(Vector2.One));
                panel.Position = (view - panel.Size) / 2;
                panel.FitToAvailableBounds();
            }
        }
        window.SizeChanged += FitNativeWindow;
        panel.TreeExiting += () =>
        {
            if (!GodotObject.IsInstanceValid(window)) return;
            window.SizeChanged -= FitNativeWindow;
            if (narrow) window.ContentScaleMode = originalScale;
        };
        void Close()
        {
            if (panel.IsQueuedForDeletion()) return;
            game.CloseManagementPanel(panel);
            if (created != null) success?.Invoke(created);
            else cancel?.Invoke();
        }
        NewGameWizard form;
        using (BeginPreview()) form = NewGameWizard.Create(this, Close);
        panel.AddChild(form);
        form.PageChanged += page => game.RegisterProjectWizardGuide(panel, page);
        form.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        float inset = game.UIScale * 12;
        form.OffsetLeft = inset;
        form.OffsetRight = -inset;
        form.OffsetTop = game.UIScale * 46;
        form.OffsetBottom = -inset;
        FitNativeWindow();
        game.RegisterProjectWizardGuide(panel, form.CurrentPage, firstOpen: true);
    }

    public IReadOnlyList<GameGenre> Genres => genreSource();
    public IReadOnlyList<GameTheme> Themes => themeSource();
    private IEnumerable<GameProject> History => development.Projects.Concat(development.CompletedProjects);
    public string SuggestName(GameTheme theme) => suggestedName = GameTitles.Unique(theme, History.Select(p => p.Name).ToHashSet(StringComparer.Ordinal));

    public NewGameDraft CreateDraft(out string fallbackNotice)
    {
        using var preview = game.BeginGameWizardPreview();
        var last = History.Where(p => p.WizardPlan != null).MaxBy(p => p.WizardPlan.Sequence);
        var previous = last?.WizardPlan;
        var draft = new NewGameDraft();
        draft.Genre = last != null && Genres.Contains(last.Genre) ? last.Genre : Genres.FirstOrDefault();
        draft.Theme = last != null && Themes.Contains(last.Theme) ? last.Theme : Themes.FirstOrDefault();
        draft.Name = SuggestName(draft.Theme);
        draft.BaseMonths = Math.Clamp(previous?.BaseMonths ?? 12, 1, 60);
        draft.Philosophy = previous?.Philosophy ?? DesignPhilosophy.Balanced;
        draft.IPName = game.HasFranchiseGameRights(null, previous?.IPName) ? previous?.IPName ?? "" : "";
        draft.Design.RestoreShares(previous?.DesignShares);
        draft.Resources.RestoreShares(previous?.ResourceShares);
        var defaultTeam = staffing.PickDefaultTeam(DefaultTeamWorkKind.NewGame, game.Automation, development.CanTakeProject);
        draft.TeamId = defaultTeam?.DesktopId ?? Choose(Teams(draft), previous?.TeamId);
        var languages = Languages(draft);
        var availableLanguages = languages.Where(row => row.Reason == null).Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
        draft.StaggeredRelease = previous?.StaggeredRelease ?? false;
        draft.RequireIsaExtensions = previous?.RequireIsaExtensions ?? false;
        if (previous == null && game.HasIndustryCampaign && !game.IsHistoricalOpening)
        {
            var (language, system) = SelectFreeOpeningTechnology(draft, languages, availableLanguages);
            draft.LanguageId = language;
            if (system != null) draft.SystemIds.Add(system);
        }
        else
        {
            string preferredLanguage = previous?.LanguageId ?? new[] { "CPP", "C", "PASCAL", "FORTRAN", "ASM" }
                .FirstOrDefault(availableLanguages.Contains);
            draft.LanguageId = Choose(languages, preferredLanguage);
            draft.ReserveLanguageIds.AddRange((previous?.ReserveLanguageIds ?? Array.Empty<string>())
                .Where(id => id != draft.LanguageId && availableLanguages.Contains(id)).Distinct(StringComparer.Ordinal));
            string preferredEngine = previous == null && draft.LanguageId == "ASM" ? WizardTechnology.DirectAssemblyId : previous?.EngineId;
            draft.EngineId = Engines(draft).Any(e => e.Id == preferredEngine && e.Reason == null) ? preferredEngine : null;
            if (previous?.SystemIds != null)
                draft.SystemIds.AddRange(previous.SystemIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal));
            var candidates = draft.SystemIds.Count == 0 ? ReadCandidateAssignments(draft, new(StringComparer.Ordinal)) :
                new Dictionary<string, string>(StringComparer.Ordinal);
            if (previous == null && candidates.Count == 0 && draft.EngineId != null)
            {
                draft.EngineId = null;
                candidates = ReadCandidateAssignments(draft, new(StringComparer.Ordinal));
            }
            if (previous == null && candidates.Count == 0 && draft.LanguageId != "ASM" && availableLanguages.Contains("ASM"))
            {
                draft.LanguageId = "ASM";
                candidates = ReadCandidateAssignments(draft, new(StringComparer.Ordinal));
            }
            if (draft.SystemIds.Count == 0 && candidates.Count > 0)
            {
                var coverage = Coverage(draft.EngineId);
                var ordered = candidates.OrderByDescending(row => game.IndustryYear == 1960 && row.Key == "PDP")
                    .ThenByDescending(row => row.Value == draft.LanguageId).ThenByDescending(row => coverage.Units(row.Key))
                    .ThenBy(row => row.Key, StringComparer.Ordinal);
                draft.SystemIds.Add(ordered.First().Key);
            }
        }
        if (previous?.TargetIsasBySystem != null)
            foreach (var (id, isas) in previous.CopyTargetIsas(draft.SystemIds))
                draft.TargetIsasBySystem[id] = isas.ToHashSet(StringComparer.Ordinal);
        foreach (string id in draft.SystemIds) EnsureDefaultTargetIsas(draft, id);
        if (draft.RequireIsaExtensions && !IsaOptimizedBuildAvailable(draft)) draft.RequireIsaExtensions = false;
        if (previous?.RewriteSystemIds != null)
        {
            var enabled = PreviewSelectedSystems(draft).Where(x => x.Adaptation.CanRewriteIndependently).Select(x => x.Target.SystemId);
            draft.RewriteIds.UnionWith(previous.RewriteSystemIds.Intersect(enabled).Take(Math.Max(0, (FindTeam(draft)?.Members.Count ?? 0) - 1)));
        }
        draft.MarketingBudget = Math.Clamp(previous?.MarketingBudget ?? 0, 0, development.ProjectMarketingLimit);
        float preferred = (previous?.ScalePercent ?? 50) / 100f;
        var scope = development.QuoteProjectScope(preferred, draft.MarketingBudget, draft.BaseMonths, team: defaultTeam);
        if (scope.MaxPercent < scope.MinPercent && draft.MarketingBudget != 0)
        {
            draft.MarketingBudget = 0;
            scope = development.QuoteProjectScope(preferred, 0, draft.BaseMonths, team: defaultTeam);
        }
        draft.Scale = Math.Clamp(preferred, scope.MinPercent / 100f, Math.Max(scope.MinPercent, scope.MaxPercent) / 100f);
        bool changed = previous != null && (draft.Genre != last.Genre || draft.Theme != last.Theme ||
            (defaultTeam == null && draft.TeamId != previous.TeamId) ||
            draft.LanguageId != previous.LanguageId || draft.EngineId != previous.EngineId || draft.IPName != (previous.IPName ?? "") ||
            !draft.ReserveLanguageIds.SequenceEqual(previous.ReserveLanguageIds ?? Array.Empty<string>()) ||
            !draft.SystemIds.SequenceEqual(previous.SystemIds ?? Array.Empty<string>()) || !draft.RewriteIds.SetEquals(previous.RewriteSystemIds ?? Array.Empty<string>()) ||
            GetTargetLanguages(draft).Any(pair => pair.Value != previous.LanguageForSystem(pair.Key)) ||
            (previous.TargetIsasBySystem != null && (!WizardProjectPlan.SameTargetIsas(previous.TargetIsasBySystem, GetTargetIsas(draft)) ||
                ValidateTargetIsas(draft, ReadAssignments(draft), game.GameSystemMajors(draft.SystemIds), GetTargetIsas(draft)) != null)) ||
            draft.MarketingBudget != previous.MarketingBudget || draft.RequireIsaExtensions != previous.RequireIsaExtensions ||
            MathF.Round(draft.Scale * 100) != previous.ScalePercent);
        fallbackNotice = null;
        if (changed)
        {
            var defaults = new List<string> { draft.Genre.Name(), draft.Theme.Name() };
            defaults.Add(languages.FirstOrDefault(x => x.Id == draft.LanguageId)?.Label);
            defaults.AddRange(languages.Where(x => draft.ReserveLanguageIds.Contains(x.Id)).Select(x => x.Label));
            defaults.Add(Engines(draft).FirstOrDefault(x => x.Id == draft.EngineId)?.Label ?? Loc.Tr("newgame.flow.no_engine"));
            defaults.AddRange(PreviewSelectedSystems(draft).Select(x => x.Label));
            defaults.Add(FindTeam(draft)?.Name ?? Loc.Tr("dev.no_idle_team"));
            defaults.Add(Loc.TrF("devpop.scale_only", MathF.Round(draft.Scale * 100)));
            defaults.Add(Loc.TrF("newgame.flow.budget_value", Money(draft.MarketingBudget)));
            fallbackNotice = Loc.TrF("newgame.flow.fallback", string.Join(" · ", defaults.Where(s => !string.IsNullOrEmpty(s))));
        }
        return draft;
    }

    private (string Language, string System) SelectFreeOpeningTechnology(NewGameDraft draft,
        IReadOnlyList<NewGameOption> languages, IReadOnlySet<string> availableLanguages)
    {
        string fallbackLanguage = Choose(languages, "ASM");
        if (fallbackLanguage == null) return (null, null);
        var advanced = availableLanguages.Where(id => id != "ASM").ToHashSet(StringComparer.Ordinal);
        int year = game.TechAvailability.CalendarYear;
        var researchedBackends = new Lazy<ILookup<string, string>>(() => game.LanguageResearch.Projects
            .Where(project => project.Component == LanguageToolComponent.PortBackend &&
                project.State == LanguageResearchState.Completed && project.CompletedYear <= year &&
                project.ToolPlan?.TargetSystemId != null && advanced.Contains(project.LanguageId))
            .ToLookup(project => project.ToolPlan!.TargetSystemId!, project => project.LanguageId, StringComparer.Ordinal));
        var units = game.CreateTechMarketSystemUnitsReader();
        var systems = PreviewTargetIds().Select(id => (Id: id, Units: units(id)))
            .OrderByDescending(system => system.Units).ThenBy(system => system.Id, StringComparer.Ordinal);
        string fallbackSystem = null;
        foreach (var (id, installed) in systems)
        {
            if (fallbackSystem != null && (installed <= 0 || advanced.Count == 0)) break;
            int? major = TargetMajor(game.GameSystemMajors([id]), id);
            var isas = DesiredIsas(draft, id, major);
            if (isas.Length == 0) continue;
            if (installed > 0 && advanced.Count > 0)
            {
                IEnumerable<string> candidates = advanced;
                if (game.OsProjects.FindProduct(id) == null && game.FindAnnualPlatform(id, major) is { PortIsaIds: not null } annual)
                {
                    // Annual routes require port evidence or a researched system backend. Use that
                    // evidence to narrow the search before running the normal signing eligibility check.
                    var portLanguages = game.GetOsPorts(id).Where(port => port.Major == annual.Major)
                        .SelectMany(port => port.LanguageIds).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    candidates = advanced.Where(portLanguages.Contains).Union(researchedBackends.Value[id], StringComparer.Ordinal);
                }
                foreach (string language in candidates.Order(StringComparer.Ordinal))
                    if (AllIsasSupported(isas, EligibleIsas(draft, id, language, major))) return (language, id);
            }
            if (fallbackSystem == null && AllIsasSupported(isas, EligibleIsas(draft, id, fallbackLanguage, major)))
                fallbackSystem = id;
        }
        return (fallbackLanguage, fallbackSystem);
    }

    private static string Choose(IReadOnlyList<NewGameOption> rows, string desired) =>
        rows.FirstOrDefault(o => o.Id == desired && o.Reason == null)?.Id ?? rows.FirstOrDefault(o => o.Reason == null)?.Id;
    private static NewGameOption Option(WizardTechnology.Option row) => new(row.Id, row.Label, row.Enabled ? null : row.Reason);
    public IReadOnlyList<NewGameOption> Languages(NewGameDraft draft) => ReadPreview("languages", null,
        () => Array.AsReadOnly(technology.Languages().Select(Option).ToArray()));
    public IReadOnlyList<NewGameOption> Engines(NewGameDraft draft) => ReadPreview("engines", draft.LanguageId,
        () => Array.AsReadOnly(technology.Engines(draft.LanguageId).Where(o => o.Id != null).Select(Option).ToArray()));
    public IReadOnlyList<NewGameOption> Teams(NewGameDraft draft) => staffing.Teams.Where(t => t.Members.Count > 0)
        .Select(t => new NewGameOption(t.DesktopId, Loc.TrF("dev.team_row", t.Name, t.Members.Count),
            development.CanTakeProject(t) ? null : TeamManager.BusyTeamStatus(t))).ToArray();
    private Team FindTeam(NewGameDraft d) => staffing.Teams.FirstOrDefault(t => t.DesktopId == d.TeamId && development.CanTakeProject(t));

    internal Dictionary<string, string> GetTargetLanguages(NewGameDraft d) => new(ReadAssignments(d), StringComparer.Ordinal);

    private Dictionary<string, string> ReadAssignments(NewGameDraft d)
    {
        return ReadPreview("assign", RouteKey(d), () => AssignTargets(d, d.SystemIds));
    }

    private Dictionary<string, string> AssignTargets(NewGameDraft d, IEnumerable<string> targetIds,
        string primary = null, IEnumerable<string> reserves = null)
    {
        var ids = targetIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
        var majors = game.GameSystemMajors(ids);
        var choices = ids.ToDictionary(id => id, id => DesiredIsas(d, id, TargetMajor(majors, id)), StringComparer.Ordinal);
        string engineLock = EngineRouteLock(d);
        return TechCoverage.Assign(primary ?? d.LanguageId, reserves ?? d.ReserveLanguageIds, ids,
            (language, id) => (language == "ASM" || engineLock == null) &&
                AllIsasSupported(choices[id], EligibleIsas(d, id, language, TargetMajor(majors, id))),
            Coverage(d.EngineId).Units);
    }

    private string EngineRouteLock(NewGameDraft d) => !game.IsExternalEngineId(d.EngineId) ? null :
        ReadPreview("routeEnginePurchase", (d.EngineId, d.TeamId),
            () => game.PreviewEnginePurchase(d.EngineId, FindTeam(d)?.Members.Count ?? 1)).Reason;

    private string CandidateLanguage(NewGameDraft d, string id, int? major, string[] isas)
    {
        // A primary match wins regardless of other targets. For a reserve, use
        // the actual project assignment with only this candidate added. Route
        // results and per-system market totals are shared across this preview.
        if (!string.IsNullOrWhiteSpace(d.LanguageId) && (d.LanguageId == "ASM" || EngineRouteLock(d) == null) &&
            AllIsasSupported(isas, EligibleIsas(d, id, d.LanguageId, major))) return d.LanguageId;
        if (d.ReserveLanguageIds.Count == 0) return null;
        return ReadPreview("candidateLanguage", (RouteKey(d), id, EncodeIds(isas)),
            () => AssignTargets(d, d.SystemIds.Append(id)).GetValueOrDefault(id));
    }

    public IReadOnlyList<NewGameSystem> Systems(NewGameDraft d)
    {
        using var preview = game.BeginGameWizardPreview();
        return ReadPreview("systems", (RouteKey(d), RewriteKey(d)), () => ReadSystems(d));
    }

    private IReadOnlyList<NewGameSystem> ReadSystems(NewGameDraft d)
        => ReadSystems(d, null, selectedOnly: false);

    private IReadOnlyList<NewGameSystem> ReadSystems(NewGameDraft d, IEnumerable<string> slice, bool selectedOnly)
    {
        var coverage = Coverage(d.EngineId);
        var selected = d.SystemIds.ToHashSet(StringComparer.Ordinal);
        var ids = (slice ?? (selectedOnly
            ? technology.GameTargetIds(selected).Distinct(StringComparer.Ordinal) : PreviewTargetIds())).ToArray();
        var assigned = ReadAssignments(d);
        var majors = game.GameSystemMajors(slice == null ? d.SystemIds : d.SystemIds.Concat(ids).Distinct(StringComparer.Ordinal));
        var selectedIsas = ReadTargetIsas(d, majors);
        var portability = SelectedIsaPortability(selectedIsas);
        string mainSystem = d.SystemIds.FirstOrDefault();
        string mainLanguage = mainSystem != null && assigned.TryGetValue(mainSystem, out var main) ? main : d.LanguageId;
        var classify = ProjectAdaptationRules.BuildAssignedClassifier(d.EngineId, mainLanguage, mainSystem, portability);
        return Array.AsReadOnly(ids.Select(id =>
        {
            bool included = selected.Contains(id);
            if (!included && slice == null)
                return new NewGameSystem(ResolveSystemName(id), new AdaptationTarget(id, false, false), ActiveUnits: coverage.Units(id));
            int? major = TargetMajor(majors, id);
            var isas = included ? selectedIsas[id] : DesiredIsas(d, id, major);
            string language = included ? assigned.GetValueOrDefault(id) : CandidateLanguage(d, id, major, isas);
            var row = IsaRoute(d.EngineId, language ?? d.LanguageId, id, major).Row;
            var target = row.AdaptationTarget with { Selected = included, IsMain = included && row.Id == mainSystem,
                IndependentTeamSize = included && d.RewriteIds.Contains(row.Id) ? 1 : 0 };
            string locked = language == null ? row.Reason ?? Loc.Tr("newgame.flow.systems") : null;
            if (language == null)
                locked = TargetIsaIssue(d, id, d.LanguageId, major, isas)?.Message ?? locked;
            var (status, reasons) = classify(language ?? d.LanguageId, target);
            var adaptation = new AdaptationTargetResult(target.SystemId, status, reasons)
            {
                Included = included && locked == null, IsMain = target.IsMain,
                LanguageId = language ?? d.LanguageId, RequiresLocalRewrite = target.RequiresRewrite
            };
            return new NewGameSystem(row.Label, target, locked,
                language, coverage.Units(row.Id), adaptation);
        }).ToArray());
    }

    public AdaptationProjectSize ProjectSize(NewGameDraft d) => ProjectSize(d, ReadAssignments(d));

    private AdaptationProjectSize ProjectSize(NewGameDraft d, IReadOnlyDictionary<string, string> assigned)
    {
        var team = FindTeam(d);
        int mainStaff = (team?.Members.Count ?? 0) - d.RewriteIds.Count;
        if (mainStaff <= 0 || d.BaseMonths <= 0 || d.Scale <= 0 || !float.IsFinite(d.Scale)) return default;
        float capacity = ReadPreview("calendarCapacity", (team, BitConverter.SingleToInt32Bits(d.Scale)),
            () => development.WizardCalendarCapacity(team, d.Scale));
        if (capacity <= 0) return default;
        double months = ProjectScopeRules.Settings.NominalMonths(d.BaseMonths, d.Scale) / capacity;
        months *= (double)team.Members.Count / mainStaff;
        months *= game.QuoteMiddleware(d.MiddlewareIds, d.SystemIds).WorkMultiplier;
        string mainSystem = d.SystemIds.FirstOrDefault();
        return new(months, mainStaff, BaseIncludesRouteMultiplier: game.IndustryYear == 1960 &&
            mainSystem != null && assigned.TryGetValue(mainSystem, out var language) && language == "ASM");
    }

    public AdaptationEstimate Estimate(NewGameDraft draft, IReadOnlyList<NewGameSystem> systems = null)
    {
        using var preview = game.BeginGameWizardPreview();
        var assigned = systems == null ? ReadAssignments(draft) : systems
            .Where(row => row.Target.Selected && row.AssignedLanguageId != null && row.LockedReason == null)
            .ToDictionary(row => row.Target.SystemId, row => row.AssignedLanguageId, StringComparer.Ordinal);
        return ConfirmedEstimate(draft, assigned);
    }

    internal AdaptationEstimate ConfirmedEstimate(NewGameDraft draft) => ConfirmedEstimate(draft, ReadAssignments(draft));

    private AdaptationEstimate ConfirmedEstimate(NewGameDraft d, IReadOnlyDictionary<string, string> assigned)
    {
        if (game.GameWizardPreview == null) return ReadConfirmedEstimate(d, assigned);
        var key = (WorkKey(d), EncodeIds(assigned.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .SelectMany(pair => new[] { pair.Key, pair.Value })));
        return ReadPreview("estimate", key, () => ReadConfirmedEstimate(d, assigned));
    }

    private AdaptationEstimate ReadConfirmedEstimate(NewGameDraft d, IReadOnlyDictionary<string, string> assigned)
    {
        if (d.SystemIds.Count == 0 || assigned.Count != d.SystemIds.Count ||
            d.SystemIds.Any(id => string.IsNullOrWhiteSpace(id) || !assigned.ContainsKey(id)) ||
            !d.RewriteIds.IsSubsetOf(d.SystemIds) || d.RewriteIds.Contains(d.SystemIds[0])) return null;
        var size = ProjectSize(d, assigned);
        if (size.TeamSize <= 0 || !double.IsFinite(size.BaseMonths) || size.BaseMonths <= 0) return null;
        var majors = game.GameSystemMajors(d.SystemIds);
        var matrix = ReadPreview("matrix", (d.EngineId, EncodeIds(d.SystemIds)), () =>
            technology.VersionedSoftwareMatrix(d.EngineId, d.SystemIds.Select(id => new SoftwareSystemSupport(id, majors.GetValueOrDefault(id)))));
        string version = ReadPreview("engineVersion", d.EngineId, () => technology.SoftwareEngineVersion(d.EngineId));
        if (d.EngineId != null && version == null) return null;
        var selections = d.SystemIds.Select((id, index) => new AdaptationSelection(id, true, d.RewriteIds.Contains(id) ? 1 : 0, index == 0)).ToArray();
        var targetIsas = ReadTargetIsas(d, majors);
        if (ValidateTargetIsas(d, assigned, majors, targetIsas) != null) return null;
        return ProjectAdaptationRules.TryEvaluateSubmission(matrix, d.LanguageId, version,
            selections, size, out var estimate, out _, assigned, ReadPortability(), targetIsasBySystem: targetIsas) &&
            d.RewriteIds.SetEquals(estimate.Targets.Where(row => row.IndependentMonths > 0).Select(row => row.SystemId)) ? estimate : null;
    }

    private int LanguageMajor(string id) => game.F11CompanyMajor(TechAvailabilityState.PlayerCompanyId, id);

    private Dictionary<string, int> LanguageMajors(IEnumerable<string> assigned) =>
        assigned.Distinct(StringComparer.Ordinal).ToDictionary(language => language, LanguageMajor, StringComparer.Ordinal);

    private WizardProjectPlan Plan(NewGameDraft d) => Plan(d, GetTargetLanguages(d));

    private WizardProjectPlan Plan(NewGameDraft d, Dictionary<string, string> assigned) => new()
    {
        LanguageId = d.LanguageId, F11LanguageMajor = LanguageMajor(d.LanguageId),
        ReserveLanguageIds = d.ReserveLanguageIds?.ToArray() ?? Array.Empty<string>(),
        TargetLanguages = assigned, TargetLanguageMajors = LanguageMajors(assigned.Values),
        SystemMajors = game.GameSystemMajors(d.SystemIds),
        TargetIsasBySystem = GetTargetIsas(d),
        EngineId = d.EngineId, MiddlewareIds = d.MiddlewareIds.ToArray(), SystemIds = d.SystemIds.ToArray(), RewriteSystemIds = d.SystemIds.Where(d.RewriteIds.Contains).ToArray(),
        TeamId = d.TeamId, TeamName = FindTeam(d)?.Name, BaseMonths = d.BaseMonths, MarketingBudget = d.MarketingBudget,
        ScalePercent = (int)MathF.Round(d.Scale * 100), IPName = d.IPName?.Trim(), Philosophy = d.Philosophy, StaggeredRelease = d.StaggeredRelease,
        RequireIsaExtensions = d.RequireIsaExtensions, SignedInstructionBuild = IsaBuild(d, assigned),
        DesignShares = d.Design.Shares(), ResourceShares = d.Resources.Shares()
    };

    public bool IsaOptimizedBuildAvailable(NewGameDraft d) => IsaBuild(d, ReadAssignments(d), requireExtensions: true).HasValue;

    private IsaBuildProfile? IsaBuild(NewGameDraft d, IReadOnlyDictionary<string, string> assigned, bool? requireExtensions = null)
    {
        string main = d.SystemIds.FirstOrDefault();
        if (main == null || !assigned.TryGetValue(main, out string language)) return null;
        var build = game.QuoteGameInstructionBuild(technology.SignedModel(main), language, requireExtensions ?? d.RequireIsaExtensions);
        var selected = GetTargetIsas(d).GetValueOrDefault(main);
        return build is { } profile &&
            selected?.Contains(WizardTechnology.NormalizeInstructionSet(profile.IsaId) ?? profile.IsaId, StringComparer.Ordinal) == true
            ? build : null;
    }

    private static string Money(decimal value) => string.Format(U01Numbers.Culture, Loc.Tr("ui.money"), value);
    public NewGameQuote Quote(NewGameDraft d, AdaptationEstimate estimate)
    {
        using var preview = game.BeginGameWizardPreview();
        if (game.GameWizardPreview == null) return ReadQuote(d, estimate);
        var result = ReadPreview("quote", (QuoteKey(d), estimate != null), () => (Quote: ReadQuote(d, estimate), CashForecast));
        CashForecast = result.CashForecast;
        return result.Quote;
    }

    private NewGameQuote ReadQuote(NewGameDraft d, AdaptationEstimate estimate)
    {
        string funds = Money(development.ProjectMarketingLimit);
        CashForecast = null;
        if (estimate == null) return new(Funds: funds);
        var assigned = ReadAssignments(d);
        if (ValidateTechnology(d, assigned) != null || d.MarketingBudget < 0) return new(Funds: funds);
        estimate = ConfirmedEstimate(d, assigned);
        if (estimate == null) return new(Funds: funds);
        var plan = Plan(d, assigned);
        var target = technology.SignedModel(d.SystemIds[0]);
        var q = development.PreviewWizardProject(plan, estimate, target);
        if (game.ProducerChoiceAvailable && q.CashDue < long.MaxValue)
        {
            long renewal = WizardTechnology.UsesProjectEngine(d.EngineId, assigned.Values) && game.IsExternalEngineId(d.EngineId)
                ? game.PreviewEnginePurchase(d.EngineId, FindTeam(d)?.Members.Count ?? 1)?.Monthly ?? 0 : 0;
            CashForecast = game.ProducerCashForecast(q.CashDue, renewal);
        }
        float? months = development.ForecastWizardMonths(d, FindTeam(d), technology.ResolveEngine(d.EngineId),
            technology.PlatformFor(d.SystemIds[0]), plan, estimate, target);
        decimal cost = (decimal)q.ContractValue + q.EstimatedLaborCost + q.B07DependencyCost + q.B07EstimatedRenewals;
        float quality = DevMenu.EstimateWizardQuality(game, development, d.Genre, d.Theme, d.Scale, Array.Empty<string>());
        string prediction = d.Philosophy switch
        {
            DesignPhilosophy.Innovative => Loc.TrF("design.philosophy.innovative.predict", quality - 5, quality + 20),
            DesignPhilosophy.Polished => Loc.TrF("design.philosophy.polished.predict", quality - 2, quality + 10),
            DesignPhilosophy.Niche => Loc.Tr("design.philosophy.niche.predict"),
            _ => Loc.TrF("design.philosophy.balanced.predict", quality - 5, quality + 8)
        };
        return new(GameProductionForecast.Duration(months), Money(cost + q.MarketingBudget), prediction,
            Money(cost), Money(q.MarketingBudget), Money(q.CashDue), funds);
    }

    public NewGameIssue Validate(NewGameDraft d, int page)
    {
        using var preview = game.BeginGameWizardPreview();
        static NewGameIssue Error(string field) => new(field, Loc.Tr("newgame.flow." + field));
        if (page == 1)
        {
            string name = d.Name?.Trim();
            if (string.IsNullOrEmpty(name) || GameTitles.LimitName(name) != name || History.Any(p => p.Name == name)) return Error("name");
            if (!Genres.Contains(d.Genre)) return Error("genre");
            if (!Themes.Contains(d.Theme)) return Error("theme");
            if (!d.Design.IsComplete) return new("design", d.Design.StatusText);
            if (!game.HasFranchiseGameRights(null, d.IPName?.Trim())) return new("ip", Loc.Tr("industry.catalogue.managed"));
        }
        if (page == 3)
            return ValidateTechnology(d, ReadAssignments(d));
        if (page == 4)
        {
            var technologyIssue = ValidateTechnology(d, ReadAssignments(d));
            if (technologyIssue != null) return technologyIssue;
            var team = FindTeam(d);
            if (team == null)
            {
                var choices = Teams(d);
                if (!choices.Any(row => row.Reason == null)) return new("team", Loc.Tr("dev.no_idle_team"));
                var previous = choices.FirstOrDefault(row => row.Id == d.TeamId);
                return new("team", NewGameWizardText.Get("replace", previous?.Label ?? NewGameWizardText.Get("team")));
            }
            if (team.Members.Count <= d.RewriteIds.Count) return new("team", Loc.Tr("newgame.flow.rewrite"));
            if (d.BaseMonths is < 1 or > 60) return Error("months");
            if (d.MarketingBudget < 0) return Error("budget");
            if (!d.Resources.IsComplete) return new("resources", d.Resources.StatusText);
            var scope = ReadPreview("scopeValidation", (team, BitConverter.SingleToInt32Bits(d.Scale), d.MarketingBudget, d.BaseMonths),
                () => development.ValidateWizardScope(d.Scale, d.MarketingBudget, d.BaseMonths, team));
            if (d.Scale > scope.HistoryMaxPercent / 100f && scope.HistoryMaxPercent < ProjectScopeRules.Settings.MaximumPercent)
                return new("scale", Loc.TrF("development.scale.history", scope.HistoryMaxPercent));
            if (!float.IsFinite(d.Scale) || d.Scale < scope.MinPercent / 100f || d.Scale > scope.HistoryMaxPercent / 100f)
                return new("scale", Loc.TrF("development.scale.limit", scope.MinPercent, scope.HistoryMaxPercent));
            var middleware = game.QuoteMiddleware(d.MiddlewareIds, d.SystemIds);
            if (!middleware.Allowed) return new("engine", middleware.Reason);
            var purchase = WizardTechnology.UsesProjectEngine(d.EngineId, ReadAssignments(d).Values) && game.IsExternalEngineId(d.EngineId)
                ? game.PreviewEnginePurchase(d.EngineId, team.Members.Count) : null;
            if (purchase is { Allowed: false }) return new("engine", purchase.Reason);
            decimal required = (decimal)scope.Economics.ContractValue + d.MarketingBudget + middleware.Upfront + (purchase?.Upfront ?? 0);
            long cash = development.ProjectMarketingLimit;
            if (required > cash) return new("budget", Loc.TrF("newgame.flow.cash", Money(required), Money(cash), Money(required - cash)));
            if (!scope.CanStart || ProjectSize(d).TeamSize == 0) return new("scale", Loc.Tr("development.scale.no_fit"));
        }
        return null;
    }

    private NewGameIssue ValidateTechnology(NewGameDraft d, IReadOnlyDictionary<string, string> assigned)
    {
        static NewGameIssue Error(string field) => new(field, Loc.Tr("newgame.flow." + field));
        if (d.SystemIds.Count == 0) return new("systems", Loc.UiText("请在本页添加至少一个目标系统。",
            "Add at least one target system on this page."));
        var languages = Languages(d).Where(row => row.Reason == null).Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
        if (!languages.Contains(d.LanguageId) || d.ReserveLanguageIds == null ||
            d.ReserveLanguageIds.Any(id => id == d.LanguageId || !languages.Contains(id)) ||
            d.ReserveLanguageIds.Distinct(StringComparer.Ordinal).Count() != d.ReserveLanguageIds.Count) return Error("language");
        if (d.EngineId != null && !Engines(d).Any(x => x.Id == d.EngineId && x.Reason == null)) return Error("engine");
        if (d.SystemIds.Count == 0 || d.SystemIds.Any(string.IsNullOrWhiteSpace) ||
            d.SystemIds.Distinct(StringComparer.Ordinal).Count() != d.SystemIds.Count) return Error("systems");
        var majors = game.GameSystemMajors(d.SystemIds);
        var selectedIsas = ReadTargetIsas(d, majors);
        var isaIssue = ValidateTargetIsas(d, assigned, majors, selectedIsas);
        if (isaIssue != null) return isaIssue;
        if (assigned.Count != d.SystemIds.Count)
            return EngineRouteLock(d) is { } engineLock ? new("engine", engineLock) : Error("systems");
        if (d.RequireIsaExtensions && IsaBuild(d, assigned) == null)
            return new("systems", Loc.UiText("主目标或其分配语言当前无法构建所需的指令集扩展。",
                "The main target or its assigned language cannot build the required instruction-set extensions."));
        if (d.RewriteIds.Count == 0) return null;
        string mainSystem = d.SystemIds[0];
        string mainLanguage = assigned[mainSystem];
        var coverage = Coverage(d.EngineId);
        var portability = SelectedIsaPortability(selectedIsas);
        foreach (string system in d.RewriteIds)
        {
            if (system == mainSystem || !assigned.TryGetValue(system, out string language) ||
                ProjectAdaptationRules.ClassifyAssigned(language, d.EngineId, coverage.Row(language, system).AdaptationTarget,
                    mainLanguage, mainSystem, portability).Status != AdaptationStatus.Rewrite) return Error("systems");
        }
        return null;
    }

    public NewGameIssue Submit(NewGameDraft d)
    {
        NewGameIssue Changed() => new("team", Loc.Tr("newgame.flow.recheck"));
        if (submitting || created != null) return Changed();
        using var authority = game.SuspendGameWizardPreview();
        submitting = true;
        try
        {
            NewGameIssue Check(IReadOnlyDictionary<string, string> languages) => Validate(d, 1) ?? ValidateTechnology(d, languages) ?? Validate(d, 4);
            var assigned = GetTargetLanguages(d);
            var issue = Check(assigned) ?? TechnologyMandate.ValidateApproved(d);
            if (issue != null) return issue;
            var estimate = ConfirmedEstimate(d, assigned);
            if (estimate == null) return new("systems", Loc.Tr("newgame.flow.systems"));
            var team = FindTeam(d);
            var plan = Plan(d, assigned) with { TechnologyMandate = TechnologyMandate.SignedMandate(d) };
            var target = technology.SignedModel(d.SystemIds[0]);
            var quote = development.PreviewWizardProject(plan, estimate, target);
            bool ValidNow()
            {
                var currentLanguages = GetTargetLanguages(d);
                if (plan.RequireIsaExtensions != d.RequireIsaExtensions || !SameMap(assigned, currentLanguages) ||
                    Check(currentLanguages) != null || FindTeam(d) != team ||
                    TechnologyMandate.ValidateApproved(d) != null ||
                    plan.F11LanguageMajor != LanguageMajor(d.LanguageId) ||
                    !SameMap(plan.SystemMajors, game.GameSystemMajors(d.SystemIds)) ||
                    !WizardProjectPlan.SameTargetIsas(plan.TargetIsasBySystem, GetTargetIsas(d)) ||
                    !SameMap(plan.TargetLanguageMajors, LanguageMajors(currentLanguages.Values)) ||
                    plan.SignedInstructionBuild != IsaBuild(d, currentLanguages)) return false;
                var current = ConfirmedEstimate(d, currentLanguages);
                return current != null && SameEstimate(estimate, current) &&
                    development.PreviewWizardProject(plan, current, technology.SignedModel(d.SystemIds[0])).Equals(quote);
            }
            created = development.CreateWizardProject(d.Name.Trim(), d.Genre, d.Theme, technology.PlatformFor(d.SystemIds[0]), team,
                technology.ResolveEngine(d.EngineId), plan, estimate, ValidNow, target);
            if (created == null) return Check(GetTargetLanguages(d)) ?? TechnologyMandate.ValidateApproved(d) ?? Changed();
            created.ReleaseEvidence.RandomTitle = d.Name == suggestedName;
            if (game.CanEditProducer(created)) game.SetProducer(created, Leadership.Delegated ? Leadership.Permit : 0);
            if (Leadership.Delegated) Leadership.Appoint(created, team);
            TechnicalAuthorization.ApplySigned(game, created, team);
            return null;
        }
        finally { submitting = false; }
    }

    private static bool SameMap<T>(IReadOnlyDictionary<string, T> left, IReadOnlyDictionary<string, T> right) =>
        left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var value) && EqualityComparer<T>.Default.Equals(pair.Value, value));

    private static bool SameEstimate(AdaptationEstimate left, AdaptationEstimate right) =>
        left.Targets.Count == right.Targets.Count && (left with { Targets = right.Targets }).Equals(right) &&
        left.Targets.Zip(right.Targets).All(pair =>
            pair.First.SystemId == pair.Second.SystemId && pair.First.LanguageId == pair.Second.LanguageId &&
            pair.First.Status == pair.Second.Status && pair.First.IsMain == pair.Second.IsMain &&
            pair.First.Included == pair.Second.Included && pair.First.PersonMonths == pair.Second.PersonMonths &&
            pair.First.AdditionalIsaPersonMonths == pair.Second.AdditionalIsaPersonMonths &&
            pair.First.TargetIsaIds.SequenceEqual(pair.Second.TargetIsaIds) &&
            SameIsaWork(pair.First.IsaWork, pair.Second.IsaWork) &&
            pair.First.IndependentMonths == pair.Second.IndependentMonths &&
            pair.First.ImplementationSystemIds.SequenceEqual(pair.Second.ImplementationSystemIds) &&
            pair.First.ModulePersonMonths.Count == pair.Second.ModulePersonMonths.Count &&
            pair.First.ModulePersonMonths.All(module => pair.Second.ModulePersonMonths.TryGetValue(module.Key, out double work) && work == module.Value));

    private static bool SameIsaWork(AdaptationIsaWork left, AdaptationIsaWork right) =>
        left == null || right == null ? left == right :
        left.AssetAndLevelPersonMonths == right.AssetAndLevelPersonMonths &&
        left.SystemIntegrationPersonMonths == right.SystemIntegrationPersonMonths &&
        left.IsaVerificationPersonMonths == right.IsaVerificationPersonMonths &&
        left.AssemblyCores.SequenceEqual(right.AssemblyCores);
}

internal sealed class ProjectLeadership
{
    internal bool Delegated { get; private set; }
    internal int Permit = 2;
    internal static string Approve => Loc.UiText("批准执行", "Approve plan");
    internal static string Direct => Loc.UiText("亲自操刀", "Direct control");
    internal static string DelegateLabel => Loc.UiText("授权团队", "Delegate to team");
    internal void AddMode(VBoxContainer parent, Action change)
    {
        var card = WorkspaceUi.Card(parent, WorkspaceUi.Soft);
        card.Name = "ProjectLeadershipMode";
        var row = WorkspaceUi.Actions();
        card.AddChild(row);
        var group = new ButtonGroup();
        void Mode(bool delegated, string text)
        {
            var button = WorkspaceUi.ActionButton(text, () => {
                if (Delegated == delegated) return;
                Delegated = delegated;
                change();
            }, primary: delegated == Delegated);
            button.ToggleMode = true;
            button.ButtonGroup = group;
            button.ButtonPressed = delegated == Delegated;
            row.AddChild(button);
        }
        Mode(false, Direct);
        Mode(true, DelegateLabel);
        card.AddChild(WorkspaceUi.Text(Delegated
            ? Loc.UiText("你定方向，团队拟定分工。批准前可调整方案。", "Set the direction and review the team’s assignments before approval.")
            : Loc.UiText("亲自规划制作细节，决定团队分工。", "Plan production details and choose who does what."), 13, WorkspaceUi.Muted));
    }

    internal void AddPermit(VBoxContainer parent, GameManager game)
    {
        if (!Delegated) return;
        if (game.ProducerChoiceAvailable)
            GameManager.AddProducerChoice(parent, Permit, mode => Permit = mode);
        else parent.AddChild(WorkspaceUi.Text(Loc.UiText("团队负责分工，后续决策由你审批。", "The team assigns leads. You retain production decisions."), 13, WorkspaceUi.Muted));
    }

    private ProjectLeads proposal = new();
    private Team selected;
    private int axes;
    internal void Edit(GameManager game, Team team, bool online, Label label)
    {
        if (team == null || team != selected || axes != (online ? 6 : 5)) return;
        var plan = proposal;
        int count = axes;
        bool Active() => GodotObject.IsInstanceValid(label) && label.IsInsideTree() && plan == proposal;
        game.OpenLeadEditor(team.Name, plan, count, false, Active,
            () => team.Members.Where(ProjectLeads.Present).ToArray(), () => (1 << count) - 1,
            saved: () => { if (Active()) label.Text = Brief(team, online); });
    }

    internal string Brief(Team team, bool online = false)
    {
        if (team == null) return Loc.Tr("dev.no_idle_team");
        int count = online ? 6 : 5;
        var roster = team.Members.Where(ProjectLeads.Present).ToArray();
        if (team != selected || axes != count)
        {
            selected = team;
            axes = count;
            proposal = new ProjectLeads();
            proposal.Owners = proposal.Recommend(roster, (1 << count) - 1, false);
        }
        foreach (int id in proposal.Owners.Where(id => id > 0 && !roster.Any(e => e.Id == id)).ToArray()) proposal.RemoveEmployee(id);
        var ids = proposal.Owners;
        var rows = new List<string> { team.Name };
        for (int i = 0; i < count; i++)
        {
            var person = team.Members.FirstOrDefault(e => e.Id == ids[i] && ids[i] > 0);
            rows.Add(GameManager.LeadAxis(i, false) + " · " + (person?.DisplayName ?? Loc.UiText("待任命", "Vacant")) +
                ((proposal.Locked & (1 << i)) == 0 ? "" : Loc.UiText(" · 已锁定", " · Locked")));
        }
        return string.Join("\n", rows);
    }

    internal void Appoint(GameProject project, Team team)
    {
        if (team != selected) return;
        project.ModuleLeads.Owners = (int[])proposal.Owners.Clone();
        project.ModuleLeads.Locked = proposal.Locked;
    }
}
