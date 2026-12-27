using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;

public partial class OpeningWizardRegression : Node
{
    [Signal] public delegate void FinishedEventHandler(bool passed);

    public async void StartProbe(int year, string seed, string mode)
    {
        try
        {
            await Probe(year, ulong.Parse(seed), mode);
            GD.Print($"WIZARD_FIX PASS {mode} {year} {seed}");
            EmitSignal(SignalName.Finished, true);
        }
        catch (Exception error)
        {
            GD.PushError($"WIZARD_FIX FAIL {mode} {year} {seed}: {error}");
            EmitSignal(SignalName.Finished, false);
        }
    }

    private async Task Probe(int year, ulong seed, string mode)
    {
        var game = GetTree().CurrentScene as GameManager ?? Services.GameManager;
        var tutorial = game.GetNode<TutorialManager>("TutorialManager");
        var development = game.GetNode<GameDevManager>("GameDevManager");
        NewGameWorkflow Workflow() => new(game,
            () => tutorial.GetAvailableGenres().Where(genre => GameInitialUnlocks.IsGenreUnlocked(genre, game.WorldTechnology)).ToArray(),
            () => tutorial.GetAvailableThemes().Where(theme => GameInitialUnlocks.IsThemeUnlocked(theme, game.WorldTechnology)).ToArray());
        var workflow = Workflow();
        var opening = workflow.CreateDraft(out _);
        GD.Print($"WIZARD_FIX DEFAULT mode={mode} year={year} seed={seed} language={opening.LanguageId} engine={opening.EngineId ?? "none"} targets={string.Join(',', opening.SystemIds)}");
        if (mode == "historical")
        {
            Require(game.IsHistoricalOpening && game.AnnualHistory == null && opening.SystemIds.Count > 0, "historical controls and normal draft");
            string expected = workflow.Languages(opening).Where(row => row.Reason == null).Select(row => row.Id)
                .Intersect(new[] { "CPP", "C", "PASCAL", "FORTRAN", "ASM" }).FirstOrDefault();
            Require(workflow.Validate(opening, 3) == null, "historical draft remains valid");
            GD.Print($"WIZARD_FIX HISTORICAL usableLanguage={expected} technologyValid=true");
            return;
        }

        var annual = game.AnnualHistory;
        Require(annual.StartYear == year && annual.WorldSeed == seed, "isolated opening identity");
        Require(opening.EngineId == null, "free first draft starts with no engine");
        if (year < 1981)
        {
            Require(annual.RulesVersion == WorldAnnualEngine.RulesVersion && workflow.Validate(opening, 3) == null, "early free world still uses V5 and has valid targets");
            return;
        }

        var installations = annual.Snapshot.OperatingSystems.Installations.Where(row => row.SystemId != null && row.Units > 0);
        string top = installations.GroupBy(row => row.SystemId).OrderByDescending(group => group.Sum(row => row.Units))
            .ThenBy(group => group.Key, StringComparer.Ordinal).First().Key;
        Require(opening.SystemIds.SequenceEqual([top]) && opening.LanguageId != "ASM", "first draft uses an eligible advanced language on largest installed OS");
        string highLevel = opening.LanguageId;
        Require(workflow.GetTargetLanguages(opening)[top] == highLevel && workflow.Validate(opening, 3) == null, "default target is assigned and signable");
        var targets = workflow.Systems(opening).Select(row => row.Target.SystemId);
        string bare = targets.FirstOrDefault(id => workflow.ReadTargetArchitectures(opening, id) is { IsBareMetal: true });
        Require(bare != null, "bare target exists");
        var bareDraft = workflow.CreateDraft(out _);
        bareDraft.SystemIds = [bare]; bareDraft.TargetIsasBySystem.Clear(); bareDraft.LanguageId = "ASM";
        Require(workflow.GetTargetLanguages(bareDraft).GetValueOrDefault(bare) == "ASM" && workflow.Validate(bareDraft, 3) == null, "bare target still accepts direct assembly with no engine");
        GD.Print($"WIZARD_FIX BARE os={bare} valid=true");

        var wizard = NewGameWizard.Create(workflow, () => { });
        var window = new Control { Size = new Vector2(1124, 640) };
        AddChild(window); window.AddChild(wizard);
        wizard.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        wizard.OffsetLeft = 12; wizard.OffsetRight = -12;
        await Settle();
        Tap(Find<Button>(wizard, "WizardPrimary"));
        Require(Find<LineEdit>(wizard, "WizardSystemSearch") != null, "step 2 renders systems");
        if (year == 2010 && seed == 701) await VerifyLayout(wizard, opening, workflow, "step2");
        Tap(Find<Button>(wizard, "WizardPrimary"));
        Require(Find<OptionButton>(wizard, "WizardEngine") != null, "step 3 renders engine picker");
        Tap(Find<Button>(wizard, "EditSystemIsa"));
        Require(Find<LineEdit>(wizard, "WizardSystemSearch") != null, "step 3 opens systems editor");
        if (year == 2010 && seed == 701) await VerifyLayout(wizard, opening, workflow, "step3");

        var draft = Draft(wizard);
        SelectLanguage(wizard, "ASM");
        PickEngine(wizard, workflow.Engines(draft).Single(row => row.Id == "asm_direct").Label);
        Require(draft.EngineId == "asm_direct" && draft.LanguageId == "ASM" && workflow.Validate(draft, 3) == null, "explicit assembly direct available and valid");
        string alternate = workflow.ReadSystemLanguages(draft, top).FirstOrDefault(row => row.Language.Id == highLevel)?.Language.Id;
        Require(alternate == highLevel, "alternate high-level language present in market");
        var marketButton = Find<Button>(wizard, "MarketPrimary_" + highLevel);
        Require(marketButton != null && !marketButton.Disabled, "market details button can choose advanced language");
        Tap(marketButton);
        Require(draft.LanguageId == highLevel && draft.EngineId == null && workflow.Validate(draft, 3) == null, "market primary change clears incompatible ASM engine");
        SelectLanguage(wizard, "ASM");
        PickEngine(wizard, workflow.Engines(draft).Single(row => row.Id == "asm_direct").Label);
        SelectLanguage(wizard, highLevel);
        Require(draft.LanguageId == highLevel && draft.EngineId == null && workflow.Validate(draft, 3) == null, "language page primary change clears incompatible ASM engine");
        GD.Print($"WIZARD_FIX UI_SWITCH language={highLevel} reportedEngine={Find<OptionButton>(wizard, "WizardEngine").Text} storedEngine={draft.EngineId ?? "none"}");

        const string blank = "user://wizard-regression-blank.json";
        Require(game.ApplySaveSlot(blank, true), "isolated baseline save succeeds");
        // Complete a fresh assembly project to verify the inherited route in the next wizard.
        var assembly = Workflow();
        var assemblyDraft = assembly.CreateDraft(out _);
        assemblyDraft.LanguageId = "ASM"; assemblyDraft.EngineId = "asm_direct";
        var assemblyIssue = assembly.Submit(assemblyDraft);
        Require(assemblyIssue == null, $"explicit assembly project signs: {assemblyIssue}");
        var asmProject = development.Projects.Single(row => row.WizardPlan != null);
        Require(asmProject.WizardPlan.LanguageForSystem(top) == "ASM", "explicit ASM contract records ASM");
        window.QueueFree();
        await Settle();

        var experienced = Workflow();
        var inherited = experienced.CreateDraft(out _);
        Require(inherited.EngineId == "asm_direct" && inherited.LanguageId == "ASM", "previous signed assembly route correctly inherited");
        // The first signed project may occupy the only team. Use the already validated live HLL draft for signing before starting ASM in other runs.
        var nextWizard = NewGameWizard.Create(experienced, () => { });
        AddChild(nextWizard); nextWizard.Size = new Vector2(1100, 640);
        await Settle();
        Tap(Find<Button>(nextWizard, "WizardPrimary"));
        Tap(Find<Button>(nextWizard, "WizardPrimary"));
        Require(Find<OptionButton>(nextWizard, "WizardEngine") != null, "inherited route wizard navigates normally");
        SelectLanguage(nextWizard, highLevel);
        var inheritedChanged = Draft(nextWizard);
        Require(inheritedChanged.EngineId == null && inheritedChanged.LanguageId == highLevel && experienced.Validate(inheritedChanged, 3) == null,
            "changing inherited assembly primary clears ASM engine and restores validity");
        GD.Print("WIZARD_FIX INHERITED asm_direct -> none, advanced target valid");
        nextWizard.QueueFree();
        await Settle();
        Require(game.ApplySaveSlot(blank, false), "restore idle founder team");
        await Settle();
        var live = Workflow();
        var signing = live.CreateDraft(out _);
        Require(signing.LanguageId == highLevel && signing.EngineId == null, "reopened fresh draft retains high-level route");
        var issue = live.Submit(signing);
        Require(issue == null, $"advanced default project signs: {issue}");
        var project = development.Projects.Single(row => row.WizardPlan != null);
        string projectId = project.DesktopId;
        const string signed = "user://wizard-regression-signed.json";
        Require(game.ApplySaveSlot(signed, true) && game.ApplySaveSlot(signed, false), "save and reload signed contract");
        await Settle();
        var plan = development.Projects.Single(row => row.DesktopId == projectId).WizardPlan;
        Require(plan.LanguageForSystem(top) == highLevel && plan.TargetIsasBySystem[top].Length == 4, "reloaded contract retains advanced language and all four ISAs");
        GD.Print($"WIZARD_FIX SIGNED_RELOADED os={top} language={highLevel} isaCount={plan.TargetIsasBySystem[top].Length}");
    }

    private async Task VerifyLayout(NewGameWizard wizard, NewGameDraft opening, NewGameWorkflow workflow, string phase)
    {
        var header = Find<HBoxContainer>(wizard, "WizardSystemHeader");
        var list = Find<ScrollContainer>(wizard, "WizardSystemScroll");
        Require(header != null && list != null && !Ancestors(header).Contains(list), $"{phase}: fixed header outside scroll");
        CheckBox[] Rows() => list.FindChildren("WizardSystemSearchRow", "", true, false).OfType<CheckBox>()
            .Where(row => !Ancestors(row).Any(node => node.IsQueuedForDeletion())).ToArray();
        static Label[] Labels(Node node) => node.GetChildren().OfType<Label>().ToArray();
        static Button Inspect(CheckBox row) => (Button)row.GetParent().GetChild(1);
        HBoxContainer Cells(CheckBox row) => Find<HBoxContainer>(Inspect(row), "WizardSystemCells");
        string[] expected = [Loc.Tr("industry.tab.os"), Loc.Tr("newgame.ui.language"), Loc.Tr("world_dir.unit.active_devices"),
            Loc.Tr("dm.ui.global") + " · " + Loc.Tr("ui.market_share")];
        var heading = Labels(header);
        Require(heading.Select(cell => cell.Text).SequenceEqual(expected), $"{phase}: correct header labels");
        await Settle();
        string top = opening.SystemIds[0];
        var topRow = Rows().Single(row => row.GetMeta("target_id").AsString() == top);
        var target = workflow.PreviewSystemDirectory(opening).Single(row => row.Id == top);
        string[] values = Labels(Cells(topRow)).Select(cell => cell.Text).ToArray();
        double denominator = workflow.PreviewAudienceMarket().Devices.Sum(row => row.ActiveUnits);
        double fraction = target.Units / denominator;
        string share = fraction.ToString(fraction < .01 ? "P2" : "P1", U01Numbers.Culture);
        GD.Print($"WIZARD_FIX TABLE {phase} wide={list.Size.X:F0} headings={string.Join(" | ", expected)} values={string.Join(" | ", values)} globalDevices={denominator} targetDevices={target.Units}");
        Require(values.Length == 4 && values[0].Contains(workflow.ResolveSystemName(top)) &&
            values[1].Contains(workflow.Languages(opening).Single(row => row.Id == opening.LanguageId).Label) &&
            values[2] == target.Units.ToString("N0", U01Numbers.Culture) && values[3] == share, $"{phase}: four cells contain matching data and global device share");
        void CheckColumns()
        {
            Require(list.Size.X >= 420 && header.IsVisibleInTree(), $"{phase}: wide header visible ({list.Size.X})");
            foreach (var row in Rows())
            {
                var cells = Labels(Cells(row));
                for (int i = 0; i < 4; i++)
                    Require(Math.Abs(cells[i].GlobalPosition.X - heading[i].GlobalPosition.X) <= 2 && Math.Abs(cells[i].Size.X - heading[i].Size.X) <= 2,
                        $"{phase}: aligned column {i}: row=({cells[i].GlobalPosition.X:F1},{cells[i].Size.X:F1}) header=({heading[i].GlobalPosition.X:F1},{heading[i].Size.X:F1})");
            }
        }
        CheckColumns();
        float headerY = header.GlobalPosition.Y;
        var last = Rows().Last();
        float rowY = last.GlobalPosition.Y;
        var bar = list.GetVScrollBar();
        int scroll = (int)(bar.MaxValue - bar.Page);
        Require(scroll > 0, $"{phase}: long list actually scrolls");
        list.ScrollVertical = scroll;
        await Settle();
        Require(list.ScrollVertical > 0 && Math.Abs(header.GlobalPosition.Y - headerY) <= 1 && last.GlobalPosition.Y < rowY && header.IsVisibleInTree(),
            $"{phase}: scrolling moves rows and keeps header visible");
        CheckColumns();
        list.ScrollVertical = 0;
        var window = (Control)wizard.GetParent();
        window.Size = new Vector2(360, 640);
        await Settle();
        var toolbar = Ancestors(Find<LineEdit>(wizard, "WizardSystemSearch")).OfType<HFlowContainer>().First();
        var pager = toolbar.GetChild<Control>(1);
        var filters = toolbar.GetChild<Control>(0);
        Require(wizard.Size.X <= 337 && pager.Position.Y > filters.Position.Y && pager.Position.X + pager.Size.X <= toolbar.Size.X + 1,
            $"{phase}: 360px host leaves 336px fit with wrapped toolbar (wizard={wizard.Size.X}, tool={toolbar.Size.X}, pager={pager.Position})");
        GD.Print($"WIZARD_FIX NARROW_GEOMETRY wizard={wizard.Size} min={wizard.GetCombinedMinimumSize()} " +
            string.Join(" / ", Ancestors(list).OfType<Control>().TakeWhile(node => node != wizard)
                .Select(node => $"{node.GetType().Name}:{node.Size.X:F0}[min {node.GetCombinedMinimumSize().X:F0}]")));
        string[] narrow = Inspect(topRow).Text.Split((char)10);
        Require(list.Size.X < 420 && !header.IsVisibleInTree() && !Cells(topRow).Visible && narrow.Length == 4 &&
            narrow.Zip(expected).All(pair => pair.First.StartsWith(pair.Second, StringComparison.Ordinal)) &&
            narrow[2].Contains(values[2]) && narrow[3].Contains(values[3]), $"{phase}: narrow labels and values ({list.Size.X})");
        GD.Print($"WIZARD_FIX LAYOUT {phase} scroll={scroll} host={window.Size.X:F0} wizard={wizard.Size.X:F0} narrow={list.Size.X:F0} toolbar={toolbar.Size.X:F0} wrapped={pager.Position.Y > filters.Position.Y} labels={string.Join(" | ", narrow)}");
        window.Size = new Vector2(1124, 640);
        await Settle();
        CheckColumns();
        Require(topRow.ButtonPressed && Rows().All(row => opening.SystemIds.Contains(row.GetMeta("target_id").AsString()) == row.ButtonPressed),
            $"{phase}: selected targets survive layout and scroll changes");
        var legacy = WorkspaceUi.Stack(); AddChild(legacy);
        bool changed = false;
        new TechChoiceList().Add(legacy, [new TechChoiceRow("legacy", "Legacy row", 42, true, false)], (_, on) => changed = on);
        var box = Find<CheckBox>(legacy, "TechSearchRow");
        Require(box != null, "generic picker row still renders");
        box.ButtonPressed = true;
        Require(changed && Find<HBoxContainer>(legacy, "WizardSystemHeader") == null, "generic picker selection and presentation preserved");
        legacy.QueueFree();
        await Settle();
    }

    private static NewGameDraft Draft(NewGameWizard wizard) => (NewGameDraft)typeof(NewGameWizard)
        .GetField("draft", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(wizard);

    private static void SelectLanguage(NewGameWizard wizard, string id)
    {
        Tap(Find<Button>(wizard, "Inspect_" + id));
        var choose = Find<Button>(wizard, "SetPrimaryLanguage");
        Require(choose != null, $"language inspector found {id}");
        if (!choose.Disabled) Tap(choose);
    }

    private static void PickEngine(NewGameWizard wizard, string choice)
    {
        var engine = Find<OptionButton>(wizard, "WizardEngine");
        int index = Enumerable.Range(0, engine.ItemCount).Single(i => engine.GetItemText(i).Contains(choice, StringComparison.Ordinal));
        Require(!engine.IsItemDisabled(index), $"engine selectable {choice}");
        engine.Select(index); engine.EmitSignal(OptionButton.SignalName.ItemSelected, index);
    }

    private static T Find<T>(Node parent, string name) where T : Node => parent.FindChildren(name, "", true, false)
        .OfType<T>().LastOrDefault(item => !item.IsQueuedForDeletion() && !Ancestors(item).Any(node => node.IsQueuedForDeletion()));
    private static IEnumerable<Node> Ancestors(Node node)
    {
        for (var parent = node.GetParent(); parent != null; parent = parent.GetParent()) yield return parent;
    }

    private static void Tap(Button button)
    {
        Require(button != null && !button.Disabled, $"button usable {button?.Name}");
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private static void Require(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
    }

    private async Task Settle()
    {
        for (int frame = 0; frame < 8; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
