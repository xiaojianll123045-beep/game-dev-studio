using Godot;
using System;
using System.Linq;

/// <summary>The studio desk lives below modal windows and reads the same projects the simulation advances.</summary>
public partial class GameManager
{
    private static readonly Color DeskInk = new("1d303b"), DeskSlate = new("415966"), DeskPaper = new("fffaf0"),
        DeskMuted = new("566764"), DeskTeal = new("176b5e"), DeskMint = new("a6dfc9"), DeskGold = new("f6c572");
    private Control _desk;
    private Label _studioTitle, _briefTitle, _briefStatus, _briefNote, _ledgerValue, _ledgerPeriod, _cycleLabel;
    private Button _briefButton;
    private ColorRect[] _stageMarkers;
    private ProgressBar _briefProgress;
    private Control _profitPlot;
    private GameProject _focusProject;
    private string _lastCash;
    private (int count, int month, long income, long expense) _ledgerKey;

    private static string DeskText(string key) => Loc.Tr("desk." + key);
    private static Label DeskLabel(Control host, string text, int size, Color color, float x, float y, float w, float h)
    {
        var label = new Label { Text = text, Position = new(x, y), Size = new(w, h),
            VerticalAlignment = VerticalAlignment.Center, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        host.AddChild(label);
        return label;
    }

    private static Panel DeskPanel(Control host, float x, float y, float w, float h, Color color, int radius = 8)
    {
        var panel = new Panel { Position = new(x, y), Size = new(w, h) };
        panel.AddThemeStyleboxOverride("panel", Theme.Panel(color, null, radius, 0, 3));
        host.AddChild(panel);
        return panel;
    }

    private static StyleBoxFlat DeskButtonSurface(Color color)
    {
        var surface = Theme.Panel(color, null, 5);
        surface.ContentMarginLeft = 7;
        surface.ContentMarginRight = 7;
        return surface;
    }

    private static Button DeskButton(Control host, string text, Action action, float x, float y, float w, float h, Color bg, Color ink, int fs = 13)
    {
        var button = new Button { Text = text, Position = new(x, y), Size = new(w, h), ClipText = true,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand };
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
        return button;
    }

    // Keep the hit targets above management windows, including the encyclopedia and F9 log.
    private CanvasLayer _studioOverlay;
    private Panel _clockBar;
    private Label _clockDate;
    private ProgressBar _monthMeter;

    private void EnsureStudioClockBar()
    {
        if (_studioOverlay != null) return;
        _studioOverlay = new CanvasLayer { Name = "StudioOverlay", Layer = 160 };
        AddChild(_studioOverlay);
        _clockBar = new Panel { Name = "Clock", MouseFilter = Control.MouseFilterEnum.Ignore };
        _studioOverlay.AddChild(_clockBar);
        _clockBar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        _clockBar.OffsetLeft = -254;
        _clockBar.OffsetRight = -8;
        _clockBar.OffsetTop = 3;
        _clockBar.OffsetBottom = 39;
        _clockBar.AddThemeStyleboxOverride("panel", Theme.Panel(DeskInk, null, 5));
        _clockDate = DeskLabel(_clockBar, "", 12, DeskMint, 7, 0, 83, 30);
        _speedOpt = new OptionButton { Position = new(91, 2), Size = new(47, 27) };
        Theme.StyleOptionButton(_speedOpt);
        for (int n = 1; n <= 8; n++) _speedOpt.AddItem($"{n}×");
        _speedOpt.ItemSelected += n => SetGameSpeed((int)n + 1);
        _clockBar.AddChild(_speedOpt);
        _pauseBtn = DeskButton(_clockBar, "", ToggleStudioClock, 141, 2, 101, 27, DeskSlate, DeskPaper, 12);
        _pauseBtn.Name = "ToggleTime";
        _monthMeter = new ProgressBar { Position = new(7, 31), Size = new(234, 3), ShowPercentage = false,
            MouseFilter = Control.MouseFilterEnum.Ignore, MaxValue = 1, Step = 0.001 };
        Theme.ApplyProgressBar(_monthMeter, DeskMint, DeskSlate, 1);
        _clockBar.AddChild(_monthMeter);
    }

    private void ToggleStudioClock()
    {
        if (!HasStudioClock) return;
        Paused = !Paused;
        UpdateStudioClockBar();
    }

    private void UpdateStudioClockBar()
    {
        if (_clockBar == null) return;
        _clockBar.Visible = HasStudioClock;
        if (!HasStudioClock) return;
        _clockDate.Text = Loc.TrF("date.year_month_fmt", 2024 + GameYear, MonthInYear);
        _pauseBtn.Text = DeskText(Paused ? "clock_run" : "clock_stop");
        _pauseBtn.TooltipText = DeskText(Paused ? "resume" : "pause");
        _monthMeter.Value = MonthProgress;
        if (_speedOpt.Selected != _gameSpeed - 1) _speedOpt.Selected = _gameSpeed - 1;
    }

    private void BuildHUD()
    {
        EnsureStudioClockBar();
        _desk = new Control { Name = "StudioDesk", MouseFilter = Control.MouseFilterEnum.Ignore };
        _uiLayer.AddChild(_desk);
        _desk.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var viewport = GetViewport().GetVisibleRect().Size;
        BuildDeskHeader(viewport.X);
        BuildProductionBrief();
        BuildLedger(viewport.X);
        BuildDeskDock(viewport);
        _uiSysEx?.InitUI(_uiLayer);
        _soundMgr?.PlayGameBgm();
        _lastCash = null;
        _ledgerKey = (-1, 0, 0, 0);
        UpdateHUDTimeSensitive();
        UpdateHUDFull();
        UpdateProductionBrief();
        _liveOpsSys.RestorePendingChoice();
    }

    private void BuildDeskHeader(float width)
    {
        var header = DeskPanel(_desk, 0, 0, width, 64, DeskInk, 0);
        var mark = new Control { Position = new(15, 14), Size = new(36, 36), MouseFilter = Control.MouseFilterEnum.Ignore };
        mark.Draw += () => {
            mark.DrawRect(new Rect2(0, 0, 36, 36), DeskTeal);
            for (int i = 0; i < 3; i++) mark.DrawRect(new Rect2(7 + i * 8, 20 - i * 5, 5, 8 + i * 5), i == 2 ? DeskGold : DeskMint);
        };
        header.AddChild(mark);
        float brandW = width >= 1080 ? 180 : 122;
        _studioTitle = DeskLabel(header, "", 16, DeskPaper, 61, 8, brandW - 10, 25);
        _dateLabel = DeskLabel(header, "", 12, DeskMint, 61, 33, brandW, 21);
        float left = 61 + brandW, right = width - 258;
        float[] weights = { 1.45f, 1.05f, 1.12f, .82f, .82f, .8f };
        string[] keys = { "cash", "ideas", "fans", "staff", "trust", "best" };
        var values = new Label[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            float cell = (right - 61 - brandW) * weights[i] / 6.06f;
            header.AddChild(new ColorRect { Position = new(left, 14), Size = new(1, 35), Color = DeskSlate, MouseFilter = Control.MouseFilterEnum.Ignore });
            DeskLabel(header, DeskText(keys[i]), 11, DeskMint, left + 9, 6, cell - 11, 20);
            values[i] = DeskLabel(header, "—", i == 0 ? 17 : 15, i == 0 ? DeskGold : DeskPaper, left + 9, 25, cell - 11, 30);
            left += cell;
        }
        (_moneyLabel, _inspirationLabel, _fanLabel, _empLabel, _trustLabel, _bestScoreLabel) = (values[0], values[1], values[2], values[3], values[4], values[5]);

    }

    private void BuildProductionBrief()
    {
        var card = DeskPanel(_desk, 16, 80, 282, 210, DeskPaper);
        DeskLabel(card, DeskText("brief"), 12, DeskTeal, 16, 9, 146, 20);
        _briefStatus = DeskLabel(card, "", 12, DeskMuted, 149, 9, 117, 20);
        _briefStatus.HorizontalAlignment = HorizontalAlignment.Right;
        _briefTitle = DeskLabel(card, "", 22, DeskInk, 16, 32, 250, 35);
        _stageMarkers = new ColorRect[4];
        for (int i = 0; i < 4; i++)
        {
            var marker = new ColorRect { Position = new(16 + 64 * i, 74), Size = new(58, 4), MouseFilter = Control.MouseFilterEnum.Ignore };
            card.AddChild(marker); _stageMarkers[i] = marker;
            DeskLabel(card, DeskText("stage" + i), 11, DeskMuted, 16 + 64 * i, 80, 63, 19);
        }
        _briefNote = DeskLabel(card, "", 13, DeskInk, 16, 102, 250, 43);
        _briefNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _briefProgress = new ProgressBar { Position = new(16, 150), Size = new(250, 5), ShowPercentage = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        Theme.ApplyProgressBar(_briefProgress, DeskTeal, new Color("dedfd3"), 2);
        card.AddChild(_briefProgress);
        _briefButton = DeskButton(card, "", OpenBriefAction, 16, 164, 250, 32, DeskTeal, Colors.White);
    }

    private void BuildLedger(float width)
    {
        var ledger = DeskPanel(_desk, width - 236, 80, 220, 148, DeskPaper);
        DeskLabel(ledger, DeskText("ledger"), 12, DeskTeal, 14, 8, 140, 20);
        DeskButton(ledger, DeskText("finance"), () => { if (!IsUIPanelOpen) ShowFinancePanel(); }, 146, 8, 60, 24, new Color("e6ede6"), DeskTeal, 11);
        _ledgerValue = DeskLabel(ledger, "", 20, DeskInk, 14, 31, 194, 27);
        _ledgerPeriod = DeskLabel(ledger, "", 11, DeskMuted, 14, 59, 194, 18);
        var plot = new Control { Position = new(14, 80), Size = new(192, 35), MouseFilter = Control.MouseFilterEnum.Stop };
        plot.Draw += () => DrawProfitPlot(plot);
        ledger.AddChild(plot);
        _profitPlot = plot;
        _cycleLabel = DeskLabel(ledger, "", 11, DeskMuted, 14, 120, 115, 21);
        _debtWarnLabel = DeskLabel(ledger, "", 11, DeskMuted, 122, 120, 84, 21);
        _debtWarnLabel.HorizontalAlignment = HorizontalAlignment.Right;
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

    private void BuildDeskDock(Vector2 vp)
    {
        bool hasDlc = DlcManager.ActiveMinigames.Any(d => DlcManager.IsDlcEnabled(d.Id)) || DlcManager.ModMinigames.Count > 0;
        string[] keys = { "dev", "projects", "contracts", "teams", "employees", "tech", "server", "company", "attack", "room", "dlc" };
        string[] icons = { "play", "file-text", "file", "users", "user", "zap", "server", "bar-chart-2", "shield", "home", "play" };
        int count = hasDlc ? 11 : 10;
        var dock = DeskPanel(_desk, 12, vp.Y - 58, vp.X - 24, 48, DeskInk);
        float w = (dock.Size.X - 12) / count;
        for (int i = 0; i < count; i++)
        {
            int index = i;
            var button = DeskButton(dock, DeskText("nav_" + keys[i]), () => { if (!IsAnyModalOpen && _pausePanel == null && _saveLoadPanel == null) OnTabClick(index); }, 6 + i * w, 6, w - 3, 36,
                i < 2 ? new Color("d4e6d9") : new Color("eef0e6"), DeskInk, 12);
            if (w >= 89) { button.Icon = ResourceLoader.Load<Texture2D>($"res://assets/icons/{icons[i]}.svg"); button.AddThemeConstantOverride("icon_max_width", 16); }
            button.TooltipText = Loc.Tr("hud." + keys[i]);
        }
        float y = vp.Y - 101;
        var wire = DeskPanel(_desk, 14, y, Math.Min(vp.X - 310, 515), 34, DeskPaper, 5);
        DeskButton(wire, DeskText("wire"), () => { if (!IsUIPanelOpen) ShowNewsHistoryPanel(); }, 4, 4, 75, 26, new Color("e2e9df"), DeskTeal, 11);
        _newsTickerLabel = DeskLabel(wire, DeskText("no_news"), 12, DeskInk, 87, 3, wire.Size.X - 96, 28);
        wire.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        wire.GuiInput += input => { if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } && !IsUIPanelOpen) ShowNewsHistoryPanel(); };
        string[] tools = { "cards", "awards", "guide" };
        Action[] actions = { CardUI.ToggleDrawer, () => _uiSysEx.ShowAchievementGallery(), () => _uiSysEx.ShowEncyclopedia() };
        for (int i = 0; i < tools.Length; i++)
        {
            int index = i;
            DeskButton(_desk, DeskText(tools[i]), () => { if (!IsUIPanelOpen) actions[index](); }, vp.X - 261 + i * 84, y + 2, 78, 30, DeskPaper, DeskTeal, 12);
        }
    }

    private void UpdateHUDTimeSensitive()
    {
        UpdateStudioClockBar();
        if (_desk == null) return;
        string cash = $"¥{_res.Money:N0}";
        if (cash != _lastCash) { _moneyLabel.Text = cash; _lastCash = cash; }

    }

    private void UpdateHUDFull()
    {
        if (_desk == null) return;
        _studioTitle.Text = Founder.CompanyName;
        _dateLabel.Text = Loc.TrF("date.year_month_fmt", 2024 + GameYear, MonthInYear);
        _inspirationLabel.Text = $"{_res.Inspiration:F0} / {_res.MaxInspiration:F0}";
        _fanLabel.Text = $"{_fanMgr.TotalFans:N0}";
        _fanLabel.MouseFilter = Control.MouseFilterEnum.Pass;
        _fanLabel.TooltipText = Loc.TrF("fan.topbar", _fanMgr.TotalFans, _fanMgr.DiehardFans);
        _empLabel.Text = $"{_empMgr.Employees.Count} / {_roomMgr.TotalCapacity}";
        _trustLabel.Text = $"{_devMgr.PlayerTrust:F0}";
        _bestScoreLabel.Text = _devMgr.CompletedProjects.Count == 0 ? "—" : $"{_devMgr.CompletedProjects.Max(p => p.FinalScore):F0}";
        _debtWarnLabel.Text = Loc.TrF("desk.debt", _debtMgr.ComputeTotalDebt());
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

    private static int PhaseOrder(GameProject p) => GameDevManager.NeedsPlaytestReview(p) ? -1 : p.Phase switch {
        DevPhase.ReadyToRelease or DevPhase.Polishing or DevPhase.Testing => 0,
        DevPhase.Planning => 1, _ => 2 };

    private void UpdateProductionBrief()
    {
        if (_desk == null) return;
        _focusProject = _devMgr.Projects.Where(p => !p.IsReleased && p.Phase != DevPhase.Released).MinBy(PhaseOrder);
        var p = _focusProject;
        var last = _devMgr.CompletedProjects.LastOrDefault();
        int stage = p == null ? 0 : p.Phase switch { DevPhase.Planning => 1, DevPhase.Developing => 2, _ => 3 };
        _briefTitle.Text = p?.Name ?? DeskText(last == null ? "first_title" : "next_title");
        _briefStatus.Text = p?.Phase.Name() ?? DeskText("available");
        _briefTitle.TooltipText = _briefTitle.Text;
        _briefTitle.MouseFilter = Control.MouseFilterEnum.Pass;
        for (int i = 0; i < _stageMarkers.Length; i++) _stageMarkers[i].Color = i == stage ? DeskTeal : i < stage ? new Color("9dc8ab") : new Color("dedfd3");
        _briefNote.Text = p == null ? (last == null ? DeskText("first_note") : Loc.TrF("desk.last_release", last.Name, last.FinalScore, last.Sales)) : p.Phase switch {
            DevPhase.Planning => DeskText("assign_note"),
            DevPhase.Developing => Loc.TrF("desk.progress", p.DevProgress * 100, p.BugCount, p.BaseQualityScore),
            DevPhase.Marketing => Loc.TrF("desk.marketing", p.MarketingSprintSpent, p.MarketingSprintMonths, p.MarketingHype),
            _ => Loc.TrF("desk.release_note", p.BugCount, p.BaseQualityScore) };
        bool reviewDue = GameDevManager.NeedsPlaytestReview(p);
        if (reviewDue) _briefNote.Text = DeskText("review_note");
        _briefProgress.Visible = p != null && p.Phase == DevPhase.Developing;
        _briefProgress.Value = p?.DevProgress * 100f ?? 0;
        _briefButton.Text = DeskText(reviewDue ? "review" : p == null ? "create" : p.Phase == DevPhase.Planning ? "assign" : stage == 3 && p.Phase != DevPhase.Marketing ? "release" : "inspect");
    }

    private void ChangeDeskLanguage(int index)
    {
        if (_desk == null || index == Loc.PreferenceIndex) return;
        int previous = Loc.CurrentLang;
        Loc.SelectPreference(index);
        GlobalSettings.Save();
        if (previous == Loc.CurrentLang) return;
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
        _openDevPopup = new GameDevPopup(this);
        _openDevPopup.Show();
        _openDevPopup.RenderStep0_SelectProject();
    }

    private void OpenBriefAction()
    {
        if (IsUIPanelOpen) return;
        UpdateProductionBrief();
        if (_focusProject == null) { OpenDeskProjectWizard(); return; }
        _openDevPopup = new GameDevPopup(this);
        if (_focusProject.Phase == DevPhase.Planning) _openDevPopup.ShowAssignTeam(_focusProject);
        else _openDevPopup.ShowProjectStatus(_focusProject);
    }
}
