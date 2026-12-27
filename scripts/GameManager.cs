using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

public partial class GameManager : Node
{
    internal const int NewCampaignStartYear = StudioCalendar.NewStartYear;
    internal int CampaignStartYear => _calendar.StartYear;
    internal int CalendarYearAt(int month) => _calendar.YearAt(month);

    public int GameMonth { get; set; }
    // Campaign age drives milestones and research bonuses.
    public int GameYear => GameMonth / 12 + 1;
    public int MonthInYear => GameMonth % 12 + 1;
    public float MonthProgress { get; set; }
    // Temporary UI holds never change the player's clock preference.
    private bool _playerPaused;
    private bool _careerQuitting;
    private bool PauseMenuHoldsClock => IsInstanceValid(_pauseCard) && !_pauseCard.IsMinimized;
    public bool Paused
    {
        get => _playerPaused || (HasIndustryCampaign ? IndustryClockHeld : StudioClockHeld);
        set => _playerPaused = value;
    }
    private bool StudioClockHeld => _careerQuitting || PauseMenuHoldsClock || ImportantEventWaiting || OfficeBuilding ||
        IsAnyModalOpen || IsExpandedSheet(_saveLoadPanel) ||
        IronmanClockBlocked;
    private bool MultiplayerMonthCloseBlocked => GlobalSettings.MultiplayerCareerSaves &&
        (StudioMultiplayer.Instance is not { IsHost: true, State.Phase: StudioMatchPhase.Office } || OfficeNeedsSave);
    private bool _gameOver;
    private bool _loadedEmployeeRoster;
    internal bool HasStudioClock => Founder.HasCreated && !_gameOver && !AcquisitionCareerStopped;

    // 倍速 1~8，快捷键数字键/小键盘
    public int GameSpeed => Math.Max(1, (int)StudioTimeRate);
    private static readonly float BaseMonthSpeed = 0.05f;

    private ResourceManager _res;
    private EmployeeManager _empMgr;
    private TeamManager _teamMgr;
    private TechManager _techMgr;
    private GameDevManager _devMgr;
    private CompetitorAI _competitor;
    private FanManager _fanMgr;
    private RoomManager _roomMgr;
    private TechDebtManager _debtMgr;
    private MarketTrendManager _trendMgr;
    private AchievementManager _achMgr;
    private ServerManager _serverMgr;
    private TutorialManager _tutorialMgr;
    private CardSystem _cardSystem;
    private SprintSystem _sprintSys;
    private SoundManager _soundMgr;
    private CrisisEventTree _crisisSys;
    private StudioDNA _dnaSys;
    private AudienceSystem _audienceSys;
    private ReleaseCalendar _calSys;
    private LiveOpsSystem _liveOpsSys;
    private BrandSystem _brandSys;
    private FounderLegacy _legacySys;

    // ── 新系统字段 ──
    private SprintSystemEx _sprintSysEx;
    private EmployeeSystemEx _empSysEx;
    private EconomySystemEx _economySys;
    private MarketSystemEx _marketSys;
    private CommunitySystemEx _communitySys;
    private IPSystemEx _ipSysEx;
    private UISystemEx _uiSysEx;
    private LongTermSystemEx _longTermSys;

    public ResourceManager ResMgr => _res;
    public CardSystem CardSys => _cardSystem;
    public float UIScale = 1.0f;
    public Control UiLayer => _uiLayer;
    private Control _uiLayer;
    private Control _uiBg;
    private Button _pauseBtn;
    private OptionButton _speedOpt;
    private int _lastEmergencyOfferMonth; // 紧急外包冷却
    private Panel _companyPanel;           // 公司列表面板引用
    private float _scoreUpdateTimer;
    private int _hudFrameCounter;           // UI 节流帧计数器
    private bool _hudNeedsFullRefresh;      // 完整 HUD 刷新脏标记
    private float _companyRefreshTimer;    // 公司列表刷新人
    private ScrollContainer _companyScroll; // 公司列表滚动容器
    private VBoxContainer _companyList;     // 公司行容器
    private PanelContainer _companySummaryRow; // 汇总行
    private HashSet<string> _selectedCompanies = new(); // 选中的公司名
    private int _lastClickIndex = -1;       // 上次点击的行索引（Shift选区间用）
    private bool _companyListNeedRebuild;   // 下次刷新是否重建
    private float _lastCompanyClickTime;    // 双击检测时间
    private string _lastCompanyClicked;     // 双击检测上次点击的公司
    private string _hoveredCompany;         // 当前悬停的公司名
    public bool GameplayTooltipVisible => IsInstanceValid(_tooltipPanel) && _tooltipPanel.IsVisibleInTree();
    private Panel _tooltipPanel;
    private Label _tooltipLabel;
    private ProgressBar _debtProgBar;
    private int _autoSaveCounter;

    // 跳票延期理由（与GameDevManager.DelayReasons同步）
    private static readonly string[] delayReasons = {
        "delay.quality", "delay.tech", "delay.content", "delay.staff"
    };

    // 加载遮罩
    private ColorRect _loadingOverlay;
    private Panel _pausePanel;
    private DragPanel _pauseCard;
    private Panel _saveLoadPanel;
    private ColorRect _pauseOverlay;

    private string SavePath => GlobalSettings.GetSavePath();

    // 外包中心
    public List<OutsourceTask> OutsourceTaskPool { get; set; } = new();

    // 引擎列表（每个引擎独立）
    public List<GameEngine> Engines { get; set; } = new();

    // ── 传奇标记 ──
    public bool HasLegendaryLegacy { get; set; }

    // ── 风口保险 ──
    public List<WindInsurance> WindInsurances { get; set; } = new();
    public struct WindInsurance { public string GenreOrTheme; public int MonthsLeft; public float SalesBonus; }

    // ── 胜利系统 ──
    private VictoryManager _victoryMgr;
    internal VictoryManager Endings => _victoryMgr;
    // ── Mod API 桥接 ──
    private ModBridge _modBridge;
    // ── 创始人配置 ──
    public FounderProfile Founder { get; set; } = new();
    // ── 贷款系统 ──
    private LoanSystem _loan;
    public LoanSystem Loan
    {
        get => _loan ??= new() { Underwrite = UnderwriteIndustryLoan };
        set { _loan = value; if (value != null) value.Underwrite = UnderwriteIndustryLoan; }
    }
    // ── 商战系统 ──
    public CorporateActions CorpActions { get; set; } = new();

    // ── 统一模态栈：所有弹窗/面板入栈，ESC只关栈顶 ──
    private Stack<Panel> _openPanels = new();
    private Panel _openPanel; // 便捷引用，指向栈顶
    private DevMenu _openPopup;
    private GameDevPopup _openDevPopup;
    public void SetDevPopup(GameDevPopup p) => _openDevPopup = p;
    private Action _devScoreUpdater;
    internal bool IsTopManagementPanel(Panel panel) => panel != null && _openPanels.FirstOrDefault(open => open.Visible) == panel;

    /// <summary>将一个面板压入模态栈并显示</summary>
    public void PushPanel(Panel p)
    {
        _openPanels.Push(p);
        _openPanel = p;
        _uiLayer.AddChild(p);
        RefreshActivePanelCallback();
        p.TreeExiting += () => ForgetManagementPanel(p, exiting: true);
        if (p is DragPanel window)
        {
            window.UseTaskbar = HasStudioClock && !window.Protected;
            if (window.UseTaskbar && Alive(_desktopBar))
            {
                window.WorkspaceTaskbar = _desktopBar;
                window.FitToAvailableBounds();
            }
            window.Activated += () => RaiseManagementPanel(p);
            window.PresentationChanged += RefreshActivePanelCallback;
        }
    }

    /// <summary>关闭栈顶的普通面板。</summary>
    internal void RaiseManagementPanel(Panel panel)
    {
        if (!_openPanels.Contains(panel) || panel.IsQueuedForDeletion()) return;
        if (panel is DragPanel { IsMinimized: true } minimized)
        {
            minimized.RestoreWindow();
            return;
        }
        if (_openPanel != panel)
        {
            var lowerWindows = _openPanels.Where(open => open != panel).Reverse().ToArray();
            _openPanels.Clear();
            foreach (var window in lowerWindows) _openPanels.Push(window);
            _openPanels.Push(panel);
            _openPanel = panel;
            RefreshActivePanelCallback();
        }
        _uiLayer.MoveChild(panel, _uiLayer.GetChildCount() - 1);
    }

    private void PopTopPanel()
    {
        if (_openPanels.TryPeek(out var top) && top is not DragPanel { Protected: true })
            CloseManagementPanel(top);
    }

    internal void CloseManagementPanel(Panel panel)
    {
        var menu = _openPopup?.OwnsPanel(panel) == true ? _openPopup : null;
        ForgetManagementPanel(panel);
        if (menu != null)
        {
            _devScoreUpdater = null;
            menu.Close();
        }
        else { panel.Hide(); panel.QueueFree(); }
    }

    private void CloseUnprotectedManagementPanels(bool keepMinimized)
    {
        foreach (var panel in _openPanels.ToArray())
            if (panel is not DragPanel { Protected: true } && !(keepMinimized && panel is DragPanel { IsMinimized: true }))
                CloseManagementPanel(panel);
    }

    private void ForgetManagementPanel(Panel panel, bool exiting = false)
    {
        if (!_openPanels.Contains(panel)) return;
        if (_openPanels.Peek() == panel) _openPanels.Pop();
        else
        {
            // Dragging a window can raise it above newer stack entries.
            var remaining = _openPanels.Where(p => p != panel).Reverse().ToArray();
            _openPanels.Clear();
            foreach (var p in remaining) _openPanels.Push(p);
        }
        if (panel == _companyPanel)
        {
            _companyPanel = null;
            _activePanelSelectAllAction = null;
            HideTooltip();
        }
        if (_openDevPopup?.OwnsPanel(panel) == true) _openDevPopup = null;
        if (_openPopup?.OwnsPanel(panel) == true) _openPopup = null;
        _openPanel = _openPanels.Count > 0 ? _openPanels.Peek() : null;
        // TreeExiting can run while the UI layer is locked traversing its children.
        if (!exiting) RefreshActivePanelCallback();
        else Callable.From(() => {
            if (GodotObject.IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion() &&
                GodotObject.IsInstanceValid(_uiLayer) && _uiLayer.IsInsideTree() && !_uiLayer.IsQueuedForDeletion())
                RefreshActivePanelCallback();
        }).CallDeferred();
    }



    /// <summary>根据当前顶层面板重新注册 Ctrl+A 回调</summary>
    private ColorRect _managementBackdrop;
    private void ArrangeManagementBackdrop(Panel top){
        if(!Alive(_normalShelf)||!Alive(_desktopBar))return;
        bool opened=top!=null && top is not DragPanel{IsMinimized:true};
        if(opened && !Alive(_managementBackdrop)){
            _managementBackdrop=new ColorRect{Name="ManagementBackdrop",Color=new Color("10221cc8"),MouseFilter=Control.MouseFilterEnum.Stop};_uiLayer.AddChild(_managementBackdrop);_managementBackdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_managementBackdrop.OffsetBottom=-_desktopBar.Size.Y;
        }
        if(Alive(_managementBackdrop)){_managementBackdrop.Visible=opened;if(opened)_uiLayer.MoveChild(_managementBackdrop,Math.Max(0,top.GetIndex()-(_managementBackdrop.GetIndex()<top.GetIndex()?1:0)));}
        _normalShelf.Visible=!opened&&!Alive(spatialOverlay);_railStatus.Visible=!opened;_desktopBar.GetNode<Control>("CompanyRail").Visible=!opened;_companyStatus.Visible=!opened;
        if (opened) _studioToastCompleted = 0;
        if (Alive(_noticePanel))
        {
            _noticePanel.Visible = !opened;
            if (_noticePanel.Visible) _refitActiveNotice?.Invoke();
        }
    }
    private void RefreshActivePanelCallback()
    {
        _tasksDirty = true;
        var top = _openPanels.FirstOrDefault(panel => panel.Visible);
        ArrangeManagementBackdrop(top);
        FocusBusinessWindow(top);
        _activePanelSelectAllAction = null;
        _activePanelEnterAction = null;
        if (top == null) return;
        if (_employeeWindowKeys.TryGetValue(top, out var register)) { register(); return; }
        // 检查是否是公司面板
        if (_companyPanel != null && GodotObject.IsInstanceValid(_companyPanel) && top == _companyPanel)
        {
            _activePanelSelectAllAction = () =>
            {
                _selectedCompanies.Clear();
                var devMgr = GetNodeOrNull<GameDevManager>("GameDevManager");
                if (devMgr == null) return;
                var all = BuildCompanyList(devMgr);
                foreach (var c in all) _selectedCompanies.Add(c.name);
                ApplyAllRowHighlights();
                _lastClickIndex = -1;
            };
        }
    }

    internal TouchContextInput TouchContext { get; } = new();

    public override void _EnterTree()
    {
        // Child nodes generate localized company and employee names in their _Ready callbacks.
        ModSandbox.Init();
        GlobalSettings.EnsureLoaded();
        Loc.Init();
        if (GetNodeOrNull<CompetitorAI>("CompetitorAI") is { } rivals)
            rivals.InfluencePublished += PublishIndustryInfluence;
    }

    public override void _Ready()
    {
        if (!SteamManager.RequireGameLicense(this)) return;
        SoundManager.HandleWindowClose(this, QuitGame);
        TreeExiting += StudioSaveLibrary.DrainRecoveryWrites;
        BindIronmanFocusSave();
        if (StudioMultiplayer.Instance is { } room) StudioHostHandoffDialog.Bind(this, room);
        if (!IndustryHeadless)
        {
            AddChild(new UiKeyboard());
            IndustryKernelMonthUndo.WarmSceneMetadata();
            if (GlobalSettings.AutoSaveEnabled && !GlobalSettings.MultiplayerCareerSaves)
                CampusPersistence.WarmCampaignMetadata();
        }
        else SetProcessInput(false);
        AddChild(TouchContext);

        UIScale = 1.0f; // Legacy widget metrics are logical units. The root Window scales them once.
        // Mod 桥接（必须先于 ApplyAll，供 GDScript Mod 使用）
        // 注册为 GDScript 全局单例，Mod 可直接用 ModBridge.add_money() 调用
        _modBridge = new ModBridge { Name = "ModBridge" };
        AddChild(_modBridge);
        _modBridge.Init(this);
        // 覆盖菜单释放后已悬挂的旧单例
        if (Engine.HasSingleton("ModBridge"))
            Engine.UnregisterSingleton("ModBridge");
        Engine.RegisterSingleton("ModBridge", _modBridge);

        // Mod 系统初始化
        ModManager.Init();

        ModAPI.Init(this);
        ModManager.ApplyAll(this);

        // DLC 系统（脚本执行在 DlcManager.ScanAll 内完成）
        DlcManager.ScanAll();
        DlcManager.Log("System", Loc.TrF("modui.log.started", ModManager.GameVersion));
        DlcManager.Log("System", Loc.TrF("modui.log.mods", ModManager.LoadedMods.Count, ModManager.ActiveScriptMods.Count));
        DlcManager.Log("System", Loc.Tr("modui.log.f9"));

        // 程序集 Mod 加载
        string asmModDir = ProjectSettings.GlobalizePath("res://mods/assemblies");
        ModAssemblyLoader.LoadAllFrom(asmModDir, this);


        // UI 补丁系统
        ModUIPatch.Init(this);



        ModMethodOverride.CallVoid("game_init_mod_loaded", ModMethodOverride.Args(), () => { });

        if (!IndustryHeadless) CreatePresentationLayers();

        // 节点引用必须在 _Ready 同步获取
        _res = GetNode<ResourceManager>("ResourceManager");
        _empMgr = GetNode<EmployeeManager>("EmployeeManager");
        _teamMgr = GetNode<TeamManager>("TeamManager");
        _techMgr = GetNode<TechManager>("TechManager");
        _devMgr = GetNode<GameDevManager>("GameDevManager");
        _competitor = GetNode<CompetitorAI>("CompetitorAI");
        ConnectRivalProductResearchExits();
        RegisterAutomationInboxRoute();
        _fanMgr = GetNode<FanManager>("FanManager");
        _roomMgr = GetNode<RoomManager>("RoomManager");
        GetViewport().Disable3D = true;

        // 动态创建子节点
        _debtMgr = new TechDebtManager { Name = "TechDebtManager" };
        AddChild(_debtMgr);
        _trendMgr = new MarketTrendManager { Name = "MarketTrendManager" };
        AddChild(_trendMgr);
        _achMgr = new AchievementManager { Name = "AchievementManager" };
        AddChild(_achMgr);
        _serverMgr = new ServerManager { Name = "ServerManager" };
        AddChild(_serverMgr);
        _tutorialMgr = new TutorialManager { Name = "TutorialManager" };
        AddChild(_tutorialMgr);
        var storyEvt = new StoryEvents { Name = "StoryEvents" };
        AddChild(storyEvt);
        _cardSystem = new CardSystem { Name = "CardSystem" };
        AddChild(_cardSystem);

        _soundMgr = new SoundManager { Name = "SoundManager" };
        AddChild(_soundMgr);
        CardUI.OnClickSound = () => _soundMgr?.PlayClick();

        // 新系统注册
        _sprintSys = new SprintSystem { Name = "SprintSystem" }; AddChild(_sprintSys);
        _crisisSys = new CrisisEventTree { Name = "CrisisEventTree" }; AddChild(_crisisSys);
        _dnaSys = new StudioDNA { Name = "StudioDNA" }; AddChild(_dnaSys);
        _audienceSys = new AudienceSystem { Name = "AudienceSystem" }; AddChild(_audienceSys);
        _calSys = new ReleaseCalendar { Name = "ReleaseCalendar" }; AddChild(_calSys);
        _liveOpsSys = new LiveOpsSystem { Name = "LiveOpsSystem" }; AddChild(_liveOpsSys);
        _brandSys = new BrandSystem { Name = "BrandSystem" }; AddChild(_brandSys);
        _legacySys = new FounderLegacy { Name = "FounderLegacy" }; AddChild(_legacySys);

        // ══════ 新系统注册 ══════
        _sprintSysEx = new SprintSystemEx { Name = "SprintSystemEx" }; AddChild(_sprintSysEx);
        _empSysEx = new EmployeeSystemEx { Name = "EmployeeSystemEx" }; AddChild(_empSysEx);
        _economySys = new EconomySystemEx { Name = "EconomySystemEx" }; AddChild(_economySys);
        _marketSys = new MarketSystemEx { Name = "MarketSystemEx" }; AddChild(_marketSys);
        _communitySys = new CommunitySystemEx { Name = "CommunitySystemEx" }; AddChild(_communitySys);
        _ipSysEx = new IPSystemEx { Name = "IPSystemEx" }; AddChild(_ipSysEx);
        _uiSysEx = new UISystemEx { Name = "UISystemEx" }; AddChild(_uiSysEx);
        _longTermSys = new LongTermSystemEx { Name = "LongTermSystemEx" }; AddChild(_longTermSys);
        var encyMgr = new EncyclopediaManager { Name = "EncyclopediaManager" }; AddChild(encyMgr);
        _victoryMgr = new VictoryManager { Name = "VictoryManager" }; AddChild(_victoryMgr);

        // 所有子节点就绪后再注册全局服务定位器
        Services.Initialize(this);
        CardUI.Init(this);
        // 游戏启动时重新执行 DLC 脚本（带完整 GameManager）
        DlcManager.ExecuteDlcScripts(this);
        ModMethodOverride.CallVoid("game_init_nodes_ready", ModMethodOverride.Args(), () => { });

        RenderingServer.SetDefaultClearColor(new Color(0.65f, 0.80f, 0.95f));

        // 延迟一帧执行重初始化，让加载页先渲染出来
        ModMethodOverride.CallVoid("game_init_before_start", ModMethodOverride.Args(),
            () => CallDeferred(nameof(BeginInitGame)));
    }

    private void CreatePresentationLayers()
    {
        var window = GetWindow();
        var previousScale = window.ContentScaleFactor;
        ApplyCareerUiScale(GlobalSettings.SelectedUiScalePercent());
        WindowLayoutStability.Attach(this, RefitWorkspaceWindows);
        TreeExiting += () => window.ContentScaleFactor = previousScale;
        UiTheme.Attach(window);
        // ── 加载页 ──
        var loadOverlay = new ColorRect { Color = UiTheme.Color("canvas") };
        loadOverlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(loadOverlay);

        var loadLabel = new Label
        {
            Text = Loc.Tr("ui.loading_game"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        loadLabel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        loadLabel.AddThemeFontSizeOverride("font_size", 28);
        loadLabel.AddThemeColorOverride("font_color", UiTheme.Color("ink"));
        loadOverlay.AddChild(loadLabel);
        _loadingOverlay = loadOverlay;

        // UI 层提前创建，供 BuildFounderCreationScreen 使用
        // _uiBg: 背景层（全屏遮罩、弹窗背景等不缩放元素）
        _uiBg = new Control();
        _uiBg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _uiBg.MouseFilter = Control.MouseFilterEnum.Pass;
        AddChild(_uiBg);
        // _uiLayer: 缩放层（所有交互组件在此，Scale = UIScale）
        _uiLayer = new Control();
        _uiLayer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _uiLayer.MouseFilter = Control.MouseFilterEnum.Ignore;
        _uiLayer.Scale = new Vector2(UIScale, UIScale);
        AddChild(_uiLayer);
    }

    private bool _careerInitialized;
    private long _guestRevision = -1;
    private void ApplyGuestCompany(StudioMultiplayer room)
    {
        if (!room.OfficeSeatSnapshotReady || room.SharedOffice.Clock.Revision == _guestRevision) return;
        var view = room.SharedOffice;
        var firm = view.Desk.Companies.First(f => f.Id == room.OfficeSelf);
        Founder.CompanyName = firm.Name;
        GameMonth = view.Clock.Month;
        if (_opening != null && EconomicRegionCatalog.ResolveRegion(view.Clock.Region, view.Clock.Economy) is { } region)
        {
            var economy = EconomicRegionCatalog.CanonicalEconomy(view.Clock.Economy) ?? EconomicRegionCatalog.DefaultEconomy(region);
            if (HomeRegion != region || HomeEconomy != economy) SetCurrentHeadquarters(region, economy);
        }
        if (_res.Money != firm.Cash.Value) _res.SetCashDuringPlay(firm.Cash.Value, "office_sync");
        _guestRevision = view.Clock.Revision;
        MarkHUDDirty();
    }
    private bool _committingOpening;
    private bool _initGameStarted;
    private bool _careerBootFailed;
    private bool _careerBootLoadingIronman;

    private void InitGame()
    {
        try { InitializeCareerAsync(null).GetAwaiter().GetResult(); }
        catch (System.Exception error) { AbortCareerBoot(error); }
    }

    // A rendered client asks for at most a few painted frames between the menu preparation and this scene's restore.
    // The wait is bounded and falls through if rendering is suspended; headless keeps the existing deferred timing.
    private void BeginInitGame()
    {
        if (_initGameStarted || _careerBootFailed) return;
        _initGameStarted = true;
        // Both display modes use the shared gate: desktop waits for a painted frame (bounded), while headless
        // yields one process frame before restore. The observed/cleanup path is identical for both.
        _ = BeginInitGameAfterPaintAsync();
    }

    private async System.Threading.Tasks.Task BeginInitGameAfterPaintAsync()
    {
        var tree = GetTree();
        try
        {
            var outcome = await StudioBootPaint.WaitAsync(tree, this);
            if (outcome == BootPaintOutcome.ContextLost || !GodotObject.IsInstanceValid(this) || !IsInsideTree())
            {
                // The scene went away during the bounded paint wait. Never initialize an abandoned scene;
                // release any root boot layer so it cannot keep intercepting input.
                if (GodotObject.IsInstanceValid(this)) DisableCareerBootSurface();
                StudioCareerBoot.Finish(tree, failed: true);
                return;
            }
            InitGame();
        }
        catch (System.Exception error)
        {
            AbortCareerBoot(error);
        }
    }

    // Latch the failed boot and strip every input surface from this half-restored scene. No retry is offered on the
    // same GameManager instance: InitializeCareerAsync may already have touched live collections before failing.
    private void DisableCareerBootSurface()
    {
        _careerBootFailed = true;
        _careerInitialized = false;
        SetProcess(false);
        SetProcessInput(false);
        SetProcessUnhandledInput(false);
        if (_uiBg != null) { _uiBg.Visible = false; _uiBg.MouseFilter = Control.MouseFilterEnum.Ignore; }
        if (_uiLayer != null) { _uiLayer.Visible = false; _uiLayer.MouseFilter = Control.MouseFilterEnum.Ignore; }
        if (_loadingOverlay != null) { _loadingOverlay.Visible = false; _loadingOverlay.MouseFilter = Control.MouseFilterEnum.Ignore; }
    }

    private void AbortCareerBoot(System.Exception error)
    {
        if (_careerBootFailed) return;
        try
        {
            GD.PushError($"[Boot] Career initialization failed: {error}");
            DisableCareerBootSurface();
            SceneTree tree = null;
            try { if (IsInsideTree()) tree = GetTree(); } catch (System.Exception) { }
            if (tree != null && GodotObject.IsInstanceValid(tree)) StudioCareerBoot.Finish(tree, failed: true);
            // Consume any one-shot menu handoff that this failed boot did not reach, so it cannot leak into a later load.
            try { MenuManager.GetLoadPathOverride(); } catch (System.Exception) { }
            try { MenuManager.TakePreparedLoad(null, out _, out _)?.Dispose(); } catch (System.Exception) { }
            bool wasLoad = GlobalSettings.LoadGame;
            GlobalSettings.LoadGame = GlobalSettings.NewGame = false;
            if (wasLoad) MenuManager.ReportLoadFailure(_careerBootLoadingIronman);
            if (tree == null || !GodotObject.IsInstanceValid(tree) || tree.ChangeSceneToFile("res://scenes/menu.tscn") != Error.Ok)
            {
                GD.PushError("[Boot] Could not return to the main menu after a career initialization failure.");
                try { tree?.Quit(1); } catch (System.Exception) { }
            }
        }
        catch (System.Exception cleanupError)
        {
            GD.PushError($"[Boot] Career boot cleanup failed: {cleanupError}");
            try { if (IsInsideTree()) GetTree().Quit(1); } catch (System.Exception) { }
        }
    }

    internal static bool PendingHistoricalOpening { get; set; }
    internal bool IsHistoricalOpening { get; private set; }

    private async System.Threading.Tasks.Task InitializeCareerAsync(WorldAnnualProgressUi progress)
    {
        if (_careerInitialized) return;
        // The opening form re-enters this method after the scene has consumed its launch request.
        if (PendingHistoricalOpening)
        {
            PendingHistoricalOpening = false;
            if (GlobalSettings.NewGame && !GlobalSettings.LoadGame && !GlobalSettings.MultiplayerCareerSaves)
                IsHistoricalOpening = true;
        }
        if (GlobalSettings.MultiplayerCareerSaves && StudioMultiplayer.Instance is { IsHost: false, OfficeSeatSnapshotReady: true } guestRoom) {
            var clock = guestRoom.SharedOffice.Clock;
            var region = clock.FoundingRegion ?? clock.Region ?? "NA";
            var economy = clock.FoundingRegion == null ? clock.Economy : clock.FoundingEconomy;
            SetCareerOpening(clock.OriginYear, region, WorldOpening.For(clock.OriginYear).Area(region).StandardCash, economy);
            if (EconomicRegionCatalog.ResolveRegion(clock.Region, clock.Economy) is { } headquarters)
                _opening = _opening with { HeadquartersRegion = headquarters,
                    HeadquartersEconomy = EconomicRegionCatalog.CanonicalEconomy(clock.Economy) ?? EconomicRegionCatalog.DefaultEconomy(headquarters) };
            Founder.CompanyName = guestRoom.SharedOffice.Desk.Companies.First(f => f.Id == guestRoom.OfficeSelf).Name;
            Founder.Name = guestRoom.State.Players.First(p => p.Id == guestRoom.LocalId).Name;
            Founder.HasCreated = true;
        }
        if (!GlobalSettings.LoadGame && _opening == null && WorldOpening.For(IndustryScenarioMods.NewCareerYear) is { } opening) {
            if (!IndustryHeadless && !Founder.HasCreated) { ShowOpeningForm(opening); return; }
            SetCareerOpening(opening.Year, "NA", opening.Area("NA").StandardCash);
        }
        var annualOpening = GlobalSettings.LoadGame || AnnualOpeningGuest || IsHistoricalOpening ? null :
            TakeAnnualCareerOpening(_opening?.Year ?? IndustryScenarioMods.NewCareerYear);
        _careerInitialized = true;
        _modalLock = 0; // 清空所有模态锁

        bool seedOpeningHouseholds = GlobalSettings.NewGame && !GlobalSettings.LoadGame;
        if (!GlobalSettings.LoadGame) GlobalSettings.NewGame = true;
        if (GlobalSettings.NewGame && !GlobalSettings.LoadGame)
        {
            GlobalSettings.InitializeCareerDifficulty(IsIronmanLocked ? GlobalSettings.Difficulty.Hard : _openingDifficulty);
            ResetLocalAutomation();
            _languageResearch = null;
            _roomMgr.InStarterGarage = true;
            _roomMgr.StudioExpansionPurchased = false;
            _roomMgr.ActiveCampusPreset = null;
            _calendar = new(0, 0, _opening?.Year ?? IndustryScenarioMods.NewCareerYear, StudioScenarioKind.Industry);
            GameMonth = 0;
            Industry = new() { Replay = Industry.Replay, AnnualHistory = annualOpening,
                Kernel = { Finance = { LegacyBasisAllocated = true } }, MarketGrowthEnabled = true, Frontiers = new() { ReceiptsAtPosting = true } };
            if (!AnnualOpeningGuest)
            {
                var market = Industry.Kernel.DynamicMarket;
                market.Enterprise = new DmEnterpriseState { EffectiveMonth = 1, LastCommittedMonth = 0 };
                market.Version = DmCoreState.CurrentVersion;
            }
            if (annualOpening != null)
            {
                if (_opening != null)
                {
                    OpeningAmount.TryRead(_opening.Capital, out var capital);
                    _res.RestoreOpeningWallet(capital);
                    _campusRegion = HomeRegion;
                }
                if (progress == null) ApplyAnnualIndustryHandoff();
                else
                {
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    foreach (var step in AnnualHandoffSteps())
                    {
                        if (timer.ElapsedMilliseconds < 12) continue;
                        progress.ShowTransfer(step);
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                        if (!IsInsideTree()) return;
                        timer.Restart();
                    }
                }
                InitializeTechnologyDiffusion();
                IndustryTech.HistoryOffset = _calendar.HistoryMonth(0);
                Industry.Portfolio ??= ReadCurrentPortfolio();
            }
            else
            {
                TechAvailability.InitializeNewCareer(CalendarYearAt(GameMonth));
                InitializeHistoricalOpeningLanguages(_calendar.StartYear);
                InitializeWorldTechnology();
                ApplyOpeningSnapshot();
                InitializeTechnologyDiffusion();
                InitializeInternetOpening();
                IndustryTech.InitializeHistoricalStart(_calendar);
                Industry.Portfolio = ReadCurrentPortfolio();
                ProjectIndustryFoundingWalls(WorldTechnology, IndustryTech);
                if (!AnnualOpeningGuest)
                {
                    _competitor.InitStudios();
                    SeedIndustryChronicle();
                    if (seedOpeningHouseholds) InitializeDmOpeningHouseholds();
                }
            }
            BeginIndustryCrisisCareer();
            RecordIndustryMilestone("founded", "industry.founded");
            MonthProgress = StudioStartMinute / (float)(_calendar.MonthLength(GameMonth) * MinutesPerDay);
            StartLegacyGeneration();
        }
        if (progress != null) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        bool loadFailed = false, loadingIronman = false;
        ModMethodOverride.CallVoid("game_init_before_load", ModMethodOverride.Args(), () =>
        {
            if (!GlobalSettings.LoadGame) return;
            string path = MenuManager.GetLoadPathOverride() ?? SavePath;
            loadingIronman = _careerBootLoadingIronman = StudioSaveLibrary.IsIronmanPath(path);
            loadFailed = !LoadGame(path, careerBoot: true);
            if (!loadFailed)
            {
                PauseAfterPlayerLoad();
                ModAPI.FireHooks(ModAPI.GameHook.OnGameLoad);
            }
        });
        if (loadFailed)
        {
            GlobalSettings.LoadGame = GlobalSettings.NewGame = false;
            StudioCareerBoot.Finish(GetTree(), failed: true);
            MenuManager.ReportLoadFailure(loadingIronman);
            if (GetTree().ChangeSceneToFile("res://scenes/menu.tscn") != Error.Ok)
            {
                GD.PushError("[Boot] Could not return to the main menu after a load failure.");
                GetTree().Quit(1);
            }
            return;
        }


        // ═══ 员工初始化：必须在 InitStartingHouse 之前（分配工位依赖员工列表）═══
        if (_empMgr.Employees.Count == 0 && !_loadedEmployeeRoster)
            _empMgr.InitStartingEmployees();
        if (GlobalSettings.NewGame && !_loadedEmployeeRoster && _teamMgr.Teams.Count == 0)
        {
            _teamMgr.InitStartingTeam();
            if (ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem)) EnsureTutorialContractOffer();
        }

        ModMethodOverride.CallVoid("game_init_before_new", ModMethodOverride.Args(),
            () =>
        {
            if (GlobalSettings.NewGame)
            {
                ModAPI.FireHooks(ModAPI.GameHook.OnGameStart);
                _legacySys.FoundedYear = GameYear;

                ResetIndoorStudios();
                BeginNewWorkplace();
                _roomMgr.InitStartingHouse();
                EnsureStarterGarageTitle();
                RestoreComputers(default, opening:true);

                // 创始人创建 — 新游戏且未创建则展示角色创建页面
                if (!Founder.HasCreated)
                {
                    BuildFounderCreationScreen();
                }
                else CorpActions.Init(this, _competitor);
                Engines.Clear();
                var starter = new GameEngine
                {
                    Name = Loc.Tr("devmenu.starter_engine"),
                    IsStarterEngine = true,
                    Generation = 1,
                    AppliedTechs = new List<string> { "2d_v1" },
                    BizModel = EngineBizModel.Closed,
                    Reputation = 10
                };
                starter.UpdateCapabilities();
                starter.DerivePerks();
                Engines.Add(starter);
                RegisterEngineTechnicalRelease(starter, 0);
            }
        });

        if (GlobalSettings.NewGame && !GlobalSettings.LoadGame && Founder.HasCreated) {
            if (progress != null) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            InstallOpeningEconomy(); CaptureOpeningPresets();
            if (GlobalSettings.MultiplayerCareerSaves && StudioMultiplayer.Instance is { IsHost: false } clientRoom)
                ApplyGuestCompany(clientRoom);
        }
        if (progress != null && Founder.HasCreated) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        ModMethodOverride.CallVoid("game_init_hud", ModMethodOverride.Args(),
            () =>
        {
            if (!Founder.HasCreated)
                CallDeferred(nameof(InitHUDPostFounder));
            else
            {
                BuildHUD();
                CallDeferred(nameof(StartTutorialDeferred));
            }
        });

        // 移除加载遮罩
        if (_loadingOverlay != null)
        {
            _loadingOverlay.QueueFree();
            _loadingOverlay = null;
        }

        StudioCareerBoot.Finish(GetTree(), desktopBrand: ActiveStudioOsBrand);
        _achMgr.InitAchievements();
        _achMgr.CheckNow();
        ModMethodOverride.CallVoid("game_init_complete", ModMethodOverride.Args(), () => { });
        Callable.From(_modBridge.LaunchConversion).CallDeferred();
        if (CanCheckpointIronman) _ = QueueIronmanSave(force: false);
        if (_ironmanRecoveryNotice) Callable.From(() => ShowToast(Loc.Tr("ironman.mode"), Loc.Tr("ironman.recovered"), DeskGold)).CallDeferred();
    }

    /// <summary>延迟构建全部 HUD（创始人创建后或开局时）</summary>
    private void InitHUDPostFounder()
    {
        BuildHUD();

        if (!Founder.HasCreated)
        {
            // HUD 已建但创始人还在设置 → 只保留创始人画面可见
            for (int i = 0; i < _uiLayer.GetChildCount(); i++)
                if (_uiLayer.GetChild(i) is Control c)
                    c.Visible = false;
            // 还原创始人画面
            for (int i = _uiLayer.GetChildCount() - 1; i >= 0; i--)
                if (_uiLayer.GetChild(i) is ColorRect cr) { cr.Visible = true; break; }
            for (int i = _uiLayer.GetChildCount() - 1; i >= 0; i--)
            {
                var child = _uiLayer.GetChild(i);
                if (child is ColorRect cr && cr.Visible)
                {
                    // 显示它的子节点（创始人卡片）
                    foreach (Node grandchild in cr.GetChildren())
                        if (grandchild is Control gc)
                            gc.Visible = true;
                    break;
                }
            }
        }

    }

    private void StartTutorialDeferred()
    {
        if (!GlobalSettings.NewGame || GlobalSettings.LoadGame || !Founder.HasCreated) return;
        if (_tutorialMgr.TutorialCompleted || _tutorialMgr.Active || _tutorialOfferPending || _tutorialOfferOpen) return;
        // Hold the opening time even while desktop layout delays the tutorial prompt.
        if (!GlobalSettings.MultiplayerCareerSaves && !IndustryHeadless)
            PauseIndustryClock(keepMonthFraction: true);
        _tutorialOfferPending = true;
    }

    public override void _Process(double delta)
    {
        if (_committingOpening) return;
        if (_careerBootFailed) return;
        StudioSaveLibrary.PumpRecoveryWrites();
        if (_monthWaitingForRecovery)
        {
            FinishMonthPresentationIfReady();
            if (_monthWaitingForRecovery) return;
        }
        if (_careerDeleteInProgress || _careerQuitting) return;
        if (_ironmanLeaving) { UpdateIronmanSaves(); return; }
        const string method = "game_process_tick";
        if (ModMethodOverride.HasHooks(method))
            ModMethodOverride.CallVoid(method, ModMethodOverride.Args(("delta", delta)), () => ProcessGameTick(delta));
        else
            ProcessGameTick(delta);
        UpdateIronmanSaves();
    }

    private void ProcessGameTick(double delta)
    {
        if (_careerInitialized && GlobalSettings.MultiplayerCareerSaves && StudioMultiplayer.Instance is { IsHost: false, State.Phase: StudioMatchPhase.Office } client)
        {
            ApplyGuestCompany(client);
            UpdateHUDTimeSensitive();
            if (_hudNeedsFullRefresh) { _hudNeedsFullRefresh = false; UpdateHUDFull(); }
            return;
        }
        if (GlobalSettings.MultiplayerCareerSaves && StudioMultiplayer.Instance is not { IsHost: true, State.Phase: StudioMatchPhase.Office }) return;
        if (_careerInitialized && !IndustryHeadless && HasIndustryCampaign && (DuePlayerAcquisition || PendingPlayerAcquisition != null))
        {
            U08ShowSettlement();
            return;
        }
        if (!_careerInitialized || _res == null || _gameOver || AcquisitionCareerStopped) return;
        if (OfficeBuilding) return;
        if (IndustryHeadless) { RefreshIndustryHeadlessInbox(); return; }
        UpdateTutorialPresentation();
        UpdateDesktopPresentation();

        if (HasStudioClock && !Paused)
            TickStudioCareer(delta);
        UpdateHUDTimeSensitive();
        if (_hudNeedsFullRefresh || ++_hudFrameCounter % 30 == 0)
        {
            _hudNeedsFullRefresh = false;
            UpdateHUDFull();
            UpdateProductionBrief();
        }
        if (_rosterRefreshers.Count != 0)
        {
            _rosterRefreshTime += delta;
            if (_rosterRefreshTime >= 0.2)
            {
                _rosterRefreshTime = 0;
                RefreshRosterWindows();
            }
        }
        if (!HasStudioClock || Paused) return;

        // 开发分数每0.5秒刷新
        _scoreUpdateTimer += (float)delta;
        if (_scoreUpdateTimer > 0.5f) { _scoreUpdateTimer = 0; _devScoreUpdater?.Invoke(); }


        // 公司列表面板实时刷新（暂时完全禁用——跟其他面板有冲突）
        // TODO: 之后改为信号驱动而不是轮询刷新
        // if (_companyPanel != null && ...)
    }

    public override void _Input(InputEvent @event)
    {
        if (_presentingIndustryMonthClose)
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_careerDeleteInProgress || StudioCareerBoot.Active(GetTree())) return;
        var viewport = GetViewport();
        UiKeyboard.ReleaseEditorOnOutsideClick(viewport, @event);
        if (UiKeyboard.CancelComposition(viewport, @event)) return;
        if (OfficeBuilding) { _officeEditor.HandleShortcuts(@event); return; }
        if (_gameOver || StudioArcade.RouteInput(@event, GetViewport())) return;
        // Leave GUI capture intact. Ordinary motion has no global action after arcade routing.
        if (@event is InputEventMouseMotion)
        {
            if (ModMethodOverride.HasHooks("game_process_input")) DispatchHookedInput(@event);
            return;
        }
        if (HandleTutorialInput(@event)) return;
        if (_saveLoadPanel is StudioSaveFolder folder && folder.IsVisibleInTree() && @event is InputEventKey fileKey)
        {
            if (fileKey.Keycode == Key.Escape && fileKey.Pressed && !fileKey.Echo && folder.CancelRename()) { viewport.SetInputAsHandled(); return; }
            if (fileKey.Keycode != Key.Escape) return;
        }
        if (@event is InputEventKey {Pressed:true,Echo:false} key && !UiKeyboard.IsTextInput(viewport.GuiGetFocusOwner()) && !IsAnyModalOpen){
            if(key.Keycode==Key.Tab && HasIndustryCampaign && (Alive(spatialOverlay)||!IsUIPanelOpen) && CanUseDeskWindows){ToggleBuildOverlay();viewport.SetInputAsHandled();return;}
            if(Alive(spatialOverlay)&&key.Keycode==Key.Escape){spatialExit?.Invoke();viewport.SetInputAsHandled();return;}
            if(Alive(spatialOverlay)&&key.Keycode==Key.R){spatialRotate?.Invoke();viewport.SetInputAsHandled();return;}
            if(Alive(spatialOverlay)&&key.Keycode==Key.V){(_campusView as CampusBuildViewport)?.ToggleCamera();viewport.SetInputAsHandled();return;}
        }
        if (@event is InputEventKey { Pressed: true, Echo: false } saveKey && DeskShortcuts.Matches(DeskShortcuts.QuickSave, saveKey) &&
            HasStudioClock && !IsAnyModalOpen && !IsExpandedSheet(_saveLoadPanel) && !UiKeyboard.IsTextInput(viewport.GuiGetFocusOwner()) &&
            !(saveKey.Keycode is Key.Enter or Key.KpEnter && DeskShortcuts.AcceptsEnter(viewport.GuiGetFocusOwner())))
        {
            QuickSave();
            viewport.SetInputAsHandled();
            return;
        }
        if (HandleTaskbarKey(@event) || HandleDesktopKey(@event)) return;
        if (@event is InputEventKey { Keycode: Key.Escape } escape)
        {
            if (escape.Pressed && !escape.Echo && !TryCloseTopPage())
                TogglePauseMenu();
            viewport.SetInputAsHandled();
            return;
        }
        if (@event is InputEventKey && UiKeyboard.IsTextInput(viewport.GuiGetFocusOwner())) return;
        if (HasIndustryCampaign && @event is InputEventKey step &&
            (DeskShortcuts.Matches(DeskShortcuts.Month, step) || DeskShortcuts.Matches(DeskShortcuts.AlternateMonth, step)) &&
            !(step.Keycode is Key.Enter or Key.KpEnter && DeskShortcuts.AcceptsEnter(viewport.GuiGetFocusOwner())))
        {
            if (step.Pressed && !step.Echo && AdvanceIndustryOneMonth()) viewport.SetInputAsHandled();
            return;
        }
        if (@event is InputEventKey { Keycode: Key.Space } space && HasStudioClock)
        {
            if (space.Pressed && !space.Echo) ToggleStudioClock();
            GetViewport().SetInputAsHandled();
            return;
        }
        // Mod 注册的自定义按键（在 ProcessGameInput 之前拦截）
        if (@event is InputEventKey ek && ek.Pressed && !ek.Echo)
        {
            var bridge = GetNodeOrNull<ModBridge>("ModBridge");
            if (bridge != null && bridge.HandleRegisteredKey(ek))
            {
                GetViewport().SetInputAsHandled();
                return;
            }
        }
        if (ModMethodOverride.HasHooks("game_process_input")) DispatchHookedInput(@event);
        else ProcessGameInput(@event);
    }

    private void DispatchHookedInput(InputEvent @event)
    {
        var args = ModMethodOverride.Args(("event", @event));
        ModMethodOverride.CallVoid("game_process_input", args, () => ProcessGameInput(@event));
    }

    private void ProcessGameInput(InputEvent @event)
    {
        // 全局 UI 点击音效
        if (@event is InputEventMouseButton btnEv && btnEv.Pressed && btnEv.ButtonIndex == MouseButton.Left)
        {
            _soundMgr?.PlayClick();
        }

        bool uiOpen = IsUIPanelOpen;
        var vp = GetViewport();

        // ── 右键击中时，先关闭已有的上下文菜单 ──
        if (_ctxMenuOpen && @event is InputEventMouseButton rmb && rmb.Pressed && rmb.ButtonIndex == MouseButton.Right)
        {
            foreach (var c in _uiLayer.GetChildren())
                if (c is PopupMenu pm && (pm.Name == "_ctxMenu" || pm.Name == "_batchMenu"))
                { pm.Hide(); pm.QueueFree(); }
            _ctxMenuOpen = false;
            // 不 SetInputAsHandled，让右键穿透到下层控件
        }

        // ── 面板打开时：_Input 先于 GUI，在这里拦截 Ctrl+A/Enter，屏蔽鼠标 ──
        if (uiOpen)
        {
            if (@event is InputEventKey ke && ke.Pressed && !ke.Echo)
            {
                if (vp.GuiGetFocusOwner() is LineEdit or TextEdit ||
                    ke.Keycode is Key.Enter or Key.KpEnter && DeskShortcuts.AcceptsEnter(vp.GuiGetFocusOwner())) return;
                // Ctrl+A 全选 — 统一通过 _activePanelSelectAllAction
                if (ke.Keycode == Key.A && !ke.AltPressed && (ke.CtrlPressed || ke.MetaPressed))
                {
                    _activePanelSelectAllAction?.Invoke();
                    vp.SetInputAsHandled();
                    return;
                }
                // Enter
                if (ke.Keycode == Key.Enter && _activePanelEnterAction != null)
                {
                    _activePanelEnterAction();
                    vp.SetInputAsHandled();
                    return;
                }
                return;
            }
            // 面板打开时屏蔽鼠标拖拽/旋转/缩放
            if (@event is InputEventMouseButton rmb2 && rmb2.ButtonIndex == MouseButton.Right)
            {
                // 右键：先关闭已有上下文菜单，然后穿透到下层控件
                foreach (var c in _uiLayer.GetChildren())
                    if (c is PopupMenu pm && (pm.Name == "_ctxMenu" || pm.Name == "_batchMenu"))
                        { pm.Hide(); pm.QueueFree(); }
                // 不 return，让右键继续传递给下层 GUI
            }
            else if (@event is InputEventMouse)
                return;
        }

        // ── 快捷键 ──
        if (TryHandleStudioRateKey(@event)) return;
        if (@event is InputEventKey ke2 && ke2.Pressed)
        {
            // F9：Mod 日志查看（F8 在编辑器中已被调试器占用）
            if (ke2.Keycode == Key.F9)
            {
                ShowModLog();
                vp.SetInputAsHandled();
                return;
            }
            // C：打开卡牌抽屉（仅主界面无弹窗时）
            if (!ke2.Echo && DeskShortcuts.Matches(DeskShortcuts.Cards, ke2) && !IsUIPanelOpen &&
                !(ke2.Keycode is Key.Enter or Key.KpEnter && DeskShortcuts.AcceptsEnter(vp.GuiGetFocusOwner())))
            {
                CardUI.ToggleDrawer();
                vp.SetInputAsHandled();
                return;
            }
            // F1：打开游戏百科
            if (ke2.Keycode == Key.F1)
            {
                _uiSysEx?.ShowEncyclopedia();
                vp.SetInputAsHandled(); return;
            }
            // F2：打开成就馆
            if (ke2.Keycode == Key.F2)
            {
                _uiSysEx?.ShowAchievementGallery();
                vp.SetInputAsHandled(); return;
            }
        }
    }

    private bool TryCloseTopPage()
    {
        Node top = null;
        foreach (var page in GetTree().GetNodesInGroup(UiEscape.Pages))
            if (IsAncestorOf(page) && page.GetViewport() == GetViewport()) top = UiEscape.Frontmost(top, page);
        if (_uiLayer == null) return false;
        foreach (var child in _uiLayer.GetChildren())
        {
            if (child == _noticePanel) continue;
            if (child == _founderOverlay || child == _pausePanel || child == _saveLoadPanel ||
                child is Panel panel && child != _tooltipPanel && child != _desktopBar && (panel.MouseFilter != Control.MouseFilterEnum.Ignore || _openPanels.Contains(panel)))
                top = UiEscape.Frontmost(top, child);
        }
        if (top == null) return false;
        if (top == _pausePanel) ClosePauseMenu();
        else if (top == _saveLoadPanel) CloseSaveLoad();
        else if (top is Panel managed && _openPanels.Contains(managed))
        {
            Callable? back = managed.HasMeta(DeskReturnAction) ? managed.GetMeta(DeskReturnAction).AsCallable() : null;
            CloseManagementPanel(managed);
            back?.Call();
        }
        else if (top.IsInGroup(UiEscape.Pages)) UiEscape.Dismiss(top);
        else top.QueueFree();
        return true;
    }

    private static bool IsExpandedSheet(Panel host) => host is DragPanel window ? !window.IsMinimized : host != null &&
        !host.GetChildren().OfType<DragPanel>().Any(window => window.IsMinimized);

    private bool IsUIPanelOpen => _openPanels.Any(panel => panel.Visible) ||
        IsExpandedSheet(_saveLoadPanel) || IsExpandedSheet(_pausePanel) || IsAnyModalOpen;
    private int _modalLock;
    private ColorRect _founderOverlay;
    public bool IsAnyModalOpen
    {
        get => _modalLock > 0;
        set => _modalLock = Mathf.Max(0, _modalLock + (value ? 1 : -1));
    }

    /// <summary>工具栏调用的速度设置</summary>
    public void SetGameSpeed(int speed)
    {
        SetStudioMultiplier(Mathf.Clamp(speed, 1, 8));
    }

    /// <summary>工具栏调用的新建项目</summary>
    public void StartNewProject()
    {
        if (IsUIPanelOpen) return;
        OpenDeskProjectWizard();
    }

    public void CloseAll() => CloseAll(keepMinimized: false);

    private void CloseAll(bool keepMinimized)
    {
        CloseUnprotectedManagementPanels(keepMinimized);
        var minimized = _openPanels.OfType<DragPanel>().Where(panel => panel.IsMinimized);
        if (!keepMinimized || !minimized.Any(panel => _openPopup?.OwnsPanel(panel) == true))
        {
            _openPopup?.Close();
            _openPopup = null;
            _devScoreUpdater = null;
        }
        if (!keepMinimized || !minimized.Any(panel => _openDevPopup?.OwnsPanel(panel) == true))
        {
            _openDevPopup?.Close();
            _openDevPopup = null;
        }
        _modalLock = 0;
        HideTooltip();
    }

    public void SetDevScoreUpdater(Action updater) => _devScoreUpdater = updater;

    // ══════════════════ Mod 方法覆写辅助 ══════════════════
    private void DoMonthPhase(ModAPI.MonthlyPhase phase, Action impl)
    {
        string methodName = "monthly_" + phase.ToString();
        try
        {
            void RunPhase() => ModMethodOverride.CallVoid(methodName, ModMethodOverride.Args(("phase", phase.ToString())), impl);
            GameplayInterceptors.Month("month." + phase, GameMonth, RunPhase);
        }
        catch (Exception e)
        {
            GD.PrintErr($"[MonthPhase] Error in {phase}: {e.Message}\n{e.StackTrace}");
            throw;
        }
    }

    private bool _saveAfterMonth;
    private List<Action> _monthPublications;

    // A screenshot or platform notification cannot be undone once it leaves the game.
    internal void PublishAfterMonth(Action publish)
    {
        if (_closingMonth) (_monthPublications ??= new()).Add(publish);
        else publish();
    }

    private void OnMonthEnd()
    {
        if (_careerQuitting || IronmanClockBlocked || MultiplayerMonthCloseBlocked) return;
        if (IsIronmanCareer && !FlushIronman(force: false))
        {
            _ironmanPrecloseSaveFailed = true;
            ShowIronmanSaveResult(false);
            return;
        }
        if (AcquisitionCareerStopped || DuePlayerAcquisition) return;
        int previousMonth = GameMonth;
        StudioMonthTransaction.Close(new StudioMonthHost(this), ref _closingMonth, ref _monthPublications, ref _saveAfterMonth,
            IsIronmanCareer ? FinishIronmanMonth : null);
        if (HasIndustryCampaign && GameMonth != previousMonth && Kernel.Month == GameMonth && Industry.LastMonth == GameMonth)
            RefreshCommittedDmUnitViews();
        CompleteDuePlayerAcquisition();
    }

    private void CloseStudioMonth()
    {
        if (!StudioMonthTransaction.TryAdvanceClock(new StudioMonthHost(this))) return;
        TechAvailability.AdvanceMonth(CalendarYearAt(GameMonth), GameMonth);
        if (HasIndustryCampaign)
        {
            RunStudioMonthPhases();
            return;
        }
        CloseLegacyStudioMonth();
    }

    private void CloseLegacyStudioMonth()
    {
        _cardSystem.CloseMonth(GameMonth);
        _res.OpenMonthlyLedger();
        CloseClimateService();
        ApplyStep6ModCommands();
        _techMgr.BeginEngineRevenueMonth();
        RenewSupplyDiscounts();
        if (HasIndustryCampaign && LegacyTalents.Advance(1 / (double)BaseMonthSpeed) && !IndustryHeadless)
            PublishAfterMonth(() => ShowToast(Loc.Tr("legacy.point_earned"), Loc.TrF("legacy.available", LegacyTalents.Available), DeskTeal));

        DoMonthPhase(ModAPI.MonthlyPhase.IPUniverseTick, MonthEndPhase_IPUniverseTick);
        DoMonthPhase(ModAPI.MonthlyPhase.BlackSwanTick, MonthEndPhase_BlackSwanTick);
        DoMonthPhase(ModAPI.MonthlyPhase.AchievementCardCheck, MonthEndPhase_AchievementCardCheck);
        DoMonthPhase(ModAPI.MonthlyPhase.DebtCrashRecovery, MonthEndPhase_DebtCrashRecovery);
        if (!HasIndustryCampaign) PayDeferredGameSales();
        DoMonthPhase(ModAPI.MonthlyPhase.PaySalaries, MonthEndPhase_PaySalaries);
        DoMonthPhase(ModAPI.MonthlyPhase.PayRent, MonthEndPhase_PayRent);
        CloseCompanyAdministrativeCosts();
        DoMonthPhase(ModAPI.MonthlyPhase.StoryEventsTick, MonthEndPhase_StoryEventsTick);
        DoMonthPhase(ModAPI.MonthlyPhase.QuarterlyReport, MonthEndPhase_QuarterlyReport);
        DoMonthPhase(ModAPI.MonthlyPhase.IndustryNews, MonthEndPhase_IndustryNews);
        DoMonthPhase(ModAPI.MonthlyPhase.WindInsuranceDecay, MonthEndPhase_WindInsuranceDecay);
        // Development can release a team before payroll closes its final month of work.
        var developingTeams = _teamMgr.Teams.Where(t => t.Task == TeamTask.DevelopGame &&
            t.CurrentProject?.Phase == DevPhase.Developing).ToList();
        DoMonthPhase(ModAPI.MonthlyPhase.TeamDevelopment, MonthEndPhase_TeamDevelopment);
        _crisisSys.ProcessDueEvents();
        DoMonthPhase(ModAPI.MonthlyPhase.TeamChemistry, MonthEndPhase_TeamChemistry);
        DoMonthPhase(ModAPI.MonthlyPhase.EmployeeExpSettle, () => MonthEndPhase_EmployeeExpSettle(developingTeams));
        RetireDueStaff();
        if (_gameOver)
        {
            _res.CloseMonthlyLedger();
            DoMonthPhase(ModAPI.MonthlyPhase.AutoSave, MonthEndPhase_AutoSave);
            return;
        }
        DoMonthPhase(ModAPI.MonthlyPhase.ConsoleLifecycle, MonthEndPhase_ConsoleLifecycle);
        if (HasIndustryCampaign) PayDeferredGameSales();
        DoMonthPhase(ModAPI.MonthlyPhase.MonthlySales, MonthEndPhase_MonthlySales);
        DoMonthPhase(ModAPI.MonthlyPhase.EmployeeFatigueTick, MonthEndPhase_EmployeeFatigueTick);
        DoMonthPhase(ModAPI.MonthlyPhase.TechDebtTick, MonthEndPhase_TechDebtTick);
        DoMonthPhase(ModAPI.MonthlyPhase.MarketTrendTick, MonthEndPhase_MarketTrendTick);
        DoMonthPhase(ModAPI.MonthlyPhase.NewSystemsTick, MonthEndPhase_NewSystemsTick);
        DoMonthPhase(ModAPI.MonthlyPhase.LoanProcessing, MonthEndPhase_LoanProcessing);
        DoMonthPhase(ModAPI.MonthlyPhase.FanUpdate, MonthEndPhase_FanUpdate);
        DoMonthPhase(ModAPI.MonthlyPhase.PlayerTrustDecay, MonthEndPhase_PlayerTrustDecay);
        DoMonthPhase(ModAPI.MonthlyPhase.EmployeePoaching, MonthEndPhase_EmployeePoaching);
        if (_gameOver) { _res.CloseMonthlyLedger(); return; }
        DoMonthPhase(ModAPI.MonthlyPhase.CompetitorTick, MonthEndPhase_CompetitorTick);
        DoMonthPhase(ModAPI.MonthlyPhase.AudienceTick, MonthEndPhase_AudienceTick);
        DoMonthPhase(ModAPI.MonthlyPhase.ServerMonthlyTick, MonthEndPhase_ServerMonthlyTick);
        DoMonthPhase(ModAPI.MonthlyPhase.LiveOpsTick, MonthEndPhase_LiveOpsTick);
        DoMonthPhase(ModAPI.MonthlyPhase.FounderLegacyTick, MonthEndPhase_FounderLegacyTick);
        DoMonthPhase(ModAPI.MonthlyPhase.ResourceMonthEnd, MonthEndPhase_ResourceMonthEnd);
        DoMonthPhase(ModAPI.MonthlyPhase.EngineMaintenance, MonthEndPhase_EngineMaintenance);
        DoMonthPhase(ModAPI.MonthlyPhase.OutsourceTick, MonthEndPhase_OutsourceTick);
        DoMonthPhase(ModAPI.MonthlyPhase.AnnualAwards, MonthEndPhase_AnnualAwards);
        DoMonthPhase(ModAPI.MonthlyPhase.EmployeeSatisfaction, MonthEndPhase_EmployeeSatisfaction);
        if (_gameOver) { _res.CloseMonthlyLedger(); return; }
        DoMonthPhase(ModAPI.MonthlyPhase.PublishingMonthly, MonthEndPhase_PublishingMonthly);
        DoMonthPhase(ModAPI.MonthlyPhase.EngineMonthlyTick, MonthEndPhase_EngineMonthlyTick);
        foreach (var employee in _empMgr.Employees)
        {
            employee.CrowdedWorkdaysThisMonth = 0;
            employee.SickWorkdaysThisMonth = 0;
            employee.PersonalLeaveWorkdays = 0;
        }
        foreach (var team in _teamMgr.Teams) team.ResetVacationMonth();
        _teamMgr.ScheduleAutoVacations(_autoVacationThreshold);
        DoMonthPhase(ModAPI.MonthlyPhase.ContractRefresh, MonthEndPhase_ContractRefresh);
        DoMonthPhase(ModAPI.MonthlyPhase.FanPetition, MonthEndPhase_FanPetition);
        DoMonthPhase(ModAPI.MonthlyPhase.EraMilestone, MonthEndPhase_EraMilestone);
        DoMonthPhase(ModAPI.MonthlyPhase.AchievementCheck, MonthEndPhase_AchievementCheck);
        CloseCorporateResearchMonth();
        SettleFoundryMonth();
        SettleFranchiseMonth();
        CloseCompanyCampusOperations();
        CloseCompanyPublicFunding();
        TickIndustryCampaign();
        TickTalentMarket();
        TickAutomaticTalentRecruitment();
        CloseOfficeComputers();
        DoMonthPhase(ModAPI.MonthlyPhase.GameOverCheck, MonthEndPhase_GameOverCheck);
        ObserveCompanyInsuranceRisk();
        ExpireStudioEvents();
        if (_gameOver)
        {
            MonthEndPhase_ProfitLogging();
            _res.CloseMonthlyLedger();
            PublishMonthlyInbox();
            DoMonthPhase(ModAPI.MonthlyPhase.AutoSave, MonthEndPhase_AutoSave);
            return;
        }
        _empMgr.ReturnTrainees(BusinessDay);
        DoMonthPhase(ModAPI.MonthlyPhase.TutorialTick, MonthEndPhase_TutorialTick);
        DoMonthPhase(ModAPI.MonthlyPhase.VictoryCheck, MonthEndPhase_VictoryCheck);
        DoMonthPhase(ModAPI.MonthlyPhase.ProfitLogging, MonthEndPhase_ProfitLogging);
        _res.CloseMonthlyLedger();
        PublishMonthlyInbox();
        DoMonthPhase(ModAPI.MonthlyPhase.AutoSave, MonthEndPhase_AutoSave);

        ModAPI.FireHooks(ModAPI.GameHook.AfterMonthEnd);
    }

    // ══════════════════ 月度阶段实现 ══════════════════
    private void MonthEndPhase_IPUniverseTick()
    {
        SettleCatalogueLicenses();
        IPManager.MonthlyTick();
        if (GameMonth % 12 == 0) IPManager.YearlyTick();
    }

    private void MonthEndPhase_BlackSwanTick()
    {
        if (!ModAPI.IsFeatureEnabled("feature.blackswan")) return;
        BlackSwanManager.MonthlyTick(this);
    }

    private void MonthEndPhase_AchievementCardCheck()
    {
        if (GameMonth % 3 == 0) AchievementCard.Check(this);
    }

    private void MonthEndPhase_DebtCrashRecovery()
    {
        if (_debtMgr.CrashRecoveryMonths > 0)
        {
            foreach (var team in _teamMgr.Teams)
                if (team.Task != TeamTask.Refactor && team.Task != TeamTask.None)
                    team.Task = TeamTask.Refactor;
        }
    }

    private void MonthEndPhase_PaySalaries()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem)) return;
        ModAPI.FireHooks(ModAPI.GameHook.BeforeMonthlySalary);
        if (!ModAPI.IsCancelled(ModAPI.GameHook.BeforeMonthlySalary))
        {
            FollowTalentMarketWages();
            _empMgr.PaySalaries();
        }
        ModAPI.FireHooks(ModAPI.GameHook.AfterMonthlySalary);
    }

    private void MonthEndPhase_PayRent()
    {
        _roomMgr.PayMonthlyRent();
    }

    private void MonthEndPhase_StoryEventsTick()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.StoryEventSystem)) return;
        bool hasActiveDev = GameMonth > 0 && _teamMgr.Teams.Any(t => t.Task == TeamTask.DevelopGame &&
            t.CurrentProject is { IsReleased: false, Phase: DevPhase.Developing or DevPhase.Polishing, MonthsSpent: >= 1 });
        var storyEvt = GetNode<StoryEvents>("StoryEvents");
        if (hasActiveDev)
        {
            if (IndustryReplay.For("month").Next(100) < 10)
                storyEvt.PickInternalEvent();
            if (IndustryReplay.For("month").Next(100) < 3)
                storyEvt.GainInspirationFragment(3 + IndustryReplay.For("month").Next(3));
            foreach (var team in _teamMgr.Teams)
                if (team.Task == TeamTask.DevelopGame && team.CurrentProject != null && IndustryReplay.For("month").Next(100) < 8)
                    storyEvt.PickInspirationGamble(team.CurrentProject, team);
        }
        if (GameMonth > 0 && IndustryReplay.For("month").Next(100) < 12)
            storyEvt.PickFanCommunityEvent();
        if (GameMonth > 0) storyEvt.PickJuicyEvent();
    }

    private void MonthEndPhase_QuarterlyReport()
    {
        if (GameMonth % 3 == 0)
        {
            ModAPI.FireHooks(ModAPI.GameHook.OnQuarterlyReport);
            GetNode<StoryEvents>("StoryEvents").ShowQuarterlyReview();
        }
    }

    private void MonthEndPhase_IndustryNews()
    {
        GetNode<StoryEvents>("StoryEvents").GenerateIndustryNews();
    }

    private void MonthEndPhase_WindInsuranceDecay()
    {
        for (int i = WindInsurances.Count - 1; i >= 0; i--)
        {
            var w = WindInsurances[i];
            w.MonthsLeft--;
            if (w.MonthsLeft <= 0) WindInsurances.RemoveAt(i);
            else WindInsurances[i] = w;
        }
    }

    private void MonthEndPhase_TeamDevelopment()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem)) return;
        var polishingAtStart = _devMgr.Projects.Where(p => p.Phase == DevPhase.Polishing).ToList();
        var polished = new HashSet<GameProject>();
        bool hasIdleTeam = false;
        foreach (var team in _teamMgr.Teams)
        {
            switch (team.Task)
            {
                case TeamTask.DevelopGame:
                    if (!IsManaged(team.CurrentProject) && _sprintSys.ShouldPlanSprint(team))
                        QueueSprintPlanning(team);
                    _devMgr.ProcessMonthlyDev(team);
                    if (team.CurrentProject is { Phase: DevPhase.Polishing } project && polished.Add(project))
                        _devMgr.ProcessMonthlyPolish(team);
                    if (team.CurrentProject?.Phase != DevPhase.ConceptPlanning) _crisisSys.CheckEvents(team.CurrentProject, team);
                    break;
                case TeamTask.None:
                    hasIdleTeam = true;
                    break;
                case TeamTask.ResearchTech:
                    _techMgr.AdvanceTeamResearch(team);
                    break;
                case TeamTask.Outsource:
                    if (AdvanceExecutiveContract(team)) break;
                    if (!IndustryProjectWorkBlocked && team.CurrentProject != null && team.CurrentProject.Phase == DevPhase.Developing && team.Members.Any(e => team.ProductionAttendance(e, WorkMonthDays) > 0))
                    {
                        var proj = team.CurrentProject;
                        if (!B07EnsureGameEngine(proj, team)) break;
                        float halfSpeed = _devMgr.CalculateDevSpeed(team, proj) * 0.5f * team.MonthlyWorkShare(WorkMonthDays);
                        float prog = halfSpeed / proj.ProductionWorkMonths;
                        proj.CreditDesignDirection(Mathf.Min(1f, proj.DevProgress + prog));
                        proj.DevProgress = Mathf.Min(1f, proj.DevProgress + prog);
                        float bugRate = _debtMgr.ComputeTotalDebt() > 40 ? 3f : _debtMgr.ComputeTotalDebt() > 20 ? 1.5f : 0.5f;
                        proj.BugCount += (int)(bugRate * 0.5f);
                        if (proj.TechDebt > 0)
                            proj.ApplyCappedDebtChange(proj.TechDebt * 0.02f);
                    }
                    break;
                case TeamTask.Refactor:
                    float attendance = team.Members.Select(e => team.ProductionAttendance(e, WorkMonthDays)).DefaultIfEmpty().Average();
                    if (attendance <= 0) break;
                    float reduce = (5 * attendance + team.ProductionSkill(SkillType.Program, WorkMonthDays) * 0.25f) * team.MonthlyWorkShare(WorkMonthDays);
                    if (_debtMgr.CrashRecoveryMonths > 0) _debtMgr.WorkCrashMaintenance(reduce * 0.3f);
                    else foreach (var eng in Engines) eng.TechDebt = Mathf.Max(0, eng.TechDebt - reduce * 0.3f);
                    break;
            }
        }
        // Idle teams must not consume extra polish months (and dilute the staffed overtime rate).
        if (hasIdleTeam)
            foreach (var project in polishingAtStart)
                if (polished.Add(project)) _devMgr.ProcessMonthlyPolish(project, null);
    }

    private void MonthEndPhase_TeamChemistry()
    {
        foreach (var team in _teamMgr.Teams)
            if (team.Task != TeamTask.None) team.UpdateChemistry();
    }

    private void MonthEndPhase_EmployeeExpSettle(List<Team> developingTeams)
    {
        var assignments = _teamMgr.GetActiveTeams();
        foreach (var team in developingTeams)
            if (team.Task == TeamTask.None)
                assignments.Add(new Team { Task = TeamTask.DevelopGame, Members = team.Members, Captain = team.Captain });
        _empMgr.MonthlyExpSettle(assignments, _teamMgr);
    }

    private void MonthEndPhase_MonthlySales()
    {
        _devMgr.ProcessMonthlySales(beforeHardwareShipments: HasIndustryCampaign);
    }

    private void MonthEndPhase_EmployeeFatigueTick()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem)) return;
        // Company-wide debt pressure is separate from work and idle recovery.
        float debtFatigue = _debtMgr.FatiguePerMonth;
        if (debtFatigue <= 0) return;
        foreach (var emp in _empMgr.Employees)
            emp.Fatigue = Mathf.Clamp(emp.Fatigue + debtFatigue, 0, 100);
    }

    private void MonthEndPhase_TechDebtTick()
    {
        var before = CaptureBlackSwanDebt();
        _debtMgr.MonthlyTick();
        AdjustBlackSwanDebtGrowth(before);
    }

    private void MonthEndPhase_MarketTrendTick()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.MarketTrendSystem)) return;
        _trendMgr.MonthlyTick();
    }

    private void MonthEndPhase_NewSystemsTick()
    {
        if (ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem)) _empSysEx.MonthlyTick();
        _economySys.MonthlyTick();
        _marketSys.ProcessRumors();
        if (ModAPI.IsFeatureEnabled("feature.community")) _communitySys.MonthlyTick();
        _ipSysEx.MonthlyTick();
        _longTermSys.MonthlyTick();
        ModAPI.ProcessMonthlyCallbacks();
        if (GameMonth % 3 == 0) _longTermSys.RecordMuseumSnapshot();
    }

    private void MonthEndPhase_LoanProcessing()
    {
        if (HasIndustryCampaign)
            foreach (var site in Estate.Sites().Where(s => !s.Sold && !s.StarterGarage)) SettleConstructionMortgage(site);
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem)) return;
        if (PlayerFinanceFrozen) return;
        if (HasIndustryCampaign && Loan.FloatingAnnualMargin.HasValue) Loan.RepriceFloatingRate(RegionalBankBenchmark);
        if (FirstBill(Bill.Loan)) PostPlayerBill(Loan.BillNext(GameMonth), "installment");
    }

    private void MonthEndPhase_FanUpdate()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.FanSystem)) return;
        _fanMgr.MonthlyUpdate();
    }

    private void MonthEndPhase_PlayerTrustDecay()
    {
        ApplyInactiveStudioTrustChange();
    }

    private void MonthEndPhase_EmployeePoaching()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem)) return;
        SettleTalentRivalOffers();
        if (!HasIndustryCampaign)
        {
            SettleTalentResignations();
            SettleTalentAiResignations();
        }
        foreach (var emp in _empMgr.Employees.ToArray())
        {
            if (_gameOver) return;
            if (emp.ConsideringOffer)
            {
                if (!emp.CanLeaveVoluntarily)
                {
                    emp.ConsideringOffer = false;
                    emp.OfferAmount = 0;
                    emp.OfferCountdown = 0;
                    emp.TargetCompanyName = null;
                    continue;
                }
                emp.OfferCountdown = Math.Max(0, emp.OfferCountdown - 1);
                if (emp.OfferCountdown <= 0)
                {
                    if (emp.PendingRaise is { } quote && quote.Reasons.HasFlag(PayReason.Rival))
                        SettleSalaryRequest(emp, quote, emp.Salary);
                    else ShowEmployeeRetentionDialog(emp);
                }
            }
        }
    }

    private void MonthEndPhase_CompetitorTick()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.CompetitorSystem)) return;
        _competitor.MonthlyUpdate(GameMonth);
    }

    private void MonthEndPhase_AudienceTick()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.AudienceSystem)) return;
        _audienceSys.MonthlyUpdate();
    }

    private void MonthEndPhase_LiveOpsTick()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.LiveOpsSystem)) return;
        _liveOpsSys.MonthlyUpdate();
    }

    private void MonthEndPhase_FounderLegacyTick()
    {
        _legacySys.CheckSuccessionWithDeferral();
    }

    private void MonthEndPhase_ResourceMonthEnd()
    {
        _res.MonthEndSettle();
        if (LegacyTalents.MonthlyInspiration > 0) _res.GainInspiration(LegacyTalents.MonthlyInspiration);
        MarkHUDDirty();
    }

    private void MonthEndPhase_EngineMaintenance()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem)) return;
        if (!FirstBill(Bill.Maintenance)) return;
        _account.Maintenance += Engines.Sum(EngineMaintenance);
        if (HasIndustryCampaign) _account.Maintenance = PayOperatingBill(_account.Maintenance, "engine_maintenance");
        else PaySeniorBills();
    }

    private void MonthEndPhase_ProfitLogging()
    {
        // 游戏销售已在资源流水内。授信和股价使用经营收支，剔除借款本金等资本流动。
        long revenue = (long)(_res.MonthlyIncome - _res.MonthlyCapitalInflow);
        long expense = (long)(_res.MonthlyExpense - _res.MonthlyCapitalOutflow);
        if (HasIndustryCampaign && KernelLastStatement is { } close && close.Month == GameMonth)
        {
            revenue = (long)close.Income;
            expense = revenue - (long)close.Profit;
        }
        _devMgr.MonthlyProfitLog.Add((GameMonth, revenue, expense));
        while (_devMgr.MonthlyProfitLog.Count > 36)
            _devMgr.MonthlyProfitLog.RemoveAt(0);
        if (HasIndustryCampaign) FinalizeGovernanceYear();
    }

    private void MonthEndPhase_AnnualAwards()
    {
        if (GameMonth <= 0 || GameMonth % 12 != 0) return;
        int year = CalendarYearAt(GameMonth - 1);
        ModAPI.FireHooks(ModAPI.GameHook.BeforeAnnualAwards);
        _marketSys.SettleAnnualAwards(year);
        ModAPI.FireHooks(ModAPI.GameHook.AfterAnnualAwards);
    }

    private void MonthEndPhase_EmployeeSatisfaction()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSatisfaction)) return;
        ModAPI.FireHooks(ModAPI.GameHook.BeforeEmployeeSatisfaction);
        ProcessEmployeeSatisfaction();
        ModAPI.FireHooks(ModAPI.GameHook.AfterEmployeeSatisfaction);
    }

    private void MonthEndPhase_OutsourceTick()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem)) return;
        EnsureGarageScrollingOffer();
        RefreshOutsourcePool();
        PayF06ContractRefunds();
        F17OfferNamedOutsource();
        ProcessOutsourceMonthly(IndustryReplay.For("contract-settlement"));
        F17MatchRivalCommissions();
        foreach (var team in _teamMgr.Teams.ToArray())
        {
            if (team.Task != TeamTask.Outsource || team.CurrentContract is not { DeliveryTask: null } contract ||
                !team.Members.Any(e => team.ProductionAttendance(e, WorkMonthDays) > 0)) continue;
            if (--team.OutsourceMonthsRemaining > 0) continue;

            float finalPay = contract.FinalPayment;
            team.Task = TeamTask.None;
            team.CurrentContract = null;
            team.OutsourceMonthsRemaining = 0;
            _res.EarnMoney(finalPay, "outsource", contract.Name, "cashbook.tx.contract_final");
            _res.GainInspiration(contract.ExpReward);
            RecordGarageContractDelivery();
            _tutorialMgr.RecordContractDelivery();
            ShowToast(Loc.Tr("toast.outsource_done"), Loc.TrF("interface.contract.final", contract.Name, finalPay), DeskMint);
            RebuildHUDTabs();
        }
        if (_tutorialMgr.Active && _tutorialMgr.Current == TutorialManager.Chapter.Contract) EnsureTutorialContractOffer();
    }

    private void MonthEndPhase_PublishingMonthly()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.PublishingSystem)) return;
        _devMgr.ProcessPublishingMonthly();
        if (HasIndustryCampaign) CloseAcquiredPublishing();
    }

    private void MonthEndPhase_EngineMonthlyTick()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem)) return;
        TickEnginesMonthly();
    }

    private void MonthEndPhase_ContractRefresh()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem)) return;
        if (GameMonth % 6 == 0) _teamMgr.RefreshContracts();
    }

    private void MonthEndPhase_GameOverCheck()
    {
        if (!CloseSolvency(!HasIndustryCampaign || Kernel.Month != GameMonth) || _gameOver) return;
        TryOfferEmergencyContract();
        _openPopup?.OnMonthChanged();
    }

    private void MonthEndPhase_FanPetition()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.FanSystem)) return;
        TryFanPetition();
    }

    private void MonthEndPhase_ConsoleLifecycle()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.ConsoleLifecycle)) return;
        ModAPI.FireHooks(ModAPI.GameHook.BeforeConsoleLifecycle);
        CheckConsoleLifecycle();
        ModAPI.FireHooks(ModAPI.GameHook.AfterConsoleLifecycle);
    }

    private void MonthEndPhase_EraMilestone()
    {
        CheckPerformanceMilestones();
    }

    private void MonthEndPhase_AchievementCheck()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.AchievementSystem)) return;
        _achMgr.MonthlyCheck();
    }

    private void MonthEndPhase_ServerMonthlyTick()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem)) return;
        _serverMgr.MonthlyTick();
        _crisisSys.CheckReleasedServerEvents();
    }

    private void MonthEndPhase_TutorialTick()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.TutorialSystem)) return;
        _tutorialMgr.RecheckCondition();
    }

    private void MonthEndPhase_VictoryCheck()
    {
    }

    private void MonthEndPhase_AutoSave()
    {
        if (IsIronmanCareer) return;
        if (GlobalSettings.AutoSaveDue(GameMonth)) _saveAfterMonth = true;
    }

    internal bool RejectOutsourceOffer(OutsourceTask task)
    {
        if (task == null || task.Accepted || task.GarageScrolling || !OutsourceTaskPool.Remove(task)) return false;
        _achMgr.TrackRejectedTask();
        return true;
    }

    private void RefreshOutsourcePool()
    {
        var rng = IndustryReplay.For("contracts");
        OutsourceTaskPool.RemoveAll(t => t.Remaining <= 0);
        OfferOpeningWork();
        if (OpeningSnapshot?.ServicesOnly == true && !WorldTechnology.IsAvailable("device.Desktop")) return;
        // 每月最多刷 2 个新任务
        int count = rng.Next(1, 3);
        for (int i = 0; i < count; i++)
        {
            int taskType = rng.Next(6); // 0-1:常规/ 2:灵感型/ 3:科技加速型/ 4:高风险高回报/ 5:声誉型
            bool highRisk = taskType == 4;
            bool inspirationType = taskType == 2;
            bool techBoost = taskType == 3;
            bool repTask = taskType == 5;

            var skill = (SkillType)rng.Next(5);
            if (skill == SkillType.Network && !EraOnline) skill = SkillType.Program;
            bool physicsBrief = HasIndustryCampaign && Founder.HasCreated && WorldTechnology.IsAvailable("2d_v1") &&
                techBoost && skill == SkillType.Program && !LearnedContractPhysics && !OutsourceTaskPool.Any(t => t.PhysicsBrief);
            int duration = techBoost ? rng.Next(1, 3) : inspirationType ? rng.Next(2, 5) : rng.Next(1, 5);
            string standardName = Loc.Tr($"workui.contract.{skill}.{rng.Next(3)}");
            OutsourceTaskPool.Add(new OutsourceTask
            {
                Name = physicsBrief ? Loc.Tr("comp.physics_play") : standardName,
                Description = inspirationType ? Loc.Tr("outsource.creative") : techBoost ? Loc.Tr("outsource.engine_work") : highRisk ? Loc.Tr("outsource.high_risk") : repTask ? Loc.Tr("outsource.prestige") : (rng.Next(2) == 0 ? Loc.Tr("outsource.quality_test") : Loc.Tr("outsource.func_dev")),
                Reward = inspirationType ? 8000 + rng.Next(20000) : techBoost ? 15000 + rng.Next(30000) : highRisk ? 50000 + rng.Next(150000) : repTask ? 10000 + rng.Next(30000) : 20000 + rng.Next(80000),
                Duration = duration, Remaining = duration, RequiredSkill = skill,
                RequiredLevel = 2 * (highRisk ? 3 + rng.Next(2) : 1 + rng.Next(4)),
                Difficulty = highRisk ? 0.5f + (float)rng.NextDouble() * 0.4f : 0.3f + (float)rng.NextDouble() * 0.4f,
                IsHighRisk = highRisk,
                GivesInspiration = inspirationType,
                GivesTechBoost = techBoost && !physicsBrief,
                PhysicsBrief = physicsBrief,
                GivesReputation = repTask
            });
        }
        TrimOutsourceOffers();
    }

    internal const int OpenOfferLimit = 8;

    internal void TrimOutsourceOffers()
    {
        ExpireEmergencyContracts();
        int excess = OutsourceTaskPool.Count(task => !task.Accepted) - OpenOfferLimit;
        if (excess <= 0) return;
        var oldest = OutsourceTaskPool.Where(task => !task.Accepted)
            .OrderBy(task => task.GarageScrolling || task.OpeningService != null || IsEmergencyContract(task))
            .Take(excess).ToHashSet();
        OutsourceTaskPool.RemoveAll(oldest.Contains);
    }

    private void ProcessOutsourceMonthly(Random rng)
    {
        ExpireEmergencyContracts();
        foreach (var lost in OutsourceTaskPool.Where(task => task.AssignedTeam != null && !_teamMgr.Teams.Contains(task.AssignedTeam)).ToArray())
        {
            F17RefundDelivery(lost);
            OutsourceTaskPool.Remove(lost);
        }
        OutsourceTaskPool.RemoveAll(task => !task.Accepted && task.F17Client != null && F17ClientWork(task).monthsUntil < task.Duration);
        foreach (var task in OutsourceTaskPool)
        {
            if (!task.Accepted || task.AssignedTeam is not { Task: TeamTask.Outsource } team) continue;
            var contract = team.CurrentContract.Value;
            bool scheduled = task.EstimatedDuration > 0;
            if (scheduled && !AdvanceDeliveryProject(task, team)) continue;
            bool ordinary = !scheduled && F17OrdinaryDelivery(task);
            bool ready = task.F17WorkDone + .0001f >= task.Duration;
            if (!scheduled && ordinary)
            {
                var progress = F17AdvanceDelivery(task, team);
                if (!progress.complete) continue;
                ready = progress.ready;
            }
            else if (!scheduled)
            {
                ready = true;
                if (!team.Members.Any(e => team.ProductionAttendance(e, WorkMonthDays) > 0)) continue;
                task.MonthsSpent++;
                team.OutsourceMonthsRemaining = Math.Max(0, task.Duration - task.MonthsSpent);
                if (task.MonthsSpent < task.Remaining) continue;
            }

            float skill = ordinary && task.F17WorkDone > 0 ? task.F17QualityWork / task.F17WorkDone :
                team.ProductionSkill(task.RequiredSkill, WorkMonthDays);
            float success = 0.5f + skill * 0.05f - task.Difficulty * 0.3f;
            bool won = ready && (scheduled || task.OpeningService != null || task.GarageScrolling || IsEmergencyContract(task) ||
                rng.NextDouble() < Mathf.Clamp(success, 0.2f, 0.95f));
            float finalPay = scheduled ? contract.FinalPaymentAfterDelay(task.MonthsSpent - task.EstimatedDuration) : task.Reward;
            if (won && scheduled && task.F17Client != null)
            {
                float refund = Math.Max(0, task.F17ClientEscrow - finalPay);
                if (refund > 0) EcoRefundBuyer(task.F17Client, (long)refund, "commission/delay/" + task.F17Work);
                task.F17ClientEscrow -= refund;
            }
            won = won && F17DeliverClientWork(task);
            if (!won) F17RefundDelivery(task);
            else task.F17ClientEscrow = 0;
            team.OutsourceMonthsRemaining = 0;
            RestoreExecutiveContractTeam(team);
            task.AssignedTeam.CurrentContract = null;
            task.AssignedTeam = null;
            task.Remaining = 0;
            if (won)
            {
                if (finalPay > 0) _res.EarnMoney(finalPay, "outsource", ContractOfferTitle(task), scheduled ? "cashbook.tx.contract_final" : "cashbook.tx.contract_delivery");
                RecordGarageContractDelivery(task);
                DeliverPhysicsBrief(task);
                _tutorialMgr.RecordContractDelivery();
                _res.GainInspiration(task.GivesInspiration ? 5 + rng.Next(11) : task.GivesReputation ? 2 : 3);
                string receipt = scheduled ? DeliveryReceipt(contract, task, finalPay) : task.GarageScrolling
                    ? Loc.TrF("garage.contract.delivered", task.Reward, Loc.Tr("garage.module.name"))
                    : Loc.TrF("development.contract.delivered", task.Name, task.Reward);
                ShowToast(Loc.Tr("toast.outsource_done"), receipt, DeskMint);
            }
            else ShowToast(task.Name, scheduled ? DeliveryReceipt(contract, task, 0) : Loc.Tr("development.contract.failed"), DeskGold);
            RebuildHUDTabs();
        }
        OutsourceTaskPool.RemoveAll(t => t.Remaining <= 0);
        ExpireEmergencyContracts(afterSettlement: true);
    }

    // ══════════════════ 系统碰撞：员工满意度 + 债务连锁效应 ══════════════════
    // ══════════════════ 死亡螺旋安全网 ══════════════════
    /// <summary>资金紧张时提供紧急外包合同</summary>
    private const string EmergencyContractKey = "emergency_contract";
    private bool CanDeliverEmergencyContract() => !_gameOver && Founder.HasCreated &&
        ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem) &&
        _empMgr.Employees.Any(employee => !employee.OnVacation && employee.TrainingLeaveMonths == 0 && employee.SickDays == 0);

    private void TryOfferEmergencyContract()
    {
        if (_res.Money >= 40000 || GameMonth <= 3 || GameMonth - _lastEmergencyOfferMonth < 6 ||
            !CanDeliverEmergencyContract() || (HasIndustryCampaign &&
                (_devMgr.CompletedProjects.Count == 0 || IndustryRescueAwaitingDecision || IndustryInhousePlanningHeld)) ||
            _studioEvents.Any(item => item.Key == EmergencyContractKey) || OutsourceTaskPool.Any(IsEmergencyContract)) return;
        if (IndustryReplay.For("emergency-contract").Next(100) >= 25) return;
        _lastEmergencyOfferMonth = GameMonth;
        _emergencyContractQuote = 0;
        QueueEmergencyContract(GameMonth);
    }

    private void QueueEmergencyContract(int offeredMonth) => QueueEmergencyDeliveryOffer(offeredMonth);

    // ══════════════════ 粉丝请愿 ══════════════════
    // ══════════════════ 时代里程碑 ══════════════════
    private List<GameProject> CompletedProjects() => GetNode<GameDevManager>("GameDevManager").CompletedProjects;

    private void ProcessEmployeeSatisfaction()
    {
        var rng = IndustryReplay.For("satisfaction");
        var storyEvt = GetNode<StoryEvents>("StoryEvents");

        var sickStaff = new List<Employee>();
        var burnoutStaff = new List<Employee>();
        var climateSickStarts = HasIndustryCampaign && HeatBook.Last.Service == GameMonth - 1 ? HeatBook.Last.SickStarts : null;
        // Other month-end events can change the roster.
        foreach (var emp in _empMgr.Employees.ToArray())
        {
            if (_gameOver) return;
            if (!_empMgr.Employees.Contains(emp)) continue;

            float marketPay = emp.IsFounder ? 0 : StaffMarketPay(emp);
            emp.ChangeDepartureIntent(ClimateSatisfactionLoss(emp) - CampusComfortSatisfaction(emp) - (emp.OnVacation ? 8 : 0));
            ProcessStaffDisposition(emp);

            // 4. 倦怠→负灵感
            if (emp.Fatigue > 85 && rng.Next(100) < 20)
            {
                _res.Inspiration = Mathf.Max(0, _res.Inspiration - 3);
                burnoutStaff.Add(emp);
            }

            // 5. 随机人格事件（降低频率）
            if (ModAPI.IsFeatureEnabled(ModAPI.Features.StoryEventSystem) && rng.Next(100) < 4)
                storyEvt.PickPersonalityEvent(emp);

            // 6. 病假
            bool reportedSick = climateSickStarts?.ContainsKey(emp.Id) == true;
            if (rng.Next(100) < 6 && emp.Fatigue > 40)
            {
                emp.SickDays = Math.Max(emp.SickDays, 1 + rng.Next(3));
                reportedSick = true;
            }
            if (reportedSick) sickStaff.Add(emp);
            AccumulateTalentDepartureIntent(emp, marketPay, reportedSick || emp.SickWorkdaysThisMonth > 0);
        }

        PublishStaffHealthSummary(sickStaff, burnoutStaff);

        // 7. 员工关系演化
        float avgSat = _empMgr.Employees
            .Where(e => e.Id != 1)
            .Select(e => e.Satisfaction)
            .DefaultIfEmpty(70).Average();
        bool allFatigued = _empMgr.Employees
            .Where(e => e.Id != 1)
            .All(e => e.Fatigue > 80);
        bool lowMorale = avgSat < 25 || (avgSat < 35 && allFatigued);

        if (lowMorale) ProcessStaffTeamBuilding();

        var coworkers = _teamMgr.Teams.Where(team => team.Task != TeamTask.None)
            .Select(team => team.Members.Where(person => person.MonthsEmployed >= 1).ToArray())
            .Where(team => team.Length >= 2).ToArray();
        if (!lowMorale && coworkers.Length > 0 && rng.Next(100) < 15)
        {
            var peers = coworkers[rng.Next(coworkers.Length)];
            var a = peers[rng.Next(peers.Length)];
            var b = peers[rng.Next(peers.Length)];
            if (a.Id != b.Id && !a.Friends.Contains(b.Id) && !a.Rivals.Contains(b.Id))
            {
                if (rng.Next(2) == 0)
                {
                    a.Friends.Add(b.Id);
                    b.Friends.Add(a.Id);
                    ShowReplayNotice(new("popup.friend", "popup.friend_msg", People: [IndustryReplayPerson.Of(a), IndustryReplayPerson.Of(b)]), new Color(0.3f, 0.8f, 0.4f));
                }
                else
                {
                    a.Rivals.Add(b.Id);
                    b.Rivals.Add(a.Id);
                    ShowReplayNotice(new("popup.conflict_title", "popup.conflict_msg", People: [IndustryReplayPerson.Of(a), IndustryReplayPerson.Of(b)]), new Color(0.9f, 0.5f, 0.2f));
                }
            }
        }
    }

    internal Team GetEngineTeam(GameEngine engine) =>
        IsEngineTeam(engine.DevTeam) ? engine.DevTeam : null;

    private bool IsEngineTeam(Team team) => team != null && _teamMgr.Teams.Contains(team) && team.Members.Count > 0 &&
        team.Task is TeamTask.DevelopEngine or TeamTask.Refactor && team.CurrentProject == null && team.CurrentContract == null;

    internal bool CanAssignEngineTeam(Team team) => _devMgr.CanTakeProject(team) && team.CurrentContract == null &&
        !Engines.Any(engine => engine.IsDeveloping && engine.DevTeam == team);

    internal bool AssignEngineTeam(GameEngine engine, Team next)
    {
        if (!engine.IsDeveloping || !Engines.Contains(engine) || (next != null && !CanAssignEngineTeam(next))) return false;
        if (GetEngineTeam(engine) is { } previous) previous.Task = TeamTask.None;
        engine.DevTeam = next;
        if (next != null) next.Task = TeamTask.DevelopEngine;
        RefreshHUD();
        return true;
    }

    internal bool CanAssignEngineEmployee(Employee member, Team source) =>
        _empMgr.Employees.Contains(member) && (source == null || CanAssignEngineTeam(source));

    internal void AssignEngineEmployee(GameEngine engine, Employee member)
    {
        var source = _teamMgr.Teams.Find(team => team.Members.Contains(member));
        if (!engine.IsDeveloping || !Engines.Contains(engine) || !CanAssignEngineEmployee(member, source)) return;
        if (GetEngineTeam(engine) is { } current)
            _teamMgr.AddToTeam(current, member);
        else
        {
            int number = 1;
            string name;
            do { name = Loc.TrF("ui.team_fmt", number++); } while (_teamMgr.Teams.Any(team => team.Name == name));
            AssignEngineTeam(engine, _teamMgr.CreateTeam(name, new() { member }, member));
        }
        RefreshHUD();
    }

    internal void ReleaseEngineEmployee(GameEngine engine, Employee member)
    {
        if (!engine.IsDeveloping || !Engines.Contains(engine) || GetEngineTeam(engine) is not { } team) return;
        _teamMgr.RemoveFromTeam(team, member);
        if (team.Members.Count == 0) engine.DevTeam = null;
        RefreshHUD();
    }

    private void TickEnginesMonthly()
    {
        TickF07RivalEngines();
        var operating = _competitor.Studios.Where(s => s.IsOperating).ToList();
        var users = operating.Where(s => s.License != null).ToLookup(s => s.License.EngineSlot);
        for (int slot = 0; slot < Engines.Count; slot++)
        {
            var engine = Engines[slot];
            engine.MarketShare = users[slot].Count() / (float)Math.Max(1, operating.Count);
            // 引擎开发进度
            if (engine.IsDeveloping)
            {
                engine.DevTeam = GetEngineTeam(engine);
                if (engine.DevTeam?.Task == TeamTask.DevelopEngine)
                    engine.AdvanceDevelopment(GameEngine.WorkPerMonth(engine.DevTeam, WorkMonthDays, settled: true) * SuccessionResearchSpeed * BlackSwanManager.ResearchSpeed());
                if (engine.DevMonthsRemaining <= 0)
                {
                    if (engine.HasPublishedVersion) engine.PriorVersions.Add(engine.CapturePublishedVersion());
                    engine.IsDeveloping = false;
                    if (engine.PendingUpgradeTechs.Count > 0)
                    {
                        engine.AppliedTechs.AddRange(engine.PendingUpgradeTechs.Except(engine.AppliedTechs));
                        engine.PendingUpgradeTechs.Clear();
                        engine.UpdateCapabilities();
                        engine.DerivePerks();
                    }
                    if (engine.DevTeam != null) engine.DevTeam.Task = TeamTask.None;
                    engine.DevTeam = null;
                    engine.Generation++;
                    engine.ReleasedOpenSource = engine.BizModel == EngineBizModel.OpenSource;
                    RegisterEngineTechnicalRelease(engine, slot, newGeneration: true);
                    _achMgr.TrackEngine(engine.Generation);
                    if (engine.BizModel == EngineBizModel.OpenSource) PublishOpenEngineTechnology(engine, researchEnding: false);
                    engine.Reputation += 5;
                    ShowToast("🔧 " + Loc.Tr("ui.tech_complete"), Loc.TrF("ui.tech_complete_detail", engine.Name, engine.Generation), new Color(0.3f, 0.8f, 1f));
                }
                continue;
            }

            if (engine.BizModel == EngineBizModel.OpenSource)
                engine.Reputation += Math.Max(0, 100 - engine.Reputation) * .01f;
        }
    }

    private void ShowGameOver() => ShowCareerStopNotice(Loc.Tr("ui.game_over").Split('\n', 2)[0], DefaultReport(), "BankruptcyNotice");

    private void ShowCareerStopNotice(string heading, string message, string noticeName)
    {
        if (_gameOver) return;
        _gameOver = true;
        Paused = true;
        if (IndustryHeadless || !IsInsideTree()) return;
        GetTree().Paused = true;
        var layer = new CanvasLayer { Name = noticeName, Layer = 195, ProcessMode = ProcessModeEnum.Always };
        CallDeferred(Node.MethodName.AddChild, layer);
        var shade = new ColorRect { Color = new Color(0.07f, 0.12f, 0.15f, 0.68f), MouseFilter = Control.MouseFilterEnum.Stop };
        layer.AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var card = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop };
        var style = Theme.Panel(WorkspaceUi.Paper, WorkspaceUi.Warn, 10, 2, 6);
        style.SetContentMarginAll(22);
        card.AddThemeStyleboxOverride("panel", style);
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        shade.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        center.AddChild(card);
        var content = WorkspaceUi.Stack(13);
        content.CustomMinimumSize = new(Math.Min(560, GetViewport().GetVisibleRect().Size.X - 68), 0);
        card.AddChild(content);
        content.AddChild(WorkspaceUi.Text(heading, 25, WorkspaceUi.Warn));
        content.AddChild(WorkspaceUi.Text(message, 15));
        var back = WorkspaceUi.ActionButton(Loc.Tr("ui.back_menu"), BackToMainMenu, primary: true);
        back.Name = "ReturnToMenu";
        content.AddChild(back);
        back.CallDeferred(Control.MethodName.GrabFocus);
    }


    /// <summary>通用事件弹窗</summary>
    public void ShowEventPopup(string title, string message) => ShowToast(title, message, DeskTeal);

    // ==================== HUD ====================
    /// <summary>
    /// 给 VBoxContainer 列表追加汇总行。
    /// 放在列表所有数据行添加完毕后调用。
    /// </summary>
    private void AddListSummary(VBoxContainer list, string[] labels, float[] widths, Color? bg = null)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", Theme.Panel(bg ?? new Color(0.92f, 0.90f, 0.86f), null, 4));
        var hb = new HBoxContainer();
        hb.AddThemeConstantOverride("separation", 4);
        for (int i = 0; i < labels.Length; i++)
        {
            var l = new Label { Text = labels[i], CustomMinimumSize = new(widths[i], UIScale * 28) };
            l.AddThemeFontSizeOverride("font_size", 11);
            l.AddThemeColorOverride("font_color", Theme.TextTitle);
            hb.AddChild(l);
        }
        panel.AddChild(hb);
        list.AddChild(panel);
    }

    private void AddHoverTip(Label label, string tip)
    {
        label.MouseFilter = Control.MouseFilterEnum.Stop;
        label.MouseEntered += () =>
        {
            if (_tooltipPanel == null)
            {
                _tooltipPanel = new Panel();
                Theme.ApplyTooltip(_tooltipPanel);
                _tooltipLabel = new Label { Position = new(6, 4) };
                _tooltipLabel.AddThemeFontSizeOverride("font_size", 11);
                _tooltipLabel.AddThemeColorOverride("font_color", Theme.TextPrimary);
                _tooltipPanel.AddChild(_tooltipLabel);
                _uiLayer.AddChild(_tooltipPanel);
            }
            _tooltipLabel.Text = tip;
            var size = new Vector2(_tooltipLabel.GetMinimumSize().X + 14, _tooltipLabel.GetMinimumSize().Y + 10);
            _tooltipPanel.Size = size;
            var mouse = GetViewport().GetMousePosition();
            var vpSz = GetViewport().GetVisibleRect().Size;
            float tx = mouse.X + 20, ty = mouse.Y + 24;
            if (tx + size.X > vpSz.X) tx = mouse.X - size.X - 8;
            if (ty + size.Y > vpSz.Y) ty = mouse.Y - size.Y - 8;
            _tooltipPanel.Position = new Vector2(tx, ty);
            _tooltipPanel.Visible = true;
        };
        label.MouseExited += HideTooltip;
    }

    private void HideTooltip() { if (_tooltipPanel != null) _tooltipPanel.Visible = false; }

    private static string FormatMoney(long amount) => amount >= 1_000_000 ? Loc.TrF("ui.money_m", amount / 1_000_000f) : amount >= 1_000 ? Loc.TrF("ui.money_k", amount / 1_000f) : Loc.TrF("ui.money", amount);

    // ═══════════════════════════════════════════════
    //  创始人创建页面
    // ═══════════════════════════════════════════════
    private void OnTabClick(int tab)
    {
        if (!EraShowsTab(tab)) return;

        switch (tab)
        {
            case 0: ShowDevCenterPanel(); break;
            case 1: ShowProjectPanel(); break;
            case 2: ShowContractsPanel(); break;
            case 3: ShowTeamPanel(); break;
            case 4: ShowAllEmployeesPanel(); break;
            case 5: ShowTechPanel(); break;
            case 6: ShowServerPanel(); break;
            case 7: ShowCompanyPanel(); break;
            case 8: ShowAttackPanel(); break;
            case 9: ShowRoomPanel(); break;
            case 10: StudioArcade.ShowPicker(_uiLayer, this); break;
            case MoreTab: ShowMorePanel(); break;
        }
    }

    // ==================== 面板弹出 ====================
    private const float ManagementHeaderHeight = 40f;

    internal DragPanel MakePanel(string title,
        [System.Runtime.CompilerServices.CallerMemberName] string page = "",
        [System.Runtime.CompilerServices.CallerFilePath] string source = "") =>
        CreateManagementPanel(title, true, layoutId: System.IO.Path.GetFileNameWithoutExtension(source) + "/" + page);

    internal DragPanel MakeWorkspaceWindow(string title, Vector2 size, Vector2 minimumSize,
        [System.Runtime.CompilerServices.CallerMemberName] string page = "",
        [System.Runtime.CompilerServices.CallerFilePath] string source = "") =>
        CreateManagementPanel(title, true, size, minimumSize, System.IO.Path.GetFileNameWithoutExtension(source) + "/" + page);

    private DragPanel CreateManagementPanel(string title, bool standardHeader,
        Vector2? preferredSize = null, Vector2? minimumSize = null,
        [System.Runtime.CompilerServices.CallerMemberName] string layoutId = "")
    {
        var vp = GetViewport().GetVisibleRect().Size;
        float margin = UIScale * 40;
        var usable = (vp - new Vector2(margin * 2, margin * 2)).Max(Vector2.One);
        var size = preferredSize?.Min(usable) ?? usable;
        var p = new DragPanel { Name = "ManagementWindow", Position = (vp - size) / 2,
            Size = size, ClipContents = true, DragZoneHeight = ManagementHeaderHeight, MinimumWindowSize = minimumSize ?? new Vector2(300, 200) };
        if (preferredSize.HasValue) p.Position += new Vector2(15, 10) * (_openPanels.Count % 4);
        p.SetScale(UIScale);
        p.SetMeta("desk_page_title", title);
        p.PageLayoutId = layoutId;
        p.LegacyPageTitles = () => Loc.LegacyPageTitles(title);
        var matching = _openPanels.FirstOrDefault(window => !window.IsQueuedForDeletion() && !window.HasMeta("file_id") && window.GetMeta("desk_page_title", "").AsString() == title);
        Vector2? previousPosition = matching?.Position;
        if (matching != null)
        {
            if (matching.HasMeta(DeskReturnAction)) p.SetMeta(DeskReturnAction, matching.GetMeta(DeskReturnAction));
            p.Size = matching.Size;
            if (matching is DragPanel previous) p.CopyDeskPresentation(previous);
            CloseManagementPanel(matching);
        }
        Theme.ApplyPanel(p, new Color("f4f2eb"), DeskSlate, 8, 1, 4);
        bool animate = preferredSize.HasValue && matching == null;

        if (!standardHeader)
        {
            PushPanel(p);
            if (previousPosition.HasValue) p.Position = previousPosition.Value;
            return p;
        }

        var header = BusinessSurface(DeskInk, 0, 0, 8);
        header.CornerRadiusBottomLeft = header.CornerRadiusBottomRight = 0;
        p.Draw += () => p.DrawStyleBox(header, new Rect2(0, 0, p.Size.X, UIScale * ManagementHeaderHeight));
        var tl = new Label { Name = "WindowTitle", Text = title, MouseFilter = Control.MouseFilterEnum.Ignore,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        p.AddChild(tl);
        tl.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        tl.OffsetLeft = UIScale * 16; tl.OffsetRight = -UIScale * 92;
        tl.OffsetTop = UIScale * 5; tl.OffsetBottom = UIScale * 35;
        Theme.ApplyLabel(tl, UiTheme.Size("heading"), DeskPaper);
        tl.ThemeTypeVariation = "UiHeading";

        var cb = Theme.CreateButton("✕", () => CloseManagementPanel(p));
        cb.Name = "WindowClose";
        BusinessButtonColors(cb, DeskSlate, DeskPaper);
        cb.TooltipText = BusinessText("关闭（Esc）", "Close (Esc)");
        cb.AccessibilityName = cb.TooltipText;
        UiIcons.ForButton(cb, "close");
        p.AddChild(cb);
        cb.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        cb.OffsetLeft = -UIScale * 46; cb.OffsetRight = -UIScale * 10;
        cb.OffsetTop = UIScale * 5; cb.OffsetBottom = UIScale * 35;
        p.AddMinimizeButton(title, cb);

        PushPanel(p);
        if (previousPosition.HasValue) p.Position = previousPosition.Value;
        if (p.UseTaskbar) {
            tl.MouseFilter = Control.MouseFilterEnum.Pass;
            tl.TooltipText = Loc.Tr("interface.window.maximize") + " / " + Loc.Tr("interface.window.restore");
        }
        if (animate) p.FadeIntoDesk();
        return p;
    }

    internal ScrollContainer AddScroll(Panel p)
    {
        var sc = new ScrollContainer();
        sc.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        sc.OffsetLeft = UIScale * 15;
        sc.OffsetTop = UIScale * (ManagementHeaderHeight + 8f);
        sc.OffsetRight = -(UIScale * 15);
        sc.OffsetBottom = -(UIScale * 12);
        p.AddChild(sc);
        return sc;
    }

    private Label MkPLabel(string text, float fs, Color color)
    {
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", (int)fs); l.AddThemeColorOverride("font_color", color);
        return l;
    }

    private Label MkPLabel(string text, float fs, Color color, float width, bool center = false, bool wrap = true)
    {
        var l = new Label
        {
            Text = text,
            CustomMinimumSize = new(width, 0),
            AutowrapMode = wrap ? TextServer.AutowrapMode.Word : TextServer.AutowrapMode.Off
        };
        l.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin | Control.SizeFlags.Expand;
        l.AddThemeFontSizeOverride("font_size", (int)fs);
        l.AddThemeColorOverride("font_color", color);
        if (center) l.HorizontalAlignment = HorizontalAlignment.Center;
        return l;
    }

    private Button MkPButton(string text, float w, float h)
    {
        var b = new Button { Text = text, CustomMinimumSize = new(UIScale * w, UIScale * h), Size = new(UIScale * w, UIScale * h) };
        b.AddThemeFontSizeOverride("font_size", 13);
        return b;
    }

    // ==================== 各面板 ====================
    private void ShowTechPanel() => ShowTeamResearchDesk();

    /// <summary>引擎迭代抉择弹窗</summary>
    public void ShowEngineIterationPopup(TechInfo tech, TechManager techMgr)
    {
        var layer = new CanvasLayer { Name = "EngineIterationLayer", Layer = (_uiLayer?.GetCanvasLayerNode()?.Layer ?? 0) + 1, ProcessMode = ProcessModeEnum.Always };
        AddChild(layer);
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        layer.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var card = new PanelContainer { Name = "EngineIteration", MouseFilter = Control.MouseFilterEnum.Stop };
        center.AddChild(card);
        var body = WorkspaceUi.Stack();
        card.AddChild(body);
        body.AddChild(new Label { Text = Loc.TrF("ui.engine_iter_title", techMgr.EngineGeneration, tech.Name), ThemeTypeVariation = "UiHeading" });
        body.AddChild(new Label { Text = Loc.Tr("ui.engine_iter_desc"), AutowrapMode = TextServer.AutowrapMode.WordSmart });
        var actions = WorkspaceUi.Actions();
        body.AddChild(actions);
        AddChoice("dev.engine_add_feature", techMgr.AddEngineFeature);
        AddChoice("ui.engine_refactor", techMgr.FullEngineRefactor);
        RegisterLesson(body, "engine_iteration", "tut.window.engine");

        void AddChoice(string key, Action apply)
        {
            var button = new Button { Text = Loc.Tr(key) };
            actions.AddChild(button);
            button.Pressed += () => {
                if (layer.IsQueuedForDeletion()) return;
                layer.QueueFree();
                apply();
                GetNodeOrNull<TechDebtManager>("TechDebtManager")?.CheckThresholds();
            };
        }
    }

    private void AddSectionHeader(Control parent, string label, Color color)
    {
        var h = new HBoxContainer();
        var lbl = new Label { Text = $"▶ {label}" };
        lbl.AddThemeFontSizeOverride("font_size", 11);
        lbl.AddThemeColorOverride("font_color", color);
        h.AddChild(lbl);
        parent.AddChild(h);
    }

    private static string SkillName(SkillType s) => s.Name();

    // ══════════════════ 文本自适应工具 ══════════════════

    // ══════════════════ 通用弹窗 ══════════════════

    private Panel _noticePanel;                      // 右下角非阻塞通知

    private readonly LinkedList<(string title, string message, Color color)> _noticeQueue = new();

    private sealed record StudioToast(string Title, string Message, Color Color, float Duration);
    private readonly LinkedList<StudioToast> _studioToasts = new();
    private int _studioToastCompleted;

    public void ShowToast(string title, string message, Color titleColor, float duration = 6f)
    {
        if (IndustryHeadless || string.IsNullOrWhiteSpace(title)&&string.IsNullOrWhiteSpace(message)) return;
        if (_studioToasts.Count == 0 || !IsInstanceValid(_noticePanel) || !_noticePanel.IsInsideTree() || !_noticePanel.Visible)
            _studioToastCompleted = 0;
        _studioToasts.AddLast(new StudioToast(title, message, titleColor, float.IsFinite(duration) && duration > 0 ? duration : 6f));
        ShowNextStudioNotice();_refitActiveNotice?.Invoke();
    }

    private void DismissStudioToast(LinkedListNode<StudioToast> entry)
    {
        if (!IsInstanceValid(this) || !IsInsideTree() || entry.List != _studioToasts || entry != _studioToasts.First) return;
        _studioToasts.RemoveFirst();
        _studioToastCompleted = _studioToasts.Count == 0 ? 0 : _studioToastCompleted + 1;
        FinishStudioNotice();
    }

    private void ShowNextStudioNotice()
    {
        var noticeHost = _uiLayer;
        if (!IsInstanceValid(noticeHost) || !noticeHost.IsInsideTree() ||
            IsInstanceValid(_noticePanel) && _noticePanel.IsInsideTree() ||
            _studioToasts.First is not { } entry) return;
        var (title, message, titleColor, duration) = entry.Value;
        float Scale(float value) => value * UIScale;
        float padding = Scale(14);
        float gap = Scale(8);
        var notice = new Panel
        {
            Name = "Notice", MouseFilter = Control.MouseFilterEnum.Stop,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            TooltipText = Loc.CurrentLang == 0 ? "单击关闭" : Loc.Inline("Click to dismiss")
        };
        _noticePanel = notice;
        notice.Visible = !Alive(_managementBackdrop) || !_managementBackdrop.Visible;
        if (!notice.Visible) _studioToastCompleted = 0;
        noticeHost.AddChild(notice);
        notice.ZIndex = 40;
        notice.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight);
        notice.AddThemeStyleboxOverride("panel", Theme.Panel(new Color("faf7f0"),
            Theme.TextPrimary.Lerp(titleColor, .45f), 8, 1));

        var content = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        content.AddThemeConstantOverride("separation", (int)gap);
        notice.AddChild(content);
        content.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        content.OffsetLeft = content.OffsetTop = padding;
        content.OffsetRight = content.OffsetBottom = -padding;
        var header = new HBoxContainer { Name = "NoticeHeader", MouseFilter = Control.MouseFilterEnum.Ignore,
            LayoutDirection = Control.LayoutDirectionEnum.Ltr };
        int headerGap = (int)gap;
        header.AddThemeConstantOverride("separation", headerGap);
        content.AddChild(header);
        var heading = new Label { Name = "NoticeHeading", Text = title, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        Color ink = Theme.TextPrimary.Lerp(titleColor, .45f);
        Theme.ApplyLabel(heading, 14, ink);
        header.AddChild(heading);
        var badge = new PanelContainer { Name = "NoticeQueueBadge", MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
        var paper = new Color("faf7f0");
        var badgeStyle = Theme.Panel(paper.Lerp(ink, .09f), paper.Lerp(ink, .36f), 5, 1);
        badgeStyle.ContentMarginLeft = badgeStyle.ContentMarginRight = Mathf.Ceil(Scale(6));
        badgeStyle.ContentMarginTop = badgeStyle.ContentMarginBottom = Mathf.Ceil(Scale(1));
        badge.AddThemeStyleboxOverride("panel", badgeStyle);
        header.AddChild(badge);
        var queueIndex = new Label { Name = "NoticeQueueIndex", MouseFilter = Control.MouseFilterEnum.Ignore,
            TextDirection = Control.TextDirection.Ltr, HorizontalAlignment = HorizontalAlignment.Center };
        Theme.ApplyLabel(queueIndex, 11, Theme.TextPrimary.Lerp(ink, .4f));
        badge.AddChild(queueIndex);
        // FitNotice sizes the card. Give the remaining height to the scrolling text.
        var scroll = new ScrollContainer { Name = "NoticeBody", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            MouseFilter = Control.MouseFilterEnum.Pass, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        content.AddChild(scroll);
        var body = new Label { Text = message, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = Vector2.Zero };
        Theme.ApplyLabel(body, 12, Theme.TextPrimary);
        scroll.AddChild(body);
        if (EventResourceText.HasAmounts(message))
        {
            body.Hide(); // Retain the notice's existing text measurement for viewport resizing.
            scroll.AddChild(EventResourceText.Format(message, body.GetThemeFontSize("font_size"), Theme.TextPrimary, body.GetThemeFont("font")));
        }

        var viewport = GetViewport();
        void FitNotice()
        {
            var viewportSize = viewport.GetVisibleRect().Size;
            bool compact=viewportSize.X<900;
            float width = Mathf.Min(Scale(340), viewportSize.X - Scale(32));
            float textWidth = Mathf.Max(1, width - padding * 2);
            int current = _studioToastCompleted + 1;
            int total = _studioToastCompleted + _studioToasts.Count;
            queueIndex.Text = compact ? $"#{current}/{total}" : $"#{current} / {total}";
            Vector2 badgeSize = badge.GetMinimumSize();
            float titleWidth = Mathf.Max(1, Mathf.Floor(textWidth - badgeSize.X - headerGap));
            float TextHeight(Label label, float availableWidth) => label.GetThemeFont("font").GetMultilineStringSize(label.Text,
                HorizontalAlignment.Left, availableWidth, label.GetThemeFontSize("font_size"),
                brkFlags: TextServer.LineBreakFlag.Mandatory | TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.Adaptive).Y;
            heading.Size = new(titleWidth, heading.Size.Y);
            float lineHeight = heading.GetLineHeight() + heading.GetThemeConstant("line_spacing");
            float titleHeight = Mathf.Max(TextHeight(heading, titleWidth), lineHeight) + 4;
            titleHeight = Mathf.Max(titleHeight, badgeSize.Y);
            heading.CustomMinimumSize = new(0, titleHeight);
            float bodyHeight = TextHeight(body, textWidth);
            float bottomInset = 48 + 8;
            if (Alive(_desktopBar) && Alive(_normalShelf))
                bottomInset = _desktopBar.Size.Y - _normalShelf.OffsetTop + 8;
            if (Alive(spatialOverlay)) bottomInset = Math.Max(bottomInset, 270);
            float maxHeight = Mathf.Max(1, Math.Min(viewportSize.Y - bottomInset - Scale(8),
                Mathf.Max(74, viewportSize.Y - DeskNewsBottomInset - StudioMessagesTop - StudioMessageGap - 110)));
            float height = Mathf.Min(Mathf.Min(Mathf.Floor(viewportSize.Y * .45f), maxHeight),
                Mathf.Max(Scale(74), Mathf.Ceil(titleHeight + bodyHeight + padding * 2 + gap + Scale(2))));
            if(compact)height=Math.Min(height,Math.Max(viewportSize.Y*.23f, titleHeight + body.GetLineHeight() + padding * 2 + gap + 4));
            notice.OffsetRight = -Scale(16);
            notice.OffsetLeft = notice.OffsetRight - width;
            height = Math.Min(height, maxHeight);
            bool topNotice = compact && Alive(_commandPanel);
            notice.OffsetBottom = topNotice ? Math.Min(-bottomInset, -viewportSize.Y + 50 + height) : -bottomInset;
            notice.OffsetTop = notice.OffsetBottom - height;
            ReserveStudioNoticeSpace(height);
        }
        _refitActiveNotice=FitNotice;
        viewport.SizeChanged += FitNotice;
        body.MinimumSizeChanged += FitNotice;
        heading.MinimumSizeChanged += FitNotice;
        notice.TreeExiting += () => { if (_refitActiveNotice==FitNotice)_refitActiveNotice=null;if (IsInstanceValid(viewport)) viewport.SizeChanged -= FitNotice; };
        FitNotice();
        notice.GuiInput += input =>
        {
            if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } || _noticePanel != notice) return;
            notice.AcceptEvent();
            DismissStudioToast(entry);
        };
        AnimateStudioMessage(notice, .20f, .35f);
        GetTree().CreateTimer(duration, ignoreTimeScale: true).Timeout += () => DismissStudioToast(entry);
    }

    private void AcknowledgeStudioNotice(LinkedListNode<(string title, string message, Color color)> entry)
    {
        if (entry.List != _noticeQueue) return;
        bool wasFirst = entry == _noticeQueue.First;
        _noticeQueue.Remove(entry);
        StudioMessagesChanged();
        if (wasFirst && _studioToasts.Count == 0) FinishStudioNotice();
    }

    private void FinishStudioNotice()
    {
        var notice = _noticePanel;
        _noticePanel = null;
        if (IsInstanceValid(notice))
        {
            notice.Hide();
            notice.GetParent()?.RemoveChild(notice);
            notice.QueueFree();
        }
        ReserveStudioNoticeSpace(0);
        ShowNextStudioNotice();
    }

    public void ShowPopup(string title, string message, Color titleColor) =>
        ShowToast(title, message, titleColor);

    public void ShowSandboxPermissionDialog(string modId, string modName, string path, string typeName, Callable onAllow, Callable onDeny)
    {
        if (_uiLayer == null) return;
        var vp = GetViewport().GetVisibleRect().Size;
        var S = (Func<float, float>)(v => v * UIScale);
        float pw = S(420), ph = S(200);

        var overlay = new ColorRect { Color = new Color(0, 0, 0, 0.4f), MouseFilter = Control.MouseFilterEnum.Stop };
        overlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _uiLayer.AddChild(overlay);

        var dlg = new Panel { Position = new((vp.X - pw) / 2, (vp.Y - ph) / 2), Size = new(pw, ph), MouseFilter = Control.MouseFilterEnum.Stop };
        dlg.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = Colors.White,
            BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
            BorderColor = new Color(0.9f, 0.5f, 0.2f, 0.8f),
            CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8
        });
        _uiLayer.AddChild(dlg);

        var title = new Label { Text = Loc.Tr("sandbox.perm_title"), Position = new(S(16), S(12)), Size = new(pw - S(32), S(24)) };
        title.AddThemeFontSizeOverride("font_size", 16);
        title.AddThemeColorOverride("font_color", new Color(0.9f, 0.5f, 0.1f));
        dlg.AddChild(title);

        string msg = Loc.TrF("sandbox.perm_msg", modName, typeName, path);
        var msgLabel = new Label { Text = msg, Position = new(S(16), S(44)), Size = new(pw - S(32), S(60)), AutowrapMode = TextServer.AutowrapMode.Word };
        msgLabel.AddThemeFontSizeOverride("font_size", 12);
        msgLabel.AddThemeColorOverride("font_color", new Color(0.15f, 0.18f, 0.22f));
        dlg.AddChild(msgLabel);

        float btnY = ph - S(42);

        var allowBtn = new Button { Text = Loc.Tr("sandbox.allow"), Position = new(pw / 2 + S(8), btnY), Size = new(S(90), S(32)), Flat = true };
        allowBtn.AddThemeFontSizeOverride("font_size", 13);
        allowBtn.AddThemeColorOverride("font_color", Colors.White);
        allowBtn.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color(0.2f, 0.6f, 0.3f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
        allowBtn.Pressed += () =>
        {
            ModSandbox.GrantPermission(modId, path);
            overlay.QueueFree(); dlg.QueueFree();
        };
        dlg.AddChild(allowBtn);

        var denyBtn = new Button { Text = Loc.Tr("sandbox.deny"), Position = new(pw / 2 - S(98), btnY), Size = new(S(90), S(32)), Flat = true };
        denyBtn.AddThemeFontSizeOverride("font_size", 13);
        denyBtn.AddThemeColorOverride("font_color", new Color(0.15f, 0.18f, 0.22f));
        denyBtn.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color(0.90f, 0.89f, 0.86f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, BorderColor = new Color(0.45f, 0.5f, 0.55f, 0.3f) });
        denyBtn.Pressed += () =>
        {
            ModSandbox.DenyPermission(modId, path);
            overlay.QueueFree(); dlg.QueueFree();
        };
        dlg.AddChild(denyBtn);
        UiEscape.Bind(dlg, denyBtn);
    }

    private void _CallOnAllow(Callable cb) { try { cb.Call(); } catch { } }
    private void _CallOnDeny(Callable cb) { try { cb.Call(); } catch { } }

    /// <summary>将有选项的事件加入消息列表，等玩家主动处理。</summary>
    public void ShowChoicePopup(string title, string message, string optA, string optB, Action onA, Action onB, Color color) =>
        QueueStudioEvent(title, message, color, StudioOption(optA, onA), StudioOption(optB, onB));

    public void ShowTriChoicePopup(string title, string message, string optA, string optB, string optC,
        Action onA, Action onB, Action onC, Color color) =>
        QueueStudioEvent(title, message, color, StudioOption(optA, onA), StudioOption(optB, onB), StudioOption(optC, onC));

    internal bool ReleasedInYear(int month, int year) => month >= 0 && CalendarYearAt(month) == year;

    internal IEnumerable<GameProject> PlayerAwardCandidates(int year) => _devMgr.CompletedProjects
        .Where(p => p.IsReleased && ReleasedInYear(p.OriginalReleaseMonth, year));

    // ══════════════════ 团队面板（公司页面风格） ══════════════════
    private Panel _teamPanel;
    private ScrollContainer _teamScroll;
    private VBoxContainer _teamList;

    // 员工多选
    private HashSet<int> _selectedEmployees = new();
    private int _lastEmpClickIndex = -1;
    private int _hoveredEmpId = -1;
    private string _hoveredTeamName;
    private Dictionary<VBoxContainer, List<Employee>> _empListSources = new();
    private List<Employee> _activePanelEmpSource;     // 当前面板的员工来源（Ctrl+A用）
    private Action _activePanelOnSelectChanged;        // 选择变化回调
    private Action _activePanelEnterAction;            // 当前面板的回车操作
    private Action _activePanelSelectAllAction;        // 当前面板的 Ctrl+A 全选操作
    private DragPanel _allEmployeesPanel;
    private static readonly TalentAbility[] RosterAbilities = Enum.GetValues<TalentAbility>();
    private readonly Dictionary<Panel, Action> _rosterRefreshers = new();
    private readonly HashSet<int> _liveRosterSelection = new();
    private double _rosterRefreshTime;

    private static bool IsRosterVisible(Panel panel) => Alive(panel) && panel.IsVisibleInTree() &&
        panel is not DragPanel { IsMinimized: true };

    private void RemoveDepartedRosterSelections()
    {
        if (_selectedEmployees.Count == 0) return;
        foreach (var employee in _empMgr.Employees)
            if (_selectedEmployees.Contains(employee.Id)) _liveRosterSelection.Add(employee.Id);
        _selectedEmployees.IntersectWith(_liveRosterSelection);
        _liveRosterSelection.Clear();
    }

    private void RefreshRosterWindows()
    {
        bool selectionChecked = false;
        foreach (var (panel, refresh) in _rosterRefreshers)
        {
            if (!IsRosterVisible(panel)) continue;
            if (!selectionChecked)
            {
                RemoveDepartedRosterSelections();
                selectionChecked = true;
            }
            refresh();
        }
    }

    internal void TrackRoster(Panel panel, Func<int> signature, Action refresh)
    {
        // Keep the window and scroll container alive. Daily simulation and mods can mutate the same lists.
        int? previous = null;
        void Update()
        {
            int current = signature();
            if (previous == current) return;
            previous = current;
            refresh();
        }
        void UpdateWhenVisible()
        {
            if (!IsRosterVisible(panel)) return;
            RemoveDepartedRosterSelections();
            Update();
        }
        void OnVisibilityChanged()
        {
            if (IsRosterVisible(panel)) Callable.From(UpdateWhenVisible).CallDeferred();
        }
        _rosterRefreshers.Add(panel, Update);
        panel.VisibilityChanged += OnVisibilityChanged;
        panel.TreeExiting += () => {
            panel.VisibilityChanged -= OnVisibilityChanged;
            _rosterRefreshers.Remove(panel);
        };
        UpdateWhenVisible();
    }

    private void AddEmployeeRosterState(ref HashCode hash, Employee employee)
    {
        hash.Add(employee);
        hash.Add(employee.Name);
        hash.Add(employee.Talent.Rank);
        hash.Add(employee.Talent.PromotionProgress);
        hash.Add(employee.Talent.PrimaryDomain);
        hash.Add(employee.Talent.SecondaryDomain1);
        hash.Add(employee.Talent.SecondaryDomain2);
        hash.Add(employee.AgeYears(GameMonth));
        int monthsBeforeRetirement = employee.MonthsBeforeRetirement(GameMonth);
        if (monthsBeforeRetirement <= 12) hash.Add(monthsBeforeRetirement);
        hash.Add(employee.TeamName);
        hash.Add(IndustryPayrollCost(employee));
        hash.Add(MathF.Round(employee.Fatigue));
        hash.Add(MathF.Round(employee.Satisfaction));
        hash.Add(employee.Fatigue > 70 ? 2 : employee.Fatigue > 40 ? 1 : 0);
        hash.Add(employee.Satisfaction > 70 ? 2 : employee.Satisfaction > 40 ? 1 : 0);
        hash.Add(employee.TrainingLeaveMonths);
        hash.Add(employee.IsCaptain);
        hash.Add(employee.Profession);
        hash.Add(employee.CareerTarget);
        hash.Add(employee.MonthsEmployed);
        hash.Add(employee.PlanningLevel);
        hash.Add(employee.IsChiefArchitect);
        hash.Add(employee.Trait);
        hash.Add(employee.CustomTraitId);
        foreach (var ability in RosterAbilities) hash.Add(employee.Talent.Ability(ability));
    }

    internal int EmployeeRosterSignature()
    {
        var hash = new HashCode();
        foreach (var employee in _empMgr.Employees) AddEmployeeRosterState(ref hash, employee);
        foreach (var team in _teamMgr.Teams) hash.Add(team.Planner?.Id);
        return hash.ToHashCode();
    }

    private static void ReplaceRosterRows(VBoxContainer list, ScrollContainer scroll, Action build)
    {
        int top = scroll.ScrollVertical, left = scroll.ScrollHorizontal;
        foreach (var row in list.GetChildren())
        {
            list.RemoveChild(row);
            row.QueueFree();
        }
        build();
        // Restore after the containers have recalculated the scrollbar ranges.
        Callable.From(() => {
            if (!IsInstanceValid(scroll) || !scroll.IsInsideTree()) return;
            scroll.ScrollVertical = top;
            scroll.ScrollHorizontal = left;
        }).CallDeferred();
    }

    private void ShowTeamPanel()
    {
        bool firstBuild = _teamPanel == null || !GodotObject.IsInstanceValid(_teamPanel) || !_teamPanel.IsInsideTree() || _teamPanel.IsQueuedForDeletion();

        if (firstBuild)
        {
            var p = MakeWorkspaceWindow(Loc.Tr("panel.team_manage"), new(700, 455), new(440, 280));
            _teamPanel = p;
            p.Name = "TeamOverview";

            var body = new VBoxContainer { Name = "TeamBody" };
            p.AddChild(body);
            body.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            body.OffsetLeft = 16 * UIScale; body.OffsetRight = -16 * UIScale;
            body.OffsetTop = (ManagementHeaderHeight + 12f) * UIScale;
            body.OffsetBottom = -14 * UIScale;
            body.AddThemeConstantOverride("separation", 8);
            var hint = WorkspaceUi.Text(Loc.Tr("panel.team_hint"), 13, WorkspaceUi.Muted);
            hint.Name = "TeamRowHint";
            hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            body.AddChild(hint);

            _teamScroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Auto };
            var table = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            var header = TeamColumns();
            header.Name = "TeamColumns";
            string[] headers = { "panel.col_team", "panel.col_members", "panel.col_salary_total", "panel.col_task", "panel.col_fatigue" };
            for (int col = 0; col < headers.Length; col++)
            {
                string caption = Loc.Tr(headers[col]);
                string help = col switch {
                    0 or 1 => Loc.Tr("manual.teams.purpose"), 3 => Loc.Tr("tut.window.teams.body"),
                    4 => Loc.Tr("manual.fatigue.purpose"), _ => null
                };
                var cell = TeamCell(caption, col, DeskSlate, help);
                if (help == null) { cell.MouseFilter = Control.MouseFilterEnum.Pass; cell.TooltipText = caption; }
                header.AddChild(cell);
            }
            var headerSurface = Theme.Panel(new Color("e3ebe4"), radius: 4);
            headerSurface.ContentMarginLeft = headerSurface.ContentMarginRight = 4;
            headerSurface.ContentMarginTop = headerSurface.ContentMarginBottom = 6;
            var tableHeading = new PanelContainer();
            tableHeading.AddThemeStyleboxOverride("panel", headerSurface);
            tableHeading.AddChild(header);
            _teamList = new VBoxContainer { Name = "TeamRows" };
            _teamList.AddThemeConstantOverride("separation", (int)(UIScale * 2));
            table.AddChild(tableHeading);
            table.AddChild(_teamList);
            _teamScroll.AddChild(table);
            AddWindowGuide(table, "teams");
            var actionBar = new HFlowContainer { Name = "TeamActions" };
            actionBar.AddThemeConstantOverride("h_separation", 8);
            body.AddChild(actionBar);

            var createTeamBtn = MkPButton(Loc.Tr("panel.btn_create_team"), 140, 32);
            WorkspaceUi.ButtonStyle(createTeamBtn, primary: true);
            createTeamBtn.Pressed += () => ShowTeamNameDialog(includeUnassigned: true);
            actionBar.AddChild(createTeamBtn);
            var auto = Theme.CreateButton(Loc.Tr("interface.team.auto"), () => {
                _teamMgr.AutoOrganize();
                RefreshRosterWindows();
            });
            auto.TooltipText = Loc.TrF("interface.team.auto_hint", TeamManager.AutoTeamSize);
            actionBar.AddChild(auto);
            actionBar.AddChild(Theme.CreateButton(Loc.Tr("automation.default_teams.tab"), ShowAutomationDefaultTeams));

            var viewAllBtn = MkPButton(Loc.Tr("panel.btn_view_all"), 160, 32);
            WorkspaceUi.ButtonStyle(viewAllBtn);
            viewAllBtn.Pressed += () => ShowAllEmployeesPanel();
            actionBar.AddChild(viewAllBtn);

            var recruitBtn = MakeTalentEntryButton();
            actionBar.AddChild(recruitBtn);
            actionBar.AddChild(Theme.CreateButton(Loc.Tr("staff.team_building_all"), () => ShowStaffTeamBuilding(null)));
            actionBar.AddChild(Theme.CreateButton(Loc.Tr("staff.company_settings"), ShowStaffCompanySettings));
            body.AddChild(_teamScroll);

            var list = _teamList;
            var scroll = _teamScroll;
            TrackRoster(p, TeamOverviewSignature, () => {
                auto.Disabled = _teamMgr.GetIdleEmployees().Count == 0;
                ReplaceRosterRows(list, scroll, () => BuildTeamOverviewRows(list));
            });
        }
        RaiseManagementPanel(_teamPanel);
    }

    private readonly HashSet<Employee> _rosterTeamMembers = new();

    internal int TeamOverviewSignature()
    {
        var hash = new HashCode();
        hash.Add(_empMgr.Employees.Count);
        hash.Add(_empMgr.Employees.Sum(IndustryPayrollCost));
        _rosterTeamMembers.Clear();
        foreach (var team in _teamMgr.Teams)
        {
            hash.Add(team);
            hash.Add(team.Name);
            hash.Add(team.Members.Count);
            hash.Add(team.Members.Sum(IndustryPayrollCost));
            hash.Add(team.Task);
            hash.Add(team.CurrentProject?.Name);
            hash.Add(team.TargetTech?.Name);
            hash.Add(team.CurrentContract?.Name);
            hash.Add(team.OutsourceMonthsRemaining);
            hash.Add(team.VacationDaysRemaining);
            foreach (var member in team.Members)
            {
                hash.Add(member.Fatigue);
                _rosterTeamMembers.Add(member);
            }
        }
        int idle = 0;
        foreach (var employee in _empMgr.Employees)
            if (!_rosterTeamMembers.Contains(employee)) idle++;
        _rosterTeamMembers.Clear();
        hash.Add(idle);
        return hash.ToHashCode();
    }

    private void BuildTeamOverviewRows(VBoxContainer list)
    {
        if (_teamMgr.Teams.Count == 0)
        {
            list.AddChild(MkPLabel(Loc.Tr("panel.team_empty"), 13, new Color(0.6f, 0.3f, 0.2f)));
        }
        else foreach (var team in _teamMgr.Teams)
        {
            var row = MakeTeamRow(team);
            list.AddChild(row);
            team.AddProductionSlider(list);
        }

        // ── 汇总行 ──
        int totalEmp = _empMgr.Employees.Count;
        float totalSalary = _empMgr.Employees.Sum(IndustryPayrollCost);
        var sumPc = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.Fill };
        sumPc.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color("eee9df"), BorderWidthTop = 1,
            BorderColor = new Color(0.4f, 0.45f, 0.5f, 0.3f), ContentMarginLeft = 4, ContentMarginRight = 4,
            ContentMarginTop = 4, ContentMarginBottom = 4
        });
        var sumHb = TeamColumns();
        int idleEmp = _teamMgr.GetIdleEmployees().Count;
        sumHb.AddChild(TeamCell(Loc.TrF("panel.team_summary", _teamMgr.Teams.Count), 0, DeskInk));
        sumHb.AddChild(TeamCell(StoreTeamText.People(totalEmp), 1, DeskInk));
        sumHb.AddChild(TeamCell(StoreTeamText.Monthly(totalSalary), 2, DeskTeal));
        sumHb.AddChild(TeamCell(StoreTeamText.Unassigned(idleEmp), 3, DeskSlate));
        sumHb.AddChild(TeamCell("", 4, DeskSlate));
        sumPc.AddChild(sumHb);
        list.AddChild(sumPc);
    }

    /// <summary>员工行高亮：完全照搬 ApplyPCRowHighlight，读 _hoveredEmpId</summary>
    /// <summary>员工行高亮：和公司列表 ApplyPCRowHighlight 完全一致的色号和逻辑</summary>
    private void ApplyEmpRowHighlight(Control pc, int empId)
    {
        bool selected = _selectedEmployees.Contains(empId);
        bool hovered = _hoveredEmpId == empId;
        const int BW = 1, BL = 3;

        if (selected)
        {
            pc.AddThemeStyleboxOverride("panel", new StyleBoxFlat
            {
                BgColor = new Color(0.15f, 0.4f, 0.85f, 0.15f),
                BorderWidthLeft = BL, BorderWidthTop = BW, BorderWidthRight = BW, BorderWidthBottom = BW,
                BorderColor = new Color(0.15f, 0.5f, 0.9f, 0.7f),
                ContentMarginLeft = 4, ContentMarginRight = 4, ContentMarginTop = 2, ContentMarginBottom = 2,
            });
        }
        else if (hovered)
        {
            pc.AddThemeStyleboxOverride("panel", new StyleBoxFlat
            {
                BgColor = new Color(1, 1, 1, 0.02f),
                BorderWidthLeft = BL, BorderWidthTop = BW, BorderWidthRight = BW, BorderWidthBottom = BW,
                BorderColor = new Color(0.6f, 0.6f, 0.6f, 0.35f),
                ContentMarginLeft = 4, ContentMarginRight = 4, ContentMarginTop = 2, ContentMarginBottom = 2,
            });
        }
        else
        {
            pc.AddThemeStyleboxOverride("panel", new StyleBoxFlat
            {
                BgColor = new Color(1, 1, 1, 0.01f),
                BorderWidthLeft = BL, BorderWidthTop = BW, BorderWidthRight = BW, BorderWidthBottom = BW,
                BorderColor = new Color(0, 0, 0, 0),
                ContentMarginLeft = 4, ContentMarginRight = 4, ContentMarginTop = 2, ContentMarginBottom = 2,
            });
        }
    }

    private void RefreshEmpListHighlights(Control row)
    {
        var parent = row.GetParent();
        if (parent == null) { DlcManager.Log("EmpHL", "parent is null"); return; }
        if (parent is VBoxContainer list && _empListSources.TryGetValue(list, out var sourceList))
        {
            int idx = 0;
            foreach (var ch in list.GetChildren())
            {
                if (ch is Control ctrl)
                {
                    if (idx < sourceList.Count)
                        ApplyEmpRowHighlight(ctrl, sourceList[idx].Id);
                    idx++;
                }
            }
        }
    }

    private void ApplyAllEmpHighlights()
    {
        foreach (var kv in _empListSources)
        {
            var list = kv.Key;
            var sourceList = kv.Value;
            if (!GodotObject.IsInstanceValid(list) || !list.IsInsideTree()) continue;
            int idx = 0;
            foreach (var ch in list.GetChildren())
            {
                if (ch is Control ctrl)
                {
                    if (idx < sourceList.Count)
                        ApplyEmpRowHighlight(ctrl, sourceList[idx].Id);
                    idx++;
                }
            }
        }
    }

    /// <summary>注册员工列表 + 对应的数据源（用于索引匹配高亮）</summary>
    private void RegisterEmpList(VBoxContainer list, List<Employee> source)
    {
        _empListSources[list] = source;
        list.TreeExited += () => { if (_empListSources.ContainsKey(list)) _empListSources.Remove(list); };
    }

    /// <summary>创建标准的可多选员工行容器（PanelContainer + HBoxContainer，类似团队列表样式）</summary>
    private (PanelContainer pc, HBoxContainer hb) MakeEmpRowContainer(Employee emp)
    {
        var pc = new PanelContainer();
        pc.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        pc.MouseFilter = Control.MouseFilterEnum.Stop;
        pc.SetMeta("_empId", emp.Id);

        ApplyEmpRowHighlight(pc, emp.Id);

        var hb = new HBoxContainer();
        hb.AddThemeConstantOverride("separation", (int)(UIScale * 4));
        hb.MouseFilter = Control.MouseFilterEnum.Ignore;
        pc.AddChild(hb);

        pc.MouseEntered += () =>
        {
            if (!GodotObject.IsInstanceValid(pc)) return;
            _hoveredEmpId = emp.Id;
            ApplyEmpRowHighlight(pc, emp.Id);
        };
        pc.MouseExited += () =>
        {
            if (!GodotObject.IsInstanceValid(pc)) return;
            _hoveredEmpId = -1;
            ApplyEmpRowHighlight(pc, emp.Id);
        };

        return (pc, hb);
    }

    /// <summary>创建标准的点击多选处理器（包含左键单选/多选，右键弹出菜单）</summary>
    private void AttachEmpClickHandler(Control row, Employee emp, int empIdx, List<Employee> shiftSource)
    {
        TouchContext.Bind(row, ie =>
        {
            if (!(ie is InputEventMouseButton mb) || !mb.Pressed) return;
            if (!GodotObject.IsInstanceValid(row) || row.GetParent() == null) return;

            bool ctrl = (mb.CtrlPressed || mb.MetaPressed);
            bool shift = mb.ShiftPressed;

            if (mb.ButtonIndex == MouseButton.Right)
            {
                bool wasSelected = _selectedEmployees.Contains(emp.Id);
                if (!wasSelected)
                {
                    DlcManager.Log("Select", $"right-click on emp {emp.Id} (not selected), clearing {_selectedEmployees.Count} existing");
                    _selectedEmployees.Clear();
                    _selectedEmployees.Add(emp.Id);
                    _lastEmpClickIndex = empIdx;
                }
                else DlcManager.Log("Select", $"right-click on selected emp {emp.Id}, keeping {_selectedEmployees.Count} selections");
                RefreshEmpListHighlights(row);
                DlcManager.Log("Select", $"after right-click: count={_selectedEmployees.Count}, {( _selectedEmployees.Count > 1 ? "batch menu" : "context menu")}");
                if (_selectedEmployees.Count > 1) ShowBatchEmployeeMenu();
                else ShowEmployeeContextMenu(emp);
                return;
            }

            if (mb.ButtonIndex != MouseButton.Left) return;
            ProcessSelect(ctrl, shift);
            DlcManager.Log("Select", $"left-click emp {emp.Id} ctrl={ctrl} shift={shift} → sel=[{string.Join(",", _selectedEmployees)}]");
            RefreshEmpListHighlights(row);
            if (mb.DoubleClick && !ctrl && !shift) ShowEmployeeTalent(emp);

            void ProcessSelect(bool c, bool s)
            {
                if (c)
                {
                    if (_selectedEmployees.Contains(emp.Id)) _selectedEmployees.Remove(emp.Id);
                    else _selectedEmployees.Add(emp.Id);
                    _lastEmpClickIndex = empIdx;
                }
                else if (s && _lastEmpClickIndex >= 0)
                {
                    int start = Mathf.Min(_lastEmpClickIndex, empIdx);
                    int end = Mathf.Max(_lastEmpClickIndex, empIdx);
                    for (int i = start; i <= end && i < shiftSource.Count; i++)
                        _selectedEmployees.Add(shiftSource[i].Id);
                }
                else
                {
                    _selectedEmployees.Clear();
                    _selectedEmployees.Add(emp.Id);
                    _lastEmpClickIndex = empIdx;
                }
            }
        });
    }

    private readonly Dictionary<Panel, Action> _employeeWindowKeys = new();

    /// <summary>注册当前面板快捷键：source=Ctrl+A全选源, onSelChg=选择变化回调, onEnter=回车操作</summary>
    private void SetupEmpSelectAllKeys(Panel panel, List<Employee> source, Action onSelChanged = null, Action onEnter = null)
    {
        if (!_employeeWindowKeys.ContainsKey(panel))
        {
            _employeeWindowKeys[panel] = () => SetupEmpSelectAllKeys(panel, source, onSelChanged, onEnter);
            panel.TreeExiting += () => _employeeWindowKeys.Remove(panel);
        }
        _activePanelEmpSource = source;
        _activePanelOnSelectChanged = onSelChanged;
        _activePanelEnterAction = onEnter;
        // 统一的全选回调（_Input 直接调用，不依赖事件路由）
        _activePanelSelectAllAction = source != null
            ? () =>
            {
                _selectedEmployees.Clear();
                foreach (var e in source) _selectedEmployees.Add(e.Id);
                _activePanelOnSelectChanged?.Invoke();
                // 刷新所有打开的员工列表的选中高亮
                foreach (var kv in _empListSources)
                {
                    if (!GodotObject.IsInstanceValid(kv.Key)) continue;
                    int idx = 0;
                    foreach (var ch in kv.Key.GetChildren())
                    {
                        if (ch is Control ctrl && idx < kv.Value.Count)
                            ApplyEmpRowHighlight(ctrl, kv.Value[idx].Id);
                        idx++;
                    }
                }
            }
            : null;
    }
    private bool _ctxMenuOpen;
    private void ApplyRowHover(Control pc, bool hovered)
    {
        if (hovered)
        {
            pc.AddThemeStyleboxOverride("panel", new StyleBoxFlat
            {
                BgColor = new Color(0.25f, 0.25f, 0.25f, 0.10f),
                BorderWidthLeft = 2, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
                BorderColor = new Color(0.35f, 0.35f, 0.35f, 0.25f),
                ContentMarginLeft = 4, ContentMarginRight = 4, ContentMarginTop = 2, ContentMarginBottom = 2,
            });
        }
        else
        {
            pc.AddThemeStyleboxOverride("panel", new StyleBoxFlat
            {
                BgColor = new Color(1, 1, 1, 0.01f),
                BorderWidthLeft = 2, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
                BorderColor = new Color(1, 1, 1, 0f),
                ContentMarginLeft = 4, ContentMarginRight = 4, ContentMarginTop = 2, ContentMarginBottom = 2,
            });
        }
    }

    private HBoxContainer TeamColumns()
    {
        var columns = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        columns.AddThemeConstantOverride("separation", (int)(UIScale * 4));
        return columns;
    }

    private Label TeamCell(string text, int column, Color color, string hint = null)
    {
        var label = hint == null ? MkPLabel(text, 12, color) : WorkspaceUi.HintText(text, hint, 12, color);
        if (hint == null) label.MouseFilter = Control.MouseFilterEnum.Ignore;
        else label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.CustomMinimumSize = new(UIScale * (column switch { 0 => 88, 1 => 45, 2 => 71, 3 => 79, _ => 84 }), 0);
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        label.SizeFlagsStretchRatio = column switch { 0 => 2, 1 => 1, 2 => 1.4f, 3 => 2.4f, _ => 1.8f };
        return label;
    }

    private static (float Mean, int High) TeamFatigue(Team team) => team.Members.Count == 0 ? (0, 0) :
        (team.Members.Average(member => member.Fatigue), team.Members.Count(member => member.Fatigue >= Team.HighFatigue));

    private static string TeamFatigueText(Team team)
    {
        if (team.Members.Count == 0) return Loc.Tr("interface.team.fatigue_empty");
        var (mean, high) = TeamFatigue(team);
        string average = Loc.TrF("interface.team.fatigue_mean", mean);
        return high > 0 ? average + " · " + Loc.TrF("interface.team.fatigue_high", high) : average;
    }

    private VBoxContainer MakeTeamFatigueCell(Team team)
    {
        var (mean, high) = TeamFatigue(team);
        var label = TeamCell(team.Members.Count == 0 ? "—" : high > 0 ?
            Loc.TrF("interface.team.fatigue_short", mean, high) : $"{mean:F0}/100", 4, DeskInk);
        var cell = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = label.CustomMinimumSize, SizeFlagsHorizontal = label.SizeFlagsHorizontal,
            SizeFlagsStretchRatio = label.SizeFlagsStretchRatio, Alignment = BoxContainer.AlignmentMode.Center };
        cell.AddThemeConstantOverride("separation", 2);
        label.CustomMinimumSize = Vector2.Zero;
        cell.AddChild(label);
        if (team.Members.Count > 0)
        {
            var bar = new ProgressBar { ShowPercentage = false, Value = mean, CustomMinimumSize = new(0, 4 * UIScale),
                MouseFilter = Control.MouseFilterEnum.Ignore };
            var fill = high > 0 ? new Color("a63235") : mean >= 50 ? new Color("92651f") : DeskTeal;
            bar.AddThemeStyleboxOverride("background", Theme.Panel(BusinessFieldFill, radius: 2));
            bar.AddThemeStyleboxOverride("fill", Theme.Panel(fill, radius: 2));
            cell.AddChild(bar);
        }
        return cell;
    }

    private PanelContainer MakeTeamRow(Team team)
    {
        var pc = new PanelContainer();
        pc.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        pc.MouseFilter = Control.MouseFilterEnum.Stop;
        ApplyRowHover(pc, false);

        var hb = TeamColumns();
        pc.AddChild(hb);

        float teamSalary = team.Members.Sum(IndustryPayrollCost);
        string taskInfo = team.Task switch
        {
            TeamTask.DevelopGame when team.CurrentProject?.Phase == DevPhase.ConceptPlanning => Loc.Tr("stage_plan.concept"),
            TeamTask.DevelopGame => StoreTeamText.Developing(team.CurrentProject?.Name ?? "???"),
            TeamTask.ResearchTech => Loc.TrF("status.researching", team.TargetTech?.Name ?? "???"),
            TeamTask.Outsource when TeamHasDateAudit(team) => CT("audit.busy", team.OutsourceMonthsRemaining),
            TeamTask.Outsource => Loc.TrF("status.outsourcing_n", team.CurrentContract?.Name ?? "?", team.OutsourceMonthsRemaining),
            TeamTask.Refactor => Loc.Tr("status.refactoring"),
            TeamTask.DevelopEngine => Loc.Tr("status.developing_engine"),
            _ => StoreTeamText.Idle
        };
        Color taskColor = team.Task == TeamTask.None ? new Color(0.15f, 0.5f, 0.15f) : new Color(0.55f, 0.35f, 0.1f);

        hb.AddChild(TeamCell(team.Name, 0, DeskInk));
        hb.AddChild(TeamCell(StoreTeamText.People(team.Members.Count), 1, DeskInk));
        hb.AddChild(TeamCell(StoreTeamText.Monthly(teamSalary), 2, DeskInk));
        string status = team.OnTeamVacation ? Loc.TrF("interface.team.vacation_remaining", team.VacationDaysRemaining) : taskInfo;
        hb.AddChild(TeamCell(status, 3, team.OnTeamVacation ? DeskTeal : taskColor));
        hb.AddChild(MakeTeamFatigueCell(team));
        pc.TooltipText = $"{team.Name} · {status}\n{TeamFatigueText(team)}";

        // 双击打开团队员工管理
        Team tRef = team;
        TouchContext.Bind(pc, ie =>
        {
            if (!(ie is InputEventMouseButton mb) || !mb.Pressed)
                return;
            if (mb.ButtonIndex == MouseButton.Right)
            {
                ShowTeamContextMenu(tRef);
                return;
            }
            if (mb.ButtonIndex == MouseButton.Left && mb.DoubleClick)
                ShowTeamEmployeeDetail(tRef);
        });

        // 悬停
        pc.MouseEntered += () => ApplyRowHover(pc, true);
        pc.MouseExited += () => ApplyRowHover(pc, false);

        return pc;
    }

    /// <summary>团队员工管理弹窗（双击团队打开）</summary>
    internal void ShowTeamEmployeeDetail(Team team)
    {
        float S(float size) => size * UIScale;
        var p = MakeWorkspaceWindow(team.Name, new(650, 440), new(420, 270), "team/" + team.DesktopId);
        RegisterLesson(p, "team_members", "manual.fatigue");
        p.Name = "TeamEmployees";
        var body = new VBoxContainer();
        p.AddChild(body);
        body.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        body.OffsetLeft = S(16); body.OffsetRight = -S(16);
        body.OffsetTop = S(ManagementHeaderHeight + 12); body.OffsetBottom = -S(14);
        body.AddThemeConstantOverride("separation", 8);
        var info = MkPLabel("", 12, DeskSlate);
        info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        body.AddChild(info);
        var studios = WorkspaceUi.ActionButton(Loc.Tr("indoor_studio.manage"), () => OpenStudioDirectory(team));
        body.AddChild(studios);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        body.AddChild(scroll);
        var table = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(table);
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", (int)S(4));
        table.AddChild(header);
        string[] columns = { "panel.col_employee", "panel.col_level", "panel.col_status", "panel.col_salary", "panel.col_fatigue", "panel.col_satisfaction" };
        float[] widths = { S(130), S(50), S(55), S(75), S(60), S(60) };
        for (int i = 0; i < columns.Length; i++)
        {
            string help = i switch { 1 => "manual.staff.purpose", 4 => "manual.fatigue.purpose", 5 => "tut.tooltip.satisfaction", _ => null };
            var label = help == null ? MkPLabel(Loc.Tr(columns[i]), 12, DeskInk) : WorkspaceUi.HintText(Loc.Tr(columns[i]), Loc.Tr(help), 12, DeskInk);
            label.AutowrapMode = TextServer.AutowrapMode.Off;
            label.CustomMinimumSize = new(widths[i], 0);
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            header.AddChild(label);
        }
        var list = new VBoxContainer { Name = "TeamEmployeeRows" };
        table.AddChild(list);
        var source = new List<Employee>();
        RegisterEmpList(list, source);
        SetupEmpSelectAllKeys(p, source);

        var actions = new HFlowContainer();
        body.AddChild(actions);
        actions.AddChild(Theme.CreateButton(Loc.Tr("panel.btn_back_team_list"), () => {
            CloseManagementPanel(p);
            ShowTeamPanel();
        }));
        var bbq = Theme.CreateButton(Loc.Tr("panel.btn_bbq"), () => ShowStaffTeamBuilding(team));
        actions.AddChild(Theme.CreateButton(Loc.Tr("staff.team_building_all"), () => ShowStaffTeamBuilding(null)));
        actions.AddChild(Theme.CreateButton(Loc.Tr("staff.company_settings"), ShowStaffCompanySettings));
        actions.AddChild(bbq);
        var rename = Theme.CreateButton(Loc.Tr("menu.rename"), () => ShowTeamNameDialog(team));
        actions.AddChild(rename);
        var planner = new OptionButton { Name = "TeamPlanner", FitToLongestItem = false, TooltipText = Loc.Tr("stage_plan.team_hint") };
        StyleBusinessPicker(planner);
        body.AddChild(planner);
        planner.ItemSelected += index => {
            int id = planner.GetItemId((int)index);
            var specialist = team.Members.Find(member => member.Id == id);
            if ((id == 0 || specialist != null) && _teamMgr.SetPlanner(team, specialist)) RefreshRosterWindows();
        };
        string plannerChoices = null;
        var vacation = WorkspaceUi.Actions();
        body.AddChild(vacation);
        var autoVacation = new CheckBox { Text = Loc.Tr("interface.team.vacation_auto"), ButtonPressed = team.AutoVacation,
            TooltipText = Loc.Tr("interface.team.vacation_hint") };
        autoVacation.Toggled += enabled => {
            if (!_teamMgr.Teams.Contains(team)) return;
            team.AutoVacation = enabled;
            if (enabled) team.ScheduleAutoVacation(_autoVacationThreshold);
            RefreshRosterWindows();
        };
        vacation.AddChild(autoVacation);
        var duration = new OptionButton { TooltipText = Loc.Tr("interface.team.vacation_hint") };
        Theme.StyleOptionButton(duration);
        for (int days = 1; days <= 3; days++) duration.AddItem(Loc.TrF("interface.team.vacation_days", days), days);
        duration.Select(team.RecommendedVacationDays() - 1);
        vacation.AddChild(duration);
        var takeVacation = WorkspaceUi.ActionButton(Loc.Tr("interface.team.vacation_take"), () => {
            if (_teamMgr.Teams.Contains(team) && team.StartVacation(duration.GetSelectedId())) RefreshRosterWindows();
        });
        vacation.AddChild(takeVacation);

        TrackRoster(p, () => {
            var hash = new HashCode();
            hash.Add(_teamMgr.Teams.Contains(team));
            hash.Add(team.Name);
            hash.Add(team.Task);
            hash.Add(team.GetChemistryBonus());
            hash.Add(StudioRevision);
            hash.Add(team.VacationDaysRemaining);
            hash.Add(team.AutoVacation);
            hash.Add(team.CurrentProject?.Name);
            hash.Add(team.CurrentProject?.Phase);
            hash.Add(team.Planner?.Id);
            foreach (var employee in team.Members) AddEmployeeRosterState(ref hash, employee);
            return hash.ToHashCode();
        }, () => {
            bool active = _teamMgr.Teams.Contains(team);
            var members = active ? team.Members.OrderByDescending(member => member.Fatigue).ToArray() : Array.Empty<Employee>();
            if (!members.SequenceEqual(source)) _lastEmpClickIndex = -1;
            source.Clear();
            source.AddRange(members);
            studios.Visible = active && StudioClusters.Count > 0;
            float teamSalary = source.Sum(IndustryPayrollCost);
            string taskInfo = team.Task switch
            {
                TeamTask.None => Loc.Tr("status.idle"),
                TeamTask.DevelopGame when team.CurrentProject?.Phase == DevPhase.ConceptPlanning => Loc.Tr("stage_plan.concept"),
                TeamTask.DevelopGame => Loc.TrF("status.developing_game", team.CurrentProject?.Name ?? "???"),
                TeamTask.ResearchTech => Loc.Tr("status.researching_tech"),
                TeamTask.Refactor => Loc.Tr("status.refactoring"),
                TeamTask.DevelopEngine => Loc.Tr("status.developing_engine"),
                TeamTask.Outsource => Loc.Tr("status.outsourcing"),
                _ => Loc.Tr("status.busy")
            };
            info.Text = active ? Loc.TrF("interface.team.details", team.Name, taskInfo, team.GetChemistryBonus(), teamSalary)
                : Loc.Tr("toast.team_disbanded");
            if (active)
            {
                p.SetWorkspaceTitle(team.Name);
                info.Text += "\n" + TeamFatigueText(team);
                if (team.OnTeamVacation) info.Text += " · " + Loc.TrF("interface.team.vacation_remaining", team.VacationDaysRemaining);
            }
            var specialists = members.Where(member => member.PlanningLevel > 0).OrderByDescending(member => member.PlanningLevel).ThenBy(member => member.Id).ToArray();
            string choices = string.Join("\n", specialists.Select(member => $"{member.Id}:{member.PlanningLevel}:{member.DisplayName}"));
            if (plannerChoices != choices)
            {
                plannerChoices = choices;
                planner.Clear();
                planner.AddItem(Loc.Tr("stage_plan.team_vacant"), 0);
                foreach (var specialist in specialists)
                    planner.AddItem(Loc.TrF("stage_plan.team_named", specialist.DisplayName, specialist.PlanningLevel), specialist.Id);
            }
            planner.Select(planner.GetItemIndex(team.Planner?.Id ?? 0));
            planner.TooltipText = planner.Text;
            planner.Disabled = !active || specialists.Length == 0;
            autoVacation.SetPressedNoSignal(team.AutoVacation);
            rename.Disabled = bbq.Disabled = autoVacation.Disabled = !active;
            duration.Disabled = takeVacation.Disabled = !active || members.Length == 0 || team.OnTeamVacation;
            ReplaceRosterRows(list, scroll, () => BuildTeamEmployeeRows(team, list, source, teamSalary));
        });
    }

    private void BuildTeamEmployeeRows(Team team, VBoxContainer list, List<Employee> source, float teamSalary)
    {
        float S(float size) => size * UIScale;
        if (source.Count == 0) list.AddChild(MkPLabel(Loc.Tr("toast.no_employee_dev"), 13, DeskMuted));
        for (int ei = 0; ei < source.Count; ei++)
        {
            var emp = source[ei];
            int jobLv = emp.GetHighestLevel();
            Color fatigueC = emp.Fatigue > 70 ? new Color(0.9f, 0.3f, 0.2f) : emp.Fatigue > 40 ? new Color(0.9f, 0.6f, 0.2f) : new Color(0.3f, 0.7f, 0.3f);
            Color satC = emp.Satisfaction > 70 ? new Color(0.2f, 0.7f, 0.3f) : emp.Satisfaction > 40 ? new Color(0.9f, 0.6f, 0.2f) : new Color(0.9f, 0.2f, 0.2f);
            string icon = emp.IsCaptain ? "👤" : emp.IsChiefArchitect ? "★" : "";
            string status = team.OnTeamVacation ? Loc.Tr("interface.team.vacation_status")
                : emp.TrainingLeaveMonths > 0 ? Loc.TrF("status.training", emp.TrainingLeaveMonths) : Loc.Tr("status.none");

            var (pc, hb) = MakeEmpRowContainer(emp);
            void AddL(string text, float w, int r, int g, int b)
            {
                var l = new Label { Text = text, CustomMinimumSize = new(w, UIScale * 30) };
                l.AutowrapMode = TextServer.AutowrapMode.Word;
                l.AddThemeFontSizeOverride("font_size", 12);
                l.AddThemeColorOverride("font_color", new Color(r / 255f, g / 255f, b / 255f));
                l.MouseFilter = Control.MouseFilterEnum.Ignore;
                hb.AddChild(l);
            }

            AddEmployeeIdentity(hb, emp, icon, S(130));
            AddL(Loc.TrF("ui.lv", jobLv), S(50), 76, 128, 89);
            AddL(status, S(55), emp.TrainingLeaveMonths > 0 ? 200 : 120, emp.TrainingLeaveMonths > 0 ? 100 : 120, emp.TrainingLeaveMonths > 0 ? 40 : 120);
            AddL($"¥{IndustryPayrollCost(emp):N0}", S(75), 38, 51, 76);
            AddL($"{emp.Fatigue:F0}%", S(60), (int)(fatigueC.R * 255), (int)(fatigueC.G * 255), (int)(fatigueC.B * 255));
            AddL($"{emp.Satisfaction:F0}%", S(60), (int)(satC.R * 255), (int)(satC.G * 255), (int)(satC.B * 255));

            AttachEmpClickHandler(pc, emp, ei, source);
            list.AddChild(pc);
        }

        // 汇总行
        int eCnt = source.Count;
        float avgFat = eCnt > 0 ? source.Average(m => m.Fatigue) : 0;
        float avgS = eCnt > 0 ? source.Average(m => m.Satisfaction) : 0;
        AddListSummary(list,
            new[] { Loc.TrF("ui.summary_emp", eCnt), "", "", $"¥{teamSalary:N0}", $"{avgFat:F0}%", $"{avgS:F0}%" },
            new[] { S(130), S(50), S(55), S(75), S(60), S(60) });

    }

    /// <summary>选择工位上的员工：关闭所有弹窗，打开员工菜单</summary>
    public void OnCharacterClicked(Employee emp)
    {
        // 关闭已有弹窗
        if (_openPopup != null) { _openPopup.Close(); _openPopup = null; }
        if (_openDevPopup != null) { _openDevPopup.Close(); _openDevPopup = null; }
        // 显示右键菜单（单员工操作）
        ShowEmployeeContextMenu(emp);
    }

    /// <summary>右键菜单：员工操作</summary>
    private void CloseExistingContextMenu()
    {
        var toFree = new System.Collections.Generic.List<PopupMenu>();
        foreach (var child in _uiLayer.GetChildren())
            if (child is PopupMenu pm && (pm.Name == "_ctxMenu" || pm.Name == "_batchMenu"))
                toFree.Add(pm);
        foreach (var pm in toFree)
        {
            pm.Hide();
            pm.QueueFree();
        }
    }

    private void ShowEmployeeContextMenu(Employee emp)
    {
        if (!_empMgr.Employees.Contains(emp)) return;
        var fromTeam = _teamMgr.TeamOf(emp);
        // 关闭已有右键菜单
        CloseExistingContextMenu();
        var menu = new PopupMenu();
        menu.Name = "_ctxMenu";

        menu.AddItem(Loc.TrF("menu.emp_title", TalentRosterName(emp)) + " · " + emp.TeamLabel);
        menu.SetItemDisabled(0, true);
        menu.AddSeparator();

        const int talentId = 7;
        menu.AddItem(Loc.Tr("emp.talent_open"), talentId);
        menu.AddSeparator();

        // 从团队移除
        if (fromTeam != null)
        {
            menu.AddItem(Loc.Tr("menu.remove_from_team"), 1);
        }

        // 分配团队
        menu.AddItem(Loc.Tr("menu.assign_team"), 2);

        // 设为队长
        if (fromTeam != null && !emp.IsCaptain)
        {
            menu.AddItem(Loc.Tr("menu.set_captain"), 3);
        }

        const int trainId = 4;
        int cooldown = emp.TrainingCooldown(GameMonth);
        bool canTrain = emp.TrainingLeaveMonths <= 0 && cooldown == 0;
        string trainLabel = canTrain ? Loc.Tr("menu.train") : emp.TrainingLeaveMonths > 0
            ? Loc.TrF("menu.training_in_progress", emp.TrainingLeaveMonths) : Loc.TrF("menu.train_cooldown", cooldown);
        menu.AddItem(trainLabel, trainId);
        menu.SetItemDisabled(menu.ItemCount - 1, !canTrain);

        menu.AddSeparator();

        // 解雇
        AddStaffPayMenu(menu, individual: true);
        menu.AddItem(Loc.Tr("menu.fire"), 5);
        menu.AddSeparator();
        menu.AddItem(Loc.Tr("menu.close"), 6);
        const int helpId = 814;
        menu.AddItem("？ " + Loc.UiText("员工操作", "Employee actions"), helpId);

        menu.Size = new Vector2I(180, 0);

        menu.IdPressed += (long id) =>
        {
            if (id == helpId)
            {
                _ctxMenuOpen = false;
                menu.Hide();
                menu.QueueFree();
                Callable.From(ShowEmployeeActionsGuide).CallDeferred();
                return;
            }
            if (!_empMgr.Employees.Contains(emp)) { menu.QueueFree(); return; }
            if ((id == 1 || id == 3) && fromTeam != _teamMgr.TeamOf(emp)) { menu.QueueFree(); return; }
            if (HandleStaffPayMenu(id, [emp], individual: true)) { _ctxMenuOpen = false; menu.QueueFree(); return; }
            switch (id)
            {
                case 1: // 从团队移除
                    if (fromTeam != null)
                    {
                        _teamMgr.RemoveFromTeam(fromTeam, emp);
                        RefreshRosterWindows();
                        ShowToast(Loc.Tr("toast.removed"), Loc.TrF("toast.removed_msg", emp.DisplayName, fromTeam.Name), new Color(0.7f, 0.5f, 0.2f));
                    }
                    break;
                case 2: // 分配团队
                    ShowAssignTeamPopup(emp);
                    break;
                case 3: // 设为队长
                    if (AssignCaptain(fromTeam, emp)) RefreshRosterWindows();
                    break;
                case talentId:
                    ShowEmployeeTalent(emp);
                    break;
                case trainId:
                    ShowStaffTraining([emp]);
                    break;
                case 5: // 解雇
                    ShowStaffDismissal([emp]);
                    break;
            }
            _ctxMenuOpen = false; menu.QueueFree();
        };
        menu.PopupHide += () => { _ctxMenuOpen = false; menu.QueueFree(); };

        _uiLayer.AddChild(menu);
        _ctxMenuOpen = true;
        menu.PopupHide += () => _ctxMenuOpen = false;
        UiContextMenu.Open(menu, _uiLayer, GetViewport().GetMousePosition());
    }

    private void ShowEmployeeActionsGuide()
    {
        if (!Alive(_uiLayer) || !HasStudioClock || _gameOver || PageGuideVisible) return;
        const string topic = "employee_actions";
        string body = Loc.UiText(
            "先看菜单顶端的姓名和所属团队。点「查看天赋」可核对能力。点「分配团队...」并选目标队伍，成功后看通知和员工名单。「新建团队」只能用空闲员工。在队成员可「从团队移除」，非队长还可「设为队长」。\n\n" +
            "点「培训」后选能力，核对成功率和费用。员工培训期间会离岗，冷却中或放假时无法安排培训。勾选服务协议前，先看可能需要偿还的费用。「安排放假」可为个人设置天数，培训中不能安排。\n\n" +
            "「主动调薪」会增加每月工资，「发奖金」只支付一次。「协商降薪」开放时，提交前核对离职风险。提交后回员工详情查看月薪和满意度。\n\n" +
            "「解雇」会先打开补偿方案。核对费用并安排接手人后，再在弹窗里点「解雇」。确认后员工离开工作室，名单随即刷新，同事的满意度也可能下降。",
            "Check the name and team at the top of the menu. Choose View Talent to check abilities. To move an employee, choose Assign to Team and select a team, then check the notice and roster. New teams can only be formed from idle employees. Team members can be removed or made captain if they are not already captain.\n\n" +
            "For training, select an ability and review the success chance and fee. Staff are away during training. Leave or a cooldown blocks new training. Check the possible repayment before choosing a training service agreement. Schedule leave sets days off for this employee and is unavailable during training.\n\n" +
            "A voluntary raise increases monthly payroll. A bonus is a one-time cost. If a pay cut can be negotiated, check the departure risk before submitting. Check salary and satisfaction in the employee profile afterward.\n\n" +
            "Dismiss opens the severance options first. Check the cost and arrange a handover before confirming Dismiss in the dialog. The employee leaves and the roster refreshes. Dismissal can also lower coworkers’ satisfaction.");
        if (Alive(_tutorialSpotlight)) _tutorialSpotlight.Hide();
        if (Alive(_tutorialMask)) _tutorialMask.Hide();
        var popup = _pageTutorial = ShowPageGuide(_uiLayer, Loc.Tr("manual.staff.title"), body);
        popup.SetMeta("guide_topic", topic);
        if (popup.Visible) _tutorialMgr.SeenPages.Add(topic);
    }

    /// <summary>分配团队弹窗</summary>
    private void ShowAssignTeamPopup(Employee emp)
    {
        var menu = new PopupMenu();
        menu.Name = "_assignMenu";

        menu.AddItem(Loc.TrF("menu.assign_emp_to", emp.DisplayName));
        menu.SetItemDisabled(0, true);
        menu.AddSeparator();

        int id = 1;
        foreach (var team in _teamMgr.Teams)
        {
            menu.AddItem(Loc.TrF("ui.join_team_fmt", team.Name, team.Members.Count), id);
            id++;
        }
        menu.AddSeparator();
        menu.AddItem(Loc.Tr("ui.new_team_idle"), id);
        menu.SetItemDisabled(menu.ItemCount - 1, !_teamMgr.GetIdleEmployees().Contains(emp));

        menu.Size = new Vector2I(220, 0);

        var teams = new List<Team>(_teamMgr.Teams);
        menu.IdPressed += (long sel) =>
        {
            int idx = (int)sel - 1;
            if (idx >= 0 && idx < teams.Count)
            {
                var targetTeam = teams[idx];
                if (!_teamMgr.AddToTeam(targetTeam, emp)) { menu.QueueFree(); return; }
                RefreshRosterWindows();
                ShowToast(Loc.Tr("toast.assign_ok"), Loc.TrF("toast.assign_msg", emp.DisplayName, targetTeam.Name), new Color(0.3f, 0.7f, 0.4f));
            }
            else if (idx == teams.Count)
            {
                // 新建团队（仅从空闲员工中创建，不带走已在团队中的员工）
                var idle = _teamMgr.GetIdleEmployees();
                if (!idle.Contains(emp)) { menu.QueueFree(); return; }
                var members = idle.OrderByDescending(member => member == emp).Take(TeamManager.AutoTeamSize).ToList();
                var captain = members.FirstOrDefault(e => e.CanMentor);
                var newTeam = _teamMgr.CreateTeam(null, members, captain);
                RefreshRosterWindows();
                ShowToast(Loc.Tr("toast.team_created"), Loc.TrF("toast.team_created_msg", newTeam.Name, members.Count), new Color(0.3f, 0.7f, 0.5f));
            }
            menu.QueueFree();
        };
        menu.PopupHide += () => menu.QueueFree();

        _uiLayer.AddChild(menu);
        UiContextMenu.Open(menu, _uiLayer, GetViewport().GetMousePosition());
    }

    /// <summary>团队右键菜单</summary>
    private void ShowTeamContextMenu(Team team)
    {
        var menu = new PopupMenu();
        menu.Name = "_teamCtxMenu";

        menu.AddItem(Loc.TrF("menu.team_title", team.Name));
        menu.SetItemDisabled(0, true);
        menu.AddSeparator();

        menu.AddItem(Loc.Tr("menu.view_employees"), 1);
        menu.AddItem(BusinessText("发送到桌面", "Send to desktop"), 6);
        menu.AddItem(Loc.Tr("menu.rename"), 2);
        menu.AddSeparator();

        int trainable = team.Members.Count(e => e.CanTrain(GameMonth));
        menu.AddItem(Loc.TrF("menu.mass_train", ResourceManager.TrainingFee * trainable), 3);
        menu.SetItemDisabled(menu.ItemCount - 1, trainable == 0);
        menu.AddSeparator();

        menu.AddItem(Loc.Tr("menu.disband"), 4);
        menu.AddItem(Loc.Tr("menu.close"), 5);

        menu.Size = new Vector2I(200, 0);

        var tRef = team;
        menu.IdPressed += (long id) =>
        {
            switch (id)
            {
                case 1: ShowTeamEmployeeDetail(tRef); break;
                case 6: PinFile("team:" + tRef.DesktopId); break;
                case 2: ShowTeamNameDialog(tRef); break;
                case 3:
                    ShowStaffTraining(tRef.Members);
                    break;
                case 4:
                    _teamMgr.DisbandTeam(tRef);
                    ShowToast(Loc.Tr("toast.team_disbanded"), tRef.Name, new Color(0.8f, 0.3f, 0.2f));
                    RefreshRosterWindows();
                    break;
            }
            menu.QueueFree();
        };
        menu.PopupHide += () => menu.QueueFree();
        _uiLayer.AddChild(menu);
        UiContextMenu.Open(menu, _uiLayer, GetViewport().GetMousePosition());
    }

    internal void ShowTeamNameDialog(Team team = null, bool includeUnassigned = false)
    {
        var window = MakeWorkspaceWindow(Loc.Tr(team == null ? "panel.btn_create_team" : "menu.rename"), new(390, 205), new(320, 180));
        RegisterLesson(window, "team_name", "manual.teams");
        var form = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        AddScroll(window).AddChild(form);
        var input = new LineEdit { PlaceholderText = Loc.Tr("dlg.rename_placeholder"), Text = team?.Name ?? _teamMgr.AvailableName() };
        form.AddChild(input);
        var error = WorkspaceUi.Text("", 13, Theme.Danger);
        form.AddChild(error);
        void Confirm()
        {
            if (window.IsQueuedForDeletion()) return;
            string name = input.Text.Trim();
            if (team != null && !_teamMgr.Teams.Contains(team)) { CloseManagementPanel(window); return; }
            if (team == null)
            {
                if (name.Length == 0 || _teamMgr.NameInUse(name)) { error.Text = Loc.Tr("interface.team.invalid_name"); return; }
                var members = includeUnassigned ? _teamMgr.GetIdleEmployees().Take(TeamManager.AutoTeamSize).ToList() : new List<Employee>();
                _teamMgr.CreateTeam(name, members, members.FirstOrDefault(e => e.CanMentor));
                ShowToast(Loc.Tr("toast.team_created"), Loc.TrF("toast.team_created_msg", name, members.Count), Theme.Success);
            }
            else
            {
                if (!_teamMgr.RenameTeam(team, name)) { error.Text = Loc.Tr("interface.team.invalid_name"); return; }
                ShowToast(Loc.Tr("toast.team_rename_ok"), Loc.TrF("toast.team_rename_msg", name), Theme.Success);
            }
            CloseManagementPanel(window);
            RefreshRosterWindows();
        }
        var actions = new HBoxContainer();
        form.AddChild(actions);
        actions.AddChild(Theme.CreateButton(Loc.Tr("dlg.confirm"), Confirm));
        actions.AddChild(Theme.CreateButton(Loc.Tr("dlg.cancel"), () => CloseManagementPanel(window)));
        input.TextSubmitted += _ => Confirm();
        input.GrabFocus();
        input.SelectAll();
    }

    /// <summary>批量操作菜单（多选员工时）</summary>
    private void ShowBatchEmployeeMenu()
    {
        CloseExistingContextMenu();
        var employees = _empMgr.Employees.Where(e => _selectedEmployees.Contains(e.Id)).ToList();
        if (employees.Count == 0) return;

        var menu = new PopupMenu();
        menu.Name = "_batchMenu";
        menu.AddItem(Loc.TrF("menu.batch_title", employees.Count));
        menu.SetItemDisabled(0, true);
        menu.AddSeparator();

        int trainable = employees.Count(e => e.CanTrain(GameMonth));
        menu.AddItem(Loc.TrF("menu.batch_train_item", trainable, trainable * ResourceManager.TrainingFee), 1);
        menu.SetItemDisabled(menu.ItemCount - 1, trainable == 0);
        menu.AddSeparator();

        menu.AddItem(Loc.Tr("menu.batch_assign_item"), 2);
        AddStaffPayMenu(menu, individual: false);
        menu.AddItem(Loc.Tr("menu.batch_fire_item"), 3);
        menu.AddItem(Loc.Tr("menu.close"), 4);

        menu.Size = new Vector2I(240, 0);

        menu.IdPressed += (long id) =>
        {
            if (HandleStaffPayMenu(id, employees.ToArray(), individual: false)) { _ctxMenuOpen = false; menu.QueueFree(); return; }
            switch (id)
            {
                case 1: // 批量培训
                    ShowStaffTraining(employees);
                    break;
                case 2: // 分配团队
                    ShowBatchAssignPopup(employees);
                    break;
                case 3: // 解雇全部
                    ShowStaffDismissal(employees);
                    break;
            }
            _ctxMenuOpen = false; menu.QueueFree();
        };
        _ctxMenuOpen = true;
        menu.PopupHide += () => { _ctxMenuOpen = false; menu.QueueFree(); };
        _uiLayer.AddChild(menu);
        UiContextMenu.Open(menu, _uiLayer, GetViewport().GetMousePosition());
    }

    private void ShowBatchAssignPopup(List<Employee> emps)
    {
        var menu = new PopupMenu();
        menu.AddItem(Loc.TrF("menu.assign_batch_to", emps.Count));
        menu.SetItemDisabled(0, true);
        menu.AddSeparator();

        int id = 1;
        foreach (var team in _teamMgr.Teams)
        {
            menu.AddItem(Loc.TrF("menu.join_team", team.Name, team.Members.Count), id++);
        }
        menu.AddSeparator();
        menu.AddItem(Loc.Tr("menu.new_team"), id);

        var teams = new List<Team>(_teamMgr.Teams);
        menu.Size = new Vector2I(220, 0);

        menu.IdPressed += (long sel) =>
        {
            int idx = (int)sel - 1;
            if (idx >= 0 && idx < teams.Count)
            {
                var t = teams[idx];
                int moved = 0;
                foreach (var employee in emps)
                    if (_teamMgr.AddToTeam(t, employee)) moved++;
                RefreshRosterWindows();
                ShowToast(Loc.Tr("toast.batch_assign"), Loc.TrF("toast.batch_assign_msg", moved, t.Name), new Color(0.3f, 0.7f, 0.4f));
            }
            else if (idx == teams.Count)
            {
                emps = emps.Where(_empMgr.Employees.Contains).ToList();
                if (emps.Count == 0) { menu.QueueFree(); return; }
                var captain = emps.FirstOrDefault(e => e.CanMentor);
                var newTeam = _teamMgr.CreateTeam(null, emps, captain);
                RefreshRosterWindows();
                ShowToast(Loc.Tr("toast.team_created"), Loc.TrF("toast.team_created_msg", newTeam.Name, emps.Count), new Color(0.3f, 0.7f, 0.5f));
            }
            _selectedEmployees.Clear();
            menu.QueueFree();
        };
        menu.PopupHide += () => menu.QueueFree();
        _uiLayer.AddChild(menu);
        UiContextMenu.Open(menu, _uiLayer, GetViewport().GetMousePosition());
    }

    /// <summary>查看所有员工面板</summary>
    private void ShowAllEmployeesPanel()
    {
        if (IsInstanceValid(_allEmployeesPanel) && _allEmployeesPanel.IsInsideTree() && !_allEmployeesPanel.IsQueuedForDeletion())
        {
            RaiseManagementPanel(_allEmployeesPanel);
            RefreshRosterWindows();
            return;
        }
        var p = MakeWorkspaceWindow(Loc.Tr("panel.all_employees_title"), new(735, 475), new(440, 275));
        _allEmployeesPanel = p;
        p.Name = "AllEmployees";
        var body = new VBoxContainer();
        p.AddChild(body);
        body.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        body.OffsetLeft = UIScale * 16; body.OffsetRight = -UIScale * 16;
        body.OffsetTop = UIScale * 50; body.OffsetBottom = -UIScale * 14;
        body.AddThemeConstantOverride("separation", 8);

        // 右键提示
        var hintLabel = WorkspaceUi.Text(Loc.Tr("panel.all_emp_hint"), 13, WorkspaceUi.Muted);
        hintLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        body.AddChild(hintLabel);
        RegisterLesson(body, "career", "manual.staff");

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", (int)(UIScale * 4));
        void AddHCol(string label, float w, string hint = null)
        {
            var ink = new Color(0.08f, 0.12f, 0.2f);
            var l = hint == null ? MkPLabel(label, 12, ink) : WorkspaceUi.HintText(label, Loc.Tr(hint), 12, ink);
            l.AutowrapMode = TextServer.AutowrapMode.Off;
            l.CustomMinimumSize = new(w, 0);
            l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            header.AddChild(l);
        }
        AddHCol(" "+Loc.Tr("panel.col_employee"), UIScale * 135);
        AddHCol(Loc.Tr("panel.col_level"), UIScale * 50, "manual.staff.purpose");
        AddHCol(Loc.Tr("panel.col_status"), UIScale * 55);
        AddHCol(Loc.Tr("panel.col_team"), UIScale * 85, "manual.teams.purpose");
        AddHCol(Loc.Tr("panel.col_salary"), UIScale * 80);
        AddHCol(Loc.Tr("panel.col_fatigue"), UIScale * 60, "manual.fatigue.purpose");
        AddHCol(Loc.Tr("panel.col_satisfaction"), UIScale * 60, "tut.tooltip.satisfaction");
        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        var table = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var list = new VBoxContainer { Name = "EmployeeRows" };
        var source = new List<Employee>();
        RegisterEmpList(list, source);
        list.AddThemeConstantOverride("separation", (int)(UIScale * 2));
        table.AddChild(header);
        table.AddChild(list);
        scroll.AddChild(table);
        body.AddChild(scroll);

        var actions = new HFlowContainer();
        actions.AddChild(Theme.CreateButton(Loc.Tr("panel.team_manage"), ShowTeamPanel));
        actions.AddChild(Theme.CreateButton(Loc.Tr("interface.team.departures"), ShowDepartureHistory));
        actions.AddChild(Theme.CreateButton(Loc.Tr("talent_hr.title"), OpenTalentHrDesk));
        var batch = Theme.CreateButton("", ShowBatchEmployeeMenu);
        actions.AddChild(batch);
        actions.AddChild(MakeTalentEntryButton());
        body.AddChild(actions);
        void UpdateBatch()
        {
            batch.Visible = _selectedEmployees.Count > 1;
            if (batch.Visible) batch.Text = Loc.TrF("ui.batch_op_fmt", _selectedEmployees.Count);
        }
        SetupEmpSelectAllKeys(p, source, UpdateBatch);
        UpdateBatch();
        TrackRoster(p, () => {
            UpdateBatch();
            return EmployeeRosterSignature();
        }, () => {
            if (!_empMgr.Employees.SequenceEqual(source)) _lastEmpClickIndex = -1;
            source.Clear();
            source.AddRange(_empMgr.Employees);
            ReplaceRosterRows(list, scroll, () => BuildAllEmployeeRows(list, source));
        });
    }

    private void BuildAllEmployeeRows(VBoxContainer list, List<Employee> source)
    {
        if (source.Count == 0)
        {
            list.AddChild(MkPLabel(Loc.Tr("toast.no_employee_dev"), 13, new Color(0.6f, 0.3f, 0.2f)));
        }
        else for (int ei = 0; ei < source.Count; ei++)
        {
            var emp = source[ei];
            int jobLv = emp.GetHighestLevel();
            Color fatigueC = emp.Fatigue > 70 ? new Color(0.9f, 0.3f, 0.2f) : emp.Fatigue > 40 ? new Color(0.9f, 0.6f, 0.2f) : new Color(0.3f, 0.7f, 0.3f);
            Color satC = emp.Satisfaction > 70 ? new Color(0.2f, 0.7f, 0.3f) : emp.Satisfaction > 40 ? new Color(0.9f, 0.6f, 0.2f) : new Color(0.9f, 0.2f, 0.2f);
            string tags = emp.IsCaptain ? "👤" : emp.IsChiefArchitect ? "★" : "";
            string status = emp.TrainingLeaveMonths > 0 ? Loc.TrF("status.training", emp.TrainingLeaveMonths) : Loc.Tr("status.none");

            var (pc, hb) = MakeEmpRowContainer(emp);
            void AddL(string text, float w, int r, int g, int b)
            {
                var l = new Label { Text = text, CustomMinimumSize = new(w, UIScale * 30) };
                l.AutowrapMode = TextServer.AutowrapMode.Word;
                l.AddThemeFontSizeOverride("font_size", 12);
                l.AddThemeColorOverride("font_color", new Color(r / 255f, g / 255f, b / 255f));
                l.MouseFilter = Control.MouseFilterEnum.Ignore;
                hb.AddChild(l);
            }
            AddEmployeeIdentity(hb, emp, tags, UIScale * 135);
            AddL(Loc.TrF("ui.lv", jobLv), UIScale * 50, 30, 50, 35);
            AddL(status, UIScale * 55, emp.TrainingLeaveMonths > 0 ? 200 : 120, emp.TrainingLeaveMonths > 0 ? 100 : 120, emp.TrainingLeaveMonths > 0 ? 40 : 120);
            AddL(emp.TeamLabel, UIScale * 85, 18, 22, 30);
            AddL($"¥{IndustryPayrollCost(emp):N0}", UIScale * 80, 15, 25, 30);
            AddL($"{emp.Fatigue:F0}%", UIScale * 60, (int)(fatigueC.R * 255), (int)(fatigueC.G * 255), (int)(fatigueC.B * 255));
            AddL($"{emp.Satisfaction:F0}%", UIScale * 60, (int)(satC.R * 255), (int)(satC.G * 255), (int)(satC.B * 255));

            AttachEmpClickHandler(pc, emp, ei, source);
            list.AddChild(pc);
        }

        // 汇总行在列表末尾
        int totalEmp = source.Count;
        float totalSalary = source.Sum(IndustryPayrollCost);
        float avgFatigue = totalEmp > 0 ? source.Average(e => e.Fatigue) : 0;
        float avgSat = totalEmp > 0 ? source.Average(e => e.Satisfaction) : 0;
        var sumPc = new PanelContainer();
        sumPc.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        sumPc.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.92f, 0.90f, 0.86f, 0.6f), BorderWidthTop = 1, BorderColor = new Color(0.4f, 0.45f, 0.5f, 0.3f) });
        var sumHb = new HBoxContainer();
        sumHb.AddThemeConstantOverride("separation", (int)(UIScale * 4));
        void AddSumL(string text, float w, int r, int g, int b)
        {
            var l = new Label { Text = text, CustomMinimumSize = new(w, 0) };
            l.AddThemeFontSizeOverride("font_size", 12);
            l.AddThemeColorOverride("font_color", new Color(r / 255f, g / 255f, b / 255f));
            l.MouseFilter = Control.MouseFilterEnum.Ignore;
            sumHb.AddChild(l);
        }
        AddSumL(Loc.TrF("ui.summary_fmt", Loc.TrF("ui.people_count", totalEmp)), UIScale * 135, 20, 20, 25);
        AddSumL("", UIScale * 50, 20, 20, 25);
        AddSumL("", UIScale * 55, 20, 20, 25);
        AddSumL("", UIScale * 85, 20, 20, 25);
        AddSumL(Loc.TrF("ui.monthly", totalSalary), UIScale * 80, 15, 55, 20);
        AddSumL($"{avgFatigue:F0}%", UIScale * 60, 18, 18, 25);
        AddSumL($"{avgSat:F0}%", UIScale * 60, 18, 18, 25);
        sumPc.AddChild(sumHb);
        list.AddChild(sumPc);
    }

    private void ShowEnginePanel()
    {
        var p = MakePanel(Loc.Tr("panel.engine_business"));
        RegisterLesson(p, "engine_business", "money.engine");
        var sc = AddScroll(p);
        var c = new VBoxContainer(); sc.AddChild(c);

        c.AddChild(MkPLabel(Loc.TrF("engine.current_model", _techMgr.EngineModel.Name()), 15, new Color(0.3f, 0.9f, 1.0f)));
        c.AddChild(MkPLabel(Loc.TrF("engine.license_info", _techMgr.EngineLicenseCount, _techMgr.EngineMarketShare, _techMgr.EngineReputation), 13, new Color(0.6f, 0.7f, 0.8f)));

        foreach (EngineBizModel m in Enum.GetValues(typeof(EngineBizModel)))
        {
            var model = (EngineBizModel)m;
            if (model == EngineBizModel.Closed) continue;
            var btn = MkPButton(Loc.TrF("ui.set_mode", model.Name()), 200, 32);
            btn.Pressed += () => { _techMgr.SetEngineModel(model); ShowEnginePanel(); };
            c.AddChild(btn);
        }
        var clsBtn = MkPButton(Loc.Tr("eng.close_exclusive"), 220, 32);
        clsBtn.Pressed += () => { _techMgr.SetEngineModel(EngineBizModel.Closed); ShowEnginePanel(); };
        c.AddChild(clsBtn);
    }

    private void ShowRoomPanel()
    {
        if (HasIndustryCampaign) { ShowIndustryStaffCapacity(); return; }
        var panel = MakeWorkspaceWindow(Loc.Tr("desk.nav_room"), new Vector2(560, 440), new Vector2(320, 270));
        panel.Name = "StudioExpansionWindow";
        RegisterLesson(panel, "office_plots", "manual.office");
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var body = WorkspaceUi.Stack();
        scroll.AddChild(body);
        var tier = _roomMgr.CurrentTier;
        var size = _roomMgr.GridSize;
        var here = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(here, tier.Name(), BusinessText($"可布置 {size.X} × {size.Y} 格　·　员工 {_empMgr.Employees.Count}/{_roomMgr.TotalCapacity} 人", Loc.InlineFormat($"{size.X} × {size.Y} buildable tiles  ·  Staff {_empMgr.Employees.Count}/{_roomMgr.TotalCapacity}")));
        here.AddChild(WorkspaceUi.Text(BusinessText($"每月场地费用 ¥{_roomMgr.TotalMonthlyRent:N0}", Loc.InlineFormat($"Monthly premises cost ¥{_roomMgr.TotalMonthlyRent:N0}"))));
        here.AddChild(WorkspaceUi.Text(BusinessText("在左下角进入建造模式。每摆一套员工工位，就能多签约一人。地块决定可用面积。", "Open Build mode in the lower left. Each Staff Workstation seats one employee. A larger plot gives you more floor space.")));
        if (StudioModules.Count > 0 || StudioPlacementRequested != null)
            here.AddChild(WorkspaceUi.ActionButton(Loc.Tr("indoor_studio.manage"), () => OpenStudioDirectory()));
        var next = WorkspaceUi.Card(body);
        if (AddStarterGarageOffer(next, () => { CloseManagementPanel(panel); ShowRoomPanel(); })) return;
        if (!HouseData.CanUpgrade(tier))
        {
            WorkspaceUi.Heading(next, BusinessText("已拥有最大地块", "Largest plot owned"));
            return;
        }
        AddCampusPresetOffer(next, () => { CloseManagementPanel(panel); ShowRoomPanel(); });
    }

    /// <summary>联机游戏比例（0~1，取决于已发售游戏中含联机组件的比例）</summary>
    public float GetOnlineGameRatio()
    {
        var devMgr = GetNode<GameDevManager>("GameDevManager");
        var active = devMgr.CompletedProjects.Where(p => ServerData.OnSale(p, GameMonth)).ToList();
        if (active.Count == 0) return 0;
        int onlineCount = active.Count(p => p.OnlineServices);
        return Mathf.Clamp((float)onlineCount / active.Count, 0, 1);
    }

    // ═══════════════════════════════════════════════
    //  📄 合同/外包中心面板
    // ═══════════════════════════════════════════════
    private void ShowContractsPanel()
    {
        var window = MakeWorkspaceWindow(Loc.Tr("hud.contracts"), new(750, 510), new(420, 270));
        window.Name = "ContractsBoard";
        window.AddToGroup("TutorialContractWindow");
        var scroll = AddScroll(window);
        scroll.Name = "ContractOffersScroll";
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var page = WorkspaceUi.Stack(12);
        scroll.AddChild(page);
        AddWindowGuide(page, "contracts");
        var content = WorkspaceUi.Stack(12);
        page.AddChild(content);
        bool showRoutineOffers = false;
        IEnumerable<Team> PrepaidTeams() => _teamMgr.Teams.Where(team =>
            team.Task == TeamTask.Outsource && team.CurrentContract is { DeliveryTask: null });
        int Signature()
        {
            var hash = new HashCode();
            hash.Add(GameMonth);
            hash.Add(WaitingForFirstDelivery);
            hash.Add(TeachingFirstContract);
            hash.Add(IndustryGroupActive);
            hash.Add(GaragePublisherTrust);
            foreach (var task in OutsourceTaskPool)
            {
                hash.Add(task);
                hash.Add(task.Accepted);
                hash.Add(task.MonthsSpent);
                if (!task.Accepted) hash.Add(EligibleForContract(task));
            }
            foreach (var team in PrepaidTeams())
            {
                hash.Add(team);
                hash.Add(team.Name);
                hash.Add(team.CurrentContract);
                hash.Add(team.OutsourceMonthsRemaining);
            }
            return hash.ToHashCode();
        }
        int lastSignature = 0;
        void Render()
        {
            if (!IsInstanceValid(window) || window.IsQueuedForDeletion()) return;
            WorkspaceUi.Clear(content);
            EnsureGarageScrollingOffer();
            TrimOutsourceOffers();
            AddGaragePublisherSummary(content);
            if (IndustryGroupActive || HasIndustryCampaign && CommissionMarketOpen)
            {
                var actions = WorkspaceUi.Actions();
                content.AddChild(actions);
                if (IndustryGroupActive) GovernanceButton(actions, GT(showRoutineOffers ? "contracts.fold" : "contracts.expand"), () => { showRoutineOffers = !showRoutineOffers; Render(); });
                if (EraShowsApp("outgoing")) GovernanceButton(actions, GT("commission"), OpenIndustryCommissioning);
            }
            if (!WaitingForFirstDelivery && (!IndustryGroupActive || showRoutineOffers)) RenderOffers();
            lastSignature = Signature();
            var active = PrepaidTeams().ToArray();
            var accepted = OutsourceTaskPool.Where(t => t.Accepted).ToArray();
            if (active.Length + accepted.Length == 0) return;
            WorkspaceUi.Heading(content, Loc.Tr("dev.outsource_in_progress"));
            foreach (var task in accepted)
            {
                var entry = WorkspaceUi.Card(content, rail: DeskTeal);
                entry.AddChild(WorkspaceUi.Text(ContractOfferTitle(task), 16));
                AddDeliveryTerms(entry, task);
            }
            foreach (var team in active)
            {
                var entry = WorkspaceUi.Card(content, rail: DeskTeal);
                entry.AddChild(WorkspaceUi.Text(team.CurrentContract.Value.Name, 16));
                entry.AddChild(WorkspaceUi.Text(Loc.TrF("workui.contract.remaining", team.Name, team.OutsourceMonthsRemaining), 13, WorkspaceUi.Muted));
            }
        }
        void RenderOffers()
        {
            if (TeachingFirstContract) EnsureTutorialContractOffer();
            var recommended = TeachingFirstContract ? FirstTutorialOffer() : null;
            WorkspaceUi.Heading(content, Loc.Tr("workui.contract.offers"), Loc.TrF("workui.contract.rotation", OpenOfferLimit));
            if (!OutsourceTaskPool.Any(t => !t.Accepted))
                WorkspaceUi.Card(content).AddChild(WorkspaceUi.Text(Loc.Tr("dev.no_contracts"), 13, WorkspaceUi.Muted));
            var offers = Enumerable.Reverse(OutsourceTaskPool).Where(t => !t.Accepted)
                .OrderByDescending(t => t == recommended).ThenByDescending(t => t.GarageScrolling).ThenByDescending(EligibleForContract);
            foreach (var task in offers)
            {
                var entry = WorkspaceUi.Card(content);
                if (task == recommended) entry.GetParent().Name = "TutorialContractCard";
                entry.AddChild(WorkspaceUi.Text(ContractOfferTitle(task), 16));
                AddDeliveryTerms(entry, task);
                entry.AddChild(WorkspaceUi.Text(Loc.TrF("workui.contract.reward", task.Reward), 15, DeskTeal));
                if (IsEmergencyContract(task)) entry.AddChild(WorkspaceUi.Text(EmergencyContractTerms(_lastEmergencyOfferMonth, task.Duration)));
                AddGarageContractTerms(entry, task);
                AddPhysicsBriefTerms(entry, task);
                var actions = WorkspaceUi.Actions();
                var take = WorkspaceUi.ActionButton(Loc.Tr("dev.take_contract"), () => ShowContractTeamPicker(task, Render), primary: true);
                take.Disabled = TeachingFirstContract && !EligibleForContract(task);
                if (take.Disabled) take.TooltipText = Loc.TrF("development.contract.need_team", task.RequiredSkill.Name(), task.RequiredLevel);
                if (task == recommended) take.Name = "TutorialTakeContract";
                actions.AddChild(take);
                if (!task.GarageScrolling)
                    actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("popup.reject"), () => { if (RejectOutsourceOffer(task)) Render(); }));
                entry.AddChild(actions);
            }
        }
        Render();
        var timer = new Timer { Name = "ContractBoardRefresh", WaitTime = .5, Autostart = true };
        window.AddChild(timer);
        timer.Timeout += () => {
            if (window.IsVisibleInTree() && !WorkspaceUi.HasPendingButtonPress(content) && lastSignature != Signature()) Render();
        };
    }

    internal void ShowContractTeamPicker(OutsourceTask task, Action refresh)
    {
        if (task.Accepted || !OutsourceTaskPool.Contains(task)) return;
        if (!_teamMgr.Teams.Any(team => team.Task == TeamTask.None && team.Members.Count > 0))
        {
            ShowToast(Loc.Tr("dev.no_idle_team"), Loc.Tr("dev.no_idle_team_msg"), DeskGold);
            return;
        }
        var picker = MakeWorkspaceWindow(Loc.Tr("dev.assign_team"), new(640, 470), new(350, 230));
        picker.AddToGroup("TutorialContractWindow");
        RegisterLesson(picker, "contract_team", "money.contracts");
        var scroll = AddScroll(picker);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var content = WorkspaceUi.Stack();
        scroll.AddChild(content);
        WorkspaceUi.Heading(content, ContractOfferTitle(task), Loc.TrF("workui.contract.reward", task.Reward));
        AddDeliveryTerms(content, task);
        if (IsEmergencyContract(task)) content.AddChild(WorkspaceUi.Text(EmergencyContractTerms(_lastEmergencyOfferMonth, task.Duration)));
        if (task.GarageScrolling) AddGarageContractTerms(content, task);
        AddPhysicsBriefTerms(content, task);
        content.AddChild(WorkspaceUi.Text(Loc.TrF("development.contract.need_team", task.RequiredSkill.Name(), task.RequiredLevel), 13, WorkspaceUi.Muted));
        var choices = WorkspaceUi.Card(content);
        Team selected = null;
        bool IsEligible(Team team) => _teamMgr.CanTakeContract(team, task.RequiredSkill, task.RequiredLevel);
        var group = new ButtonGroup();
        var accept = WorkspaceUi.ActionButton(Loc.Tr("dev.take_contract"), () =>
        {
            if (!task.Accepted && OutsourceTaskPool.Contains(task))
            {
                if (!IsEligible(selected))
                {
                    ShowToast(Loc.Tr("devmenu.no_team"), Loc.TrF("development.contract.need_team", task.RequiredSkill.Name(), task.RequiredLevel), DeskGold);
                    return;
                }
                var offer = PreviewOutsourceDelivery(selected, task);
                if (!SignOutsourceDelivery(selected, task, offer)) return;
                ShowToast(Loc.Tr("interface.contract.accepted"), Loc.TrF("workui.contract.deposit", ContractOfferTitle(task), selected.CurrentContract.Value.DepositPaid ?? 0), DeskMint);
                RebuildHUDTabs();
            }
            CloseManagementPanel(picker);
            refresh();
        }, primary: true);
        var teamButtons = new Dictionary<Team, CheckBox>();
        void RefreshTeams(bool preselectDefault = false)
        {
            var teams = _teamMgr.Teams.Where(team => team.Members.Count > 0).ToHashSet();
            foreach (var missing in teamButtons.Keys.Where(team => !teams.Contains(team)).ToArray())
            {
                teamButtons[missing].QueueFree();
                choices.RemoveChild(teamButtons[missing]);
                teamButtons.Remove(missing);
            }
            if (selected != null && !IsEligible(selected))
            {
                if (teamButtons.TryGetValue(selected, out var previous)) previous.SetPressedNoSignal(false);
                selected = null;
            }
            var automation = Automation;
            int index = 0;
            foreach (var team in _teamMgr.OrderByDefaultTeams(DefaultTeamWorkKind.Outsource, automation,
                _teamMgr.Teams.Where(teams.Contains), IsEligible))
            {
                if (!teamButtons.TryGetValue(team, out var check))
                {
                    check = new CheckBox { ButtonGroup = group, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                        CustomMinimumSize = new(0, 32) };
                    Theme.StyleToggle(check, DeskInk);
                    check.Toggled += enabled =>
                    {
                        if (!enabled) return;
                        selected = team;
                        accept.Disabled = !IsEligible(team);
                    };
                    choices.AddChild(check);
                    teamButtons.Add(team, check);
                }
                int level = team.GetTotalSkillLevel(task.RequiredSkill);
                check.Text = $"{team.Name} · {task.RequiredSkill.Name()} {Loc.Tr("encyclopedia.level")} {level} · {DeliverySchedule(team, task)}";
                check.TooltipText = check.Text;
                check.Disabled = !IsEligible(team);
                if (check.GetIndex() != index) choices.MoveChild(check, index);
                index++;
            }
            if (selected == null && TeachingFirstContract)
            {
                var eligible = teamButtons.Values.Where(check => !check.Disabled).Take(2).ToArray();
                if (eligible.Length == 1) eligible[0].ButtonPressed = true;
            }
            else if (selected == null && preselectDefault)
            {
                var preferred = _teamMgr.PickDefaultTeam(DefaultTeamWorkKind.Outsource, automation, IsEligible);
                if (preferred != null && teamButtons.TryGetValue(preferred, out var preferredButton))
                    preferredButton.ButtonPressed = true;
            }
            accept.Disabled = selected == null;
        }
        RefreshTeams(preselectDefault: true);
        var timer = new Timer { WaitTime = .5, Autostart = true };
        picker.AddChild(timer);
        timer.Timeout += () =>
        {
            if (picker.IsVisibleInTree() && !WorkspaceUi.HasPendingButtonPress(content)) RefreshTeams();
        };
        var actions = WorkspaceUi.Actions();
        actions.AddChild(accept);
        actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("ui.cancel"), () => CloseManagementPanel(picker)));
        content.AddChild(actions);
    }

    // ═══════════════════════════════════════════════
    //  👤 员工管理面板
    // ═══════════════════════════════════════════════
    private void ShowEmployeePanel()
    {
        var p = MakePanel("👤 " + Loc.Tr("hud.employees"));
        RegisterLesson(p, "employee_actions", "manual.staff");

        float y0 = UIScale * 30;
        var header = new HBoxContainer { Position = new(UIScale * 20, y0) };
        header.AddThemeConstantOverride("separation", (int)(UIScale * 4));
        void AddHCol(string label, float w, string hint = null)
        {
            var ink = new Color(0.08f, 0.12f, 0.2f);
            var l = hint == null ? MkPLabel(label, 12, ink) : WorkspaceUi.HintText(label, Loc.Tr(hint), 12, ink);
            l.AutowrapMode = TextServer.AutowrapMode.Off;
            l.CustomMinimumSize = new(w, 0);
            header.AddChild(l);
        }
        AddHCol(" " + Loc.Tr("panel.col_employee"), UIScale * 180);
        AddHCol(Loc.Tr("panel.col_level"), UIScale * 50, "manual.staff.purpose");
        AddHCol(Loc.Tr("panel.col_team"), UIScale * 100, "manual.teams.purpose");
        AddHCol(Loc.Tr("panel.col_satisfaction"), UIScale * 80, "tut.tooltip.satisfaction");
        p.AddChild(header);

        var scroll = new ScrollContainer { Position = new(UIScale * 20, y0 + UIScale * 20), Size = new(p.Size.X - UIScale * 40, p.Size.Y - y0 - UIScale * 90) };
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", (int)(UIScale * 2));
        scroll.AddChild(list);
        p.AddChild(scroll);

        SetupEmpSelectAllKeys(p, _empMgr.Employees);

        var sorted = new List<Employee>();
        RegisterEmpList(list, sorted);
        void BuildRow(VBoxContainer lst, Employee e, int ei, List<Employee> src)
        {
            int jobLv = e.GetHighestLevel();
            string tags = e.IsCaptain ? "👤" : e.IsChiefArchitect ? "★" : "";
            Color satColor = e.Satisfaction > 70 ? new Color(0.3f, 0.9f, 0.3f) : e.Satisfaction > 40 ? new Color(0.9f, 0.8f, 0.3f) : new Color(0.9f, 0.3f, 0.3f);
            var (pc, hb) = MakeEmpRowContainer(e);
            void AddL(string text, float w, int r, int g, int b) { var l = new Label { Text = text, CustomMinimumSize = new(w, UIScale * 30) }; l.AutowrapMode = TextServer.AutowrapMode.Word; l.AddThemeFontSizeOverride("font_size", 12); l.AddThemeColorOverride("font_color", new Color(r / 255f, g / 255f, b / 255f)); l.MouseFilter = Control.MouseFilterEnum.Ignore; hb.AddChild(l); }
            AddEmployeeIdentity(hb, e, tags, UIScale * 180);
            AddL(Loc.TrF("ui.lv", jobLv), UIScale * 50, 30, 50, 35);
            AddL(e.TeamLabel, UIScale * 100, 18, 22, 30);
            AddL($"{e.Satisfaction:F0}%", UIScale * 80, (int)(satColor.R * 255), (int)(satColor.G * 255), (int)(satColor.B * 255));
            AttachEmpClickHandler(pc, e, ei, src);
            lst.AddChild(pc);
        }

        float botY = p.Size.Y - UIScale * 55;
        var backBtn = new Button { Text = Loc.Tr("panel.btn_back"), Flat = true };
        backBtn.Position = new(UIScale * 20, botY);
        backBtn.AddThemeFontSizeOverride("font_size", 12);
        backBtn.AddThemeColorOverride("font_color", new Color(0f, 0f, 0f));
        backBtn.AddThemeColorOverride("font_hover_color", new Color(0.45f, 0.45f, 0.45f));
        backBtn.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color(0.60f, 0.60f, 0.60f, 0.5f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
        backBtn.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = new Color(0.18f, 0.18f, 0.18f, 0.75f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
        backBtn.Pressed += () => PopTopPanel();
        p.AddChild(backBtn);

        if (_selectedEmployees.Count > 1)
        {
            var batchBtn = MkPButton(Loc.TrF("ui.batch_op_fmt", _selectedEmployees.Count), 150, 32);
            batchBtn.Position = new(UIScale * 155, botY);
            batchBtn.Pressed += () => ShowBatchEmployeeMenu();
            p.AddChild(batchBtn);
        }
        var recruitBtn = MakeTalentEntryButton();
        recruitBtn.Position = new(UIScale * (_selectedEmployees.Count > 1 ? 315 : 155), botY);
        p.AddChild(recruitBtn);

        TrackRoster(p, EmployeeRosterSignature, () => {
            var current = _empMgr.Employees.OrderByDescending(e => e.GetHighestLevel()).ToArray();
            if (!current.SequenceEqual(sorted)) _lastEmpClickIndex = -1;
            sorted.Clear();
            sorted.AddRange(current);
            ReplaceRosterRows(list, scroll, () => {
                for (int i = 0; i < sorted.Count; i++) BuildRow(list, sorted[i], i, sorted);
                int totalEmp = _empMgr.Employees.Count;
                float avgSat = totalEmp > 0 ? _empMgr.Employees.Average(e => e.Satisfaction) : 0;
                var sumPc = new PanelContainer();
                sumPc.SizeFlagsHorizontal = Control.SizeFlags.Fill;
                sumPc.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.92f, 0.90f, 0.86f, 0.6f), BorderWidthTop = 1, BorderColor = new Color(0.4f, 0.45f, 0.5f, 0.3f) });
                var sumHb = new HBoxContainer();
                sumHb.AddThemeConstantOverride("separation", (int)(UIScale * 4));
                void AddSumL(string text, float w, int r, int g, int b)
                {
                    var l = new Label { Text = text, CustomMinimumSize = new(w, 0) };
                    l.AddThemeFontSizeOverride("font_size", 12);
                    l.AddThemeColorOverride("font_color", new Color(r / 255f, g / 255f, b / 255f));
                    l.MouseFilter = Control.MouseFilterEnum.Ignore;
                    sumHb.AddChild(l);
                }
                AddSumL(Loc.TrF("ui.summary_fmt", Loc.TrF("ui.people_count", totalEmp)), UIScale * 180, 20, 20, 25);
                AddSumL("", UIScale * 50, 20, 20, 25);
                AddSumL("", UIScale * 100, 20, 20, 25);
                AddSumL($"{avgSat:F0}%", UIScale * 80, 18, 18, 25);
                sumPc.AddChild(sumHb);
                list.AddChild(sumPc);
            });
        });
    }

    private void ShowServerPanel() => _serverMgr.ShowPanel();

    private void ShowFinancePanel() => OpenFinancePanel(null);

    internal void OpenFinancePanel(string cashbookTopic, string exactDetail = null)
    {
        var p = MakeWorkspaceWindow(DeskText("finance"), new(880, 570), new(500, 330));
        var sc = AddScroll(p);
        sc.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var c = WorkspaceUi.Stack(12);
        sc.AddChild(c);

        AddWindowGuide(c, "ledger");
        var climateBills = WorkspaceUi.Stack(3);
        int renderedClimateClose = int.MinValue;
        // 快捷操作按钮行
        var opsRow = WorkspaceUi.Actions();
        opsRow.AddThemeConstantOverride("h_separation", (int)(UIScale * 6));
        c.AddChild(opsRow);
        if (HasIndustryCampaign)
        {
            AddEconomyFinanceEntry(sc, opsRow);
            U08Finance(c);
            opsRow.AddChild(WorkspaceUi.ActionButton(H("title"), () => OpenClimateDesk()));
        }
        var pubBtn = MkPButton(Loc.Tr("fin.pub_center"), 100, 30);
        pubBtn.AddThemeFontSizeOverride("font_size", 12);
        pubBtn.Pressed += () => { _openPopup?.Close(); _openPopup = new DevMenu(this); _openPopup.RenderPublishingCenter(); };
        opsRow.AddChild(pubBtn);
        var finBtn = MkPButton(StoreFinanceText.Operations, 80, 30);
        finBtn.AddThemeFontSizeOverride("font_size", 12);
        finBtn.Pressed += () => { _openPopup?.Close(); _openPopup = new DevMenu(this); _openPopup.RenderFinanceOps(); };
        opsRow.AddChild(finBtn);
        var predBtn = MkPButton(Loc.Tr("fin.market_pred"), 80, 30);
        predBtn.AddThemeFontSizeOverride("font_size", 12);
        predBtn.Pressed += () => { _openPopup?.Close(); _openPopup = new DevMenu(this); _openPopup.RenderMarketPrediction(); };
        opsRow.AddChild(predBtn);
        foreach (var button in new[] { pubBtn, finBtn, predBtn }) WorkspaceUi.ButtonStyle(button);
        var ledger = new PanelContainer();
        ledger.AddThemeStyleboxOverride("panel", BusinessSurface(DeskInk, 16, 12));
        c.AddChild(ledger);
        var metrics = WorkspaceUi.Stack(5); ledger.AddChild(metrics);
        var cash = WorkspaceUi.Text("", 26, DeskGold); cash.Name = "FinanceCash"; metrics.AddChild(cash);
        var flow = WorkspaceUi.Text("", 15, DeskPaper); flow.Name = "FinancePeriodFlow"; metrics.AddChild(flow);
        var refreshCashbook = AddCashbook(c, cashbookTopic, exactDetail);
        if (cashbookTopic != null) c.MoveChild(c.GetNode("Cashbook"), 0);

        var refreshSolvency = AddSolvencyCard(c);
        var details = WorkspaceUi.Card(c);
        var total = WorkspaceUi.Text("", 14); details.AddChild(total);
        var engine = WorkspaceUi.Text("", 14); details.AddChild(engine);
        var costs = WorkspaceUi.Text("", 14); details.AddChild(costs);
        var capital = WorkspaceUi.Text("", 15); details.AddChild(capital);
        if (HasIndustryCampaign) c.AddChild(climateBills);
        var refreshAnnual = AddIndustryAnnualReport(c);
        var audience = WorkspaceUi.Card(c);
        var fans = BusinessLabel(audience, "", "");
        System.Action refreshFanMeeting = null;
        var refreshTrustRecovery = AddTrustRecoveryAction(audience);
        refreshFanMeeting = AddFanMeetingChoices(audience, Refresh);
        void Refresh()
        {
            refreshSolvency();
            refreshCashbook();
            refreshAnnual();
            if (HasIndustryCampaign && HeatBook.Last.Service != renderedClimateClose) {
                renderedClimateClose = HeatBook.Last.Service;
                WorkspaceUi.Clear(climateBills);
                AddClimateFinancials(climateBills);
            }
            cash.Text = Loc.TrF("fin.cash_fmt", _res.Money);
            flow.Text = HasIndustryCampaign ? OfficeFinanceFlow() : Loc.TrF(_res.MonthlyLedgerClosed ? "fin.closed_flow" : "fin.monthly_fmt", _res.MonthlyIncome, _res.MonthlyExpense);
            capital.Text = HasIndustryCampaign ? CapitalReportText().TrimStart('\n') : "";
            capital.Visible = capital.Text.Length > 0;
            total.Text = Loc.TrF("fin.total_rev_fmt", _res.TotalRevenue);
            engine.Text = Loc.TrF("fin.engine_inc_fmt", _res.EngineIncome);
            costs.Text = Loc.TrF(_res.MonthlyLedgerClosed ? "fin.closed_payroll" : "fin.expense_fmt", _res.SalaryExpense, _roomMgr.TotalMonthlyRent);
            fans.Text = Loc.TrF("fin.fan_fmt", _fanMgr.CasualFans, _fanMgr.DiehardFans, _fanMgr.GetGuaranteedSales());
            refreshFanMeeting();
            refreshTrustRecovery();
        }
        Refresh();
        var timer = new Timer { WaitTime = .5, Autostart = true };
        timer.Timeout += Refresh;
        p.AddChild(timer);

        WorkspaceUi.Heading(c, Loc.Tr("fin.rivals_title"));
        foreach (var s in _competitor.Studios.Take(10))
            WorkspaceUi.Card(c).AddChild(WorkspaceUi.Text(Loc.TrF("ui.rival_detail", s.Name, s.Reputation, s.Releases.Count, s.HasPlayerEngine ? Loc.Tr("ui.rival_has_engine") : ""), 14));

        WorkspaceUi.Heading(c, Loc.Tr("ui.completed_projects"));
        if (_devMgr.CompletedProjects.Count == 0) BusinessLabel(c, "首款游戏发行后，销量和收入会记在这里。", "Release a game to see its sales and revenue here.");
        var catalogue = new ReleaseCatalogue();
        var salesRows = WorkspaceUi.Stack();
        c.AddChild(salesRows);
        void RenderSales()
        {
            WorkspaceUi.Clear(salesRows);
            catalogue.AddTo(salesRows, _devMgr.CompletedProjects.AsEnumerable().Reverse(), project =>
            {
                var card = WorkspaceUi.Card(salesRows);
                card.AddChild(ReleaseCatalogue.Title(project, 14));
                card.AddChild(WorkspaceUi.Text(Loc.TrF("development.post.sales_summary", project.FinalScore, project.Sales, project.Revenue), 13));
            }, RenderSales);
        }
        RenderSales();
    }

    private enum CompanySortBy { Name, MarketCap, Cash, Fans, GameCount, IPCount, ListedPct }
    private CompanySortBy _companySort = CompanySortBy.Name;
    private bool _companySortAsc = true;

    /// <summary>计算大盘指数（所有上市公司市值加权，基期1000）</summary>
    private float CalcMarketIndex()
    {
        float totalMC = 0;
        int count = 0;
        var devMgr = GetNode<GameDevManager>("GameDevManager");
        if (devMgr.IsListed) { totalMC += devMgr.SharePrice * devMgr.SharesOutstanding; count++; }
        foreach (var s in _competitor.Studios)
        {
            if (s.IsListed && s.IsOperating) { totalMC += s.MarketCap; count++; }
        }
        return count > 0 ? totalMC / count / 100f * 1000f : 1000f;
    }

    private void ShowCompanyPanel()
    {
        bool firstBuild = _companyPanel == null || !GodotObject.IsInstanceValid(_companyPanel) || !_companyPanel.IsInsideTree() || _companyPanel.IsQueuedForDeletion();

        if (firstBuild)
        {
            _selectedCompanies.Clear();
            _lastClickIndex = -1;

            var devMgr = GetNode<GameDevManager>("GameDevManager");
            var p = MakeWorkspaceWindow(Loc.Tr("ui.company_list"), new(825, 510), new(480, 285));
            _companyPanel = p;

            var body = WorkspaceUi.Stack();
            p.AddChild(body);
            body.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            body.OffsetLeft = UIScale * 15; body.OffsetRight = -UIScale * 15;
            body.OffsetTop = UIScale * (ManagementHeaderHeight + 10); body.OffsetBottom = -UIScale * 13;
            AddWindowGuide(body, "companies");
            var market = WorkspaceUi.Card(body, WorkspaceUi.Soft);
            float indexVal = CalcMarketIndex();
            var indexLabel = WorkspaceUi.Text(StoreCompanyText.Index(indexVal), 19);
            var phaseLabel = WorkspaceUi.Text(_competitor.MarketPhase, 13, DeskSlate);
            market.AddChild(indexLabel);
            market.AddChild(phaseLabel);
            void RefreshMarket()
            {
                if (p != _companyPanel || p.IsQueuedForDeletion() || !p.IsInsideTree()) return;
                indexLabel.Text = StoreCompanyText.Index(CalcMarketIndex());
                phaseLabel.Text = _competitor.MarketPhase;
                ShowCompanyPanel();
            }
            _competitor.CompanyMarketChanged += RefreshMarket;
            p.TreeExiting += () => _competitor.CompanyMarketChanged -= RefreshMarket;
            if (devMgr.IsListed)
                market.AddChild(WorkspaceUi.Text(Loc.TrF("ui.star_listed", devMgr.SharePrice, devMgr.SharePrice * devMgr.SharesOutstanding / 1e6f), 13, DeskTeal));
            var toolbar = WorkspaceUi.Actions();
            var holdings = new CheckButton { Name = "CompanyHoldingsFilter", Text = StoreCompanyText.Current.Holdings, ButtonPressed = _companyHoldingsOnly };
            Theme.ApplyButtonTextColor(holdings, DeskInk);
            holdings.Toggled += enabled =>
            {
                _companyHoldingsOnly = enabled;
                _selectedCompanies.Clear();
                _lastClickIndex = -1;
                _companyListNeedRebuild = true;
                ShowCompanyPanel();
                _companyScroll.ScrollVertical = 0;
            };
            toolbar.AddChild(holdings);
            toolbar.AddChild(WorkspaceUi.ActionButton(StoreCompanyText.Current.Listing, ShowIssuerDesk));
            if (HasCorporateDlc)
                toolbar.AddChild(WorkspaceUi.ActionButton(BusinessText("游戏销量榜", "Game sales chart"), () => CallCorporateDlc("open_market")));
            market.AddChild(toolbar);
            AddBrandFilters(market);

            // 排序表头
            var header = new HBoxContainer();
            header.AddThemeConstantOverride("separation", (int)(UIScale * 4));
            var refreshSortIndicators = new List<Action>();
            void AddCol(string label, CompanySortBy sort, float width)
            {
                var cell = new Label { CustomMinimumSize = new(width, 0), MouseFilter = Control.MouseFilterEnum.Stop,
                    MouseDefaultCursorShape = Control.CursorShape.PointingHand, TooltipText = label,
                    HorizontalAlignment = sort == CompanySortBy.Name ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart };
                void RefreshSort()
                {
                    cell.Text = label + (_companySort != sort ? "" : _companySortAsc ? " ↑" : " ↓");
                    Theme.ApplyLabel(cell, 12, _companySort == sort ? DeskTeal : DeskSlate);
                }
                refreshSortIndicators.Add(RefreshSort);
                RefreshSort();
                cell.GuiInput += input =>
                {
                    if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
                    if (_companySort == sort) _companySortAsc = !_companySortAsc;
                    else { _companySort = sort; _companySortAsc = sort == CompanySortBy.Name; }
                    _selectedCompanies.Clear();
                    _lastClickIndex = -1;
                    _hoveredCompany = null;
                    _companyListNeedRebuild = true;
                    foreach (var refresh in refreshSortIndicators) refresh();
                    ShowCompanyPanel();
                };
                header.AddChild(cell);
            }
            AddCol($" {Loc.Tr("ui.company_name")}", CompanySortBy.Name, UIScale * 155);
            AddCol(Loc.Tr("ui.market_cap"), CompanySortBy.MarketCap, UIScale * 92);
            AddCol(Loc.Tr("ui.cash"), CompanySortBy.Cash, UIScale * 98);
            AddCol(Loc.Tr("ui.fans"), CompanySortBy.Fans, UIScale * 82);
            AddCol(StoreCompanyText.Games, CompanySortBy.GameCount, UIScale * 58);
            AddCol(Loc.CurrentLangCode == "fr" ? "PI" : Loc.Tr("ui.ip"), CompanySortBy.IPCount, UIScale * 52);
            AddCol(StoreCompanyText.Current.FloatPercent, CompanySortBy.ListedPct, UIScale * 105);
            var strip = new PanelContainer();
            strip.AddThemeStyleboxOverride("panel", BusinessSurface(WorkspaceUi.Soft, 10, 8));
            strip.AddChild(header);
            _companyScroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            var table = WorkspaceUi.Stack(4);
            table.AddChild(strip);
            _companyList = WorkspaceUi.Stack(3);
            table.AddChild(_companyList);
            _companyScroll.AddChild(table);
            body.AddChild(_companyScroll);
            _companyListNeedRebuild = true;

            // 注册公司面板的 Ctrl+A 全选
            _activePanelSelectAllAction = () =>
            {
                _selectedCompanies.Clear();
                var all = BuildCompanyList(GetNode<GameDevManager>("GameDevManager"));
                foreach (var c in all) _selectedCompanies.Add(c.name);
                ApplyAllRowHighlights();
                _lastClickIndex = -1;
            };
        }

        // ── 重建/刷新行 ──
        var devMgr2 = GetNode<GameDevManager>("GameDevManager");
        var allCompanies = BuildCompanyList(devMgr2);

        if (IsInstanceValid(_companySummaryRow) && _companySummaryRow.GetParent() == _companyList)
        {
            _companyList.RemoveChild(_companySummaryRow);
            _companySummaryRow.QueueFree();
            _companySummaryRow = null;
        }
        // 需要重建（排序变化/IPO等）→ 清空重来
        // Row input handlers capture the issuer. Rebind them when a live sort changes order.
        if (_companyListNeedRebuild || _companyList.GetChildCount() != allCompanies.Count ||
            allCompanies.Where((company, i) => _companyList.GetChild(i).GetMeta("company_key").AsString() != company.name).Any())
        {
            WorkspaceUi.Clear(_companyList);
            _companyList.Visible = false;
            int idx = 0;
            foreach (var (name, mktcap, cash, fans, games, ips, listedPct, isPlayer, studioRef) in allCompanies)
            {
                var row = MakeCompanyRow(name, mktcap, cash, fans, games, ips, listedPct, isPlayer, studioRef, devMgr2, idx);
                _companyList.AddChild(row);
                idx++;
            }
            _companyList.Visible = true;
            _companyListNeedRebuild = false;
        }
        else
        {
            // 增量刷新：只更新数据，不重置滚动位置
            var children = _companyList.GetChildren();
            int idx = 0;
            foreach (var (name, mktcap, cash, fans, games, ips, listedPct, isPlayer, studioRef) in allCompanies)
            {
                if (idx < children.Count && children[idx] is PanelContainer rowPc)
                    UpdateCompanyRow(rowPc, name, mktcap, cash, fans, games, ips, listedPct, isPlayer, studioRef, devMgr2, idx);
                else
                {
                    // 数量变化时追加
                    var newRow = MakeCompanyRow(name, mktcap, cash, fans, games, ips, listedPct, isPlayer, studioRef, devMgr2, idx);
                    _companyList.AddChild(newRow);
                }
                idx++;
            }
            // 移除多余行
            for (int i = children.Count - 1; i >= idx; i--)
                children[i].QueueFree();
        }

        // ── 列表末尾加汇总行 ──
        AddCompanySummaryRow(allCompanies);
    }

    /// <summary>在公司列表末尾添加/更新汇总统计行</summary>
    private void AddCompanySummaryRow(List<(string name, float mktcap, float cash, int fans, int games, int ips, float listedPct, bool isPlayer, AIStudio studio)> allCompanies)
    {
        if (_companyList == null) return;

        float totalMktCap = allCompanies.Sum(c => c.mktcap);
        long totalCash = (long)allCompanies.Sum(c => c.cash);
        int totalFans = allCompanies.Sum(c => c.fans);
        int totalGames = allCompanies.Sum(c => c.games);
        int totalIPs = allCompanies.Sum(c => c.ips);
        int totalListed = allCompanies.Count(c => c.isPlayer ? _devMgr.IsListed : c.studio.IsListed);

        var pc = new PanelContainer();
        pc.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        pc.AddThemeStyleboxOverride("panel", BusinessSurface(WorkspaceUi.Soft, 10, 8));

        var hb = new HBoxContainer();
        hb.AddThemeConstantOverride("separation", (int)(UIScale * 4));
        pc.AddChild(hb);

        void AddSL(string text, float w, int r, int g, int b, bool firstColumn = false)
        {
            var l = new Label { Text = text, CustomMinimumSize = new(w, 0),
                HorizontalAlignment = firstColumn ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
            l.AddThemeFontSizeOverride("font_size", 12);
            l.AddThemeColorOverride("font_color", new Color(r / 255f, g / 255f, b / 255f));
            l.MouseFilter = Control.MouseFilterEnum.Ignore;
            hb.AddChild(l);
        }

        AddSL(_companyHoldingsOnly && allCompanies.Count == 0 ? StoreCompanyText.Current.Empty : Loc.TrF("comp.summary_fmt", allCompanies.Count), UIScale * 155, 20, 20, 25, firstColumn: true);
        AddSL(totalMktCap > 0 ? StoreCompanyText.Millions(totalMktCap) : "-", UIScale * 92, 20, 20, 25);
        AddSL(totalCash >= 1_000_000 ? StoreCompanyText.Millions(totalCash) : FormatMoney(totalCash), UIScale * 98, 20, 20, 25);
        AddSL($"{totalFans:N0}", UIScale * 82, 20, 20, 25);
        AddSL($"{totalGames}", UIScale * 58, 20, 20, 25);
        AddSL($"{totalIPs}", UIScale * 52, 20, 20, 25);
        AddSL(Loc.TrF("comp.listed_count", totalListed), UIScale * 105, 15, 55, 20);

        _companyList.AddChild(pc);
        _companySummaryRow = pc;
    }

    private List<(string name, float mktcap, float cash, int fans, int games, int ips, float listedPct, bool isPlayer, AIStudio studio)> BuildCompanyList(GameDevManager devMgr)
    {
        var list = new List<(string name, float mktcap, float cash, int fans, int games, int ips, float listedPct, bool isPlayer, AIStudio studio)>();
        // 玩家公司
        float pMkt = devMgr.IsListed ? devMgr.SharePrice * devMgr.SharesOutstanding : 0;
        int pGames = devMgr.CompletedProjects.Count;
        int pIPs = devMgr.CompletedProjects.Where(p => !string.IsNullOrEmpty(p.IPName)).Select(p => p.IPName).Distinct().Count();
        var fanMgr = GetNodeOrNull("FanManager");
        int pFans = fanMgr != null ? GetNode<FanManager>("FanManager").TotalFans : 0;
        if (!_companyHoldingsOnly || (devMgr.IsListed ? IssuerFounderShares > 0 : Founder.HasCreated))
            list.Add((devMgr.IsListed ? Loc.Tr("ui.your_company") : Loc.Tr("ui.your_company_unlisted"), pMkt, _res.Money, pFans, pGames, pIPs, devMgr.IsListed && IssuerShares > 0 ? (float)IssuerPublicShares / IssuerShares : 0, true, null));
        // AI公司
        foreach (var s in _competitor.Studios)
        {
            if ((_companyHoldingsOnly || s.IsAcquired) && !_competitor.HasPlayerRights(s)) continue;
            float listedPct = s.IsListed && s.SharesOutstanding > 0 ? (float)(s.SharesOutstanding - s.Shareholders.GetValueOrDefault(StudioShares.Founder, 0)) / s.SharesOutstanding : 0;
            list.Add((s.Name, s.IsListed ? s.MarketCap : 0f, CompanyDirectoryCash(s), s.Fans, s.Releases.Count, s.IPCount, listedPct, false, s));
        }
        if (_brandQuery.Length != 0) list.RemoveAll(x => !MatchesDirectoryName(x.studio, x.name));
        var ordered = _companySort switch
        {
            CompanySortBy.MarketCap => _companySortAsc ? list.OrderBy(x => x.mktcap) : list.OrderByDescending(x => x.mktcap),
            CompanySortBy.Cash => _companySortAsc ? list.OrderBy(x => x.cash) : list.OrderByDescending(x => x.cash),
            CompanySortBy.Fans => _companySortAsc ? list.OrderBy(x => x.fans) : list.OrderByDescending(x => x.fans),
            CompanySortBy.GameCount => _companySortAsc ? list.OrderBy(x => x.games) : list.OrderByDescending(x => x.games),
            CompanySortBy.IPCount => _companySortAsc ? list.OrderBy(x => x.ips) : list.OrderByDescending(x => x.ips),
            CompanySortBy.ListedPct => _companySortAsc ? list.OrderBy(x => x.listedPct) : list.OrderByDescending(x => x.listedPct),
            _ => _companySortAsc ? list.OrderBy(x => DirectorySortName(x.studio)) : list.OrderByDescending(x => DirectorySortName(x.studio)),
        };
        return ordered.ToList();
    }

    private PanelContainer MakeCompanyRow(string name, float mktcap, float cash, int fans, int games, int ips,
        float listedPct, bool isPlayer, AIStudio studioRef, GameDevManager devMgr, int idx)
    {
        var pc = new PanelContainer();
        pc.SetMeta("company_key", name);
        pc.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        pc.MouseFilter = Control.MouseFilterEnum.Stop;
        pc.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(1, 1, 1, 0.01f) });

        var hb = new HBoxContainer();
        hb.AddThemeConstantOverride("separation", (int)(UIScale * 4));
        hb.MouseFilter = Control.MouseFilterEnum.Ignore;
        pc.AddChild(hb);

        void AddL(string text, float w, int r, int g, int b, bool firstColumn = false)
        {
            var l = new Label { Text = text };
            l.CustomMinimumSize = new Vector2(w, 0);
            l.AutowrapMode = firstColumn ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
            if (!firstColumn) l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            l.HorizontalAlignment = firstColumn ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            l.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin | Control.SizeFlags.Expand;
            l.AddThemeFontSizeOverride("font_size", 12);
            l.AddThemeColorOverride("font_color", new Color(r / 255f, g / 255f, b / 255f));
            l.MouseFilter = Control.MouseFilterEnum.Ignore;
            hb.AddChild(l);
        }

        Color nc = isPlayer ? new Color(0.05f, 0.55f, 0.1f) : new Color(0.1f, 0.12f, 0.2f);
        var identity = new HBoxContainer { CustomMinimumSize = new(UIScale * 155, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        hb.AddChild(identity);
        identity.AddChild(BrandIcon(DirectoryBrand(studioRef), UIScale * 24));
        var caption = WorkspaceUi.Text("", 12, nc);
        caption.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        caption.MaxLinesVisible = 4;
        caption.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        caption.MouseFilter = Control.MouseFilterEnum.Ignore;
        identity.AddChild(caption);
        AddL(mktcap > 0 ? StoreCompanyText.Millions(mktcap) : "-", UIScale * 92, 13, 64, 20);
        AddL(cash >= 1_000_000 ? StoreCompanyText.Millions(cash) : FormatMoney((long)cash), UIScale * 98, 26, 31, 51);
        AddL($"{fans:N0}", UIScale * 82, 26, 31, 51);
        AddL($"{games}", UIScale * 58, 26, 31, 51);
        AddL($"{ips}", UIScale * 52, 26, 31, 51);
        AddL(listedPct > 0 ? $"{listedPct:P0}" : "-", UIScale * 105, listedPct > 0 ? 13 : 20, listedPct > 0 ? 64 : 26, listedPct > 0 ? 26 : 36);

        ShowCompanyRiskOnRow(pc, caption, isPlayer && !devMgr.IsListed ? StoreCompanyText.Unlisted : name, studioRef);
        string captureName = name; bool capturePlayer = isPlayer;
        int captureIdx = idx;

        pc.MouseEntered += () => { _hoveredCompany = captureName; ApplyPCRowHighlight(pc, captureName); };
        pc.MouseExited += () => { _hoveredCompany = null; ApplyPCRowHighlight(pc, captureName); };

        pc.GuiInput += (ie) =>
        {
            if (!(ie is InputEventMouseButton mb) || !mb.Pressed || mb.ButtonIndex != MouseButton.Left)
                return;

            float now = (float)Time.GetTicksMsec() / 1000f;
            if (_lastCompanyClicked == captureName && now - _lastCompanyClickTime < 0.5f)
            {
                _lastCompanyClicked = "";
                if (capturePlayer) ShowCompanyDetail(captureName, true, null, devMgr);
                else ShowStudioMarketDetail(_competitor.Studios.Find(s => s.Name == captureName));
                return;
            }
            _lastCompanyClickTime = now;
            _lastCompanyClicked = captureName;

            bool ctrl = mb.CtrlPressed || mb.MetaPressed;
            bool shift = mb.ShiftPressed;

            if (ctrl)
            {
                if (_selectedCompanies.Contains(captureName)) _selectedCompanies.Remove(captureName);
                else _selectedCompanies.Add(captureName);
                _lastClickIndex = captureIdx;
            }
            else if (shift && _lastClickIndex >= 0)
            {
                int start = Mathf.Min(_lastClickIndex, captureIdx);
                int end = Mathf.Max(_lastClickIndex, captureIdx);
                var all = BuildCompanyList(devMgr);
                for (int i = start; i <= end && i < all.Count; i++)
                    _selectedCompanies.Add(all[i].name);
            }
            else
            {
                _selectedCompanies.Clear();
                _selectedCompanies.Add(captureName);
                _lastClickIndex = captureIdx;
            }
            ApplyAllRowHighlights();
        };
        ApplyPCRowHighlight(pc, captureName);
        return pc;
    }

    private void UpdateCompanyRow(PanelContainer pc, string name, float mktcap, float cash, int fans, int games, int ips,
        float listedPct, bool isPlayer, AIStudio studioRef, GameDevManager devMgr, int idx)
    {
        var hb = pc.GetChild<HBoxContainer>(0);
        if (hb == null) return;
        var children = hb.GetChildren();
        if (children.Count < 7) return;
        ShowCompanyRiskOnRow(pc, children[0].GetChild<Label>(1), isPlayer && !devMgr.IsListed ? StoreCompanyText.Unlisted : name, studioRef);
        ((Label)children[1]).Text = mktcap > 0 ? StoreCompanyText.Millions(mktcap) : "-";
        ((Label)children[2]).Text = cash >= 1_000_000 ? StoreCompanyText.Millions(cash) : FormatMoney((long)cash);
        ((Label)children[3]).Text = $"{fans:N0}";
        ((Label)children[4]).Text = $"{games}";
        ((Label)children[5]).Text = $"{ips}";
        ((Label)children[6]).Text = listedPct > 0 ? $"{listedPct:P0}" : "-";
        ApplyPCRowHighlight(pc, name);
    }

    private void ApplyPCRowHighlight(PanelContainer pc, string name)
    {
        bool selected = _selectedCompanies.Contains(name);
        bool hovered = _hoveredCompany == name;

        Color fill = selected ? new Color("dceee5") : hovered ? WorkspaceUi.Soft : WorkspaceUi.Paper;
        var surface = BusinessSurface(fill, 10, 7);
        surface.BorderWidthLeft = 3;
        surface.BorderColor = selected ? DeskTeal : Colors.Transparent;
        pc.AddThemeStyleboxOverride("panel", surface);
    }

    private void ApplyAllRowHighlights()
    {
        if (_companyList == null) return;
        var children = _companyList.GetChildren();
        int idx = 0;
        var devMgr = GetNode<GameDevManager>("GameDevManager");
        var allCompanies = BuildCompanyList(devMgr);
        foreach (var ch in children)
        {
            if (ch is PanelContainer rowPc && idx < allCompanies.Count)
            {
                ApplyPCRowHighlight(rowPc, allCompanies[idx].name);
                idx++;
            }
        }
    }

    // ══════════════════ 公司详情（新 UI） ══════════════════
    private DragPanel _newsHistoryPanel;
    private int _newsPage;       // 历史播报页码

    private void ShowNewsHistoryPanel()
    {
        if (IsInstanceValid(_newsHistoryPanel) && !_newsHistoryPanel.IsQueuedForDeletion())
            CloseManagementPanel(_newsHistoryPanel);

        var vp = GetViewport().GetVisibleRect().Size;
        var S = (Func<float, float>)(v => v * UIScale);
        float pw = S(580), ph = vp.Y * 0.8f;
        var panel = new DragPanel { Position = new((vp.X - pw) / 2, (vp.Y - ph) / 2), Size = new(pw, ph) };
        panel.SetScale(UIScale);
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.96f, 0.95f, 0.93f, 0.98f), CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8, BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2, BorderColor = new Color(0.2f, 0.4f, 0.8f, 0.5f) });
        panel.MouseFilter = Control.MouseFilterEnum.Stop;

        var devMgr = GetNode<GameDevManager>("GameDevManager");
        var news = _competitor.NewsFeed;
        int pageSize = 50;
        int maxPage = Mathf.Max(1, (news.Count + pageSize - 1) / pageSize);
        _newsPage = Mathf.Clamp(_newsPage, 0, maxPage - 1);

        var title = new Label { Text = $"📰 {Loc.Tr("ui.history_log")} ({news.Count})  {_newsPage+1}/{maxPage}", Position = new(S(20), S(10)), Size = new(pw - S(80), S(28)) };
        title.AddThemeFontSizeOverride("font_size", 18); title.AddThemeColorOverride("font_color", new Color(0.10f, 0.14f, 0.22f));
        panel.AddChild(title);

        var closeBtn = new Button { Text = "✕", Position = new(pw - S(40), S(10)), Size = new(S(30), S(30)), Flat = true };
        closeBtn.AddThemeFontSizeOverride("font_size", 14);
        closeBtn.AddThemeColorOverride("font_color", new Color(0.8f, 0.3f, 0.3f));
        closeBtn.AddThemeColorOverride("font_hover_color", new Color(0.45f, 0.45f, 0.45f));
        closeBtn.AddThemeColorOverride("font_pressed_color", new Color(0.3f, 0.3f, 0.3f));
        closeBtn.Pressed += () => { CloseManagementPanel(panel); _newsPage = 0; };
        panel.AddChild(closeBtn);
        title.Size = new(pw - S(86), S(28));
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        title.MouseFilter = Control.MouseFilterEnum.Ignore;
        panel.AddMinimizeButton(Loc.Tr("ui.history_log"), closeBtn);
        UiEscape.Bind(panel, closeBtn);

        // 分页按钮
        if (maxPage > 1)
        {
            var pageBar = new HBoxContainer { Position = new(S(20), S(40)) };
            string prevLabel = _newsPage > 0 ? $"◀ {Loc.Tr("ui.prev_page")}" : "◀";
            string nextLabel = _newsPage < maxPage - 1 ? $"{Loc.Tr("ui.next_page")} ▶" : "▶";
            var prevBtn = new Button { Text = prevLabel, Flat = true, Disabled = _newsPage <= 0 };
            prevBtn.AddThemeFontSizeOverride("font_size", 11);
            prevBtn.AddThemeColorOverride("font_color", new Color(0.05f, 0.05f, 0.1f));
            prevBtn.AddThemeColorOverride("font_hover_color", new Color(0.05f, 0.05f, 0.1f));
            prevBtn.AddThemeColorOverride("font_disabled_color", new Color(0.5f, 0.5f, 0.55f));
            prevBtn.Pressed += () => { _newsPage--; ShowNewsHistoryPanel(); };
            pageBar.AddChild(prevBtn);
            pageBar.AddChild(MkPLabel($"  {_newsPage+1}/{maxPage}  ", 12, new Color(0.08f, 0.12f, 0.2f)));
            var nextBtn = new Button { Text = nextLabel, Flat = true, Disabled = _newsPage >= maxPage - 1 };
            nextBtn.AddThemeFontSizeOverride("font_size", 11);
            nextBtn.AddThemeColorOverride("font_color", new Color(0.05f, 0.05f, 0.1f));
            nextBtn.AddThemeColorOverride("font_hover_color", new Color(0.05f, 0.05f, 0.1f));
            nextBtn.AddThemeColorOverride("font_disabled_color", new Color(0.5f, 0.5f, 0.55f));
            nextBtn.Pressed += () => { _newsPage++; ShowNewsHistoryPanel(); };
            pageBar.AddChild(nextBtn);
            panel.AddChild(pageBar);
        }

        var sc = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        panel.AddChild(sc);
        sc.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        sc.OffsetLeft = S(20); sc.OffsetRight = -S(20);
        sc.OffsetTop = S(maxPage > 1 ? 72 : 44); sc.OffsetBottom = -S(12);
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", (int)(UIScale * 3));

        if (news.Count == 0)
            list.AddChild(MkPLabel(DeskText("no_news"), 13, DeskMuted));

        int startIdx = _newsPage * pageSize;
        int endIdx = Mathf.Min(news.Count, startIdx + pageSize);
        for (int i = startIdx; i < endIdx; i++)
        {
            var n = news[i];

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", (int)S(7));

            var dateLbl = new Label { Text = CompetitorAI.NewsDate(n.Month, CampaignStartYear), CustomMinimumSize = new(S(60), S(22)) };
            dateLbl.AddThemeFontSizeOverride("font_size", 10); dateLbl.AddThemeColorOverride("font_color", new Color(0.3f, 0.3f, 0.35f));
            row.AddChild(dateLbl);

            var icon = new Label { Text = n.Emoji ?? "", CustomMinimumSize = new(S(15), 0), HorizontalAlignment = HorizontalAlignment.Center };
            icon.AddThemeFontSizeOverride("font_size", 10);
            row.AddChild(icon);
            string headline = CompetitorAI.NewsHeadline(n, includeIcon: false);
            string detail = CompetitorAI.NewsDetail(n, CampaignStartYear);
            string fullText = string.IsNullOrWhiteSpace(detail) ? headline : $"{headline} — {detail}";

            string foundCompany = null;
            foreach (var s in _competitor.Studios)
            {
                if (!s.IsAcquired && fullText.Contains(s.Name))
                {
                    foundCompany = s.Name;
                    break;
                }
            }

            if (foundCompany != null)
            {
                var btn = new Button { Text = fullText, Flat = true, AutowrapMode = TextServer.AutowrapMode.WordSmart };
                btn.Alignment = HorizontalAlignment.Left;
                btn.AddThemeFontSizeOverride("font_size", 10);
                btn.AddThemeColorOverride("font_color", n.Color);
                btn.AddThemeColorOverride("font_hover_color", n.Color);
                btn.AddThemeColorOverride("font_pressed_color", n.Color);
                btn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                var style = BusinessSurface(Colors.Transparent, 0, 4, 4);
                btn.AddThemeStyleboxOverride("normal", style);
                btn.AddThemeStyleboxOverride("hover", BusinessSurface(new Color("e3ebe6"), 0, 4, 4));
                string captureCompany = foundCompany;
                btn.Pressed += () =>
                {
                    var studio = _competitor.Studios.FirstOrDefault(s => s.Name == captureCompany && !s.IsAcquired);
                    if (studio != null)
                        ShowCompanyDetail(captureCompany, false, studio, devMgr);
                };
                row.AddChild(btn);
            }
            else
            {
                var lbl = new Label { Text = fullText, AutowrapMode = TextServer.AutowrapMode.WordSmart };
                lbl.AddThemeFontSizeOverride("font_size", 10); lbl.AddThemeColorOverride("font_color", n.Color);
                lbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                row.AddChild(lbl);
            }

            list.AddChild(row);
        }
        sc.AddChild(list);

        _newsHistoryPanel = panel;
        PushPanel(panel);
        RegisterLesson(panel, "news", "page.forecast");
    }

    private Button MkButtonS(string text, float w, float h)
    {
        var b = new Button { Text = text, CustomMinimumSize = new(UIScale * w, UIScale * h) };
        b.AddThemeFontSizeOverride("font_size", 11);
        return b;
    }

    private int GetTotalEmployees() => _empMgr.Employees.Count;

    public void MarkHUDDirty() => _hudNeedsFullRefresh = true;

    public void RefreshHUD() => MarkHUDDirty();

    // ══════════════════ 暂停菜单 (ESC) ══════════════════

    private void TogglePauseMenu()
    {
        if (_pausePanel != null) { ClosePauseMenu(); return; }

        _soundMgr?.PlayMenuBgm();
        _pausePanel = new Panel();
        _pausePanel.MouseFilter = Control.MouseFilterEnum.Ignore;
        var vp = GetViewport().GetVisibleRect().Size;
        // 暗色遮罩 - 覆盖整个 UI 层（包括顶部和底部导航栏）
        var overlay = new ColorRect { Position = Vector2.Zero, Size = vp, Color = new Color(0.97f, 0.96f, 0.94f, 0.6f) };
        overlay.GuiInput += (ev) => { }; // 吞掉点击（防止穿透）
        _pauseOverlay = overlay;
        _pausePanel.AddChild(overlay);

        var size = new Vector2(520, 350).Min(vp - new Vector2(34, 34));
        var card = _pauseCard = new DragPanel { Name = "PauseSheet", Position = ((vp - size) / 2).Round(), Size = size,
            MinimumWindowSize = new(400, 250), DragZoneHeight = 46, ClipContents = true };
        _pausePanel.AddChild(card);
        RegisterLesson(card, "pause", "page.pause");
        var body = WorkspaceUi.SheetBody(card, Loc.Tr("proj.pause_title"), ClosePauseMenu, out var scroll, overlay);
        var status = WorkspaceUi.Card(body, WorkspaceUi.Soft);
        status.AddChild(WorkspaceUi.Text(Loc.TrF("proj.pause_header_fmt", StudioDate, _res.Money, _debtMgr.ComputeTotalDebt()), 14));
        U07AddPauseSave(status);
        body.AddChild(WorkspaceUi.ActionButton(Loc.Tr("proj.resume_btn"), ClosePauseMenu, primary: true));

        VBoxContainer AddActionGroup(string key, params (string Key, Action Action, bool Danger)[] entries)
        {
            var group = WorkspaceUi.Card(body);
            group.AddChild(WorkspaceUi.Text(Loc.Tr(key), 13, WorkspaceUi.Muted));
            var row = WorkspaceUi.Actions();
            foreach (var entry in entries)
            {
                if (IsIronmanCareer && entry.Key == "ui.load_game") continue;
                var button = WorkspaceUi.ActionButton(Loc.Tr(entry.Key), entry.Action, caution: entry.Danger);
                row.AddChild(button);
                if (IsIronmanCareer && entry.Key is "interface.save.quick" or "ui.save_game" or "pause.save_quit")
                    _ironmanSaveButtons.Add(button);
            }
            RefreshIronmanButtons();
            group.AddChild(row);
            return group;
        }
        AddActionGroup("pause.session_actions", ("interface.save.quick", QuickSave, false), ("ui.save_game", ShowSavePanel, false),
            ("ui.load_game", ShowLoadPanel, false), ("ui.settings", ShowSettingsPanel, false));
        var saveError = WorkspaceUi.Text(Loc.Tr("pause.save_quit_failed"), 13, WorkspaceUi.Warn);
        saveError.Visible = false;
        void SaveAndQuit()
        {
            if (IsIronmanCareer) { QuitGame(); return; }
            if (StudioMultiplayer.Instance?.TryLeaveHostCareer(QuitGame) == true) return;
            if (SaveGame(StudioSaveLibrary.ActivePath ?? GlobalSettings.GetAutoSavePath()))
            {
                QuitGame();
                return;
            }
            saveError.Text = Loc.Tr(_closingMonth
                ? "pause.save_quit_settling" : "pause.save_quit_failed");
            saveError.Show();
            Callable.From(() =>
            {
                if (IsInstanceValid(scroll) && scroll.IsInsideTree()) scroll.EnsureControlVisible(saveError);
            }).CallDeferred();
        }
        var exitActions = AddActionGroup("pause.exit_actions", ("ui.back_menu", BackToMainMenu, false),
            ("pause.save_quit", SaveAndQuit, false), ("ui.quit_game", QuitGame, true));
        if (StudioMultiplayer.Instance?.CanHandOffCareer == true)
            exitActions.AddChild(WorkspaceUi.Text(Loc.Tr("multiplayer.close_host_career"), UiTheme.Size("body")));
        exitActions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("interface.save.delete_current"), () =>
        {
            if (_careerQuitting) return;
            StudioSaveLibrary.DrainRecoveryWrites();
            ShowDeleteCurrentCareer();
        }, caution: true));
        exitActions.AddChild(saveError);

        _uiLayer.AddChild(_pausePanel);
        _pausePanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        overlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
    }


    /// <summary>显示简单暂停指示（屏幕中间上方，白圆角底黑字）</summary>
    private CanvasLayer _logOverlay;
    private void ShowModLog()
    {
        if (_logOverlay != null) { _logOverlay.QueueFree(); _logOverlay = null; return; }
        string logText = DlcManager.ReadLog();
        if (string.IsNullOrEmpty(logText)) logText = Loc.Tr("menu.mod_log_empty");

        _logOverlay = new CanvasLayer { Layer = 128 };
        AddChild(_logOverlay);

        var vp = GetViewport().GetVisibleRect().Size;
        var panel = new DragPanel { Position = new(40, 40), Size = new(vp.X - 80, vp.Y - 80) };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.08f, 0.08f, 0.12f, 0.95f), CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8 });
        _logOverlay.AddChild(panel);

        var title = new Label { Text = Loc.Tr("menu.mod_log_title") + "  [F9]", Position = new(20, 12), Size = new(300, 30) };
        title.AddThemeFontSizeOverride("font_size", 16);
        title.AddThemeColorOverride("font_color", new Color(0.8f, 0.9f, 1f));
        panel.AddChild(title);

        float scrollW = vp.X - 100;
        var scroll = new ScrollContainer { Position = new(10, 50), Size = new(scrollW, panel.Size.Y - 70) };
        panel.AddChild(scroll);

        var label = new Label();
        label.Text = logText;
        label.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        label.CustomMinimumSize = new(scrollW - 20, 0);
        label.AddThemeFontSizeOverride("font_size", 11);
        label.AddThemeColorOverride("font_color", new Color(0.7f, 0.8f, 0.9f));
        scroll.AddChild(label);

        var close = new Button { Text = "✕ " + Loc.Tr("ui.close"), Position = new(panel.Size.X - 100, 10), Size = new(80, 28), FocusMode = Control.FocusModeEnum.None };
        close.AddThemeFontSizeOverride("font_size", 12);
        close.Pressed += () => { _logOverlay?.QueueFree(); _logOverlay = null; };
        UiEscape.Bind(_logOverlay, close);
        panel.AddChild(close);
        panel.AddMinimizeButton(title.Text, close);
    }

    private void ClosePauseMenu()
    {
        _pausePanel?.Hide();
        _pausePanel?.QueueFree();
        _pausePanel = null;
        _pauseCard = null;
        _pauseOverlay = null;

        _soundMgr?.PlayGameBgm();
    }

    private const string SprintPlanningGroup = "sprint_planning";

    /// <summary>显示冲刺规划面板</summary>
    private void ShowSprintPlanning(Team team)
    {
        var proj = team?.CurrentProject;
        if (team?.Task != TeamTask.DevelopGame || proj is not { SprintPlanningPending: true, CanReceiveDirection: true, SprintPanelOpen: false }) return;
        proj.SprintPanelOpen = true;

        var viewport = GetViewport();
        float S(float v) => v * UIScale;
        var panel = new Panel { Position = new(S(40), S(40)) };
        void ResizeSprintPanel()
        {
            var size = viewport.GetVisibleRect().Size;
            float width = size.X - S(80);
            // Leave room beside the sprint form for the guide.
            if (_tutorialMgr.Active) width = Mathf.Min(width, S(880));
            panel.Size = new(width, size.Y - S(80));
        }
        ResizeSprintPanel();
        viewport.SizeChanged += ResizeSprintPanel;
        panel.TreeExiting += () => viewport.SizeChanged -= ResizeSprintPanel;
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.97f, 0.96f, 0.94f, 0.97f),
            BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
            BorderColor = new Color(0.3f, 0.5f, 0.8f, 0.5f), CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10,
            CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10 });
        panel.AddToGroup(SprintPlanningGroup);
        PushPanel(panel);
        RegisterLesson(panel, "sprint", "page.sprint");
        panel.TreeExiting += () => proj.SprintPanelOpen = false;
        bool IsTop() => _openPanels.TryPeek(out var top) && top == panel && !panel.IsQueuedForDeletion();

        void Place(Control child, Control.LayoutPreset anchors, float left, float top, float right, float bottom)
        {
            panel.AddChild(child);
            child.SetAnchorsAndOffsetsPreset(anchors);
            child.OffsetLeft = S(left);
            child.OffsetTop = S(top);
            child.OffsetRight = S(right);
            child.OffsetBottom = S(bottom);
        }
        string title = Loc.TrF("sprint.title", proj.Name);
        var titleL = new Label { Text = title, TooltipText = title, MouseFilter = Control.MouseFilterEnum.Pass,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        titleL.AddThemeFontSizeOverride("font_size", 20); titleL.AddThemeColorOverride("font_color", new Color(0.15f, 0.3f, 0.6f));
        Place(titleL, Control.LayoutPreset.TopWide, 20, 15, -20, 45);

        var infoL = new Label { TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        infoL.AddThemeFontSizeOverride("font_size", 12); infoL.AddThemeColorOverride("font_color", new Color(0.5f, 0.5f, 0.5f));
        Place(infoL, Control.LayoutPreset.TopWide, 20, 55, -20, 75);
        var selected = new HashSet<SprintTask>();
        var confirmBtn = new Button { Text = Loc.Tr("sprint.confirm"), Disabled = true };
        bool ProjectIsCurrent() => team.CurrentProject == proj && team.Task == TeamTask.DevelopGame &&
            _teamMgr.Teams.Contains(team) && proj.SprintPlanningPending && proj.CanReceiveDirection;
        int Available() => ProjectIsCurrent() ? _sprintSys.GetAvailablePoints(team) : 0;
        void RefreshBudget()
        {
            int available = Available();
            int remaining = available - selected.Sum(task => task.StoryPoints);
            infoL.Text = Loc.TrF("sprint.points", $"{remaining}/{available}", Mathf.RoundToInt(proj.DevProgress * 100));
            confirmBtn.Disabled = selected.Count == 0 || remaining < 0;
        }
        var listContainer = new VBoxContainer();
        Place(listContainer, Control.LayoutPreset.FullRect, 20, 81, -20, -70);

        var scroll = new ScrollContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        listContainer.AddChild(scroll);
        var taskList = new VBoxContainer();
        scroll.AddChild(taskList);

        var urgent = _sprintSys.GetUrgentTasks(proj);
        foreach (var task in SprintDefinitions.AllTasks)
        {
            var row = new HBoxContainer();
            var cb = new CheckBox();
            Theme.StyleToggle(cb);
            string taskName = Loc.Tr(task.NameKey);
            var label = new Label { Text = proj.PerformanceSpec != null && urgent.Contains(task) ? $"⚠ {taskName}" : taskName,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            label.AddThemeFontSizeOverride("font_size", 13);
            label.AddThemeColorOverride("font_color", new Color(0.08f, 0.12f, 0.20f));
            var descL = new Label { Text = Loc.Tr(task.DescKey), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.Word };
            descL.AddThemeFontSizeOverride("font_size", 9);
            descL.AddThemeColorOverride("font_color", new Color(0.55f, 0.55f, 0.6f));
            var ptsL = new Label { Text = $"{task.StoryPoints}{Loc.Tr("sprint.pts")}", CustomMinimumSize = new(S(40), 0) };
            ptsL.AddThemeFontSizeOverride("font_size", 11); ptsL.AddThemeColorOverride("font_color", new Color(0.6f, 0.5f, 0.2f));

            cb.Toggled += (on) =>
            {
                if (on)
                {
                    if (selected.Add(task) && selected.Sum(t => t.StoryPoints) > Available())
                        selected.Remove(task);
                }
                else selected.Remove(task);
                cb.SetPressedNoSignal(selected.Contains(task));
                RefreshBudget();
            };
            var taskVbox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new(0, 34) };
            taskVbox.AddThemeConstantOverride("separation", 2);
            taskVbox.AddChild(label);
            taskVbox.AddChild(descL);
            row.AddChild(cb); row.AddChild(taskVbox); row.AddChild(ptsL);
            taskList.AddChild(row);
        }

        confirmBtn.AddThemeFontSizeOverride("font_size", 15);
        confirmBtn.Pressed += () =>
        {
            if (!IsTop() || selected.Count == 0) return;
            if (!ProjectIsCurrent()) { PopTopPanel(); return; }
            if (!_sprintSys.ConfirmPlan(team, proj, selected.ToList())) { RefreshBudget(); return; }
            if (IsTop()) PopTopPanel();
            proj.SprintPlanningPending = false;
            RemoveStudioEvent(SprintMessageKey(team));
        };
        Place(confirmBtn, Control.LayoutPreset.BottomWide, 20, -60, -136, -24);
        var closeBtn = new Button { Text = Loc.Tr("ui.close") };
        closeBtn.Pressed += () => { if (IsTop()) PopTopPanel(); };
        Place(closeBtn, Control.LayoutPreset.BottomRight, -128, -60, -20, -24);
        RefreshBudget();
        var budgetTimer = new Timer { WaitTime = .2, Autostart = true };
        budgetTimer.Timeout += RefreshBudget;
        panel.AddChild(budgetTimer);
    }

    private void CloseSaveLoad()
    {
        _saveLoadPanel?.Hide();
        _saveLoadPanel?.QueueFree();
        _saveLoadPanel = null;
        if (_pauseOverlay != null && IsExpandedSheet(_pausePanel)) _pauseOverlay.Show();
    }

    private DragPanel _projectWindow;
    private TabContainer _projectTabs;
    private VBoxContainer _projectFranchisePage;
    private const int ProjectFranchiseTab = 1;

    private void ShowProjectPanel()
    {
        bool showFranchise = FranchiseAvailable && HasStudioClock;
        if (IsInstanceValid(_projectWindow) && !_projectWindow.IsQueuedForDeletion() &&
            showFranchise == IsInstanceValid(_projectTabs))
        {
            RaiseManagementPanel(_projectWindow);
            return;
        }

        _projectTabs = null;
        _projectFranchisePage = null;
        var window = _projectWindow = showFranchise
            ? MakeWorkspaceWindow(Loc.Tr("ui.project"), new(1040, 725), new(435, 365))
            : MakeWorkspaceWindow(Loc.Tr("ui.project"), new(780, 520), new(420, 260));
        var scroll = showFranchise ? AddProjectTabs(window) : AddScroll(window);
        RegisterLesson(window, "projects", "manual.production");
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var list = WorkspaceUi.Stack(12);
        scroll.AddChild(list);
        var hero = WorkspaceUi.Card(list, WorkspaceUi.Soft);
        WorkspaceUi.Heading(hero, Loc.Tr("ui.project"), Loc.Tr("development.project.workbench_hint"));
        AddDevelopmentActions(hero);

        var catalogue = new ReleaseCatalogue();
        var deliveries = new ReleaseCatalogue();
        var records = WorkspaceUi.Stack();
        list.AddChild(records);

        void RenderProjects()
        {
            int scrollPosition = scroll.ScrollVertical;
            WorkspaceUi.Clear(records);
            var active = _devMgr.Projects.Where(project => !project.IsReleased).ToArray();
            var software = SoftwareWorkbenchProjects();
            WorkspaceUi.Heading(records, Loc.Tr("workui.dev.active"));
            if (active.Length == 0 && software.Length == 0)
                WorkspaceUi.Card(records).AddChild(WorkspaceUi.Text(Loc.Tr("dev.no_active"), 14, WorkspaceUi.Muted));
            foreach (var project in active)
            {
                var entry = WorkspaceUi.Card(records);
                entry.AddChild(ReleaseCatalogue.Title(project, 17));
                entry.AddChild(WorkspaceUi.Text(ProjectContext(project), 13, WorkspaceUi.Muted));
                string status = project.Phase == DevPhase.Polishing
                    ? Loc.TrF("proj.phase_polish_fmt", project.BugCount) : project.Phase.Name();
                entry.AddChild(WorkspaceUi.Text(status, 13, WorkspaceUi.Accent));
                if (project.Phase == DevPhase.Developing)
                {
                    entry.AddChild(WorkspaceUi.Text(Loc.TrF("workui.project.progress", project.DevProgress * 100), 13));
                    entry.AddChild(WorkspaceUi.Progress(project.DevProgress));
                }
                var actions = WorkspaceUi.Actions();
                U07DispatchDesk(entry, project);
                actions.Name = "ActiveProjectRow";
                entry.AddChild(actions);
                if (project.Phase == DevPhase.Planning)
                {
                    actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("dev.assign_dev"), () => OpenProjectWorkspace(project), primary: true));
                    actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("workui.project.delete"), () =>
                    {
                        F17CancelProjectCommissions(project);
                        if (_devMgr.Projects.Remove(project)) _achMgr.TrackDevelopment();
                        RenderProjects();
                    }, caution: true));
                    continue;
                }
                if (GameDevManager.IsReleaseCandidate(project))
                {
                    actions.AddChild(WorkspaceUi.ActionButton(DeskText(GameDevManager.NeedsPlaytestReview(project) ? "review" : "release"),
                        () => OpenProjectWorkspace(project), primary: true));
                    if (_devMgr.CanDelayRelease(project))
                    {
                        actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("proj.btn_delay"), () =>
                        {
                            OpenReleaseDelayDialog(project, RenderProjects);
                        }));
                    }
                }
                actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("proj.btn_detail"), () => OpenProjectWorkspace(project)));
            }

            AddSoftwareProjectCards(records, software);
            if (_devMgr.CompletedProjects.Count > 0) WorkspaceUi.Heading(records, Loc.Tr("dev.completed_list"));
            catalogue.AddTo(records, _devMgr.CompletedProjects.AsEnumerable().Reverse(), project =>
            {
                var entry = WorkspaceUi.Card(records);
                entry.AddChild(ReleaseCatalogue.Title(project, 16));
                entry.AddChild(WorkspaceUi.Text($"{ProjectContext(project)}   ·   {ReleaseCatalogue.ReleaseInfo(project, this)}   ·   {Loc.Tr("ui.score")} {project.FinalScore:F0}   ·   {Loc.Tr("ui.sales")} {project.Sales:N0}", 13, WorkspaceUi.Muted));
                AddReleasePricingEntry(entry, project);
            }, RenderProjects);
            var delivered = _devMgr.Projects.Where(p => p.IsReleased && GameDevManager.IsLightweightFollowup(p)).Reverse().ToArray();
            if (delivered.Length > 0) WorkspaceUi.Heading(records, Loc.Tr("development.project.delivery_history"));
            deliveries.AddTo(records, delivered, project =>
            {
                var card = WorkspaceUi.Card(records);
                card.AddChild(ReleaseCatalogue.Title(project, 16));
                card.AddChild(WorkspaceUi.Text(ProjectContext(project), 13, WorkspaceUi.Muted));
                card.AddChild(WorkspaceUi.ActionButton(Loc.Tr("proj.btn_detail"), () => OpenProjectWorkspace(project)));
                AddReleasePricingEntry(card, project);
            }, RenderProjects);
            scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, scrollPosition);
        }
        RenderProjects();
        string Snapshot() => $"{GameMonth}|{_devMgr.CompletedProjects.Count}|{SoftwareWorkbenchSnapshot()}\n" +
            string.Join("\n", _devMgr.Projects.Select(p => $"{p.Name}|{p.Phase}|{p.IsReleased}|{p.DevProgress:F3}|{p.StagePlan?.Target}|{p.Playtest?.Choice}"));
        string previous = Snapshot();
        var timer = new Timer { WaitTime = .4, Autostart = true };
        window.AddChild(timer);
        timer.Timeout += () =>
        {
            if (!Alive(records) || !records.IsVisibleInTree()) return;
            string current = Snapshot();
            if (current == previous || WorkspaceUi.HasPendingButtonPress(records)) return;
            previous = current;
            RenderProjects();
        };
    }

    private void BackToMainMenu() => LeaveIronman(ReturnToMainMenu);

    private void ReturnToMainMenu()
    {
        if (_careerQuitting) return;
        if (!_careerDeleteInProgress && StudioMultiplayer.Instance?.TryLeaveHostCareer(BackToMainMenu) == true) return;

        StudioSaveLibrary.DrainRecoveryWrites();
        _pausePanel?.QueueFree();
        _saveLoadPanel?.QueueFree();
        if (_gameOver) GetTree().Paused = false;
        GetTree().ChangeSceneToFile("res://scenes/menu.tscn");
    }

    /// <summary>DevMenu 调用设置面板（不隐藏 pause overlay）</summary>
    public void ShowSettingsPanelFromDevMenu()
    {
        CloseSaveLoad();
        if (_pauseOverlay != null) _pauseOverlay.Visible = false;
        _saveLoadPanel = new Panel();
        RenderSettingsContent(_saveLoadPanel);
        _uiLayer.AddChild(_saveLoadPanel);
    }

    // ══════════════════ 设置面板 ══════════════════
    private void ShowSettingsPanel()
    {
        CloseSaveLoad();
        if (_pauseOverlay != null) _pauseOverlay.Visible = false;
        _saveLoadPanel = new Panel();
        RenderSettingsContent(_saveLoadPanel);
        _uiLayer.AddChild(_saveLoadPanel);
    }

    private void RefitWorkspaceWindows()
    {
        foreach (var panel in _openPanels.OfType<DragPanel>())
            if (IsInstanceValid(panel) && panel.UseTaskbar && !panel.IsQueuedForDeletion())
                panel.QueueWorkspaceFit();
    }

    private void ApplyCareerUiScale(int percent)
    {
        GlobalSettings.UIScale = percent / 100f;
        GetWindow().ContentScaleFactor = GlobalSettings.UIScale;
        RefitWorkspaceWindows();
    }

    private void RenderSettingsContent(Panel hostPanel)
    {
        hostPanel.MouseFilter = Control.MouseFilterEnum.Ignore;
        var settings = SettingsSheet.Build(GetViewport().GetVisibleRect().Size, CloseSaveLoad,
            () => _soundMgr?.RefreshVolume(), ChangeDeskLanguage,
            DeskText("controls_list").Split('|'), ApplyCareerUiScale);
        hostPanel.AddChild(settings);
        if (settings.FindChild("SettingsLanguage", owned: false)?.GetParent() is Container general)
            AddCareerOpeningSettings(general);
        RegisterLesson(settings, "settings", "page.settings");
    }

    private void QuitGame()
    {
        if (_careerQuitting) return;
        LeaveIronman(() =>
        {
            // A handoff may fail and leave the career open. Only stop the clock once exit can proceed.
            if (StudioMultiplayer.Instance?.TryLeaveHostCareer(QuitGame) == true) return;
            _careerQuitting = true;
            StudioSaveLibrary.DrainRecoveryWrites();
            SoundManager.QuitWithAudio(this);
        });
    }

    private void RebuildHUDTabs() => MarkHUDDirty();

    // ── 存档面板 ──

    private void ShowSavePanel()
    {
        if (IsIronmanCareer) ClickIronmanSave();
        else OpenSaveBrowser(true);
    }
    private void ShowLoadPanel()
    {
        if (!IsIronmanCareer) OpenSaveBrowser(false);
    }

    private void OpenSaveBrowser(bool saving)
    {
        CloseSaveLoad();
        void NumberedSlots()
        {
            CloseSaveLoad();
            _saveLoadPanel = BuildSlotPanel(Loc.Tr(saving ? "ui.save_title" : "pause.load_title"), Loc.Tr(saving ? "ui.save_to" : "pause.load_from"), saving);
        }
        var screen = GetViewport().GetVisibleRect().Size;
        var size = new Vector2(690, 430).Min(screen - new Vector2(28, 28));
        var folder = new StudioSaveFolder { Name = "SaveFolder", Size = size, Position = (screen - size) / 2, MinimumWindowSize = new(338, 245), DragZoneHeight = 46 };
        _saveLoadPanel = folder; _uiLayer.AddChild(folder);
        folder.Build(entry => {
            if (!ApplySaveSlot(entry.Path, saving)) folder.ShowError(Loc.Tr(saving ? "save.write_failed" : "save.load_failed"));
            else if (saving) StudioSaveLibrary.ActivePath = entry.Path;
        }, CloseSaveLoad, canCreate: saving && !GlobalSettings.MultiplayerCareerSaves, saving: saving,
            numberedSlots: saving ? NumberedSlots : null, deleteEntry: ConfirmBrowserCareerDeletion);
        RegisterLesson(folder, "save_folder", "tut.window.save_folder");
    }

    private Panel BuildSlotPanel(string title, string actionLabel, bool isSave)
    {
        var viewport = GetViewport().GetVisibleRect().Size;
        var size = new Vector2(610, 490).Min(viewport - new Vector2(28, 28));
        var panel = new DragPanel
        {
            Name = "NumberedSaveSlots", Position = (viewport - size) / 2, Size = size,
            MinimumWindowSize = new(340, 245), DragZoneHeight = 46, ClipContents = true
        };
        _uiLayer.AddChild(panel);
        var rows = WorkspaceUi.SheetBody(panel, title, CloseSaveLoad, out var scroll);
        scroll.FollowFocus = true;
        RegisterLesson(panel, isSave ? "save" : "load", isSave ? "page.save" : "page.load");
        WorkspaceUi.Heading(rows, actionLabel);

        for (int slot = 0; slot <= 5; slot++)
        {
            bool automatic = slot == 0;
            string readPath = automatic ? GlobalSettings.GetAutoSavePath() : GlobalSettings.GetSlotReadPath(slot);
            string path = isSave && !automatic ? GlobalSettings.GetSlotPath(slot) : readPath;
            bool canLoad = SaveFileIO.TryInspectSummary(readPath, out string summary, out _, out _);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            WorkspaceUi.Card(rows).AddChild(row);
            var info = WorkspaceUi.Stack(3);
            row.AddChild(info);
            var label = WorkspaceUi.Text(automatic ? Loc.Tr("set.autosave_slot") : GlobalSettings.GetSaveSlotName(slot), 14);
            var status = WorkspaceUi.Text(summary, 13, WorkspaceUi.Muted);
            info.AddChild(label);
            info.AddChild(status);
            if (!automatic)
            {
                int slotIndex = slot;
                var rename = WorkspaceUi.ActionButton("✎", () => ShowSlotRenamePopup(slotIndex, label));
                rename.TooltipText = Loc.Tr("menu.rename");
                rename.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                row.AddChild(rename);
            }
            var action = WorkspaceUi.ActionButton(Loc.Tr(isSave ? "ui.save_btn" : "ui.load_btn"),
                () => UseSaveSlot(path, isSave, status), primary: true);
            action.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            action.Disabled = isSave ? automatic : !canLoad;
            row.AddChild(action);
        }
        return panel;
    }

    private void UseSaveSlot(string path, bool isSave, Label status)
    {
        if (!ApplySaveSlot(path, isSave)) status.Text = Loc.Tr(isSave ? "save.write_failed" : "save.load_failed");
    }

    internal bool ApplySaveSlot(string path, bool isSave)
    {
        if (IsIronmanCareer || StudioSaveLibrary.IsIronmanPath(path)) return false;
        if (isSave && StudioSaveLibrary.IsRecovery(path)) return false;
        if (!(isSave ? SaveGame(path) : LoadGame(path))) return false;
        if (!isSave) PauseAfterPlayerLoad();
        CloseSaveLoad();
        if (isSave) return true;
        FounderOverlayCleanup();
        ClosePauseMenu();
        ClearHUD();
        Callable.From(BuildHUD).CallDeferred();
        return true;
    }

    private void PauseAfterPlayerLoad()
    {
        if (GlobalSettings.MultiplayerCareerSaves) return;
        // Reset only the transient clock. Keep the restored calendar/progress and chosen speed.
        // Do not use the UI toggle here: the loading screen or save sheet can still hold the clock.
        PauseIndustryClock(keepMonthFraction: true);
    }

    /// <summary>载入存档前清理创始人画面</summary>
    private void FounderOverlayCleanup()
    {
        if (_founderOverlay != null) { _founderOverlay.QueueFree(); _founderOverlay = null; }
        _modalLock = 0;
    }

    /// <summary>读档前清理旧 HUD，重置弹窗锁，避免控件叠加</summary>
    private void ClearHUD()
    {
        _gameOver = false;
        HideRailPreview();
        _noticeQueue.Clear();
        _studioToasts.Clear();
        _studioToastCompleted = 0;
        _noticePanel?.QueueFree();
        _noticePanel = null;
        _studioMessages = null;
        _studioMessageButtons.Clear();
        CloseStudioEventDetail();
        CardUI.ResetDrawer();
        _modalLock = 0;
        _focusProject = null;
        _tooltipPanel = null;
        if (_uiLayer == null) return;
        // 清除 _uiLayer 所有非弹窗控件（读档前弹窗已全部关闭）
        for (int i = _uiLayer.GetChildCount() - 1; i >= 0; i--)
        {
            var child = _uiLayer.GetChild(i);
            if (child is Control) child.QueueFree();
        }
    }

    /// <summary>读取存档位元信息（不加载） slot=0 表示自动存档</summary>
    private string GetSlotMeta(int slot)
    {
        string path = slot == 0 ? GlobalSettings.GetAutoSavePath() : GlobalSettings.GetSlotReadPath(slot);
        SaveFileIO.TryInspectSummary(path, out string summary, out _, out _);
        return summary;
    }

    /// <summary>弹窗重命名存档位</summary>
    private void ShowSlotRenamePopup(int slot, Label targetLabel)
    {
        var vp = GetViewport().GetVisibleRect().Size;
        float pw = vp.X * 0.3f, ph = vp.Y * 0.15f;
        var dlg = new DragPanel { Position = new((vp.X - pw) / 2, (vp.Y - ph) / 2), Size = new(pw, ph) };
        dlg.SetScale(UIScale);
        dlg.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.98f, 0.98f, 0.98f),
            BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
            BorderColor = new Color(0.3f, 0.5f, 0.8f, 0.6f),
            CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8,
            CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8
        });

        float S(float v) => v * UIScale;
        dlg.AddChild(new Label { Text = Loc.TrF("ui.rename_save", slot), Position = new(S(14), S(8)), Size = new(pw - S(28), S(22)) });

        var edit = new LineEdit { Text = GlobalSettings.GetCustomSaveSlotName(slot) ?? "", Position = new(S(14), S(34)), Size = new(pw - S(28), S(28)), PlaceholderText = Loc.TrF("save.slot_fmt", slot), Editable = true };
        dlg.AddChild(edit);

        var okBtn = new Button { Text = Loc.Tr("ui.ok"), Position = new(pw - S(110), ph - S(34)), Size = new(S(50), S(26)), Flat = true };
        okBtn.Pressed += () =>
        {
            GlobalSettings.SetSaveSlotName(slot, edit.Text);
            targetLabel.Text = GlobalSettings.GetSaveSlotName(slot);
            GlobalSettings.Save();
            dlg.QueueFree();
        };
        dlg.AddChild(okBtn);

        var cancelBtn = new Button { Text = Loc.Tr("ui.cancel"), Position = new(pw - S(58), ph - S(34)), Size = new(S(50), S(26)), Flat = true };
        cancelBtn.Pressed += () => dlg.QueueFree();
        UiEscape.Bind(dlg, cancelBtn);
        dlg.AddChild(cancelBtn);

        _uiLayer.AddChild(dlg);
    }

    private bool _savingGame;
    private bool SaveGame() => SaveGame(SavePath);
    private bool SaveGame(string path) => SaveGame(path,null);
    private bool SaveGame(string path,Action captureOffice)
    {
        if (GlobalSettings.MultiplayerCareerSaves && StudioMultiplayer.Instance is not { IsHost: true, State.Phase: StudioMatchPhase.Office }) return false;
        if (_careerQuitting || _careerDeleteInProgress || _savingGame || _closingMonth ||
            _commandMutationRunning || _commandCareerLoading || _careerRestoreIncomplete) return false;
        if (IsIronmanCareer) return captureOffice == null && FlushIronman(force: true);
        if (StudioSaveLibrary.IsIronmanPath(path)) return false;
        _savingGame = true;
        try
        {
            StudioSaveLibrary.DrainRecoveryWrites();
            ModAPI.FireHooks(ModAPI.GameHook.OnSaveGame);
            bool recovery = StudioSaveLibrary.IsRecovery(path);
            if (recovery) StudioSaveLibrary.WriteRecovery(WriteSaveJsonUtf8, captureOffice);
            else SaveFileIO.WriteAtomic(path, WriteSaveJsonUtf8, captureOffice);
            if (captureOffice == null && GlobalSettings.MultiplayerCareerSaves && OfficeLedger != null) OfficeNeedsSave = true;
            if (recovery && StudioSaveLibrary.ActivePath == null) _careerLoadSource = path;
            GlobalSettings.RememberPlayedSave(path);
            GD.Print($"[SAVE] OK: {path}");
            return true;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[SAVE] {path}: {ex.Message}");
            return false;
        }
        finally { _savingGame = false; }
    }

    private string BuildSaveJson()
    {
        if (_careerRestoreIncomplete) throw new InvalidOperationException("Reload the career before saving.");
        return SerializeSaveJson(includeCampusLayout: true);
    }

    private string SerializeSaveJson(bool includeCampusLayout)
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            return BuildSaveJsonCore(includeCampusLayout);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
    }

    private void WriteSaveJsonUtf8(System.IO.Stream destination)
    {
        if (_careerRestoreIncomplete) throw new InvalidOperationException("Reload the career before saving.");
        WriteJsonUtf8(destination, includeCampusLayout: true);
    }

    internal void WriteReplayJsonUtf8(System.IO.Stream destination) => WriteJsonUtf8(destination, includeCampusLayout: false);

    private void WriteJsonUtf8(System.IO.Stream destination, bool includeCampusLayout)
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            using var writer = new System.IO.StreamWriter(destination, new System.Text.UTF8Encoding(false, true),
                bufferSize: 4096, leaveOpen: true);
            BuildSaveJsonCore(includeCampusLayout, utf8: writer);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
    }

#if DEBUG
    internal static Action<string, double, long> RecoveryBuildPhaseSample { get; set; }
    private bool _measuringRecoveryBuild;
#endif

    private string BuildSaveJsonCore(bool includeCampusLayout, System.IO.StreamWriter utf8 = null)
    {
#if DEBUG
        var sample = _measuringRecoveryBuild ? RecoveryBuildPhaseSample : null;
        long phaseStart = sample != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        long phaseBytes = sample != null ? GC.GetAllocatedBytesForCurrentThread() : 0;
        void Mark(string phase)
        {
            if (sample == null) return;
            long end = System.Diagnostics.Stopwatch.GetTimestamp();
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            sample(phase, System.Diagnostics.Stopwatch.GetElapsedTime(phaseStart, end).TotalMilliseconds, bytes - phaseBytes);
            phaseStart = System.Diagnostics.Stopwatch.GetTimestamp();
            phaseBytes = GC.GetAllocatedBytesForCurrentThread();
        }
#endif
        var sb = new System.Text.StringBuilder();
        void FlushSection()
        {
            if (utf8 != null) FlushSaveChunks(sb, utf8);
        }
        void AppendValue<T>(T value, JsonSerializerOptions options = null)
        {
            if (utf8 == null) sb.Append(JsonSerializer.Serialize(value, options));
            else
            {
                FlushSection();
                utf8.Flush();
                JsonSerializer.Serialize(utf8.BaseStream, value, options);
            }
        }
        sb.Append("{");

        sb.Append('"').Append(SaveFileIO.FormatKey).Append("\":").Append(SaveFileIO.CurrentFormatVersion).Append(',');
        sb.Append(LegacySimulationRegions.SaveMarker);
        AppendCareerCheats(sb);
        sb.Append("\"workplace\":").Append(JsonSerializer.Serialize(_workplace)).Append(',');

        // meta
        sb.Append("\"meta\":{");
        float curDebt = GetNode<TechDebtManager>("TechDebtManager")?.ComputeTotalDebt() ?? 0;
        sb.Append($"\"Month\":{GameMonth},\"MonthProgress\":{MonthProgress:R},\"Money\":{_res.Money},\"Inspiration\":{_res.Inspiration},\"TechDebt\":{curDebt}");
        if (HasIndustryCampaign && !GlobalSettings.MultiplayerCareerSaves)
            sb.Append(",\"IndustryMonthFraction\":").Append(JsonSerializer.Serialize(_industryClock.MonthFraction));
        AppendCareerDifficulty(sb);
        if (IsIronmanCareer) sb.Append(",\"ironman\":{\"on\":1}");
        sb.Append($",\"CampaignStartYear\":{CampaignStartYear},\"CampaignKind\":\"{(HasIndustryCampaign ? "industry" : "legacy")}\",\"lastWorkMonth\":{_empMgr.LastWorkMonth}");
        if (_lastEmergencyOfferMonth > 0 && (GameMonth - _lastEmergencyOfferMonth < 6 || OutsourceTaskPool.Any(IsEmergencyContract)))
            sb.Append($",\"lastEmergencyOfferMonth\":{_lastEmergencyOfferMonth}");
        if (_emergencyContractQuote > 0 && _studioEvents.Any(e => e.Key == EmergencyContractKey))
            sb.Append(",\"emergencyContractQuote\":").Append(JsonSerializer.Serialize(_emergencyContractQuote));
        sb.Append("},");

        if (_opening == null && _res.ExactCash != null) sb.Append("\"loanWallet\":").Append(JsonStr(_res.ExactCash)).Append(',');
        if (_opening is { } o) sb.Append("\"opening\":").Append(JsonSerializer.Serialize(new {
            o.Year, o.Region, o.Economy, o.Capital, o.Standard, o.Snapshot, o.PresetIds, o.HeadquartersRegion, o.HeadquartersEconomy, Balance = _res.ExactCash })).Append(',');
        sb.Append("\"outsourceOffers\":").Append(JsonSerializer.Serialize(
            OutsourceTaskPool.Where(t => !t.Accepted), OutsourceTask.SaveOptions)).Append(',');
        sb.Append("\"studioSolvency\":").Append(SaveSolvency()).Append(',');
        sb.Append("\"studioFinance\":").Append(SaveStudioFinance()).Append(',');
        sb.Append("\"studioRailHistory\":").Append(SaveRailHistory()).Append(',');
        sb.Append("\"studioInbox\":").Append(SaveStudioInbox()).Append(',');
        sb.Append("\"monthlyInbox\":").Append(SaveMonthlyInbox()).Append(',');
        sb.Append("\"studioSocial\":").Append(SaveStudioSocial()).Append(',');
        sb.Append("\"studioEventMonths\":").Append(SaveStudioEventMonths()).Append(',');
        sb.Append("\"studioNotificationState\":").Append(SaveStudioNotificationState()).Append(',');
        sb.Append("\"recordShop\":").Append(SaveRecordShop()).Append(',');
        sb.Append("\"founderSuccession\":").Append(JsonSerializer.Serialize(_legacySys.Snapshot())).Append(',');
        sb.Append("\"cardState\":").Append(_cardSystem.SaveState()).Append(',');
        sb.Append("\"studioSpecialization\":").Append(_dnaSys.SaveState()).Append(',');
        sb.Append("\"studioBrand\":").Append(_brandSys.SaveState()).Append(',');
        sb.Append("\"endings\":").Append(_victoryMgr.SerializeState()).Append(',');
        var teamResearch = _techMgr.TeamResearchOrders.ToArray();
        if (teamResearch.Length != 0)
            sb.Append("\"teamResearchV1\":").Append(JsonSerializer.Serialize(teamResearch)).Append(',');
        sb.Append('"').Append(TechAvailabilitySave.Key).Append("\":")
            .Append(JsonSerializer.Serialize(TechAvailability.CaptureSave())).Append(',');
        FlushSection();
        sb.Append("\"recruitmentMarket\":");
        if (utf8 == null) sb.Append(Recruitment.Save());
        else
        {
            FlushSection();
            utf8.Flush();
            Recruitment.WriteSnapshot(utf8.BaseStream);
        }
        sb.Append(',');
        FlushSection();
        sb.Append("\"business\":").Append(SaveBusiness()).Append(',');

#if DEBUG
        Mark("studio");
#endif
        // tutorial
        sb.Append("\"tutorial\":{");
        sb.Append($"\"Completed\":{JsonBool(_tutorialMgr.TutorialCompleted)},");
        sb.Append($"\"CurrentStep\":{_tutorialMgr.CurrentStepIndex},");
        if (_tutorialMgr.Suspended) sb.Append("\"Suspended\":true,");
        sb.Append($"\"FirstContractDelivered\":{JsonBool(_tutorialMgr.FirstContractDelivered)},");
        sb.Append($"\"PageGuidesEnabled\":{JsonBool(_tutorialMgr.PageGuidesEnabled)},");
        sb.Append("\"SeenPages\":").Append(JsonSerializer.Serialize(_tutorialMgr.SeenPages));
        sb.Append("},");

        // debt
        sb.Append("\"debt\":{");
        sb.Append($"\"EngineIterationDebt\":{_techMgr.EngineTechDebt:R},\"iterationRepair\":{_techMgr.IterationDebt.RepairBalance:R},");
        sb.Append($"\"HasCrashed\":{JsonBool(_debtMgr.HasCrashed)},");
        sb.Append($"\"CrashRecoveryMonths\":{_debtMgr.CrashRecoveryMonths},");
        sb.Append($"\"CrunchMode\":{JsonBool(_debtMgr.CrunchMode)}");
        sb.Append("},");

        // fans
        sb.Append("\"fans\":{");
        sb.Append($"\"Casual\":{_fanMgr.CasualFans},\"Diehard\":{_fanMgr.DiehardFans},\"Cooldown\":{_fanMgr.FanEventCooldown}");
        sb.Append("},");

        // room
        sb.Append("\"room\":{");
        if (_roomMgr.ActiveCampusPreset is { } preset) sb.Append($"\"CampusPreset\":{(int)preset},");
        sb.Append($"\"StarterGarage\":{JsonBool(_roomMgr.InStarterGarage)},\"StudioExpansionPurchased\":{JsonBool(_roomMgr.StudioExpansionPurchased)},\"Tier\":{(int)_roomMgr.CurrentTier},\"BonusRooms\":[");
        sb.Append(string.Join(",", _roomMgr.PurchasedBonusRooms.Select(b => $"{(int)b}")));
        sb.Append(']');
        AppendStudioSave(sb);
        sb.Append(",\"WorkstationLayout\":2,\"NextDesk\":").Append(_roomMgr.NextDesk).Append(",\"Furniture\":").Append(_roomMgr.SerializeFurniture()).Append("},");

        if (_computers!=null) sb.Append("\"officeComputers\":").Append(JsonSerializer.Serialize(Computers)).Append(',');

        sb.Append("\"consoleCycle\":").Append(JsonSerializer.Serialize(new {
            currentGen = _currentConsoleGen, nextGen = _nextConsoleGen, cost = _consoleKitCost,
            currentKit = _hasDevKitCurrent, nextKit = _hasDevKitNext,
            monthsLeft = _monthsUntilNextConsole, switchMonth = ConsoleSwitchMonth
        })).Append(',');

        // server
        sb.Append("\"server\":").Append(_serverMgr.SerializeState()).Append(',');

#if DEBUG
        Mark("room_and_company");
#endif
        // employees
        sb.Append("\"employees\":[");
        for (int i = 0; i < _empMgr.Employees.Count; i++)
        { if (i > 0) sb.Append(","); sb.Append(SerializeEmp(_empMgr.Employees[i])); }
        sb.Append("],");

        sb.Append("\"employeeDepartures\":").Append(JsonSerializer.Serialize(_empMgr.Departures)).Append(',');

        // teams
        sb.Append("\"teams\":[");
        for (int i = 0; i < _teamMgr.Teams.Count; i++)
        { if (i > 0) sb.Append(","); sb.Append(SerializeTeam(_teamMgr.Teams[i])); }
        sb.Append("],");

        // projects
        sb.Append("\"projects\":[");
        for (int i = 0; i < _devMgr.Projects.Count; i++)
        { if (i > 0) sb.Append(","); sb.Append(SerializeProj(_devMgr.Projects[i])); }
        sb.Append("],");

        sb.Append("\"projectLinks\":").Append(JsonSerializer.Serialize(new {
            completed = _devMgr.CompletedProjects.Select(p => _devMgr.Projects.IndexOf(p)),
            parents = _devMgr.Projects.Select(p => _devMgr.CompletedProjects.IndexOf(p.BaseProject)),
            parentProjects = _devMgr.Projects.Select(p => _devMgr.Projects.IndexOf(p.BaseProject))
        })).Append(',');

        // completed
        sb.Append("\"completed\":[");
        for (int i = 0; i < _devMgr.CompletedProjects.Count; i++)
        { if (i > 0) sb.Append(","); sb.Append(SerializeProj(_devMgr.CompletedProjects[i])); }
        sb.Append("],");

#if DEBUG
        Mark("people_and_projects");
#endif
        // techs
        sb.Append(SerializeTechs());
        sb.Append(",\"worldTech\":");
        AppendValue(WorldTechnology.ToSave());
        sb.Append(',');

        // engines
        sb.Append("\"engines\":[");
        for (int i = 0; i < Engines.Count; i++)
        { if (i > 0) sb.Append(","); sb.Append(SerializeEngine(Engines[i])); }
        sb.Append("],");

#if DEBUG
        Mark("technology_and_engines");
#endif
        // competitors
        sb.Append("\"competitors\":[");
        for (int i = 0; i < _competitor.Studios.Count; i++)
        {
            if (i > 0) sb.Append(',');
            SerializeStudio(sb, _competitor.Studios[i]);
            if (sb.Length >= 64 * 1024) FlushSection();
        }
        sb.Append("],");

#if DEBUG
        Mark("competitors");
#endif
        if (HasIndustryCampaign) sb.Append("\"replaySimulation\":").Append(SaveReplaySnapshot()).Append(',');
        if (!HasIndustryCampaign) sb.Append("\"talentHr\":").Append(JsonSerializer.Serialize(TalentHr)).Append(',');
        if (!HasIndustryCampaign) sb.Append("\"automation\":").Append(SaveLocalAutomation()).Append(',');
#if DEBUG
        Mark("replay_simulation");
#endif
        if (HasIndustryCampaign)
        {
            sb.Append("\"industryCampaign\":");
            if (utf8 == null)
                sb.Append(CampusPersistence.WriteCampaign(Industry, includeCampusLayout));
            else
            {
                FlushSaveChunks(sb, utf8);
                utf8.Flush();
                CampusPersistence.WriteCampaignUtf8(utf8.BaseStream, Industry, includeCampusLayout);
            }
            sb.Append(',');
        }
#if DEBUG
        Mark("industry_campaign");
#endif
        sb.Append("\"rivalPipeline\":").Append(_competitor.SerializePipeline()).Append(',');
        sb.Append("\"rivalProductResearch\":");
        AppendValue(_rivalProductResearch);
        sb.Append(',');
        sb.Append("\"languageResearch\":").Append(_languageResearch?.SaveJson() ?? "[]").Append(',');
        sb.Append("\"rivalNews\":").Append(_competitor.SerializeNews()).Append(',');

        // triggered events (反重复触发保护)
        var storyEvt = GetNode<StoryEvents>("StoryEvents");
        var triggered = storyEvt.GetTriggeredEvents();
        sb.Append("\"triggeredEvents\":[");
        for (int i = 0; i < triggered.Count; i++)
        { if (i > 0) sb.Append(","); sb.Append(JsonStr(triggered[i])); }
        sb.Append("],");

        sb.Append("\"achievements\":").Append(_achMgr.SerializeProgress()).Append(',');
        AppendIronmanAwards(sb);
        sb.Append("\"liveOps\":").Append(_liveOpsSys.SerializeState()).Append(',');
        sb.Append("\"crisisEvents\":").Append(_crisisSys.SerializeState()).Append(',');

        // founder
        sb.Append("\"founder\":{");
        sb.Append($"\"name\":{JsonStr(Founder.Name)},");
        sb.Append($"\"company\":{JsonStr(Founder.CompanyName)},");
        sb.Append($"\"prog\":{Founder.Programming},\"art\":{Founder.Art},\"audio\":{Founder.Audio},");
        sb.Append($"\"net\":{Founder.Network},\"ai\":{Founder.AI},\"planning\":{Founder.Planning},\"mgmt\":{Founder.Management},");
        sb.Append($"\"trait\":{JsonStr(Founder.Trait.ToString())},\"unused\":{Founder.UnusedPoints},\"created\":{JsonBool(Founder.HasCreated)}");
        sb.Append($",\"primaryDomain\":{(int)Founder.PrimaryDomain},\"secondaryDomain1\":{(int)Founder.SecondaryDomain1},\"secondaryDomain2\":{(int)Founder.SecondaryDomain2}");
        sb.Append($",\"initialFreePoints\":{Founder.InitialFreePoints},\"initialNonGameAbilityPoints\":");
        sb.Append(JsonSerializer.Serialize(Founder.InitialNonGameAbilityPoints.OrderBy(pair => pair.Key)
            .ToDictionary(pair => (int)pair.Key, pair => pair.Value)));
        sb.Append("},");

        // loan
        sb.Append("\"loan\":{");
        sb.Append($"\"outstandingPrincipal\":true,\"principal\":{Loan.ExactPrincipal},\"rate\":{Loan.InterestRate},\"months\":{Loan.RemainingMonths},");
        sb.Append($"\"reducingBalance\":{JsonBool(Loan.ReducingBalance)},\"payment\":{Loan.MonthlyPayment},\"overdue\":{Loan.OverdueMonths},\"installments\":");
        sb.Append(JsonSerializer.Serialize(Loan.Installments));
        sb.Append(",\"levelPayments\":").Append(JsonBool(Loan.LevelPayments));
        sb.Append(",\"floatingAnnualMargin\":").Append(JsonSerializer.Serialize(Loan.FloatingAnnualMargin));
        sb.Append(",\"bankIdentity\":").Append(JsonSerializer.Serialize(Loan.BankIdentity));
        sb.Append("},");

        // corporate actions
        sb.Append("\"corpActions\":").Append(JsonSerializer.Serialize(CorpActions.Serialize()));

#if DEBUG
        Mark("rivals_and_misc");
#endif
        // Mod 存档数据
        if (_files != null) sb.Append(",\"studioDesktop\":").Append(JsonSerializer.Serialize(_files));
        sb.Append(",\"studioLegacy\":").Append(JsonSerializer.Serialize(LegacyTalents));
        WriteModSlot(sb);
        string modData = ModAPI.BuildSaveData();
        if (!string.IsNullOrEmpty(modData))
            sb.Append($",\"modData\":{{{modData}}}");

#if DEBUG
        Mark("mod_slot");
#endif
        sb.Append("}");

        if (utf8 != null)
        {
            WriteSaveChunks(sb, utf8);
            return null;
        }

        string json = sb.ToString();
#if DEBUG
        Mark("final_string");
#endif
        return json;
    }

    private static void WriteSaveChunks(System.Text.StringBuilder text, System.IO.StreamWriter writer)
    {
        foreach (var chunk in text.GetChunks())
            writer.Write(chunk.Span);
    }

    private static void FlushSaveChunks(System.Text.StringBuilder text, System.IO.StreamWriter writer)
    {
        WriteSaveChunks(text, writer);
        // Clear alone would retain the high-water allocation of a large individual section.
        text.Clear();
        if (text.Capacity > 64 * 1024) text.Capacity = 4096;
    }

    private static string JsonBool(bool v) => v ? "true" : "false";
    private static int TryGetPropInt(System.Text.Json.JsonElement je, string prop, int fallback = 0)
    {
        if (je.TryGetProperty(prop, out var val)) return val.GetInt32();
        return fallback;
    }
    private static float TryGetPropFloat(System.Text.Json.JsonElement je, string prop, float fallback = 0)
    {
        if (je.TryGetProperty(prop, out var val)) return val.GetSingle();
        return fallback;
    }
    private static string TryGetPropStr(System.Text.Json.JsonElement je, string prop, string fallback = "")
    {
        if (je.TryGetProperty(prop, out var val)) return val.GetString() ?? fallback;
        return fallback;
    }
    private static string JsonStr(string s) => JsonSerializer.Serialize(s ?? "");
    private static string JsonNum(float v) => v.ToString("F2");

    private static CareerOpening ReadSavedOpening(JsonElement root, SavedStudioClock clock, out OpeningAmount? wallet)
    {
        var opening = CareerOpening.Read(root, clock, out wallet);
        // Careers without an opening can acquire an exact wallet through the loan system.
        if (opening != null || !root.TryGetProperty("loanWallet", out var legacyWallet)) return opening;

        var header = root.TryGetProperty("meta", out var meta) ? meta : root;
        if (legacyWallet.ValueKind != JsonValueKind.String ||
            !OpeningAmount.TryRead(legacyWallet.GetString(), out var balance, true) ||
            balance.Projection != TryGetPropFloat(header, "Money", 500000))
            throw new JsonException("Invalid saved loan wallet");
        wallet = balance;
        return null;
    }

    // Use the same project reader and finance DTO as the real load, on detached values.
    // A malformed row must be rejected before a hook or live collection can be touched.
    internal static IndustryCampaignData ValidateSavePayload(JsonElement root, SavedStudioClock clock, Func<IndustryCampaignData> decodeCampaign = null, Func<TalentMarket> recruitment = null)
    {
#if DEBUG
        long mark = System.Diagnostics.Stopwatch.GetTimestamp(), allocation = GC.GetAllocatedBytesForCurrentThread();
        void SaveStep(string label)
        {
            if (!StudioSaveLibrary.MeasuringRecoveryValidation && !SaveFileIO.TraceLoadStages) return;
            Godot.GD.Print($"SAVE PART {label} ms={System.Diagnostics.Stopwatch.GetElapsedTime(mark).TotalMilliseconds:F1} MiB={(GC.GetAllocatedBytesForCurrentThread()-allocation)/1048576d:F1}");
            mark = System.Diagnostics.Stopwatch.GetTimestamp();
            allocation = GC.GetAllocatedBytesForCurrentThread();
        }
#endif
        SaveFileIO.ReadFormatVersion(root);
        using var validationDraws = new IndustryReplay.Detached(0);
        var vendorSlots = new Dictionary<(CommissionService, int), string>();
        void CheckProject(JsonElement row, bool active = false)
        {
            if (!row.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String)
                throw new JsonException("Expected a project name");
            if (!row.TryGetProperty("log", out var log) || log.ValueKind != JsonValueKind.Array)
                throw new JsonException("Expected a project log");
            var project = DeserializeProj(row);
            ValidateCommissionOrders(project, clock.Month, vendorSlots, active);
            ValidateCatalogueProject(project, clock.Month);
        }
        void CheckList(string key)
        {
            if (root.TryGetProperty(key, out var rows))
                foreach (var row in rows.EnumerateArray()) CheckProject(row, active: key == "projects");
        }
        _ = ReadSavedTechAvailability(root, clock);
        _ = ReadMonthlyInboxSnapshot(root);
        var opening = ReadSavedOpening(root, clock, out _);
        var start = opening?.Snapshot;
        int serviceJobs = 0;
        void CheckOpeningService(OutsourceTask task, bool signed)
        {
            if (task.OpeningService == null) return;
            string error = signed ? "Invalid signed opening service" : "Invalid opening service offer";
            // Pre-opening saves use ordinary contracts. An opening service must match its saved terms.
            if (start == null) throw new JsonException(error + ": missing opening snapshot");
            if (task.Accepted != signed || !ValidOpeningWork(task, start, opening.Region) || ++serviceJobs > 1)
                throw new JsonException(error);
        }
        var openOffers = ReadOpenContractOffers(root);
        foreach (var offer in openOffers) CheckOpeningService(offer, signed: false);
        int scrollingJobs = openOffers.Count(task => task.GarageScrolling);
        int physicsJobs = openOffers.Count(task => task.PhysicsBrief);
        ReadModSlot(root, clock.Calendar.IsIndustry, clock.Month);
        ReadStudioInbox(root);
        ReadDebtSave(root);
        ReadFanSave(root);
        CompetitorAI.ReadNews(root);
        RivalProductResearchState.Read(root, clock.Month);
        if (root.TryGetProperty("languageResearch", out var languageResearch))
            LanguageResearchPortfolio.ValidateSave(languageResearch.GetRawText());
        if (!clock.Calendar.IsIndustry) ReadLocalAutomation(root);
        ReadTutorialSave(root);
        ReadFounderSave(root);
        ReadTriggeredEvents(root);
        ServerManager.ReadSave(root);
        LiveOpsSystem.ValidateSave(root);
        CrisisEventTree.ValidateSave(root);
        GameDevManager.ValidateReleaseLinks(root);
        ReadTechSave(root);
        if (root.TryGetProperty("corpActions", out var actions)) CorporateActions.Deserialize(actions);
        if (root.TryGetProperty("employees", out var employees))
            foreach (var employee in employees.EnumerateArray()) DeserializeEmp(employee);
        bool hasEngines = root.TryGetProperty("engines", out var engines) && engines.GetArrayLength() > 0;
        if (hasEngines)
            foreach (var engine in engines.EnumerateArray()) DeserializeEngine(engine, firstEngine: false);
        else if (root.TryGetProperty("techs", out var legacyTechs)) ApplyLegacyEngineBusiness(legacyTechs, new GameEngine());
        if (root.TryGetProperty("competitors", out var competitors))
            foreach (var competitor in competitors.EnumerateArray()) DeserializeStudio(competitor);
        CheckList("projects");
        CheckList("completed");
        if (root.TryGetProperty("teams", out var teams))
            foreach (var team in teams.EnumerateArray())
            {
                if (team.TryGetProperty("project", out var project) && project.ValueKind != JsonValueKind.Null)
                    CheckProject(project);
                if (ReadTeamSave(team).Team.CurrentContract?.DeliveryTask is {} delivery)
                {
                    CheckOpeningService(delivery, signed: true);
                    if (delivery.GarageScrolling) scrollingJobs++;
                    if (delivery.PhysicsBrief) physicsJobs++;
                    if ((delivery.PhysicsBrief || delivery.GarageScrolling) && !delivery.Accepted)
                        throw new JsonException("Unaccepted signed industry commission");
                }
            }
        if (root.TryGetProperty("recordShop", out var records)) ReadRecordShop(records);
        _ = FounderLegacy.Read(root, clock.Month);
        CardSystem.ValidateSave(root);
        StudioDNA.ValidateSave(root);
        BrandSystem.ValidateSave(root);
        _ = TechManager.ReadTeamResearchOrders(root, clock.Month);
#if DEBUG
        SaveStep("header");
#endif
        _ = ReadRecruitment(root, recruitment);
#if DEBUG
        SaveStep("recruitment");
#endif
        EmployeeManager.ReadDepartures(root);
        _ = StudioLegacy.Read(root);
        int month = clock.Month;
        var decodedPayload = decodeCampaign?.Invoke();
#if DEBUG
        SaveStep("decode");
#endif
        var industry = ReadIndustryCampaign(root, month, clock.Calendar.IsIndustry, clock.Calendar.StartYear, decodedPayload);
#if DEBUG
        SaveStep("industry");
#endif
        if (!clock.Calendar.IsIndustry && root.TryGetProperty("talentHr", out var talentHr))
            industry.Hr = talentHr.Deserialize<TalentCompanyHr>() ?? throw new JsonException("Null talent HR state");
        industry.Technology.HistoryOffset = clock.Calendar.IsIndustry ? clock.Calendar.HistoryMonth(0) : 0;
        industry.Technology.ValidateHistoricalStart();
        industry.LoadedSimulation = ReadReplaySnapshot(root);
#if DEBUG
        SaveStep("tail.replay");
#endif
        industry.WorldTechnology = ReadWorldTechnology(root, industry, clock);
        RestoreInternetState(root, clock, opening, industry);
#if DEBUG
        SaveStep("tail.world");
#endif
        if (clock.Calendar.IsIndustry) ValidateIndustryLifecycle(industry, month);
#if DEBUG
        SaveStep("tail.lifecycle");
#endif
        ValidateOfficeSave(root, industry, month);
        ReadWorkplace(root, month);
        ValidateComputerSave(root, industry, clock);
#if DEBUG
        SaveStep("tail.office");
#endif
        industry.GarageContracts.ScrollingUnlocked = false;
        industry.PhysicsBriefDelivered = false;
        if (root.TryGetProperty("industryCampaign", out var campaign) && campaign.TryGetProperty("Replay", out var replay) && replay.ValueKind == JsonValueKind.Null)
            throw new JsonException("Null campaign replay state");
        if (scrollingJobs > 0 && (scrollingJobs != 1 ||
            !clock.Calendar.IsIndustry || month < ScrollingOfferMonth))
            throw new JsonException("Invalid ownership of garage scrolling commission");
        if (physicsJobs > 0 && (physicsJobs != 1 || !clock.Calendar.IsIndustry))
            throw new JsonException("Invalid ownership of physics commission");
        ReadConsoleCycle(root, month);
        ReadSolvency(root, month);
        ValidateDmPlayerBankSave(ReadStudioLoan(root), industry.Kernel.DynamicMarket.Enterprise?.Risk, month);
        ValidateDmRivalBankSave(industry, month);
        ValidateDmRivalIncomeTaxSave(industry, month);
#if DEBUG
        SaveStep("tail.banktax");
#endif
        ValidateBusiness(root, clock);
        if (root.TryGetProperty("studioFinance", out var finance)) finance.Deserialize<StudioFinance>();
#if DEBUG
        SaveStep("remaining");
#endif
#if DEBUG
        SaveStep("return");
#endif
        return industry;
    }

    private sealed record TutorialSave(bool Completed, int Step, bool Suspended, bool? Delivered, bool PageGuides, IEnumerable<string> SeenPages);

    private static TutorialSave ReadTutorialSave(JsonElement root)
    {
        if (!root.TryGetProperty("tutorial", out var tutorial) || tutorial.ValueKind != JsonValueKind.Object) return null;
        bool completed = tutorial.TryGetProperty("Completed", out var done) && done.GetBoolean();
        bool? delivered = tutorial.TryGetProperty("FirstContractDelivered", out var value) ? value.ValueKind == JsonValueKind.True : null;
        bool hasPagePreference = tutorial.TryGetProperty("PageGuidesEnabled", out var enabled);
        bool hasPages = tutorial.TryGetProperty("SeenPages", out var pages) && pages.ValueKind == JsonValueKind.Array;
        IEnumerable<string> seen = hasPages ? pages.EnumerateArray().Where(page => page.ValueKind == JsonValueKind.String)
            .Select(page => page.GetString()).ToArray() : hasPagePreference ? Array.Empty<string>() : GlobalSettings.SeenWindowGuides;
        return new(completed, TryGetPropInt(tutorial, "CurrentStep", -1),
            tutorial.TryGetProperty("Suspended", out var suspended) && suspended.ValueKind == JsonValueKind.True, delivered,
            hasPagePreference ? enabled.ValueKind != JsonValueKind.False : hasPages || GlobalSettings.WindowGuidesEnabled, seen);
    }

    private static FounderProfile ReadFounderSave(JsonElement root)
    {
        if (!root.TryGetProperty("founder", out var founder)) return null;
        var data = new Dictionary<string, object>
        {
            ["name"] = TryGetPropStr(founder, "name", DeskText("founder_default")),
            ["company"] = TryGetPropStr(founder, "company", DeskText("studio_default")),
            ["programming"] = TryGetPropInt(founder, "prog", 3),
            ["art"] = TryGetPropInt(founder, "art", 2),
            ["audio"] = TryGetPropInt(founder, "audio", 1),
            ["network"] = TryGetPropInt(founder, "net", 1),
            ["ai"] = TryGetPropInt(founder, "ai", 1),
            ["planning"] = TryGetPropInt(founder, "planning"),
            ["management"] = TryGetPropInt(founder, "mgmt", 2),
            ["trait"] = TryGetPropStr(founder, "trait", "Balanced"),
            ["unused"] = TryGetPropInt(founder, "unused"),
            ["created"] = founder.TryGetProperty("created", out var created) && created.GetBoolean()
        };
        foreach (string key in new[] { "primaryDomain", "secondaryDomain1", "secondaryDomain2", "initialFreePoints" })
            if (founder.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number))
                data[key] = number;
        if (founder.TryGetProperty("initialNonGameAbilityPoints", out var allocations) && allocations.ValueKind == JsonValueKind.Object)
        {
            var points = new Dictionary<TalentAbility, int>();
            foreach (var entry in allocations.EnumerateObject())
                if (int.TryParse(entry.Name, out int ability) && entry.Value.ValueKind == JsonValueKind.Number && entry.Value.TryGetInt32(out int amount))
                    points[(TalentAbility)ability] = amount;
            data["initialNonGameAbilityPoints"] = points;
        }
        // The profile describes opening allocations; the loaded employee already has their current abilities.
        return FounderProfile.Deserialize(data);
    }

    private static List<string> ReadTriggeredEvents(JsonElement root) => root.TryGetProperty("triggeredEvents", out var events)
        ? events.EnumerateArray().Select(item => item.GetString()).ToList() : new();

    private static (float Debt, float Repair, bool Crashed, int Recovery, bool Crunch) ReadDebtSave(JsonElement root)
    {
        if (!root.TryGetProperty("debt", out var debt)) return default;
        return (TryGetPropFloat(debt, "EngineIterationDebt"), TryGetPropFloat(debt, "iterationRepair"),
            debt.TryGetProperty("HasCrashed", out var crashed) && crashed.GetBoolean(),
            TryGetPropInt(debt, "CrashRecoveryMonths"), debt.TryGetProperty("CrunchMode", out var crunch) && crunch.GetBoolean());
    }

    private static (int Casual, int Diehard, float Cooldown) ReadFanSave(JsonElement root)
    {
        if (!root.TryGetProperty("fans", out var fans)) return default;
        return (fans.GetProperty("Casual").GetInt32(), fans.GetProperty("Diehard").GetInt32(), fans.GetProperty("Cooldown").GetSingle());
    }

    private static (int Current, int Next, int Cost, bool CurrentKit, bool NextKit, int Remaining, int SwitchMonth)
        ReadConsoleCycle(JsonElement root, int month)
    {
        // Legacy saves never recorded a console transition or an advance kit purchase.
        if (!root.TryGetProperty("consoleCycle", out var cycle)) return (1, 2, 8000, true, false, Math.Max(1, 72 - month), 0);
        return (cycle.GetProperty("currentGen").GetInt32(), cycle.GetProperty("nextGen").GetInt32(),
            cycle.GetProperty("cost").GetInt32(), cycle.GetProperty("currentKit").GetBoolean(), cycle.GetProperty("nextKit").GetBoolean(),
            cycle.GetProperty("monthsLeft").GetInt32(), cycle.GetProperty("switchMonth").GetInt32());
    }

    private static OutsourceTask[] ReadOpenContractOffers(JsonElement root)
    {
        // Earlier slots recorded accepted jobs on their teams, but had no public offer board.
        if (!root.TryGetProperty("outsourceOffers", out var offers)) return [];
        var tasks = offers.Deserialize<OutsourceTask[]>(OutsourceTask.SaveOptions);
        if (tasks == null || tasks.Length > OpenOfferLimit || tasks.Count(task => task?.GarageScrolling == true) > 1 ||
            tasks.Any(task => task == null || task.Accepted ||
            string.IsNullOrWhiteSpace(task.Name) || task.Duration <= 0 || task.Remaining <= 0 ||
            !float.IsFinite(task.Reward) || task.Reward <= 0 || !Enum.IsDefined(task.RequiredSkill) ||
            task.GarageScrolling && !ValidGarageScrollingOffer(task)))
            throw new JsonException("Invalid open contract offer board");
        return tasks;
    }

    private bool LoadGame() => LoadGame(SavePath);
    private bool LoadGame(string path, bool careerBoot = false)
    {
        if (!careerBoot && StudioSaveLibrary.IsIronmanPath(path)) return false;
        if (GlobalSettings.MultiplayerCareerSaves && (StudioMultiplayer.Instance is not { IsHost: true, State.Phase: StudioMatchPhase.Office } || OfficeLedger != null)) return false;
        if (_careerQuitting || _careerDeleteInProgress || _closingMonth || _savingGame || IsIronmanCareer) return false;
        if (_commandCareerLoading || _commandMutationRunning) return false;
        _commandCareerLoading = true;
        _dmUnitPublishedViews = null;
        CommandLoadGeneration++;
        bool previousCheats = CareerCheatsUsed, restoringWorld = false;
        bool previousHistorical = IsHistoricalOpening;
        string previousSource = _careerLoadSource;
        string previousActivePath = StudioSaveLibrary.ActivePath;
        try
        {
            StudioSaveLibrary.DrainRecoveryWrites();
            var recovered = StudioSaveLibrary.IsIronmanPath(path)
                ? IronmanJournal.Recover(StudioSaveLibrary.FullPath(path), measure: true) : null;
            using var doc = recovered != null ? JsonDocument.Parse(recovered.Json) : null;
            SavedStudioClock clock = default;
            IndustryCampaignData industry = null;
            // A menu-prepared handle has already completed the full read and semantic validation on this thread.
            // It is one-shot and fingerprint checked; fall back to a fresh validated read when absent or stale.
            using var streamed = recovered == null ? MenuManager.TakePreparedLoad(path, out clock, out industry) ?? SaveFileIO.ReadForLoad(path, out clock, out industry, splitRecruitment: true) : null;
            var d = streamed != null ? streamed.RootElement : SaveFileIO.LoadRoot(doc.RootElement, out clock, out industry);
            bool loadedCheats = ReadCareerCheats(d);
            using var acquisitionCheckpoint = ReadNewerPlayerAcquisitionCheckpoint(d, industry);
            if (acquisitionCheckpoint != null)
            {
                d = SaveFileIO.LoadRoot(acquisitionCheckpoint.RootElement, out clock, out industry);
                loadedCheats |= ReadCareerCheats(d);
            }
            var localAutomation = clock.Calendar.IsIndustry ? new AutomationState() : ReadLocalAutomation(d);
            if (industry.NetworkCareer != null && (!GlobalSettings.MultiplayerCareerSaves || StudioMultiplayer.Instance is not { IsHost: true, State.Phase: StudioMatchPhase.Office })) return false;
            if (clock.Calendar.IsIndustry && industry.Kernel.DynamicMarket.Version != DmCoreState.CurrentVersion)
            {
                using var original = acquisitionCheckpoint == null ? streamed?.ReadOriginal() : null;
                DmUnitIntegrationMigration.Upgrade(acquisitionCheckpoint?.RootElement ?? original?.RootElement ??
                    doc?.RootElement ?? streamed.OriginalRoot, clock, industry.Kernel);
            }
            RestoreIronmanCareer(path, d, recovered);
            var opening = ReadSavedOpening(d, clock, out var wallet);
            var techAvailability = industry.AnnualHistory != null && !d.TryGetProperty(TechAvailabilitySave.Key, out _)
                ? NewAnnualTechnologyAvailability(clock.Calendar.YearAt(clock.Month), clock.Month)
                : ReadSavedTechAvailability(d, clock);
            if (clock.Calendar.IsIndustry) RestoreAnnualTechnologyAvailability(techAvailability, industry.AnnualHistory);
            if (clock.Calendar.IsIndustry && industry.AnnualHistory == null) techAvailability.SeedHistoricalLanguageTraining();
            if (clock.Calendar.IsIndustry) industry.Replay ??= IndustryReplay.Migrate(d);
            using var restoreDraws = new IndustryReplay.Detached((industry.Replay?.Seed ?? 0) ^ 0x7273746f7265UL);
            ModAPI.FireHooks(ModAPI.GameHook.OnLoadGame);

            restoringWorld = true;
            CareerCheatsUsed = loadedCheats;
            IsHistoricalOpening = clock.Calendar.IsIndustry && industry.AnnualHistory == null;
            ResetCommandControl();
            _opening = opening;
            OpeningAchievementsAllowed = _opening?.Custom != true;
            _res.RestoreOpeningWallet(null);
            _campusRegion = HomeRegion;
            // meta
            (_calendar, GameMonth, MonthProgress, _settledBusinessDays) = clock;
            bool hasMeta = d.TryGetProperty("meta", out var meta);
            if (HasIndustryCampaign && !GlobalSettings.MultiplayerCareerSaves)
                _industryClock.RestoreFraction(hasMeta && meta.TryGetProperty("IndustryMonthFraction", out var fraction) &&
                    fraction.ValueKind == JsonValueKind.Number && fraction.TryGetDouble(out var savedFraction) ? savedFraction : 0);
            RestoreCareerDifficulty(meta);
            if (hasMeta)
            {
                _empMgr.LastWorkMonth = TryGetPropInt(meta, "lastWorkMonth", GameMonth);
                _res.Money = TryGetPropFloat(meta, "Money", 500000);
                _res.Inspiration = TryGetPropFloat(meta, "Inspiration", 30);
                float techDebtVal = TryGetPropFloat(meta, "TechDebt", 0);
                if (_res != null) _res.TechDebt = techDebtVal;
            }
            _res.RestoreOpeningWallet(wallet);
            ResetIndoorStudios();
            LoadWorkplace(d);
            // These identity guards cannot match a deserialized career. Do not retain the old graph until the next lookup.
            _rivalLeaseDelivery = null;
            _rivalLeaseCampaign = null;
            _researchNotesCareer = null;
            _campusComfort = default;
            _monthPrefetchCareer = null;
            _scannedAlertCampaign = null;
            _railAdvisorDismissedCampaign = null;
#if DEBUG
            _researchLeaderCareer = null;
#endif
            Industry = industry;
            _localAutomation = localAutomation;
            techAvailability.CopyDeploymentBindingsFrom(TechAvailability);
            TechAvailability = techAvailability;
            if (d.TryGetProperty("languageResearch", out var languageResearch))
                LanguageResearch.LoadJson(languageResearch.GetRawText());
            else _languageResearch?.LoadJson("[]");
            if (HasIndustryCampaign && AnnualHistory is { } history) RestoreAnnualOpeningLanguagePortfolio(history);
            B06RestoreLanguageTitles();
            _legacySys.Restore(FounderLegacy.Read(d, GameMonth));
            _cardSystem.RestoreState(d, GameMonth);
            RestoreStudioSocial(d);
            // tutorial
            ResetTutorialOverlaysForLoad();
            _tutorialMgr.SeenPages.Clear();
            _tutorialMgr.PageGuidesEnabled = true;
            if (ReadTutorialSave(d) is { } tutorial)
            {
                if (tutorial.Delivered is bool delivered) _tutorialMgr.RestoreProgress(tutorial.Step, tutorial.Completed, delivered, tutorial.Suspended);
                else _tutorialMgr.LoadProgress(tutorial.Step, tutorial.Completed);
                _tutorialMgr.PageGuidesEnabled = tutorial.PageGuides;
                _tutorialMgr.SeenPages.UnionWith(tutorial.SeenPages);
                _tutorialOfferPending = !tutorial.Completed && _tutorialMgr.CurrentStepIndex < 0;
            // Restoring a lesson never changes the saved player clock intent.
            }
            else
            {
                _tutorialMgr.LoadProgress(-1, true);
                _tutorialOfferPending = false;
            }
            // debt
            var debt = ReadDebtSave(d);
            _techMgr.IterationDebt.Restore(debt.Debt, debt.Repair);
            _debtMgr.CrashRecoveryMonths = Math.Clamp(debt.Recovery, 0, 3);
            _debtMgr.HasCrashed = debt.Crashed || _debtMgr.CrashRecoveryMonths > 0;
            _debtMgr.CrunchMode = debt.Crunch;
            _debtMgr.LastCrunchMonth = -1;
            _debtMgr.ActiveCrunchMonths = 0;
            (_fanMgr.CasualFans, _fanMgr.DiehardFans, _fanMgr.FanEventCooldown) = ReadFanSave(d);
            // room
            _roomMgr.CurrentTier = HouseTier.Garage;
            _roomMgr.PurchasedBonusRooms.Clear();
            if (d.TryGetProperty("room", out var room) && room.ValueKind == JsonValueKind.Object)
            {
                if (room.TryGetProperty("Tier", out var tier) && tier.ValueKind == JsonValueKind.Number && tier.TryGetInt32(out var level) && HouseData.Data.ContainsKey((HouseTier)level))
                    _roomMgr.CurrentTier = (HouseTier)level;
                if (room.TryGetProperty("BonusRooms", out var legacyRooms) && legacyRooms.ValueKind == JsonValueKind.Array)
                    foreach (var b in legacyRooms.EnumerateArray())
                        if (b.ValueKind == JsonValueKind.Number && b.TryGetInt32(out var id) && BonusRoomData.Data.ContainsKey((BonusRoom)id))
                            _roomMgr.PurchasedBonusRooms.Add((BonusRoom)id);
            }
            _computers=null;
            // Missing marker identifies the original spacious layout, even at Garage tier.
            _roomMgr.InStarterGarage = _roomMgr.CurrentTier == HouseTier.Garage && room.ValueKind == JsonValueKind.Object &&
                room.TryGetProperty("StarterGarage", out var starterGarage) && starterGarage.ValueKind == JsonValueKind.True;
            _roomMgr.StudioExpansionPurchased = room.ValueKind == JsonValueKind.Object && room.TryGetProperty("StudioExpansionPurchased", out var expansionPurchased) && expansionPurchased.ValueKind == JsonValueKind.True;
            _roomMgr.ActiveCampusPreset = RoomManager.ReadCampusPreset(room);
            _roomMgr.RestoreFurniture(room);
            _roomMgr.ConsumeLegacyStudioTiles();
            (_currentConsoleGen, _nextConsoleGen, _consoleKitCost, _hasDevKitCurrent, _hasDevKitNext,
                _monthsUntilNextConsole, ConsoleSwitchMonth) = ReadConsoleCycle(d, GameMonth);
            MigrateConsoleSdk();
            // server
            _serverMgr.RestoreState(d);
            LegacyTalents = StudioLegacy.Read(d);
            // employees
            _empMgr.RestoreDepartures(d);
            _empMgr.Employees.Clear();
            var loadedEmpIds = new HashSet<int>();
            _loadedEmployeeRoster = d.TryGetProperty("employees", out var emps) && emps.ValueKind == JsonValueKind.Array;
            if (_loadedEmployeeRoster)
                foreach (var e in emps.EnumerateArray())
                {
                    var emp = DeserializeEmp(e);
                    emp.EnsureCareerAge(GameMonth);
                    if (loadedEmpIds.Add(emp.Id))
                        _empMgr.Employees.Add(emp);
                }

            // projects & completed
            _devMgr.Projects.Clear();
            if (d.TryGetProperty("projects", out var projs))
                foreach (var p in projs.EnumerateArray())
                    _devMgr.Projects.Add(DeserializeProj(p));
            _devMgr.CompletedProjects.Clear();
            _devMgr.InvalidateAudienceProfile();
            if (d.TryGetProperty("completed", out var comps))
                foreach (var p in comps.EnumerateArray())
                    _devMgr.CompletedProjects.Add(DeserializeProj(p));

            if (d.TryGetProperty("projectLinks", out var projectLinks))
            {
                _devMgr.RestoreReleaseLinks(projectLinks);
                _devMgr.RecoverInterruptedReleases();
            }
            foreach (var released in _devMgr.CompletedProjects)
                if (released.PublishedReviewScore == null && StudioAudience.Counts(released))
                    released.PublishedReviewScore = released.ReleaseReviewScore;
            RestoreStudioFinance(d);
            _dnaSys.RestoreState(d, _devMgr.CompletedProjects);
            _brandSys.RestoreState(d, _devMgr.CompletedProjects);
            _files = StudioFiles.Load(d);
            _desktopLoaded = true;

            // teams (after employees)
            OutsourceTaskPool.Clear();
            OutsourceTaskPool.AddRange(ReadOpenContractOffers(d));
            _teamMgr.Teams.Clear();
            bool hasSavedTeams = d.TryGetProperty("teams", out var teams);
            if (hasSavedTeams)
            {
                var unassigned = _empMgr.Employees.ToDictionary(employee => employee.Id);
                foreach (var t in teams.EnumerateArray())
                    _teamMgr.Teams.Add(DeserializeTeam(t, unassigned));
            }

            // techs
            var techs = ReadTechSave(d);
            _techMgr.ResearchProgress.Clear();
            foreach (var (id, progress) in techs.Progress) _techMgr.ResearchProgress[id] = progress;
            _techMgr.EngineOpenForLicense = techs.EngineOpen;
            _techMgr.RestoreTeamResearchOrders(TechManager.ReadTeamResearchOrders(d, GameMonth), _teamMgr.Teams);

            // engines
            Engines.Clear();
            if (d.TryGetProperty("engines", out var engArr))
            {
                var legacyEngines = new List<GameEngine>();
                foreach (var saved in engArr.EnumerateArray())
                {
                    var engine = DeserializeEngine(saved, Engines.Count == 0);
                    Engines.Add(engine);
                    if (!engine.IsDeveloping) continue;
                    if (!saved.TryGetProperty("devTeamIndex", out var index)) legacyEngines.Add(engine);
                    else if (index.ValueKind == JsonValueKind.Number && index.TryGetInt32(out int i) &&
                        i >= 0 && i < _teamMgr.Teams.Count && IsEngineTeam(_teamMgr.Teams[i]) &&
                        !Engines.Any(other => other.DevTeam == _teamMgr.Teams[i]))
                        engine.DevTeam = _teamMgr.Teams[i];
                }
                // Old saves recorded the team's task but lacked the link to an individual engine.
                foreach (var engine in legacyEngines)
                    engine.DevTeam = _teamMgr.Teams.FirstOrDefault(team => team.Task == TeamTask.DevelopEngine &&
                        IsEngineTeam(team) && !Engines.Any(other => other.DevTeam == team));
            }
            if (Engines.Count == 0)
            {
                // 兼容旧存档：从 techs 中读取引擎商业数据回填到默认引擎
                var starter = new GameEngine
                {
                    Name = Loc.Tr("devmenu.starter_engine"),
                    IsStarterEngine = true,
                    AppliedTechs = _techMgr.AcquiredStudioTechIds().ToList()
                };
                starter.UpdateCapabilities();
                starter.DerivePerks();
                if (d.TryGetProperty("techs", out var legacyTechs)) ApplyLegacyEngineBusiness(legacyTechs, starter);
                Engines.Add(starter);
            }

            for (int slot = 0; slot < Engines.Count; slot++) RegisterEngineTechnicalRelease(Engines[slot], slot);

            // Infer only for old rows that omitted the marker. An explicit null records unknown provenance.
            foreach (var project in _devMgr.Projects.Concat(_devMgr.CompletedProjects)
                .Concat(_teamMgr.Teams.Select(t => t.CurrentProject)).OfType<GameProject>())
            {
                if (!project.NeedsLegacyStarterEngineInference) continue;
                project.NeedsLegacyStarterEngineInference = false;
                var matches = string.IsNullOrEmpty(project.EngineName) ? Engines
                    : Engines.Where(e => e.Name == project.EngineName).ToList();
                project.UsedStarterEngine = matches.Count == 1 && matches[0] is { IsStarterEngine: true, Generation: 1 };
            }

            // competitors
            _competitor.Studios.Clear();
            if (d.TryGetProperty("competitors", out var comp))
                foreach (var s in comp.EnumerateArray())
                {
                    var studio = DeserializeStudio(s);
                    if (studio.License is { Generation: 0 } legacy && Engines.ElementAtOrDefault(legacy.EngineSlot) is { } published)
                        studio.License = legacy with { Generation = published.Generation };
                    _competitor.Studios.Add(studio);
                }
            foreach (var studio in _competitor.Studios)
            {
                // Old saves identify owners but lack a price or term. Preserve their right to use the engine.
                if (studio.HasPlayerEngine && studio.License == null && Engines.Count > 0)
                    studio.License = new(0, EngineBizModel.Buyout, 0, 0, GameMonth);
                if (studio.License is { } contract && (contract.EngineSlot < 0 || contract.EngineSlot >= Engines.Count))
                    studio.License = null;
                studio.HasPlayerEngine = studio.License != null;
            }
            _competitor.RestorePipeline(d, GameMonth);
            RestoreRivalProductResearch(d);
            _competitor.RestoreNews(d);
            RestoreReplaySnapshot(industry.LoadedSimulation);

            _recruitment = ReadRecruitment(d, acquisitionCheckpoint == null ? streamed?.DecodeRecruitment : null);
            _rivalTalentDemand.Clear();
            _automaticTalentDemand.Clear();
            _empMgr.RestoreTalentDraft(0, Array.Empty<Employee>());
            RestoreBusiness(d);
            RestoreRailHistory(d);
            RestoreStudioInbox(d);
            // Rebuild live black swan choices only after the inbox clears old entries
            // and loads the saved creation months for regenerated actions.
            if (ReplayStreams != null) BlackSwanManager.RestoreReplay(this, industry.LoadedSimulation?.Swans);
            industry.LoadedSimulation = null;
            RestoreMonthlyInbox(d);
            RestoreMonthDispatches();

            // triggered events
            var events = ReadTriggeredEvents(d);
            GetNode<StoryEvents>("StoryEvents").SetTriggeredEvents(events);
            _achMgr.RestoreProgress(d);
            _liveOpsSys.RestoreState(d, events.Contains("ddos"));

            // founder
            if (ReadFounderSave(d) is { } savedFounder)
            {
                Founder = savedFounder;
                var veteran = _empMgr.Employees.FirstOrDefault(e => e.IsFounder);
                // The employee row owns the saved roster name. Older unnamed rows
                // can still recover the name recorded by the founder profile.
                if (veteran != null && string.IsNullOrWhiteSpace(veteran.Name) &&
                    Founder.HasCreated && !string.IsNullOrWhiteSpace(Founder.Name))
                    veteran.Name = Founder.Name;
                if (veteran?.ImportedFiveLevelSkills == true)
                {
                    int[] picked = { Founder.Programming, Founder.Art, Founder.Audio, Founder.Network, Founder.AI };
                    for (int i = 0; i < picked.Length; i++)
                    {
                        var skill = (SkillType)i;
                        int oldLevel = veteran.GetSkillLevel(skill) / 2;
                        int trained = Math.Max(0, oldLevel - Math.Clamp(picked[i], 1, 5));
                        veteran.SetSkill(skill, picked[i] + 2 * trained);
                    }
                }
            }

            if (_empMgr.Employees.FirstOrDefault(e => e.IsFounder) is { } founderEmployee)
                SeedFounderManagement(founderEmployee, Founder.Management, preserveGrowth: true);

            // Only the dedicated acquisition checkpoint proves this empty roster was saved during a restart.
            bool missingAcquisitionTeam = _teamMgr.Teams.Count == 0 &&
                (acquisitionCheckpoint != null || StudioSaveLibrary.B10IsAcquisitionCheckpoint(path)) &&
                industry.Acquisition is { Pending: null, Ended: false, Region: not null } &&
                industry.Acquisition.History.Count > 0 && _roomMgr.InStarterGarage &&
                _empMgr.Employees.Count == 1 && _devMgr.Projects.Count == 0 && _devMgr.CompletedProjects.Count == 0;
            if (!hasSavedTeams || missingAcquisitionTeam) _teamMgr.InitStartingTeam();

            Loan = ReadStudioLoan(d);

            // corporate actions
            CorpActions = d.TryGetProperty("corpActions", out var corpEl) ? CorporateActions.Deserialize(corpEl) : new CorporateActions();
            if (!HasIndustryCampaign) CorpActions.Init(this, _competitor);

            // Rebuild house & employees
            GD.Print($"[LOAD] Replaying house tier={_roomMgr.CurrentTier}");
            _roomMgr.ReplayHouse(_roomMgr.CurrentTier);
            RestoreIndoorStudios(room);
            FinishWorkplaceLoad();
            RestoreComputers(d);
            if (StudioModules.Count != 0) RefreshWorkplaceRoster();

            // Mod 存档数据加载
            RestoreModSlot(d);

            _achMgr.ReconcileReleasedHistory();
            RestoreRecordShop(d);
            _victoryMgr.Restore(d);
            if (AcquisitionCareerStopped || DuePlayerAcquisition) Paused = true;
            // Industry migration uses the restored ownership and takeover records.
            if (HasIndustryCampaign) CorpActions.Init(this, _competitor, restoringSave: true);
            RestoreSolvency(d);
            if (HasIndustryCampaign && Industry.F22PlayerLiquidation is { Settled: true })
                Callable.From(ShowGameOver).CallDeferred();
            if (HasIndustryCampaign && Acquisition.Ended)
                Callable.From(ShowClosedAcquisitionNotice).CallDeferred();
            _crisisSys.RestoreState(d);
            RestoreStaffRetention();
            RefreshIndustryCrisisOffers();
            GetNode<StoryEvents>("StoryEvents").RestoreGroupRaises(_restoredEventMonths);
            _emergencyContractQuote = d.TryGetProperty("meta", out var emergencyMeta) ? TryGetPropFloat(emergencyMeta, "emergencyContractQuote") : 0;
            if (_restoredEventMonths.TryGetValue(EmergencyContractKey, out int offeredMonth)) {
                _lastEmergencyOfferMonth = offeredMonth;
                QueueEmergencyContract(offeredMonth);
            } else {
                _lastEmergencyOfferMonth = d.TryGetProperty("meta",out var savedMeta) ? TryGetPropInt(savedMeta,"lastEmergencyOfferMonth") : 0;
            }
            RestoreSocialNotices();
            CallCorporateDlc("restore_slot");
            RestoreExpansionProgress();
            _modBridge?.RestoreExtensionSlots();
            _teamMgr.RestorePlanningRosters();
            RefreshRetirementDecisions();
            CheckFounderRetirementSuccession();
            if (_tutorialMgr.Active && _tutorialMgr.Current == TutorialManager.Chapter.Contract)
                _tutorialMgr.RecheckCondition();
            if (IsIronmanCareer) GlobalSettings.InitializeCareerDifficulty(GlobalSettings.Difficulty.Hard);
            // Reattach saved choices only after the save extensions have rebound team projects.
            _devMgr.RestoreMarketingOffers();
            RestoreSavedSprintPlanning();
#if DEBUG
            if (SteamManager.QaIsolationActive) CommandQaBeforeLoadCommit?.Invoke();
#endif
            GlobalSettings.RememberPlayedSave(path, loaded: true);
            _careerLoadSource = path;
            _careerRestoreIncomplete = false;
            // The restored world is complete. A failure in acquisition settlement
            // must leave the loaded career available for its normal retry flow.
            try { CompleteDuePlayerAcquisition(); }
            catch (Exception ex) { GD.PushWarning($"[LOAD] Pending acquisition: {ex.Message}"); }
            GD.Print($"[LOAD] Complete - Month={GameMonth} Money={_res.Money} Debt={_res.TechDebt}");
            RefreshCommittedDmUnitViews();
            return true;
        }
        catch (Exception ex)
        {
            _dmUnitPublishedViews = null;
            CareerCheatsUsed = previousCheats;
            IsHistoricalOpening = previousHistorical;
            _careerLoadSource = previousSource;
            StudioSaveLibrary.ActivePath = previousActivePath;
            // A failed load may already have replaced live models. Do not write that
            // mixed state into the previous slot or award achievements from it.
            _careerRestoreIncomplete |= restoringWorld;
            GD.PrintErr($"[LOAD] {path}: {ex.Message}");
            return false;
        }
        finally { _commandCareerLoading = false; }
    }

    // ══════════════════ JSON 读写 ══════════════════
    private static void WriteJson(string path, object data)
    {
        using var f = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        if (f != null) f.StoreString(JsonSerializer.Serialize(data));
    }

    private static JsonElement? ReadJson(string path)
    {
        if (!FileAccess.FileExists(path)) return null;
        using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (f == null) return null;
        try { return JsonDocument.Parse(f.GetAsText()).RootElement; }
        catch { return null; }
    }

    // ══════════════════ 员工 ══════════════════
    private static string SerializeEmp(Employee e)
    {
        var s = new System.Text.StringBuilder();
        s.Append("{");
        s.Append($"\"name\":{JsonStr(e.Name)},\"id\":{e.Id},\"salary\":{e.Salary}");
        s.Append($",\"careerRole\":{(int)e.Profession},\"careerTarget\":{(int?)e.CareerTarget ?? -1}");
        s.Append(FormattableString.Invariant($",\"ambition\":{e.Ambition},\"loyalty\":{e.Loyalty}"));
        AppendStaffEmployeeState(s, e);
        if (e.LastLoyaltyCause != null) s.Append($",\"loyaltyCause\":{System.Text.Json.JsonSerializer.Serialize(e.LastLoyaltyCause)},\"loyaltyIncreased\":{JsonBool(e.LastLoyaltyIncreased)}");
        if (e.LastAmbitionCause != null) s.Append($",\"ambitionCause\":{System.Text.Json.JsonSerializer.Serialize(e.LastAmbitionCause)},\"ambitionIncreased\":{JsonBool(e.LastAmbitionIncreased)}");
        if (e.LastGrowthSkill is {} growth) s.Append($",\"lastGrowthSkill\":{(int)growth}");
        if (e.SickDays > 0) s.Append($",\"sickDays\":{e.SickDays}");
        if (e.SickWorkdaysThisMonth > 0) s.Append($",\"sickWorkdays\":{e.SickWorkdaysThisMonth}");
        if (e.CrowdedWorkdaysThisMonth > 0) s.Append($",\"crowdedWorkdays\":{e.CrowdedWorkdaysThisMonth}");
        if (e.PendingRaise != null) s.Append(",\"salaryRequest\":").Append(JsonSerializer.Serialize(e.PendingRaise));
        if (e.TrainingReturnDay > 0) s.Append($",\"trainingReturnDay\":{e.TrainingReturnDay},\"trainingRoll\":{e.TrainingRoll}");
        if (e.TrainingPaySkill is {} course) s.Append($",\"trainingPaySkill\":{(int)course}");
        if (e.LastPayProposalMonth >= 0) s.Append($",\"lastPayProposalMonth\":{e.LastPayProposalMonth}");
        if (e.ConsideringOffer)
            s.Append(",\"outsideOffer\":").Append(JsonSerializer.Serialize(new { amount = e.OfferAmount, months = e.OfferCountdown, rival = e.TargetCompanyName }));
        if (e.BirthMonth is int birth) s.Append($",\"birthMonth\":{birth}");
        if (e.PersonalFame != 0 && float.IsFinite(e.PersonalFame))
            s.Append(FormattableString.Invariant($",\"personalFame\":{e.PersonalFame:R}"));
        if (e.RetirementArrangement is { } arrangement) s.Append($",\"retirementPlan\":{(int)arrangement}");
        s.Append($",\"months\":{e.MonthsEmployed},\"projDone\":{e.ProjectsCompleted},\"highScore\":{e.HighScoreProjects}");
        s.Append(",\"talent\":").Append(e.Talent.Save());
        s.Append($",\"hw\":{JsonBool(e.IsHardwareEngineer)},\"architect\":{JsonBool(e.IsChiefArchitect)},\"captain\":{JsonBool(e.IsCaptain)}");
        s.Append($",\"teamName\":{JsonStr(e.TeamName ?? "")},\"fatigue\":{e.Fatigue},\"satisfaction\":{e.Satisfaction}");
        s.Append($",\"trained\":{JsonBool(e.TrainingThisYear)},\"mentored\":{JsonBool(e.HadMentorEvent)},\"lttm\":{e.LastTrainAbsoluteMonth}");
        s.Append($",\"trait\":{JsonStr(e.Trait.ToString())},\"customTrait\":{JsonStr(e.CustomTraitId ?? "")},\"trainingLeave\":{e.TrainingLeaveMonths}");
        s.Append($",\"onVacation\":{JsonBool(e.OnVacation)},\"mentalHealth\":{e.MentalHealth:R},\"hasCounselling\":{JsonBool(e.HasCounselling)}");
        s.Append(",\"friends\":["); s.Append(string.Join(",", e.Friends.Select(f => f.ToString()))); s.Append("]");
        s.Append(",\"rivals\":["); s.Append(string.Join(",", e.Rivals.Select(r => r.ToString()))); s.Append("]");
        s.Append("}");
        return s.ToString();
    }

    private static Employee DeserializeEmp(JsonElement e)
    {
        var emp = new Employee
        {
            Name = e.GetProperty("name").GetString(), Id = e.GetProperty("id").GetInt32(),
            BirthMonth = e.TryGetProperty("birthMonth", out var birth) && birth.ValueKind == JsonValueKind.Number &&
                birth.TryGetInt32(out int month) ? month : null,
            RetirementArrangement = e.TryGetProperty("retirementPlan", out var plan) && plan.ValueKind == JsonValueKind.Number &&
                plan.TryGetInt32(out int choice) && Enum.IsDefined((RetirementPlan)choice) ? (RetirementPlan)choice : null,
            Salary = e.GetProperty("salary").GetSingle(), MonthsEmployed = e.GetProperty("months").GetInt32(),
            ProjectsCompleted = e.GetProperty("projDone").GetInt32(), HighScoreProjects = e.GetProperty("highScore").GetInt32(),
            IsHardwareEngineer = e.GetProperty("hw").GetBoolean(), IsChiefArchitect = e.GetProperty("architect").GetBoolean(),
            Fatigue = Mathf.Clamp(e.GetProperty("fatigue").GetSingle(), 0, 100), Satisfaction = e.GetProperty("satisfaction").GetSingle(),
            TrainingThisYear = e.GetProperty("trained").GetBoolean(), HadMentorEvent = e.GetProperty("mentored").GetBoolean(),
            LastTrainAbsoluteMonth = TryGetPropInt(e, "lttm"),
            TrainingLeaveMonths = e.GetProperty("trainingLeave").GetInt32(),
            OnVacation = e.TryGetProperty("onVacation", out var vacation) && vacation.ValueKind == JsonValueKind.True,
            MentalHealth = TryGetPropFloat(e, "mentalHealth", 100),
            PersonalFame = TryGetPropFloat(e, "personalFame"),
            HasCounselling = e.TryGetProperty("hasCounselling", out var counselling) && counselling.ValueKind == JsonValueKind.True
        };
        emp.Ambition = Math.Clamp(TryGetPropFloat(e, "ambition", emp.Ambition), 0, 100);
        emp.Loyalty = Math.Clamp(TryGetPropFloat(e, "loyalty", emp.Loyalty), 0, 100);
        RestoreStaffEmployeeState(emp, e);
        emp.LastLoyaltyCause = TryGetPropStr(e, "loyaltyCause", null);
        emp.LastAmbitionCause = TryGetPropStr(e, "ambitionCause", null);
        emp.LastLoyaltyIncreased = e.TryGetProperty("loyaltyIncreased", out var loyaltyDirection) && loyaltyDirection.ValueKind == JsonValueKind.True;
        emp.LastAmbitionIncreased = e.TryGetProperty("ambitionIncreased", out var ambitionDirection) && ambitionDirection.ValueKind == JsonValueKind.True;
        emp.SickDays = Math.Max(0, TryGetPropInt(e, "sickDays"));
        emp.SickWorkdaysThisMonth = Math.Clamp(TryGetPropInt(e, "sickWorkdays"), 0, 31);
        emp.CrowdedWorkdaysThisMonth = Math.Clamp(TryGetPropInt(e, "crowdedWorkdays"), 0, 31);
        emp.TrainingReturnDay = TryGetPropInt(e, "trainingReturnDay");
        emp.TrainingRoll = TryGetPropInt(e, "trainingRoll");
        int course = TryGetPropInt(e, "trainingPaySkill", -1);
        if (Enum.IsDefined((SkillType)course)) emp.TrainingPaySkill = (SkillType)course;
        // The old deadline was six months after settlement. Recover the last known review from it.
        int oldDeadline = TryGetPropInt(e, "nextPayReview");
        emp.LastPayProposalMonth = TryGetPropInt(e, "lastPayProposalMonth", oldDeadline > 0 ? Math.Max(0, oldDeadline - 6) : -1);
        if (!emp.IsFounder && e.TryGetProperty("salaryRequest", out var request) && request.ValueKind == JsonValueKind.Object &&
            request.Deserialize<SalaryRequest>() is { Valid: true } quote) emp.PendingRaise = quote;
        if (!emp.IsFounder && e.TryGetProperty("outsideOffer", out var offer) && offer.ValueKind == JsonValueKind.Object)
        {
            emp.ConsideringOffer = true;
            emp.OfferAmount = TryGetPropFloat(offer, "amount");
            emp.OfferCountdown = TryGetPropInt(offer, "months");
            emp.TargetCompanyName = TryGetPropStr(offer, "rival", "");
        }
        string traitName = e.GetProperty("trait").GetString();
        if (Enum.TryParse<EmployeeTrait>(traitName, out var trait) && Enum.IsDefined(trait)) emp.Trait = trait;
        emp.CustomTraitId = TryGetPropStr(e, "customTrait", "");
        if (e.TryGetProperty("talent", out var talent) && talent.ValueKind == JsonValueKind.Object)
            emp.RestoreTalentProfile(talent);
        else emp.SyncGameSkills();
        int growth = TryGetPropInt(e, "lastGrowthSkill", -1);
        if (Enum.IsDefined((SkillType)growth)) emp.LastGrowthSkill = (SkillType)growth;
        emp.RestoreCareer(true, TryGetPropInt(e, "careerRole", -1), TryGetPropInt(e, "careerTarget", -1));
        if (e.TryGetProperty("friends", out var fr)) foreach (var f in fr.EnumerateArray()) emp.Friends.Add(f.GetInt32());
        if (e.TryGetProperty("rivals", out var rv)) foreach (var r in rv.EnumerateArray()) emp.Rivals.Add(r.GetInt32());
        return emp;
    }

    // ══════════════════ 团队 ══════════════════
    private static string SerializeTeam(Team t)
    {
        var s = new System.Text.StringBuilder();
        s.Append("{");
        s.Append($"\"desktopId\":{JsonStr(t.DesktopId)},\"name\":{JsonStr(t.Name)},\"task\":{(int)t.Task},\"prodSlider\":{t.ProdSlider}");
        s.Append($",\"captainId\":{(t.Captain != null ? t.Captain.Id : -1)}");
        if (t.Planner != null) s.Append($",\"plannerId\":{t.Planner.Id}");
        s.Append(",\"memberIds\":[");
        s.Append(string.Join(",", t.Members.Select(m => m.Id.ToString())));
        s.Append("],\"chemistry\":[");
        int ci = 0;
        foreach (var kv in t.Chemistry)
        { if (ci++ > 0) s.Append(","); s.Append($"{{\"k\":{kv.Key},\"v\":{kv.Value}}}"); }
        s.Append($"],\"targetTech\":{JsonStr(t.TargetTech?.Id ?? "")}");
        s.Append($",\"outsourceRemaining\":{t.OutsourceMonthsRemaining}");
        s.Append($",\"autoVacation\":{JsonBool(t.AutoVacation)},\"vacationRemaining\":{t.VacationDaysRemaining},\"vacationTaken\":{t.VacationDaysThisMonth}");
        if (t.LastTeamBuildingMonth >= 0) s.Append($",\"teamBuildingMonth\":{t.LastTeamBuildingMonth}");
        s.Append(",\"contract\":");
        if (t.CurrentContract.HasValue)
        {
            var c = t.CurrentContract.Value;
            s.Append($"{{\"name\":{JsonStr(c.Name)},\"diff\":{(int)c.Difficulty},\"months\":{c.RequiredMonths},\"pay\":{c.Payment},\"penalty\":{c.PenaltyRate},\"skill\":{(int)c.PrimarySkill},\"careerScale\":10,\"minLv\":{c.MinSkillLevel},\"exp\":{c.ExpReward}");
            if (c.DepositPaid is float deposit) s.Append($",\"deposit\":{deposit:R}");
            if (c.DeliveryTask != null) s.Append(",\"deliveryTask\":").Append(JsonSerializer.Serialize(c.DeliveryTask, OutsourceTask.SaveOptions));
            s.Append('}');
        }
        else s.Append("null");
        s.Append(",\"project\":");
        if (t.CurrentProject != null) s.Append(SerializeProj(t.CurrentProject));
        else s.Append("null");
        s.Append("}");
        return s.ToString();
    }

    private static (Team Team, int Captain, int Planner, int[] Members) ReadTeamSave(JsonElement e)
    {
        var t = new Team
        {
            DesktopId = e.TryGetProperty("desktopId", out var teamId) ? teamId.GetString() : IndustryReplay.Id("legacy-team").ToString("N"),
            Name = e.GetProperty("name").GetString(), Task = (TeamTask)e.GetProperty("task").GetInt32(),
            ProdSlider = e.GetProperty("prodSlider").GetSingle(), OutsourceMonthsRemaining = e.GetProperty("outsourceRemaining").GetInt32()
        };
        t.AutoVacation = !e.TryGetProperty("autoVacation", out var autoVacation) || autoVacation.ValueKind != JsonValueKind.False;
        t.LastTeamBuildingMonth = TryGetPropInt(e, "teamBuildingMonth", -1);
        static int VacationField(JsonElement team, string key) => team.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int count) ? count : 0;
        t.RestoreVacation(VacationField(e, "vacationRemaining"), VacationField(e, "vacationTaken"), 31);
        int capId = e.GetProperty("captainId").GetInt32();
        int[] members = e.GetProperty("memberIds").EnumerateArray().Select(id => id.GetInt32()).ToArray();
        int plannerId = TryGetPropInt(e, "plannerId");
        foreach (var c in e.GetProperty("chemistry").EnumerateArray())
            t.Chemistry[c.GetProperty("k").GetInt32()] = c.GetProperty("v").GetSingle();
        string techId = e.GetProperty("targetTech").GetString();
        if (!string.IsNullOrEmpty(techId) && TechTreeData.AllTech.ContainsKey(techId))
            t.TargetTech = TechTreeData.AllTech[techId];
        if (e.TryGetProperty("contract", out var ct) && ct.ValueKind != JsonValueKind.Null)
        {
            var skill = (SkillType)ct.GetProperty("skill").GetInt32();
            t.CurrentContract = new OutsourceContract
            {
                Name = OutsourceTask.RestoreTitle(ct.GetProperty("name").GetString(), skill),
                Difficulty = (OutsourceDifficulty)ct.GetProperty("diff").GetInt32(),
                RequiredMonths = ct.GetProperty("months").GetInt32(),
                Payment = ct.GetProperty("pay").GetSingle(),
                PenaltyRate = ct.GetProperty("penalty").GetSingle(),
                PrimarySkill = skill,
                MinSkillLevel = ct.GetProperty("minLv").GetInt32() * (ct.TryGetProperty("careerScale", out _) ? 1 : 2),
                ExpReward = ct.GetProperty("exp").GetInt32(),
                DepositPaid = ct.TryGetProperty("deposit", out var deposit) ? deposit.GetSingle() : null,
                DeliveryTask = ct.TryGetProperty("deliveryTask", out var job) ? job.Deserialize<OutsourceTask>(OutsourceTask.SaveOptions) : null
            };
            if (t.CurrentContract.Value.DeliveryTask is { } delivery)
            {
                if (delivery.GarageScrolling && !ValidGarageScrollingOffer(delivery))
                    throw new JsonException("Invalid signed garage commission");
                if (!ct.TryGetProperty("careerScale", out _)) delivery.RequiredLevel *= 2;
                delivery.AssignedTeam = t;
            }
            else if (t.Task == TeamTask.DevelopEngine && t.CurrentContract.Value is { RequiredMonths: 0, Payment: 0 })
            {
                // Legacy delivery jobs saved only their title and skill. There is no recoverable price or deadline.
                t.CurrentContract = null;
                t.Task = TeamTask.None;
                t.OutsourceMonthsRemaining = 0;
            }
        }
        // 兼容旧存档：contract 缺失但 task=Outsource → 清除悬空的外包状态
        else if (t.Task == TeamTask.Outsource)
        {
            t.Task = TeamTask.None;
            t.OutsourceMonthsRemaining = 0;
        }
        if (e.TryGetProperty("project", out var pj) && pj.ValueKind != JsonValueKind.Null)
            t.CurrentProject = DeserializeProj(pj);
        return (t, capId, plannerId, members);
    }

    private Team DeserializeTeam(JsonElement save, Dictionary<int, Employee> unassigned)
    {
        var (team, captain, planner, members) = ReadTeamSave(save);
        team.Name = _teamMgr.AvailableName(team.Name);
        foreach (var id in members)
        {
            if (!unassigned.Remove(id, out var employee)) continue;
            team.Members.Add(employee);
            employee.TeamName = team.Name;
            if (id == captain) { team.Captain = employee; employee.IsCaptain = true; }
        }
        team.PreserveRemainingChemistry();
        team.Planner = team.Members.Find(employee => employee.Id == planner && employee.PlanningLevel > 0);
        if (team.CurrentContract?.DeliveryTask is { } delivery) OutsourceTaskPool.Add(delivery);
        return team;
    }

    // ══════════════════ 项目 ══════════════════
    private static string SerializeProj(GameProject p) =>
        JsonSerializer.Serialize(new
        {
            desktopId = p.DesktopId, desktopLaunchDay = p.DesktopLaunchDay, name = p.Name, platformCatalogId = p.PlatformCatalogId, genre = (int)p.Genre, theme = (int)p.Theme, platform = (int)p.Platform, phase = (int)p.Phase,
            wizardPlan = p.WizardPlan, adAudience = p.F04AdAudience,
            f07EngineDeal = p.ExternalEngine, f07EngineGeneration = p.EngineGeneration, f07Middleware = p.MiddlewareIds,
            inheritedSdkTargets = p.InheritedSdkTargets,
            blueprint = p.Blueprint, garagePublisherSharePercent = p.GaragePublisherSharePercent, graphics = p.GraphicsScore, gameplay = p.GameplayScore, audio = p.AudioScore,
            network = p.NetworkScore, ai = p.AIScore, stability = p.StabilityScore,
            progress = p.DevProgress, estimated = p.EstimatedMonths, spent = p.MonthsSpent, bugs = p.BugCount, lastSprint = p.LastSprintMonth,
            projectCalendarCapacity = p.ProjectCalendarCapacity,
            directionPrompted = p.DirectionPrompted, releaseEvidence = p.ReleaseEvidence,
            marketing = (int)p.Marketing, mBudget = p.PlannedMarketingBudget, scale = p.Scale,
            campaignStarted = p.MarketingSprintStarted, campaignStartMonth = p.MarketingStartMonth,
            campaignMonths = p.MarketingSprintMonths, campaignSpent = p.MarketingSprintSpent, campaignHype = p.MarketingHype,
            trackedMarketingSpend = p.TrackedMarketingSpend,
            priceModel = (int)p.PriceModel, adIntensity = p.AdIntensity,
            story = p.StoryScore, price = p.OriginalListPrice,
            originMonth = p.OriginalReleaseMonth, monthsOnMarket = p.MonthsOnMarket,
            brandPower = p.BrandPower, hasModKit = p.HasModKit, isLongTail = p.IsLongTail,
            postRelease = (int)p.PostRelease, postReleaseCount = p.PostReleaseCount, fanSatisfaction = p.FanSatisfaction,
            expected = p.ExpectedScore, final = p.FinalScore, sales = p.Sales, revenue = p.Revenue,
            released = p.IsReleased, compat = p.GenreThemeCompatibility,
            modProgCore = p.ModuleProgressCore, modProgVisual = p.ModuleProgressVisual, modProgAudio = p.ModuleProgressAudio,
            modProgStory = p.ModuleProgressStory, modProgStability = p.ModuleProgressStability, modProgOnline = p.ModuleProgressOnline,
            budgetGraphics = p.BudgetGraphics, budgetAudio = p.BudgetAudio, budgetGameplay = p.BudgetGameplay,
            usedStarterEngine = p.UsedStarterEngine, reviewScore = p.PublishedReviewScore,
            engine = p.EngineName ?? "", predecessorScore = p.PredecessorScore, ipName = p.IPName ?? "",
            repairDebt = p.DebtAccount.RepairBalance, log = p.DevLog, continuation = SaveProjectContinuation(p),
            pendingAllocation = p.PendingAllocation, defectCredit = p.DefectCredit, copyProtection = p.CopyProtection, consoleDesignedGeneration = p.ConsoleDesignedGeneration,
            gameTradeBeforeRelease = p.TradeInventoryBeforeRelease
        });

    private static GameProject DeserializeProj(JsonElement e)
    {
        var jn = JsonNode.Parse(e.GetRawText())!;
        var phase = (DevPhase)(int)jn["phase"]!;
        int garagePublisherShare = (int?)jn["garagePublisherSharePercent"] ?? 0;
        if (!ValidGaragePublisherShare(garagePublisherShare)) throw new JsonException("Invalid garage publisher share");
        float calendarCapacity = (float?)jn["projectCalendarCapacity"] ?? 1;
        if (!float.IsFinite(calendarCapacity) || calendarCapacity <= 0 || calendarCapacity > 1)
            throw new JsonException("Invalid project calendar capacity");
        float lastSprint = (float?)jn["lastSprint"] ?? -3f;
        // Legacy saves recorded settlement, but not a dismissed or queued choice. Only
        // pre-development projects can safely be treated as never prompted in that format.
        bool alreadyStarted = phase is not (DevPhase.Idle or DevPhase.Planning or DevPhase.ConceptPlanning);
        bool prompted = lastSprint >= 0 || ((bool?)jn["directionPrompted"] ?? alreadyStarted);
        var project = new GameProject()
        {
            PlatformCatalogId = Guid.TryParseExact((string)jn["platformCatalogId"], "N", out var catalogId) ? catalogId.ToString("N") : IndustryReplay.Id("legacy-catalog").ToString("N"),
            DesktopLaunchDay = (int?)jn["desktopLaunchDay"] ?? 0, DesktopId = (string)jn["desktopId"] ?? IndustryReplay.Id("legacy-project").ToString("N"), Name = (string)jn["name"]!, Genre = (GameGenre)(int)jn["genre"]!, Theme = (GameTheme)(int)jn["theme"]!,
            Platform = (Platform)(int)jn["platform"]!, Phase = phase,
            GraphicsScore = (float)jn["graphics"]!, GameplayScore = (float)jn["gameplay"]!,
            AudioScore = (float)jn["audio"]!, StoryScore = (float)jn["story"]!,
            NetworkScore = (float)jn["network"]!, AIScore = (float)jn["ai"]!,
            StabilityScore = (float)jn["stability"]!,
            DevProgress = (float)jn["progress"]!, EstimatedMonths = (float)jn["estimated"]!,
            ProjectCalendarCapacity = calendarCapacity,
            WizardPlan = jn["wizardPlan"]?.Deserialize<WizardProjectPlan>(),
            F04AdAudience = jn["adAudience"]?.Deserialize<GameAdAudience>() ?? GameAdAudience.Automatic,
            ExternalEngine = jn["f07EngineDeal"]?.Deserialize<F07EngineDeal>(),
            EngineGeneration = (int?)jn["f07EngineGeneration"] ?? 0,
            MiddlewareIds = jn["f07Middleware"]?.Deserialize<string[]>() ?? [],
            InheritedSdkTargets = jn["inheritedSdkTargets"]?.Deserialize<PlatformSdkTarget[]>(),
            Blueprint = jn["blueprint"]?.Deserialize<DesignBlueprint>(),
            GaragePublisherSharePercent = garagePublisherShare,
            ReleaseEvidence = jn["releaseEvidence"]?.Deserialize<ReleaseAchievementEvidence>(),
            MonthsSpent = (float)jn["spent"]!, LastSprintMonth = lastSprint, DirectionPrompted = prompted, BugCount = (int)jn["bugs"]!,
            Marketing = (MarketingStrategy)(int)jn["marketing"]!, PlannedMarketingBudget = (double)jn["mBudget"]!,
            MarketingSprintStarted = (bool?)jn["campaignStarted"] ?? (phase == DevPhase.Marketing || (float)jn["progress"]! >= 0.9f),
            MarketingStartMonth = (int?)jn["campaignStartMonth"] ?? -1,
            MarketingSprintMonths = (int?)jn["campaignMonths"] ?? (phase == DevPhase.Marketing ? 3 : 0),
            MarketingSprintSpent = (int?)jn["campaignSpent"] ?? 0,
            MarketingHype = (float?)jn["campaignHype"] ?? (phase == DevPhase.Marketing ? 10f : 0f),
            TrackedMarketingSpend = (double?)jn["trackedMarketingSpend"],
            Scale = (float)jn["scale"]!, PriceModel = (PriceModel)(int)jn["priceModel"]!,
            AdIntensity = (float)jn["adIntensity"]!, OriginalListPrice = (double)jn["price"]!,
            OriginalReleaseMonth = (int)jn["originMonth"]!, MonthsOnMarket = (int)(float)jn["monthsOnMarket"]!,
            HasModKit = (bool)jn["hasModKit"]!, IsLongTail = (bool)jn["isLongTail"]!,
            PostRelease = (PostReleaseType)(int)jn["postRelease"]!, PostReleaseCount = (int)jn["postReleaseCount"]!,
            FanSatisfaction = (float)jn["fanSatisfaction"]!,
            ExpectedScore = (float)jn["expected"]!, FinalScore = (float)jn["final"]!,
            Sales = (int)jn["sales"]!, Revenue = (float)jn["revenue"]!,
            IsReleased = (bool)jn["released"]!, GenreThemeCompatibility = (float)jn["compat"]!,
            ModuleProgressCore = (float)jn["modProgCore"]!, ModuleProgressVisual = (float)jn["modProgVisual"]!,
            ModuleProgressAudio = (float)jn["modProgAudio"]!, ModuleProgressStory = (float)jn["modProgStory"]!,
            ModuleProgressStability = (float)jn["modProgStability"]!, ModuleProgressOnline = (float)jn["modProgOnline"]!,
            BudgetGraphics = (float)jn["budgetGraphics"]!, BudgetAudio = (float)jn["budgetAudio"]!,
            BudgetGameplay = (float)jn["budgetGameplay"]!,
            UsedStarterEngine = (bool?)jn["usedStarterEngine"],
            NeedsLegacyStarterEngineInference = !e.TryGetProperty("usedStarterEngine", out _),
            PublishedReviewScore = (int?)jn["reviewScore"],
            EngineName = (string)jn["engine"]!, PredecessorScore = (float)jn["predecessorScore"]!,
            IPName = (string)jn["ipName"]!,
            DevLog = jn["log"]!.AsArray().Select(x => (string)x!).ToList()
        };
        RestoreProjectContinuation(e, project);
        if (jn["pendingAllocation"]?.Deserialize<ProjectAllocationChange>() is { Valid: true } allocation)
            project.PendingAllocation = allocation;
        if ((double?)jn["defectCredit"] is >= 0 and < 1 and var credit) project.DefectCredit = credit;
        if ((string)jn["copyProtection"] is "none" or "drm" or "service") project.CopyProtection = (string)jn["copyProtection"];
        project.ConsoleDesignedGeneration = Math.Max(0, (int?)jn["consoleDesignedGeneration"] ?? 0);
        project.TradeInventoryBeforeRelease = jn["gameTradeBeforeRelease"]?.Deserialize<GameTradeInventory>();
        project.DebtAccount.Restore(project.TechDebt, TryGetPropFloat(e, "repairDebt", 0));
        return project;
    }

    // ══════════════════ 科技 ══════════════════
    private string SerializeTechs()
    {
        var s = new System.Text.StringBuilder();
        s.Append("\"techs\":{");
        s.Append($"\"engineOpen\":{JsonBool(_techMgr.EngineOpenForLicense)},");
        s.Append("\"progress\":[");
        int ri = 0;
        foreach (var kv in _techMgr.ResearchProgress)
        { if (ri++ > 0) s.Append(","); s.Append($"{{\"k\":{JsonStr(kv.Key)},\"v\":{kv.Value}}}"); }
        s.Append("]}");
        return s.ToString();
    }

    private static (string[] Researched, (string, float)[] Progress, bool EngineOpen) ReadTechSave(JsonElement root)
    {
        if (!root.TryGetProperty("techs", out var techs))
        {
            var starter = root.TryGetProperty("engines", out var engines) && engines.GetArrayLength() > 0
                ? new[] { "2d_v1" } : Array.Empty<string>();
            return (starter, Array.Empty<(string, float)>(), true);
        }
        string Id(JsonElement value) => value.GetString() ?? throw new JsonException("Research identifier is missing");
        var researched = !root.TryGetProperty("worldTech", out _) && techs.TryGetProperty("researched", out var legacy)
            ? legacy.EnumerateArray().Select(Id).ToArray() : Array.Empty<string>();
        var progress = techs.GetProperty("progress").EnumerateArray()
            .Select(row => (Id(row.GetProperty("k")), row.GetProperty("v").GetSingle())).ToArray();
        return (researched, progress, !techs.TryGetProperty("engineOpen", out var open) || open.GetBoolean());
    }

    private static void ApplyLegacyEngineBusiness(JsonElement techs, GameEngine starter)
    {
        if (techs.TryGetProperty("engineModel", out var em)) starter.BizModel = (EngineBizModel)em.GetInt32();
        if (techs.TryGetProperty("royalty", out var ry)) starter.RoyaltyRate = ry.GetSingle();
        if (techs.TryGetProperty("buyout", out var bo)) starter.BuyoutPrice = bo.GetSingle();
        if (techs.TryGetProperty("sub", out var sb)) starter.SubscriptionPrice = sb.GetSingle();
        if (techs.TryGetProperty("licCount", out var lc)) starter.LicenseCount = lc.GetInt32();
        if (techs.TryGetProperty("mktShare", out var ms)) starter.MarketShare = ms.GetSingle();
        if (techs.TryGetProperty("reputation", out var rp)) starter.Reputation = rp.GetSingle();
    }

    // ══════════════════ 引擎 ══════════════════
    private string SerializeEngine(GameEngine e)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("{");
        sb.Append($"\"starter\":{JsonBool(e.IsStarterEngine)},\"name\":{JsonStr(e.Name)},\"gen\":{e.Generation},\"ver\":{JsonStr(e.VersionTag)}");
        if (e.TechHistoryVersionId != null) sb.Append($",\"techHistoryVersionId\":{JsonStr(e.TechHistoryVersionId)}");
        if (e.TechnicalRelease != null) sb.Append(",\"f07Technical\":").Append(JsonSerializer.Serialize(e.TechnicalRelease));
        if (e.PendingExport != null) sb.Append(",\"f07PendingExport\":").Append(JsonSerializer.Serialize(e.PendingExport));
        if (e.PendingTechnical != null) sb.Append(",\"f07PendingTechnical\":").Append(JsonSerializer.Serialize(e.PendingTechnical));
        if (e.PriorVersions.Count != 0) sb.Append(",\"f07PriorVersions\":").Append(JsonSerializer.Serialize(e.PriorVersions));
        if (e.LicensePerSeat) sb.Append(",\"f07PerSeat\":true");
        if (e.ReleasedOpenSource) sb.Append(",\"f07OpenSource\":true");
        if (e.SupportEndsMonth is int supportEnd) sb.Append(",\"f07SupportEnds\":").Append(supportEnd);
        if (e.TechHistoryRewriteSystemIds is { Count: > 0 })
            sb.Append(",\"techHistoryRewriteSystemIds\":").Append(JsonSerializer.Serialize(e.TechHistoryRewriteSystemIds));
        sb.Append($",\"debt\":{e.TechDebt:R},\"repairDebt\":{e.DebtAccount.RepairBalance:R},\"stab\":{e.Stability},\"perf\":{e.Performance},\"eff\":{e.DevEfficiency}");
        sb.Append($",\"position\":{(int)e.Position}");
        sb.Append($",\"biz\":{(int)e.BizModel},\"buyout\":{e.BuyoutPrice},\"sub\":{e.SubscriptionPrice},\"royalty\":{e.RoyaltyRate}");
        sb.Append($",\"licCount\":{e.LicenseCount},\"share\":{e.MarketShare},\"rep\":{e.Reputation}");
        sb.Append($",\"monRev\":{e.MonthlyRevenue},\"totalRev\":{e.TotalRevenue}");
        sb.Append($",\"deprecated\":{JsonBool(e.IsDeprecated)},\"isDev\":{JsonBool(e.IsDeveloping)},\"devRemaining\":{e.DevMonthsRemaining}");
        if (e.IsDeveloping) sb.Append(",\"scheduleVersion\":1,\"workCredit\":").Append(JsonSerializer.Serialize(e.WorkCredit));
        if (e.IsDeveloping && e.PendingUpgradeTechs.Count > 0)
            sb.Append(",\"upgradeTechs\":").Append(JsonSerializer.Serialize(e.PendingUpgradeTechs));
        sb.Append($",\"devTeamIndex\":{_teamMgr.Teams.IndexOf(GetEngineTeam(e))}");
        sb.Append(",\"techs\":[");
        for (int i = 0; i < e.AppliedTechs.Count; i++)
        { if (i > 0) sb.Append(","); sb.Append(JsonStr(e.AppliedTechs[i])); }
        sb.Append("]");
        sb.Append("}");
        return sb.ToString();
    }

    private static GameEngine DeserializeEngine(JsonElement e, bool firstEngine)
    {
        var eng = new GameEngine
        {
            Name = e.GetProperty("name").GetString(),
            IsStarterEngine = e.TryGetProperty("starter", out var starter) ? starter.GetBoolean() : firstEngine,
            Generation = e.GetProperty("gen").GetInt32(),
            VersionTag = e.GetProperty("ver").GetString(),
            TechHistoryVersionId = e.TryGetProperty("techHistoryVersionId", out var versionId) ? versionId.GetString() : null,
            TechnicalRelease = e.TryGetProperty("f07Technical", out var technical) ? technical.Deserialize<EngineTechnicalRelease>() : null,
            PendingExport = e.TryGetProperty("f07PendingExport", out var export) ? export.Deserialize<EngineExport>() : null,
            PendingTechnical = e.TryGetProperty("f07PendingTechnical", out var pendingTechnical) ? pendingTechnical.Deserialize<EngineTechnicalRelease>() : null,
            PriorVersions = e.TryGetProperty("f07PriorVersions", out var prior) ? prior.Deserialize<List<EnginePublishedVersion>>() ?? new() : new(),
            LicensePerSeat = e.TryGetProperty("f07PerSeat", out var perSeat) && perSeat.GetBoolean(),
            ReleasedOpenSource = e.TryGetProperty("f07OpenSource", out var open) && open.GetBoolean(),
            SupportEndsMonth = e.TryGetProperty("f07SupportEnds", out var supportEnd) ? supportEnd.GetInt32() : null,
            TechHistoryRewriteSystemIds = e.TryGetProperty("techHistoryRewriteSystemIds", out var rewriteIds)
                ? rewriteIds.Deserialize<List<string>>() ?? new() : new(),
            TechDebt = e.GetProperty("debt").GetSingle(),
            Stability = e.GetProperty("stab").GetSingle(),
            Performance = e.GetProperty("perf").GetSingle(),
            DevEfficiency = e.GetProperty("eff").GetSingle(),
            Position = (EnginePosition)e.GetProperty("position").GetInt32(),
            BizModel = (EngineBizModel)e.GetProperty("biz").GetInt32(),
            BuyoutPrice = e.GetProperty("buyout").GetSingle(),
            SubscriptionPrice = e.GetProperty("sub").GetSingle(),
            RoyaltyRate = e.GetProperty("royalty").GetSingle(),
            LicenseCount = e.GetProperty("licCount").GetInt32(),
            MarketShare = e.GetProperty("share").GetSingle(),
            Reputation = e.GetProperty("rep").GetSingle(),
            MonthlyRevenue = e.GetProperty("monRev").GetSingle(),
            TotalRevenue = e.GetProperty("totalRev").GetSingle(),
            IsDeprecated = e.GetProperty("deprecated").GetBoolean(),
            IsDeveloping = e.GetProperty("isDev").GetBoolean(),
            WorkCredit = e.TryGetProperty("workCredit", out var credit) ? credit.GetDouble() : 0,
            DevMonthsRemaining = e.GetProperty("devRemaining").GetInt32()
        };
        foreach (var t in e.GetProperty("techs").EnumerateArray())
            eng.AppliedTechs.Add(t.GetString());
        if (eng.IsDeveloping && e.TryGetProperty("upgradeTechs", out var pending) && pending.ValueKind == JsonValueKind.Array)
            foreach (var item in pending.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } tech &&
                    !eng.AppliedTechs.Contains(tech) && !eng.PendingUpgradeTechs.Contains(tech))
                    eng.PendingUpgradeTechs.Add(tech);
        if (!e.TryGetProperty("scheduleVersion", out _)) eng.MigrateLegacySchedule();
        eng.UpdateCapabilities();
        eng.DerivePerks();
        eng.DebtAccount.Restore(eng.TechDebt, TryGetPropFloat(e, "repairDebt", 0));
        return eng;
    }

    // ══════════════════ 对手 ══════════════════
    private static string SerializeStudio(AIStudio studio)
    {
        var buffer = new System.Text.StringBuilder();
        SerializeStudio(buffer, studio);
        return buffer.ToString();
    }

    private static void SerializeStudio(System.Text.StringBuilder sb, AIStudio s)
    {
        sb.Append('{');
        sb.Append($"\"name\":{JsonStr(s.Name)},\"founded\":{s.FoundedMonth},\"rep\":{s.Reputation}");
        if (s.CashRemainder != 0) sb.Append(",\"cashRemainder\":").Append(JsonSerializer.Serialize(s.CashRemainder));
        sb.Append($",\"money\":{s.Money},\"empCount\":{s.EmployeeCount},\"hasEngine\":{JsonBool(s.HasPlayerEngine)}");
        if (s.Payroll != null) sb.Append(",\"payroll\":").Append(JsonSerializer.Serialize(s.Payroll));
        if (s.FinanceBook != null) sb.Append(",\"financeBook\":").Append(JsonSerializer.Serialize(s.FinanceBook));
        sb.Append($",\"listed\":{JsonBool(s.IsListed)},\"sPrice\":{s.RawSharePrice},\"sOut\":{s.SharesOutstanding}");
        sb.Append($",\"expProfit\":{s.ExpectedProfit},\"divRate\":{s.DividendRate},\"bkCounter\":{s.BankruptcyCounter}");
        sb.Append($",\"trVol\":{s.TradingVolume},\"lastQRev\":{s.LastQuarterRevenue},\"lastQExp\":{s.LastQuarterExpense},\"lastQProfit\":{s.LastQuarterProfit}");
        sb.Append($",\"priceWarLeft\":{s.PriceWarReleasesLeft}");
        sb.Append(",\"engineContract\":").Append(JsonSerializer.Serialize(s.License));
        if (s.FundedByPlayer) sb.Append($",\"fundedMonth\":{s.FundedMonth}");
        sb.Append(",\"engineExpense\":").Append(JsonSerializer.Serialize(s.QuarterLicenseExpense));
        sb.Append(",\"marketRisk\":").Append(JsonSerializer.Serialize(s.MarketRecord));
        // Shareholders
        sb.Append(",\"sh\":{");
        bool firstSh = true;
        foreach (var kv in s.Shareholders)
        {
            if (!firstSh) sb.Append(","); firstSh = false;
            sb.Append($"{JsonStr(kv.Key)}:{kv.Value}");
        }
        sb.Append("}");
        // PriceHistory
        sb.Append(",\"ph\":[");
        for (int i = 0; i < s.PriceHistory.Count; i++)
        {
            if (i > 0) sb.Append(",");
            sb.Append($"{{\"m\":{s.PriceHistory[i].month},\"p\":{s.PriceHistory[i].price}}}");
        }
        sb.Append("]");
        // Releases
        sb.Append(",\"releases\":[");
        for (int i = 0; i < s.Releases.Count; i++)
        {
            if (i > 0) sb.Append(",");
            var r = s.Releases[i];
            sb.Append($"{{\"n\":{JsonStr(r.Name)},\"sc\":{r.Score},\"sa\":{r.Sales},\"m\":{r.ReleaseMonth},\"g\":{(int)r.Genre},\"t\":{(int)r.Theme},\"engineSlot\":{r.EngineSlot},\"royaltyRate\":{r.RoyaltyRate}");
            if (!string.IsNullOrWhiteSpace(r.Franchise)) sb.Append(",\"franchise\":").Append(JsonStr(r.Franchise));
            sb.Append('}');
        }
        sb.Append("]}");
    }

    private static AIStudio DeserializeStudio(JsonElement e)
    {
        var s = new AIStudio
        {
            Name = e.GetProperty("name").GetString(), FoundedMonth = e.GetProperty("founded").GetInt32(),
            Reputation = e.GetProperty("rep").GetInt32(), Money = e.GetProperty("money").GetSingle(),
            CashRemainder = e.TryGetProperty("cashRemainder", out var remainder) ? remainder.GetDecimal() : 0,
            EmployeeCount = e.GetProperty("empCount").GetInt32(), HasPlayerEngine = e.GetProperty("hasEngine").GetBoolean()
        };
        if (e.TryGetProperty("payroll", out var payroll)) {
            s.Payroll = payroll.Deserialize<StudioPayroll>() ?? throw new JsonException("Missing competitor payroll");
            s.Payroll.Validate(s.EmployeeCount);
        }
        if (e.TryGetProperty("financeBook", out var finance)) {
            s.FinanceBook = finance.Deserialize<StudioFinanceBook>() ?? throw new JsonException("Missing competitor accounts");
            s.FinanceBook.Validate();
        }
        if (e.TryGetProperty("priceWarLeft", out var priceWar))
            s.PriceWarReleasesLeft = Math.Clamp(priceWar.GetInt32(), 0, CorporateActions.PriceWarReleases);
        // Stock data (with fallback for old saves)
        if (e.TryGetProperty("listed", out var listed)) s.IsListed = listed.GetBoolean();
        if (e.TryGetProperty("sPrice", out var sp)) s.SharePrice = sp.GetSingle();
        if (e.TryGetProperty("sOut", out var so)) s.SharesOutstanding = so.GetInt32();
        if (e.TryGetProperty("expProfit", out var ep)) s.ExpectedProfit = ep.GetSingle();
        if (e.TryGetProperty("divRate", out var dr)) s.DividendRate = dr.GetSingle();
        if (e.TryGetProperty("bkCounter", out var bk)) s.BankruptcyCounter = bk.GetInt32();
        if (e.TryGetProperty("trVol", out var tv)) s.TradingVolume = tv.GetSingle();
        if (e.TryGetProperty("lastQRev", out var lqr)) s.LastQuarterRevenue = lqr.GetSingle();
        if (e.TryGetProperty("lastQExp", out var lqe)) s.LastQuarterExpense = lqe.GetSingle();
        if (e.TryGetProperty("lastQProfit", out var lqp)) s.LastQuarterProfit = lqp.GetSingle();
        // Shareholders
        if (e.TryGetProperty("sh", out var sh))
        {
            foreach (var kv in sh.EnumerateObject())
            {
                string holder = StudioShares.FromLegacy(kv.Name);
                s.Shareholders[holder] = checked(s.Shareholders.GetValueOrDefault(holder) + kv.Value.GetInt32());
            }
        }
        if (e.TryGetProperty("engineContract", out var contract)) s.License = contract.Deserialize<EngineLicense>();
        if (e.TryGetProperty("fundedMonth", out var funded) && funded.TryGetInt32(out int fundedMonth) && fundedMonth >= 0)
        {
            s.FundedByPlayer = true;
            s.FundedMonth = fundedMonth;
        }
        s.QuarterLicenseExpense = TryGetPropFloat(e, "engineExpense", 0);
        s.RestoreMarketRecord(e);
        // PriceHistory
        if (e.TryGetProperty("ph", out var ph))
        {
            foreach (var p in ph.EnumerateArray())
                StudioShares.RecordClose(s.PriceHistory, p.GetProperty("m"u8).GetInt32(), p.GetProperty("p"u8).GetSingle());
        }
        // Releases
        foreach (var r in e.GetProperty("releases").EnumerateArray())
            s.Releases.Add(new AIStudio.AIGameRelease
            {
                Name = GameTitles.RepairLegacy(CompetitorAI.RepairLegacySniperName(r.GetProperty("n"u8).GetString(), s.Name), s.Name),
                Score = r.GetProperty("sc"u8).GetSingle(),
                Sales = r.GetProperty("sa"u8).GetInt32(),
                ReleaseMonth = r.GetProperty("m"u8).GetInt32(),
                Franchise = r.TryGetProperty("franchise"u8, out var franchise) ? franchise.GetString() : null,
                EngineSlot = r.TryGetProperty("engineSlot"u8, out var engineSlot) ? engineSlot.GetInt32() : -1,
                RoyaltyRate = r.TryGetProperty("royaltyRate"u8, out var royaltyRate) ? Math.Clamp(royaltyRate.GetSingle(), 0, 1) : 0,
                Genre = r.TryGetProperty("g"u8, out var genre) ? (GameGenre)genre.GetInt32() : GameGenre.RPG,
                Theme = r.TryGetProperty("t"u8, out var theme) ? (GameTheme)theme.GetInt32() : GameTheme.Fantasy
            });
        return s;
    }

    // ══════════════════ 主机生命周期 ══════════════════
    private int _currentConsoleGen = 1;
    private int _consoleKitCost = 8000;
    public int ConsoleKitCost => ConsoleGenerationKitQuote(_nextConsoleGen);
    private bool _hasDevKitCurrent;
    private bool _hasDevKitNext = false;
    private int _monthsUntilNextConsole = 72;
    private int _nextConsoleGen = 2;
    public int ConsoleSwitchMonth { get; private set; } // 最近一次主机换代的月份

    public int CurrentConsoleGen => _currentConsoleGen;
    public bool HasDevKitForPlatform(Platform p)
    {
        return HasGamePlatformSdk(p, null);
    }

    private void CheckConsoleLifecycle() => UpdateConsoleShipmentCycle();

    public bool BuyDevKitNext()
    {
        var quote = PreviewPlatformSdk(PlayerTechCompany, ConsoleSdkTarget(next: true));
        if (quote.HasAccess) return true;
        if (TryBuyPlatformSdk(quote))
        {
            _hasDevKitNext = true;
            ShowToast(Loc.Tr("comp.kit_purchased_title"), Loc.TrF("comp.kit_purchased", _nextConsoleGen), new Color(0.3f, 0.8f, 0.3f));
            return true;
        }
        return false;
    }

    /// <summary>开发成本追踪</summary>
    public void TrackDevCost(long cost) { /* tracked in ResourceManager.SpendMoney */ }

    // ══════════════════ 员工留人弹窗 ══════════════════
    private void ShowEmployeeRetentionDialog(Employee emp)
    {
        if (emp == null || !emp.CanLeaveVoluntarily || !emp.ConsideringOffer) return;

        OfferStaffRetention(emp, PayReason.Rival, emp.TargetCompanyName, emp.OfferAmount);
    }
}
