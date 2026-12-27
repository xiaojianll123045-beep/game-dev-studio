#if DEBUG
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

public partial class StudioProjectCardsProbe : Node
{
    private const string Scene = "res://dev_tests/studio_project_cards/probe.tscn";
    private const string Save = "user://project-cards-probe.json";
    private const string FirstName = "秘林与高塔苏醒";
    private const string LongName = "龙塔远征与落日档案：在穿越奇境的旅途中与我们失散的先遣队重逢";
    private const ulong Seed = 198019;
    private GameManager _game;
    private GameDevManager Dev => Services.GameDevManager;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private GameDevPopup Popup => (GameDevPopup)typeof(GameManager).GetField("_openDevPopup", Private)!.GetValue(_game);
    private ScrollContainer Deck => Find<ScrollContainer>(_game, "StudioProjectCards");
    private Control Card(string id) => Find<Control>(Deck, "ProjectCard_" + id);
    private static double Progress(Control card) => Find<ProgressBar>(card, "Progress").Value;
    private static bool Expanded(Control card) => Find<Control>(card, "Details").IsVisibleInTree();
    private static T Find<T>(Node node, string name) where T : Node => node?.FindChild(name, true, false) as T;
    private static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    private static bool On(Control node) => GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion() && node.IsVisibleInTree();

    public override async void _Ready()
    {
        try
        {
            CheckIsolation();
            await StartCareer();
            await Exercise();
            GD.Print("PROJECT_CARDS PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"PROJECT_CARDS FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private void CheckIsolation()
    {
        Check(SceneFilePath == Scene && SteamManager.QaIsolationActive && !SteamManager.Initialized, "launch via isolated Debug runner");
        string profile = Path.GetFullPath(OS.GetEnvironment("APPDATA"));
        string parent = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot"));
        string user = Path.GetFullPath(OS.GetUserDataDir());
        Check(Path.GetDirectoryName(profile) == parent && Path.GetFileName(profile).StartsWith("studio-project-cards-qa-", StringComparison.Ordinal) &&
            user.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && StudioSaveLibrary.List().Count == 0, "fresh isolated user directory required");
        GD.Print($"PROJECT_CARDS PROFILE user={user} mvid={typeof(GameManager).Module.ModuleVersionId}");
    }

    private async Task StartCareer()
    {
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = 0;
        Loc.Init();
        Loc.SetLang(0);
        GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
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
        _game.Founder.CompanyName = "秘林工作室";
        _game.Paused = true;
        await Frames(1);
        GetTree().Root.AddChild(_game);
        GetTree().CurrentScene = _game;
        await Until(() => Find<Control>(_game, "CompanySummary") != null, "studio HUD boot");
        _game.SetStudioClockPaused(true);
        _game.CloseAll();
        await Frames();
        if (Find<Button>(_game, "DeclineTutorial") is { } decline && On(decline))
        {
            Click(decline);
            await Until(() => !On(decline), "tutorial offer dismissed");
        }
    }

    private async Task Exercise()
    {
        Check(Dev.Projects.Count == 0 && !On(Deck), "empty portfolio hides the cards");
        Record("empty hidden");
        _game.ResMgr.Money = 10_000_000;
        var first = Dev.CreateProject(FirstName, GameGenre.RPG, GameTheme.Fantasy, Platform.PC, 6, MarketingStrategy.Normal, 0);
        Check(first != null && Dev.Projects.Contains(first), "production signing path creates project");
        var team = Services.TeamManager.Teams.First(t => Dev.CanTakeProject(t));
        Check(Dev.StartDevelopment(first, team) && first.Phase == DevPhase.ConceptPlanning && first.StagePlan != null, "production assignment enters concept planning");
        first.StagePlan.PlannerId = 0;
        string firstId = first.DesktopId;
        await Until(() => On(Deck) && On(Card(firstId)), "signed card appears in ordinary frame refresh");
        RequireSummary(Card(firstId), FirstName);
        Check(Progress(Card(firstId)) == 0, "new project stage begins at 0 percent");
        var action = Find<Button>(Card(firstId), "Action");
        Check(On(action) && !action.Disabled, "pending concept planning has action");
        var status = Find<Label>(Card(firstId), "Status");
        Check(Find<Label>(Card(firstId), "Phase").Text == Loc.Tr("stage_plan.concept") &&
            status.Text == Loc.Tr("stage_plan.choose") && action.Text == Loc.Tr("stage_plan.open"), "signed card uses established stage-planning terms");
        Record($"signed phase={Find<Label>(Card(firstId), "Phase").Text} status={status.Text} action={action.Text}");
        await Capture("signed-16x10", [Card(firstId)], true);
        Click(action);
        await Until(() => Popup != null, "action opens the project workspace");
        Check(ReferenceEquals(typeof(GameDevPopup).GetField("_currentProj", Private)!.GetValue(Popup), first), "action opens exact selected project");
        _game.CloseAll();
        await Frames();
        Record("action targets signed project");

        var second = Fixture(LongName);
        string secondId = second.DesktopId;
        await Until(() => On(Card(secondId)), "second project appears");
        Check(Expanded(Card(firstId)) && Expanded(Card(secondId)), "both projects expand together");
        Click(Find<Button>(Card(firstId), "Fold"));
        await Until(() => !Expanded(Card(firstId)), "first card collapses");
        Check(Popup == null && Expanded(Card(secondId)) && !On(Find<Button>(Card(firstId), "Action")), "fold does not open workspace or affect another card");
        RequireSummary(Card(firstId), FirstName);
        RequireSummary(Card(secondId), LongName);
        await Capture("folded-16x10", [Card(firstId)], false);
        first.StagePlan.WorkDone = GameDevManager.PlanningWork(first) / 2;
        first.StagePlan.WorkCredit = 0.25;
        double expected = (first.StagePlan.WorkDone + first.StagePlan.WorkCredit) * 100 / GameDevManager.PlanningWork(first);
        await Until(() => Math.Abs(Progress(Card(firstId)) - expected) <= 1, "fractional planning work refreshes bar");
        var newEntry = Fixture(FirstName);
        var removed = Fixture("移除样例");
        await Until(() => On(Card(removed.DesktopId)), "add project");
        Dev.Projects.Remove(removed);
        await Until(() => !On(Card(removed.DesktopId)), "remove project");
        Check(!Expanded(Card(firstId)) && Expanded(Card(secondId)) && Expanded(Card(newEntry.DesktopId)), "refresh and project count changes preserve independent fold state");
        Record($"independent fold after refresh/add/remove progress={Progress(Card(firstId)):F2} expected={expected:F2}");
        Click(Find<Button>(Card(firstId), "Fold"));
        await Until(() => Expanded(Card(firstId)) && Expanded(Card(secondId)), "first card independently reopens");
        await Frames();
        CheckLayout(false);
        await Capture("expanded-16x10", [Card(firstId), Card(secondId)], true);

        GetTree().Root.Size = new(960, 800);
        for (int i = 0; i < 6; i++) Fixture($"并行项目 {i + 1}");
        Fixture(FirstName);
        await Until(() => On(Deck.GetVScrollBar()), "overflow has vertical scroll");
        await Frames(6);
        CheckLayout(true);
        await Capture("overflow-narrow", [Card(firstId), Card(secondId)], true);
        var last = Dev.Projects.Last();
        Deck.ScrollVertical = (int)Deck.GetVScrollBar().MaxValue;
        await Frames();
        Check(Deck.ScrollVertical > 0 && Rect(Deck).Intersects(Rect(Find<Button>(Card(last.DesktopId), "Action"))), "bottom card action reachable by scrolling");
        Click(Find<Button>(Card(last.DesktopId), "Action"));
        await Until(() => Popup != null, "last project opens after scroll");
        Check(last.Name == first.Name && last.DesktopId != firstId && ReferenceEquals(typeof(GameDevPopup).GetField("_currentProj", Private)!.GetValue(Popup), last), "same-name card opens correct project by ID");
        _game.CloseAll();
        await Frames();
        Record("scrolled to final card and opened exact project");

        Dev.Projects.RemoveAll(p => p != first && p != second);
        Check((bool)typeof(GameManager).GetMethod("SaveGame", Private, null, [typeof(string)], null)!.Invoke(_game, [Save]), "fixture save through production save path");
        first.StagePlan = null;
        first.Phase = DevPhase.ReadyToRelease;
        first.DevProgress = 1;
        await Until(() => On(Card(firstId)) && Progress(Card(firstId)) == 100, "100 percent with review pending keeps project visible");
        Check(GameDevManager.NeedsPlaytestReview(first) && On(Find<Button>(Card(firstId), "Action")), "remaining review has a visible action");
        Record("100 percent still active with playtest review pending");
        first.Playtest = new(PlaytestChoice.Keep, PlaytestFocus.Gameplay, 0, _game.GameMonth);
        var block = Dev.TryLaunchProject(first);
        Check(block == null && first.IsReleased, $"production release succeeds: {block}");
        _game.CloseAll();
        await Until(() => !On(Card(firstId)) && On(Card(secondId)), "released game removed from in-progress cards");
        Dev.Projects.Remove(second);
        await Until(() => !On(Deck), "last active project gone hides deck");
        Record("completion removes game; deck hides when empty");
        Check((bool)typeof(GameManager).GetMethod("LoadGame", Private, null, [typeof(string), typeof(bool)], null)!.Invoke(_game, [Save, false]), "fixture load through production load path");
        await Until(() => On(Deck) && On(Card(firstId)) && On(Card(secondId)), "production load restores two active cards");
        Check(!ReferenceEquals(first, Dev.Projects.Single(p => p.DesktopId == firstId)), "load uses fresh project instance with same ID");
        RequireSummary(Card(firstId), FirstName);
        Check(Math.Abs(Progress(Card(firstId)) - expected) <= 1, "load restores planning progress");
        Record("real save/load restores two project IDs and planning progress");
    }

    private GameProject Fixture(string name)
    {
        var project = new GameProject { Name = name, Genre = GameGenre.RPG, Theme = GameTheme.Fantasy,
            Platform = Platform.PC, Phase = DevPhase.ConceptPlanning, Scale = .5f, EstimatedMonths = 6, StagePlan = new() { Target = PlanTarget.Concept } };
        _ = project.DesktopId;
        Dev.Projects.Add(project);
        return project;
    }

    private static void RequireSummary(Control card, string name)
    {
        var title = Find<Label>(card, "Title");
        var phase = Find<Label>(card, "Phase");
        var percent = Find<Label>(card, "Percent");
        Check(On(title) && title.Text == name && On(phase) && !string.IsNullOrWhiteSpace(phase.Text) && On(percent) && percent.Text.Contains('%'), "visible title, phase and percent summary");
    }

    private static Rect2 Rect(Control node)
    {
        var t = node.GetGlobalTransformWithCanvas();
        return new(t.Origin, t * node.Size - t.Origin);
    }

    private void CheckLayout(bool narrow)
    {
        var summary = Find<Control>(_game, "CompanySummary");
        var menu = Find<Control>(_game, "CompanyGroup3");
        var area = Rect(Deck);
        var viewport = GetViewport().GetVisibleRect();
        Check(On(summary) && On(menu) && viewport.Encloses(area) && area.Size.X > 120 && area.Size.Y > 100, "cards fit within studio limits");
        Check(area.Position.Y >= Rect(summary).End.Y - 1 && area.End.Y <= Rect(menu).Position.Y + 1, "cards avoid summary and bottom menus");
        Check(!On(Deck.GetHScrollBar()), "long name does not introduce horizontal overflow");
        Record($"layout narrow={narrow} window={GetTree().Root.Size} viewport={viewport} cards={area} summary={Rect(summary)} menu={Rect(menu)} vscroll={On(Deck.GetVScrollBar())}");
    }

    private void Click(Button button)
    {
        Check(On(button) && !button.Disabled, "button must be visible and enabled");
        var center = Rect(button).GetCenter();
        GetViewport().PushInput(new InputEventMouseMotion { Position = center, GlobalPosition = center }, true);
        GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = center, GlobalPosition = center, Pressed = true }, true);
        GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = center, GlobalPosition = center, Pressed = false }, true);
    }

    private async Task Capture(string name, Control[] cards, bool expanded)
    {
        if (DisplayServer.GetName() == "headless") return;
        await Frames();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        Check(image.SavePng($"user://{name}.png") == Error.Ok, "capture " + name);
        Record($"capture {name} {image.GetSize()}");
        Vector2 scale = (Vector2)image.GetSize() / GetViewport().GetVisibleRect().Size;
        string[] names = expanded ? ["Title", "Phase", "Percent", "Context", "Status"] : ["Title", "Phase", "Percent"];
        foreach (var card in cards)
        foreach (string labelName in names)
        {
            var label = Find<Label>(card, labelName);
            Rect2 rect = Rect(label);
            Record($"label {name} {labelName} size={label.Size} visible={label.Visible} tree={label.IsVisibleInTree()} visible_characters={label.VisibleCharacters} visible_ratio={label.VisibleRatio}");
            Check(On(label) && rect.Size.Y >= 12 && Rect(Deck).Encloses(rect), $"{name} {labelName} has a visible text region: {rect}");
            var from = (Vector2I)(rect.Position * scale);
            var to = (Vector2I)(rect.End * scale);
            int ink = 0;
            for (int y = from.Y; y < to.Y; y++)
            for (int x = from.X; x < to.X; x++)
                if (image.GetPixel(x, y).V < .73f) ink++;
            Check(ink >= 12, $"{name} {labelName} text did not render ({ink} pixels)");
            Record($"ink {name} {labelName}={ink}");
        }
    }

    private async Task Frames(int count = 3)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Until(Func<bool> condition, string description)
    {
        for (int i = 0; i < 600; i++)
        {
            if (condition()) return;
            await Frames(1);
        }
        throw new TimeoutException(description);
    }

    private static void Record(string text) => GD.Print("PROJECT_CARDS " + text);
}
#endif
