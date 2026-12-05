using Godot;
using System;
using System.Linq;
using Chapter = TutorialManager.Chapter;

/// <summary>The studio desk lives below modal windows and reads the same projects the simulation advances.</summary>
public partial class GameManager
{
    private static readonly Color DeskInk = new("1d303b"), DeskSlate = new("415966"), DeskPaper = new("fffaf0"),
        DeskMuted = new("566764"), DeskTeal = new("176b5e"), DeskMint = new("a6dfc9"), DeskGold = new("f6c572");
    private Control _desk;
    private Label _studioTitle, _briefTitle, _briefStatus, _briefNote, _ledgerValue, _ledgerPeriod, _cycleLabel;
    private Button _briefButton, _briefSoftware, _deskLedgerButton, _deskDebtButton;
    private ColorRect[] _stageMarkers;
    private readonly Label[] _stageCaptions = new Label[4];
    private Action _briefBusinessAction;
    private ProgressBar _briefProgress;
    private Control _profitPlot;
    private GameProject _focusProject;
    private string _lastCash;
    private (int count, int month, long income, long expense) _ledgerKey;

    private bool CanUseDeskWindows => !IsAnyModalOpen && !IsExpandedSheet(_pausePanel) && !IsExpandedSheet(_saveLoadPanel);

    private static string DeskText(string key) => Loc.Tr("desk." + key);
    private static Label DeskLabel(Control host, string text, int size, Color color, float x, float y, float w, float h)
    {
        var label = new Label { Text = text,
            VerticalAlignment = VerticalAlignment.Center, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        host.AddChild(label);
        if (host is HBoxContainer)
        {
            label.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            return label;
        }
        label.OffsetLeft = x;
        label.OffsetRight = x + w;
        label.OffsetTop = y;
        label.OffsetBottom = y + h;
        return label;
    }

    private static float DeskTextWidth(Control control, string text) => Mathf.Ceil(control.GetThemeFont("font").GetStringSize(
        text, fontSize: control.GetThemeFontSize("font_size")).X);

    private static Panel DeskPanel(Control host, float x, float y, float w, float h, Color color, int radius = 8)
    {
        var panel = new Panel { Position = new(x, y), Size = new(w, h) };
        Theme.ApplyPanel(panel, color, radius: radius, shadowSize: 3);
        host.AddChild(panel);
        return panel;
    }

    private static HBoxContainer DeskCardHeader(Control card, float width, float height)
    {
        var header = new Panel { Size = new(width, height), MouseFilter = Control.MouseFilterEnum.Ignore };
        var style = Theme.Panel(DeskInk);
        style.CornerRadiusBottomLeft = style.CornerRadiusBottomRight = 0;
        header.AddThemeStyleboxOverride("panel", style);
        card.AddChild(header);
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        header.AddChild(row);
        row.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        row.OffsetLeft = 12;
        row.OffsetRight = -12;
        return row;
    }

    private static StyleBoxFlat DeskButtonSurface(Color color)
    {
        var surface = Theme.Panel(color, null, 5);
        surface.ContentMarginLeft = 7;
        surface.ContentMarginRight = 7;
        return surface;
    }

    private static Button DeskButton(Control host, string text, Action action, float x, float y, float w, float h, Color bg, Color ink, int fs = 13, Button button = null)
    {
        button ??= new Button();
        button.Text = text;
        button.ClipText = true;
        button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        button.AddThemeFontSizeOverride("font_size", fs);
        button.AddThemeStyleboxOverride("normal", DeskButtonSurface(bg));
        button.AddThemeStyleboxOverride("hover", DeskButtonSurface(bg.Lerp(ink, 0.11f)));
        button.AddThemeStyleboxOverride("pressed", DeskButtonSurface(bg.Lerp(ink, 0.18f)));
        var focus = Theme.Panel(Colors.Transparent, DeskGold, 5, 2);
        button.AddThemeStyleboxOverride("focus", focus);
        foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color" })
            button.AddThemeColorOverride(state, ink);
        button.Pressed += action;
        host.AddChild(button);
        button.OffsetLeft = x;
        button.OffsetRight = x + w;
        button.OffsetTop = y;
        button.OffsetBottom = y + h;
        return button;
    }

    // Keep the hit targets above management windows, including the encyclopedia and F9 log.
    private const float StudioClockWidth = 100f;
    private const float StudioClockMeterWidth = StudioClockWidth - 12f;
    private CanvasLayer _studioOverlay;
    private Panel _clockBar;
    private Label _clockDate, _clockTime;
    private ColorRect _monthMeter;

    private void EnsureStudioClockBar()
    {
        if (_studioOverlay != null) return;
        _studioOverlay = new CanvasLayer { Name = "StudioOverlay", Layer = 160 };
        AddChild(_studioOverlay);
        _clockBar = new Panel { Name = "Clock", MouseFilter = Control.MouseFilterEnum.Ignore };
        _studioOverlay.AddChild(_clockBar);
        _clockBar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        _clockBar.OffsetLeft = 0;
        _clockBar.OffsetRight = 0;
        _clockBar.OffsetTop = -40;
        _clockBar.OffsetBottom = 0;
        _clockBar.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        Label ClockLine(string name, int top, int size)
        {
            var label = DeskLabel(_clockBar, "", size, DeskPaper, 0, top, StudioClockWidth, 18);
            label.Name = name;
            label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
            label.OffsetLeft = -StudioClockWidth - 5;
            label.OffsetRight = -5;
            label.OffsetTop = top;
            label.OffsetBottom = top + 18;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.MouseFilter = Control.MouseFilterEnum.Pass;
            return label;
        }
        _clockTime = ClockLine("StudioClockTime", 1, 14);
        _clockDate = ClockLine("StudioClockDate", 19, 12);

        _speedOpt = new OptionButton { Name = "StudioClockSpeed", AllowReselect = true, ActionMode = BaseButton.ActionModeEnum.Release, Position = new(100, 2), Size = new(62, 27),
            TooltipText = Loc.Tr("career.speed_hint") };
        Theme.StyleOptionButton(_speedOpt);
        foreach (float rate in StudioClockRates) _speedOpt.AddItem($"{rate:0.##}×");
        _speedOpt.ItemSelected += n => ChooseStudioRate((int)n);
        _clockBar.AddChild(_speedOpt);
        var speeds = _speedOpt.GetPopup();
        speeds.VisibilityChanged += () =>
        {
            if (!speeds.Visible) return;
            float top = speeds.IsEmbedded() ? _speedOpt.GetGlobalRect().Position.Y : _speedOpt.GetScreenPosition().Y;
            speeds.Position = new Vector2I(speeds.Position.X, Mathf.RoundToInt(top) - speeds.Size.Y - 3);
        };
        _pauseBtn = DeskButton(_clockBar, "", ToggleStudioClock, 166, 2, 130, 27, DeskSlate, DeskPaper, 12);
        _pauseBtn.Name = "ToggleTime";
        _pauseBtn.AddThemeColorOverride("font_disabled_color", DeskPaper);
        _pauseBtn.AddThemeStyleboxOverride("disabled", DeskButtonSurface(DeskSlate));
        var track = new ColorRect { Position = new(0, 38), Size = new(StudioClockMeterWidth, 2), Color = DeskSlate,
            MouseFilter = Control.MouseFilterEnum.Ignore };
        _clockBar.AddChild(track);
        PinDesk(track, 1, 0, 1, 0);
        track.OffsetLeft = -StudioClockMeterWidth - 10;
        track.OffsetRight = -10;
        _monthMeter = new ColorRect { Size = new(0, 3), Color = DeskMint, MouseFilter = Control.MouseFilterEnum.Ignore };
        track.AddChild(_monthMeter);
    }

    private void ChooseStudioRate(int index)
    {
        SetStudioRate(index);
        _tutorialMgr?.FinishIntroStep(Chapter.Speed);
    }

    private bool TryHandleStudioRateKey(InputEvent input)
    {
        if (input is not InputEventKey key || key.IsCommandOrControlPressed() || key.AltPressed || key.MetaPressed || key.ShiftPressed) return false;
        int speed = key.Keycode switch {
            >= Key.Key1 and <= Key.Key8 => (int)(key.Keycode - Key.Key1) + 1,
            >= Key.Kp1 and <= Key.Kp8 => (int)(key.Keycode - Key.Kp1) + 1,
            _ => 0
        };
        if (speed == 0) return false;
        if (key.Pressed && !key.Echo) ChooseStudioRate(Array.IndexOf(StudioClockRates, (float)speed));
        GetViewport().SetInputAsHandled();
        return true;
    }

    private void ToggleStudioClock() => SetStudioClockPaused(!Paused);

    internal void SetStudioClockPaused(bool paused)
    {
        if (!HasStudioClock || PauseMenuHoldsClock || ImportantEventWaiting || _tutorialOfferOpen || _tutorialOfferPending) return;
        Paused = paused;
        UpdateStudioClockBar();
    }

    private void UpdateStudioClockBar()
    {
        if (_clockBar == null) return;
        _clockBar.Visible = HasStudioClock;
        if (!HasStudioClock) return;
        int minutes = StudioMinuteOfDay;
        _clockTime.Text = $"{minutes / 60:00}:{minutes % 60:00}";
        int day = StudioCalendar.DayIndex(GameMonth, MonthProgress) + 1;
        _clockDate.Text = Loc.CurrentLangCode switch
        {
            "zh" or "zh_TW" or "lzh" or "ja" or "ko" => $"{GameYear:0000}/{MonthInYear:00}/{day:00}",
            "hu" => $"{GameYear:0000}. {MonthInYear:00}. {day:00}.",
            "nl" => $"{day:00}-{MonthInYear:00}-{GameYear:0000}",
            "ru" or "tr" or "de" or "pl" or "uk" or "cs" or "ro" => $"{day:00}.{MonthInYear:00}.{GameYear:0000}",
            "en" or "meow" => $"{MonthInYear:00}/{day:00}/{GameYear:0000}",
            _ => $"{day:00}/{MonthInYear:00}/{GameYear:0000}"
        };
        _clockTime.TooltipText = _clockDate.TooltipText = $"{StudioDate}  {_clockTime.Text}\n{Loc.Tr("tut.window.clock.body")}";
        string hold = PauseMenuHoldsClock ? "menu" : ImportantEventWaiting ? "event" :
            _tutorialOfferOpen || _tutorialOfferPending || _files?.OfficeTutorialPending == true ? "guide" : null;
        _pauseBtn.Disabled = hold != null;
        _pauseBtn.Text = DeskText(hold != null ? "hold_" + hold : Paused ? "clock_run" : "clock_stop");
        _pauseBtn.TooltipText = DeskText(hold != null ? "hold_" + hold + "_hint" : Paused ? "resume" : "pause");
        _monthMeter.Size = new(StudioClockMeterWidth * MonthProgress, 2);
        if (_speedOpt.Selected != _studioRateIndex) _speedOpt.Selected = _studioRateIndex;
    }

    private void BuildHUD()
    {
        EnsureStudioClockBar();
        _desk = new Control { Name = "StudioDesk", MouseFilter = Control.MouseFilterEnum.Ignore };
        _uiLayer.AddChild(_desk);
        _uiLayer.MoveChild(_desk, 0);
        _desk.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var viewport = GetViewport().GetVisibleRect().Size;
        BuildDeskHeader(viewport.X);
        BuildProductionBrief();
        BuildLedger();
        BuildDeskDock(viewport);
        BuildStudioMessages();
        BuildStudioDesktop();
        ShowNextStudioNotice();
        _soundMgr?.PlayGameBgm();
        _lastCash = null;
        _ledgerKey = (-1, 0, 0, 0);
        UpdateHUDTimeSensitive();
        UpdateHUDFull();
        UpdateProductionBrief();
        _liveOpsSys.RestorePendingChoice();
        GetNode<StoryEvents>("StoryEvents").RestoreReleaseDecisions(_devMgr);
        foreach (var team in _teamMgr.Teams) RestoreSprintPlanning(team);
        RefreshStudioInboxBadge();
    }

    // Preserve current offsets while assigning the edge each HUD control should follow.
    private static void PinDesk(Control control, float left, float top, float right, float bottom)
    {
        control.SetAnchor(Side.Right, right);
        control.SetAnchor(Side.Left, left);
        control.SetAnchor(Side.Bottom, bottom);
        control.SetAnchor(Side.Top, top);
    }

    private void BuildDeskHeader(float width)
    {
        var header = DeskPanel(_desk, 0, 0, width, 64, DeskInk, 0);
        PinDesk(header, 0, 0, 1, 0);
        var mark = new Control { Position = new(15, 14), Size = new(36, 36), MouseFilter = Control.MouseFilterEnum.Ignore };
        mark.Draw += () => {
            mark.DrawRect(new Rect2(0, 0, 36, 36), DeskTeal);
            for (int i = 0; i < 3; i++) mark.DrawRect(new Rect2(7 + i * 8, 20 - i * 5, 5, 8 + i * 5), i == 2 ? DeskGold : DeskMint);
        };
        header.AddChild(mark);
        var row = new HBoxContainer();
        header.AddChild(row);
        row.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        row.OffsetLeft = 61;
        row.OffsetRight = -12;
        row.OffsetTop = 3;
        row.OffsetBottom = -3;
        var brand = WorkspaceUi.Stack(0);
        brand.Alignment = BoxContainer.AlignmentMode.Center;
        row.AddChild(brand);
        _studioTitle = DeskLabel(brand, Founder.CompanyName, 16, DeskPaper, 0, 0, 0, 0);
        _studioTitle.MouseFilter = Control.MouseFilterEnum.Pass;
        _dateLabel = DeskLabel(brand, StudioDate, 12, DeskMint, 0, 0, 0, 0);
        string[] keys = { "cash", "ideas", "fans", "staff", "trust", "best" };
        var values = new Label[keys.Length];
        _resourceTiles = new TutorialResourceTile[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            row.AddChild(new VSeparator { MouseFilter = Control.MouseFilterEnum.Ignore });
            var tile = new TutorialResourceTile { Name = $"Resource_{keys[i]}", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                SizeFlagsStretchRatio = i == 0 ? 1.45f : 1 };
            row.AddChild(tile);
            _resourceTiles[i] = tile;
            var caption = DeskLabel(tile, DeskText(keys[i]), 11, DeskMint, 5, 3, 0, 20);
            values[i] = DeskLabel(tile, "—", i == 0 ? 17 : 15, i == 0 ? DeskGold : DeskPaper, 5, 24, 0, 30);
            foreach (var line in new[] { caption, values[i] })
            {
                line.SetAnchor(Side.Right, 1);
                line.OffsetRight = -5;
            }
            tile.CustomMinimumSize = new(10 + DeskTextWidth(caption, caption.Text), 0);
        }
        void FitBrand()
        {
            float preferred = Math.Max(DeskTextWidth(_studioTitle, _studioTitle.Text), DeskTextWidth(_dateLabel, _dateLabel.Text));
            brand.CustomMinimumSize = new(Mathf.Clamp(preferred + 4, 122, Math.Max(122, row.Size.X * .32f)), 0);
        }
        row.Resized += FitBrand;
        _studioTitle.MinimumSizeChanged += FitBrand;
        _dateLabel.MinimumSizeChanged += FitBrand;
        FitBrand();
        _inspirationTile = _resourceTiles[1];
        (_moneyLabel, _inspirationLabel, _fanLabel, _empLabel, _trustLabel, _bestScoreLabel) = (values[0], values[1], values[2], values[3], values[4], values[5]);

    }

    private void BuildProductionBrief()
    {
        var scroll = new ScrollContainer { Name = "ProductionBrief", FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _desk.AddChild(scroll);
        scroll.OffsetLeft = 16;
        scroll.OffsetRight = 366;
        scroll.OffsetTop = 80;
        var column = WorkspaceUi.Stack(0);
        scroll.AddChild(column);
        VBoxContainer Section(Color fill, int paddingY, int gap)
        {
            var section = new PanelContainer();
            var style = Theme.Panel(fill, radius: 6);
            style.ContentMarginLeft = style.ContentMarginRight = 14;
            style.ContentMarginTop = style.ContentMarginBottom = paddingY;
            section.AddThemeStyleboxOverride("panel", style);
            column.AddChild(section);
            var stack = WorkspaceUi.Stack(gap);
            section.AddChild(stack);
            return stack;
        }

        var header = Section(DeskInk, 8, 3);
        var heading = new HBoxContainer();
        header.AddChild(heading);
        var caption = WorkspaceUi.Text(DeskText("brief"), 12, DeskMint);
        caption.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        heading.AddChild(caption);
        _briefStatus = WorkspaceUi.Text("", 11, DeskPaper);
        var chip = DeskButtonSurface(DeskSlate);
        _briefStatus.AddThemeStyleboxOverride("normal", chip);
        _briefStatus.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _briefStatus.HorizontalAlignment = HorizontalAlignment.Center;
        heading.AddChild(_briefStatus);
        _briefTitle = WorkspaceUi.Text("", 22, DeskPaper);
        _briefTitle.MouseFilter = Control.MouseFilterEnum.Pass;
        header.AddChild(_briefTitle);

        var body = Section(DeskPaper, 12, 8);
        var stages = new HBoxContainer();
        stages.AddThemeConstantOverride("separation", 8);
        body.AddChild(stages);
        _stageMarkers = new ColorRect[4];
        for (int i = 0; i < _stageMarkers.Length; i++)
        {
            var stage = WorkspaceUi.Stack(3);
            stages.AddChild(stage);
            _stageMarkers[i] = new ColorRect { CustomMinimumSize = new(0, 4), Color = DeskSlate,
                MouseFilter = Control.MouseFilterEnum.Ignore };
            stage.AddChild(_stageMarkers[i]);
            _stageCaptions[i] = WorkspaceUi.Text(DeskText("stage" + i), 12, DeskMuted);
            _stageCaptions[i].AutowrapMode = TextServer.AutowrapMode.Off;
            stage.AddChild(_stageCaptions[i]);
        }
        _briefNote = WorkspaceUi.Text("", 14, DeskInk);
        body.AddChild(_briefNote);
        _briefProgress = new ProgressBar { ShowPercentage = false, CustomMinimumSize = new(0, 4),
            MouseFilter = Control.MouseFilterEnum.Ignore };
        Theme.ApplyProgressBar(_briefProgress, DeskTeal, new Color("dedfd3"), 2);
        body.AddChild(_briefProgress);
        var actions = WorkspaceUi.Actions();
        body.AddChild(actions);
        _briefButton = DeskButton(actions, "", OpenBriefAction, 0, 0, 0, 32, DeskTeal, Colors.White);
        _briefButton.Name = "ProductionBriefAction";
        _briefSoftware = DeskButton(actions, Loc.Tr("proj.develop_software"), () => { if (CanUseDeskWindows) OpenSoftwareDevelopment(); },
            0, 0, 0, 32, DeskTeal, Colors.White);
        foreach (var button in new[] { _briefButton, _briefSoftware })
        {
            button.ClipText = false;
            button.CustomMinimumSize = new(120, 32);
            button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        }
        if (GlobalSettings.MultiplayerCareerSaves) BuildOfficeRosterButton();
        var roster = _desk.GetNodeOrNull<Button>("OfficePlayers");
        void FitBrief()
        {
            float bottomLimit = _desk.Size.Y - DeskNewsBottomInset - 42;
            if (roster != null) bottomLimit -= 34;
            scroll.OffsetBottom = Math.Min(scroll.OffsetTop + column.GetCombinedMinimumSize().Y, bottomLimit);
            if (roster != null)
            {
                roster.OffsetTop = scroll.OffsetBottom + 6;
                roster.OffsetBottom = roster.OffsetTop + 28;
                roster.OffsetRight = scroll.OffsetRight;
            }
        }
        column.MinimumSizeChanged += FitBrief;
        _desk.Resized += FitBrief;
        FitBrief();
    }

    private void BuildLedger()
    {
        var ledger = new PanelContainer { GrowHorizontal = Control.GrowDirection.Begin };
        var surface = Theme.Panel(DeskPaper, shadowSize: 3);
        surface.ContentMarginLeft = surface.ContentMarginRight = 14;
        surface.ContentMarginTop = surface.ContentMarginBottom = 6;
        ledger.AddThemeStyleboxOverride("panel", surface);
        _desk.AddChild(ledger);
        ledger.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        ledger.OffsetLeft = -236;
        ledger.OffsetRight = -16;
        ledger.OffsetTop = 80;
        ledger.OffsetBottom = 228;
        var stack = WorkspaceUi.Stack(1);
        ledger.AddChild(stack);
        Label Line(Control parent, string text, int size, Color ink)
        {
            var line = WorkspaceUi.Text(text, size, ink);
            line.AutowrapMode = TextServer.AutowrapMode.Off;
            line.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            parent.AddChild(line);
            return line;
        }
        var heading = new HBoxContainer();
        stack.AddChild(heading);
        Line(heading, DeskText("ledger"), 12, DeskTeal);
        _deskLedgerButton = DeskButton(heading, DeskText("finance"), () => { if (CanUseDeskWindows) ShowFinancePanel(); },
            0, 0, 0, 24, new Color("e6ede6"), DeskTeal, 11);
        _deskLedgerButton.Name = "DeskLedger";
        _deskLedgerButton.ClipText = false;
        _ledgerValue = Line(stack, "", 20, DeskInk);
        _ledgerPeriod = Line(stack, "", 11, DeskMuted);
        var plot = new Control { CustomMinimumSize = new(0, 24), SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Stop };
        plot.Draw += () => DrawProfitPlot(plot);
        stack.AddChild(plot);
        _profitPlot = plot;
        var footer = new HBoxContainer();
        stack.AddChild(footer);
        _cycleLabel = Line(footer, "", 11, DeskMuted);
        _deskDebtButton = DeskButton(footer, "", () => { if (CanUseDeskWindows) ShowDebtDesk(); },
            0, 0, 0, 25, DeskMint, DeskTeal, 11);
        _deskDebtButton.ClipText = false;
        _deskDebtButton.Name = "DeskTechDebt";
        _deskDebtButton.TooltipText = Loc.Tr("debt.desk_hint");
    }

    private void DrawProfitPlot(Control plot)
    {
        var log = _devMgr.MonthlyProfitLog;
        var size = plot.Size;
        float mid = size.Y / 2, slot = size.X / 12f;
        int count = Math.Min(12, log.Count), start = log.Count - count;
        long peak = 1;
        for (int i = start; i < log.Count; i++) peak = Math.Max(peak, Math.Abs(log[i].revenue - log[i].expense));
        plot.DrawLine(new(0, mid), new(size.X, mid), new Color("b7c1b6"));
        for (int i = 0; i < 12; i++)
        {
            float x = i * slot + 2;
            if (i < 12 - count) { plot.DrawLine(new(x, mid + 3), new(x, mid - 3), new Color("cfd6ca")); continue; }
            var month = log[start + i - (12 - count)];
            long net = month.revenue - month.expense;
            float height = Mathf.Max(1f, Math.Abs(net) / (float)peak * (mid - 1));
            plot.DrawRect(new Rect2(x, net >= 0 ? mid - height : mid, slot - 4, height), net >= 0 ? DeskTeal : new Color("b15a45"));
        }
    }

    // Reserve the two bottom button rows before placing the ticker and notices.
    private const float DeskToolsRowInset = 101;
    private const float DeskNewsBottomInset = DeskToolsRowInset + 8;

    // Tab IDs also have legacy callers; the dock order is purely visual.
    private const int MoreTab = 11;
    private static string MoreLabel => BusinessText("更多", "More");
    internal static string AiResearchLabel => BusinessText("AI 研发", "AI Research");

    private void BuildDeskDock(Vector2 vp)
    {
        (int tab, string key, string icon)[] entries = {
            (0, "dev", "play"), (1, "projects", "file-text"), (3, "teams", "users"),
            (4, "employees", "user"), (9, "room", "home"), (MoreTab, "more", null), (10, "dlc", "play")
        };
        int count = entries.Length;
        var dock = DeskPanel(_desk, 12, vp.Y - 58, vp.X - 24, 48, DeskInk);
        dock.Name = "Navigation";
        PinDesk(dock, 0, 1, 1, 1);
        var navigation = new Button[count];
        for (int i = 0; i < count; i++)
        {
            var (tab, key, icon) = entries[i];
            var button = DeskButton(dock, tab == MoreTab ? MoreLabel : DeskText("nav_" + key),
                () => { if (CanUseDeskWindows) OnTabClick(tab); }, 0, 6, 0, 36,
                i < 2 ? new Color("d4e6d9") : new Color("eef0e6"), DeskInk, 12);
            navigation[i] = button;
            button.ClipText = false;
            if (icon != null) { button.Icon = ModAssetOverride.Load<Texture2D>($"res://assets/icons/{icon}.svg"); button.AddThemeConstantOverride("icon_max_width", 16); }
            button.TooltipText = tab == MoreTab ? MoreLabel : Loc.Tr("hud." + key);
        }
        void FitNavigation()
        {
            float spare = Math.Max(0, dock.Size.X - 12 - (count - 1) * 4 - navigation.Sum(b => b.GetCombinedMinimumSize().X));
            float x = 6;
            foreach (var button in navigation)
            {
                button.OffsetLeft = Mathf.Round(x);
                x += button.GetCombinedMinimumSize().X + spare / count;
                button.OffsetRight = Mathf.Round(x);
                x += 4;
            }
        }
        dock.Resized += FitNavigation;
        FitNavigation();
        float y = vp.Y - DeskToolsRowInset;
        const float wireHeight = 34;
        var wire = DeskPanel(_desk, 14, vp.Y - DeskNewsBottomInset - wireHeight,
            Math.Max(120, Math.Min(vp.X - 415, 515)), wireHeight, DeskPaper, 5);
        wire.Name = "IndustryNewsTicker";
        _desk.MoveChild(wire, 0);
        wire.MouseFilter = Control.MouseFilterEnum.Ignore;
        _newsTickerButton = DeskButton(wire, "", () => { if (CanUseDeskWindows) ShowNewsHistoryPanel(); },
            0, 0, wire.Size.X, wireHeight, Colors.Transparent, DeskTeal, 11);
        _newsTickerButton.Name = "OpenNewsHistory";
        _newsTickerButton.AccessibilityName = DeskText("wire");
        _newsTickerButton.TooltipText = Loc.Tr("ui.history_log");
        _newsTickerButton.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        const float inset = 4, gap = 8;
        var newsTag = DeskLabel(_newsTickerButton, DeskText("wire"), 11, DeskTeal, inset, inset, 0, wireHeight - 2 * inset);
        newsTag.Name = "NewsBadge";
        newsTag.HorizontalAlignment = HorizontalAlignment.Center;
        newsTag.AddThemeStyleboxOverride("normal", Theme.Panel(new Color("e2e9df"), null, 5));

        float badgeWidth = Math.Max(75, DeskTextWidth(newsTag, newsTag.Text) + 8);
        newsTag.OffsetRight = inset + badgeWidth;
        _newsTickerLabel = DeskLabel(_newsTickerButton, DeskText("no_news"), 12, DeskInk, 0, 0, 0, 0);
        _newsTickerLabel.Name = "NewsHeadline";
        _newsTickerLabel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _newsTickerLabel.OffsetLeft = inset + badgeWidth + gap;
        _newsTickerLabel.OffsetRight = -gap;
        var build = DeskButton(_desk, BusinessText("建造模式", "Build mode"), OpenOfficeBuilder, 14, y + 2, 112, 30, DeskTeal, Colors.White, 13);
        PinDesk(wire, 0, 1, 0, 1);
        PinDesk(build, 0, 1, 0, 1);
        build.Name = "OpenOfficeBuilder";
        _deskTaskGuide = DeskButton(_desk, Loc.Tr("inbox.tasks"), () => { if (CanUseDeskWindows) ShowStudioTasks(); },
            vp.X - 461, y + 2, 91, 30, DeskMint, DeskInk, 12, new TaskGuideButton());
        _deskTaskGuide.Name = "StudioTasks";
        var business = DeskButton(_desk, BusinessText("经营中心", "Business"), () => { if (!IsUIPanelOpen) ShowBusinessHub(); }, 0, y + 2, 96, 30, DeskMint, DeskInk);
        business.Name = "BusinessHub";
        string[] tools = { "cards", "awards", "guide" };
        Action[] actions = { CardUI.ToggleDrawer, () => _uiSysEx.ShowAchievementGallery(), () => _uiSysEx.ShowEncyclopedia() };
        var shortcuts = new Button[] { _deskTaskGuide, business, null, null, null };
        for (int i = 0; i < tools.Length; i++)
        {
            int index = i;
            shortcuts[i + 2] = DeskButton(_desk, DeskText(tools[i]), () => { if (index >= 1 ? CanUseDeskWindows : !IsUIPanelOpen) actions[index](); },
                0, y + 2, 78, 30, DeskPaper, DeskTeal, 12);
        }
        build.ClipText = false;
        float right = -14;
        foreach (var button in shortcuts.Reverse())
        {
            button.ClipText = false;
            float width = Math.Max(button.Size.X, button.GetCombinedMinimumSize().X);
            PinDesk(button, 1, 1, 1, 1);
            button.OffsetLeft = right - width;
            button.OffsetRight = right;
            right -= width + 6;
        }
    }

    private void ShowMorePanel()
    {
        var panel = MakePanel(MoreLabel);
        RegisterLesson(panel, "more", "tut.more");
        panel.Size = panel.Size.Min(new Vector2(420, 320));
        panel.Position = ((GetViewport().GetVisibleRect().Size - panel.Size) / 2).Round();
        var sc = AddScroll(panel);
        sc.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        sc.FollowFocus = true;
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 6);
        sc.AddChild(list);
        void Item(string text, Action open, bool reuseWindow = false)
        {
            var button = Theme.CreateButton(text, () =>
            {
                if (reuseWindow)
                {
                    CloseManagementPanel(panel);
                    open();
                }
                else OpenDeskChild(open, () => OnTabClick(MoreTab));
            });
            list.AddChild(button);
        }
        if (GlobalSettings.MultiplayerCareerSaves) Item(Loc.Tr("multiplayer.office_players"), ShowOfficePlayers);
        Item(Loc.Tr("legacy.title"), ShowTalentTree);
        Item(DeskText("nav_contracts"), ShowContractsPanel);
        Item(AiResearchLabel, ShowAiResearchDesk);
        Item(DeskText("nav_server"), ShowServerPanel);
        Item(DeskText("nav_company"), ShowCompanyPanel);
        if (IsCorporateSession)
            Item(BusinessText("集团管理", "Group management"), () => CallCorporateDlc("open_desk"));
        if (FoundryAvailable || DlcManager.IsDlcEnabled(FoundrySlot))
            Item(BusinessText("造机时代", "Console Foundry"), OpenFoundryFromMore);
        if (FranchiseAvailable) Item(Loc.Tr("franchise.title"), () => OpenFranchiseDesk(), reuseWindow: true);
        RenderExtensionPanels("more", list);
        Item(Loc.Tr("social.title"), () => ShowStudioSocial());
        Item(DeskText("nav_attack"), () => ShowAttackPanel());
        Item(BusinessText("唱片店", "Record shop"), ShowRecordShop);
        Item(Loc.Tr("ending.routes"), ShowEndingAlbum);
        foreach (var button in list.GetChildren().OfType<Button>())
        {
            button.AddThemeFontSizeOverride("font_size", 13);
            button.CustomMinimumSize = new(button.CustomMinimumSize.X, 0);
            BusinessButtonColors(button, new Color("dee8e0"), DeskInk);
        }
    }

    internal void OpenDevMenuResearch()
    {
        OpenDeskChild(ShowAiResearchDesk, () => {
            _openPopup = new DevMenu(this);
            _openPopup.Show();
        });
    }

    private const string DeskReturnAction = "desk_return_action";

    private void OpenDeskChild(Action open, Action back)
    {
        CloseAll(keepMinimized: true);
        open();
        if (_openPanels.TryPeek(out var panel)) panel.SetMeta(DeskReturnAction, Callable.From(back));
    }

    private void UpdateHUDTimeSensitive()
    {
        UpdateStudioClockBar();
        _refreshBusinessHeader?.Invoke();
        if (_desk == null) return;
        RefreshStudioInboxBadge();
        string cash = $"¥{_res.Money:N0}";
        if (cash != _lastCash) { _moneyLabel.Text = cash; _lastCash = cash; }

    }

    private void UpdateHUDFull()
    {
        if (_desk == null) return;
        _studioTitle.Text = _studioTitle.TooltipText = Founder.CompanyName;
        _dateLabel.Text = StudioDate;
        _inspirationLabel.Text = $"{_res.Inspiration:F0} / {_res.MaxInspiration:F0}";
        _fanLabel.Text = $"{_fanMgr.TotalFans:N0}";
        _empLabel.Text = $"{_empMgr.Employees.Count} / {_roomMgr.TotalCapacity}";
        _trustLabel.Text = $"{_devMgr.PlayerTrust:F0}";
        _bestScoreLabel.Text = _devMgr.CompletedProjects.Count == 0 ? "—" : $"{_devMgr.CompletedProjects.Max(p => p.FinalScore):F0}";
        _resourceTiles[0].Explanation = Loc.TrF("tut.tooltip.cash", $"{_res.Money:N0}");
        _resourceTiles[1].Explanation = Loc.TrF("tut.tooltip.ideas", _res.Inspiration, _res.MaxInspiration);
        _resourceTiles[2].Explanation = Loc.TrF("tut.tooltip.fans", _fanMgr.TotalFans, _fanMgr.DiehardFans);
        _resourceTiles[3].Explanation = Loc.TrF("tut.tooltip.staff", _empMgr.Employees.Count, _roomMgr.TotalCapacity);
        _resourceTiles[4].Explanation = Loc.TrF("tut.tooltip.trust", _devMgr.PlayerTrust);
        _resourceTiles[5].Explanation = Loc.TrF("tut.tooltip.best", _bestScoreLabel.Text);
        _tutorialMgr.RecheckCondition();
        _deskTaskGuide.TooltipText = Loc.Tr(_tutorialMgr.Active ? "tut.active_tip" : "tut.reference_tip");
        _deskDebtButton.Text = Loc.TrF("desk.debt", _debtMgr.ComputeTotalDebt());
        _cycleLabel.Text = DeskText("cycle_" + _longTermSys.CurrentPhase.ToString().ToLowerInvariant());
        var log = _devMgr.MonthlyProfitLog;
        var last = log.LastOrDefault();
        var key = (log.Count, last.month, last.revenue, last.expense);
        if (key != _ledgerKey)
        {
            _ledgerKey = key;
            long net = last.revenue - last.expense;
            _ledgerValue.Text = log.Count == 0 ? "—" : $"{(net < 0 ? "−" : "+")}¥{Math.Abs(net):N0}";
            _ledgerPeriod.Text = DeskText(log.Count == 0 ? "no_ledger" : "ledger_period");
            _profitPlot.TooltipText = string.Join("\n", log.TakeLast(12).Select(m => Loc.TrF("fin.hover_fmt", m.month, FormatMoney(m.revenue), FormatMoney(m.expense), FormatMoney(m.revenue - m.expense))));
            _profitPlot.QueueRedraw();
        }
    }

    private static int PhaseOrder(GameProject p) => p.StagePlan is { PlannerId: 0 } ? -2 : GameDevManager.NeedsPlaytestReview(p) ? -1 : p.Phase switch {
        DevPhase.ReadyToRelease or DevPhase.Polishing or DevPhase.Testing => 0,
        DevPhase.Planning => 1, _ => 2 };

    private void UpdateProductionBrief()
    {
        if (_desk == null) return;
        bool followingGame = _tutorialMgr.Active && _tutorialMgr.Current is Chapter.Plan or Chapter.Team or Chapter.Develop or Chapter.Release;
        _focusProject = followingGame ? FindTutorialProject() :
            _devMgr.Projects.Where(p => !p.IsReleased && p.Phase != DevPhase.Released).MinBy(PhaseOrder);
        _briefBusinessAction = null;
        var p = _focusProject;
        bool showingBusiness = p == null && !followingGame && UpdateBusinessBrief();
        _briefSoftware.Visible = !showingBusiness;
        var last = _devMgr.CompletedProjects.LastOrDefault();
        string releaseNote = !showingBusiness && p == null && last != null
            ? Loc.TrF("desk.last_release", GameTitles.DisplayName(last), last.FinalScore, last.Sales) : null;
        _briefNote.TooltipText = releaseNote ?? "";
        _briefNote.MouseFilter = releaseNote == null ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Pass;
        if (showingBusiness) return;
        for (int i = 0; i < _stageCaptions.Length; i++) _stageCaptions[i].Text = DeskText("stage" + i);
        int stage = p == null ? 0 : p.Phase switch { DevPhase.Planning => 1, DevPhase.Developing => 2, _ => 3 };
        _briefTitle.Text = p == null ? DeskText(last == null ? "first_title" : "next_title") : GameTitles.DisplayName(p);
        _briefStatus.Text = p?.Phase.Name() ?? DeskText("available");
        _briefTitle.TooltipText = _briefTitle.Text;
        _briefTitle.MouseFilter = Control.MouseFilterEnum.Pass;
        for (int i = 0; i < _stageMarkers.Length; i++) _stageMarkers[i].Color = i == stage ? DeskTeal : i < stage ? new Color("9dc8ab") : new Color("dedfd3");
        _briefNote.Text = p?.Phase switch {
            null => releaseNote ?? DeskText("first_note"),
            DevPhase.Planning => DeskText("assign_note"),
            DevPhase.Developing => Loc.TrF("desk.progress", p.DevProgress * 100, p.BugCount, p.BaseQualityScore),
            DevPhase.Marketing => Loc.TrF("desk.marketing", p.MarketingSprintSpent, p.MarketingSprintMonths, p.MarketingHype),
            _ => Loc.TrF("desk.release_note", p.BugCount, p.BaseQualityScore) };
        bool reviewDue = GameDevManager.NeedsPlaytestReview(p);
        if (reviewDue) _briefNote.Text = DeskText("review_note");
        _briefProgress.Visible = p != null && p.Phase == DevPhase.Developing;
        _briefProgress.Value = p?.DevProgress * 100f ?? 0;
        if (p?.StagePlan != null)
        {
            _briefStatus.Text = p.StagePlan.Title;
            _briefNote.Text = Loc.Tr(p.StagePlan.PlannerId == 0 ? "stage_plan.choose" : "stage_plan.running");
            _briefButton.Text = Loc.Tr("stage_plan.open");
            return;
        }
        _briefButton.Text = DeskText(reviewDue ? "review" : p == null ? "create" : p.Phase == DevPhase.Planning ? "assign" : stage == 3 && p.Phase != DevPhase.Marketing ? "release" : "inspect");
    }

    private bool UpdateBusinessBrief()
    {
        var app = _software.Current;
        var voice = _voice.Releases.LastOrDefault(v => v.Published == 0);
        if (app == null && voice == null)
        {
            if (_side.Shelf.Count == 0 && _side.Jobs.Count == 0) return false;
            var ready = _side.Shelf.FirstOrDefault();
            var order = _side.Jobs.FirstOrDefault(j => !j.Paused) ?? _side.Jobs.FirstOrDefault();
            _briefTitle.Text = _briefTitle.TooltipText = ready?.Name ?? order.Name;
            _briefStatus.Text = BusinessText("团队软件", "Team project");
            int orderStage = ready != null ? 3 : Math.Clamp((int)(order.Done * 3 / order.Target), 0, 2);
            var steps = Loc.CurrentLang == 0 ? new[] { "排期", "制作", "交付", "货架" } : Loc.Russian ? new[] { "План", "Работа", "Сдача", "Каталог" } : new[] { Loc.Inline("Plan"), Loc.Inline("Build"), Loc.Inline("Deliver"), Loc.Inline("Shelf") };
            for (int i = 0; i < steps.Length; i++) {
                _stageCaptions[i].Text = steps[i];
                _stageMarkers[i].Color = i == orderStage ? DeskTeal : i < orderStage ? new Color("9dc8ab") : new Color("dedfd3");
            }
            _briefNote.Text = ready != null ? BusinessText($"{_side.Shelf.Count} 个产品已交付，可安排发行。", Loc.InlineFormat($"Ready to release: {_side.Shelf.Count} product(s) on the shelf."))
                : order.Paused ? BusinessText("工单已暂停，可在团队页面调整分工。", "Order paused. Review its team allocations.")
                : BusinessText($"团队工单进度 {order.Done / order.Target:P0}", Loc.InlineFormat($"Team work order {order.Done / order.Target:P0} complete"));
            _briefProgress.Visible = ready == null;
            _briefProgress.Value = ready != null ? 100 : order.Done * 100 / order.Target;
            _briefButton.Text = ready != null ? BusinessText("查看待发行软件", "Open release shelf") : BusinessText("查看团队工单", "Open team order");
            _briefBusinessAction = ready != null ? ShowSideSoftwareDesk : () => ShowSideJob(order);
            return true;
        }
        bool software = app != null;
        int stage = software ? (app.Progress >= 100 ? 3 : app.Stage) : voice.Stage;
        double progress = software ? app.Progress : voice.Work * 100.0 / voice.Required;
        string[] names = software ? (Loc.CurrentLang == 0 ? new[] { "需求", "开发", "测试", "发行" } : Loc.Russian ? new[] { "План", "Разработка", "Тесты", "Релиз" } : new[] { Loc.Inline("Design"), Loc.Inline("Build"), Loc.Inline("QA"), Loc.Inline("Release") })
            : (Loc.CurrentLang == 0 ? new[] { "录制", "调校", "试唱", "发行" } : Loc.Russian ? new[] { "Запись", "Настройка", "Проба", "Релиз" } : new[] { Loc.Inline("Record"), Loc.Inline("Tune"), Loc.Inline("Test"), Loc.Inline("Release") });
        for (int i = 0; i < names.Length; i++)
        {
            _stageCaptions[i].Text = names[i];
            _stageMarkers[i].Color = i == stage ? DeskTeal : i < stage ? new Color("9dc8ab") : new Color("dedfd3");
        }
        _briefTitle.Text = _briefTitle.TooltipText = software ? app.Name : voice.Name;
        _briefStatus.Text = software ? BusinessText("软件开发", "Software") : BusinessText("声库制作", "Voice bank");
        _briefNote.Text = software && app.LaunchDay > 0 ? BusinessText($"已排期，第 {app.LaunchDay} 天上线。", Loc.InlineFormat($"Scheduled for launch on day {app.LaunchDay}.")) :
            stage == 3 ? BusinessText("已完成，可安排发行。", "Production complete. Arrange the release.") :
            BusinessText($"{names[stage]}中 · 总进度 {progress:F0}%", Loc.InlineFormat($"{names[stage]} · {progress:F0}% complete"));
        _briefProgress.Visible = stage < 3;
        _briefProgress.Value = progress;
        _briefButton.Text = software ? BusinessText("查看软件项目", "Open software project") : BusinessText("查看声库项目", "Open voice bank");
        _briefBusinessAction = software ? () => ShowSoftwareProduction(app) : ShowVoiceDesk;
        return true;
    }

    private void ChangeDeskLanguage(int index)
    {
        if (_desk == null || index == Loc.PreferenceIndex) return;
        int previous = Loc.CurrentLang;
        Loc.SelectPreference(index);
        GlobalSettings.Save();
        if (previous == Loc.CurrentLang) return;
        _achMgr.InitAchievements();
        CardUI.ResetDrawer();
        CloseSaveLoad();
        ClosePauseMenu();
        CloseAll();
        _uiLayer.RemoveChild(_desk);
        _desk.QueueFree();
        BuildHUD();
        TogglePauseMenu();
        ShowSettingsPanel();
    }

    private void OpenDeskProjectWizard()
    {
        _openDevPopup?.Close();
        _openDevPopup = new GameDevPopup(this);
        _openDevPopup.Show();
        _openDevPopup.RenderStep0_SelectProject();
    }

    private void OpenBriefAction()
    {
        if (!CanUseDeskWindows) return;
        if (_tutorialMgr.Active && _tutorialMgr.Current is Chapter.Plan or Chapter.Team or Chapter.Develop or Chapter.Release)
        {
            PerformTutorialAction(_tutorialMgr.Current);
            return;
        }
        UpdateProductionBrief();
        if (_briefBusinessAction != null) { _briefBusinessAction(); return; }
        if (_focusProject == null) { OpenDeskProjectWizard(); return; }
        _openDevPopup?.Close();
        _openDevPopup = new GameDevPopup(this);
        if (_focusProject.Phase == DevPhase.Planning) _openDevPopup.ShowAssignTeam(_focusProject);
        else _openDevPopup.ShowProjectStatus(_focusProject);
    }
}
