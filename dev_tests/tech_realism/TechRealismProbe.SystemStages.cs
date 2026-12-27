#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class TechRealismProbe
{
    private static void CheckWizardSystemStages(GameManager game, WizardTechnology technology, NewGameDraft draft)
    {
        using var preview = game.BeginGameWizardPreview();
        var targets = Perf("SystemsStage.TargetIds", () => technology.GameTargetIds().Distinct(StringComparer.Ordinal).ToArray());
        var coverage = new WizardGameCoverage(game, technology, draft.EngineId);
        var languages = draft.ReserveLanguageIds.Prepend(draft.LanguageId).Distinct(StringComparer.Ordinal).ToArray();
        var rows = Perf("SystemsStage.ReadRows", () => languages.Select(language =>
            targets.Select(id => coverage.Row(language, id)).ToArray()).ToArray());
        var totals = Perf("SystemsStage.InstallTotals", () => targets.Select(coverage.Units).ToArray());
        var assigned = Perf("SystemsStage.AssignCached", () => coverage.Assign(draft.LanguageId, draft.ReserveLanguageIds, targets));
        var selected = draft.SystemIds.ToHashSet(StringComparer.Ordinal);
        string main = draft.SystemIds.FirstOrDefault();
        string mainLanguage = main == null ? draft.LanguageId : assigned.GetValueOrDefault(main, draft.LanguageId);
        var inputs = targets.Select(id => (Language: assigned.GetValueOrDefault(id, draft.LanguageId),
            Target: coverage.Row(assigned.GetValueOrDefault(id, draft.LanguageId), id).AdaptationTarget with
            { Selected = selected.Contains(id), IsMain = id == main })).ToArray();
        var portability = ProjectAdaptationRules.Portability(game);
        Perf("SystemsStage.Portability", () => targets.Select(portability.Profile).ToArray());
        Perf("SystemsStage.Classify", () => inputs.Select(input => ProjectAdaptationRules.ClassifyAssigned(input.Language,
            draft.EngineId, input.Target, mainLanguage, main, portability)).ToArray());
        GD.Print($"WIZARD_PERF CASE PASS systems-stages targets={targets.Length} languages={languages.Length} rows={rows.Sum(group => group.Length)} active={totals.Count(total => total > 0)}");
    }
}
#endif
