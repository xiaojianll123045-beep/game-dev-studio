using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class LateOpeningLanguageProbe : Node
{
    public bool RunProbe(int year, string seed)
    {
        try
        {
            Probe(year, ulong.Parse(seed));
            return true;
        }
        catch (Exception error)
        {
            GD.PushError($"OPENING_LANG failed: {error}");
            return false;
        }
    }

    private void Probe(int year, ulong seed)
    {
        var game = GetTree().CurrentScene as GameManager ?? Services.GameManager;
        var annual = game.AnnualHistory;
        if (annual.StartYear != year || annual.WorldSeed != seed || annual.RulesVersion != WorldAnnualEngine.PooledRulesVersion)
            throw new InvalidOperationException($"Unexpected opening {annual.StartYear}/{annual.WorldSeed}/{annual.RulesVersion}");
        var os = annual.Snapshot.OperatingSystems;
        var active = os.Installations.Where(row => row.SystemId != null && row.Units > 0).GroupBy(row => row.SystemId)
            .Select(group => (Id: group.Key, Units: group.Sum(row => row.Units))).OrderByDescending(row => row.Units)
            .ThenBy(row => row.Id, StringComparer.Ordinal).ToArray();
        var tutorial = game.GetNode<TutorialManager>("TutorialManager");
        var workflow = new NewGameWorkflow(game,
            () => tutorial.GetAvailableGenres().Where(genre => GameInitialUnlocks.IsGenreUnlocked(genre, game.WorldTechnology)).ToArray(),
            () => tutorial.GetAvailableThemes().Where(theme => GameInitialUnlocks.IsThemeUnlocked(theme, game.WorldTechnology)).ToArray());
        var draft = workflow.CreateDraft(out _);
        var initialEngine = draft.EngineId;
        GD.Print($"OPENING_LANG year={year} seed={seed} rules={annual.RulesVersion} hash={annual.SnapshotHash} activeOS={active.Length} " +
            $"annualLanguages={annual.Snapshot.Languages.Length} annualPortLanguages={os.Versions.SelectMany(row => row.Ports).SelectMany(row => row.LanguageIds).Distinct().Count()} " +
            $"initialPrimary={draft.LanguageId} initialEngine={draft.EngineId ?? "none"} initialTargets={Join(draft.SystemIds)}");
        foreach (var option in workflow.Languages(draft))
            GD.Print($"OPENING_LANG CATALOG {option.Id} {option.Label} reason={option.Reason ?? "-"}");

        var candidates = new List<(string System, string Isa, string Language)>();
        int fullSystems = 0, partialSystems = 0, readySystems = 0, readySingleSystems = 0, readySingleRoutes = 0, singleRoutes = 0;
        int noEngineFull = 0, noEnginePartial = 0, noEngineReady = 0, noEngineSingleSystems = 0, noEngineSingleRoutes = 0;
        long total = active.Sum(row => row.Units);
        foreach (var target in active)
        {
            draft.SystemIds = [target.Id];
            draft.TargetIsasBySystem.Clear();
            var architecture = workflow.ReadTargetArchitectures(draft, target.Id);
            if (architecture == null)
            {
                GD.Print($"OPENING_LANG OS {target.Id} active={target.Units} absentFromWizard=true");
                continue;
            }
            bool largest = target.Id == active[0].Id;
            var selected = architecture.Architectures.Where(row => row.Selected).Select(row => row.IsaId).ToArray();
            GD.Print($"OPENING_LANG OS {target.Id} {architecture.SystemName} major={architecture.Major} active={target.Units} share={(double)target.Units / total:P2} default={Join(selected)}");
            if (largest)
                foreach (var port in os.Versions.Single(row => row.SystemId == target.Id && row.Major == architecture.Major).Ports)
                    GD.Print($"OPENING_LANG TOP annualPort={port.IsaId} lang={Join(port.LanguageIds)} tech={Join(port.CapabilityTechIds)}");
            string initialRoute = initialEngine ?? "initial-none";
            var all = InspectScope(workflow, draft, target.Id, selected, null, largest, initialRoute);
            draft.EngineId = null;
            var direct = InspectScope(workflow, draft, target.Id, selected, null, largest, "no-engine-control", candidates);
            noEngineFull += direct.Full ? 1 : 0;
            noEnginePartial += direct.Partial ? 1 : 0;
            noEngineReady += direct.Ready ? 1 : 0;
            draft.EngineId = initialEngine;
            fullSystems += all.Full ? 1 : 0;
            partialSystems += all.Partial ? 1 : 0;
            readySystems += all.Ready ? 1 : 0;
            bool anyReady = false, anyDirect = false;
            foreach (var isa in architecture.Architectures.Where(row => row.CanSelect).Select(row => row.IsaId))
            {
                draft.TargetIsasBySystem[target.Id] = new(StringComparer.Ordinal) { isa };
                var one = InspectScope(workflow, draft, target.Id, [isa], isa, false, initialRoute);
                draft.EngineId = null;
                var directOne = InspectScope(workflow, draft, target.Id, [isa], isa, false, "no-engine-control", candidates);
                draft.EngineId = initialEngine;
                singleRoutes++;
                readySingleRoutes += one.Ready ? 1 : 0;
                noEngineSingleRoutes += directOne.Ready ? 1 : 0;
                anyReady |= one.Ready;
                anyDirect |= directOne.Ready;
            }
            readySingleSystems += anyReady ? 1 : 0;
            noEngineSingleSystems += anyDirect ? 1 : 0;
        }
        GD.Print($"OPENING_LANG SUMMARY activeOS={active.Length} defaultFullOS={fullSystems} defaultPartialOS={partialSystems} " +
            $"defaultReadyOS={readySystems} singleReadyOS={readySingleSystems} singleReadyRoutes={readySingleRoutes}/{singleRoutes}");
        GD.Print($"OPENING_LANG SUMMARY noEngineFullOS={noEngineFull} noEnginePartialOS={noEnginePartial} " +
            $"noEngineReadyOS={noEngineReady} noEngineSingleReadyOS={noEngineSingleSystems} noEngineSingleReadyRoutes={noEngineSingleRoutes}/{singleRoutes}");

        // Exercise the ordinary signed-project commit with the largest OS and then a route supported by the live wizard.
        var top = active[0].Id;
        var topCandidate = candidates.FirstOrDefault(row => row.System == top && row.Isa == null);
        string fallback = workflow.Languages(draft).FirstOrDefault(row => row.Id != "ASM" && row.Reason == null)?.Id
            ?? workflow.Languages(draft).First(row => row.Id != "ASM").Id;
        string topLanguage = topCandidate.Language ?? fallback;
        if (initialEngine != null && TrySign(workflow, game, top, null, topLanguage, initialEngine)) return;
        bool signed = TrySign(workflow, game, top, null, topLanguage, null);
        if (!signed)
        {
            var best = candidates.OrderBy(row => row.System == top ? 0 : 1)
                .ThenBy(row => row.Isa == null ? 0 : 1).FirstOrDefault();
            if (best.Language != null && (best.System != top || best.Isa != null || best.Language != topLanguage))
                TrySign(workflow, game, best.System, best.Isa, best.Language, null);
            else if (best.Language == null)
                GD.Print("OPENING_LANG SIGN no player-ready non-ASM route in this opening");
        }
    }

    private static (bool Full, bool Partial, bool Ready) InspectScope(NewGameWorkflow workflow, NewGameDraft draft,
        string system, string[] isas, string single, bool largest, string engine,
        List<(string System, string Isa, string Language)> candidates = null)
    {
        var rows = workflow.ReadSystemLanguages(draft, system).Where(row => row.Language.Id != "ASM").ToArray();
        bool Ready(NewGameSystemLanguage row) => row.Language.Reason == null && isas.Length > 0 &&
            isas.All(isa => row.SignableIsaIds.Contains(isa, StringComparer.Ordinal));
        string scope = single ?? "default";
        GD.Print($"OPENING_LANG SCOPE os={system} engine={engine} scope={scope} visibleHll={rows.Length} anySupport={rows.Count(row => row.Status is NewGameSupport.Full or NewGameSupport.Partial)} " +
            $"partial={rows.Count(row => row.Status == NewGameSupport.Partial)} full={rows.Count(row => row.Status == NewGameSupport.Full)} ready={rows.Count(Ready)} readyIds={Join(rows.Where(Ready).Select(row => row.Language.Id))} " +
            $"supportedButLocked={Join(rows.Where(row => row.Status is NewGameSupport.Full or NewGameSupport.Partial && !Ready(row)).Select(row => $"{row.Language.Label}:{row.LockReason ?? row.Language.Reason ?? row.Reason}"))}");
        foreach (var row in rows)
        {
            if (Ready(row)) candidates?.Add((system, single, row.Language.Id));
            if (largest)
                GD.Print($"OPENING_LANG TOP engine={engine} scope={scope} {row.Language.Id} {row.Language.Label} {row.Status} supportedIsa={Join(row.SupportedIsaIds)} " +
                    $"readyIsa={Join(row.SignableIsaIds)} reason={row.Reason ?? "-"} lock={row.LockReason ?? "-"} option={row.Language.Reason ?? "-"}");
        }
        return (rows.Any(row => row.Status == NewGameSupport.Full), rows.Any(row => row.Status == NewGameSupport.Partial), rows.Any(Ready));
    }

    private static bool TrySign(NewGameWorkflow workflow, GameManager game, string system, string isa, string language, string engine)
    {
        var draft = workflow.CreateDraft(out _);
        draft.SystemIds = [system];
        draft.TargetIsasBySystem.Clear();
        if (isa != null) draft.TargetIsasBySystem[system] = new(StringComparer.Ordinal) { isa };
        draft.LanguageId = language;
        draft.EngineId = engine;
        draft.ReserveLanguageIds.Clear();
        draft.RequireIsaExtensions = false;
        var issue = workflow.Submit(draft);
        var signed = issue == null ? game.GetNode<GameDevManager>("GameDevManager").Projects.Single(row => row.WizardPlan != null) : null;
        GD.Print($"OPENING_LANG SIGN os={system} isa={isa ?? "default"} language={language} engine={engine ?? "none"} " +
            $"result={(issue == null ? "SIGNED" : issue.Field + " / " + issue.Message)} signedLang={signed?.WizardPlan.LanguageForSystem(system) ?? "-"}");
        return issue == null;
    }

    private static string Join(IEnumerable<string> values) => values == null ? "" : string.Join(',', values);
}
