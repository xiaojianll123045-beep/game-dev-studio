using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

internal readonly record struct WizardSystemDirectoryEntry(string Id, string Label, double Units, bool Selected,
    string AssignedLanguageId, string LockedReason, AdaptationStatus Status, bool CanSelect, IReadOnlyList<string> ReasonKeys);

internal sealed record NewGamePreview(IReadOnlyList<NewGameOption> Languages, IReadOnlyList<NewGameOption> Engines,
    IReadOnlyList<NewGameSystem> Systems, AdaptationEstimate Estimate, NewGameQuote Quote, bool IsaOptimizedAvailable,
    NewGameIssue Issue);

internal sealed partial class NewGameWorkflow
{
    internal IDisposable BeginPreview() => game.BeginGameWizardPreview();

    internal IReadOnlyList<NewGameSystem> PreviewSelectedSystems(NewGameDraft draft)
    {
        using var scope = BeginPreview();
        return ReadPreview("selectedSystems", (RouteKey(draft), RewriteKey(draft)), () => ReadSystems(draft, null, selectedOnly: true));
    }

    // Directory entries retain original catalog order. The caller applies its existing filter and sort.
    internal IReadOnlyList<WizardSystemDirectoryEntry> PreviewSystemDirectory(NewGameDraft draft)
    {
        using var scope = BeginPreview();
        return ReadPreview("systemDirectory", (RouteKey(draft), RewriteKey(draft)), () => ReadSystemDirectory(draft));
    }

    // Selected rows use the draft assignment. Each unselected row previews adding just that OS to the draft.
    internal IReadOnlyList<NewGameSystem> PreviewSystemDetails(NewGameDraft draft, IEnumerable<string> targetIds)
    {
        using var scope = BeginPreview();
        var requested = targetIds.Distinct(StringComparer.Ordinal).ToArray();
        if (requested.Length == 0) return Array.Empty<NewGameSystem>();
        var wanted = requested.ToHashSet(StringComparer.Ordinal);
        var found = technology.GameTargetIds(wanted).ToHashSet(StringComparer.Ordinal);
        return ReadSystems(draft, requested.Where(found.Contains).ToArray(), selectedOnly: false);
    }

    private string[] PreviewTargetIds() => ReadPreview("targetIds", null,
        () => technology.GameTargetIds().Distinct(StringComparer.Ordinal).ToArray());

    private Dictionary<string, string> ReadCandidateAssignments(NewGameDraft draft, HashSet<string> selected) =>
        ReadPreview("candidateAssignments", RouteKey(draft), () => Coverage(draft.EngineId).Assign(draft.LanguageId,
            [], PreviewTargetIds().Where(id => !selected.Contains(id))));

    private IReadOnlyList<WizardSystemDirectoryEntry> ReadSystemDirectory(NewGameDraft draft)
    {
        var coverage = Coverage(draft.EngineId);
        var selected = draft.SystemIds.ToHashSet(StringComparer.Ordinal);
        var assigned = ReadAssignments(draft);
        string mainSystem = draft.SystemIds.FirstOrDefault();
        string mainLanguage = mainSystem != null && assigned.TryGetValue(mainSystem, out var main) ? main : draft.LanguageId;
        var selectedIsas = GetTargetIsas(draft);
        var classify = ProjectAdaptationRules.BuildAssignedClassifier(draft.EngineId, mainLanguage, mainSystem, SelectedIsaPortability(selectedIsas));
        return Array.AsReadOnly(PreviewTargetIds().Select(id =>
        {
            bool included = selected.Contains(id);
            if (!included) return new WizardSystemDirectoryEntry(id, ResolveSystemName(id), coverage.Units(id),
                false, null, null, AdaptationStatus.UnknownSystem, true, []);
            assigned.TryGetValue(id, out string language);
            var row = coverage.Row(language ?? draft.LanguageId, id);
            var target = row.AdaptationTarget with { IsMain = included && row.Id == mainSystem };
            var (status, reasons) = classify(language ?? draft.LanguageId, target);
            return new WizardSystemDirectoryEntry(id, row.Label, coverage.Units(row.Id), included, language,
                language == null ? row.Reason ?? Loc.Tr("newgame.flow.systems") : null, status,
                true, reasons);
        }).ToArray());
    }

    // The caller can open a scope around more than one query in a single UI event.
    // Start a fresh scope after transactions, and never retain it beyond the event.
    internal NewGamePreview Preview(NewGameDraft draft, int page, bool includeIsa = false, bool includeAllSystems = true)
    {
        using var scope = BeginPreview();
        var languages = Languages(draft);
        var engines = Engines(draft);
        var systems = includeAllSystems ? Systems(draft) : PreviewSelectedSystems(draft);
        bool isa = (includeIsa || draft.RequireIsaExtensions) && IsaOptimizedBuildAvailable(draft);
        var estimate = Estimate(draft, systems);
        var quote = Quote(draft, estimate);
        return new(languages, engines, systems, estimate, quote, isa, Validate(draft, page));
    }

    internal TechMarketSnapshot PreviewMarket() => TechMarket.Capture(game);
    internal TechMarketSnapshot PreviewAudienceMarket() => TechMarket.CaptureAudience(game);

    private T ReadPreview<T>(string query, object input, Func<T> read) => game.GameWizardPreview is { } scope
        ? scope.Get((this, query, input), read) : read();

    private WizardGameCoverage Coverage(string engineId) => ReadPreview("coverage", engineId,
        () => new WizardGameCoverage(game, technology, engineId));

    private AdaptationPortability ReadPortability() => ReadPreview("portability", null,
        () => ProjectAdaptationRules.Portability(game));

    private static object RouteKey(NewGameDraft draft) =>
        (draft.LanguageId, draft.EngineId, draft.TeamId, EncodeIds(draft.ReserveLanguageIds), MarketSelectionKey(draft));

    private static (string Targets, string Isas) MarketSelectionKey(NewGameDraft draft) =>
        (EncodeIds(draft.SystemIds), EncodeIds(draft.SystemIds.Where(id => id != null && draft.TargetIsasBySystem.ContainsKey(id))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .SelectMany(id => new[] { id, EncodeIds(WizardProjectPlan.NormalizeIsaIds(draft.TargetIsasBySystem[id])) })));

    private static string RewriteKey(NewGameDraft draft) => EncodeIds(draft.RewriteIds.Order(StringComparer.Ordinal));

    private static object WorkKey(NewGameDraft draft) => (RouteKey(draft), RewriteKey(draft),
        EncodeIds(draft.MiddlewareIds), draft.TeamId, draft.BaseMonths, BitConverter.SingleToInt32Bits(draft.Scale));

    private static object QuoteKey(NewGameDraft draft) => (WorkKey(draft), draft.MarketingBudget, draft.Genre, draft.Theme,
        draft.Philosophy, draft.IPName, draft.StaggeredRelease, draft.RequireIsaExtensions,
        draft.Design[0], draft.Design[1], draft.Design[2], draft.Design[3], draft.Design[4],
        draft.Resources[0], draft.Resources[1], draft.Resources[2]);

    // Length prefixes preserve nulls, duplicates, and order without hash collisions.
    private static string EncodeIds(IEnumerable<string> ids)
    {
        if (ids == null) return null;
        var key = new StringBuilder();
        foreach (string id in ids)
        {
            if (id == null) key.Append("-:");
            else key.Append(id.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(id);
        }
        return key.ToString();
    }
}
