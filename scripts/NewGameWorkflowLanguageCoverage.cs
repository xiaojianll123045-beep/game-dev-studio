using System;
using System.Collections.Generic;
using System.Linq;
using TargetIsa = WizardMarketSelection.TargetIsa;

internal sealed partial class NewGameWorkflow
{
    private sealed record CoverageTarget(string Id, int? Major, string[] Isas)
    {
        internal IEnumerable<TargetIsa> Routes => Isas.Select(isa => new TargetIsa(Id, isa));
    }

    private IReadOnlyDictionary<string, double> TargetDeviceUnits(string id, int major, bool physical = false) =>
        ReadPreview("deviceIsaUnits", (id, major, physical),
        () => game.WizardMarketTargetDevices(id, major).GroupBy(row => row.Isa, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(row => row.Device)
                .Distinct<TechMarketDevice>(ReferenceEqualityComparer.Instance)
                .Sum(row => physical ? row.ActiveUnits : row.AudienceUnits), StringComparer.Ordinal));

    private WizardMarketSelection SelectionMarket(IEnumerable<CoverageTarget> targets) => new(targets.SelectMany(target =>
        game.WizardMarketTargetDevices(target.Id, target.Major ?? 0).Where(row => target.Isas.Contains(row.Isa, StringComparer.Ordinal))
            .Select(row => (new TargetIsa(target.Id, row.Isa), row.Device))));

    private sealed record CoverageRoute(string[] Technical, string[] Ready, string Reason, string LockReason);

    private CoverageRoute ReadCoverageRoute(NewGameDraft draft, CoverageTarget target, NewGameOption option)
    {
        var (readyRow, ready) = IsaRoute(draft.EngineId, option.Id, target.Id, target.Major);
        var (technicalRow, technical) = readyRow.Enabled ? (readyRow, ready) :
            IsaRoute(draft.EngineId, option.Id, target.Id, target.Major, technical: true);
        var potential = target.Isas.Intersect(technical, StringComparer.Ordinal).ToArray();
        string engineLock = option.Id == "ASM" ? null : EngineRouteLock(draft);
        var signable = engineLock == null ? target.Isas.Intersect(ready, StringComparer.Ordinal).ToArray() : [];
        string reason = AllIsasSupported(target.Isas, potential) ? null : technicalRow.Reason ?? MissingIsaReason;
        string locked = potential.Length > signable.Length ? readyRow.Reason ?? option.Reason ?? engineLock : null;
        return new(potential, signable, reason, locked);
    }

    private static NewGameSupport Support(int supported, int requested, bool hasTargets) => !hasTargets ? NewGameSupport.NoTargets :
        supported == 0 ? NewGameSupport.Unsupported : supported == requested ? NewGameSupport.Full : NewGameSupport.Partial;

    public IReadOnlyList<NewGameSystemLanguage> ReadSystemLanguages(NewGameDraft draft, string systemId)
    {
        using var preview = BeginPreview();
        if (string.IsNullOrWhiteSpace(systemId) || !technology.GameTargetIds(new HashSet<string>(StringComparer.Ordinal) { systemId })
            .Contains(systemId, StringComparer.Ordinal)) return [];
        int? major = TargetMajor(game.GameSystemMajors([systemId]), systemId);
        var target = new CoverageTarget(systemId, major, DesiredIsas(draft, systemId, major));
        var physicalTarget = target with { Isas = WizardProjectPlan.NormalizeIsaIds(PhysicalIsas(systemId, major).Concat(target.Isas)) };
        var units = TargetDeviceUnits(systemId, major ?? 0, physical: true);
        return Languages(draft).Select(option =>
        {
            var route = ReadCoverageRoute(draft, target, option);
            var all = ReadCoverageRoute(draft, physicalTarget, option);
            return new NewGameSystemLanguage(option, Support(route.Technical.Length, target.Isas.Length, true), all.Technical,
                route.Technical.Sum(isa => units.GetValueOrDefault(isa)), route.Reason,
                AllIsasSupported(target.Isas, route.Ready) ? target.Isas.Sum(isa => units.GetValueOrDefault(isa)) : 0,
                route.LockReason ?? all.LockReason, all.Ready);
        }).ToArray();
    }

    public NewGameLanguageCoverage LanguageCoverage(NewGameDraft draft)
    {
        using var preview = BeginPreview();
        return ReadPreview("languageCoverage", QuoteKey(draft), () => ReadLanguageCoverage(draft));
    }

    private NewGameLanguageCoverage ReadLanguageCoverage(NewGameDraft draft)
    {
        var options = Languages(draft);
        var ids = draft.SystemIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
        var majors = game.GameSystemMajors(ids);
        var targets = ids.Select(id => new CoverageTarget(id, TargetMajor(majors, id),
            DesiredIsas(draft, id, TargetMajor(majors, id)))).ToArray();
        var market = ReadPreview("selectionMarket", MarketSelectionKey(draft), () => SelectionMarket(targets));
        var baseline = ReadAssignments(draft);
        double covered = market.Units(AssignedRoutes(baseline));
        var uncovered = targets.Where(target => !baseline.ContainsKey(target.Id)).Select(target =>
            new NewGameOption(target.Id, ResolveSystemName(target.Id),
                TargetIsaIssue(draft, target.Id, draft.LanguageId, target.Major, target.Isas)?.Message)).ToArray();
        // Only selected targets are expanded. Each (engine, language, OS major) route is cached for this event.
        var rows = new List<NewGameLanguageCoverageRow>(options.Count);
        var additions = new List<(NewGameOption Option, string[] Ids, double Units)>();
        int requested = targets.Sum(target => Math.Max(1, target.Isas.Length));
        foreach (var option in options)
        {
            var routes = targets.Select(target => (Target: target, Route: ReadCoverageRoute(draft, target, option))).ToArray();
            var readyIds = routes.Where(row => AllIsasSupported(row.Target.Isas, row.Route.Ready))
                .Select(row => row.Target.Id).ToHashSet(StringComparer.Ordinal);
            var technicalRoutes = routes.SelectMany(row => row.Route.Technical.Select(isa => new TargetIsa(row.Target.Id, isa))).ToArray();
            double potential = market.Units(technicalRoutes);
            var status = Support(technicalRoutes.Length, requested, targets.Length > 0);
            bool canComplete = targets.Length > 0 && option.Reason == null && readyIds.Count < targets.Length &&
                targets.All(target => readyIds.Contains(target.Id) || draft.ReserveLanguageIds.Any(reserve => reserve != option.Id &&
                    AllIsasSupported(target.Isas, EligibleIsas(draft, target.Id, reserve, target.Major))));
            rows.Add(new(option, status, potential, market.SelectedUnits > 0 ? potential / market.SelectedUnits : null, canComplete,
                targets.Length == 0 || technicalRoutes.Length > 0 ? ProjectAdaptationRules.DevelopmentRouteEfficiency(option.Id, draft.EngineId) : null,
                routes.Select(row => row.Route.Reason).FirstOrDefault(reason => reason != null),
                market.Units(targets.Where(target => readyIds.Contains(target.Id)).SelectMany(target => target.Routes)),
                routes.Select(row => row.Route.LockReason).FirstOrDefault(reason => reason != null) ?? option.Reason));
            if (option.Reason != null || option.Id == draft.LanguageId || draft.ReserveLanguageIds.Contains(option.Id)) continue;
            // Appending a reserve can change priority, but cannot invalidate any currently assignable OS.
            var addedIds = ids.Where(id => !baseline.ContainsKey(id) && readyIds.Contains(id)).ToArray();
            if (addedIds.Length == 0) continue;
            var addedSet = addedIds.ToHashSet(StringComparer.Ordinal);
            double incremental = market.Units(targets.Where(target => baseline.ContainsKey(target.Id) || addedSet.Contains(target.Id))
                .SelectMany(target => target.Routes)) - covered;
            additions.Add((option, addedIds, Math.Max(0, incremental)));
        }

        var suggestions = additions.OrderByDescending(addition => addition.Units).ThenByDescending(addition => addition.Ids.Length)
            .ThenBy(addition => addition.Option.Id, StringComparer.Ordinal).Take(3).ToArray();
        // A single baseline forecast and a forecast for each displayed suggestion, never one per language row.
        var before = suggestions.Length == 0 ? default : ForecastAssignedSubset(draft, baseline, draft.ReserveLanguageIds);
        var recommendations = suggestions.Select(suggestion =>
        {
            var reserves = draft.ReserveLanguageIds.Append(suggestion.Option.Id).ToArray();
            var after = before.Months.HasValue ? ForecastAssignedSubset(draft, AssignTargets(draft, ids, reserves: reserves), reserves) : default;
            return new NewGameReserveRecommendation(suggestion.Option, suggestion.Ids, suggestion.Units,
                after.Months - before.Months, before.Reason ?? after.Reason, before.Months, after.Months);
        }).ToArray();
        return new(market.SelectedUnits, covered, rows.AsReadOnly(), uncovered, recommendations);

        IEnumerable<TargetIsa> AssignedRoutes(IReadOnlyDictionary<string, string> map) =>
            targets.Where(target => map.ContainsKey(target.Id)).SelectMany(target => target.Routes);
    }

    private (double? Months, string Reason) ForecastAssignedSubset(NewGameDraft source, IReadOnlyDictionary<string, string> map,
        IEnumerable<string> reserves)
    {
        string main = source.SystemIds.FirstOrDefault();
        if (main == null || !map.ContainsKey(main)) return (null, Loc.UiText(
            "当前可分配范围不含主系统，无法比较同一主系统的工期。",
            "The assignable baseline excludes the main system, so its schedule cannot be compared."));
        var team = FindTeam(source);
        if (team == null) return (null, Loc.UiText("请先选择可用团队以估算工期。", "Select an available team to estimate the schedule."));
        var subset = new NewGameDraft
        {
            SystemIds = source.SystemIds.Where(map.ContainsKey).ToList(), TargetIsasBySystem = source.TargetIsasBySystem,
            LanguageId = source.LanguageId, ReserveLanguageIds = reserves.ToList(), EngineId = source.EngineId,
            TeamId = source.TeamId, Scale = source.Scale, BaseMonths = source.BaseMonths, MarketingBudget = source.MarketingBudget,
            MiddlewareIds = source.MiddlewareIds, RewriteIds = source.RewriteIds.Where(map.ContainsKey).ToHashSet(StringComparer.Ordinal),
            RequireIsaExtensions = source.RequireIsaExtensions, StaggeredRelease = source.StaggeredRelease,
            Genre = source.Genre, Theme = source.Theme, Resources = source.Resources, Design = source.Design,
            IPName = source.IPName, Philosophy = source.Philosophy
        };
        if (subset.RewriteIds.Count != source.RewriteIds.Count) return (null, Loc.UiText(
            "当前可分配范围缺少独立重写目标，无法保留相同的团队分配。",
            "An independent rewrite is outside the assignable subset, so staffing cannot be held constant."));
        var issue = ValidateTechnology(subset, map);
        if (issue != null) return (null, issue.Message);
        var estimate = ConfirmedEstimate(subset, map);
        float? months = estimate == null ? null : development.ForecastWizardMonths(subset, team, technology.ResolveEngine(subset.EngineId),
            technology.PlatformFor(main), Plan(subset, new Dictionary<string, string>(map, StringComparer.Ordinal)), estimate, technology.SignedModel(main));
        return months is float value && float.IsFinite(value) ? (value, null) : (null, Loc.UiText(
            "当前团队、规模或开发路线无法生成日历工期。", "No calendar forecast is available for this team, scope or development route."));
    }
}
