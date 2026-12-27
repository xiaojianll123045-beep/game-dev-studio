#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Chapter = TutorialManager.Chapter;

public partial class PlanningVisibilityProbe : Node
{
    private const string ScenePath = "res://dev_tests/planning_visibility/probe.tscn";
    private const string ProjectName = "First Screen QA";
    private const ulong Seed = 198019;
    private GameManager game;
    private string layout;
    private string checkpoint = "boot";
    private Window Root => GetTree().Root;
    private GameDevManager Dev => Services.GameDevManager;
    private TutorialManager Tutorial => game.GetNode<TutorialManager>("TutorialManager");
    private NewGameWizard Wizard => Visible<NewGameWizard>(game, "DevelopmentGameWizard").SingleOrDefault();

    public override async void _Ready()
    {
        try
        {
            CheckIsolation();
            layout = OS.GetCmdlineUserArgs().Single(x => x is "narrow" or "wide");
            await Boot();
            await Play();
            Log($"PASS {layout}");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"PLANNING_VISIBILITY FAIL {layout} checkpoint={checkpoint} {error}");
            if (Alive(game))
            {
                try { await Capture("failure"); }
                catch (Exception captureError) { GD.PrintErr(captureError.Message); }
            }
            GetTree().Quit(1);
        }
    }

    private void CheckIsolation()
    {
        Need(SceneFilePath == ScenePath && DisplayServer.GetName() != "headless" && SteamManager.QaIsolationActive &&
            !SteamManager.Initialized, "isolated graphical Debug runner required");
        var profile = Path.GetFullPath(OS.GetEnvironment("APPDATA"));
        var cache = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot"));
        var user = Path.GetFullPath(OS.GetUserDataDir());
        Need(string.Equals(Path.GetDirectoryName(profile), cache, StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(profile).StartsWith("planning-visibility-qa-", StringComparison.Ordinal) &&
            user.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
            StudioSaveLibrary.List().Count == 0, "fresh isolated profile required");
        Log($"PROFILE {user} mvid={typeof(GameManager).Module.ModuleVersionId}");
    }

    private async Task Boot()
    {
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = 0;
        GlobalSettings.UIScale = 1;
        GlobalSettings.DisplayMode = 0;
        GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = true;
        GlobalSettings.TutorialCompleted = GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
        GlobalSettings.MultiplayerCareerSaves = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        GlobalSettings.CustomSavePath = "";
        Loc.Init();
        Loc.SetLang(0);
        var requested = layout == "narrow" ? new Vector2I(750, 500) : new Vector2I(1440, 900);
        GD.Seed(Seed);
        game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.SetIndustryReplaySeed(Seed);
        const int year = 1980;
        const string economy = "USA";
        string region = EconomicRegionCatalog.ForEconomy(economy);
        game.SetCareerOpening(year, region, WorldOpening.For(year).Area(region).StandardCash, economy);
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = "首屏回归工作室";
        game.Paused = true;
        await Frames(1);
        Root.AddChild(game);
        GetTree().CurrentScene = game;
        ulong bootStarted = Time.GetTicksMsec();
        await Until(() => game.FindChild("CompanySummary", true, false) is Control, "studio HUD built", 240_000);
        Log($"BOOT hudBuiltMs={Time.GetTicksMsec() - bootStarted}");
        game.SetStudioClockPaused(true);
        game.CloseAll();
        await Frames();
        var startTutorial = Find<Button>(game, "StartTutorial");
        await Click(startTutorial);
        await Until(() => Tutorial.Current == Chapter.Resources, "real tutorial invitation accepted");
        // Seed only the pre-test state: the contract is delivered and the roster has no default planner.
        foreach (var team in Services.TeamManager.Teams) team.Planner = null;
        game.ResMgr.Money = 10_000_000;
        Tutorial.RestoreProgress((int)Chapter.Plan, completed: false, firstContractDelivered: true);
        Root.Mode = Window.ModeEnum.Windowed;
        Root.MinSize = new(640, 480);
        Root.Size = requested;
        if (layout == "narrow") Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        await Frames(18);
        Need(Root.Size == requested && Loc.CurrentLangCode == "zh" && !SteamManager.Initialized,
            $"unexpected launch setup, got {Root.Size}, wanted {requested}");
        Need(Tutorial.Active && Tutorial.Current == Chapter.Plan && Tutorial.FirstContractDelivered && Dev.Projects.Count == 0,
            "expected post-delivery planning checkpoint");
        Log($"VIEW {layout} physical={Root.Size} logical={Root.GetVisibleRect()} scale={Root.ContentScaleMode}");
    }

    private async Task Play()
    {
        checkpoint = "desktop";
        var business = Visible<Button>(game, "IndustryProductionAction").SingleOrDefault();
        if (business == null)
        {
            var rail = Find<Control>(game, "CompanyRail");
            var drawer = Visible<Button>(rail).Single(b => b.Text == "经营中心");
            await Guide(game, drawer.Text);
            await Capture("01-desktop");
            await Click(drawer);
        }
        checkpoint = "business";
        await Until(() => Visible<Button>(game, "IndustryProductionAction").Any(), "business creates production action");
        business = Find<Button>(game, "IndustryProductionAction");
        Need(business.Text == "开发游戏", $"unexpected business action {business.Text}");
        await Guide(game, business.Text, "开发中心");
        await Capture("02-business");
        await Click(business);

        checkpoint = "development-center";
        await Until(() => Visible<Button>(game, "DevelopmentNewProject").Any(), "development center new project");
        var launch = Find<Button>(game, "DevelopmentNewProject");
        Need(launch.Text == "开发游戏", $"unexpected development center action {launch.Text}");
        await Guide(game, launch.Text, "1/4");
        await Capture("03-development-center");
        await Click(launch);
        await Until(() => Wizard != null, "real development wizard opens");
        var wizard = Wizard;
        await ExerciseDelegatedSkip(wizard);

        await Step(wizard, 1, "04-concept");
        var name = Find<LineEdit>(wizard, "ProjectName");
        await Edit(name, "");
        await ValidateName(wizard);
        await Edit(name, ProjectName);
        await Next(wizard, 2);
        await Step(wizard, 2, "06-market");
        await Click(Find<Button>(wizard, "WizardBack"));
        await Until(() => wizard.CurrentPage == 1, "back returns from market to concept");
        Need(Find<LineEdit>(wizard, "ProjectName").Text == ProjectName, "back preserves the entered project name");
        await Step(wizard, 1, "07-return");
        await Next(wizard, 2);
        await Step(wizard, 2);
        await Next(wizard, 3);
        await Step(wizard, 3, "08-technology");
        await Next(wizard, 4);
        await Step(wizard, 4, "09-production");
        var team = Visible<OptionButton>(wizard).Single(x => x.AccessibilityName == Loc.Tr("newgame.ui.team"));
        var chosenTeam = team.Text;
        Need(team.Selected >= 0 && !string.IsNullOrWhiteSpace(chosenTeam), "production must have an eligible selected team");
        Log($"FIELD production team={chosenTeam} selected={team.Selected}");
        float cash = game.ResMgr.Money;
        checkpoint = "confirm-start";
        await Click(Find<Button>(wizard, "WizardPrimary"));
        if (On(wizard) && Visible<Label>(wizard).Any(l => l.Text.Contains(Loc.Tr("newgame.flow.recheck"))))
        {
            await Step(wizard, 4, "10-recheck");
            await Click(Find<Button>(wizard, "WizardPrimary"));
        }
        await Until(() => Wizard == null && Dev.Projects.Count == 1 && Tutorial.Current == Chapter.Develop,
            "confirmation creates a project and advances the tutorial");
        var project = Dev.Projects.Single();
        var productionTeam = Services.TeamManager.Teams.Single(t => t.CurrentProject == project);
        Need(project.Name == ProjectName && project.Phase == DevPhase.ConceptPlanning && project.StagePlan?.PlannerId == 0 &&
            productionTeam.Task == TeamTask.DevelopGame && project.WizardPlan?.TeamId == productionTeam.DesktopId,
            $"expected actual unassigned concept plan and assigned production team, phase={project.Phase} planner={project.StagePlan?.PlannerId}");
        Need(Math.Abs(cash - game.ResMgr.Money - project.DevelopmentCost - project.PlannedMarketingBudget) <= 1,
            "confirmation charges the quoted development and marketing budget exactly once");
        Log($"SIGNED phase={project.Phase} team={productionTeam.Name} cashDelta={cash - game.ResMgr.Money} planner={project.StagePlan.PlannerId}");
        await AssignPlanner(project);
        NoHelp();
    }

    private async Task ExerciseDelegatedSkip(NewGameWizard wizard)
    {
        checkpoint = "delegated-mode";
        var delegateButton = Visible<Button>(wizard).SingleOrDefault(b => b.Text == "授权团队");
        Need(delegateButton != null, "delegated mode toggle is a real visible button");
        await Target(delegateButton);
        await Click(delegateButton);
        await Until(() => Visible<Button>(wizard).Any(b => b.Text == "授权团队" && b.ButtonPressed), "real toggle selects delegated mode");
        var primary = Find<Button>(wizard, "WizardPrimary");
        await Target(primary);
        await Click(primary);
        await Until(() => wizard.CurrentPage == 4, "delegating real click jumps to page 4");
        var note = Find<Label>(wizard, "WizardTutorialHint");
        Full(note);
        Need(note.Text.Contains("沿用现有市场与技术方案") && note.Text.Contains("开工需付") && note.Text.Contains("可用资金") && note.Text.Contains("批准执行"),
            "delegated page 4 explains skipped market/technology and live approval quote");
        await Capture("delegated-04-approval");
        Log($"DELEGATED jump page={wizard.CurrentPage} hint={note.Text}");
        await Click(Find<Button>(wizard, "WizardBack"));
        await Until(() => wizard.CurrentPage == 3, "delegated approval back returns to technology");
        await Click(Find<Button>(wizard, "WizardBack"));
        await Until(() => wizard.CurrentPage == 2, "delegated back returns to market");
        await Click(Find<Button>(wizard, "WizardBack"));
        await Until(() => wizard.CurrentPage == 1, "delegated back clears skipped route");
        Need(!Find<Label>(wizard, "WizardTutorialHint").Text.Contains("沿用现有市场与技术方案"), "back clears delegated skip explanation");
        var direct = Visible<Button>(wizard).Single(b => b.Text == "亲自操刀");
        await Click(direct);
        await Until(() => Visible<Button>(wizard).Any(b => b.Text == "下一步"), "direct mode restores normal next action");
        Log("DELEGATED back-cleared and direct mode restored");
    }

    private async Task ValidateName(NewGameWizard wizard)
    {
        checkpoint = "required-name";
        string error = Loc.Tr("newgame.ui.needName");
        var next = Find<Button>(wizard, "WizardPrimary");
        await Guide(wizard, error);
        await Capture("05-required-name");
        float cash = game.ResMgr.Money;
        if (!next.Disabled) await Click(next);
        else Full(next);
        Need(wizard.CurrentPage == 1 && Dev.Projects.Count == 0 && game.ResMgr.Money == cash,
            "empty name is rejected without advancing or charging");
        Log($"VALIDATION name rejected disabled={next.Disabled} text={error}");
    }

    private async Task Next(NewGameWizard wizard, int page)
    {
        await Click(Find<Button>(wizard, "WizardPrimary"));
        await Until(() => wizard.CurrentPage == page, $"actual mouse click advances to page {page}");
    }

    private async Task Step(NewGameWizard wizard, int page, string capture = null)
    {
        checkpoint = $"wizard-{page}";
        Need(wizard.CurrentPage == page && Tutorial.Current == Chapter.Plan && Tutorial.Active, $"expected active wizard step {page}");
        var next = Find<Button>(wizard, "WizardPrimary");
        var back = Find<Button>(wizard, "WizardBack");
        string expected = Loc.Tr(page == 4 ? "newgame.ui.confirm" : "newgame.ui.next");
        string expectedBack = Loc.Tr(page == 1 ? "newgame.ui.cancel" : "newgame.ui.back");
        Need(next.Text == expected && back.Text == expectedBack, $"unexpected wizard actions {next.Text} / {back.Text}");
        var hint = Find<Label>(wizard, "WizardTutorialHint");
        Full(hint);
        Need(hint.Text.Contains(GameManager.TutorialPageNote(page)) && hint.Text.Contains(next.Text),
            $"step {page} has current first-screen guidance");
        if (page == 1)
        {
            Full(Find<LineEdit>(wizard, "ProjectName"));
            foreach (var field in new[] { "类型", "题材" })
                Full(Visible<Label>(wizard).Single(label => label.Text == field));
        }
        if (page == 4)
            Need(hint.Text.Contains("开工需付") && hint.Text.Contains("可用资金") && hint.Text.Any(char.IsDigit),
                "production first-screen guidance includes the live quote and funds");
        Log($"HINT checkpoint={checkpoint} node={hint.Name} rect={Box(hint)} text={hint.Text}");
        await Target(back);
        await Target(next);
        Need(Visible<ScrollContainer>(wizard).Where(s => !Parents(s).OfType<ScrollContainer>().Any())
            .All(s => s.ScrollVertical == 0 && s.ScrollHorizontal == 0), "wizard first screen has nonzero scroll");
        NoHelp();
        if (capture != null) await Capture(capture);
    }

    private async Task AssignPlanner(GameProject project)
    {
        checkpoint = "stage-unassigned";
        await Until(() => Visible<Control>(game, "StagePlanActions").Any(), "confirmed project opens its concept planning workbench");
        var actions = Find<Control>(game, "StagePlanActions");
        var panel = Parents(actions).OfType<DragPanel>().First();
        var picker = Find<OptionButton>(actions, "StagePlanner");
        var assign = Find<Button>(actions, "AssignStagePlan");
        var outsource = Find<Button>(actions, "OutsourceStagePlan");
        Need(Visible<ScrollContainer>(panel).All(s => s.ScrollVertical == 0 && s.ScrollHorizontal == 0),
            "stage entry must have default scroll offsets");
        await Guide(panel, picker.Text, assign.Text);
        await Target(picker);
        await Target(outsource);
        Full(assign);
        Need(assign.Disabled, "assignment waits for an eligible employee selection");
        CheckStageOverlay(actions);
        await Capture("11-stage-unassigned");
        int index = Enumerable.Range(0, picker.ItemCount).First(i => picker.GetItemId(i) > 0 && !picker.IsItemDisabled(i));
        int id = picker.GetItemId(index);
        await Click(picker);
        var popup = picker.GetPopup();
        await Until(() => popup.Visible, "planner picker opens on actual click");
        // Navigate the opened native menu with normal keyboard events. The primary action is clicked below.
        for (int attempts = 0; popup.GetFocusedItem() != index && attempts <= popup.ItemCount; attempts++)
            await KeyPress(popup, popup.GetFocusedItem() < index ? Key.Down : Key.Up);
        Need(popup.GetFocusedItem() == index && popup.Visible, "planner menu focuses an eligible candidate");
        await KeyPress(popup, Key.Enter);
        await Until(() => picker.GetSelectedId() == id && !assign.Disabled, "real selection enables planner assignment");
        Need(project.StagePlan.PlannerId == 0, "candidate selection has not committed the assignment");
        CheckStageOverlay(actions);
        await Capture("12-stage-ready");
        await Click(assign);
        await Until(() => project.StagePlan?.PlannerId == id, "actual mouse click commits planner assignment");
        checkpoint = "stage-assigned";
        Need(!On(assign) && !On(outsource) && !On(picker), "assigned state retires the pending controls");
        var employee = Services.EmployeeManager.Employees.Single(e => e.Id == id);
        var status = Find<Label>(actions, "StagePlanHint");
        Full(status);
        var timeAction = Find<Button>(game, "NextMonth");
        Need(status.Text.Contains(employee.DisplayName) && status.Text.Contains(timeAction.Text),
            "assigned status names the planner and the actual monthly advance action");
        CheckStageOverlay(actions);
        await Target(timeAction);
        Log($"HINT checkpoint={checkpoint} node={status.Name} rect={Box(status)} text={status.Text}");
        await Capture("13-stage-assigned");
        Log($"ASSIGNED before=0 after={id} employee={employee.DisplayName} phase={project.Phase}");
    }

    private void CheckStageOverlay(Control actions)
    {
        Need(!Visible<Button>(game, "ContinueSpotlight").Any(), "stage planning has no competing tutorial Next button");
        var spotlight = Visible<Control>(game, "TutorialSpotlight").SingleOrDefault();
        Rect2? overlay = spotlight == null ? null : Box(spotlight);
        var bar = Box(actions);
        Need(overlay == null || !overlay.Value.Intersects(bar),
            $"tutorial covers the fixed stage actions: actions={bar} spotlight={overlay}");
        Log($"OVERLAY checkpoint={checkpoint} actions={bar} spotlight={overlay?.ToString() ?? "hidden"}");
    }

    private async Task Guide(Node host, params string[] fragments)
    {
        IEnumerable<Label> Matches() => Visible<Label>(host).Concat(Visible<Label>(game, "SpotlightHint")).Distinct()
            .Where(l => fragments.All(text => l.Text.Contains(text, StringComparison.Ordinal)));
        Label label = null;
        await Until(() => (label = Matches().FirstOrDefault(l => Crop(l, out _))) != null,
            $"complete first-screen text containing {string.Join(" / ", fragments)}");
        Log($"HINT checkpoint={checkpoint} node={label.Name} rect={Box(label)} text={label.Text.Replace((char)10, ' ')}");
    }

    private void NoHelp()
    {
        Need(!Root.FindChildren("PageTutorialPopup", "", true, false).OfType<Window>()
            .Any(w => Alive(w) && w.Visible), "page question-mark help must stay closed");
    }

    private async Task Edit(LineEdit field, string value)
    {
        await Click(field);
        Need(field.HasFocus(), $"mouse focuses {field.Name}");
        await KeyPress(Root, Key.A, ctrl: true);
        await KeyPress(Root, Key.Backspace);
        foreach (char c in value) await KeyPress(Root, Key.None, unicode: c);
        await Until(() => field.Text == value, $"GUI text entry sets {field.Name} to {value}");
    }

    private static async Task KeyPress(Window window, Key key, bool ctrl = false, uint unicode = 0)
    {
        foreach (bool down in new[] { true, false })
        {
            using var input = new InputEventKey { WindowId = window.GetWindowId(), Keycode = key, PhysicalKeycode = key,
                Pressed = down, CtrlPressed = ctrl, Unicode = unicode };
            Input.ParseInputEvent(input);
            Input.FlushBufferedEvents();
        }
        await Task.CompletedTask;
    }

    private async Task Click(Control target)
    {
        Vector2 point = await Target(target);
        foreach (bool down in new[] { true, false })
        {
            using var click = new InputEventMouseButton { Position = point, GlobalPosition = point, Factor = 1,
                ButtonIndex = MouseButton.Left, ButtonMask = down ? MouseButtonMask.Left : 0, Pressed = down };
            Root.PushInput(click, true);
        }
        Log($"CLICK checkpoint={checkpoint} node={target.Name} xy={point}");
        await Frames();
    }

    private async Task<Vector2> Target(Control target)
    {
        Full(target);
        Need(target.GetViewport() == Root, $"unexpected viewport for {target.Name}");
        Need(target is not BaseButton { Disabled: true }, $"unexpected disabled target {target.Name}");
        var point = Box(target).GetCenter();
        using var move = new InputEventMouseMotion { Position = point, GlobalPosition = point };
        Root.PushInput(move, true);
        await Frames(1);
        var hovered = Root.GuiGetHoveredControl();
        Need(hovered == target || hovered != null && target.IsAncestorOf(hovered),
            $"{target.Name} at {point} is obstructed by {hovered?.Name}");
        Full(target);
        Log($"HIT checkpoint={checkpoint} node={target.Name} caption={(target as Button)?.Text} rect={Box(target)} xy={point} hit={hovered.Name}");
        return point;
    }

    private static void Full(Control control)
    {
        Need(Crop(control, out var reason), $"first-screen control {control?.Name}: {reason}");
        string scrolls = string.Join(",", Parents(control).OfType<ScrollContainer>()
            .Select(s => $"{s.Name}={s.ScrollHorizontal}/{s.ScrollVertical}"));
        Log($"RECT node={control.Name} bounds={Box(control)} scrollParents=[{scrolls}]");
    }

    private static bool Crop(Control control, out string reason)
    {
        reason = "not visible";
        if (!On(control)) return false;
        Rect2 rect = Box(control);
        var view = control.GetViewport().GetVisibleRect();
        reason = $"rect={rect} viewport={view}";
        if (!rect.HasArea() || !view.Grow(.5f).Encloses(rect)) return false;
        foreach (var parent in Parents(control).OfType<Control>().Where(p => p.ClipContents || p is ScrollContainer))
        {
            var clip = Box(parent);
            if (parent is ScrollContainer scroll)
            {
                if (scroll.GetVScrollBar().IsVisibleInTree()) clip.Size -= new Vector2(scroll.GetVScrollBar().Size.X, 0);
                if (scroll.GetHScrollBar().IsVisibleInTree()) clip.Size -= new Vector2(0, scroll.GetHScrollBar().Size.Y);
            }
            if (clip.Grow(.5f).Encloses(rect)) continue;
            reason = $"rect={rect} clipped by {parent.Name} clip={clip}";
            return false;
        }
        return true;
    }

    private static Rect2 Box(Control control)
    {
        var transform = control.GetGlobalTransformWithCanvas();
        return new Rect2(transform.Origin, transform * control.Size - transform.Origin).Abs();
    }

    private async Task Capture(string label)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string path = Path.Combine(OS.GetEnvironment("APPDATA"), label + ".png");
        var rendered = Root.GetTexture().GetImage();
        Need(rendered.SavePng(path) == Error.Ok, $"capture {path}");
        Log($"IMAGE {rendered.GetSize()} {path}");
    }

    private async Task Frames(int count = 5)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Until(Func<bool> test, string detail, ulong timeout = 6000)
    {
        ulong end = Time.GetTicksMsec() + timeout;
        while (Time.GetTicksMsec() < end)
    
        {
            if (test()) return;
            await Frames(1);
        }
        throw new TimeoutException(detail);
    }

    private static IEnumerable<Node> Parents(Node node)
    {
        for (var parent = node.GetParent(); parent != null; parent = parent.GetParent()) yield return parent;
    }

    private static IEnumerable<T> Visible<T>(Node root, string name = "*") where T : Control =>
        root == null ? Enumerable.Empty<T>() : root.FindChildren(name, "", true, false).OfType<T>().Where(On);
    private static T Find<T>(Node root, string name) where T : Control => Visible<T>(root, name).Single();
    private static bool Alive(Node node) => IsInstanceValid(node) && !node.IsQueuedForDeletion();
    private static bool On(Control control) => Alive(control) && control.IsVisibleInTree();
    private static void Need(bool passed, string detail) { if (!passed) throw new InvalidOperationException(detail); }
    private static void Log(string text) => GD.Print("PLANNING_VISIBILITY " + text);
}
#endif
