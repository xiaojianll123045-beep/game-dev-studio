using Godot;
using System;
using System.Linq;
using Chapter = TutorialManager.Chapter;

/// <summary>The studio desk lives below modal windows and reads the same projects the simulation advances.</summary>
public partial class GameManager
{
    private static Color DeskInk => UiTheme.Color("ink");
    private static Color DeskSlate => UiTheme.Color("dark_hover");
    private static Color DeskPaper => UiTheme.Color("paper");
    private static Color DeskMuted => UiTheme.Color("muted");
    private static Color DeskTeal => UiTheme.Color("accent");
    private static Color DeskMint => UiTheme.Color("well");
    private static Color DeskGold => UiTheme.Color("warning_bg");
    // The command shelf and operating board share text, without backing UI nodes.
    private struct BriefCaption { public string Text; }
    private BriefCaption _briefTitle, _briefNote, _briefButton;
    private Action _briefBusinessAction;
    private GameProject _focusProject;
    private (Action Refresh, int Month, int Day, bool Paused, int Language, float Money, string Exact,
        float Income, float Expense, bool Closed, double PackRevenue)? _deskBusinessHeaderState;

    private bool CanUseDeskWindows => !IsAnyModalOpen && !IsExpandedSheet(_pausePanel) && !IsExpandedSheet(_saveLoadPanel);

    private static string DeskText(string key) => Loc.Tr("desk." + key);
    private static Label DeskLabel(Control host, string text, int size, Color color, float x, float y, float w, float h)
    {
        var label = new Label();
        label.Text = text;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.MouseFilter = Control.MouseFilterEnum.Ignore;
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

    private const float StudioClockWidth = 100f;
    private const float StudioClockMeterWidth = StudioClockWidth - 12f;
    private Panel _clockBar;
    private Label _clockDate, _clockTime;
    private ColorRect _monthMeter;
    private Button _nextMonthBtn;

    private (bool Industry, int Year, int Month, int Day, int Language)? _clockDateState;
    private (bool Industry, int Minute, bool Jumping, float Progress, int Language)? _clockTimeState;
    private (bool Industry, bool Paused, string Hold, int Language)? _clockPauseState;
    private float? _clockMeterProgress;

    private void BuildStudioClockBar()
    {
        _clockDateState = null;
        _clockTimeState = null;
        _clockPauseState = null;
        _clockMeterProgress = null;
        _clockBar = new Panel { Name = "Clock", MouseFilter = Control.MouseFilterEnum.Ignore };
        _desktopBar.AddChild(_clockBar);
        _clockBar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _clockBar.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        Label ClockLine(string name, int top, int size)
        {
            var label = DeskLabel(_clockBar, "", size, WorkspaceUi.Ink, 0, top, StudioClockWidth, 18);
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
        _clockTime = ClockLine("StudioClockTime", 0, 14);
        _clockDate = ClockLine("StudioClockDate", 25, 12);

        _speedOpt = new OptionButton { Name = "StudioClockSpeed", AllowReselect = true, ActionMode = BaseButton.ActionModeEnum.Release, Position = new(100, 2), Size = new(62, 27),
            TooltipText = Loc.Tr("career.speed_hint") };
        Theme.StyleOptionButton(_speedOpt);
        if (HasIndustryCampaign) {
            for (int speed = 1; speed <= 3; speed++) _speedOpt.AddItem($"{speed}×");
            _nextMonthBtn = DeskButton(_clockBar, Loc.UiText("进入下月", "Next month"), () => AdvanceIndustryOneMonth(), 0, 4, 120, 32,
                DeskTeal, Colors.White, 13);
            _nextMonthBtn.Name = "NextMonth";
            _nextMonthBtn.TooltipText = Loc.UiText("进入下月（N / Enter）", "Advance one month (N / Enter)");
            BuildIndustryMonthCloseIndicator();
        } else foreach (float rate in StudioClockRates) _speedOpt.AddItem($"{rate:0.##}×");
        InstallIndustryClock();
        _speedOpt.ItemSelected += n => ChooseStudioRate((int)n);
        _clockBar.AddChild(_speedOpt);
        if (!HasIndustryCampaign)
        {
            var speeds = _speedOpt.GetPopup();
            speeds.VisibilityChanged += () =>
            {
                if (!speeds.Visible) return;
                float top = speeds.IsEmbedded() ? _speedOpt.GetGlobalRect().Position.Y : _speedOpt.GetScreenPosition().Y;
                speeds.Position = new Vector2I(speeds.Position.X, Mathf.RoundToInt(top) - speeds.Size.Y - 3);
            };
        }
        _pauseBtn = DeskButton(_clockBar, "", ToggleStudioClock, 166, 2, 130, 27, new Color("365c49"), Colors.White, 12);
        _pauseBtn.Name = "ToggleTime";
        _pauseBtn.AddThemeColorOverride("font_disabled_color", new Color("6c685e"));
        _pauseBtn.AddThemeStyleboxOverride("disabled", DeskButtonSurface(new Color("e4e0d7")));
        var track = new ColorRect { Position = new(0, 45), Size = new(StudioClockMeterWidth, 3), Color = DeskSlate,
            MouseFilter = Control.MouseFilterEnum.Ignore };
        _clockBar.AddChild(track);
        track.SetAnchorsPreset(Control.LayoutPreset.TopRight, keepOffsets: true);
        track.OffsetLeft = -StudioClockMeterWidth - 10;
        track.OffsetRight = -10;
        _monthMeter = new ColorRect { Size = new(0, 3), Color = DeskMint, MouseFilter = Control.MouseFilterEnum.Ignore };
        track.AddChild(_monthMeter);
    }

    private void ChooseStudioRate(int index)
    {
        if (HasIndustryCampaign) {
            if (index >= 3)
            {
                SelectIndustryClockCommand(index);
                return;
            }
            SetStudioMultiplier(index + 1);
            _tutorialMgr?.FinishIntroStep(Chapter.Speed);
            return;
        }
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
        if (speed == 0 || HasIndustryCampaign && speed > 3) return false;
        if (key.Pressed && !key.Echo) {
            SetStudioMultiplier(speed);
            _tutorialMgr?.FinishIntroStep(Chapter.Speed);
        }
        GetViewport().SetInputAsHandled();
        return true;
    }

    private void ToggleStudioClock()
    {
        bool wasRunning = !Paused;
        SetStudioClockPaused(wasRunning);
        if (wasRunning && Paused) _tutorialMgr?.FinishIntroStep(Chapter.Pause);
    }

    internal void SetStudioClockPaused(bool paused)
    {
        if (!HasStudioClock || (HasIndustryCampaign ? IndustryClockHeld : StudioClockHeld)) return;
        if (HasIndustryCampaign)
        {
            if (paused) PauseIndustryClock(keepMonthFraction: true);
            else Paused = false;
        }
        else Paused = paused;
        UpdateStudioClockBar();
    }

    private ColorRect _monthCloseOverlay, _monthCloseMarker;
    private Label _monthCloseLabel, _monthCloseFirstMonthHint;
    private Control _monthCloseCompanyText;
    private string _monthCloseStageText, _monthCloseDetailText;
    private ulong _monthCloseLastDraw, _monthCloseLastMarkerMove;
#if DEBUG
    internal System.Action<string> MonthDetailProbe { get; set; }
#endif
    private int _monthCloseFrame;

    private void BuildIndustryMonthCloseIndicator()
    {
        if (IndustryHeadless || DisplayServer.GetName() == "headless" || Alive(_monthCloseOverlay)) return;
        var layer = new CanvasLayer { Name = "MonthCloseBusyLayer", Layer = 210 };
        AddChild(layer);
        _monthCloseOverlay = new ColorRect { Name = "MonthCloseBusyOverlay", Color = new Color(0.04f, 0.10f, 0.12f, 0.48f), MouseFilter = Control.MouseFilterEnum.Ignore, Modulate = Colors.Transparent };
        layer.AddChild(_monthCloseOverlay);
        _monthCloseOverlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var card = new Panel { Name = "MonthCloseBusyCard", MouseFilter = Control.MouseFilterEnum.Ignore };
        _monthCloseOverlay.AddChild(card);
        card.SetAnchorsPreset(Control.LayoutPreset.Center, keepOffsets: true);
        // Keep the card stable while the localized detail and company name change.
        const int width = 520, height = 108;
        card.OffsetLeft = -width / 2;
        card.OffsetRight = width / 2;
        card.OffsetTop = -height / 2;
        card.OffsetBottom = height / 2;
        card.AddThemeStyleboxOverride("panel", DeskButtonSurface(new Color("233f3e")));
        _monthCloseLabel = DeskLabel(card, StoreClockText.Current.Close, 16, Colors.White, 20, 9, width - 40, height - 40);
        _monthCloseLabel.Name = "MonthCloseBusyLabel";
        _monthCloseLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _monthCloseCompanyText = new Control { Name = "MonthCloseBusyCompanyProgress", Position = _monthCloseLabel.Position, Size = _monthCloseLabel.Size,
            MouseFilter = Control.MouseFilterEnum.Ignore };
        card.AddChild(_monthCloseCompanyText);
        var track = new ColorRect { Name = "MonthCloseBusyTrack", Position = new Vector2((width - 160) / 2, height - 21), Size = new Vector2(160, 4), Color = DeskSlate, MouseFilter = Control.MouseFilterEnum.Ignore };
        card.AddChild(track);
        _monthCloseMarker = new ColorRect { Name = "MonthCloseBusyMarker", Size = new Vector2(32, 4), Color = DeskMint, MouseFilter = Control.MouseFilterEnum.Ignore };
        track.AddChild(_monthCloseMarker);

        _monthCloseFirstMonthHint = DeskLabel(card,
            StoreClockText.Current.First, 13, Colors.White, 0, height + 6, width, 22);
        _monthCloseFirstMonthHint.Name = "MonthCloseFirstMonthHint";
        _monthCloseFirstMonthHint.HorizontalAlignment = HorizontalAlignment.Center;
        _monthCloseFirstMonthHint.Modulate = Colors.Transparent;
    }

    private void ShowIndustryMonthCloseIndicator()
    {
        if (!Alive(_monthCloseOverlay)) return;
        _monthCloseFrame = 0;
        _monthCloseMarker.Position = Vector2.Zero;
        // Capture the opening month before the synchronous close advances the clock.
        _monthCloseFirstMonthHint.Modulate = GameMonth == 0 ? Colors.White : Colors.Transparent;
        _monthCloseOverlay.Modulate = Colors.White;
        _monthCloseOverlay.MouseFilter = Control.MouseFilterEnum.Stop;
        if (Alive(_nextMonthBtn)) _nextMonthBtn.Disabled = true;
        StudioMonthPhaseCompleted += DrawIndustryMonthCloseFrame;
        RenderingServer.ForceDraw(true);
        _monthCloseLastMarkerMove = _monthCloseLastDraw = Time.GetTicksMsec();
    }

    internal bool MonthDetailDue(int current, int total)
    {
        bool endpoint = current == 1 || current == total;
#if DEBUG
        if (MonthDetailProbe != null && !_presentingIndustryMonthClose) return true;
#endif
        return _presentingIndustryMonthClose && Alive(_monthCloseCompanyText) &&
            (endpoint || Time.GetTicksMsec() - _monthCloseLastDraw >= 80);
    }

    internal void DrawIndustryMonthCompanyProgress(int company, int total)
    {
        if (MonthDetailDue(company, total)) DrawMonthDetail("ui.company_progress", company, total);
    }

    internal void DrawMonthDetail(string key, params object[] args)
    {
#if DEBUG
        MonthDetailProbe?.Invoke(key);
#endif
        if (!_presentingIndustryMonthClose || !Alive(_monthCloseCompanyText)) return;
        string text = Loc.TrF(key, args);
        if (args.Length == 0) _monthCloseStageText = text;
        PaintMonthDetail(text);
    }

    private void PaintMonthDetail(string text)
    {
        _monthCloseDetailText = text;
        var font = _monthCloseLabel.GetThemeFont("font");
        int size = _monthCloseLabel.GetThemeFontSize("font_size");
        var area = _monthCloseCompanyText.Size;
        const TextServer.LineBreakFlag wrap = TextServer.LineBreakFlag.Mandatory |
            TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.Adaptive;
        float height;
        while ((height = font.GetMultilineStringSize(text, HorizontalAlignment.Center, area.X, size, brkFlags: wrap).Y) > area.Y && size > 12)
            size--;

        // Synchronous month steps cannot wait for a deferred Label redraw.
        var item = _monthCloseCompanyText.GetCanvasItem();
        RenderingServer.CanvasItemClear(item);
        // Keep even unusually long modded names inside the text area.
        float scale = height > area.Y ? area.Y / height : 1f;
        _monthCloseCompanyText.PivotOffset = area / 2;
        _monthCloseCompanyText.Scale = Vector2.One * scale;
        float baseline = (area.Y - height) / 2 + font.GetAscent(size);
        font.DrawMultilineString(item, new Vector2(0, baseline), text, HorizontalAlignment.Center,
            area.X, size, -1, Colors.White, wrap);
        _monthCloseLabel.Modulate = Colors.Transparent;
        DrawIndustryMonthCloseFrameNow();
    }

    internal void ResetIndustryMonthCompanyProgress()
    {
        if (!_presentingIndustryMonthClose || !Alive(_monthCloseCompanyText) || _monthCloseDetailText == _monthCloseStageText) return;
        if (_monthCloseStageText != null) PaintMonthDetail(_monthCloseStageText);
        else
        {
            ClearMonthDetail();
            DrawIndustryMonthCloseFrameNow();
        }
    }

    private void ClearMonthDetail()
    {
        _monthCloseDetailText = _monthCloseStageText = null;
        RenderingServer.CanvasItemClear(_monthCloseCompanyText.GetCanvasItem());
        _monthCloseLabel.Modulate = Colors.White;
    }

    private void DrawIndustryMonthCloseFrame(MonthClosePhase phase)
    {
        if (Alive(_monthCloseMarker) && Time.GetTicksMsec() - _monthCloseLastDraw >= 80)
            DrawIndustryMonthCloseFrameNow();
    }

    private void DrawIndustryMonthCloseFrameNow()
    {
        if (Time.GetTicksMsec() - _monthCloseLastMarkerMove >= 80)
        {
            int offset = ++_monthCloseFrame % 16;
            _monthCloseMarker.Position = new Vector2(16 * Math.Min(offset, 16 - offset), 0);
            _monthCloseLastMarkerMove = Time.GetTicksMsec();
        }
        RenderingServer.ForceDraw(true);
        _monthCloseLastDraw = Time.GetTicksMsec();
    }

    private void HideIndustryMonthCloseIndicator()
    {
        StudioMonthPhaseCompleted -= DrawIndustryMonthCloseFrame;
        if (Alive(_monthCloseOverlay))
        {
            ClearMonthDetail();
            _monthCloseOverlay.MouseFilter = Control.MouseFilterEnum.Ignore;
            _monthCloseOverlay.Modulate = Colors.Transparent;
            _monthCloseFirstMonthHint.Modulate = Colors.Transparent;
        }
        if (Alive(_nextMonthBtn)) _nextMonthBtn.Disabled = IndustryClockHeld;
    }

    private void UpdateStudioClockBar()
    {
        if (!Alive(_clockBar)) return;
        bool visible = HasStudioClock;
        if (_clockBar.Visible != visible) _clockBar.Visible = visible;
        if (!visible) return;

        bool industry = HasIndustryCampaign;
        if (industry) PrepareNextMonthPrefetch();
        int year = CalendarYearAt(GameMonth), month = MonthInYear;
        int day = industry ? 0 : DayOfMonth;
        int language = Loc.CurrentLang;
        int minutes = industry ? 0 : StudioMinuteOfDay;
        float progress = industry ? StudioMonthFraction : Math.Clamp(MonthProgress, 0, 1);
        bool jumping = industry && _industryClock.Jumping;
        float jumpProgress = jumping ? _industryClock.Progress(GameMonth) : 0f;
        var dateState = (industry, year, month, day, language);
        var timeState = (industry, minutes, jumping, jumping ? jumpProgress : industry ? progress : 0f, language);
        bool dateChanged = _clockDateState != dateState;
        bool timeChanged = _clockTimeState != timeState || (industry && dateChanged);
        if (dateChanged)
        {
            _clockDateState = dateState;
            _clockDate.Text = industry ? $"{year:0000}/{month:00}" : Loc.CurrentLangCode switch
            {
                "zh" or "zh_TW" or "lzh" or "meow_zh" or "meow_ja" or "ja" or "ko" => $"{year:0000}/{month:00}/{day:00}",
                "hu" => $"{year:0000}. {month:00}. {day:00}.",
                "nl" => $"{day:00}-{month:00}-{year:0000}",
                "ru" or "tr" or "de" or "pl" or "uk" or "cs" or "ro" => $"{day:00}.{month:00}.{year:0000}",
                "en" or "meow" => $"{month:00}/{day:00}/{year:0000}",
                _ => $"{day:00}/{month:00}/{year:0000}"
            };
        }
        if (timeChanged)
        {
            _clockTimeState = timeState;
            _clockTime.Text = industry ? (jumping ? $"{jumpProgress:P0}" : StoreClockText.Date(year, month)) : $"{minutes / 60:00}:{minutes % 60:00}";
        }
        if (industry ? dateChanged : dateChanged || timeChanged)
        {
            string hint = industry ? Loc.UiText("每次推进结算一个月", "Each advance settles one month") :
                $"{StudioDate}  {_clockTime.Text}\n{Loc.Tr("tut.window.clock.body")}";
            if (_clockTime.TooltipText != hint) _clockTime.TooltipText = hint;
            if (_clockDate.TooltipText != hint) _clockDate.TooltipText = hint;
        }

        string hold = industry ? null : PauseMenuHoldsClock ? "menu" : ImportantEventWaiting ? "event" : null;
        bool paused = Paused;
        var pauseState = (industry, paused, hold, language);
        if (_clockPauseState != pauseState)
        {
            _clockPauseState = pauseState;
            _pauseBtn.Text = industry ? (paused ? Loc.UiText("继续", "Continue") : Loc.UiText("暂停", "Pause")) :
                DeskText(hold != null ? "hold_" + hold : paused ? "clock_run" : "clock_stop");
            string hintKey = hold != null ? "hold_" + hold + "_hint" : paused ? "resume" : "pause";
            _pauseBtn.TooltipText = DeskText(hintKey) + (industry ? " (Space)" : "");
        }
        if (_clockMeterProgress != progress)
        {
            _clockMeterProgress = progress;
            _monthMeter.Size = new(StudioClockMeterWidth * Math.Clamp(progress, 0, 1), 3);
        }
        if (industry)
        {
            bool blocked = IndustryClockHeld;
            bool nextDisabled = blocked || _presentingIndustryMonthClose;
            if (_nextMonthBtn.Disabled != nextDisabled) _nextMonthBtn.Disabled = nextDisabled;
            if (_pauseBtn.Disabled != blocked) _pauseBtn.Disabled = blocked;
            if (_speedOpt.Selected != _industryClock.Speed - 1) _speedOpt.Select(_industryClock.Speed - 1);
            // Calendar jumps remain available while reading the guide.
            return;
        }
        if (_pauseBtn.Disabled != StudioClockHeld) _pauseBtn.Disabled = StudioClockHeld;
        if (_speedOpt.Selected != _studioRateIndex) _speedOpt.Selected = _studioRateIndex;
    }

    private void BuildHUD()
    {
        if (IndustryHeadless) InitializeDesktopFiles();
        else BuildDeskPresentation();
        _liveOpsSys.RestorePendingChoice();
        GetNode<StoryEvents>("StoryEvents").RestoreReleaseDecisions(_devMgr);
        RefreshStudioInboxBadge();
    }

    private void BuildDeskPresentation()
    {
        BuildStudioDesktop();
        BuildStudioMessages();
        ShowNextStudioNotice();
        _soundMgr?.PlayGameBgm();
        _deskBusinessHeaderState = null;
        UpdateHUDTimeSensitive();
        UpdateHUDFull();
        UpdateProductionBrief();
    }

    private const float DeskToolsRowInset = 101;
    private const float DeskNewsBottomInset = DeskToolsRowInset + 8;

    // Tab IDs also have legacy callers; the dock order is purely visual.
    private const int MoreTab = 11;
    private static string MoreLabel => BusinessText("更多", "More");

    private void OpenNewsHistory()
    {
        if (!CanUseDeskWindows) return;
        if (Alive(_newsHistoryPanel))
        {
            RaiseManagementPanel(_newsHistoryPanel);
            return;
        }

        _newsPage = 0;
        ShowNewsHistoryPanel();
    }

    private void ShowMorePanel()
    {
        var panel = MakePanel(MoreLabel);
        panel.Name = "DeskMorePanel";
        RegisterLesson(panel, "more", "tut.more");
        panel.Size = panel.Size.Min(new Vector2(420, 320));
        panel.Position = ((GetViewport().GetVisibleRect().Size - panel.Size) / 2).Round();
        var sc = AddScroll(panel);
        sc.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        sc.FollowFocus = true;
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 6);
        sc.AddChild(list);
        Button Item(string text, Action open)
        {
            var button = Theme.CreateButton(text, () =>
            {
                CloseManagementPanel(panel);
                open();
            });
            list.AddChild(button);
            return button;
        }
        if (GlobalSettings.MultiplayerCareerSaves) Item(Loc.Tr("multiplayer.office_players"), ShowOfficePlayers);
        if (EraShowsApp("talent")) Item(Loc.Tr("legacy.title"), ShowTalentTree);
        Item(Loc.Tr("hud.contracts"), ShowContractsPanel).Name = "MoreContracts";
        if (HasIndustryCampaign) Item(Loc.Tr("industry.title"), () => ShowIndustryDesk());
        Item(DirectoryLabel("world_dir.title"), ToggleWorldDirectoryDesk).Name = "MoreWorldDirectory";
        Item(BusinessText("市场顾问", "Market advisor"), ShowDesktopMarketAdvisor).Name = "MoreMarketAdvisor";
        if (EraShowsApp("research")) Item(TeamResearchLabel, ShowTeamResearchDesk);
        if (EraShowsApp("server")) Item(DeskText("nav_server"), ShowServerPanel);
        if (EraShowsApp("company")) Item(DeskText("nav_company"), ShowCompanyPanel);
        if (IsCorporateSession)
            Item(BusinessText("集团管理", "Group management"), () => CallCorporateDlc("open_desk"));
        if (FoundryAvailable || DlcManager.IsDlcEnabled(FoundrySlot))
            Item(BusinessText("造机时代", "Console Foundry"), OpenFoundryFromMore);
        if (FranchiseAvailable) Item(Loc.Tr("franchise.title"), () => OpenFranchiseDesk());
        RenderExtensionPanels("more", list);
        if (EraShowsApp("social")) Item(_deskApps["social"].DisplayName, () => ShowStudioSocial());
        if (EraShowsApp("attack")) Item(DeskText("nav_attack"), () => ShowAttackPanel());
        if (Endings.HasPendingTakeover) Item(Loc.Tr("ending.takeover_title"), Endings.ShowTakeoverDecision);
        if (EraShowsApp("records")) Item(BusinessText("唱片店", "Record shop"), ShowRecordShop);
        foreach (var button in list.GetChildren().OfType<Button>())
        {
            button.AddThemeFontSizeOverride("font_size", 13);
            button.CustomMinimumSize = new(button.CustomMinimumSize.X, 0);
            BusinessButtonColors(button, new Color("dee8e0"), DeskInk);
        }
    }

    private const string DeskReturnAction = "desk_return_action";

    private void OpenDeskChild(Action open, Action back)
    {
        open();
        if (_openPanels.TryPeek(out var panel)) panel.SetMeta(DeskReturnAction, Callable.From(back));
    }

    private void UpdateHUDTimeSensitive()
    {
        UpdateStudioClockBar();
        int language = Loc.CurrentLang;
        float money = _res.Money;
        string exact = _res.ExactCash;
        if (_refreshBusinessHeader is { } refreshHeader)
        {
            var header = (refreshHeader, GameMonth, DayOfMonth, Paused, language, money, exact,
                _res.MonthlyIncome, _res.MonthlyExpense, _res.MonthlyLedgerClosed, _res.PackRevenue);
            if (_deskBusinessHeaderState != header)
            {
                _deskBusinessHeaderState = header;
                refreshHeader();
            }
        }
        else _deskBusinessHeaderState = null;
        if (Alive(_desktopShell)) RefreshStudioInboxBadge();
    }

    private void UpdateHUDFull()
    {
        if (!Alive(_desktopShell)) return;
        _tutorialMgr.RecheckCondition();
        RefreshGarageDesktop();
    }

    private static int PhaseOrder(GameProject p) => p.Blueprint?.Prototype?.Phase == PrototypePhase.Review ? -3 : p.StagePlan is { PlannerId: 0 } ? -2 : GameDevManager.NeedsPlaytestReview(p) ? -1 : p.Phase switch {
        DevPhase.ReadyToRelease or DevPhase.Polishing or DevPhase.Testing => 0,
        DevPhase.Planning => 1, _ => 2 };

    private void UpdateProductionBrief()
    {
        if (!Alive(_desktopShell)) return;
        bool followingGame = _tutorialMgr.Active && _tutorialMgr.Current is Chapter.Plan or Chapter.Team or Chapter.Develop or Chapter.Release;
        _focusProject = followingGame ? FindTutorialProject() :
            _devMgr.Projects.Where(p => !p.IsReleased && p.Phase != DevPhase.Released).MinBy(PhaseOrder);
        _briefBusinessAction = null;
        var p = _focusProject;
        if (p == null && !followingGame && UpdateBusinessBrief()) return;
        var last = _devMgr.CompletedProjects.LastOrDefault();
        string releaseNote = p == null && last != null
            ? Loc.TrF("desk.last_release", GameTitles.DisplayName(last), last.FinalScore, last.Sales) : null;
        int stage = p == null ? 0 : p.Phase switch { DevPhase.Planning or DevPhase.ConceptPlanning => 1, DevPhase.Developing => 2, _ => 3 };
        _briefTitle.Text = p == null ? DeskText(last == null ? "first_title" : "next_title") : GameTitles.DisplayName(p);
        _briefNote.Text = p?.Phase switch {
            null => releaseNote ?? (HasIndustryCampaign && !EraShowsApp("files") ? Loc.Tr("industry.era.garage") : DeskText("first_note")),
            DevPhase.Planning => DeskText("assign_note"),
            DevPhase.Developing => Loc.TrF("desk.progress", p.DevProgress * 100, p.BugCount, p.BaseQualityScore),
            DevPhase.Marketing => Loc.TrF("desk.marketing", p.MarketingSprintSpent, p.MarketingSprintMonths, p.MarketingHype),
            _ => Loc.TrF("desk.release_note", p.BugCount, p.BaseQualityScore) };
        bool reviewDue = GameDevManager.NeedsPlaytestReview(p);
        if (reviewDue) _briefNote.Text = DeskText("review_note");
        if (p?.Blueprint?.Prototype is { Phase: PrototypePhase.Review or PrototypePhase.Redesign } prototype)
        {
            _briefNote.Text = prototype.Phase == PrototypePhase.Review ? EngineeringText.Get("review", prototype.Confidence, prototype.Gate, prototype.Crew)
                : EngineeringText.Get("wait", Math.Max(0, prototype.ResumeMonth - GameMonth), prototype.SunkBudget);
            _briefButton.Text = Loc.Tr("stage_plan.open");
            return;
        }
        if (p?.StagePlan != null)
        {
            _briefNote.Text = Loc.Tr(p.StagePlan.PlannerId == 0 ? "stage_plan.choose" : "stage_plan.running");
            _briefButton.Text = Loc.Tr("stage_plan.open");
            return;
        }
        _briefButton.Text = DeskText(reviewDue ? "review" : p == null ? "create" : p.Phase == DevPhase.Planning ? (IsManaged(p) ? "inspect" : "assign") : stage == 3 && p.Phase != DevPhase.Marketing ? "release" : "inspect");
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
            _briefTitle.Text = ready?.Name ?? order.Name;
            _briefNote.Text = ready != null ? BusinessText($"{_side.Shelf.Count} 个产品已交付，可安排发行。", Loc.InlineFormat($"Ready to release: {_side.Shelf.Count} product(s) on the shelf."))
                : order.Paused ? BusinessText("工单已暂停，可在团队页面调整分工。", "Order paused. Review its team allocations.")
                : BusinessText($"团队工单进度 {order.Done / order.Target:P0}", Loc.InlineFormat($"Team work order {order.Done / order.Target:P0} complete"));
            _briefButton.Text = ready != null ? BusinessText("查看待发行软件", "Open release shelf") : BusinessText("查看团队工单", "Open team order");
            _briefBusinessAction = ready != null ? ShowSideSoftwareDesk : () => ShowSideJob(order);
            return true;
        }
        bool software = app != null;
        int stage = software ? (app.Progress >= 100 ? 3 : app.Stage) : voice.Stage;
        double progress = software ? app.Progress : voice.Work * 100.0 / voice.Required;
        string[] names = software ? (Loc.CurrentLang == 0 ? new[] { "需求", "开发", "测试", "发行" } : Loc.Russian ? new[] { "План", "Разработка", "Тесты", "Релиз" } : new[] { Loc.Inline("Design"), Loc.Inline("Build"), Loc.Inline("QA"), Loc.Inline("Release") })
            : (Loc.CurrentLang == 0 ? new[] { "录制", "调校", "试唱", "发行" } : Loc.Russian ? new[] { "Запись", "Настройка", "Проба", "Релиз" } : new[] { Loc.Inline("Record"), Loc.Inline("Tune"), Loc.Inline("Test"), Loc.Inline("Release") });
        _briefTitle.Text = software ? app.Name : voice.Name;
        _briefNote.Text = software && app.LaunchDay > 0 ? BusinessText($"已排期，第 {app.LaunchDay} 天上线。", Loc.InlineFormat($"Scheduled for launch on day {app.LaunchDay}.")) :
            stage == 3 ? BusinessText("已完成，可安排发行。", "Production complete. Arrange the release.") :
            BusinessText($"{names[stage]}中 · 总进度 {progress:F0}%", Loc.InlineFormat($"{names[stage]} · {progress:F0}% complete"));
        _briefButton.Text = software ? BusinessText("查看软件项目", "Open software project") : BusinessText("查看声库项目", "Open voice bank");
        _briefBusinessAction = software ? () => ShowSoftwareProduction(app) : ShowVoiceDesk;
        return true;
    }

    private void ChangeDeskLanguage(int index)
    {
        if (!Alive(_desktopShell) || index == Loc.PreferenceIndex) return;
        int previous = Loc.CurrentLang;
        Loc.SelectPreference(index);
        GlobalSettings.Save();
        if (previous == Loc.CurrentLang) return;
        _achMgr.InitAchievements();
        CardUI.ResetDrawer();
        CloseSaveLoad();
        ClosePauseMenu();
        CloseAll();
        BuildHUD();
        TogglePauseMenu();
        ShowSettingsPanel();
    }

    private void OpenDeskProjectWizard() => OpenDevelopmentGameWizard(null);

    internal void OpenDevelopmentGameWizard(System.Action cancel)
    {
        _openDevPopup?.Close();
        _openDevPopup = new GameDevPopup(this);
        _openDevPopup.ShowNewProject(cancel);
    }

    private void OpenBriefAction(bool fromBusinessCenter = false)
    {
        if (!CanUseDeskWindows) return;
        if (_tutorialMgr.Active && _tutorialMgr.Current is Chapter.Team or Chapter.Develop or Chapter.Release)
        {
            PerformTutorialAction(_tutorialMgr.Current);
            return;
        }
        UpdateProductionBrief();
        if (_briefBusinessAction != null) { _briefBusinessAction(); return; }
        if (_focusProject != null) OpenProjectWorkspace(_focusProject);
        else if (fromBusinessCenter) OpenFile("app:dev");
        else OpenDeskProjectWizard();
    }
}
