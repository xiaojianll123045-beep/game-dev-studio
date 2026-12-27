#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

public partial class PageHelpProbe : Node
{
    private const string ScenePath = "res://dev_tests/page_help/probe.tscn";
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const ulong Seed = 198019;
    private GameManager game;
    private string group;
    private string locale;
    private const string Help = "PageTutorialHelp", Popup = "PageTutorialPopup";

    public override async void _Ready()
    {
        try
        {
            CheckIsolation();
            var args = OS.GetCmdlineUserArgs();
            locale = args.Single(arg => arg is "zh" or "en");
            group = args.Single(arg => arg.StartsWith("group=")).Substring(6);
            await Boot();
            switch (group)
            {
                case "core": await Core(); break;
                case "market": await Market(); break;
                case "software": await Software(); break;
                case "industry": await Industry(); break;
                default: throw new ArgumentException($"unknown group {group}");
            }
            GD.Print($"PAGE_HELP PASS {locale} {group}");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr($"PAGE_HELP FAIL {locale} {group} {error}");
            GetTree().Quit(1);
        }
    }

    private void CheckIsolation()
    {
        var profile = Path.GetFullPath(OS.GetEnvironment("APPDATA"));
        var cache = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot"));
        var user = Path.GetFullPath(OS.GetUserDataDir());
        Need(SceneFilePath == ScenePath && SteamManager.QaIsolationActive && !SteamManager.Initialized, "use the isolated Debug runner");
        Need(string.Equals(Path.GetDirectoryName(profile), cache, StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(profile).StartsWith("page-help-qa-", StringComparison.Ordinal) &&
            user.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
            StudioSaveLibrary.List().Count == 0, "fresh isolated profile required");
        GD.Print($"PAGE_HELP PROFILE {user} mvid={typeof(GameManager).Module.ModuleVersionId}");
    }

    private async Task Boot()
    {
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = locale == "zh" ? 0 : 1;
        GlobalSettings.UIScale = 1.0f;
        GlobalSettings.DisplayMode = 0;
        Loc.Init();
        Loc.SetLang(GlobalSettings.Language);
        GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        GlobalSettings.CustomSavePath = "";
        GetTree().Root.MinSize = new(640, 480);
        GD.Seed(Seed);
        game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.SetIndustryReplaySeed(Seed);
        const string economy = "USA";
        int year = 2010;
        string region = EconomicRegionCatalog.ForEconomy(economy);
        game.SetCareerOpening(year, region, WorldOpening.For(year).Area(region).StandardCash, economy);
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = "Page Help QA";
        game.Paused = true;
        await Frames(1);
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        await Until(() => Visible<Control>(game, "CompanySummary").Any(), "studio HUD", 90_000);
        var root = GetTree().Root;
        root.Mode = Window.ModeEnum.Windowed;
        root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        root.Size = OS.GetCmdlineUserArgs().Contains("layout=narrow") ? new(880, 560) : new(1440, 900);
        await Frames(8);
        game.SetStudioClockPaused(true);
        game.CloseAll();
        await Frames();
        if (Visible<Button>(game, "DeclineTutorial").FirstOrDefault() is { } decline) await Click(decline);
        game.ResMgr.Money = 10_000_000;
        Need(Loc.CurrentLangCode == locale && !SteamManager.Initialized, "incorrect language or Steam active");
        GD.Print($"PAGE_HELP VIEW locale={locale} group={group} physical={GetTree().Root.Size} logical={GetTree().Root.GetVisibleRect().Size}");
    }

    private async Task Core()
    {
        KeyPress(GetTree().Root, Key.Escape); await Frames();
        var pause = Named<Control>(game, "PauseSheet");
        await Verify(pause, "pause", expectedTitle: Loc.Tr("page.pause.title"));
        Open("ShowSettingsPanel"); await Frames();
        var settings = Named<Control>(game, "SettingsSheet");
        await Verify(settings, "settings", expectedTitle: Loc.Tr("page.settings.title"));
        KeyPress(GetTree().Root, Key.Escape); await Frames();
        Need(On(pause) && !On(settings), "Settings Esc did not return to Pause");
        KeyPress(GetTree().Root, Key.Escape); await Frames();
        Need(!On(pause) && game.Paused, "Pause Esc did not restore the paused studio");

        Open("ShowDevCenterPanel"); await Frames();
        var center = OwnerFor("dev_center");
        await Verify(center, "dev_center");
        await Click(Named<Button>(center, "DevelopmentNewProject"));
        var wizard = Named<Control>(game, "DevelopmentGameWizard");
        var wizardHost = Ancestor<DragPanel>(wizard);
        string[] steps = { "project_wizard", "project_wizard_market", "project_wizard_technology", "project_wizard_production" };
        await Verify(wizardHost, steps[0]);
        await Click(Named<Button>(wizard, "WizardPrimary"));
        await Verify(wizardHost, steps[1]);
        await Click(Named<Button>(wizard, "WizardBack"));
        await Verify(wizardHost, steps[0]);
        GD.Print("PAGE_HELP SCOPE wizard technology/production require qualified choices; covered statically");
        game.CloseAll(); await Frames();
        await ReadingContract();
        game.CloseAll(); await Frames();
        await EmployeeMenu();
    }

    private async Task EmployeeMenu()
    {
        Open("ShowAllEmployeesPanel"); await Frames();
        var rows = Named<VBoxContainer>(game, "EmployeeRows");
        var row = rows.GetChildren().OfType<PanelContainer>().First();
        var roster = Snapshot(rows);
        for (int round = 0; round < 2; round++)
        {
            Mouse(row, MouseButton.Right);
            PopupMenu menu = null;
            await Until(() => (menu = Nodes(game).OfType<PopupMenu>().SingleOrDefault(m => m.Name == "_ctxMenu" && m.Visible)) != null, "employee row right click");
            int index = menu.GetItemIndex(814);
            Need(index == menu.ItemCount - 1 && menu.GetItemId(index - 1) == 6, "help command should follow the existing Close command");
            for (int attempts = 0; menu.GetFocusedItem() != index && attempts <= menu.ItemCount; attempts++)
            {
                KeyPress(menu, Key.Down); await Frames(1);
            }
            Need(menu.GetFocusedItem() == index, "keyboard did not reach employee help");
            KeyPress(menu, Key.Enter);
            await Until(() => VisiblePopups().Any(), "employee help action did not open");
            var guide = VisiblePopups().Single();
            Need(guide.GetMeta("guide_topic", "").AsString() == "employee_actions" &&
                Body(guide).Text.StartsWith(Dual("先看菜单顶端的姓名和所属团队", "Check the name and team at the top of the menu")),
                "employee menu opened the wrong lesson");
            await Click(Named<Button>(guide, "PageGuideClose")); await Closed(guide, rows);
            Need(roster == Snapshot(rows), "employee help changed roster or business state");
        }
        GD.Print($"PAGE_HELP CASE {locale} employee_actions right-click,keyboard,x,reopen state=unchanged");
    }

    private async Task Market()
    {
        OwnPack("exchange");
        Open("ShowExchangeDesk"); await Frames();
        var copy = new HashSet<string>();
        for (int tab = 0; tab < 6; tab++)
        {
            string topic = $"exchange_{tab}";
            if (tab != 0)
            {
                var picker = Visible<OptionButton>(game).Single(button => button.ItemCount == 6 && button.Selected == tab - 1);
                await Choose(picker, tab);
            }
            var host = OwnerFor(topic);
            Need(copy.Add(await Verify(host, topic)), $"{topic} reused another exchange tab lesson verbatim");
        }
        var exchange = OwnerFor("exchange_5");
        await Click(Caption(exchange, Dual("打开公司股市", "Open studio stock market")));
        await Verify(OwnerFor("companies"), "companies");
        game.CloseAll(); await Frames();

        game.ShowWorldDirectoryDesk(); await Frames();
        var world = Named<Control>(game, "WorldDirectoryDesk");
        var search = Named<LineEdit>(world, "WorldSearch");
        await Click(search);
        KeyPress(search.GetWindow(), Key.Z, unicode: (uint)'z'); await Frames();
        Need(search.Text == "z", "directory search did not receive draft input");
        await Verify(world, "world_directory");
        Need(search.Text == "z", "directory query changed while reading help");
        var products = Caption(world, Loc.Tr("world_dir.products") + " [", prefix: true);
        await Click(products);
        Need(!VisiblePopups().Any(), "world directory tab opened an unsolicited popup");
        string product = await Verify(world, "world_directory_products");
        await Click(Caption(world, Loc.Tr("l3.background") + " [", prefix: true));
        Need(product != await Verify(world, "world_directory_background"), "background reused product lesson");
        await Click(Caption(world, Loc.Tr("world_dir.companies") + " [", prefix: true));
        await Verify(world, "world_directory");
    }

    private async Task Software()
    {
        OwnPack("software");
        Open("ShowSoftwareDesk"); await Frames();
        var home = OwnerFor("software_home");
        string homeCopy = await Verify(home, "software_home");
        await Click(Caption(home, Dual("规划新软件", "Plan new software")));
        var planCopy = await Verify(OwnerFor("software_plan"), "software_plan");
        Need(homeCopy != planCopy, "software home and plan show the same lesson");
        game.CloseAll(); await Frames();
        Open("ShowSoftwareDesk"); await Frames();
        await Click(Caption(OwnerFor("software_home"), Dual("已发行软件 (", "Published software ("), prefix: true));
        Need(homeCopy != await Verify(OwnerFor("software_catalog"), "software_catalog"), "software catalog reused home help");
        game.CloseAll(); await Frames();
        CardUI.ShowStore(); await Frames();
        var store = await Verify(OwnerFor("card_store"), "card_store");
        game.CloseAll(); await Frames();
        CardUI.ToggleDrawer(); await Frames(12);
        var drawer = await Verify(OwnerFor("card_drawer"), "card_drawer");
        if (locale == "zh") Need(store != drawer, "Chinese card drawer reused store lesson");
    }

    private async Task Industry()
    {
        Open("ShowIndustryDesk", "history"); await Frames();
        var industry = Named<Control>(game, "IndustryChronicle");
        await IndustryTab(industry, "technology");
        await Verify(industry, "research_portfolio");
        await IndustryTab(industry, "history");
        var history = Topic(OnlyHelp(industry));
        Need(history.Contains("history") || history.Contains("chronicle"), "history exposed a stale industry topic");
        await Verify(industry, "industry_history");
        await IndustryTab(industry, "technology");
        await Verify(industry, "research_portfolio");
        if (HasIndustryTab(industry, "rivals"))
        {
            await IndustryTab(industry, "rivals");
            var chooser = Named<OptionButton>(industry, "CompetitorSection");
            await Choose(chooser, 3);
            await Verify(industry, "diplomacy");
            await Choose(Named<OptionButton>(industry, "CompetitorSection"), 0);
            var market = Topic(OnlyHelp(industry));
            Need(market.Contains("market") || market.Contains("rival"), "rival market exposed stale diplomacy help");
            await Verify(industry, "industry_rivals_market");
        }
        else GD.Print("PAGE_HELP SKIP rivals prereq: no rival tab for this seed/year");
        game.CloseAll(); await Frames();
        game.ShowAutomationDesk(); await Frames();
        var automation = Named<Control>(game, "AutomationDesk");
        await Verify(automation, "automation_overview");
        await Click(Caption(automation, Loc.Tr("automation.default_teams.tab")));
        await Verify(automation, "default_teams");
        await Click(Caption(Named<Control>(automation, "AutomationDefaultTeams"), Loc.Tr("automation.default_teams.kind.port")));
        await Verify(automation, "default_teams_port");
        await Click(Caption(automation, Loc.Tr("automation.title")));
        await Verify(automation, "automation_overview");
        await Click(Caption(automation, Loc.Tr("automation.default_teams.tab")));
        await Verify(automation, "default_teams_port");
    }

    private bool HasIndustryTab(Control host, string id) => Visible<Button>(host, "IndustrySection_" + id).Any() ||
        Visible<OptionButton>(host, "IndustrySectionPicker").Any(picker => Enumerable.Range(0, picker.ItemCount)
            .Any(index => picker.GetItemMetadata(index).AsString() == id));

    private async Task IndustryTab(Control host, string id)
    {
        if (Visible<Button>(host, "IndustrySection_" + id).SingleOrDefault() is { } button) await Click(button);
        else
        {
            var picker = Named<OptionButton>(host, "IndustrySectionPicker");
            await Choose(picker, Enumerable.Range(0, picker.ItemCount).Single(index => picker.GetItemMetadata(index).AsString() == id));
        }
    }

    private async Task Choose(OptionButton option, int index)
    {
        if (option.Selected == index) return;
        await Click(option);
        var menu = option.GetPopup();
        await Until(() => menu.Visible, $"picker {option.Name} open");
        // Opening uses a mouse click. Native popup navigation uses input events, never ItemSelected.Emit().
        for (int attempts = 0; menu.GetFocusedItem() != index && attempts <= menu.ItemCount; attempts++)
        {
            KeyPress(menu, Key.Down); await Frames(1);
        }
        Need(menu.GetFocusedItem() == index, $"picker {option.Name} did not reach item {index}");
        KeyPress(menu, Key.Enter);
        await Until(() => !menu.Visible, $"picker {option.Name} closed");
        await Frames();
    }

    private async Task ReadingContract()
    {
        var host = game.MakePanel(Dual("帮助测试", "Help QA"));
        const string id = "qa_reading_contract";
        string line = Dual("这条测试说明用于验证文字滚动和翻页边界。", "This test paragraph exercises the scrolling and paging boundaries.");
        // Build a deterministic fixture using the same product registration and layout paths.
        GlobalSettings.WindowGuidesEnabled = true;
        game.RegisterPageTutorial(host, id, "stale", "stale");
        var text = string.Join("\n", Enumerable.Range(1, 90).Select(i => $"{i:D2}. {line}"));
        game.RegisterPageTutorial(host, id, Dual("滚动测试", "Scrolling fixture"), text, offerAutomatically: false);
        await Frames();
        Need(!VisiblePopups().Any(), "deferred automatic callback survived same-ID manual rebind");
        GlobalSettings.WindowGuidesEnabled = false;
        var model = ReadModel();
        var guide = await OpenGuide(host, id);
        Need(Body(guide).Text == text, "same-ID rebind retained stale help copy");
        var scroll = Named<ScrollContainer>(guide, "PageGuideScroll");
        var bar = scroll.GetVScrollBar();
        var up = Named<Button>(guide, "PageGuideUp");
        var down = Named<Button>(guide, "PageGuideDown");
        var progress = Named<ProgressBar>(guide, "PageGuideProgress");
        Need(On(bar) && scroll.ScrollVertical == 0 && up.Disabled && !down.Disabled, "long lesson did not begin at the top");
        Mouse(scroll, MouseButton.WheelDown); await Frames();
        int wheel = scroll.ScrollVertical;
        Need(wheel > 0 && !up.Disabled, "mouse wheel did not scroll the help text");
        await Click(down);
        Need(scroll.ScrollVertical > wheel, "PageGuideDown did not scroll");
        int beforePage = scroll.ScrollVertical;
        KeyPress(guide, Key.Pageup); await Frames();
        Need(scroll.ScrollVertical < beforePage, "PageUp did not move the lesson");
        KeyPress(guide, Key.Pagedown); await Frames();
        Need(scroll.ScrollVertical > 0, "PageDown did not move the lesson");
        KeyPress(guide, Key.End); await Frames();
        int bottom = scroll.ScrollVertical;
        Need(bottom >= bar.MaxValue - bar.Page - 2 && down.Disabled && progress.Value >= 99, "End did not reach the last paragraph");
        KeyPress(guide, Key.Home); await Frames();
        Need(scroll.ScrollVertical <= 1 && up.Disabled && progress.Value <= 1, "Home did not return to the first paragraph");
        await Click(guide.GetOkButton());
        await Closed(guide, host);
        guide = await OpenGuide(host, id);
        Need(Named<ScrollContainer>(guide, "PageGuideScroll").ScrollVertical == 0, "reopening retained old scroll offset");
        await Click(Named<Button>(guide, "PageGuideClose"));
        await Closed(guide, host);
        game.RegisterPageTutorial(host, "qa_reading_short", Dual("短文测试", "Short fixture"), line, offerAutomatically: false);
        guide = await OpenGuide(host, "qa_reading_short");
        Need(!On(Named<ScrollContainer>(guide, "PageGuideScroll").GetVScrollBar()) &&
            !Visible<Control>(guide, "PageGuideNavigation").Any(), "short help unexpectedly needs scroll navigation");
        KeyPress(guide, Key.Escape); await Closed(guide, host);
        Need(model.Equals(ReadModel()), "reading contract changed the studio state");
        GD.Print($"PAGE_HELP SCROLL {locale} wheel={wheel} bottom={bottom}");
    }

    private async Task<string> Verify(Control host, string topic, string expectedTitle = null)
    {
        string before = Snapshot(host);
        var guide = await OpenGuide(host, topic);
        var body = Body(guide).Text;
        Need(body.Trim().Length >= 12 && guide.Title.Trim().Length > 0, $"{topic} has an empty lesson");
        if (expectedTitle != null) Need(guide.Title == expectedTitle, $"{topic} title mismatch: {guide.Title}");
        Need(!Regex.IsMatch(body, @"^\s*(page|manual|tut|industry|automation)\.[\w.]+\s*$"), $"{topic} shows an untranslated key");
        if (locale == "en") Need(!Regex.IsMatch(guide.Title + body, "[一-鿿]"), $"{topic} has Chinese text in English help");
        var reading = Named<ScrollContainer>(guide, "PageGuideScroll");
        Need(!On(reading.GetHScrollBar()), $"{topic} has horizontal overflow");
        int offset = 0;
        if (On(reading.GetVScrollBar()))
        {
            Mouse(reading, MouseButton.WheelDown); await Frames();
            offset = reading.ScrollVertical;
            Need(offset > 0, $"{topic} shows a scroll bar but did not respond to wheel input");
        }
        await Click(Named<Button>(guide, "PageGuideClose")); await Closed(guide, host);
        guide = await OpenGuide(host, topic);
        Need(Body(guide).Text == body, $"{topic} changed on replay");
        await Click(guide.GetOkButton()); await Closed(guide, host);
        guide = await OpenGuide(host, topic);
        KeyPress(guide, Key.Escape); await Closed(guide, host);
        Need(before == Snapshot(host), $"{topic} changed business or underlying form/scroll state");
        GD.Print($"PAGE_HELP CASE {locale} {topic} title={guideTitle(topic, expectedTitle)} chars={body.Length} wheel={offset} close=x,ok,esc state=unchanged");
        return body;
    }

    private static string guideTitle(string topic, string expectedTitle) => expectedTitle ?? topic;

    private async Task<AcceptDialog> OpenGuide(Control host, string topic)
    {
        Need(!VisiblePopups().Any(), $"{topic} had an unsolicited or stale popup");
        var button = OnlyHelp(host);
        Need(Topic(button) == topic, $"{host.Name} expected {topic}, got {Topic(button)}");
        Need(button.TooltipText == Loc.Tr("page.help") && button.AccessibilityName == Loc.Tr("page.help"), $"{topic} lacks translated help labels");
        await Click(button);
        await Until(() => VisiblePopups().Any(), $"{topic} did not open by mouse click");
        var guide = VisiblePopups().Single();
        Need(guide.GetMeta("guide_topic", "").AsString() == topic && host.IsAncestorOf(guide), $"clicked {topic} but opened another lesson");
        await Frames();
        Need(guide.GetOkButton().Text == Loc.Tr("page.got_it"), $"{topic} confirmation text mismatch");
        return guide;
    }

    private async Task Closed(AcceptDialog guide, Control host)
    {
        await Until(() => !Alive(guide), "help dialog was not freed on close");
        Need(On(host) && !VisiblePopups().Any(), "closing the help affected the underlying window or left another help visible");
    }

    private void OwnPack(string id) => ((HashSet<string>)typeof(GameManager).GetField("_ownedStudioPacks", Members).GetValue(game)).Add(id);
    private void Open(string method, params object[] args) =>
        (typeof(GameManager).GetMethod(method, Members) ?? throw new MissingMethodException(method)).Invoke(game, args);
    private string Dual(string zh, string en) => locale == "zh" ? zh : en;
    private static string Topic(Button help) => help.GetMeta("topic", "").AsString();
    private static Label Body(AcceptDialog guide) => Named<Label>(guide, "PageGuideText");
    private static Button OnlyHelp(Control host) => Named<Button>(host, Help);
    private Control OwnerFor(string topic)
    {
        var button = Visible<Button>(game, Help).Single(b => Topic(b) == topic);
        for (Node node = button.GetParent(); node is Control; node = node.GetParent())
            if (node.HasMeta(Help) && node.GetMeta(Help).AsGodotObject() == button) return (Control)node;
        throw new InvalidOperationException($"help owner not found for {topic}");
    }
    private IEnumerable<AcceptDialog> VisiblePopups() => Nodes(GetTree().Root).OfType<AcceptDialog>()
        .Where(w => w.Name == Popup && w.Visible && !w.IsQueuedForDeletion());

    private object ReadModel() => (game.GameMonth, game.BusinessDay, game.MonthProgress, game.Paused, game.ResMgr.DisplayCash,
        game.ResMgr.CashbookRevision, Services.GameDevManager.Projects.Count, Services.GameDevManager.CompletedProjects.Count,
        GlobalSettings.WindowGuidesEnabled, GlobalSettings.AutoSaveEnabled);

    private string Snapshot(Control host) => ReadModel() + "|" + string.Join("|", Nodes(host).Select(control => control switch
    {
        LineEdit line when On(line) => $"line:{line.Text}",
        TextEdit edit when On(edit) => $"edit:{edit.Text}",
        OptionButton option when On(option) => $"option:{option.Selected}",
        CheckBox check when On(check) => $"check:{check.ButtonPressed}",
        SpinBox spin when On(spin) => $"spin:{spin.Value:R}",
        ScrollContainer scroll when On(scroll) => $"scroll:{scroll.ScrollHorizontal}:{scroll.ScrollVertical}",
        _ => null
    }).Where(value => value != null));

    private static T Ancestor<T>(Node node) where T : Node
    {
        for (var current = node; current != null; current = current.GetParent())
            if (current is T match) return match;
        throw new InvalidOperationException($"missing ancestor {typeof(T).Name} at {node.Name}");
    }

    private static IEnumerable<Node> Nodes(Node root)
    {
        foreach (var node in root.GetChildren())
        {
            yield return node;
            foreach (var descendant in Nodes(node)) yield return descendant;
        }
    }

    private static IEnumerable<T> Visible<T>(Node root, string name = null) where T : Control =>
        Nodes(root).OfType<T>().Where(node => On(node) && (name == null || node.Name == name));
    private static T Named<T>(Node host, string name) where T : Control => Visible<T>(host, name).Single();
    private static Button Caption(Node host, string text, bool prefix = false) => Visible<Button>(host).Single(button =>
        prefix ? button.Text.StartsWith(text, StringComparison.Ordinal) : button.Text == text);
    private static bool Alive(Node node) => IsInstanceValid(node) && !node.IsQueuedForDeletion();
    private static bool On(Control control) => Alive(control) && control.IsVisibleInTree();
    private static Vector2 Center(Control control) => control.GetGlobalTransformWithCanvas() * (control.Size / 2);

    private async Task Click(Control control)
    {
        Need(On(control) && control is not BaseButton { Disabled: true }, $"non-clickable {control?.Name}");
        var containers = new List<ScrollContainer>();
        for (var p = control.GetParent(); p is Control; p = p.GetParent())
            if (p is ScrollContainer scroll) containers.Add(scroll);
        foreach (var scroll in containers) { scroll.EnsureControlVisible(control); await Frames(2); }
        Mouse(control, MouseButton.Left);
        await Frames();
    }

    private static void Mouse(Control control, MouseButton button)
    {
        var viewport = control.GetViewport();
        var point = Center(control);
        Need(viewport.GetVisibleRect().HasPoint(point), $"{control.Name} not on viewport at {point} ({viewport.GetVisibleRect()})");
        for (var p = control.GetParent(); p is Control parent; p = p.GetParent())
            if (parent.ClipContents)
                Need(new Rect2(Vector2.Zero, parent.Size).HasPoint(parent.GetGlobalTransformWithCanvas().AffineInverse() * point),
                    $"{control.Name} clipped by {parent.Name} at {point}");
        if (viewport is Window child && child.GetParent() != null && child.GetParent().GetViewport() is Window parentWindow && parentWindow.GuiEmbedSubwindows)
        {
            point = (Vector2)child.Position + child.GetFinalTransform() * point;
            viewport = parentWindow;
        }
        viewport.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
        foreach (var pressed in new[] { true, false })
            viewport.PushInput(new InputEventMouseButton { Position = point, GlobalPosition = point,
                ButtonIndex = button, Factor = 1, Pressed = pressed }, true);
    }

    private static void KeyPress(Window window, Key key, uint unicode = 0)
    {
        foreach (var pressed in new[] { true, false })
            Input.ParseInputEvent(new InputEventKey { WindowId = window.GetWindowId(), Keycode = key,
                PhysicalKeycode = key, Unicode = unicode, Pressed = pressed });
        Input.FlushBufferedEvents();
    }

    private async Task Frames(int count = 4)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Until(Func<bool> test, string detail, ulong timeout = 7000)
    {
        ulong end = Time.GetTicksMsec() + timeout;
        while (!test() && Time.GetTicksMsec() < end) await Frames(1);
        Need(test(), detail);
    }

    private static void Need(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
#endif
