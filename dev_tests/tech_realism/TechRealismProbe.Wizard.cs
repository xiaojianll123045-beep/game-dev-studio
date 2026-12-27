#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;

public partial class TechRealismProbe
{
    private async Task CheckWizardAndSaves(GameManager game, Routes routes)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        void Mark(string phase)
        {
            GD.Print($"TECH_REALISM WIZARD {phase} ms={clock.ElapsedMilliseconds}");
            System.Console.Out.Flush();
        }
        Mark("setup-start");
        var tutorial = game.GetNode<TutorialManager>("TutorialManager");
        var workflow = new NewGameWorkflow(game,
            () => tutorial.GetAvailableGenres().Where(genre => GameInitialUnlocks.IsGenreUnlocked(genre, game.WorldTechnology)).ToArray(),
            () => tutorial.GetAvailableThemes().Where(theme => GameInitialUnlocks.IsThemeUnlocked(theme, game.WorldTechnology)).ToArray());
        Mark("create-start");
        var wizard = NewGameWizard.Create(workflow, () => { });
        Mark("created");
        AddChild(wizard);
        await Frame();
        Mark("opened");
        var draft = (NewGameDraft)typeof(NewGameWizard).GetField("draft", PrivateInstance).GetValue(wizard);
        void Step(int number, string titleFragment)
        {
            string caption = Find<Label>(wizard, "WizardStep").Text;
            Require(caption.StartsWith($"{number}/4", StringComparison.Ordinal) &&
                caption.Contains(titleFragment, StringComparison.OrdinalIgnoreCase), "unexpected player-facing step: " + caption);
            GD.Print("TECH_REALISM BIDIR step=" + caption);
        }
        Button Next() => Find<Button>(wizard, "WizardPrimary");
        draft.EngineId = null;
        draft.SystemIds.Clear();
        draft.TargetIsasBySystem.Clear();
        draft.ReserveLanguageIds.Clear();
        draft.RewriteIds.Clear();
        Press(Next());
        await Frame();
        Step(2, "market");
        Require(Find<LineEdit>(wizard, "WizardSystemSearch").IsVisibleInTree(), "concept advances to market");
        Mark("language-page-start");
        Press(Find<Button>(wizard, "LanguageFirst"));
        await Frame();
        Step(3, "language");
        string priorPrimary = draft.LanguageId;
        Mark("language-page");
        Press(Find<Button>(wizard, "Inspect_" + routes.Primary));
        Require(draft.LanguageId == priorPrimary, "inspection does not change the primary");
        Mark("set-primary-start");
        if (draft.LanguageId != routes.Primary) Press(Find<Button>(wizard, "SetPrimaryLanguage"));
        Mark("set-primary-done");
        Require(draft.LanguageId == routes.Primary, "primary language control updates the production draft");
        Mark("detail-start");
        Find<CheckButton>(wizard, "LanguageDetailMode").ButtonPressed = true;
        Mark("detail-done");
        string reserveLabel = workflow.Languages(draft).Single(row => row.Id == routes.Reserve).Label;
        Mark("language-search-start");
        Search(wizard, "LanguageSearch", reserveLabel);
        Mark("language-search-done");
        var reserve = Find<CheckBox>(wizard, "Reserve_" + routes.Reserve);
        Require(!reserve.Disabled, "fallback language is selectable");
        Mark("reserve-start");
        reserve.ButtonPressed = true;
        await Frame();
        Mark("reserve-done");
        Mark("back-start");
        Press(Find<Button>(wizard, "WizardBack"));
        await Frame();
        Mark("back-done");
        Press(Next());
        await Frame();
        Require(Find<CheckButton>(wizard,"LanguageDetailMode").ButtonPressed && Find<LineEdit>(wizard,"LanguageSearch").Text == reserveLabel, "list state retained");
        Require(draft.ReserveLanguageIds.Contains(routes.Reserve), "reserve control changes the language pool");
        GD.Print("TECH_REALISM CASE PASS language-first-return");
        if (!Next().Disabled) Next().EmitSignal(BaseButton.SignalName.Pressed);
        await Frame();
        Require(Find<LineEdit>(wizard, "LanguageSearch").IsVisibleInTree() && workflow.Validate(draft, 3)?.Field == "systems",
            "empty targets can be browsed but cannot proceed to production");
        if (!Descendants(wizard).OfType<LineEdit>().Any(x => x.Name == "WizardSystemSearch" && x.IsVisibleInTree()))
            Press(Find<Button>(wizard, "EditSystemIsa"));
        await Frame();
        Require(Find<LineEdit>(wizard, "WizardSystemSearch").IsVisibleInTree(), "technology page can edit targets without navigating away");
        Step(3, "language");
        Search(wizard, "WizardSystemSearch", routes.Fallback);
        await Frame();
        Row(wizard, "WizardSystemSearchRow", routes.Fallback).ButtonPressed = true;
        await Frame();
        Require(draft.SystemIds.SequenceEqual([routes.Fallback]), "technology can add a system from an empty market draft");
        var selectedBefore = workflow.GetTargetIsas(draft);
        Press(Find<Button>(wizard, "WizardBack"));
        await Frame();
        Step(2, "market");
        Mark("enter-system-page-start");
        Mark("system-page-opened");
        Search(wizard, "WizardSystemSearch", routes.Fallback);
        await Frame();
        var existing = Row(wizard, "WizardSystemSearchRow", routes.Fallback);
        Require(existing.ButtonPressed && WizardProjectPlan.SameTargetIsas(selectedBefore, workflow.GetTargetIsas(draft)),
            "system and ISA chosen in technology are selected back in market");
        existing.ButtonPressed = false;
        await Frame();
        Search(wizard, "WizardSystemSearch", routes.Main);
        await Frame();
        var main = Row(wizard, "WizardSystemSearchRow", routes.Main);
        main.ButtonPressed = true;
        await Frame();
        InspectSystem(wizard, routes.Main);
        var primary = Find<Button>(wizard, "MarketPrimary_" + routes.Primary);
        if (!primary.Disabled) Press(primary);
        Require(draft.LanguageId == routes.Primary, "market detail exposes and keeps the independent primary language");
        Mark("system-search-start");
        Search(wizard, "WizardSystemSearch", routes.Fallback);
        await Frame();
        Mark("system-search-done");
        var fallback = Row(wizard, "WizardSystemSearchRow", routes.Fallback);
        Require(!fallback.Disabled && fallback.AccessibilityName.Contains(reserveLabel),
            "system row exposes automatic reserve-language assignment");
        Require(Find<OptionButton>(wizard, "WizardSystemSearchBatch").ItemCount > 1, "system row offers batch choices");
        Mark("system-select-start");
        fallback.ButtonPressed = true;
        await Frame();
        InspectSystem(wizard, routes.Fallback);
        var marketReserve = Find<BaseButton>(wizard, "MarketReserve_" + routes.Reserve);
        if (marketReserve is CheckBox marketCheck) marketCheck.ButtonPressed = false;
        else marketReserve.EmitSignal(BaseButton.SignalName.Pressed);
        await Frame();
        Require(!draft.ReserveLanguageIds.Contains(routes.Reserve), "market detail removes a reserve");
        InspectSystem(wizard, routes.Fallback);
        marketReserve = Find<BaseButton>(wizard, "MarketReserve_" + routes.Reserve);
        if (marketReserve is CheckBox restoredCheck) restoredCheck.ButtonPressed = true;
        else marketReserve.EmitSignal(BaseButton.SignalName.Pressed);
        await Frame();
        Require(draft.ReserveLanguageIds.Contains(routes.Reserve), "market detail sets a reserve");
        GD.Print("TECH_REALISM CASE PASS market-first-language-detail");
        Mark("system-selected");
        var rows = workflow.Systems(draft).Where(row => row.Target.Selected).ToArray();
        Require(rows.Length == 2 && rows.Single(row => row.Target.SystemId == routes.Fallback).AssignedLanguageId == routes.Reserve &&
            rows.Single(row => row.Target.SystemId == routes.Main).AssignedLanguageId == routes.Primary,
            "wizard must automatically resolve main and fallback languages");
        Require(workflow.Estimate(draft)?.TotalPersonMonths > 0, "production wizard quote exists");
        CheckBidirectionalCoverage(game, workflow, draft, routes);
        if (game.GetAnnualDevelopmentTargets().Any(row => row.PortIsaIds?.Count > 1))
            CheckPartialIsa(game, workflow, draft, routes);
        Mark("quote-done");
        Press(Next());
        await Frame();
        Step(3, "language");
        Require(Find<LineEdit>(wizard, "LanguageSearch").Text == reserveLabel, "language search survives market edits");
        Find<CheckBox>(wizard, "Reserve_" + routes.Reserve).ButtonPressed = false;
        await Frame();
        Press(Find<Button>(wizard, "Inspect_" + routes.Reserve));
        var adopt = Find<Button>(wizard, "AdoptReserve_" + routes.Reserve);
        string tooltip = adopt.TooltipText;
        Perf("Bidir.AdoptReserve", () => { Press(adopt); return true; });
        await Frame();
        Require(draft.ReserveLanguageIds.SequenceEqual([routes.Reserve]) && workflow.LanguageCoverage(draft).UncoveredSystems.Count == 0,
            "the real recommendation control updates the production draft and displayed uncovered targets");
        GD.Print($"TECH_REALISM BIDIR adopted={routes.Reserve} tooltip={tooltip}");
        CheckLanguageOrdering(wizard, workflow, draft);
        CheckEngineSwitch(wizard, game, workflow, draft, routes);
        Press(Next());
        await Frame();
        Mark("confirmation-opened");
        var development = game.GetNode<GameDevManager>("GameDevManager");
        var before = development.Projects.Select(project => project.DesktopId).ToHashSet(StringComparer.Ordinal);
        Mark("sign-start");
        Press(Next());
        await Frame();
        Mark("project-created");
        var signed = development.Projects.SingleOrDefault(project => !before.Contains(project.DesktopId));
        Require(signed?.WizardPlan != null, "UI confirmation must create a signed game project");
        AssertSigned(signed.WizardPlan, routes);
        wizard.QueueFree();
        await Frame();
        Mark("save-start");
        CheckSaves(game, development, signed.DesktopId, routes);
        Mark("save-done");
    }

    private static void CheckBidirectionalCoverage(GameManager game, NewGameWorkflow workflow, NewGameDraft draft, Routes routes)
    {
        const double tolerance = 1e-4;
        static bool Close(double first, double second) => Math.Abs(first - second) < tolerance;
        var market = TechMarket.CaptureAudience(game);
        var savedReserves = draft.ReserveLanguageIds.ToArray();
        string[] selected = draft.SystemIds.ToArray();
        var selectedIsas = workflow.GetTargetIsas(draft);
        double Units(IEnumerable<string> ids, bool audience = false)
        {
            var idSet = ids.ToHashSet(StringComparer.Ordinal);
            var majors = game.GameSystemMajors(selected);
            return market.Devices.Where(row => row.SystemId != null && idSet.Contains(row.SystemId) &&
                row.MajorVersion == majors[row.SystemId] && selectedIsas[row.SystemId].Contains(row.IsaId))
                .Sum(row => audience ? row.AudienceUnits : row.ActiveUnits);
        }
        var technology = new WizardTechnology(game);
        var development = game.GetNode<GameDevManager>("GameDevManager");
        var team = game.GetNode<TeamManager>("TeamManager").Teams.Single(row => row.DesktopId == draft.TeamId);
        var planFor = typeof(NewGameWorkflow).GetMethod("Plan", PrivateInstance, null, [typeof(NewGameDraft)], null)
            .CreateDelegate<Func<NewGameDraft, WizardProjectPlan>>(workflow);
        double Schedule(IReadOnlyDictionary<string, string> assigned)
        {
            try
            {
                draft.SystemIds.Clear();
                draft.SystemIds.AddRange(selected.Where(assigned.ContainsKey));
                var estimate = workflow.Estimate(draft) ?? throw new InvalidOperationException("recommendation fixture must have a production estimate");
                return development.ForecastWizardMonths(draft, team, technology.ResolveEngine(draft.EngineId),
                    technology.PlatformFor(draft.SystemIds[0]), planFor(draft), estimate, technology.SignedModel(draft.SystemIds[0]))
                    ?? throw new InvalidOperationException("recommendation fixture must have a production calendar forecast");
            }
            finally
            {
                draft.SystemIds.Clear();
                draft.SystemIds.AddRange(selected);
            }
        }
        draft.ReserveLanguageIds.Clear();
        try
        {
            var baseline = workflow.GetTargetLanguages(draft);
            var before = Perf("Bidir.LanguageCoverage", () => workflow.LanguageCoverage(draft), 2);
            Require(before.UncoveredSystems.Select(row => row.Id).SequenceEqual([routes.Fallback]) &&
                workflow.Validate(draft, 2) == null && workflow.Validate(draft, 3)?.Field == "systems",
                "incompatible market draft is retained and blocked at technology");
            double weighted = Units(selected, audience: true);
            Require(weighted < Units(selected), "institutional installations distinguish audience weights from device counts");
            GD.Print($"TECH_REALISM BIDIR population displayed={before.CoveredUnits:F3}/{before.SelectedUnits:F3} installed={Units(baseline.Keys):F3}/{Units(selected):F3} audience={weighted:F3}");
            var majors = game.GameSystemMajors(selected);
            foreach (var id in selected) GD.Print($"TECH_REALISM BIDIR installation target={id}/{majors[id]} isa={string.Join(",", selectedIsas[id])} devices={Units([id]):F3} audience={Units([id], audience: true):F3}");
            Require(Close(before.CoveredUnits, Units(baseline.Keys)) && Close(before.SelectedUnits, Units(selected)),
                "displayed population agrees with deduplicated production market");
            Require(before.Languages.All(row => row.CoveragePercent is null or >= 0 and <= 1 &&
                row.SignableUnits <= row.CoveredUnits + tolerance), "potential and signable population are distinct bounded figures");
            var primary = before.Languages.Single(row => row.Option.Id == routes.Primary);
            Require(primary.Status == NewGameSupport.Partial && primary.CoveragePercent is > 0 and < 1,
                "the preferred language covers part of the selected market");
            var recommendation = before.Recommendations.Single(row => row.Language.Id == routes.Reserve);
            Require(before.Recommendations.Select(row => row.AddedUnits).SequenceEqual(before.Recommendations.Select(row => row.AddedUnits).OrderDescending()),
                "reserve recommendations sort by deduplicated physical device gains");
            var systemDetail = workflow.ReadSystemLanguages(draft, routes.Fallback).Single(row => row.Language.Id == routes.Reserve);
            Require(Close(systemDetail.CoveredUnits, Units([routes.Fallback])) && Close(systemDetail.SignableUnits, Units([routes.Fallback])),
                "system language detail uses the same physical device counts");
            var oldMonths = Schedule(baseline);
            draft.ReserveLanguageIds.Add(recommendation.Language.Id);
            var assigned = workflow.GetTargetLanguages(draft);
            var after = workflow.LanguageCoverage(draft);
            var newMonths = Schedule(assigned);
            Require(recommendation.SystemIds.Order(StringComparer.Ordinal).SequenceEqual(assigned.Keys.Except(baseline.Keys).Order(StringComparer.Ordinal)) &&
                Close(recommendation.AddedUnits, Units(assigned.Keys) - Units(baseline.Keys)) &&
                Close(after.CoveredUnits - before.CoveredUnits, recommendation.AddedUnits) && after.UncoveredSystems.Count == 0,
                "applying a reserve adds precisely the recommended real market coverage");
            Require(recommendation.BaselineMonths is double baselineMonths && Close(baselineMonths, oldMonths) &&
                recommendation.ResultMonths is double resultMonths && Close(resultMonths, newMonths) &&
                recommendation.ExtraMonths is double extraMonths && Close(extraMonths, newMonths - oldMonths),
                "recommendation schedule matches two independently computed production estimates");
            Require(workflow.Validate(draft, 3) == null && before.SelectedUnits == after.SelectedUnits &&
                selected.SequenceEqual(draft.SystemIds) && WizardProjectPlan.SameTargetIsas(selectedIsas, workflow.GetTargetIsas(draft)),
                "reserve updates compatibility without changing selected systems and architectures");
            GD.Print($"TECH_REALISM BIDIR reserve={routes.Reserve} new={recommendation.AddedUnits:F1} months={oldMonths:F4}->{newMonths:F4}");
            draft.ReserveLanguageIds.Clear();
            draft.SystemIds.Reverse();
            var noBaseline = workflow.LanguageCoverage(draft).Recommendations.Single(row => row.Language.Id == routes.Reserve);
            Require(noBaseline.AddedUnits > 0 && noBaseline.ExtraMonths == null && noBaseline.BaselineMonths == null &&
                !string.IsNullOrWhiteSpace(noBaseline.EstimateReason), "missing main OS still recommends honestly with unavailable schedule reason");
            GD.Print($"TECH_REALISM BIDIR no-baseline units={noBaseline.AddedUnits:F1} reason={noBaseline.EstimateReason}");
        }
        finally
        {
            draft.SystemIds.Clear();
            draft.SystemIds.AddRange(selected);
            draft.ReserveLanguageIds.Clear();
            draft.ReserveLanguageIds.AddRange(savedReserves);
        }
    }

    private static void CheckEngineSwitch(Node wizard, GameManager game, NewGameWorkflow workflow, NewGameDraft draft, Routes routes)
    {
        var technology = new WizardTechnology(game);
        var majors = game.GameSystemMajors(draft.SystemIds);
        // Register a published engine whose verified export covers only the main OS.
        var fixture = new GameEngine
        {
            Name = "QA Limited Export", TechHistoryVersionId = "f07/engine/qa-limited",
            TechnicalRelease = new EngineTechnicalRelease(routes.Primary,
                [new EngineExport(routes.Main, majors[routes.Main]) { ImplementationLanguageId = routes.Primary }])
        };
        var before = workflow.LanguageCoverage(draft);
        var isasBefore = workflow.GetTargetIsas(draft);
        var ids = draft.SystemIds.ToArray();
        game.Engines.Add(fixture);
        try
        {
            // Engine choices are refreshed as the same technology page is re-entered.
            Press(Find<Button>(wizard, "WizardBack"));
            Press(Find<Button>(wizard, "WizardPrimary"));
            var engine = Find<OptionButton>(wizard, "WizardEngine");
            int supported = Enumerable.Range(0, engine.ItemCount).Single(i => engine.GetItemText(i).Contains(fixture.Name));
            Perf("Bidir.ChangeEngine", () => { Pick(engine, supported); return true; });
            var limited = workflow.LanguageCoverage(draft);
            Require(technology.ResolveEngine(draft.EngineId) == fixture &&
                ids.SequenceEqual(draft.SystemIds) && draft.ReserveLanguageIds.Contains(routes.Reserve) &&
                WizardProjectPlan.SameTargetIsas(isasBefore, workflow.GetTargetIsas(draft)),
                "changing engine keeps user selections");
            var baseline = before.Languages.Single(row => row.Option.Id == routes.Primary);
            var current = limited.Languages.Single(row => row.Option.Id == routes.Primary);
            Require(current.Status != baseline.Status || current.CoveredUnits != baseline.CoveredUnits || current.Efficiency != baseline.Efficiency,
                "engine change triggers a fresh language route or efficiency calculation");
            GD.Print($"TECH_REALISM BIDIR engine coverage={baseline.CoveredUnits:F1}->{current.CoveredUnits:F1} efficiency={baseline.Efficiency}->{current.Efficiency}");
            engine = Find<OptionButton>(wizard, "WizardEngine");
            int noEngine = engine.ItemCount - 1;
            Pick(engine, noEngine);
            Require(draft.EngineId == null && Math.Abs(workflow.LanguageCoverage(draft).CoveredUnits - before.CoveredUnits) < 1e-6,
                "no-engine route recovers original coverage");
        }
        finally { game.Engines.Remove(fixture); }
    }

    private static void CheckPartialIsa(GameManager game, NewGameWorkflow workflow, NewGameDraft source, Routes routes)
    {
        var draft = new NewGameDraft { TeamId = source.TeamId, BaseMonths = source.BaseMonths, Scale = source.Scale };
        WorldAnnualPlatform partialTarget = null;
        NewGameSystemLanguage partial = null;
        using (workflow.BeginPreview())
        {
            foreach (var target in game.GetAnnualDevelopmentTargets().Where(row => row.PortIsaIds?.Count > 1))
            {
                var details = workflow.ReadSystemLanguages(draft, target.Id);
                partial = details.FirstOrDefault(row => row.Status == NewGameSupport.Partial && row.LockReason == null &&
                    row.CoveredUnits > 0 && row.SignableIsaIds.Count > 0 && row.Language.Reason == null);
                if (partial == null) continue;
                partialTarget = target;
                break;
            }
        }
        if (partial == null)
        {
            // Use a separate generation view with one language port removed. The same
            // physical V5 installations and release major remain available to both probes.
            var history = game.AnnualHistory;
            var snapshot = history.Snapshot;
            var family = game.GetAnnualDevelopmentTargets().Single(row => row.Id == routes.Main);
            var installed = game.WizardActiveTargetIsaUnits(family.Id, family.Major);
            var version = snapshot.OperatingSystems.Versions.Single(row => row.SystemId == family.Id && row.Major == family.Major);
            var keep = version.Ports.First(row => installed.GetValueOrDefault(row.IsaId) > 0 && row.LanguageIds.Contains(routes.Primary));
            var replacement = version with { Ports = version.Ports.Select(row => row.IsaId == keep.IsaId ? row : row with
                { LanguageIds = row.LanguageIds.Where(id => id != routes.Primary).ToArray() }).ToArray() };
            var systems = snapshot.OperatingSystems with { Versions = snapshot.OperatingSystems.Versions
                .Select(row => row == version ? replacement : row).ToArray() };
            var field = typeof(WorldAnnualHistoryState).GetField("<Snapshot>k__BackingField", PrivateInstance);
            try
            {
                field.SetValue(history, snapshot with { OperatingSystems = systems });
                var simulated = workflow.ReadSystemLanguages(draft, family.Id).Single(row => row.Language.Id == routes.Primary);
                Check(family, simulated);
            }
            finally { field.SetValue(history, snapshot); }
            return;
        }
        Check(partialTarget, partial);

        void Check(WorldAnnualPlatform target, NewGameSystemLanguage row)
        {
            Require(row.Status == NewGameSupport.Partial && row.CoveredUnits > 0, "fixture has installed technical partial support");
            draft.LanguageId = row.Language.Id;
            draft.SystemIds.Add(target.Id);
            string[] architecture = workflow.GetTargetIsas(draft)[target.Id];
            Require(row.SupportedIsaIds.Count < architecture.Length && row.SignableUnits == 0 &&
                workflow.Validate(draft, 3)?.Field == "systems",
                "one missing ISA blocks signing the full OS even with nonzero technical coverage");
            foreach (string isa in architecture.Except(row.SignableIsaIds))
                Require(workflow.SetTargetIsaSelected(draft, target.Id, isa, false) == null, "physical unsupported ISA can be removed explicitly");
            var corrected = workflow.ReadSystemLanguages(draft, target.Id).Single(choice => choice.Language.Id == draft.LanguageId);
            Require(corrected.Status == NewGameSupport.Full && corrected.SignableUnits > 0 && workflow.Validate(draft, 3) == null,
                "explicitly narrowing the ISA set makes the selected language signable");
            GD.Print($"TECH_REALISM BIDIR partial={target.Id}/{row.Language.Id} scope={architecture.Length}->{corrected.SupportedIsaIds.Count} potential={row.CoveredUnits:F1} signable={row.SignableUnits:F1} corrected={corrected.SignableUnits:F1}");
        }
    }

    private static void CheckSaves(GameManager game, GameDevManager development, string projectId, Routes routes)
    {
        const string modern = StudioSaveLibrary.Folder + "tech-realism-modern.json";
        const string legacy = StudioSaveLibrary.Folder + "tech-realism-legacy.json";
        const string migrated = StudioSaveLibrary.Folder + "tech-realism-migrated.json";
        Directory.CreateDirectory(StudioSaveLibrary.FullPath(StudioSaveLibrary.Folder));
        Require(game.SaveRoundtripManual(modern), "production save succeeded");
        string world = game.AnnualHistory.SnapshotHash;
        JsonObject old;
        using (var data = SaveFileIO.Read(modern)) old = JsonObject.Create(data.RootElement.Clone());
        JsonObject FindPlan() => old["projects"].AsArray().Single(row => (string)row["desktopId"] == projectId)["wizardPlan"].AsObject();
        var legacyPlan = FindPlan();
        Require(legacyPlan["TargetIsasBySystem"] is JsonObject { Count: 2 }, "modern production save records each signed target ISA set");
        foreach (string key in new[] { "ReserveLanguageIds", "TargetLanguages", "TargetLanguageMajors", "TargetInstructionSets", "TargetIsasBySystem" })
            legacyPlan.Remove(key);
        foreach (var pair in old["meta"].AsObject()) old.Add(pair.Key, pair.Value?.DeepClone());
        old.Remove("meta");
        old.Remove("__version");
        using (var output = new FileStream(StudioSaveLibrary.FullPath(legacy), FileMode.CreateNew, System.IO.FileAccess.Write))
            System.Text.Json.JsonSerializer.Serialize(output, old);

        WizardProjectPlan Reload(string path)
        {
            Require(game.SaveRoundtripLoad(path), "production load succeeded: " + path);
            Require(game.AnnualHistory?.SnapshotHash == world, "annual history identity survives the save roundtrip");
            return development.Projects.Single(project => project.DesktopId == projectId).WizardPlan;
        }
        var restoredModern = Reload(modern);
        AssertSigned(restoredModern, routes);
        Require(restoredModern.TargetIsasBySystem is { Count: 2 } && restoredModern.TargetIsasBySystem.Values.All(ids =>
            ids.Length > 0 && ids.SequenceEqual(WizardProjectPlan.NormalizeIsaIds(ids))), "modern signed ISA selections roundtrip");
        var previous = Reload(legacy);
        Require(previous.TargetIsasBySystem == null, "legacy save remains unrestricted");
        Require(previous.SystemIds.ToHashSet(StringComparer.Ordinal).SetEquals([routes.Main, routes.Fallback]) &&
            previous.LanguageForSystem(routes.Fallback) == routes.Primary, "legacy project resolves missing target language to its signed primary");
        Require(game.SaveRoundtripManual(migrated), "legacy to modern migration save");
        var migratedPlan = Reload(migrated);
        Require(migratedPlan.LanguageForSystem(routes.Fallback) == routes.Primary && migratedPlan.TargetIsasBySystem == null,
            "legacy language and ISA semantics survive re-save and read");
    }

    private static void AssertSigned(WizardProjectPlan plan, Routes routes) => Require(plan.LanguageId == routes.Primary &&
        plan.ReserveLanguageIds.SequenceEqual([routes.Reserve]) && plan.TargetLanguages.Count == 2 &&
        plan.LanguageForSystem(routes.Main) == routes.Primary && plan.LanguageForSystem(routes.Fallback) == routes.Reserve &&
        plan.LanguageMajorForSystem(routes.Fallback) > 0, "signed project preserves automatic language allocation and version");

    private static T Find<T>(Node root, string name) where T : Node => Descendants(root).OfType<T>()
        .FirstOrDefault(node => node.Name == name) ?? throw new InvalidOperationException("missing wizard control: " + name);

    private static CheckBox Row(Node root, string name, string id) => Descendants(root).OfType<CheckBox>()
        .FirstOrDefault(node => node.Name == name && node.GetMeta("target_id").AsString() == id) ??
        throw new InvalidOperationException("missing wizard row: " + id);

    private static void InspectSystem(Node wizard, string id) =>
        Press(Row(wizard, "WizardSystemSearchRow", id).GetParent().GetChild<Button>(1));

    private static void Pick(OptionButton button, int index)
    {
        Require(index >= 0 && index < button.ItemCount && !button.IsItemDisabled(index), "choice unavailable: " + button.Name);
        button.Select(index);
        button.EmitSignal(OptionButton.SignalName.ItemSelected, index);
    }

    private static void CheckLanguageOrdering(Node wizard, NewGameWorkflow workflow, NewGameDraft draft)
    {
        const int coverageSort = 10, canCompleteFilter = 7;
        Search(wizard, "LanguageSearch", "");
        var rows = workflow.LanguageCoverage(draft).Languages.ToDictionary(row => row.Option.Id, StringComparer.Ordinal);
        string[] VisibleIds() => Descendants(wizard).OfType<Button>()
            .Where(row => row.IsVisibleInTree() && row.Name.ToString().StartsWith("Inspect_", StringComparison.Ordinal))
            .Select(row => row.Name.ToString()[8..]).ToArray();
        Pick(Find<OptionButton>(wizard, "LanguageSort"), coverageSort);
        var units = VisibleIds().Select(id => rows[id].CoveredUnits).ToArray();
        Require(units.Length > 1 && units.First() > units.Last() && units.SequenceEqual(units.OrderDescending()),
            "languages sort descending by actual coverable devices");
        Pick(Find<OptionButton>(wizard, "LanguageFilter"), canCompleteFilter);
        Require(VisibleIds().ToHashSet(StringComparer.Ordinal).SetEquals(rows.Values.Where(row => row.CanCompleteWithReserves).Select(row => row.Option.Id)),
            "can-complete language filter matches real reserve compatibility");
        GD.Print($"TECH_REALISM BIDIR sort={units.Length} top={units[0]:F1} completable={VisibleIds().Length}");
    }

    private static System.Collections.Generic.IEnumerable<Node> Descendants(Node root)
    {
        foreach (var child in root.GetChildren())
        {
            if (child.IsQueuedForDeletion()) continue;
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private static void Search(Node root, string name, string query)
    {
        var input = Find<LineEdit>(root, name);
        input.Text = query;
        input.EmitSignal(LineEdit.SignalName.TextChanged, query);
    }

    private static void Press(Button button)
    {
        Require(!button.Disabled, "wizard action is disabled: " + button.Text);
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }
}
#endif
