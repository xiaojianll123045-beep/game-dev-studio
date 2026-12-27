using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

/// <summary>
/// 游戏开发弹出窗口 - 独立Popup处理开发全流程
/// </summary>
public partial class GameDevPopup
{
    private readonly GameManager _gm;
    private EmployeeManager Staff => _gm.GetNode<EmployeeManager>("EmployeeManager");
    private readonly ResourceManager _res;
    private readonly TeamManager _teamMgr;
    private readonly GameDevManager _devMgr;
    private readonly TechManager _techMgr;
    private readonly FanManager _fanMgr;
    private readonly TechDebtManager _debtMgr;
    private float S(float v) => v * _gm.UIScale;

    private Panel _panel;
    private VBoxContainer _content;
    private ScrollContainer _scroll;
    private Timer _statusTimer;
    private int _lastStatusMonth;
    private readonly record struct ProjectStatus(GameProject Project, DevPhase Phase, float Progress, float ReviewCardBonus, float MemoryUsage, float Fps, ProjectStagePlan Plan, PrototypePhase? Prototype, bool DatePending, PlaytestDecision Playtest, PlaytestQA QA, float? HolidayCash);
    private ProjectStatus[] _visibleStatus = Array.Empty<ProjectStatus>();
    private ProjectStatus[] VisibleStatus() => (_currentProj == null ? _devMgr.Projects.Where(p => !p.IsReleased) : new[] { _currentProj })
        .Select(p => new ProjectStatus(p, p.Phase, p.DevProgress, p.ReviewCardBonus, p.MemoryUsage, p.FpsEstimate, p.StagePlan, p.Blueprint?.Prototype?.Phase, _gm.PendingGarageDate(p), p.Playtest, p.QAWorksheet, _gm.HolidayFundingCash(p))).ToArray();
    internal bool OwnsPanel(Panel panel) => panel == _panel;

    private void WatchProjectStatus()
    {
        _lastStatusMonth = _gm.GameMonth;
        _visibleStatus = VisibleStatus();
        if (_statusTimer != null) { _statusTimer.Start(); return; }
        _statusTimer = new Timer { Name = "ProjectStatusRefresh", WaitTime = 0.2, Autostart = true };
        _panel.AddChild(_statusTimer);
        _statusTimer.Timeout += () =>
        {
            if (!_gm.IsTopManagementPanel(_panel) || _panel.IsQueuedForDeletion() || (_lastStatusMonth == _gm.GameMonth && _visibleStatus.SequenceEqual(VisibleStatus()))) return;
            if (_panel.FindChildren("*", "OptionButton", true, false).OfType<OptionButton>().Any(p => p.GetPopup().Visible)) return;
            if (WorkspaceUi.HasPendingButtonPress(_panel)) return;
            if (_content.GetViewport().GuiGetFocusOwner() is LineEdit input && _content.IsAncestorOf(input)) return;
            int scrollPosition = _scroll.ScrollVertical;
            RenderStep3_Status();
            _scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, scrollPosition);
        };
    }

    // Both planning pages use the same business quote, including the full development commitment.
    internal static ProjectScopeQuote RefreshProjectScale(GameDevManager dev, HSlider slider, Label reason,
        LineEdit input, Label budgetHint, float baseMonths, GameProject source, DesignBlueprint blueprint,
        out long amount, out string budgetError, Func<float, Team, GameProject> forecastProject)
    {
        bool parsed = long.TryParse(input.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long marketing);
        amount = marketing;
        ProjectScopeQuote Read(double percent) => dev.QuoteProjectScope((float)percent / 100f, marketing, baseMonths, source, blueprint, forecastProject: forecastProject);
        double requested = slider.Value;
        var scope = Read(requested);
        string limit = Loc.TrF("development.marketing.limit", scope.MarketingLimit);
        budgetError = null;
        budgetHint.Text = parsed && marketing > scope.MarketingAdvice
            ? limit + "\n" + Loc.TrF("development.marketing.advice", scope.MarketingAdvice)
            : limit;
        if (parsed && marketing > scope.MarketingLimit)
        {
            budgetError = Loc.TrF("development.marketing.exceeded", scope.MarketingLimit);
            budgetHint.Text = budgetError;
        }
        // Signing uses a double. Reject whole-yuan inputs that it would charge at a different amount.
        else if (!parsed || OpeningAmount.FromWhole(marketing).CompareTo(OpeningAmount.FromDouble(marketing)) != 0)
        {
            budgetError = Loc.Tr("development.marketing.whole");
            budgetHint.Text = limit + "\n" + budgetError;
        }
        budgetHint.AddThemeColorOverride("font_color", budgetError == null ? WorkspaceUi.Muted : WorkspaceUi.Warn);
        input.AccessibilityDescription = budgetHint.Text;
        reason.Visible = budgetError == null;
        if (budgetError != null)
        {
            slider.Editable = false;
            slider.AccessibilityDescription = budgetHint.Text;
            return scope;
        }

        bool canSelect = scope.MaxPercent >= scope.MinPercent;
        int floor = canSelect ? scope.MinPercent : 0;
        int selected = Math.Clamp(Mathf.RoundToInt(requested), floor, scope.MaxPercent);
        // Range changes can emit ValueChanged. Update the limits and handle together.
        bool blocked = slider.IsBlockingSignals();
        slider.SetBlockSignals(true);
        slider.MinValue = floor;
        slider.MaxValue = scope.MaxPercent;
        slider.SetValueNoSignal(selected);
        slider.SetBlockSignals(blocked);
        slider.Editable = canSelect && scope.HasTeam;
        if (canSelect && requested != selected) scope = Read(selected);

        string summary = canSelect ? Loc.TrF("development.scale.limit", scope.MinPercent, scope.MaxPercent) : Loc.Tr("development.scale.no_fit");
        if (scope.CashLimited || !canSelect)
        {
            int blockedPercent = canSelect ? scope.MaxPercent + 1 : scope.MinPercent;
            long development = Read(blockedPercent).Economics.ContractValue;
            summary += "\n" + Loc.TrF("development.scale.cash", blockedPercent, development, marketing);
        }
        if (scope.HistoryMaxPercent < ProjectScopeRules.Settings.MaximumPercent)
            summary += "\n" + Loc.TrF("development.scale.history", scope.HistoryMaxPercent);
        if (!scope.HasTeam)
            summary += "\n" + Loc.Tr("development.scale.no_team");
        else if (canSelect)
            summary += "\n" + GameProductionForecast.Duration(scope.CalendarMonths);
        reason.Text = summary;
        slider.AccessibilityDescription = summary;
        return scope;
    }

    internal static void WatchProjectScale(HSlider slider, Action refresh)
    {
        var timer = new Timer { WaitTime = 1, Autostart = true };
        slider.AddChild(timer);
        timer.Timeout += () => { if (slider.IsVisibleInTree()) refresh(); };
    }

    private GameProject _explicitSequelSource;
    private readonly ProjectLeadership _leadership = new();
    private readonly ReleaseCatalogue _sequelCatalogue = new();
    private GameGenre? _selectedGenre;
    private GameTheme? _selectedTheme;
    private Platform _selectedPlatform = Platform.PC;
    private MarketingStrategy _selectedMkt = MarketingStrategy.Normal;
    private float _selectedMonths = 12f;
    private bool _onlineServices;
    private long _selectedBudget;
    private float _selectedScale = 0.5f;            // 规模 0~1
    private string _projectName;
    private Container _planFooter;
    private string _defaultName;
    private string _defaultNameTheme;
    private readonly ProjectAllocation _allocation = ProjectAllocation.Resources();
    private readonly ProjectAllocation _design = ProjectAllocation.Design();
    private DesignBlueprintPanel _hardware = new();
    private string _selectedIPName = "";             // IP系列名
    private PriceModel _selectedPrice = PriceModel.BuyToPlay;
    private float _selectedAdIntensity;              // 广告强度 0~1
    private double _selectedCustomPrice = -1;         // 自定义售价，-1=使用推荐
    private GameProject _currentProj;                  // 外部传入：直接查看指定项目状态时设置
    private bool _readOnly;                            // 详情保留参数一览，试玩与发行操作两种入口共享

    public GameDevPopup(GameManager gm)
    {
        _gm = gm;
        _res = gm.GetNode<ResourceManager>("ResourceManager");
        _teamMgr = gm.GetNode<TeamManager>("TeamManager");
        _devMgr = gm.GetNode<GameDevManager>("GameDevManager");
        _techMgr = gm.GetNode<TechManager>("TechManager");
        _fanMgr = gm.GetNode<FanManager>("FanManager");
        _debtMgr = gm.GetNode<TechDebtManager>("TechDebtManager");
    }

    public void Close() { if (_panel != null && GodotObject.IsInstanceValid(_panel)) { _panel.Hide(); _panel.QueueFree(); } }

    /// <summary>直接从外部打开指定项目的开发状态页（不经过创建立项流程）</summary>
    public void ShowProjectStatus(GameProject proj)
    {
        if (_panel == null || !GodotObject.IsInstanceValid(_panel) || _panel.IsQueuedForDeletion()) Show();
        // 跳过 Step0/1/2，直接进入状态面板。_currentProj 用于 RenderStep3 选中目标项目
        _readOnly = true;
        _currentProj = proj;
        if (proj.IsReleased && GameDevManager.IsMarketEdition(proj)) ShowReleaseResult(proj);
        else RenderStep3_Status();
    }

    public void Show()
    {
        _panel = _gm.MakeWorkspaceWindow(Loc.Tr("devpop.title"), new(900, 580), new(530, 340));
        _scroll = _gm.AddScroll(_panel);
        _scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Auto;
        _content = WorkspaceUi.Stack(12);
        _scroll.AddChild(_content);
    }

    // Keep a single project’s decision outside the report. Multi-project reports keep
    // each decision with its own project so a cost cannot be attributed to the wrong one.
    private VBoxContainer DecisionBar(GameProject project, string name, VBoxContainer inline)
    {
        if (_currentProj != project || _planFooter != null) return inline;
        var bar = WorkspaceUi.Stack(5);
        bar.Name = name;
        _planFooter = bar;
        _panel.AddChild(bar);
        bar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        bar.OffsetLeft = S(15);
        bar.OffsetRight = -S(15);
        bar.OffsetBottom = -S(12);
        void Fit()
        {
            if (_planFooter != bar) return;
            bar.OffsetTop = bar.OffsetBottom - bar.GetCombinedMinimumSize().Y;
            _scroll.OffsetBottom = bar.OffsetTop - S(8);
        }
        bar.MinimumSizeChanged += Fit;
        Fit();
        return bar;
    }

    private void ClearContent()
    {
        if (_planFooter != null)
        {
            _panel.RemoveChild(_planFooter);
            _planFooter.QueueFree();
            _planFooter = null;
            _scroll.OffsetBottom = -S(12);
        }
        foreach (var child in _content.GetChildren())
        {
            _content.RemoveChild(child);
            child.QueueFree();
        }
        _scroll.ScrollVertical = 0;
    }

    private Label MakeLabel(string text, float fs, Color? color = null, HorizontalAlignment ha = HorizontalAlignment.Left)
    {
        var l = new Label { Text = text, HorizontalAlignment = ha };
        l.AddThemeFontSizeOverride("font_size", (int)fs);
        l.AddThemeColorOverride("font_color", color ?? Theme.TextPrimary);
        return l;
    }

    private Button MakeBtn(string text, float w, float h, int fontSize = 14, bool useTheme = true)
    {
        var b = useTheme ? Theme.CreateButton(text) : new Button { Text = text, Flat = true };
        b.CustomMinimumSize = new(S(w), S(h));
        b.Size = new(S(w), S(h));
        b.AddThemeFontSizeOverride("font_size", fontSize);
        if (useTheme) WorkspaceUi.ButtonStyle(b);
        else b.AddThemeColorOverride("font_color", Theme.TextPrimary);
        return b;
    }

    internal void ShowNewProject(System.Action cancel = null)
    {
        Close();
        new NewGameWorkflow(_gm, GetUnlockedGenres, GetUnlockedThemes).Open(_gm.OpenProjectWorkspace, cancel);
    }

    internal void ShowSequelPlanning(GameProject source)
    {
        Show();
        if (source == null) RenderSequelSources();
        else SelectSequelSource(source);
    }

    private void RenderSequelSources()
    {
        ClearContent();
        _panel.Name = "SequelSources";
        WorkspaceUi.Heading(_content, Loc.Tr("development.project.new_sequel"), Loc.Tr("development.project.sequel_intro"));
        var sources = _devMgr.SequelSources().Reverse().ToArray();
        if (sources.Length == 0) _content.AddChild(WorkspaceUi.Text(Loc.Tr("development.project.sequel_empty")));
        _sequelCatalogue.AddTo(_content, sources, source =>
        {
            var card = WorkspaceUi.Card(_content);
            card.AddChild(ReleaseCatalogue.Title(source, 17));
            card.AddChild(WorkspaceUi.Text(ReleaseCatalogue.ReleaseInfo(source, _gm), 13, WorkspaceUi.Muted));
            var use = WorkspaceUi.ActionButton(Loc.Tr("devmenu.pred_use"), () => SelectSequelSource(source), primary: true);
            use.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            card.AddChild(use);
        }, RenderSequelSources);
    }

    private void SelectSequelSource(GameProject source)
    {
        if (!_devMgr.SequelSources().Contains(source)) { RenderSequelSources(); return; }
        if (_explicitSequelSource != source) _hardware = new DesignBlueprintPanel();
        _explicitSequelSource = source;
        _selectedGenre = _gm.EraGenre(source.Genre) ? source.Genre : null;
        _selectedTheme = source.Theme;
        _selectedPlatform = _devMgr.PlatformAvailable(source.Platform) ? source.Platform : Platform.PC;
        _selectedScale = source.Scale; // The planning quote clamps this draft to the currently selectable range.
        _selectedPrice = PriceModel.BuyToPlay;
        _selectedIPName = string.IsNullOrWhiteSpace(source.IPName) ? source.Name : source.IPName;
        _defaultName = null;
        _projectName = null;
        _selectedMonths = ProjectReleaseRules.Settings.SequelBaseWorkMonths;
        _panel.Name = "SequelPlanning";
        RenderStep0_SelectProject();
    }

    // ===== Step 0: 选择项目 =====
    public void RenderStep0_SelectProject()
    {
        // Legacy callers must not create an original game with the sequel planner.
        if (_explicitSequelSource == null)
        {
            ShowNewProject();
            return;
        }
        _currentProj = null;
        _readOnly = false;
        ClearContent();
        _gm.RegisterGenreThemePageGuide(_content);
        var intro = WorkspaceUi.Card(_content, WorkspaceUi.Soft);
        WorkspaceUi.Heading(intro, Loc.Tr(_explicitSequelSource == null ? "workui.project.kickoff" : "development.project.new_sequel"),
            _explicitSequelSource == null ? StoreprodText.Text("workui.project.kickoff_hint") : Loc.TrF("development.project.source", GameTitles.DisplayName(_explicitSequelSource)));
        if (_explicitSequelSource != null)
            intro.AddChild(WorkspaceUi.ActionButton(Loc.Tr("development.project.change_source"), RenderSequelSources));
        var genreCard = WorkspaceUi.Card(_content);
        genreCard.AddChild(WorkspaceUi.Text(Loc.Tr("dev.select_genre"), 16));
        var genres = WorkspaceUi.Actions();
        genreCard.AddChild(genres);
        var genreGroup = new ButtonGroup();
        var genreButtons = new Dictionary<GameGenre, Button>();
        foreach (var genre in GetUnlockedGenres())
        {
            var button = MakeBtn(StoreprodText.GenreName(genre), 114, 36, 13);
            button.ToggleMode = true;
            button.ButtonGroup = genreGroup;
            genreButtons.Add(genre, button);
            genres.AddChild(button);
        }

        var themeCard = WorkspaceUi.Card(_content);
        themeCard.AddChild(WorkspaceUi.Text(Loc.Tr("dev.select_theme"), 16));
        var themes = WorkspaceUi.Actions();
        themeCard.AddChild(themes);
        var themeGroup = new ButtonGroup();
        var themeButtons = new Dictionary<GameTheme, Button>();
        foreach (var theme in GetUnlockedThemes())
        {
            var button = MakeBtn(StoreprodText.ThemeName(theme), 114, 36, 13);
            button.ToggleMode = true;
            button.ButtonGroup = themeGroup;
            themeButtons.Add(theme, button);
            themes.AddChild(button);
        }

        var footer = new HBoxContainer { Name = "DirectionFooter" };
        footer.AddThemeConstantOverride("separation", 12);
        var selection = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        selection.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        selection.VerticalAlignment = VerticalAlignment.Center;
        footer.AddChild(selection);
        var nextBtn = WorkspaceUi.ActionButton(Loc.Tr("dev.next_step"), RenderStep1_Planning, primary: true);
        nextBtn.Name = "ProjectDirectionNext";
        footer.AddChild(nextBtn);
        _planFooter = footer;
        _panel.AddChild(footer);
        footer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        footer.OffsetLeft = S(18); footer.OffsetRight = -S(18);
        footer.OffsetTop = -S(62); footer.OffsetBottom = -S(13);
        _scroll.OffsetBottom = -S(72);

        void RefreshDirection()
        {
            static void MarkChoice(Button button, bool selected)
            {
                button.SetPressedNoSignal(selected);
                button.Icon = UiIcons.Get(selected ? "radio_checked" : "radio_unchecked", selected ? WorkspaceUi.Accent : WorkspaceUi.Muted);
            }
            foreach (var (genre, button) in genreButtons) MarkChoice(button, _selectedGenre == genre);
            foreach (var (theme, button) in themeButtons) MarkChoice(button, _selectedTheme == theme);
            nextBtn.Disabled = !_selectedGenre.HasValue || !_selectedTheme.HasValue;
            string genreText = _selectedGenre.HasValue ? StoreprodText.GenreName(_selectedGenre.Value) : Loc.Tr("dev.select_genre");
            string themeText = _selectedTheme.HasValue ? StoreprodText.ThemeName(_selectedTheme.Value) : Loc.Tr("dev.select_theme");
            selection.Text = $"{genreText}  ×  {themeText}";
        }
        foreach (var (genre, button) in genreButtons)
            button.Pressed += () => { _selectedGenre = genre; RefreshDirection(); };
        foreach (var (theme, button) in themeButtons)
            button.Pressed += () => { _selectedTheme = theme; RefreshDirection(); };
        RefreshDirection();
    }

    private List<GameGenre> GetUnlockedGenres()
    {
        var available = _gm.GetNode<TutorialManager>("TutorialManager").GetAvailableGenres();
        return GameInitialUnlocks.StartGenres.Concat(Enum.GetValues<GameGenre>()).Distinct()
            .Where(genre => available.Contains(genre) && GameInitialUnlocks.IsGenreUnlocked(genre, _gm.WorldTechnology)).ToList();
    }

    private List<GameTheme> GetUnlockedThemes()
    {
        var available = _gm.GetNode<TutorialManager>("TutorialManager").GetAvailableThemes();
        return GameInitialUnlocks.StartThemes.Concat(Enum.GetValues<GameTheme>()).Distinct()
            .Where(theme => available.Contains(theme) && GameInitialUnlocks.IsThemeUnlocked(theme, _gm.WorldTechnology)).ToList();
    }

    // ===== Step 1: 立项详情 =====
    private CheckBox _reuseCheck;
    private bool _canReuse;

    internal static string PlanningActionText(bool forward, bool rtl)
    {
        string text = Loc.Tr(forward ? "dev.create_assign" : "dev.back");
        if (!rtl) return text;
        return forward ? text.Replace('→', '←') : text.Replace('←', '→');
    }

    private void RenderStep1_Planning()
    {
        ClearContent();
        _gm.AddWindowGuide(_content, "planning");
        var overview = WorkspaceUi.Card(_content, WorkspaceUi.Soft);
        WorkspaceUi.Heading(overview, Loc.Tr("workui.project.plan"),
            Loc.TrF("dev.selected", StoreprodText.GenreName(_selectedGenre.Value), StoreprodText.ThemeName(_selectedTheme.Value)));

        string themeName = _selectedTheme.Value.Name();
        if (_defaultNameTheme != themeName || _defaultName == null || _devMgr.Projects.Any(p => p.Name == _defaultName))
        {
            var usedNames = _devMgr.Projects.Concat(_devMgr.CompletedProjects).Select(project => project.Name).ToHashSet(StringComparer.Ordinal);
            string sequelName = _explicitSequelSource == null ? null : GameTitles.EditionName(GameTitles.DisplayName(_explicitSequelSource), "2");
            _defaultName = sequelName != null && !usedNames.Contains(sequelName) ? sequelName : GameTitles.Unique(_selectedTheme.Value, usedNames);
            _defaultNameTheme = themeName;
        }
        var nameRow = WorkspaceUi.Stack(UiTheme.Metric("gap_tight"));
        nameRow.AddChild(MakeLabel(PlaytestText.Get("plan.name"), 14, Theme.TextPrimary));
        var nameInput = new LineEdit { Name = "ProjectName", Text = _projectName ?? _defaultName, PlaceholderText = _defaultName,
            MaxLength = GameTitles.MaxProjectNameLength, TooltipText = Loc.TrF("development.post.name_limit", GameTitles.MaxProjectNameLength), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        nameInput.TextChanged += value => _projectName = value;
        nameRow.AddChild(nameInput);
        void StyleInput(LineEdit input)
        {
            var style = Theme.Panel(Theme.BgInput, Theme.BorderSubtle, 5, 1);
            style.ContentMarginLeft = style.ContentMarginRight = S(8);
            style.ContentMarginTop = style.ContentMarginBottom = S(4);
            input.AddThemeStyleboxOverride("normal", style);
            input.AddThemeColorOverride("font_color", Theme.TextPrimary);
            input.AddThemeColorOverride("caret_color", Theme.AccentDark);
            input.AddThemeColorOverride("font_placeholder_color", Theme.TextSecondary);
        }
        StyleInput(nameInput);
        overview.AddChild(nameRow);
        var leadershipBody = WorkspaceUi.Stack();
        _content.AddChild(leadershipBody);

        var columns = new BoxContainer { Name = "PlanningColumns", Vertical = true };
        columns.AddThemeConstantOverride("separation", (int)S(14));
        _content.AddChild(columns);
        VBoxContainer Card(string title)
        {
            var box = WorkspaceUi.Card(columns);
            ((Control)box.GetParent()).SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
            box.AddChild(WorkspaceUi.Text(title, 17));
            return box;
        }
        var production = Card(PlaytestText.Get("plan.production"));
        var business = Card(PlaytestText.Get("plan.business"));


        var hardwareSection = WorkspaceUi.Stack();
        production.AddChild(hardwareSection);

        // 复用前作代码
        _canReuse = false;
        if (_devMgr.CompletedProjects.Count > 0)
        {
            foreach (var p in _devMgr.CompletedProjects)
                if (p.Genre == _selectedGenre!.Value || p.Theme == _selectedTheme!.Value)
                { _canReuse = true; break; }
        }
        if (_canReuse)
        {
            _reuseCheck = new CheckBox { Text = Loc.Tr("dev.reuse_code") };
            _reuseCheck.AddThemeFontSizeOverride("font_size", 12);
            Theme.StyleToggle(_reuseCheck);
            _reuseCheck.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            production.AddChild(_reuseCheck);
        }

        if (_gm.F18NetworkGamesAvailable)
        {
            var online = new CheckBox { Name = "OnlineServices", Text = Loc.Tr("dev.online_option"),
                TooltipText = Loc.Tr("dev.online_hint"), ButtonPressed = _onlineServices };
            Theme.StyleToggle(online);
            online.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            online.Toggled += enabled => { _onlineServices = enabled; _hardware.RefreshBudget(); };
            production.AddChild(online);
        }
        else _onlineServices = false;

        // 基础工期
        var monthsRow = new HBoxContainer();
        monthsRow.AddChild(MakeLabel(Loc.Tr("development.scale.base_months"), 14, Theme.TextPrimary));
        var monthsSpin = new SpinBox { MinValue = 1, MaxValue = Mathf.Max(60, _selectedMonths), Value = _selectedMonths };
        GameManager.StyleBusinessNumber(monthsSpin);

        monthsRow.AddChild(monthsSpin);
        production.AddChild(monthsRow);

        // 宣发策略
        var mktRow = WorkspaceUi.Actions();
        mktRow.AddChild(MakeLabel(Loc.Tr("devpop.marketing"), 14, Theme.TextPrimary));
        var mktOpt = new OptionButton();
        GameManager.StyleBusinessPicker(mktOpt);
        foreach (MarketingStrategy m in System.Enum.GetValues<MarketingStrategy>())
            mktOpt.AddItem(m.Name());
        mktOpt.Selected = (int)_selectedMkt;
        mktOpt.ItemSelected += (long i) => _selectedMkt = (MarketingStrategy)i;
        mktRow.AddChild(mktOpt);
        business.AddChild(mktRow);

        // 预算（输入框）
        var budgetRow = WorkspaceUi.Stack(UiTheme.Metric("gap_tight"));
        budgetRow.AddChild(WorkspaceUi.Text(Loc.Tr("devpop.mkt_budget"), 14));
        var budgetInput = new LineEdit { Name = "MarketingBudget", AccessibilityName = Loc.Tr("devpop.mkt_budget"), Text = _selectedBudget.ToString(CultureInfo.InvariantCulture),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var budgetHint = WorkspaceUi.Text("");
        budgetHint.Name = "MarketingBudgetHint";
        StyleInput(budgetInput);
        budgetRow.AddChild(budgetInput);
        budgetRow.AddChild(budgetHint);
        business.AddChild(budgetRow);

        // ── 项目规模滑块 ──
        var scaleRow = new HBoxContainer();
        var scaleSlider = new HSlider { Name = "ProjectScaleSlider", MinValue = 0, MaxValue = 100, Step = 1, Value = Mathf.RoundToInt(_selectedScale * 100), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new(S(100), S(16)) };
        var scaleLabel = WorkspaceUi.HintText(Loc.TrF("devpop.scale_only", scaleSlider.Value), Loc.Tr("tut.tooltip.scale"), 14, Theme.TextPrimary);
        scaleLabel.AutowrapMode = TextServer.AutowrapMode.Off;
        scaleRow.AddChild(scaleLabel);
        scaleSlider.AccessibilityName = Loc.Tr("development.scale.label");
        scaleRow.AddChild(scaleSlider);
        production.AddChild(scaleRow);
        var scaleReason = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        scaleReason.Name = "ProjectScaleReason";
        production.AddChild(scaleReason);

        // ── IP名称（留空=新IP） ──
        var ipRow = WorkspaceUi.Stack(UiTheme.Metric("gap_tight"));
        ipRow.AddChild(MakeLabel(Loc.Tr("devpop.ip_series"), 14, Theme.TextPrimary));
        var ipInput = new LineEdit { Text = _selectedIPName, PlaceholderText = Loc.Tr("dev.ip_placeholder"),
            Editable = _explicitSequelSource == null, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        StyleInput(ipInput);
        ipRow.AddChild(ipInput);
        production.AddChild(ipRow);
        production.AddChild(WorkspaceUi.Text(Loc.Tr(_explicitSequelSource == null ? "devpop.ip_hint" : "development.project.sequel_ip"), 13, WorkspaceUi.Muted));
        var developmentNote = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        production.AddChild(developmentNote);
        var sequelTerms = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        production.AddChild(sequelTerms);
        var cashFloor = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        production.AddChild(cashFloor);
        GameProject ReadSequelSource() => _explicitSequelSource;

        // ── 付费模式 ──
        var priceRow = WorkspaceUi.Actions();
        priceRow.AddChild(MakeLabel(Loc.Tr("dev.price_model") + ":", 14, Theme.TextPrimary));
        var priceOpt = new OptionButton();
        GameManager.StyleBusinessPicker(priceOpt);
        priceOpt.AddItem(Loc.Tr("dev.buy_to_play"));
        if (_gm.EraFreeToPlay) priceOpt.AddItem(Loc.Tr("dev.free_play"));
        else _selectedPrice = PriceModel.BuyToPlay;
        priceOpt.Selected = _selectedPrice == PriceModel.BuyToPlay ? 0 : 1;
        priceRow.AddChild(priceOpt);
        business.AddChild(priceRow);

        var custRow = WorkspaceUi.Actions();
        custRow.AddChild(MakeLabel(Loc.Tr("dev.custom_price"), 14));
        float Recommended() => MathF.Round(ProductPricing.GameRecommendation(_selectedScale), MidpointRounding.AwayFromZero);
        var priceSpin = new SpinBox { Name = "GamePrice", MinValue = ProductPricing.Min, MaxValue = ProductPricing.Max, Value = _selectedCustomPrice < 0 ? Recommended() : _selectedCustomPrice, Step = ProductPricing.Step };
        GameManager.StyleBusinessNumber(priceSpin);
        priceSpin.CustomMinimumSize = new(S(110), priceSpin.CustomMinimumSize.Y);
        priceSpin.TooltipText = Loc.Tr("review.pricing_hint");
        priceSpin.GetLineEdit().TooltipText = priceSpin.TooltipText;
        priceSpin.ValueChanged += v => _selectedCustomPrice = ProductPricing.Round(v);
        custRow.AddChild(priceSpin);
        var priceNote = MakeLabel(PlaytestText.Get("price", Recommended()), 12, Theme.TextSecondary);
        var components = new List<string>();
        ConsumerAppealDesk appeal = null;
        void DisplayScale(double percent)
        {
            if (!scaleSlider.Editable) { scaleLabel.Text = Loc.Tr("development.scale.unavailable"); return; }
            _selectedScale = (float)percent / 100f;
            scaleLabel.Text = Loc.TrF("devpop.scale_only", percent);
            priceNote.Text = PlaytestText.Get("price", Recommended());
            if (_selectedCustomPrice < 0) priceSpin.SetValueNoSignal(Recommended());
            RefreshAppeal();
        }
        custRow.AddChild(priceNote);
        business.AddChild(custRow);
        var adRow = new HBoxContainer();
        var adLabel = MakeLabel(Loc.Tr("dev.ad_intensity") + $" {_selectedAdIntensity * 100:F0}%", 14);
        adRow.AddChild(adLabel);
        var adSlider = new HSlider { MinValue = 0, MaxValue = 1, Step = 0.05, Value = _selectedAdIntensity, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        adSlider.ValueChanged += v => { _selectedAdIntensity = (float)v; adLabel.Text = Loc.Tr("dev.ad_intensity") + $" {_selectedAdIntensity * 100:F0}%"; };
        adRow.AddChild(adSlider);
        business.AddChild(adRow);
        var priceHint = MakeLabel("", 11, Theme.TextSecondary);
        priceHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        business.AddChild(priceHint);
        appeal = new ConsumerAppealDesk(_gm, business, "ReleaseAppeal");
        void RefreshAppeal() => appeal?.Update(_selectedGenre.Value, _selectedTheme.Value,
            _selectedPrice == PriceModel.Free ? 0 : ProductPricing.Round(priceSpin.Value),
            DevMenu.EstimateWizardQuality(_gm, _devMgr, _selectedGenre.Value, _selectedTheme.Value, _selectedScale, components),
            free: _selectedPrice == PriceModel.Free);
        priceSpin.ValueChanged += _ => RefreshAppeal();
        void ShowPriceFields()
        {
            bool paid = _selectedPrice == PriceModel.BuyToPlay;
            custRow.Visible = paid;
            adRow.Visible = !paid;
            priceHint.Text = paid ? ProductPricing.RangeHint : Loc.Tr("dev.ad_hint");
            RefreshAppeal();
        }
        priceOpt.ItemSelected += i => { _selectedPrice = i == 0 ? PriceModel.BuyToPlay : PriceModel.Free; ShowPriceFields(); };
        ShowPriceFields();

        var allocationSection = WorkspaceUi.Stack(5);
        production.AddChild(allocationSection);

        var footer = WorkspaceUi.Stack(UiTheme.Metric("gap_tight"));
        _planFooter = footer;
        var btnRow = new HBoxContainer();
        var backBtn = MakeBtn(PlanningActionText(forward: false, rtl: _panel.IsLayoutRtl()), 100, 36);
        backBtn.Pressed += () => { RenderStep0_SelectProject(); };
        btnRow.AddChild(backBtn);

        var createBtn = MakeBtn(PlanningActionText(forward: true, rtl: _panel.IsLayoutRtl()), 180, 36);
        createBtn.Name = "PlanningNext";
        WorkspaceUi.ButtonStyle(createBtn, primary: true);
        var budgetNote = WorkspaceUi.Text("");
        budgetNote.Name = "ProjectUpfrontCost";
        footer.AddChild(budgetNote);
        var reviewHardware = DesignBlueprintPanel.ReviewButton(_hardware.Reveal);
        footer.AddChild(reviewHardware);
        footer.AddChild(btnRow);
        btnRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore });
        var engineChoice = AddEngineChoice(production, out var engines);
        bool submitting = false;
        (long Development, long SigningFee, long Marketing, double Scale, float? CalendarMonths) shownTerms = default;
        void UpdateCost()
        {
            var source = ReadSequelSource();
            _selectedMonths = (float)monthsSpin.Value;
            var scope = RefreshProjectScale(_devMgr, scaleSlider, scaleReason, budgetInput, budgetHint, _selectedMonths, source, _hardware.Blueprint,
                out long budget, out string budgetError, (scale, team) => _devMgr.ScopeForecastProject(_selectedMonths, scale, team,
                    _allocation.Shares(), _selectedGenre!.Value, _selectedTheme!.Value, _selectedPlatform, ReadEngine(), components.ToArray(), _hardware.Blueprint, source));
            DisplayScale(scaleSlider.Value);
            bool scaleAllowed = budgetError == null && scope.CanStart;
            var quote = scaleAllowed ? scope.Economics : default;
            shownTerms = (quote.ContractValue, quote.SigningFee, budget, scaleSlider.Value, scope.CalendarMonths);
            developmentNote.Visible = quote.Generation > 0 && quote.SigningFee > 0;
            if (developmentNote.Visible) developmentNote.Text = quote.Breakdown();
            sequelTerms.Visible = source != null && scaleAllowed;
            if (sequelTerms.Visible)
                sequelTerms.Text = GameTitles.DisplayName(source) + " · " +
                    (scope.CalendarMonths is float months ? Loc.TrF("development.project.followup_quote", quote.SigningFee, months) :
                        GameProductionForecast.Duration(null));
            decimal upfront = (decimal)budget + quote.SigningFee;
            cashFloor.Visible = scaleAllowed && upfront <= long.MaxValue && _gm.ProducerChoiceAvailable;
            if (cashFloor.Visible) cashFloor.Text = _gm.ProducerCashForecast((long)upfront);
            bool hasRights = _gm.HasFranchiseGameRights(source, _selectedIPName);
            if (budgetError == null) _selectedBudget = budget;
            reviewHardware.Visible = !_hardware.CanSubmit;
            reviewHardware.TooltipText = _hardware.StatusText;
            budgetNote.Visible = !hasRights || _hardware.CanSubmit || !scaleAllowed || !_allocation.IsComplete || !_design.IsComplete;
            createBtn.Disabled = submitting || !hasRights || !scaleAllowed || !_allocation.IsComplete || !_design.IsComplete || !_hardware.CanSubmit;
            budgetNote.Text = !hasRights ? Loc.Tr("industry.catalogue.managed") : budgetError != null ? budgetError : !scaleAllowed ? Loc.Tr("development.scale.no_fit")
                : !_allocation.IsComplete ? _allocation.StatusText : !_design.IsComplete ? _design.StatusText
                : !_hardware.CanSubmit ? _hardware.StatusText
                : upfront == 0 && quote.ContractValue == 0 ? PlaytestText.Get("plan.free", _res.Money)
                : Loc.TrF("development.scale.upfront", upfront, quote.SigningFee, budget, quote.ContractValue);
            budgetNote.AddThemeColorOverride("font_color", hasRights && scaleAllowed && _allocation.IsComplete && _design.IsComplete && _hardware.CanSubmit ? Theme.TextPrimary : Theme.Danger);
        }
        if (engineChoice != null && string.IsNullOrEmpty(engineChoice.TooltipText)) engineChoice.TooltipText = Loc.Tr("tut.tooltip.engine");
        AddComponentChoices(production, components, () => { _hardware.RefreshBudget(); UpdateCost(); });
        GameEngine ReadEngine()
        {
            int index = engineChoice.GetSelectedId();
            return index >= 0 && index < engines.Length ? engines[index] : null;
        }
        _hardware.AddTo(hardwareSection, _scroll, _selectedPlatform, _devMgr.PlatformAvailable, p => _selectedPlatform = p, UpdateCost,
            components, engine: ReadEngine, online: () => _onlineServices);
        engineChoice.ItemSelected += _ => { _hardware.RefreshBudget(); UpdateCost(); };
        _allocation.AddControls(allocationSection, UpdateCost);
        _design.AddControls(business, UpdateCost);
        var philosophyChoice = AddPhilosophyChoice(business);
        var strategyChoice = AddSequelStrategyChoice(business);
        void RefreshStrategyChoice() => strategyChoice.Visible = ReadSequelSource() != null;
        ipInput.TextChanged += _ => RefreshStrategyChoice();
        RefreshStrategyChoice();

        var scroll = _scroll;
        var productionCard = production.GetParent<Control>();
        var businessCard = business.GetParent<Control>();
        Team RecommendedCrew() => _teamMgr.OrderByDefaultTeams(DefaultTeamWorkKind.Sequel, _gm.Automation,
            _teamMgr.Teams.Where(t => t.Members.Count > 0 && _devMgr.CanTakeProject(t))).FirstOrDefault();
        Team proposed = null;
        Label brief = null;
        void LeadershipPanel()
        {
            WorkspaceUi.Clear(leadershipBody);
            _leadership.AddMode(leadershipBody, LeadershipPanel);
            columns.Visible = !_leadership.Delegated;
            createBtn.Text = _leadership.Delegated ? ProjectLeadership.Approve : PlanningActionText(true, _panel.IsLayoutRtl());
            if (!_leadership.Delegated) return;
            proposed = RecommendedCrew();
            brief = WorkspaceUi.Text(_leadership.Brief(proposed, _onlineServices), 13);
            leadershipBody.AddChild(brief);
            leadershipBody.AddChild(WorkspaceUi.ActionButton(Loc.Tr("career.leads"), () => _leadership.Edit(_gm, proposed, _onlineServices, brief)));
            _leadership.AddPermit(leadershipBody, _gm);
            var details = WorkspaceUi.ActionButton(Loc.UiText("查看或调整制作方案", "Review production details"), () => columns.Visible = !columns.Visible);
            leadershipBody.AddChild(details);
        }
        LeadershipPanel();
        void ReflowColumns()
        {
            // Reserve the vertical scrollbar in either layout so changing rows cannot flip the breakpoint back.
            float available = scroll.Size.X - scroll.GetVScrollBar().GetCombinedMinimumSize().X
                - scroll.GetThemeStylebox("panel").GetMinimumSize().X;
            float minWidth = Mathf.Max(S(350), productionCard.GetCombinedMinimumSize().X)
                + Mathf.Max(S(350), businessCard.GetCombinedMinimumSize().X) + columns.GetThemeConstant("separation");
            columns.Vertical = available < minWidth;
        }
        scroll.Resized += ReflowColumns;
        productionCard.MinimumSizeChanged += ReflowColumns;
        businessCard.MinimumSizeChanged += ReflowColumns;
        columns.TreeExiting += () => scroll.Resized -= ReflowColumns;
        ReflowColumns();
        monthsSpin.ValueChanged += _ => UpdateCost();
        ipInput.TextChanged += value => { _selectedIPName = value.Trim(); UpdateCost(); };
        budgetInput.TextChanged += _ => UpdateCost();
        scaleSlider.ValueChanged += _ => UpdateCost();
        WatchProjectScale(scaleSlider, UpdateCost);
        UpdateCost();
        createBtn.Pressed += () =>
        {
            if (submitting) return;
            var accepted = shownTerms;
            _hardware.RefreshBudget();
            UpdateCost();
            if (createBtn.Disabled || accepted != shownTerms) return;
            if (_leadership.Delegated)
            {
                var current = RecommendedCrew();
                string summary = _leadership.Brief(current, _onlineServices);
                if (current == null || current != proposed || brief.Text != summary)
                {
                    proposed = current;
                    brief.Text = summary;
                    return;
                }
            }
            submitting = createBtn.Disabled = true;
            var proj = _devMgr.CreateProject(
                true, string.IsNullOrWhiteSpace(nameInput.Text) ? _defaultName : nameInput.Text.Trim(),
                _selectedGenre!.Value, _selectedTheme!.Value, _selectedPlatform,
                _selectedMonths, _selectedMkt, _selectedBudget,
                _selectedScale, _selectedPrice, _selectedAdIntensity,
                componentIds: components, selectedEngine: ReadEngine(),
                ipName: _selectedIPName, philosophy: (DesignPhilosophy)philosophyChoice.GetSelectedId(),
                sequelStrat: strategyChoice.Visible ? (SequelStrategy)strategyChoice.GetSelectedId() : SequelStrategy.Cautious,
                budgetGraphics: _allocation[0], budgetAudio: _allocation[1], budgetGameplay: _allocation[2],
                customPrice: _selectedPrice == PriceModel.BuyToPlay ? ProductPricing.Round(priceSpin.Value) : -1,
                designProfile: _design.Shares(), onlineServices: _onlineServices, sequelSource: ReadSequelSource(),
                blueprint: _hardware.Blueprint, quotedDevelopment: accepted.Development);
            if (proj != null)
            {
                if (_canReuse && _reuseCheck != null && _reuseCheck.ButtonPressed)
                {
                    _debtMgr.ApplyCodeReuse(proj);
                    _gm.RegisterIndustryCrisisProject(proj);
                }
                proj.ReleaseEvidence.RandomTitle = _explicitSequelSource == null && (string.IsNullOrWhiteSpace(nameInput.Text) || _projectName == null);
                _hardware = new DesignBlueprintPanel();
                _onlineServices = false;
                _selectedBudget = 0;
                _currentProj = proj;
                if (_gm.CanEditProducer(proj)) _gm.SetProducer(proj, _leadership.Delegated ? _leadership.Permit : 0);
                if (_leadership.Delegated && proposed != null && _devMgr.StartDevelopment(proj, proposed))
                {
                    _leadership.Appoint(proj, proposed);
                    ShowProjectStatus(proj);
                }
                else RenderStep2_AssignTeam();
            }
            else { submitting = false; UpdateCost(); }
        };
        createBtn.AddThemeColorOverride("font_disabled_color", Theme.TextSecondary);
        btnRow.AddChild(createBtn);
        _panel.AddChild(footer);
        footer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        footer.OffsetLeft = S(20);
        footer.OffsetRight = -S(20);
        footer.GrowVertical = Control.GrowDirection.Begin;
        footer.OffsetBottom = -S(15);
        float createWidth = createBtn.GetCombinedMinimumSize().X;
        createBtn.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        void ReserveFooter()
        {
            createBtn.CustomMinimumSize = new(Mathf.Min(createWidth, footer.Size.X * .62f), S(36));
            footer.OffsetTop = footer.OffsetBottom - footer.GetCombinedMinimumSize().Y;
            scroll.OffsetBottom = footer.OffsetTop - S(9);
        }
        footer.MinimumSizeChanged += ReserveFooter;
        footer.Resized += ReserveFooter;
        ReserveFooter();
    }

    // ===== Step 2: 分配团队 =====
    /// <summary>从项目面板直接跳转到团队分配</summary>
    public void ShowAssignTeam(GameProject targetProj)
    {
        Show();
        _currentProj = targetProj;
        _readOnly = true;
        RenderStep2_AssignTeam();
    }

    public void RenderStep2_AssignTeam()
    {
        _statusTimer?.Stop();
        ClearContent();
        _gm.RegisterLesson(_content, "project_team", "manual.teams");
        var project = _currentProj ?? _devMgr.Projects.FirstOrDefault(proj => proj.Phase == DevPhase.Planning);
        var overview = WorkspaceUi.Card(_content, WorkspaceUi.Soft);
        WorkspaceUi.Heading(overview, Loc.Tr("dev.assign_team"), project?.Name);
        var workKind = GameManager.DefaultTeamWorkKindForProject(project) ?? DefaultTeamWorkKind.NewGame;
        var teams = _teamMgr.OrderByDefaultTeams(workKind, _gm.Automation,
            _teamMgr.Teams.Where(team => team.Members.Count > 0), _devMgr.CanTakeProject).ToArray();
        if (!teams.Any(_devMgr.CanTakeProject))
            WorkspaceUi.Card(_content).AddChild(WorkspaceUi.Text(Loc.Tr("dev.no_idle_team"), 14, WorkspaceUi.Warn));
        foreach (var team in teams)
        {
            bool available = _devMgr.CanTakeProject(team);
            var entry = WorkspaceUi.Card(_content);
            entry.AddChild(WorkspaceUi.Text(Loc.TrF("dev.team_row", team.Name, team.Members.Count), 16));
            if (!available) entry.AddChild(WorkspaceUi.Text(TeamManager.BusyTeamStatus(team), 13, WorkspaceUi.Warn));
            else if (project != null) entry.AddChild(WorkspaceUi.Text(GameProductionForecast.Duration(_devMgr.ForecastRemainingMonths(project, team)), 13));
            foreach (var employee in team.Members)
            {
                string skills = string.Join("   ·   ", employee.Skills.Select(skill => $"{skill.Key.Name()} Lv.{skill.Value.Level}"));
                entry.AddChild(WorkspaceUi.Text($"{employee.DisplayName}   {skills}", 13, WorkspaceUi.Muted));
            }
            if (team.Planner is { } planner)
                entry.AddChild(WorkspaceUi.Text(Loc.TrF("stage_plan.team_named", planner.DisplayName, planner.PlanningLevel), 13, WorkspaceUi.Accent));
            var assign = WorkspaceUi.ActionButton(Loc.Tr("dev.assign_dev"), () =>
            {
                if (project != null && AssignCrew(project, team)) RenderStep3_Status();
                else RenderStep2_AssignTeam();
            }, primary: true);
            assign.Disabled = !available || project == null;
            assign.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            assign.Name = "AssignProjectTeam";
            entry.AddChild(assign);
            entry.MoveChild(assign, 2);
        }
        AddMandateReview(project, RenderStep2_AssignTeam);
        if (project?.Phase == DevPhase.Planning)
            _gm.AddProducerPermit(_content, project, () => ShowProjectStatus(project));
        if (project?.Phase == DevPhase.Planning) _gm.RenderExtensionPanels("project", _content, project);
        if (project != null && (project.Phase == DevPhase.Planning || GameDevManager.CanChangeCrew(project)))
            AddCrewControls(project);
        var back = WorkspaceUi.ActionButton(Loc.Tr("dev.back"), () => {
            if (GameDevManager.CanChangeCrew(project)) RenderStep3_Status();
            else { Close(); _gm.RefreshHUD(); }
        });
        back.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        _content.AddChild(back);
    }

    private bool AssignCrew(GameProject project, Team team) => project.Phase == DevPhase.Planning
        ? _devMgr.StartDevelopment(project, team) : _devMgr.HandOverProject(project, team);

    private void AddCrewControls(GameProject project)
    {
        var owner = _teamMgr.Teams.Find(t => t.CurrentProject == project && t.Task == TeamTask.DevelopGame);
        var card = WorkspaceUi.Card(_content);
        WorkspaceUi.Heading(card, Loc.Tr("crew.members"), Loc.Tr("crew.hint"));
        foreach (var member in owner?.Members.ToArray() ?? Array.Empty<Employee>())
            card.AddChild(WorkspaceUi.ActionButton(Loc.TrF("crew.remove", member.DisplayName), () => {
                if (GameDevManager.CanChangeCrew(project) && owner.CurrentProject == project)
                    _teamMgr.RemoveFromTeam(owner, member);
                RenderStep2_AssignTeam();
            }));
        foreach (var member in Staff.Employees.Where(e => owner?.Members.Contains(e) != true))
        {
            var source = _teamMgr.Teams.Find(t => t.Members.Contains(member));
            string caption = source == null ? Loc.TrF("crew.add", member.DisplayName) : Loc.TrF("crew.transfer", member.DisplayName, source.Name);
            card.AddChild(WorkspaceUi.ActionButton(caption, () => {
                if (!_devMgr.Projects.Contains(project) || !Staff.Employees.Contains(member) ||
                    source != _teamMgr.Teams.Find(t => t.Members.Contains(member)) ||
                    !(project.Phase == DevPhase.Planning || GameDevManager.CanChangeCrew(project)))
                { RenderStep3_Status(); return; }
                var current = _teamMgr.Teams.Find(t => t.CurrentProject == project && t.Task == TeamTask.DevelopGame);
                if (current != null) _teamMgr.AddToTeam(current, member);
                else
                {
                    int number = 1;
                    string name;
                    do { name = Loc.TrF("ui.team_fmt", number++); } while (_teamMgr.Teams.Any(t => t.Name == name));
                    var team = _teamMgr.CreateTeam(name, new() { member }, member);
                    if (!AssignCrew(project, team)) _teamMgr.DisbandTeam(team);
                }
                RenderStep2_AssignTeam();
            }));
        }
    }

    private static string ReviewReasons(TechReviewReason flags)
    {
        var lines = new List<string>();
        void Add(TechReviewReason flag, string zh, string en)
        {
            if ((flags & flag) != 0) lines.Add(Loc.UiText(zh, en));
        }
        Add(TechReviewReason.LeaderUnavailable, "负责人缺席", "Lead unavailable");
        Add(TechReviewReason.Budget, "预算超限", "Over budget");
        Add(TechReviewReason.Deadline, "工期超限", "Deadline at risk");
        Add(TechReviewReason.Coverage, "覆盖率不足", "Insufficient coverage");
        Add(TechReviewReason.Languages, "语言数量超限", "Too many languages");
        Add(TechReviewReason.PortCost, "移植费超限", "Porting over budget");
        Add(TechReviewReason.Risk, "风险超限", "Excess risk");
        Add(TechReviewReason.Technology, "技术条件变化", "Technology changed");
        Add(TechReviewReason.RequirementsChanged, "需求变化", "Requirements changed");
        return string.Join(" · ", lines);
    }

    private void AddMandateReview(GameProject project, Action refresh)
    {
        if (project == null || project.IsReleased) return;
        var review = TechnicalAuthorization.Review(_gm, project);
        if (review.State == TechMandateState.Inactive) return;
        bool pending = review.State == TechMandateState.ReviewRequired;
        bool direct = review.State == TechMandateState.Direct;
        var card = WorkspaceUi.Card(_content, WorkspaceUi.Soft, pending ? WorkspaceUi.Warn : WorkspaceUi.Accent);
        WorkspaceUi.Heading(card, pending ? Loc.UiText("重大风险请示", "Decision required") :
            Loc.UiText("技术授权", "Technology mandate"), project.Name);
        if (direct)
        {
            card.AddChild(WorkspaceUi.Text(ProjectLeadership.Direct));
            return;
        }
        var leaders = TechnicalAuthorization.Leaders(project);
        var lead = leaders.FirstOrDefault(e => e.Id == review.LeaderId);
        card.AddChild(WorkspaceUi.Text(TechMandateUi.Format("技术负责人 · {0}", "Technical lead · {0}",
            lead?.DisplayName ?? Loc.UiText("待任命", "Vacant")), 14));
        if (double.IsFinite(review.EstimatedMonths) && review.EstimatedMonths > 0)
            card.AddChild(WorkspaceUi.Text(TechMandateUi.Format("预计工期 {0:0.#} 个月", "Estimated duration {0:0.#} months", review.EstimatedMonths), 13));
        if (review.Reason != TechReviewReason.None)
            card.AddChild(WorkspaceUi.Text(ReviewReasons(review.Reason), 14, WorkspaceUi.Warn));
        var error = WorkspaceUi.Text("", 13, WorkspaceUi.Warn);
        void Decide(Func<bool> action, Label feedback)
        {
            if (!_devMgr.Projects.Contains(project) || project.IsReleased || !action())
            {
                feedback.Text = Loc.UiText("未获批准。请核对人员、技术条件与授权上限。",
                    "Not approved. Check staffing, technology and mandate limits.");
                return;
            }
            refresh();
        }
        var others = leaders.Where(e => e.Id != review.LeaderId).ToArray();
        if (others.Length > 0)
        {
            var label = Loc.UiText("更换技术负责人", "Replace technical lead");
            var picker = new OptionButton { FitToLongestItem = false, ClipText = true, AccessibilityName = label };
            GameManager.StyleBusinessPicker(picker);
            foreach (var person in others) picker.AddItem(person.DisplayName);
            card.AddChild(picker);
            card.AddChild(WorkspaceUi.ActionButton(label, () =>
                Decide(() => picker.Selected >= 0 && TechnicalAuthorization.ReplaceLeader(_gm, project, others[picker.Selected].Id), error)));
        }
        var options = WorkspaceUi.Actions();
        card.AddChild(options);
        var terms = WorkspaceUi.Stack();
        terms.Visible = pending;
        options.AddChild(WorkspaceUi.ActionButton(Loc.UiText("重议授权条件", "Renegotiate terms"), () => terms.Visible = !terms.Visible));
        options.AddChild(WorkspaceUi.ActionButton(Loc.UiText("亲自接管技术", "Take over technology"),
            () => Decide(() => TechnicalAuthorization.TakeOver(_gm, project), error), caution: true));
        card.AddChild(error);
        card.AddChild(terms);
        TechMandateUi.Editor(terms, TechnicalAuthorization.ProjectPolicy(project), Loc.UiText("复核并批准", "Review and approve"),
            (policy, feedback) => Decide(() => TechnicalAuthorization.Reapprove(_gm, project, policy), feedback));
    }

    // ===== Step 3: 项目状态 =====
    private void RenderStep3_Status()
    {
        WatchProjectStatus();
        ClearContent();
        WorkspaceUi.Heading(_content, Loc.Tr("workui.project.production"));

        var activeProjects = _currentProj != null ? new List<GameProject> { _currentProj } : _devMgr.Projects.FindAll(p => !p.IsReleased);
        var guidedProjects = activeProjects.Where(p => !p.IsReleased && !GameDevManager.IsLightweightFollowup(p)).ToArray();
        if (guidedProjects.Length == 0) _gm.ClearProjectStatusGuide(_panel);
        else _gm.RegisterProjectStatusGuide(_panel, guidedProjects.Any(p =>
            GameDevManager.NeedsPlaytestReview(p) || GameDevManager.IsReleaseCandidate(p)));
        foreach (var project in activeProjects)
        {
            AddMandateReview(project, RenderStep3_Status);
            _gm.AddProducerPermit(_content, project, () =>
            {
                if (project.Phase == DevPhase.Planning && !_gm.IsManaged(project))
                {
                    _currentProj = project;
                    RenderStep2_AssignTeam();
                }
                else RenderStep3_Status();
            });
            if (GameDevManager.IsLightweightFollowup(project)) RenderFollowupStatus(project);
            else if (_readOnly) RenderReadOnlySpec(project);
            else RenderActiveProjectPanel(project);
            AddDevelopmentAllocation(project);
        }

        if (activeProjects.Count == 0)
            _content.AddChild(MakeLabel(Loc.Tr("dev.no_active"), 14, Theme.TextSecondary));

        var closeBtn = MakeBtn(Loc.Tr("dev.close"), 100, 36);
        closeBtn.Pressed += () => Close();
        _content.AddChild(closeBtn);
    }

    private void RenderFollowupStatus(GameProject project)
    {
        string phase = project.IsReleased ? Loc.Tr("development.project.delivered") : project.Phase == DevPhase.Developing
            ? Loc.TrF("dev.dev_progress", project.DevProgress * 100) : project.Phase.Name();
        AddProjectOverview(project, phase, Loc.Tr("development.project.followup_flow"));
        var outcome = WorkspaceUi.Card(_content);
        if (_teamMgr.Teams.Any(t => t.CurrentProject == project))
            _content.AddChild(WorkspaceUi.ActionButton(Loc.Tr("career.leads"), () => _gm.OpenGameLeads(project)));
        WorkspaceUi.Heading(outcome, Loc.Tr("development.project.followup_effect"), GameManager.FollowupEffect(project.PostRelease));
        if (GameDevManager.IsReleaseCandidate(project))
        {
            if (_devMgr.CanReleaseNow(project))
                outcome.AddChild(WorkspaceUi.ActionButton(Loc.Tr("development.project.deliver"), () =>
                {
                    _devMgr.ReleaseGameDirect(project);
                    RenderStep3_Status();
                }, primary: true));
            else outcome.AddChild(WorkspaceUi.Text(PlaytestText.Get(_devMgr.ReleaseBlockReason(project)), 13, WorkspaceUi.Warn));
        }
    }

    /// ── 只读参数一览（进度查看入口）──
    private void AddPerformanceMeters(Container parent, GameProject project, int fontSize, bool showBar = false)
    {
        static Color GaugeColor(bool danger, bool warning) => danger ? new Color(.9f, .1f, .1f) :
            warning ? new Color(.9f, .6f, .1f) : new Color(.2f, .65f, .3f);
        if (project.PlatformTarget is { } machine) parent.AddChild(WorkspaceUi.Text(_gm.TargetSpecs(machine), fontSize));
        float ramRatio = project.PlatformMemoryLimit > 0 ? project.MemoryUsage / project.PlatformMemoryLimit : 0;
        Color ramColor = GaugeColor(project.MemoryOverLimit, ramRatio > .8f);
        parent.AddChild(WorkspaceUi.Text(project.MemoryGaugeText(), fontSize, ramColor));
        if (showBar)
        {
            var bar = new ProgressBar { MaxValue = 150, Value = ramRatio * 100, ShowPercentage = false,
                CustomMinimumSize = new(0, S(10)), MouseFilter = Control.MouseFilterEnum.Ignore };
            bar.AddThemeStyleboxOverride("background", Theme.Panel(new Color("e2d8cf"), null, 3));
            bar.AddThemeStyleboxOverride("fill", Theme.Panel(ramColor, null, 3));
            parent.AddChild(bar);
        }
        parent.AddChild(WorkspaceUi.Text(StoreprodText.Text("dev.fps_label", project.FpsEstimate, project.PlatformFpsTarget),
            fontSize, GaugeColor(project.FpsBelowTarget, project.FpsNearTarget)));
        float crash = project.CrashRate * 100;
        parent.AddChild(WorkspaceUi.Text(StoreprodText.Text("dev.crash_label", crash), fontSize, GaugeColor(crash > 30, crash > 15)));
        string stress = project.PlatformStressLevel;
        string status = stress switch { "danger" => Loc.Tr("dev.plat_fail"), "warn" => Loc.Tr("dev.plat_warn"), _ => Loc.Tr("dev.plat_ok") };
        parent.AddChild(WorkspaceUi.Text(Loc.TrF("dev.plat_status", project.PlatformTarget?.Name ?? project.Platform.Name(), status),
            fontSize, GaugeColor(stress == "danger", stress == "warn")));
    }

    private void RenderReadOnlySpec(GameProject proj)
    {
        var v = new Color(0.16f, 0.19f, 0.24f); // 值色
        var d = new Color(0.28f, 0.31f, 0.36f); // 次级色
        int fs = 13;

        // 页眉
        string phase = proj.Phase switch
        {
            DevPhase.Developing => Loc.TrF("dev.dev_progress", proj.DevProgress * 100),
            DevPhase.Polishing => Loc.TrF("dev.polish_progress", proj.BugCount),
            _ => proj.Phase.Name()
        };
        AddProjectOverview(proj, phase);

        RenderPlaytestAndRelease(proj);

        // ══ 1. 基本配置 ══
        var basic = WorkspaceUi.Card(_content);
        basic.AddChild(WorkspaceUi.Text(Loc.Tr("dev.ro_basic"), 16));
        basic.AddChild(WorkspaceUi.Text(Loc.TrF("dev.ro_engine", string.IsNullOrEmpty(proj.EngineName) ? Loc.Tr("dev.ro_none") : proj.EngineName), fs, v));
        basic.AddChild(WorkspaceUi.Text(Loc.TrF("dev.ro_platform", proj.Platform.Name()), fs, v));
        basic.AddChild(WorkspaceUi.Text(Loc.Tr(proj.OnlineServices ? "dev.online_on" : "dev.online_off"), fs, v));
        basic.AddChild(WorkspaceUi.Text(Loc.TrF("dev.ro_scale", proj.Scale * 100), fs, v));
        basic.AddChild(WorkspaceUi.Text(Loc.TrF("dev.ro_progress", proj.DevProgress * 100), fs, v));
        float bSum = proj.BudgetGraphics + proj.BudgetAudio + proj.BudgetGameplay;
        if (bSum < 0.01f) bSum = 1f;
        basic.AddChild(WorkspaceUi.Text(Loc.TrF("dev.ro_res_alloc", proj.BudgetGraphics / bSum * 100, proj.BudgetAudio / bSum * 100, proj.BudgetGameplay / bSum * 100), fs, v));

        // ══ 2. 商业化配置 ══
        var monetization = WorkspaceUi.Card(_content);
        monetization.AddChild(WorkspaceUi.Text(Loc.Tr("dev.ro_monet"), 16));
        string priceStr = proj.PriceModel switch
        {
            PriceModel.Free => Loc.Tr("dev.ro_price_free"),
            PriceModel.BuyToPlay => Loc.TrF("dev.ro_price_buy", proj.OriginalListPrice),
            _ => proj.OriginalListPrice.ToString()
        };
        monetization.AddChild(WorkspaceUi.Text(Loc.TrF("dev.ro_price_model", priceStr), fs, v));
        monetization.AddChild(WorkspaceUi.Text(Loc.TrF("dev.ro_ad_intensity", proj.AdIntensity * 100), fs, v));
        monetization.AddChild(WorkspaceUi.Text(Loc.TrF("dev.ro_mkt_strat", proj.Marketing.Name(), proj.MarketingBudget), fs, v));
        monetization.AddChild(WorkspaceUi.Text(proj.PlatformLimitsText(), fs, d));

        // ══ 3. 六大模块进度 ══
        var modules = WorkspaceUi.Card(_content);
        modules.AddChild(WorkspaceUi.Text(Loc.Tr("dev.quad_content"), 16));
        AddModuleBar("core_gameplay", proj.ModuleProgressCore, modules);
        AddModuleBar("visual", proj.ModuleProgressVisual, modules);
        AddModuleBar("audio_design", proj.ModuleProgressAudio, modules);
        AddModuleBar("story_text", proj.ModuleProgressStory, modules);
        AddModuleBar("program_stable", proj.ModuleProgressStability, modules);
        AddModuleBar("online_service", proj.ModuleProgressOnline, modules);
        float est = GameDevManager.PreviewReviewScore(proj);
        string estGrade = est >= 85 ? "A" : est >= 70 ? "B" : est >= 50 ? "C" : "D";
        modules.AddChild(WorkspaceUi.Text(Loc.TrF("dev.est_score", est, estGrade), fs, new Color(0.35f, 0.50f, 0.65f)));

        // ══ 4. 技术指标 ══
        var technical = WorkspaceUi.Card(_content);
        technical.AddChild(WorkspaceUi.Text(Loc.Tr("dev.quad_tech"), 16));
        AddPerformanceMeters(technical, proj, fs);

        // ══ 5. 技术债务 ══
        var risk = WorkspaceUi.Card(_content);
        risk.AddChild(WorkspaceUi.Text(Loc.Tr("dev.quad_risk"), 16));
        Color dt = proj.TechDebt > 50 ? new Color(0.75f, 0.15f, 0.05f) : proj.TechDebt > 30 ? new Color(0.7f, 0.45f, 0.05f) : v;
        risk.AddChild(WorkspaceUi.Text(Loc.TrF("dev.debt_val", proj.TechDebt), fs, dt));
        if (proj.TechDebt > 30)
            risk.AddChild(WorkspaceUi.Text(Loc.TrF("dev.debt_interest", proj.NextMonthBugFromDebt, proj.NextMonthSlowFromDebt * 100), fs, new Color(0.8f, 0.3f, 0.1f)));
        if (proj.TechDebt > 60)
            risk.AddChild(WorkspaceUi.Text(Loc.Tr("dev.spaghetti"), fs, new Color(0.9f, 0.15f, 0.1f)));

        if (proj.Phase == DevPhase.Developing && !proj.IsReleased && proj.TechDebt >= 20 && proj.PartialDebtReduction > 0)
        {
            var refactor = WorkspaceUi.ActionButton(Loc.TrF(proj.TechDebt > 50 ? "dev.refactor_urgent" : "dev.refactor_btn",
                proj.PartialDebtReduction, 1f + proj.TechDebt * .015f), () => {
                if (proj.Phase == DevPhase.Developing && _devMgr.PartialRefactor(proj)) RenderStep3_Status();
            });
            risk.AddChild(refactor);
        }

        // ── 996 冲刺按钮（债务>50解锁）──
        if (proj.Phase == DevPhase.Developing && _debtMgr.LeverageUnlocked)
        {
            bool crunch = _debtMgr.CrunchMode;
            var crunchBtn = new Button
            {
                Text = crunch ? Loc.Tr("debt.crunch_on") : Loc.Tr("debt.crunch_off"),
                Flat = true,
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
                CustomMinimumSize = new(0, 28),
            };
            crunchBtn.AddThemeFontSizeOverride("font_size", 13);
            crunchBtn.AddThemeColorOverride("font_color", crunch ? new Color(1f, 0.3f, 0.3f) : new Color(1f, 0.6f, 0.15f));
            crunchBtn.AddThemeColorOverride("font_hover_color", new Color(1f, 0.2f, 0.2f));
            crunchBtn.Pressed += () =>
            {
                _debtMgr.CrunchMode = !_debtMgr.CrunchMode;
                bool now = _debtMgr.CrunchMode;
                crunchBtn.Text = now ? Loc.Tr("debt.crunch_on") : Loc.Tr("debt.crunch_off");
                crunchBtn.AddThemeColorOverride("font_color", now ? new Color(1f, 0.3f, 0.3f) : new Color(1f, 0.6f, 0.15f));
                _gm.ShowToast(
                    now ? Loc.Tr("debt.crunch_started") : Loc.Tr("debt.crunch_stopped"),
                    now ? Loc.Tr("debt.crunch_started_msg") : Loc.Tr("debt.crunch_stopped_msg"),
                    now ? new Color(0.9f, 0.3f, 0.1f) : new Color(0.3f, 0.7f, 0.3f));
            };
            risk.AddChild(crunchBtn);
            if (crunch)
                risk.AddChild(WorkspaceUi.Text(Loc.TrF("debt.crunch_active", _debtMgr.ActiveCrunchMonths), 11, new Color(0.9f, 0.2f, 0.1f)));
        }

        // ══ 6. 灵感 & 碎片 ══
        var resources = WorkspaceUi.Card(_content);
        resources.AddChild(WorkspaceUi.Text(Loc.Tr("dev.quad_res"), 16));
        resources.AddChild(WorkspaceUi.Text(Loc.TrF("dev.inspire_cost", _res.Inspiration), fs, new Color(0.3f, 0.35f, 0.4f)));
        AddInspirationButtons(resources, proj);
        var storyEvt = _gm.GetNode<StoryEvents>("StoryEvents");
        if (storyEvt != null && storyEvt.Fragments.Count > 0)
            resources.AddChild(WorkspaceUi.Text(Loc.TrF("dev.frag_count", storyEvt.Fragments.Count, storyEvt.Fragments[0].Bonus), fs, new Color(0.7f, 0.3f, 0.6f)));

        // ══ 7. 打磨 / QA / 发售 ══
        if (proj.Phase == DevPhase.Polishing || proj.Phase == DevPhase.Testing || proj.Phase == DevPhase.ReadyToRelease)
        {
            var polishing = WorkspaceUi.Card(_content);
            polishing.AddChild(WorkspaceUi.Text(Loc.Tr("dev.ro_polish"), 16));
            string polName = proj.PolishStrat switch
            {
                PolishStrategy.Standard => Loc.Tr("dev.polish_standard"),
                PolishStrategy.Deep => Loc.Tr("dev.polish_deep"),
                _ => Loc.Tr("dev.polish_extreme")
            };
            polishing.AddChild(WorkspaceUi.Text(Loc.TrF("dev.polish_progress_fmt", proj.PolishMonths, polName), fs, v));

        }

        // ══ 8. 续作 / IP ══
        if (proj.PredecessorScore > 0)
        {
            _content.AddChild(MakeLabel("══ IP " + Loc.Tr("dev.ro_sequel_hdr") + " ══", 13, new Color(0.8f, 0.35f, 0.1f)));
            _content.AddChild(MakeLabel(Loc.TrF("dev.ro_sequel", proj.PredecessorScore, proj.PredecessorSales), fs, new Color(0.8f, 0.35f, 0.1f)));
            string seqName = proj.SequelStrat switch
            {
                SequelStrategy.Cautious => Loc.Tr("devmenu.seq_stable"),
                SequelStrategy.Revolutionary => Loc.Tr("ui.aggressive_title"),
                SequelStrategy.Steady => Loc.Tr("ui.balanced_title"),
                SequelStrategy.Conservative => Loc.Tr("ui.conservative_title"),
                SequelStrategy.Derivative => Loc.Tr("devmenu.seq_spinoff"),
                _ => ""
            };
            _content.AddChild(MakeLabel(Loc.TrF("dev.ro_sequel_strat", seqName), fs, new Color(0.8f, 0.35f, 0.1f)));
        }

        // ══ 9. 开发日志 ══
        if (proj.DevLog.Count > 0)
        {
            _content.AddChild(MakeLabel("══ " + StoreprodText.Text("dev.log_title") + " ══", 11, WorkspaceUi.Muted));
            foreach (var line in proj.DevLog.TakeLast(5))
                if (!string.IsNullOrWhiteSpace(line))
                    _content.AddChild(MakeLabel(line, 9, new Color(0.25f, 0.22f, 0.45f)));
        }
        _content.AddChild(MakeLabel("", S(8), Colors.Transparent));
    }

    private static void AddWizardTechnology(Container parent, GameProject project)
    {
        if (project.WizardPlan is not { } plan) return;
        var catalog = TechHistoryCatalog.Current;
        if (!string.IsNullOrWhiteSpace(plan.LanguageId))
        {
            var language = catalog.FindLanguage(plan.LanguageId);
            string name = language == null ? plan.LanguageId : Loc.Tr(language.NameKey);
            parent.AddChild(WorkspaceUi.Text($"{Loc.Tr("newgame.ui.language")} · {name}", 14, WorkspaceUi.Muted));
        }
        if (plan.SystemIds is not { Length: > 0 }) return;
        var names = plan.SystemIds.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id =>
            catalog.FindSystem(id) is { } system ? Loc.Tr(system.NameKey) : id).ToArray();
        if (names.Length > 0)
            parent.AddChild(WorkspaceUi.Text($"{Loc.Tr("industry.tab.os")} · {string.Join(", ", names)}", 14, WorkspaceUi.Muted));
    }

    /// ── 可操作项目面板（四象限仪表盘）──
    private void AddProjectOverview(GameProject project, string phase, string details = null)
    {
        var overview = WorkspaceUi.Card(_content, WorkspaceUi.Soft, WorkspaceUi.Accent);
        overview.AddChild(ReleaseCatalogue.Title(project, 21));
        overview.AddChild(WorkspaceUi.Text(GameManager.ProjectContext(project), 14, WorkspaceUi.Muted));
        AddWizardTechnology(overview, project);
        DevMenu.U03ProjectLinks(_gm, overview, project, RenderStep3_Status);
        if (project.RecoveryWork is {} work)
            overview.AddChild(WorkspaceUi.Text(_gm.RecoveryWorkStatus(project, work), 14, WorkspaceUi.Accent));
        else if (project.Phase != DevPhase.Idle || project.Commissions.Count == 0)
            overview.AddChild(WorkspaceUi.Text(phase, 14, WorkspaceUi.Accent));
        _gm.AddCommissionReceipts(overview, project);
        if (_gm.HasIndustryCampaign && project.PerformanceSpec != null)
        {
            var profile = WorkspaceUi.ActionButton(EngineeringText.Get("profiler"), () => {
                var window = _gm.MakeWorkspaceWindow(EngineeringText.Get("profiler"), new(800, 540), new(420, 300));
                var body = WorkspaceUi.Stack();
                _gm.AddScroll(window).AddChild(body);
                body.AddChild(ReleaseCatalogue.Title(project, 18));
                _gm.DrawIndustryOsProjectProfiler(body, project);
            });
            profile.Name = "ProjectDeviceProfiler";
            overview.AddChild(profile);
        }
        if (!_gm.PendingGarageDate(project)) _gm.AddIndustryDateReview(overview, project, RenderStep3_Status);
        _gm.AddHolidayProjectFunding(overview, project, RenderStep3_Status);
        if (details != null) overview.AddChild(WorkspaceUi.Text(details));
        if (project.ConceptFunBonus > 0)
            overview.AddChild(WorkspaceUi.Text(Loc.TrF("stage_plan.fun_overview", project.EffectiveGameplayScore,
                project.ConceptFunBonus, project.ProductionFunEarned, project.ProductionFunLimit), 14, WorkspaceUi.Accent));
        if (project.Phase == DevPhase.Developing) overview.AddChild(WorkspaceUi.Progress(project.DevProgress));
        if (GameDevManager.CanChangeCrew(project))
        {
            var owner = _teamMgr.Teams.Find(t => t.CurrentProject == project && t.Members.Count > 0);
            overview.AddChild(WorkspaceUi.Text(owner == null ? Loc.Tr("crew.waiting") : Loc.TrF("crew.current", owner.Name),
                14, owner == null ? WorkspaceUi.Warn : WorkspaceUi.Ink));
            var change = WorkspaceUi.ActionButton(Loc.Tr("crew.change"), () => {
                _currentProj = project;
                RenderStep2_AssignTeam();
            }, primary: owner == null);
            change.Name = "ChangeProjectCrew";
            overview.AddChild(change);
        }
    }

    private void RenderActiveProjectPanel(GameProject proj)
    {
        string phase = proj.Phase switch
        {
            DevPhase.Developing => Loc.TrF("dev.dev_progress", proj.DevProgress * 100),
            DevPhase.Polishing => Loc.TrF("dev.polish_progress", proj.BugCount),
            _ => proj.Phase.Name()
        };
        string monet = proj.PriceModel == PriceModel.Free ? Loc.TrF("dev.free_ad", proj.AdIntensity * 100) : Loc.TrF("dev.buy_price", proj.OriginalListPrice);
        AddProjectOverview(proj, phase, monet);

        RenderPlaytestAndRelease(proj);

        if (proj.Phase == DevPhase.Developing)
        {
                var topRow = new BoxContainer { Name = "ProjectMetrics" };
                var botRow = new BoxContainer { Name = "ProjectOperations" };
                foreach (var row in new[] { topRow, botRow }) row.AddThemeConstantOverride("separation", (int)S(8));
                var scroll = _scroll;
                void FitDashboard() => topRow.Vertical = botRow.Vertical = scroll.Size.X < S(700);
                scroll.Resized += FitDashboard;
                topRow.TreeExiting += () => { if (GodotObject.IsInstanceValid(scroll)) scroll.Resized -= FitDashboard; };
                FitDashboard();

                PanelContainer DashboardCard(Color fill, Color border, string name = "DashboardCard")
                {
                    var card = new PanelContainer { Name = name, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                    var surface = Theme.Panel(fill, border, 6, 1);
                    surface.ContentMarginLeft = surface.ContentMarginRight = S(14);
                    surface.ContentMarginTop = surface.ContentMarginBottom = S(12);
                    card.AddThemeStyleboxOverride("panel", surface);
                    return card;
                }

                // ── 左上：内容象限 ──
                var qContent = DashboardCard(Theme.InfoBg, new Color(0.3f, 0.5f, 0.8f, 0.3f));
                var vQ1 = new VBoxContainer();
                vQ1.AddChild(MakeLabel("\U0001F9E9 " + Loc.Tr("dev.quad_content"), 14, Theme.AccentDark));
                AddModuleBar("core_gameplay", proj.ModuleProgressCore, vQ1);
                AddModuleBar("visual", proj.ModuleProgressVisual, vQ1);
                AddModuleBar("audio_design", proj.ModuleProgressAudio, vQ1);
                AddModuleBar("story_text", proj.ModuleProgressStory, vQ1);
                AddModuleBar("program_stable", proj.ModuleProgressStability, vQ1);
                AddModuleBar("online_service", proj.ModuleProgressOnline, vQ1);
                float est = GameDevManager.PreviewReviewScore(proj);
                string estGrade = est >= 85 ? "A" : est >= 70 ? "B" : est >= 50 ? "C" : "D";
                vQ1.AddChild(MakeLabel(Loc.TrF("dev.est_score", est, estGrade), 10, new Color(0.4f, 0.55f, 0.7f)));
                qContent.AddChild(vQ1);
                topRow.AddChild(qContent);

                // ── 右上：技术象限 ──
                var qTech = DashboardCard(new Color("faefea"), new Color(0.8f, 0.3f, 0.2f, 0.35f));
                var vQ2 = new VBoxContainer();
                bool memDanger = proj.MemoryOverLimit, fpsDanger = proj.FpsBelowTarget;
                Color techTitleColor = (memDanger || fpsDanger) ? new Color(0.85f, 0.15f, 0.1f) : new Color(0.55f, 0.25f, 0.15f);
                vQ2.AddChild(MakeLabel("\u2699\uFE0F " + Loc.Tr("dev.quad_tech"), 14, techTitleColor));
                AddPerformanceMeters(vQ2, proj, 11, showBar: true);
                qTech.AddChild(vQ2); topRow.AddChild(qTech);
                _content.AddChild(topRow);

                // ── 左下：资源象限 ──
                var qRes = DashboardCard(Theme.SuccessBg, new Color(0.3f, 0.7f, 0.3f, 0.3f), "ProjectResources");
                var vQ3 = new VBoxContainer();
                vQ3.AddChild(MakeLabel("\U0001F4A1 " + Loc.Tr("dev.quad_res"), 14, new Color(0.15f, 0.5f, 0.15f)));
                AddInspirationButtons(vQ3, proj);
                var inspiration = MakeLabel(Loc.TrF("dev.inspire_cost", _res.Inspiration), 10, Theme.TextSecondary);
                inspiration.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                vQ3.AddChild(inspiration);
                var storyEvt2 = _gm.GetNode<StoryEvents>("StoryEvents");
                if (storyEvt2 != null && storyEvt2.Fragments.Count > 0)
                {
                    vQ3.AddChild(MakeLabel(Loc.TrF("dev.frag_count", storyEvt2.Fragments.Count, storyEvt2.Fragments[0].Bonus), 10, new Color(0.7f, 0.3f, 0.6f)));
                    if (!_readOnly)
                    {
                        var fragBtn = MakeBtn(Loc.Tr("dev.use_fragment"), 70, 20, 9);
                        var p2 = proj;
                        fragBtn.Pressed += () =>
                        {
                            string name = storyEvt2.ConsumeFragment(p2, 0);
                            if (name != null) RenderStep3_Status();
                        };
                        vQ3.AddChild(fragBtn);
                    }
                }
                qRes.AddChild(vQ3); botRow.AddChild(qRes);

                // ── 右下：风险象限 ──
                Color riskBg = proj.TechDebt > 50 ? new Color("fae6d1") : new Color("f5f2e6");
                var qRisk = DashboardCard(riskBg, new Color(0.8f, 0.6f, 0.1f, 0.35f));
                var vQ4 = new VBoxContainer();
                Color riskTitle = proj.TechDebt > 50 ? new Color(0.75f, 0.15f, 0.05f) : new Color(0.45f, 0.35f, 0.15f);
                vQ4.AddChild(MakeLabel("\u26A0 " + Loc.Tr("dev.quad_risk"), 14, riskTitle));
                vQ4.AddChild(MakeLabel(Loc.TrF("dev.debt_val", proj.TechDebt), 11, riskTitle));
                if (proj.TechDebt > 30)
                    vQ4.AddChild(MakeLabel(Loc.TrF("dev.debt_interest", proj.NextMonthBugFromDebt, proj.NextMonthSlowFromDebt * 100), 10, new Color(0.8f, 0.3f, 0.1f)));
                if (!_readOnly && proj.TechDebt >= 20 && proj.PartialDebtReduction > 0)
                {
                    float refCost = 1f + proj.TechDebt * 0.015f;
                    string refLabel = proj.TechDebt > 50 ? Loc.TrF("dev.refactor_urgent", proj.PartialDebtReduction, refCost) : Loc.TrF("dev.refactor_btn", proj.PartialDebtReduction, refCost);
                    Color refColor = proj.TechDebt > 50 ? new Color(0.9f, 0.2f, 0.1f) : new Color(0.7f, 0.4f, 0.1f);
                    var refBtn = MakeBtn(refLabel, 200, 22, 9);
                    var rproj = proj;
                    refBtn.Pressed += () => { if (_devMgr.PartialRefactor(rproj)) RenderStep3_Status(); };
                    vQ4.AddChild(refBtn);
                    if (proj.TechDebt > 60) vQ4.AddChild(MakeLabel(Loc.Tr("dev.spaghetti"), 10, new Color(0.9f, 0.15f, 0.1f)));
                }
                else if (_readOnly && proj.TechDebt > 60)
                    vQ4.AddChild(MakeLabel(Loc.Tr("dev.spaghetti"), 10, new Color(0.9f, 0.15f, 0.1f)));
                qRisk.AddChild(vQ4); botRow.AddChild(qRisk);
                _content.AddChild(botRow);

                // ── 开发日志 ──
                if (proj.DevLog.Count > 0)
                {
                    _content.AddChild(MakeLabel(StoreprodText.Text("dev.log_title"), 10, Theme.TextSecondary));
                    foreach (var line in proj.DevLog.TakeLast(3))
                        if (!string.IsNullOrWhiteSpace(line)) _content.AddChild(MakeLabel(line, 9, new Color(0.25f, 0.22f, 0.45f)));
                }
            }

            if (proj.Phase == DevPhase.Polishing || proj.Phase == DevPhase.Testing || proj.Phase == DevPhase.ReadyToRelease)
            {
                if (proj.Phase == DevPhase.Polishing && !_readOnly)
                {
                    // ── 打磨策略选择 ──
                    string polName = proj.PolishStrat switch
                    {
                        PolishStrategy.Standard => Loc.Tr("dev.polish_standard"),
                        PolishStrategy.Deep => Loc.Tr("dev.polish_deep"),
                        _ => Loc.Tr("dev.polish_extreme")
                    };
                    _content.AddChild(MakeLabel(Loc.TrF("dev.polish_progress_fmt", proj.PolishMonths, polName), 12, Theme.TextPrimary));
                    var polRow = WorkspaceUi.Actions();
                    foreach (PolishStrategy ps in Enum.GetValues<PolishStrategy>())
                    {
                        var polBtn = MakeBtn(
                            ps == PolishStrategy.Standard ? Loc.Tr("dev.polish_standard") :
                            ps == PolishStrategy.Deep ? Loc.Tr("dev.polish_deep") : Loc.Tr("dev.polish_extreme"),
                            ps == PolishStrategy.Standard ? 90 : ps == PolishStrategy.Deep ? 130 : 120,
                            34, 13);
                        polBtn.Pressed += () => { proj.PolishStrat = ps; RenderStep3_Status(); };
                        polRow.AddChild(polBtn);
                    }
                    _content.AddChild(polRow);

                }
            }
    }

    private void RenderPlaytestAndRelease(GameProject proj)
    {
        if (proj.IsReleased) return;
        _gm.RenderExtensionPanels("project", _content, proj);
        _gm.U01Advertising(_content, proj, RenderStep3_Status);
        if (proj.Blueprint?.Prototype is { } prototype) RenderPrototype(proj, prototype);
        if (proj.StagePlan != null && proj.Blueprint?.Prototype?.Phase != PrototypePhase.Review) RenderStagePlan(proj);
        if (_teamMgr.Teams.Any(t => t.CurrentProject == proj))
            _content.AddChild(WorkspaceUi.ActionButton(Loc.Tr("career.leads"), () => _gm.OpenGameLeads(proj)));
        void Note(string text)
        {
            var label = MakeLabel(text, 13, Theme.TextPrimary);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _content.AddChild(label);
        }

        if (GameDevManager.NeedsPlaytestReview(proj))
        {
            var offer = GameDevManager.PreviewPlaytest(proj);
            string focus = PlaytestText.FocusName(offer.Focus);
            bool developing = proj.Phase == DevPhase.Developing;
            _content.AddChild(MakeLabel(PlaytestText.Get("title"), 16, Theme.AccentDark));
            bool seam = IndustryPlaytestLegacy.HasShortcut(proj), split = IndustryPlaytestLegacy.HasAudienceSplit(proj);
            if (proj.Blueprint?.Engineering is { } axes)
            {
                Note(EngineeringText.Get("technical", proj.MemoryGaugeText(), Math.Round(proj.FpsEstimate), proj.PlatformFpsTarget, proj.BugCount, proj.TechDebt));
                Note(split ? Loc.Tr("industry.playtest_legacy.testers.opening") : axes.Difficulty + axes.Session >= axes.Social + axes.Narrative
                    ? EngineeringText.Get("core", axes.Difficulty, axes.Session) : EngineeringText.Get("socialtest", axes.Social, axes.Narrative));
                if (seam) Note(Loc.Tr("industry.playtest_legacy.testers.route"));
            }
            else
            {
                if (seam) Note(Loc.Tr("industry.playtest_legacy.testers.route"));
                if (split) Note(Loc.Tr("industry.playtest_legacy.testers.opening"));
                if (!seam && !split) Note(PlaytestText.Get("issue." + offer.Focus));
                Note(PlaytestText.Get("evidence", focus, offer.Before, proj.BugCount));
                if (proj.Blueprint?.Testimony() is { Length: > 0 } observation) Note(observation);
                if (DesignBlueprint.PlaytestHint(proj) is { Length: > 0 } hint) Note(hint);
            }

            void Option(PlaytestChoice choice, string details, int fee = 0)
            {
                var row = WorkspaceUi.Card(_content);
                var button = MakeBtn(PlaytestText.Get(choice.ToString()), 168, 34, 13);
                button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
                button.Pressed += () =>
                {
                    if (!_devMgr.TryApplyPlaytest(proj, choice) && GameDevManager.NeedsPlaytestReview(proj))
                        _gm.ShowToast(PlaytestText.Get("title"), Loc.Tr("ui.insufficient_funds"), Theme.Danger);
                    RenderStep3_Status();
                };
                string legacy = IndustryPlaytestLegacy.ChoiceText(proj, choice);
                if (legacy.Length > 0) details = choice == PlaytestChoice.Keep ? legacy : details + "\n" + legacy;
                var terms = MakeLabel(details, 13, WorkspaceUi.Muted);
                terms.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                terms.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                row.AddChild(terms);
                row.AddChild(button);
                if (fee > 0)
                {
                    void RefreshFunding()
                    {
                        bool affordable = _res.Money >= fee;
                        button.Disabled = !affordable;
                        terms.Text = affordable ? details : details + " " + Loc.Tr("ui.insufficient_funds");
                    }
                    RefreshFunding();
                    var fundsTimer = new Timer { WaitTime = .25, Autostart = true };
                    fundsTimer.Timeout += RefreshFunding;
                    row.AddChild(fundsTimer);
                }
            }
            string Progress(float after) => PlaytestText.Get("progress", proj.DevProgress * 100, after * 100);
            Option(PlaytestChoice.Rework, PlaytestText.Get("rework", offer.Fee, focus, offer.Before, offer.After,
                offer.ReworkBugs, GameDevManager.PlaytestDemand(PlaytestChoice.Rework)) + " " +
                (developing ? Progress(offer.ReworkProgress) : PlaytestText.Get("hold")), offer.Fee);
            Option(PlaytestChoice.Trim, PlaytestText.Get("trim", offer.TrimBugs, GameDevManager.PlaytestDemand(PlaytestChoice.Trim)) +
                (developing ? " " + Progress(offer.TrimProgress) : ""));
            Option(PlaytestChoice.Keep, PlaytestText.Get("keep"));
        }
        else if (proj.Playtest is { } decision)
        {
            Note(PlaytestText.Result(decision));
            if (IndustryPlaytestLegacy.ArchiveText(proj, _gm) is { Length: > 0 } legacy) Note(legacy);
        }
        else if (proj.Phase == DevPhase.Developing && GameDevManager.UsesFullProduction(proj)) Note(PlaytestText.Get("locked"));

        if (GameDevManager.IsReleaseCandidate(proj))
        {
            U01ProjectStatus(proj);
            string report = _devMgr.GetQAReport(proj);
            if (!string.IsNullOrEmpty(report)) Note(report);
            else
            {
                var qa = MakeBtn(PlaytestText.Get("qa.run"), 168, 32);
                qa.Name = "U01QA";
                qa.Pressed += () => { _devMgr.RunQATest(proj); RenderStep3_Status(); };
                _content.AddChild(qa);
            }
        }
        if (proj.Preorder is { } preorder)
        {
            Note(Loc.TrF("preorder.status", preorder.Orders, preorder.Cancelled, preorder.CancellationRate, preorder.Outstanding));
        }
        else if (_devMgr.CanOpenPreorders(proj))
        {
            var open = MakeBtn(Loc.Tr("preorder.open"), 168, 32);
            open.TooltipText = Loc.Tr("preorder.hint");
            open.Pressed += () => { if (_devMgr.TryOpenPreorders(proj)) RenderStep3_Status(); };
            _content.AddChild(open);
        }
        if (!GameDevManager.IsReleaseCandidate(proj) || GameDevManager.NeedsPlaytestReview(proj)) return;
        if (_devMgr.CanDelayRelease(proj))
        {
            var delay = MakeBtn(Loc.Tr("proj.btn_delay"), 168, 32);
            delay.TooltipText = Loc.Tr("proj.delay_trust_warn");
            delay.Pressed += () => _gm.OpenReleaseDelayDialog(proj, RenderStep3_Status);
            _content.AddChild(delay);
        }
        bool hardware = proj.PostRelease == PostReleaseType.ConsoleHardware;
        if (!hardware && _gm.HasIndustryCampaign) _gm.U02AddGameChannelEntry(_content);
        if (!hardware && GameDevManager.IsMarketEdition(proj)) AddAtlasMarkets(proj);
        var release = MakeBtn(hardware ? PlaytestText.Get("release.hardware") : Loc.Tr("proj.btn_release"), 168, 34);
        if (!hardware) release.Name = "ProjectReleaseButton";
        release.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        WorkspaceUi.ButtonStyle(release, primary: true);
        var feedback = WorkspaceUi.Text("", 13, WorkspaceUi.Warn);
        string blocked = _devMgr.ReleaseBlockReason(proj);
        release.Disabled = blocked != null;
        feedback.Visible = blocked != null;
        if (blocked != null) feedback.Text = PlaytestText.Get(blocked);
        _content.AddChild(feedback);
        release.Pressed += () =>
        {
            void OpenResult()
            {
                if (GodotObject.IsInstanceValid(_panel) && _panel.IsInsideTree() && !_panel.IsQueuedForDeletion())
                    ShowReleaseResult(proj);
            }
            string reason = _devMgr.TryLaunchProject(proj, onReviewClosed: OpenResult);
            if (reason != null)
            {
                feedback.Text = PlaytestText.Get(reason);
                feedback.Show();
                return;
            }
            if (hardware)
            {
                _gm.ShowToast(proj.Name, PlaytestText.Get("release.hardware_done"), WorkspaceUi.Accent);
                Close();
            }
            else if (!GameDevManager.IsMarketEdition(proj)) Close();
        };
        _content.AddChild(release);
    }

    private void AddModuleBar(string moduleKey, float progress, VBoxContainer parent)
    {
        float pct = Mathf.Clamp(progress * 100, 0, 100);
        var barColor = pct switch
        {
            < 25 => new Color("c46a60"),
            < 50 => new Color("ce8e4f"),
            < 75 => new Color("bda350"),
            _ => new Color("419375")
        };
        var row = new HBoxContainer {
            TooltipText = Loc.Tr("tut.module." + moduleKey),
            MouseFilter = Control.MouseFilterEnum.Pass, MouseDefaultCursorShape = Control.CursorShape.Help
        };
        row.AddThemeConstantOverride("separation", (int)S(8));
        parent.AddChild(row);
        var caption = MakeLabel(Loc.Tr("dev." + moduleKey), 13, Theme.TextPrimary);
        caption.CustomMinimumSize = new(S(116), 0);
        row.AddChild(caption);
        var bar = new ProgressBar { Value = pct, ShowPercentage = false, CustomMinimumSize = new(S(44), S(9)),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore };
        bar.AddThemeStyleboxOverride("background", Theme.Panel(new Color("d4dedf"), null, 3));
        bar.AddThemeStyleboxOverride("fill", Theme.Panel(barColor, null, 3));
        row.AddChild(bar);
        var percentage = MakeLabel($"{pct:F0}%", 13, WorkspaceUi.Muted, HorizontalAlignment.Right);
        percentage.CustomMinimumSize = new(S(34), 0);
        row.AddChild(percentage);
    }

    private void AddInspirationButtons(Control parent, GameProject proj)
    {
        if (proj.IsReleased || !_devMgr.Projects.Contains(proj)) return;
        string[] modNames = Loc.ParseModNames();
        var inspRow = new HFlowContainer { Name = "InspirationModules" };
        for (int i = 0; i < 6; i++)
        {
            int module = i;
            string moduleName = modNames[i];
            var btn = MakeBtn(moduleName, 64, 32, 13);
            btn.TooltipText = Loc.TrF("dev.inspire_btn", moduleName);
            btn.Pressed += () =>
            {
                if (proj.IsReleased || !_devMgr.Projects.Contains(proj)) return;
                int scrollPosition = _scroll.ScrollVertical;
                InjectInspiration(proj, module);
                RenderStep3_Status();
                _scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, scrollPosition);
            };
            inspRow.AddChild(btn);
        }
        parent.AddChild(inspRow);
    }

    private void InjectInspiration(GameProject proj, int moduleIdx)
    {
        if (_res.Inspiration < 10)
        {
            _gm.ShowPopup(Loc.Tr("devpop.inspire_low"), Loc.Tr("devpop.inspire_low_msg"), new Color(0.9f, 0.5f, 0.2f));
            return;
        }

        if (!_res.SpendInspiration(10)) return;

        float boost = 0.05f;
        switch (moduleIdx)
        {
            case 0: proj.ModuleProgressCore += boost; proj.AdjustGameplay(2); break;
            case 1: proj.ModuleProgressVisual += boost; proj.GraphicsScore += 2; break;
            case 2: proj.ModuleProgressAudio += boost; proj.AudioScore += 2; break;
            case 3: proj.ModuleProgressStory += boost; proj.StoryScore += 2; break;
            case 4: proj.ModuleProgressStability += boost; proj.StabilityScore += 3; break;
            case 5: proj.ModuleProgressOnline += boost; proj.NetworkScore += 2; break;
        }
        string[] modNames2 = Loc.ParseModNames();
        proj.DevLog.Add(Loc.TrF("dev.inspire_log", modNames2[moduleIdx]));
    }

    private void ShowReleaseResult(GameProject proj)
    {
        _gm.RegisterLesson(_content, "release_result", "money.game");
        _statusTimer?.QueueFree();
        _statusTimer = null;
        ClearContent();

        // ══════ 绝境翻盘传奇专页 ══════
        if (proj.LegendaryLegacy)
        {
            _gm.HasLegendaryLegacy = true;
            // 金色背景
            _content.AddChild(MakeLabel("", 6, new Color(0.9f, 0.7f, 0.1f)));
            _content.AddChild(MakeLabel(Loc.Tr("legend.title"), 24, new Color(1f, 0.85f, 0.1f)));
            _content.AddChild(MakeLabel("", 4, new Color(1f, 0.85f, 0.1f)));
            var story = MakeLabel(Loc.TrF("legend.story", GameTitles.DisplayName(proj)), 14, new Color(0.9f, 0.8f, 0.3f));
            story.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _content.AddChild(story);
            _content.AddChild(MakeLabel("", 6, new Color(1f, 0.85f, 0.1f)));
            _content.AddChild(MakeLabel(Loc.Tr("legend.media_frenzy"), 13, new Color(0.85f, 0.75f, 0.4f)));
            _content.AddChild(MakeLabel(Loc.Tr("legend.studio_buzz"), 13, new Color(0.8f, 0.7f, 0.5f)));
            _content.AddChild(MakeLabel("", 6, new Color(1f, 0.85f, 0.1f)));
            _content.AddChild(MakeLabel(Loc.TrF("legend.bonus", "+20"), 15, new Color(1f, 0.9f, 0.2f)));
            _content.AddChild(MakeLabel("", 10, new Color(1f, 0.85f, 0.1f)));
        }

        var title = MakeLabel(Loc.TrF("dev.release_result", GameTitles.DisplayName(proj)), 20, new Color(0.3f, 0.9f, 1.0f));
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _content.AddChild(title);
        AddWizardTechnology(_content, proj);
        GameSalesReport.AddTo(_content, proj, _gm);

        int fans = _fanMgr.TotalFans;
        _content.AddChild(MakeLabel(Loc.TrF("dev.fans_now", fans, _fanMgr.DiehardFans), 14, new Color(0.8f, 0.6f, 0.9f)));

        // ── 风口保险激活提示 ──
        var activeBuffs = _gm.WindInsurances.Where(w => w.MonthsLeft > 0).ToList();
        if (activeBuffs.Count > 0)
        {
            _content.AddChild(MakeLabel(Loc.Tr("dev.wind_ins_title"), 13, new Color(0.15f, 0.5f, 0.7f)));
            foreach (var w in activeBuffs)
                _content.AddChild(MakeLabel(PlaytestText.Get("insurance", w.GenreOrTheme, w.SalesBonus * 100, w.MonthsLeft), 11, new Color(0.2f, 0.5f, 0.6f)));
        }

        var closeBtn = MakeBtn(Loc.Tr("dev.confirm"), 100, 36);
        closeBtn.Pressed += () => Close();
        _content.AddChild(closeBtn);
    }
}
