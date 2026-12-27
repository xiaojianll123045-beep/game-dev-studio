#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class UnitUiProbe : Node
{
    private static readonly Vector2I Pixels = new(1280, 720);
    private const string OpeningOnlyFlag = "--opening-only";
    private const string SavePath = "user://unit-ui-first-close.json";
    private const string MarketPrefix = "dm_units.market.";
    private const string FirmPrefix = "dm_units.firm.";
    private readonly List<string> failures = new();
    private GameManager game;
    private DragPanel companyWindow;
    private string output;
    private int checks;

    public override async void _Ready()
    {
        var tree = GetTree();
        tree.CreateTimer(180).Timeout += () => { GD.PrintErr("UNIT_UI_TIMEOUT"); tree.Quit(2); };
        try
        {
            Setup();
            await Frames(3);
            game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.Founder.HasCreated = true;
            game.Founder.CompanyName = "Unit UI QA";
            game.SetCareerOpening(1980, "NA", WorldOpening.For(1980).Area("NA").StandardCash, "USA");
            game.UnitUiQaSetAnnualSeed(19801215UL);
            tree.Root.AddChild(game);
            await Frames(15);
            game.Paused = true;
            game.CloseAll();
            game.GetNode<TutorialManager>("TutorialManager").LoadProgress(-1, true);
            await Presented();
            var arguments = OS.GetCmdlineUserArgs();
            if (arguments.Contains(DirectoryFlag, StringComparer.Ordinal))
            {
                await CheckDirectory();
                return;
            }
            if (arguments.Contains(ResearchMouseFlag, StringComparer.Ordinal))
            {
                await CheckResearchMouse();
                return;
            }
            if (arguments.Contains(CheckoutFormFlag, StringComparer.Ordinal))
            {
                await CheckCheckoutForm();
                return;
            }
            if (arguments.Contains(CountryCoverageFlag, StringComparer.Ordinal))
            {
                await CheckCountryCoverage();
                return;
            }
            await Check("opening missing values", Opening);
            if (arguments.Contains(OpeningOnlyFlag, StringComparer.Ordinal))
            {
                await CheckOpeningOnly();
                return;
            }
            await Check("real first monthly settlement", FirstClose);
            if (game.GameMonth == 1)
            {
                await Check("720p desktop search, region and country market", Market);
                await Check("720p private company report", PlayerCard);
                await Check("unentitled rival company report", Rival);
                await Check("save and reload published snapshots", Restore);
                await Check("German at 125 percent", German);
                await Check("Arabic date and negative amount order", Arabic);
            }
            else GD.PrintErr("UNIT_UI_BLOCKED post-close checks require a committed month 1");
            GD.Print($"UNIT_UI_RESULT checks={checks}/8 failures={failures.Count} [{string.Join(" | ", failures)}]");
            tree.Quit(failures.Count == 0 && checks == 8 ? 0 : 1);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"UNIT_UI_FATAL {ex}");
            tree.Quit(1);
        }
    }

    private void Setup()
    {
        string profile = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot/unit-ui-qa"));
        string user = Path.GetFullPath(OS.GetUserDataDir());
        Need(SteamManager.QaIsolationActive && user.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
            "isolated Steam and user data profile");
        Need(DisplayServer.GetName() != "headless", "rendered viewport required");
        output = Path.Combine(profile, "screenshots");
        Directory.CreateDirectory(output);
        using var stream = System.IO.File.OpenRead(ProjectSettings.GlobalizePath("res://.godot/mono/temp/bin/Debug/GameTycoon.dll"));
        using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
        var metadata = pe.GetMetadataReader();
        var mvid = metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
        Need(mvid == typeof(GameManager).Module.ModuleVersionId, "loaded module matches the Debug DLL on disk");
        stream.Position = 0;
        GD.Print($"UNIT_UI_BUILD sha256={Convert.ToHexString(SHA256.HashData(stream))} mvid={mvid} user={user}");
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = Array.IndexOf(Loc.LangNames, "en");
        GlobalSettings.UIScale = 1;
        GlobalSettings.DisplayMode = 0;
        GlobalSettings.Resolution = Array.IndexOf(GlobalSettings.Resolutions, Pixels);
        GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = false;
        GlobalSettings.ReportPopupsEnabled = GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        GetWindow().Mode = Window.ModeEnum.Windowed;
        GetWindow().Size = Pixels;
    }

    private async Task Opening()
    {
        var opening = game.GetDmUnitCompanySnapshot();
        Need(game.GameMonth == 0 && opening?.Month == null && opening?.ProfitMinor == null, "opening has no invented settled company data");
        var market = await OpenMarket();
        Need(HasText(market, Loc.Tr(MarketPrefix + "missing")), "opening market visibly reports missing information");
        await Capture("01-market-opening");
        var sheet = await OpenCompany();
        Need(!Find<Control>(sheet, "DmUnitFirmReport").Visible, "opening firm details begin collapsed");
        await Capture("02-firm-opening");
    }

    private async Task FirstClose()
    {
        await CloseWindows();
        Need(game.AdvanceIndustryOneMonth() && game.GameMonth == 1, "real January 1980 settlement advances the career");
        await CloseWindows();
        var firm = game.GetDmUnitCompanySnapshot();
        var area = game.GetDmUnitRegionSnapshot("NA");
        var country = game.GetDmUnitCountrySnapshot("USA");
        Need(firm is { Month: 1, Currency: "CNY", ProfitMinor: not null, NetCashFlowMinor: not null }, "first close publishes the private company statement");
        Need(area is { Month: 1, Population: > 0 } && country is { Month: 1, Population: > 0 }, "first close publishes both market scopes");
        GD.Print($"UNIT_UI_FIRST_CLOSE career={game.GameMonth} firm={JsonSerializer.Serialize(firm)} region={JsonSerializer.Serialize(area)} country={JsonSerializer.Serialize(country)}");
    }

    private async Task Market()
    {
        var market = await OpenMarket();
        Need(HasText(market, Loc.Tr(MarketPrefix + "region_snapshot")) && HasText(market, Loc.Tr(MarketPrefix + "hardware")),
            "regional market identifies its source and hardware savings");
        await Capture("03-market-region-720p");
        await SelectUsa(market);
        Need(HasText(market, Loc.Tr(MarketPrefix + "snapshot")) && HasText(market, Loc.Tr(MarketPrefix + "reference")),
            "country view distinguishes the committed snapshot from historical reference");
        Need(!HasText(market, Loc.Tr(MarketPrefix + "region_snapshot")), "country scope replaces the regional source");
        await Capture("04-market-country-720p");
    }

    private async Task PlayerCard()
    {
        var sheet = await OpenCompany();
        var report = await ExpandReport(sheet);
        var firm = game.GetDmUnitCompanySnapshot();
        Need(HasText(report, firm.Currency) && HasText(report, Loc.Tr(FirmPrefix + "profit")) &&
            HasText(report, Loc.Tr(FirmPrefix + "flow")), "player report presents the committed currency and finance rows");
        await Capture("05-player-report-720p");
    }

    private Task Rival() => InspectRival(game.UnitUiQaRival(), "06-rival-restricted-720p");

    private async Task InspectRival(AIStudio rival, string screenshot)
    {
        Need(rival != null && game.GetDmUnitCompanySnapshot(IndustryReplay.StudioKey(rival.Name)) == null, "rival has no private unit snapshot");
        var sheet = await OpenCompany(rival);
        await AssertRestrictedReport(sheet, screenshot);
    }

    private async Task AssertRestrictedReport(DragPanel sheet, string screenshot)
    {
        var toggle = Find<Button>(sheet, "DmUnitFirmToggle");
        var report = Find<Control>(sheet, "DmUnitFirmReport");
        var header = Find<Control>(sheet, "DmUnitFirmHeader");
        var problems = new List<string>();
        if (!toggle.Disabled) problems.Add("rival toggle is enabled");
        if (toggle.ButtonPressed) problems.Add("rival toggle starts pressed");
        if (report.Visible) problems.Add("rival report starts visible");
        if (!HasText(header, Loc.Tr(FirmPrefix + "private"))) problems.Add("rival header lacks the localized privacy status");
        if (Labels(report, visibleOnly: false).Any(label => label.Text.Contains("CNY", StringComparison.Ordinal) || label.Text.Any(char.IsDigit)))
            problems.Add("hidden rival labels contain a date or monetary value");
        GD.Print($"UNIT_UI_RIVAL disabled={toggle.Disabled} pressed={toggle.ButtonPressed} visible={report.Visible} header={LabelText(header)}");
        await Reveal(toggle);
        await Click(toggle, requireGuiEvent: false);
        if (toggle.ButtonPressed) problems.Add("rival toggle accepted a real pointer click");
        if (report.Visible) problems.Add("real pointer click revealed the rival report");
        await Capture(screenshot);
        Need(problems.Count == 0, string.Join(" | ", problems));
    }

    private async Task Restore()
    {
        string before = Snapshot();
        var market = await OpenMarket();
        await SelectUsa(market);
        string marketBefore = LabelText(market);
        var report = await ExpandReport(await OpenCompany());
        string companyBefore = LabelText(report);
        await CloseWindows();
        Need(game.UnitUiQaSave(SavePath), "save first closed month to isolated user data");
        Need(game.UnitUiQaLoad(SavePath), "restore the actual saved career");
        await CloseWindows();
        Need(game.GameMonth == 1 && Snapshot() == before, "restored country, region and company snapshots match the committed buffer");
        market = await OpenMarket();
        await SelectUsa(market);
        Need(LabelText(market) == marketBefore, "restored country view displays the same reported values");
        await Capture("07-market-reloaded");
        report = await ExpandReport(await OpenCompany());
        Need(LabelText(report) == companyBefore, "restored company report displays the same reported values");
        await Capture("08-firm-reloaded");
        GD.Print($"UNIT_UI_RESTORE sha256={Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(before)))} month={game.GameMonth}");
    }

    private async Task German()
    {
        await GermanMarket("09-market-de-125");
        var report = await ExpandReport(await OpenCompany());
        Need(HasText(report, Loc.Tr(FirmPrefix + "profit")), "German company report is visible at 125%");
        await Capture("10-firm-de-125");
    }

    private async Task GermanMarket(string screenshot)
    {
        await ApplyLocale("de", 1.25f);
        var market = await OpenMarket();
        await SelectUsa(market);
        Need(GetViewport().GetVisibleRect().Size.DistanceTo(new(1024, 576)) < 2, "125% logical viewport stays inside 720p output");
        Need(HasText(market, Loc.Tr(MarketPrefix + "snapshot")), "German country snapshot heading is visible");
        await Capture(screenshot);
    }

    private async Task CheckOpeningOnly()
    {
        const int total = 4;
        int uncovered = 0;
        GD.Print("UNIT_UI_SCOPE opening-only month=0 missing_values=true arabic_current_month=true german_720p_125_filters=true rival_permissions=if_present");
        GD.Print("UNIT_UI_OUT_OF_SCOPE first_close,published_market_snapshots,player_financial_values,save_reload,arabic_report_month_and_negative_amount");
        var rival = game.UnitUiQaRival();
        if (rival == null)
        {
            uncovered++;
            GD.Print("UNIT_UI_NOT_COVERED opening rival permissions: no real rival is available at career opening");
        }
        else
        {
            await Check("opening rival permissions", () => InspectRival(rival, "opening-rival-restricted"));
        }
        await Check("opening German 720p at 125 percent", () => GermanMarket("opening-market-de-125"));
        await Check("opening Arabic current month", ArabicOpeningMonth);
        Need(game.GameMonth == 0, "opening-only probe never advances the career month");
        GD.Print($"UNIT_UI_OPENING_RESULT checks={checks}/{total} passed={checks - failures.Count} failures={failures.Count} notCovered={uncovered} [{string.Join(" | ", failures)}]");
        GetTree().Quit(failures.Count == 0 && checks + uncovered == total ? 0 : 1);
    }

    private async Task ArabicOpeningMonth()
    {
        await ApplyLocale("ar", 1f);
        var market = await OpenMarket();
        var current = ArabicCurrentMonthLabel(market);
        string expected = MarketMonthToken(game.GameMonth);
        bool ordered = ProtectedNumber(current, expected);
        GD.Print($"UNIT_UI_RTL_OPENING current={current.Text} expectedCurrent={expected} currentOrdered={ordered}");
        await Capture("opening-market-ar-current-month");
        Need(ordered, $"Arabic market heading keeps the opening career month {expected} in year–month order");
    }

    private async Task Arabic()
    {
        await ApplyLocale("ar", 1f);
        var market = await OpenMarket();
        await SelectUsa(market);
        var labels = Labels(market);
        var currentMonth = ArabicCurrentMonthLabel(market);
        var marketDate = labels.Single(label => label.Text.Contains(Loc.Tr(MarketPrefix + "as_of"), StringComparison.Ordinal));
        string currentMonthText = currentMonth.Text;
        string marketDateText = marketDate.Text;
        string expectedCurrentMonth = MarketMonthToken(game.GameMonth);
        int? snapshotMonth = game.GetDmUnitCountrySnapshot("USA")?.Month;
        string expectedReportMonth = snapshotMonth is int month ? MarketMonthToken(month) : "";
        bool currentMonthOrdered = ProtectedNumber(currentMonth, expectedCurrentMonth);
        bool marketDateOrdered = ProtectedNumber(marketDate, expectedReportMonth);
        GD.Print($"UNIT_UI_RTL_MARKET current={currentMonthText} expectedCurrent={expectedCurrentMonth} " +
            $"currentOrdered={currentMonthOrdered} report={marketDateText} expectedReport={expectedReportMonth} reportOrdered={marketDateOrdered}");
        await Capture("11-market-ar-rtl-date");
        var report = await ExpandReport(await OpenCompany());
        var date = Labels(report).First(label => label.Text.Contains("1980", StringComparison.Ordinal));
        var signed = Labels(report).FirstOrDefault(label => System.Text.RegularExpressions.Regex.IsMatch(label.Text, "[-−][0-9٠-٩۰-۹]"));
        await Capture("12-firm-ar-rtl-negative");
        Need(signed != null, "actual first-close company report contains a negative amount");
        var sign = System.Text.RegularExpressions.Regex.Match(signed.Text, "[-−][0-9٠-٩۰-۹][0-9٠-٩۰-۹.,٬٫]*").Value;
        GD.Print($"UNIT_UI_RTL marketDate={marketDateText} firmDate={date.Text} amount={signed.Text} textDirection={signed.TextDirection}");
        Need(currentMonthOrdered, $"Arabic market heading keeps the current career month {expectedCurrentMonth} in year–month order");
        Need(marketDateOrdered, $"Arabic market summary keeps its published report month {expectedReportMonth} in year–month order");
        Need(ProtectedNumber(date, CanonicalDate(date.Text)) && ProtectedNumber(signed, sign),
            "Arabic firm date and signed amount are explicitly kept left to right");
    }

    private static Label ArabicCurrentMonthLabel(Node market) =>
        Labels(market).Single(label => label.Text.Contains(Loc.Tr("dm.ui.month"), StringComparison.Ordinal));

    private string MarketMonthToken(int month) => $"{game.CalendarYearAt(month):D4}-{month % 12 + 1:D2}";

    private static string CanonicalDate(string text) =>
        System.Text.RegularExpressions.Regex.Match(text, "1980[-/][0-9]{2}").Value;

    private static bool ProtectedNumber(Label label, string token) => token.Length != 0 &&
        label.Text.Contains(token, StringComparison.Ordinal) &&
        (label.TextDirection == Control.TextDirection.Ltr || label.Text.Contains($"⁦{token}⁩", StringComparison.Ordinal));

    private string Snapshot() => JsonSerializer.Serialize(new
    {
        Country = game.GetDmUnitCountrySnapshot("USA"),
        Region = game.GetDmUnitRegionSnapshot("NA"),
        Company = game.GetDmUnitCompanySnapshot()
    });

    private async Task ApplyLocale(string code, float scale)
    {
        await CloseWindows();
        int language = Array.IndexOf(Loc.LangNames, code);
        Need(language >= 0, $"available locale {code}");
        game.UnitUiQaSetLocale(language, (int)(scale * 100));
        await Presented();
        Need(Loc.CurrentLangCode == code && Mathf.IsEqualApprox(GetWindow().ContentScaleFactor, scale), $"locale {code} and scale {scale}");
    }

    private async Task<Control> OpenResearchDesk(Func<Task> openLauncher = null)
    {
        const string query = "Market Research";
        await LaunchDesktopApp(query, Loc.Tr("dm.ui.title"), openLauncher);
        var host = Find<Control>(game, "DmResearch");
        Need(HasText(host, Loc.Tr("dm.ui.opportunities")) &&
            !host.FindChildren("UnitMarket_country", "OptionButton", true, false).Any(node => !node.IsQueuedForDeletion()),
            "Market Research initially opens Market Opportunities");
        return host;
    }

    private async Task LaunchDesktopApp(string query, string title, Func<Task> openLauncher = null,
        Func<DragPanel, Task> prepareResults = null)
    {
        await CloseWindows();
        if (openLauncher == null) await Click(Find<Button>(game, "DesktopStart"));
        else await openLauncher();
        var search = GetViewport().GuiGetFocusOwner() as LineEdit;
        Need(search != null && search.IsVisibleInTree(), "desktop Start menu focuses its application search field");
        var start = Ancestor<DragPanel>(search);
        foreach (char character in query)
        {
            using var input = new InputEventKey { WindowId = GetWindow().GetWindowId(), Unicode = character, Pressed = true };
            GetViewport().PushInput(input, true);
        }
        await Presented();
        Need(search.Text == query, "desktop search received the real keyboard input");
        if (prepareResults != null) await prepareResults(start);
        search = start.FindChildren("*", "LineEdit", true, false).OfType<LineEdit>().Single(CoverageControlAlive);
        Need(search.Text == query, "the live Start menu retains the application query");
        var result = DesktopAppResults(start, title).Single();
        await Reveal(result);
        await Click(result);
        await Settle();
        Need(!GodotObject.IsInstanceValid(start) || !start.IsVisibleInTree(), $"launching {title} closes the Start menu");
    }

    private static Button[] DesktopAppResults(Node start, string title) =>
        start.FindChildren("*", "Button", true, false).OfType<Button>()
            .Where(button => CoverageControlAlive(button) && button.AccessibilityName == title).ToArray();

    private async Task<Control> OpenMarket()
    {
        var host = await OpenResearchDesk();
        var units = Find<Button>(host, "Dm_units");
        await Reveal(units);
        await Click(units);
        host = Find<Control>(game, "DmResearch");
        var panel = Ancestor<DragPanel>(host);
        var region = Find<OptionButton>(host, "UnitMarket_region");
        var country = Find<OptionButton>(host, "UnitMarket_country");
        Need(FitsViewport(panel) && VisibleArea(region).Size.Y >= region.Size.Y - 2 && VisibleArea(country).Size.Y >= country.Size.Y - 2 &&
            !Box(region).Intersects(Box(country)), "market viewport contains both selectors and they do not overlap");
        Need(region.ItemCount == EconomicRegionCatalog.ActiveIds.Count, "region selector includes all supported regions");
        Need(country.Selected == 0 && HasText(host, Loc.Tr(MarketPrefix + "title")),
            "real navigation opens Consumer Market with the whole-region scope selected");
        GD.Print($"UNIT_UI_MARKET_ENTRY locale={Loc.CurrentLangCode} query=Market Research app={Loc.Tr("dm.ui.title")} tab={Loc.Tr(MarketPrefix + "title")}");
        return host;
    }

    private async Task SelectUsa(Node host)
    {
        var options = EconomicRegionCatalog.Economies("NA").ToArray();
        int index = Array.FindIndex(options, economy => economy.Code == "USA") + 1;
        Need(index > 0, "USA exists inside the North American market");
        var country = Find<OptionButton>(host, "UnitMarket_country");
        Need(country.ItemCount == options.Length + 1, "country list matches the current regional scope");
        if (country.Selected == index) return;
        await Click(country);
        var popup = country.GetPopup();
        for (int step = 0; PopupOpen(popup) && popup.GetFocusedItem() != index && step < options.Length + 1; step++)
            await PressPopup(popup, popup.GetFocusedItem() < index ? Key.Down : Key.Up);
        Need(PopupOpen(popup) && popup.GetFocusedItem() == index, "country selector reaches USA by keyboard");
        await PressPopup(popup, Key.Enter);
        await Presented();
        var refreshedHost = Find<Control>(game, "DmResearch");
        var refreshedCountry = Find<OptionButton>(refreshedHost, "UnitMarket_country");
        GD.Print($"UNIT_UI_COUNTRY expected={index} selected={refreshedCountry.Selected}");
        Need(refreshedCountry.Selected == index, "USA selection persists through market redraw");
    }

    private async Task<DragPanel> OpenCompany(AIStudio rival = null)
    {
        await CloseWindows();
        if (rival == null) game.UnitUiQaOpenPlayer();
        else game.ShowStudioMarketDetail(rival);
        await Settle();
        companyWindow = game.FindChildren("CompanyDetail*", "", true, false).OfType<DragPanel>()
            .Single(panel => panel.IsVisibleInTree() && !panel.IsQueuedForDeletion());
        Need(FitsViewport(companyWindow), "the sole open company detail fits the viewport");
        return companyWindow;
    }

    private async Task<Control> ExpandReport(DragPanel sheet)
    {
        var toggle = Find<Button>(sheet, "DmUnitFirmToggle");
        var report = Find<Control>(sheet, "DmUnitFirmReport");
        var scroll = Ancestor<ScrollContainer>(toggle);
        Need(!report.Visible && !toggle.ButtonPressed, "private report starts collapsed");
        Need(!toggle.Disabled, "private report toggle is enabled for the player");
        await Reveal(toggle);
        await Click(toggle);
        GD.Print($"UNIT_UI_FIRM_CLICK pressed={toggle.ButtonPressed} visible={report.Visible} inTree={report.IsVisibleInTree()}");
        Need(toggle.ButtonPressed, "player toggle received a pointer click but did not stay pressed");
        Need(report.Visible, "pressed player toggle did not expand its report");
        Need(report.IsVisibleInTree(), "expanded player report has a hidden ancestor");
        scroll.EnsureControlVisible(report);
        await Presented();
        Need(VisibleArea(report).Size.Y >= Math.Min(140, Box(report).Size.Y - 2), "readable portion of expanded finance report fits the viewport");
        return report;
    }

    private async Task CloseWindows()
    {
        if (GodotObject.IsInstanceValid(companyWindow) && companyWindow.IsVisibleInTree())
        {
            await Click(Find<Button>(companyWindow, "WindowClose"));
            Need(!GodotObject.IsInstanceValid(companyWindow) || !companyWindow.IsVisibleInTree(),
                "the company detail close button dismisses its protected window");
        }
        companyWindow = null;
        game.CloseAll();
        await Presented();
    }

    private async Task Reveal(Control target)
    {
        Ancestor<ScrollContainer>(target).EnsureControlVisible(target);
        await Presented();
    }

    private async Task Click(Control target, bool requireGuiEvent = true)
    {
        var bounds = Box(target);
        var visible = VisibleArea(target);
        Need(target.IsVisibleInTree() && visible.Size.X > 8 && visible.Size.Y >= bounds.Size.Y - 2,
            $"click target {target.Name} is clipped: bounds={bounds}, visible={visible}");
        Vector2 point = visible.GetCenter();
        using var motion = new InputEventMouseMotion { Position = point, GlobalPosition = point };
        GetViewport().PushInput(motion, true);
        await Frames(1);
        var hovered = GetViewport().GuiGetHoveredControl();
        Need(hovered == target || (hovered != null && target.IsAncestorOf(hovered)),
            $"click target {target.Name} is obstructed at {point}: hovered={hovered?.GetPath().ToString() ?? "<none>"}");
        int downEvents = 0;
        void Observe(InputEvent input)
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) downEvents++;
        }
        target.GuiInput += Observe;
        try
        {
            foreach (bool down in new[] { true, false })
            {
                using var input = new InputEventMouseButton { Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left,
                    Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0 };
                GetViewport().PushInput(input, true);
                await Frames(1);
            }
        }
        finally
        {
            if (GodotObject.IsInstanceValid(target)) target.GuiInput -= Observe;
        }
        GD.Print($"UNIT_UI_CLICK target={target.GetType().Name} point={point} downEvents={downEvents}");
        Need(!requireGuiEvent || downEvents == 1, $"left-button down delivery count was {downEvents}");
        await Presented();
    }

    private void PushMouseButton(Vector2 point, bool down)
    {
        using var input = new InputEventMouseButton { Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left,
            Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0 };
        GetViewport().PushInput(input, true);
    }

    private static bool PopupOpen(PopupMenu popup) =>
        GodotObject.IsInstanceValid(popup) && !popup.IsQueuedForDeletion() && popup.Visible;

    private async Task PressPopup(PopupMenu popup, Key key)
    {
        var popupWindowId = popup.GetWindowId();
        var root = GetWindow();
        using var down = new InputEventKey { WindowId = popupWindowId, Keycode = key, PhysicalKeycode = key, Pressed = true };
        Input.ParseInputEvent(down);
        await Frames(1);
        // Selecting an item can rebuild the entire menu before the key comes back up.
        using var up = new InputEventKey { WindowId = PopupOpen(popup) ? popupWindowId : root.GetWindowId(),
            Keycode = key, PhysicalKeycode = key, Pressed = false };
        Input.ParseInputEvent(up);
        await Frames(1);
    }

    private async Task Capture(string name)
    {
        await Presented();
        using var image = GetViewport().GetTexture().GetImage();
        Need(image != null && image.GetSize() == Pixels, "viewport screenshot is 1280×720");
        Need(image.SavePng(Path.Combine(output, name + ".png")) == Error.Ok, $"saved viewport {name}");
        GD.Print($"UNIT_UI_SCREENSHOT {name} sha256={Convert.ToHexString(SHA256.HashData(image.GetData()))}");
    }

    private static Rect2 Box(Control control) => control.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, control.Size);
    private bool FitsViewport(Control control) => GetViewport().GetVisibleRect().Grow(1).Encloses(Box(control));
    private Rect2 VisibleArea(Control control)
    {
        var area = Box(control).Intersection(GetViewport().GetVisibleRect());
        for (Node parent = control.GetParent(); parent != null; parent = parent.GetParent())
            if (parent is Control clip && (clip.ClipContents || clip is ScrollContainer)) area = area.Intersection(Box(clip));
        return area;
    }

    private static Label[] Labels(Node root, bool visibleOnly = true) => root.FindChildren("*", "Label", true, false)
        .OfType<Label>().Where(label => !label.IsQueuedForDeletion() && (!visibleOnly || label.IsVisibleInTree())).ToArray();
    private static bool HasText(Node root, string text) => Labels(root).Any(label => label.Text.Contains(text, StringComparison.Ordinal));
    private static string LabelText(Node root) => string.Join((char)10, Labels(root).Select(label => label.Text));
    private static T Find<T>(Node root, string name) where T : Node => root.FindChildren(name, "", true, false).OfType<T>()
        .First(node => !node.IsQueuedForDeletion());
    private static T Ancestor<T>(Node node) where T : Node
    {
        for (Node parent = node.GetParent(); parent != null; parent = parent.GetParent())
            if (parent is T result) return result;
        throw new InvalidOperationException($"No {typeof(T).Name} ancestor for {node.Name}");
    }

    private async Task Frames(int count = 2)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
    private async Task Presented()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await Frames();
    }
    private async Task Settle()
    {
        await ToSignal(GetTree().CreateTimer(.25), SceneTreeTimer.SignalName.Timeout);
        await Presented();
    }
    private async Task Check(string name, Func<Task> test)
    {
        checks++;
        try { await test(); GD.Print($"UNIT_UI_PASS {name}"); }
        catch (Exception ex) { failures.Add(name); GD.PrintErr($"UNIT_UI_FAIL {name}: {ex}"); }
    }
    private static void Need(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

public partial class GameManager
{
    internal void UnitUiQaSetAnnualSeed(ulong seed) => _annualOpeningSeed = seed;
    internal void UnitUiQaOpenPlayer() => ShowCompanyDetail(Founder.CompanyName, true, null, _devMgr);
    internal AIStudio UnitUiQaRival() => _competitor.Studios.FirstOrDefault(studio => !studio.IsAcquired);
    internal bool UnitUiQaSave(string path) => SaveGame(path);
    internal bool UnitUiQaLoad(string path) => LoadGame(path);
    internal void UnitUiQaSetLocale(int language, int percent)
    {
        ChangeDeskLanguage(language);
        CloseSaveLoad();
        ClosePauseMenu();
        ApplyCareerUiScale(percent);
    }
}
#endif
