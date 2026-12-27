#if DEBUG
using Godot;
using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

public partial class DevelopmentEntryProbe : Node
{
    private const string ScenePath = "res://dev_tests/development_entry/probe.tscn";
    private const ulong Seed = 198019;
    private const string ProjectName = "中心入口回归";
    private const string CancelledName = "取消后须丢弃";
    private const BindingFlags PrivateFields = BindingFlags.Instance | BindingFlags.NonPublic;
    private GameManager _game;
    private GameDevManager Dev => Services.GameDevManager;
    private NewGameWizard Wizard => Visible<NewGameWizard>(_game).SingleOrDefault();
    private Button BusinessAction => Find<Button>(_game, "IndustryProductionAction");
    private DragPanel DevelopmentWindow => Panel(Visible<Control>(_game).SingleOrDefault(n => n.Name == "DevelopmentColumns"));

    public override async void _Ready()
    {
        try
        {
            CheckIsolation();
            bool teaching = OS.GetCmdlineUserArgs().Contains("tutorial");
            await StartCareer(teaching);
            if (teaching) await ExerciseTutorial();
            else await CompareEntries();
            GD.Print("DEVELOPMENT_ENTRY PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"DEVELOPMENT_ENTRY FAIL {error}");
            if (_game != null && OS.GetEnvironment("APPDATA").Contains("development-entry-qa-"))
                await SaveScreenshot("failure.png");
            GetTree().Quit(1);
        }
    }

    private void CheckIsolation()
    {
        string profile = Path.GetFullPath(OS.GetEnvironment("APPDATA"));
        string parent = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot"));
        string user = Path.GetFullPath(OS.GetUserDataDir());
        Check(SceneFilePath == ScenePath && SteamManager.QaIsolationActive && !SteamManager.Initialized, "use the isolated Debug runner");
        Check(string.Equals(Path.GetDirectoryName(profile), parent, StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(profile).StartsWith("development-entry-qa-", StringComparison.Ordinal) &&
            user.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
            StudioSaveLibrary.List().Count == 0, "fresh isolated Godot profile required");
        Record($"profile={user} mvid={typeof(GameManager).Module.ModuleVersionId}");
    }

    private async Task StartCareer(bool teaching)
    {
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = 0;
        Loc.Init();
        Loc.SetLang(0);
        GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = true;
        GlobalSettings.TutorialCompleted = !teaching;
        GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        GlobalSettings.CustomSavePath = "";
        GetTree().Root.Mode = Window.ModeEnum.Windowed;
        GetTree().Root.MinSize = new(640, 480);
        GetTree().Root.Size = new(1728, 1080);
        GD.Seed(Seed);
        _game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        _game.SetIndustryReplaySeed(Seed);
        const int year = 1980;
        const string economy = "USA";
        string region = EconomicRegionCatalog.ForEconomy(economy);
        _game.SetCareerOpening(year, region, WorldOpening.For(year).Area(region).StandardCash, economy);
        _game.Founder.HasCreated = true;
        _game.Founder.CompanyName = "入口回归工作室";
        _game.Paused = true;
        await Frames(1);
        GetTree().Root.AddChild(_game);
        GetTree().CurrentScene = _game;
        await Until(() => Find<Control>(_game, "CompanySummary") != null, "studio HUD boot", 60_000);
        _game.SetStudioClockPaused(true);
        _game.CloseAll();
        await Frames();
        if (teaching)
        {
            await Until(() => On(Find<Button>(_game, "StartTutorial")), "fresh career offers 开始引导");
            await ClickInView(Caption(Find<Control>(_game, "TutorialOffer"), "开始引导"));
            await Until(() => Tutorial.Active && Tutorial.Current == TutorialManager.Chapter.Resources && On(Spotlight), "new career starts the tutorial");
            Record("fresh career accepted 开始引导 and reached the resources lesson");
        }
        else if (Find<Button>(_game, "DeclineTutorial") is { } decline && On(decline))
        {
            Click(decline);
            await Until(() => !On(decline), "dismiss tutorial offer");
        }
        _game.ResMgr.Money = 10_000_000;
    }

    private async Task CompareEntries()
    {
        Check(Dev.Projects.Count == 0, "career starts without a project");
        DragPanel canonical = await OpenDevelopmentCenter();
        Check(HasLabel(canonical, Loc.Tr("dev.no_active")), "development center shows empty portfolio");
        string[] canonicalActions = Visible<Button>(canonical).Select(b => b.Text).ToArray();
        NewGameWizard first = await OpenWizard(canonical);
        var baseline = Defaults(first);
        Record($"canonical launcher, empty portfolio, defaults {baseline}");
        SetName(first, CancelledName);
        await Cancel(first, canonical);
        Check(Dev.Projects.Count == 0, "canonical cancel leaves portfolio empty");
        await Close(canonical);

        await OpenBusinessDrawer();
        Check(BusinessAction.Text == Loc.Tr("desk.create"), $"business creation label: {BusinessAction.Text}");
        await ClickBusinessAction();
        await Until(() => DevelopmentWindow != null, "business creation opens the development center");
        var fromBusiness = DevelopmentWindow;
        Check(Wizard == null && Visible<Button>(fromBusiness).Select(b => b.Text).SequenceEqual(canonicalActions),
            "business entry opens the same empty workbench and actions");
        await Minimize(fromBusiness);
        await OpenBusinessDrawer();
        await ClickBusinessAction();
        await Until(() => ReferenceEquals(DevelopmentWindow, fromBusiness) && !fromBusiness.IsMinimized, "business restores the minimized center");
        await Frames();
        await Minimize(fromBusiness);
        Check(ReferenceEquals(await OpenDevelopmentCenter(), fromBusiness) && !fromBusiness.IsMinimized, "shelf restores the minimized center");
        Record("both launchers reuse and restore the same workbench instance");

        NewGameWizard second = await OpenWizard(fromBusiness);
        Check(Defaults(second) == baseline && ReadName(second) != CancelledName, "business wizard starts with the same defaults and fresh name");
        await Cancel(second, fromBusiness);
        Check(Dev.Projects.Count == 0, "business cancel leaves portfolio empty");
        second = await OpenWizard(fromBusiness);
        Check(Defaults(second) == baseline && ReadName(second) != CancelledName, "business wizard reopens with clean defaults");
        SetName(second, ProjectName);
        await Sign(second);
        var project = Dev.Projects.Single();
        Check(project.Name == ProjectName && project.WizardPlan != null, "exactly one signed project with a wizard plan");
        await Until(() => HasLabel(fromBusiness, GameTitles.DisplayName(project)), "open development center refreshes with the signed project");
        Record($"business route signed exactly one project id={project.DesktopId} phase={project.Phase}");
        _game.CloseAll();
        await Frames();

        project.Phase = DevPhase.Planning;
        project.StagePlan = null;
        project.Producer = null;
        await OpenBusinessDrawer();
        await Until(() => BusinessAction.Text == Loc.Tr("desk.assign"), "manual planning offers team assignment");
        await ClickBusinessAction();
        await Frames();
        var manual = RequireProjectWindow(project);
        Check(HasLabel(manual, Loc.Tr("dev.assign_team")), "manual planning opens team assignment");
        await Close(manual);
        project.Producer = GameManager.ProducerPreset(2);
        Check(_game.IsManaged(project), "fixture is a managed planning project");
        canonical = await OpenDevelopmentCenter();
        await Until(() => HasLabel(canonical, GameTitles.DisplayName(project)), "managed project appears in the workbench");
        var details = Visible<Button>(canonical).Single(b => b.Text == Loc.Tr("desk.inspect"));
        for (Node parent = details.GetParent(); parent != canonical; parent = parent.GetParent())
            if (parent is ScrollContainer scroll) scroll.EnsureControlVisible(details);
        await Frames();
        Click(details);
        await Frames();
        var status = RequireManagedStatus(project);
        string[] labels = Visible<Label>(status).Select(l => l.Text).ToArray();
        await Close(status);
        await Close(canonical);

        await OpenBusinessDrawer();
        await Until(() => BusinessAction.Text == Loc.Tr("desk.inspect"), "managed planning offers production status");
        await ClickBusinessAction();
        await Frames();
        status = RequireManagedStatus(project);
        Check(Visible<Label>(status).Select(l => l.Text).SequenceEqual(labels), "both active entries show the same project state");
        Check(Dev.Projects.Count == 1 && Wizard == null, "opening the managed project does not create or draft another one");
        Record("managed planning opens the same production status and manual planning opens crew assignment");
        await Close(status);

        await OpenBusinessDrawer();
        var cashbook = Find<Button>(_game, "DesktopCashbook");
        (cashbook.FindParent("IndustryOperatingDesk") as ScrollContainer)?.EnsureControlVisible(cashbook);
        await Frames();
        Click(cashbook);
        await Until(() => Visible<DragPanel>(_game).Any(), "business cashbook still opens");
        Check(Wizard == null && DevelopmentWindow == null && Dev.Projects.Count == 1, "cashbook remains independent of development");
        Record("business cashbook still opens without changing project count");
    }

    private async Task<DragPanel> OpenDevelopmentCenter(bool fromStart = false)
    {
        if (fromStart) await OpenStartApp("产品开发");
        else
        {
            await CloseBusinessDrawer();
            await ClickInView(Caption(Find<ScrollContainer>(_game, "CompanyShelf"), "产品开发"));
        }
        await Until(() => DevelopmentWindow != null, "产品开发 opens the development center");
        Check(HasLabel(DevelopmentWindow, "开发中心"), "the workbench title reads 开发中心");
        await Frames();
        return DevelopmentWindow;
    }

    private async Task OpenBusinessDrawer()
    {
        if (!On(BusinessAction))
        {
            await ClickInView(Caption(Find<Control>(_game, "CompanyRail"), "经营中心"));
            await Until(() => On(BusinessAction) && BusinessAction.Text.Length > 0, "经营中心 shows its production action");
        }
        await Frames();
    }

    private async Task CloseBusinessDrawer()
    {
        if (!On(BusinessAction)) return;
        await ClickInView(Caption(Find<Control>(_game, "CompanyDrawer"), "×"));
        await Until(() => !On(BusinessAction), "close the business drawer before using another desktop entry");
    }

    private async Task ClickBusinessAction()
    {
        var board = Find<ScrollContainer>(_game, "IndustryOperatingDesk");
        Check(On(board) && On(BusinessAction) && BusinessAction.Text.Length > 0, "operating board production action is visible");
        await ClickInView(Caption(board, BusinessAction.Text));
    }

    private async Task OpenStartApp(string label)
    {
        await ClickInView(Caption(_game, "开始"));
        var start = Visible<DragPanel>(_game).Single(p => HasLabel(p, "开始"));
        await ClickInView(Caption(start, label));
        await Until(() => !On(start), $"开始 → {label} closes the app menu");
    }

    private async Task<NewGameWizard> OpenWizard(DragPanel center)
    {
        await ClickInView(Caption(center, "开发游戏"));
        return await RequireWizard();
    }

    private async Task<NewGameWizard> RequireWizard()
    {
        await Until(() => Wizard != null, "original game opens the four-step wizard");
        await Frames();
        Check(!On(Find<Button>(_game, "ProjectDirectionNext")) && !On(Find<Button>(_game, "PlanningNext")),
            "no legacy direction or planning form is visible");
        Check(HasLabel(Panel(Wizard), Loc.Tr("newgame.flow.title")), "the original-game wizard has the formal title");
        return Wizard;
    }
    private async Task Cancel(NewGameWizard wizard, DragPanel center)
    {
        await ClickInView(Caption(wizard, Loc.Tr("newgame.ui.cancel")));
        await Until(() => !On(wizard), "cancel closes the wizard");
        Check(On(center), "cancel returns to the same development center");
        await Frames();
    }

    private async Task Sign(NewGameWizard wizard)
    {
        for (int page = 1; page < 4; page++)
        {
            Check(Field<int>(wizard, "page") == page, $"expected wizard step {page}");
            await ClickInView(Caption(wizard, Loc.Tr("newgame.ui.next")));
            var issue = Field<NewGameIssue>(wizard, "issue");
            Check(Field<int>(wizard, "page") == page + 1, $"wizard step {page} stalled: {issue?.Message}");
        }
        await AdvanceSigning(wizard);
    }

    private async Task AdvanceSigning(NewGameWizard wizard)
    {
        await ClickInView(Caption(wizard, Loc.Tr("newgame.ui.confirm")));
        // If the quote changed while rendering, the real wizard requires a fresh confirmation.
        if (On(wizard) && HasLabel(wizard, Loc.Tr("newgame.flow.recheck")))
            await ClickInView(Caption(wizard, Loc.Tr("newgame.ui.confirm")));
        Check(Wizard == null && Dev.Projects.Count == 1, "signing closes one wizard and creates only one project" +
            (On(wizard) ? $": {Field<NewGameIssue>(wizard, "issue")?.Message} {Field<NewGameIssue>(wizard, "submitError")?.Message}" : ""));
    }
    private DragPanel RequireProjectWindow(GameProject project)
    {
        var popup = Field<GameDevPopup>(_game, "_openDevPopup");
        Check(popup != null && ReferenceEquals(Field<GameProject>(popup, "_currentProj"), project), "workspace targets the selected project");
        var window = Field<DragPanel>(popup, "_panel");
        Check(On(window), "project workspace is visible");
        return window;
    }

    private DragPanel RequireManagedStatus(GameProject project)
    {
        var window = RequireProjectWindow(project);
        Check(HasLabel(window, Loc.Tr("workui.project.production")) &&
            !HasLabel(window, Loc.Tr("dev.assign_team")), "managed planning shows production status rather than manual assignment");
        return window;
    }

    private static string Defaults(NewGameWizard wizard)
    {
        var d = Field<NewGameDraft>(wizard, "draft");
        var quote = Field<NewGameQuote>(wizard, "quote");
        var architectures = d.TargetIsasBySystem.OrderBy(row => row.Key).Select(row => row.Key + "=" + string.Join(",", row.Value.Order()));
        return $"{Field<int>(wizard, "page")}|{d.Genre}|{d.Theme}|{d.LanguageId}|{d.EngineId}|{d.TeamId}|{d.IPName}|{d.Philosophy}|" +
            $"{d.BaseMonths}|{d.Scale}|{d.MarketingBudget}|{d.StaggeredRelease}|{d.RequireIsaExtensions}|" +
            $"{string.Join(",", d.SystemIds)}|{string.Join(",", d.ReserveLanguageIds)}|{string.Join(";", architectures)}|{quote}";
    }

    private static string ReadName(NewGameWizard wizard) => Find<LineEdit>(wizard, "ProjectName").Text;

    private static void SetName(NewGameWizard wizard, string name)
    {
        var input = Find<LineEdit>(wizard, "ProjectName");
        input.Text = name;
        input.EmitSignal(LineEdit.SignalName.TextChanged, name);
        Check(Field<NewGameDraft>(wizard, "draft").Name == name, "name edit reaches the draft");
    }

    private async Task Close(DragPanel window)
    {
        Click(Find<Button>(window, "WindowClose"));
        await Until(() => !On(window), "close workspace window");
        await Frames();
    }

    private async Task Minimize(DragPanel window)
    {
        Click(Find<Button>(window, "WindowMinimize"));
        await Until(() => window.IsMinimized, "minimize development center");
        await Frames();
    }

    private void Click(Control button)
    {
        Check(On(button) && button is not BaseButton { Disabled: true }, $"visible and enabled control required: {button?.Name}");
        SendClick(button);
    }

    private void SendClick(Control button)
    {
        Vector2 point = button.GetGlobalTransformWithCanvas() * (button.Size / 2);
        Check(GetViewport().GetVisibleRect().HasPoint(point), $"button {button.Name} is outside viewport at {point}");
        GetViewport().PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
        GetViewport().PushInput(new InputEventMouseButton { Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left, Pressed = true }, true);
        GetViewport().PushInput(new InputEventMouseButton { Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left, Pressed = false }, true);
    }

    private async Task Frames(int count = 3)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Until(Func<bool> ready, string description, ulong timeout = 12_000)
    {
        ulong deadline = Time.GetTicksMsec() + timeout;
        while (Time.GetTicksMsec() < deadline)
        {
            if (ready()) return;
            await Frames(1);
        }
        throw new TimeoutException(description);
    }

    private static DragPanel Panel(Node node)
    {
        while (node != null && node is not DragPanel) node = node.GetParent();
        return node as DragPanel;
    }

    private static IEnumerable<T> Visible<T>(Node root) where T : Control =>
        root == null ? Enumerable.Empty<T>() : root.FindChildren("*", "", true, false).OfType<T>().Where(On);
    private static Button Caption(Node root, string text) => Visible<Button>(root).Single(b =>
        b.Text == text || b.Text.Length == 0 && Visible<Label>(b).Any(l => l.Text == text));

    private static bool HasLabel(Node root, string text) => Visible<Label>(root).Any(l => l.Text == text);
    private static T Find<T>(Node root, string name) where T : Node => root?.FindChild(name, true, false) as T;
    private static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, PrivateFields)!.GetValue(owner);
    private static bool On(Control control) => GodotObject.IsInstanceValid(control) && !control.IsQueuedForDeletion() && control.IsVisibleInTree();
    private static void Check(bool passed, string description) { if (!passed) throw new InvalidOperationException(description); }
    private static void Record(string text) => GD.Print("DEVELOPMENT_ENTRY " + text);
}
#endif
