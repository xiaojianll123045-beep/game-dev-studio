using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

public partial class GameManager : Node3D
{
    public int GameMonth { get; set; }
    public int GameYear => GameMonth / 12 + 1;
    public int MonthInYear => GameMonth % 12 + 1;
    public float MonthProgress { get; set; }
    // Temporary UI holds never change the player's clock preference.
    private bool _playerPaused;
    private bool PauseMenuHoldsClock => IsInstanceValid(_pauseCard) && !_pauseCard.IsMinimized;
    public bool Paused
    {
        get => _playerPaused || ReadingPageTutorial || PauseMenuHoldsClock || ImportantEventWaiting || OfficeBuilding ||
            (_files?.OfficeTutorialPending == true) || (_tutorialClockHold && _tutorialMgr?.Active == true) || _tutorialOfferPending || _tutorialOfferOpen;
        set { _playerPaused = value; _tutorialClockHold = false; }
    }
    private bool _gameOver;
    private bool _loadedEmployeeRoster;
    internal bool HasStudioClock => Founder.HasCreated && !_gameOver;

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
    public Node3D BuildingNode { get; private set; }
    private Camera3D _camera;

    // 相机围绕中心点旋转
    private Vector3 _camTarget = new(0, 1, 0);
    private float _camYaw = Mathf.DegToRad(22), _camPitch = Mathf.DegToRad(45), _camDist = 12;
    private float _camRotSensitivity = 0.3f;       // 右键旋转灵敏度
    private float _camPanSpeed = 12f;               // WASD平移速度
    private float _camZoomSpeed = 2f;
    private float _camMinDist = 5, _camMaxDist = 40;
    private float _camMinPitch = Mathf.DegToRad(15), _camMaxPitch = Mathf.DegToRad(80);

    // 输入状态
    private bool _isRotating;  // 右键拖拽旋转
    private Vector2 _lastMouseGlobal;

    public float UIScale = 1.0f;
    public Control UiLayer => _uiLayer;
    private Control _uiLayer;
    private Control _uiBg;
    private Label _moneyLabel, _inspirationLabel, _fanLabel, _dateLabel, _empLabel, _bestScoreLabel, _trustLabel;
    private Button _pauseBtn, _newsTickerButton;
    private OptionButton _speedOpt;
    private Label _newsTickerLabel;
    private int _lastNewsIdx = -1;         // 上次显示的新闻索引
    private float _newsScrollTimer;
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
    public LoanSystem Loan { get; set; } = new();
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
        p.TreeExiting += () => ForgetManagementPanel(p);
        if (p is DragPanel window)
        {
            window.UseTaskbar = HasStudioClock && !window.Protected;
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

    private void ForgetManagementPanel(Panel panel)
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
        RefreshActivePanelCallback();
    }



    /// <summary>根据当前顶层面板重新注册 Ctrl+A 回调</summary>
    private void RefreshActivePanelCallback()
    {
        _tasksDirty = true;
        var top = _openPanels.FirstOrDefault(panel => panel.Visible);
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

    public override void _Ready()
    {
        if (!SteamManager.RequireGameLicense(this)) return;
        AddChild(new UiKeyboard());
        AddChild(TouchContext);

        // ═══════════ 沙箱—必须第一个初始化，在所有系统之前 ═══════════
        ModSandbox.Init();
        GlobalSettings.EnsureLoaded();
        Loc.Init();

        UIScale = 1.0f; // UI 缩放已隐藏，强制 1.0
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

        // ── 加载页 ──
        var loadOverlay = new ColorRect { Color = new Color(0.78f, 0.82f, 0.88f) };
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
        loadLabel.AddThemeColorOverride("font_color", new Color(0.35f, 0.38f, 0.42f));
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

        // 节点引用必须在 _Ready 同步获取
        _res = GetNode<ResourceManager>("ResourceManager");
        _empMgr = GetNode<EmployeeManager>("EmployeeManager");
        _teamMgr = GetNode<TeamManager>("TeamManager");
        _techMgr = GetNode<TechManager>("TechManager");
        _devMgr = GetNode<GameDevManager>("GameDevManager");
        _competitor = GetNode<CompetitorAI>("CompetitorAI");
        _fanMgr = GetNode<FanManager>("FanManager");
        _roomMgr = GetNode<RoomManager>("RoomManager");
        BuildingNode = GetNode<Node3D>("Building");
        _camera = GetNode<Camera3D>("Camera3D");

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
            () => CallDeferred(nameof(InitGame)));
    }

    private void InitGame()
    {
        _modalLock = 0; // 清空所有模态锁

        if (!GlobalSettings.LoadGame) GlobalSettings.NewGame = true;
        if (GlobalSettings.NewGame)
        {
            GameMonth = 0;
            MonthProgress = StudioStartMinute / (float)(StudioCalendar.MonthLength(GameMonth) * MinutesPerDay);
            StartLegacyGeneration();
        }

        bool loadFailed = false;
        ModMethodOverride.CallVoid("game_init_before_load", ModMethodOverride.Args(), () =>
        {
            if (!GlobalSettings.LoadGame) return;
            string path = MenuManager.GetLoadPathOverride() ?? SavePath;
            loadFailed = !LoadGame(path);
            if (!loadFailed) ModAPI.FireHooks(ModAPI.GameHook.OnGameLoad);
        });
        if (loadFailed)
        {
            GlobalSettings.LoadGame = GlobalSettings.NewGame = false;
            StudioCareerBoot.Finish(GetTree(), failed: true);
            MenuManager.ReportLoadFailure();
            GetTree().ChangeSceneToFile("res://scenes/menu.tscn");
            return;
        }

        _finishedStudio = null;

        // ═══ 员工初始化：必须在 InitStartingHouse 之前（SpawnEmployees 依赖员工列表）═══
        if (_empMgr.Employees.Count == 0 && !_loadedEmployeeRoster)
            _empMgr.InitStartingEmployees();
        if (GlobalSettings.NewGame && !_loadedEmployeeRoster && _teamMgr.Teams.Count == 0)
            _teamMgr.InitStartingTeam();

        ModMethodOverride.CallVoid("game_init_before_new", ModMethodOverride.Args(),
            () =>
        {
            if (GlobalSettings.NewGame)
            {
                ModAPI.FireHooks(ModAPI.GameHook.OnGameStart);
                _legacySys.FoundedYear = GameYear;

                _roomMgr.InitStartingHouse();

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
            }
        });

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

        StudioCareerBoot.Finish(GetTree());
        _victoryMgr.ReconcileAchievements();
        _achMgr.CheckNow();
        ModMethodOverride.CallVoid("game_init_complete", ModMethodOverride.Args(), () => { });
        Callable.From(_modBridge.LaunchConversion).CallDeferred();
        if (_loadedEmployeeRoster) Callable.From(CheckEmptyOfficeEnding).CallDeferred();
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
        _tutorialOfferPending = true;
    }

    public override void _Process(double delta)
    {
        var args = ModMethodOverride.Args(("delta", delta));
        ModMethodOverride.CallVoid("game_process_tick", args, () => ProcessGameTick(delta));
    }

    private void ProcessGameTick(double delta)
    {
        if (_res == null || _gameOver) return;
        if (OfficeBuilding)
        {
            if (!_officeEditor.MenuOpen) HandleCameraKeys((float)delta);
            UpdateCameraPos();
            _roomMgr.LayoutNameplates(_camera);
            _officeEditor.UpdateHoverAfterCameraMove();
            return;
        }
        UpdateTutorialPresentation();
        UpdateCameraPos();
        UpdateDesktopPresentation();
        var officeCamera = _officeFrame?.IsVisibleInTree() == true ? _officeMirror : _camera;
        _roomMgr.LayoutNameplates(officeCamera);
        if (OfficeTakesInput && !IsUIPanelOpen && !TutorialCapturesInput) HandleCameraKeys((float)delta);

        if (HasStudioClock && !Paused)
        {
            TickStudioCareer(delta);
        }
        UpdateHUDTimeSensitive();
        if (_hudNeedsFullRefresh || ++_hudFrameCounter % 30 == 0)
        {
            _hudNeedsFullRefresh = false;
            UpdateHUDFull();
            UpdateProductionBrief();
        }
        _rosterRefreshTime += delta;
        if (_rosterRefreshTime >= 0.2)
        {
            _rosterRefreshTime = 0;
            RefreshRosterWindows();
        }
        if (!HasStudioClock || Paused) return;

        // 开发分数每0.5秒刷新
        _scoreUpdateTimer += (float)delta;
        if (_scoreUpdateTimer > 0.5f) { _scoreUpdateTimer = 0; _devScoreUpdater?.Invoke(); }

        // 新闻滚动（每2.5秒翻一条）
        _newsScrollTimer += (float)delta;
        if (_newsScrollTimer > 6f && _newsTickerLabel != null)
        {
            _newsScrollTimer -= 6f;
            var feed = _competitor.NewsFeed;
            if (feed.Count > 0)
            {
                _lastNewsIdx = (_lastNewsIdx + 1) % feed.Count;
                var n = feed[_lastNewsIdx];
                string headline = CompetitorAI.NewsHeadline(n, includeIcon: false);
                _newsTickerLabel.Text = string.IsNullOrEmpty(n.Emoji) || !(n.Headline ?? "").TrimStart().StartsWith(n.Emoji, StringComparison.Ordinal)
                    ? headline : CompetitorAI.NewsHeadline(n);
                string detail = CompetitorAI.NewsDetail(n);
                _newsTickerButton.TooltipText = string.IsNullOrWhiteSpace(detail) ? _newsTickerLabel.Text : detail;
            }
        }

        // 公司列表面板实时刷新（暂时完全禁用——跟其他面板有冲突）
        // TODO: 之后改为信号驱动而不是轮询刷新
        // if (_companyPanel != null && ...)
    }

    public override void _Input(InputEvent @event)
    {
        var viewport = GetViewport();
        UiKeyboard.ReleaseEditorOnOutsideClick(viewport, @event);
        if (UiKeyboard.CancelComposition(viewport, @event)) return;
        if (ReadingPageTutorial)
        {
            if (@event is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false })
            {
                ClosePageTutorial();
                viewport.SetInputAsHandled();
            }
            return;
        }
        if (OfficeBuilding) { _officeEditor.HandleShortcuts(@event); return; }
        if (_gameOver || StudioArcade.RouteInput(@event, GetViewport())) return;
        if (HandleTutorialInput(@event)) return;
        if (HandleDesktopKey(@event)) return;
        if (@event is InputEventKey { Keycode: Key.Escape } escape)
        {
            if (escape.Pressed && !escape.Echo && !TryCloseTopPage())
            {
                if (_files?.OfficeVisible == true && !_tutorialMgr.Active) PresentOffice(false);
                else TogglePauseMenu();
            }
            viewport.SetInputAsHandled();
            return;
        }
        if (@event is InputEventKey && UiKeyboard.IsTextInput(viewport.GuiGetFocusOwner())) return;
        if (@event is InputEventKey { Keycode: Key.Space } space && HasStudioClock)
        {
            if (space.Pressed && !space.Echo)
            {
                bool wasRunning = !Paused;
                ToggleStudioClock();
                if (wasRunning && Paused) _tutorialMgr?.FinishIntroStep(TutorialManager.Chapter.Pause);
            }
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
        var args = ModMethodOverride.Args(("event", @event));
        ModMethodOverride.CallVoid("game_process_input", args, () => ProcessGameInput(@event));
    }

    private void ProcessGameInput(InputEvent @event)
    {
        // ── 弹窗打开时拦截鼠标滚轮，防止穿透到3D世界 ──


        // 全局 UI 点击音效
        if (@event is InputEventMouseButton btnEv && btnEv.Pressed && btnEv.ButtonIndex == MouseButton.Left)
        {
            if (!_isRotating) _soundMgr?.PlayClick();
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
                if (vp.GuiGetFocusOwner() is LineEdit or TextEdit) return;
                // Ctrl+A 全选 — 统一通过 _activePanelSelectAllAction
                if (ke.Keycode == Key.A && (ke.CtrlPressed || ke.MetaPressed))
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
                // 其他键盘不拦，但 return 避免走到 3D 交互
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

        if (!OfficeTakesInput && @event is InputEventMouse) { _isRotating = false; return; }

        // ── 右键拖拽旋转（无面板时）──
        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Right)
            {
                _isRotating = mb.Pressed;
                if (mb.Pressed) _lastMouseGlobal = vp.GetMousePosition();
            }
        }

        // ── 鼠标移动：右键旋转 ──
        if (@event is InputEventMouseMotion && _isRotating)
        {
            var m = vp.GetMousePosition();
            var d = m - _lastMouseGlobal;
            _lastMouseGlobal = m;

            OrbitOfficeCamera(d);
        }

        // ── 滚轮缩放（面板打开时禁用） ──
        if (@event is InputEventMouseButton { Pressed: true } scroll && !IsUIPanelOpen)
        {
            if (scroll.ButtonIndex == MouseButton.WheelUp)
                ZoomOfficeCamera(-1);
            if (scroll.ButtonIndex == MouseButton.WheelDown)
                ZoomOfficeCamera(1);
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
            if (ke2.Keycode == Key.C && !IsUIPanelOpen)
            {
                CardUI.ToggleDrawer();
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

    private static bool IsExpandedSheet(Panel host) => host != null &&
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

    // ── WASD 键盘平移相机 ──
    private void HandleCameraKeys(float delta)
    {
        if (_camera == null) return;
        // 输入框获得焦点时不处理摄像头移动
        var focus = GetViewport().GuiGetFocusOwner();
        if (focus is LineEdit || focus is TextEdit) return;

        float s = _camPanSpeed * delta;
        if (Input.IsKeyPressed(Key.W)) { var f = _camera.GlobalBasis.Z; f.Y = 0; _camTarget -= f * s; }
        if (Input.IsKeyPressed(Key.S)) { var f = _camera.GlobalBasis.Z; f.Y = 0; _camTarget += f * s; }
        if (Input.IsKeyPressed(Key.A)) { var r = _camera.GlobalBasis.X; r.Y = 0; _camTarget -= r * s; }
        if (Input.IsKeyPressed(Key.D)) { var r = _camera.GlobalBasis.X; r.Y = 0; _camTarget += r * s; }
    }

    internal void OrbitOfficeCamera(Vector2 drag)
    {
        _camYaw -= drag.X * _camRotSensitivity * .01f;
        _camPitch = Mathf.Clamp(_camPitch + drag.Y * _camRotSensitivity * .01f, _camMinPitch, _camMaxPitch);
        UpdateCameraPos();
    }

    internal void ZoomOfficeCamera(int direction)
    {
        _camDist = Mathf.Clamp(_camDist + direction * _camZoomSpeed, _camMinDist, _camMaxDist);
        UpdateCameraPos();
    }

    private void UpdateCameraPos()
    {
        if (_camera == null) return;
        float y = Mathf.Sin(_camPitch) * _camDist;
        float xz = Mathf.Cos(_camPitch) * _camDist;
        _camera.Position = _camTarget + new Vector3(Mathf.Sin(_camYaw) * xz, y, Mathf.Cos(_camYaw) * xz);
        _camera.LookAt(_camTarget);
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
        }
    }

    // ==================== 月度结算 ====================
    private void OnMonthEnd()
    {
        if (_gameOver || TerminalDefault || _closingMonth) return;
        _closingMonth = true;
        try { CloseStudioMonth(); }
        finally { _closingMonth = false; }
    }

    private void CloseStudioMonth()
    {
        ClearObservationIfPaid();
        ModAPI.FireHooks(ModAPI.GameHook.BeforeMonthEnd, new() { ["month"] = GameMonth });
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeMonthEnd)) return;

        AdvanceBusinessThrough(_calendar.Start(GameMonth + 1));
        GameMonth++;
        _res.OpenMonthlyLedger();
        _techMgr.BeginEngineRevenueMonth();

        DoMonthPhase(ModAPI.MonthlyPhase.IPUniverseTick, MonthEndPhase_IPUniverseTick);
        DoMonthPhase(ModAPI.MonthlyPhase.BlackSwanTick, MonthEndPhase_BlackSwanTick);
        DoMonthPhase(ModAPI.MonthlyPhase.AchievementCardCheck, MonthEndPhase_AchievementCardCheck);
        DoMonthPhase(ModAPI.MonthlyPhase.DebtCrashRecovery, MonthEndPhase_DebtCrashRecovery);
        PayDeferredGameSales();
        DoMonthPhase(ModAPI.MonthlyPhase.PaySalaries, MonthEndPhase_PaySalaries);
        DoMonthPhase(ModAPI.MonthlyPhase.PayRent, MonthEndPhase_PayRent);
        DoMonthPhase(ModAPI.MonthlyPhase.StoryEventsTick, MonthEndPhase_StoryEventsTick);
        DoMonthPhase(ModAPI.MonthlyPhase.QuarterlyReport, MonthEndPhase_QuarterlyReport);
        DoMonthPhase(ModAPI.MonthlyPhase.IndustryNews, MonthEndPhase_IndustryNews);
        DoMonthPhase(ModAPI.MonthlyPhase.WindInsuranceDecay, MonthEndPhase_WindInsuranceDecay);
        // Development can release a team before payroll closes its final month of work.
        var developingTeams = _teamMgr.Teams.Where(t => t.Task == TeamTask.DevelopGame &&
            t.CurrentProject?.Phase == DevPhase.Developing).ToList();
        DoMonthPhase(ModAPI.MonthlyPhase.TeamDevelopment, MonthEndPhase_TeamDevelopment);
        DoMonthPhase(ModAPI.MonthlyPhase.TeamChemistry, MonthEndPhase_TeamChemistry);
        DoMonthPhase(ModAPI.MonthlyPhase.EmployeeExpSettle, () => MonthEndPhase_EmployeeExpSettle(developingTeams));
        RetireDueStaff();
        if (_gameOver)
        {
            _res.CloseMonthlyLedger();
            DoMonthPhase(ModAPI.MonthlyPhase.AutoSave, MonthEndPhase_AutoSave);
            return;
        }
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
        }
        foreach (var team in _teamMgr.Teams) team.ResetVacationMonth();
        _teamMgr.ScheduleAutoVacations();
        DoMonthPhase(ModAPI.MonthlyPhase.ContractRefresh, MonthEndPhase_ContractRefresh);
        DoMonthPhase(ModAPI.MonthlyPhase.FanPetition, MonthEndPhase_FanPetition);
        DoMonthPhase(ModAPI.MonthlyPhase.ConsoleLifecycle, MonthEndPhase_ConsoleLifecycle);
        DoMonthPhase(ModAPI.MonthlyPhase.EraMilestone, MonthEndPhase_EraMilestone);
        DoMonthPhase(ModAPI.MonthlyPhase.AchievementCheck, MonthEndPhase_AchievementCheck);
        DoMonthPhase(ModAPI.MonthlyPhase.ServerMonthlyTick, MonthEndPhase_ServerMonthlyTick);
        CallCorporateDlc("close_month", GameMonth);
        SettleFoundryMonth();
        SettleFranchiseMonth();
        DoMonthPhase(ModAPI.MonthlyPhase.GameOverCheck, MonthEndPhase_GameOverCheck);
        if (_gameOver)
        {
            MonthEndPhase_ProfitLogging();
            _res.CloseMonthlyLedger();
            DoMonthPhase(ModAPI.MonthlyPhase.AutoSave, MonthEndPhase_AutoSave);
            return;
        }
        _empMgr.ReturnTrainees(BusinessDay);
        DoMonthPhase(ModAPI.MonthlyPhase.TutorialTick, MonthEndPhase_TutorialTick);
        DoMonthPhase(ModAPI.MonthlyPhase.VictoryCheck, MonthEndPhase_VictoryCheck);
        DoMonthPhase(ModAPI.MonthlyPhase.ProfitLogging, MonthEndPhase_ProfitLogging);
        _res.CloseMonthlyLedger();
        DoMonthPhase(ModAPI.MonthlyPhase.AutoSave, MonthEndPhase_AutoSave);

        ModAPI.FireHooks(ModAPI.GameHook.AfterMonthEnd);
    }

    // ══════════════════ 月度阶段实现 ══════════════════
    private void MonthEndPhase_IPUniverseTick()
    {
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
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.AchievementSystem)) return;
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
            _empMgr.PaySalaries();
        ModAPI.FireHooks(ModAPI.GameHook.AfterMonthlySalary);
    }

    private void MonthEndPhase_PayRent()
    {
        _roomMgr.PayMonthlyRent();
    }

    private void MonthEndPhase_StoryEventsTick()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.StoryEventSystem)) return;
        bool hasActiveDev = _teamMgr.Teams.Any(t => t.Task != TeamTask.None);
        if (hasActiveDev)
        {
            var storyEvt = GetNode<StoryEvents>("StoryEvents");
            if (new Random().Next(100) < 10)
                storyEvt.PickInternalEvent();
            if (new Random().Next(100) < 3)
                storyEvt.GainInspirationFragment(3 + new Random().Next(3));
            foreach (var team in _teamMgr.Teams)
                if (team.Task == TeamTask.DevelopGame && team.CurrentProject != null && new Random().Next(100) < 8)
                    storyEvt.PickInspirationGamble(team.CurrentProject, team);
            if (new Random().Next(100) < 12)
                storyEvt.PickFanCommunityEvent();
            storyEvt.PickJuicyEvent();
        }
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
                    if (_sprintSys.ShouldPlanSprint(team))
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
                    // Legacy tasks are released on load. Also recover teams assigned by old mods.
                    team.Task = TeamTask.None;
                    team.TargetTech = null;
                    break;
                case TeamTask.Outsource:
                    if (team.CurrentProject != null && team.CurrentProject.Phase == DevPhase.Developing && team.Members.Any(GameDevManager.WorkingThisMonth))
                    {
                        var proj = team.CurrentProject;
                        float halfSpeed = _devMgr.CalculateDevSpeed(team, proj) * 0.5f * team.MonthlyWorkShare(WorkMonthDays);
                        float prog = halfSpeed / proj.EstimatedMonths;
                        proj.DevProgress = Mathf.Min(1f, proj.DevProgress + prog);
                        float bugRate = _debtMgr.ComputeTotalDebt() > 40 ? 3f : _debtMgr.ComputeTotalDebt() > 20 ? 1.5f : 0.5f;
                        proj.BugCount += (int)(bugRate * 0.5f);
                        if (proj.TechDebt > 0)
                            proj.TechDebt = Mathf.Min(100, proj.TechDebt + proj.TechDebt * 0.02f);
                    }
                    break;
                case TeamTask.Refactor:
                    if (!team.Members.Any(GameDevManager.WorkingThisMonth)) break;
                    float reduce = (5 + team.GetTotalSkillLevel(SkillType.Program) * 0.25f) * team.MonthlyWorkShare(WorkMonthDays);
                    foreach (var eng in Engines) eng.TechDebt = Mathf.Max(0, eng.TechDebt - reduce * 0.3f);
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
        _devMgr.ProcessMonthlySales();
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
        bool wasRecovering = _debtMgr.CrashRecoveryMonths > 0;
        _debtMgr.MonthlyTick();
        if (wasRecovering && _debtMgr.CrashRecoveryMonths == 0) _debtMgr.ResumeCrashTeams();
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
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem)) return;
        if (FirstBill(Bill.Loan)) Loan.BillNext();
    }

    private void MonthEndPhase_FanUpdate()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.FanSystem)) return;
        _fanMgr.MonthlyUpdate();
    }

    private void MonthEndPhase_PlayerTrustDecay()
    {
        _devMgr.PlayerTrust = Mathf.Max(0, _devMgr.PlayerTrust - 0.5f);
    }

    private void MonthEndPhase_EmployeePoaching()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem)) return;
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
                emp.OfferCountdown--;
                if (emp.OfferCountdown <= 0)
                    ShowEmployeeRetentionDialog(emp);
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
        _legacySys.CheckSuccession();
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
        _account.Maintenance += Engines.Sum(engine => engine.AppliedTechs.Count * 2000f);
        PaySeniorBills();
    }

    private void MonthEndPhase_ProfitLogging()
    {
        // 游戏销售已在资源流水内。授信和股价使用经营收支，剔除借款本金等资本流动。
        long revenue = (long)(_res.MonthlyIncome - _res.MonthlyCapitalInflow);
        long expense = (long)(_res.MonthlyExpense - _res.MonthlyCapitalOutflow);
        _devMgr.MonthlyProfitLog.Add((GameMonth, revenue, expense));
        while (_devMgr.MonthlyProfitLog.Count > 36)
            _devMgr.MonthlyProfitLog.RemoveAt(0);
    }

    private void MonthEndPhase_AnnualAwards()
    {
        if (GameMonth % 12 == 0 && _devMgr.CompletedProjects.Count > 0)
        {
            ModAPI.FireHooks(ModAPI.GameHook.BeforeAnnualAwards);
            ShowAnnualAwards();
            ModAPI.FireHooks(ModAPI.GameHook.AfterAnnualAwards);
        }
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
        RefreshOutsourcePool();
        ProcessOutsourceMonthly(Random.Shared);
        foreach (var team in _teamMgr.Teams.ToArray())
        {
            if (team.Task != TeamTask.Outsource || team.CurrentContract is not { DeliveryTask: null } contract || team.Members.Count == 0) continue;
            if (--team.OutsourceMonthsRemaining > 0) continue;

            float finalPay = contract.FinalPayment;
            team.Task = TeamTask.None;
            team.CurrentContract = null;
            team.OutsourceMonthsRemaining = 0;
            _res.EarnMoney(finalPay, "outsource", contract.Name, "cashbook.tx.contract_final");
            _res.GainInspiration(contract.ExpReward);
            ShowToast(Loc.Tr("toast.outsource_done"), Loc.TrF("interface.contract.final", contract.Name, finalPay), DeskMint);
            RebuildHUDTabs();
        }
    }

    private void MonthEndPhase_PublishingMonthly()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.PublishingSystem)) return;
        _devMgr.ProcessPublishingMonthly();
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
        if (!CloseSolvency() || _gameOver) return;
        if (_res.Money < 40000 && GameMonth > 3 && new Random().Next(100) < 25)
            OfferEmergencyContract();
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
        TryEraMilestone();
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
    }

    private void MonthEndPhase_TutorialTick()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.TutorialSystem)) return;
        _tutorialMgr.RecheckCondition();
    }

    private void MonthEndPhase_VictoryCheck()
    {
        _victoryMgr?.MonthlyCheck();
    }

    private void MonthEndPhase_AutoSave()
    {
        if (GlobalSettings.AutoSaveEnabled && GlobalSettings.AutoSaveIntervalMonths > 0)
        {
            if (GameMonth % GlobalSettings.AutoSaveIntervalMonths == 0)
                SaveGame(GlobalSettings.GetAutoSavePath());
        }
    }

    internal bool RejectOutsourceOffer(OutsourceTask task)
    {
        if (task == null || task.Accepted || !OutsourceTaskPool.Remove(task)) return false;
        _achMgr.TrackRejectedTask();
        return true;
    }

    private void RefreshOutsourcePool()
    {
        var rng = new Random();
        OutsourceTaskPool.RemoveAll(t => t.Remaining <= 0);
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
            int duration = techBoost ? rng.Next(1, 3) : inspirationType ? rng.Next(2, 5) : rng.Next(1, 5);
            OutsourceTaskPool.Add(new OutsourceTask
            {
                Name = Loc.Tr($"workui.contract.{skill}.{rng.Next(3)}"),
                Description = inspirationType ? Loc.Tr("outsource.creative") : techBoost ? Loc.Tr("outsource.engine_work") : highRisk ? Loc.Tr("outsource.high_risk") : repTask ? Loc.Tr("outsource.prestige") : (rng.Next(2) == 0 ? Loc.Tr("outsource.quality_test") : Loc.Tr("outsource.func_dev")),
                Reward = inspirationType ? 8000 + rng.Next(20000) : techBoost ? 15000 + rng.Next(30000) : highRisk ? 50000 + rng.Next(150000) : repTask ? 10000 + rng.Next(30000) : 20000 + rng.Next(80000),
                Duration = duration, Remaining = duration, RequiredSkill = skill,
                RequiredLevel = 2 * (highRisk ? 3 + rng.Next(2) : 1 + rng.Next(4)),
                Difficulty = highRisk ? 0.5f + (float)rng.NextDouble() * 0.4f : 0.3f + (float)rng.NextDouble() * 0.4f,
                IsHighRisk = highRisk,
                GivesInspiration = inspirationType,
                GivesTechBoost = techBoost,
                GivesReputation = repTask
            });
        }
        TrimOutsourceOffers();
    }

    internal const int OpenOfferLimit = 8;

    internal void TrimOutsourceOffers()
    {
        int excess = OutsourceTaskPool.Count(t => !t.Accepted) - OpenOfferLimit;
        if (excess > 0) OutsourceTaskPool.RemoveAll(t => !t.Accepted && excess-- > 0);
    }

    private void ProcessOutsourceMonthly(Random rng)
    {
        OutsourceTaskPool.RemoveAll(task => task.AssignedTeam != null && !_teamMgr.Teams.Contains(task.AssignedTeam));
        foreach (var task in OutsourceTaskPool)
        {
            if (!task.Accepted || task.AssignedTeam == null || !task.AssignedTeam.Members.Any(GameDevManager.WorkingThisMonth)) continue;
            task.MonthsSpent++;
            task.AssignedTeam.OutsourceMonthsRemaining = Math.Max(0, task.Duration - task.MonthsSpent);
            if (task.MonthsSpent < task.Remaining) continue;

            float success = 0.5f + task.AssignedTeam.GetTotalSkillLevel(task.RequiredSkill) * 0.05f - task.Difficulty * 0.3f;
            bool won = rng.NextDouble() < Mathf.Clamp(success, 0.2f, 0.95f);
            task.AssignedTeam.Task = TeamTask.None;
            task.AssignedTeam.CurrentContract = null;
            task.AssignedTeam = null;
            task.Remaining = 0;
            if (won)
            {
                _res.EarnMoney(task.Reward, "outsource", task.Name, "cashbook.tx.contract_delivery");
                _res.GainInspiration(task.GivesInspiration ? 5 + rng.Next(11) : task.GivesReputation ? 2 : 3);
                ShowToast(Loc.Tr("toast.outsource_done"), Loc.TrF("development.contract.delivered", task.Name, task.Reward), DeskMint);
            }
            else ShowToast(task.Name, Loc.Tr("development.contract.failed"), DeskGold);
            RebuildHUDTabs();
        }
        OutsourceTaskPool.RemoveAll(t => t.Remaining <= 0);
    }

    // ══════════════════ 系统碰撞：员工满意度 + 债务连锁效应 ══════════════════
    // ══════════════════ 死亡螺旋安全网 ══════════════════
    /// <summary>资金紧张时提供紧急外包合同</summary>
    private void OfferEmergencyContract()
    {
        const string key = "emergency_contract";
        bool CanDeliver() => !_gameOver && Founder.HasCreated &&
            _empMgr.Employees.Any(employee => !employee.OnVacation && employee.TrainingLeaveMonths == 0 && employee.SickDays == 0);
        if (!CanDeliver() || GameMonth - _lastEmergencyOfferMonth < 6 || _studioEvents.Any(item => item.Key == key)) return;
        _lastEmergencyOfferMonth = GameMonth;

        float bailout = 50000 + GameMonth * 1000;
        bool settled = false;
        QueueStudioEvent(key, CanDeliver, Loc.Tr("popup.emergency"), Loc.TrF("popup.emergency_msg", _res.Money, bailout),
            new Color(0.9f, 0.3f, 0.1f), new StudioEventOption(Loc.Tr("popup.accept_out"), () =>
            {
                if (settled || !CanDeliver()) return false;
                settled = true;
                _res.EarnMoney(bailout, key);
                ShowPopup(Loc.Tr("popup.emergency_done"), Loc.TrF("popup.emergency_done_msg", bailout), new Color(0.9f, 0.6f, 0.2f));
                return true;
            }), StudioOption(Loc.Tr("popup.reject"), () => _achMgr.TrackRejectedTask()));
    }

    // ══════════════════ 粉丝请愿 ══════════════════
    // ══════════════════ 时代里程碑 ══════════════════
    private readonly HashSet<int> _triggeredEras = new();
    private int _lastEmergencyOfferMonth; // 紧急外包冷却

    private void TryEraMilestone()
    {
        int year = GameYear;
        if ((year == 5 || year == 10 || year == 15 || year == 20 || year == 25) && !_triggeredEras.Contains(year))
        {
            _triggeredEras.Add(year);
            string desc = year switch
            {
                5 => Loc.Tr("popup.era_desc_5"),
                10 => Loc.Tr("popup.era_desc_10"),
                15 => Loc.Tr("popup.era_desc_15"),
                20 => Loc.Tr("popup.era_desc_20"),
                25 => CompletedProjects().Count >= 20 ? Loc.Tr("popup.era_desc_25_legacy") : Loc.Tr("popup.era_desc_25_ongoing"),
                _ => Loc.Tr("popup.era_default")
            };
            string extra = "";
            var fanMgr = GetNodeOrNull<FanManager>("FanManager");
            var resMgr = GetNodeOrNull<ResourceManager>("ResourceManager");
            if (year is 5 or 15 && fanMgr != null)
            {
                int fans = year == 5 ? 1000 : 20000;
                fanMgr.ChangeFans(casual: fans);
                extra = "\n" + Loc.TrF("interface.era.casual", fans);
            }
            else if (year == 10 && fanMgr != null)
            {
                const int diehard = 200, casual = 5000;
                fanMgr.ChangeFans(diehard: diehard, casual: casual);
                extra = "\n" + Loc.TrF("interface.era.fans", diehard, casual);
            }
            else if (year is 20 or 25 && resMgr != null)
            {
                int bonus = year == 20 ? 500000 : 1000000;
                resMgr.EarnMoney(bonus, "era_milestone");
                extra = "\n" + Loc.TrF("interface.era.bonus", bonus);
            }
            ShowPopup(Loc.TrF("popup.era_title", year),
                $"{desc}{extra}\n\n{Loc.Tr("popup.era_hint")}", year switch { 5 => new Color(0.3f, 0.7f, 0.5f), 10 => new Color(0.7f, 0.5f, 0.3f), 15 => new Color(0.3f, 0.5f, 0.9f), 20 => new Color(0.6f, 0.3f, 0.8f), _ => new Color(0.6f, 0.6f, 0.2f) });
        }
    }

    /// <summary>时代的科技研发加速</summary>
    public float EraResearchSpeedMul => GameYear >= 20 ? 2f : GameYear >= 15 ? 1.5f : GameYear >= 10 ? 1.5f : 1f;
    private List<GameProject> CompletedProjects() => GetNode<GameDevManager>("GameDevManager").CompletedProjects;

    private void ProcessEmployeeSatisfaction()
    {
        var rng = new Random();
        float totalDebt = _debtMgr.ComputeTotalDebt();
        var storyEvt = GetNode<StoryEvents>("StoryEvents");

        float dailyCrowdingLoss = RoomManager.CrowdedDeskMonthlyLoss / (float)WorkMonthDays;
        // Other month-end events can change the roster.
        foreach (var emp in _empMgr.Employees.ToArray())
        {
            if (_gameOver) return;
            if (!_empMgr.Employees.Contains(emp)) continue;

            // 1. 满意度变化
            float satDelta = -emp.GetSatisfactionDecay(); // 自然衰减

            satDelta -= dailyCrowdingLoss * emp.CrowdedWorkdaysThisMonth;

            // 好友在身边+满意度
            foreach (var friendId in emp.Friends)
            {
                var friend = _empMgr.Employees.Find(e => e.Id == friendId);
                if (friend != null && _teamMgr.Teams.Any(t => t.Members.Contains(emp) && t.Members.Contains(friend)))
                    satDelta += 1.5f;
            }
            // 死对头在同一团队-满意度
            foreach (var rivalId in emp.Rivals)
            {
                var rival = _empMgr.Employees.Find(e => e.Id == rivalId);
                if (rival != null && _teamMgr.Teams.Any(t => t.Members.Contains(emp) && t.Members.Contains(rival)))
                    satDelta -= 2.5f;
            }

            // 高债务→全公司满意度下降
            if (totalDebt > 50) satDelta -= 1.5f;
            if (totalDebt > 80) satDelta -= 3.0f;

            // 高疲劳→不满
            if (emp.Fatigue > 70) satDelta -= 2.0f;
            if (emp.Fatigue > 90) satDelta -= 3.0f;

            // 太久没涨薪
            if (emp.CompanyYears > 1 && emp.Salary < 15000 + emp.CompanyYears * 5000)
                satDelta -= 1.5f;

            // 休假恢复满意度
            if (emp.OnVacation) satDelta += 8.0f;

            emp.Satisfaction = Mathf.Clamp(emp.Satisfaction + satDelta, 0, 100);

            var payReasons = SalaryRequest.MonthlyReasons(emp);
            if (totalDebt > 85 && !emp.HoldingGrudge && !emp.IsGrudgeTarget && rng.Next(100) < 5)
                payReasons |= PayReason.Debt;
            if (payReasons != PayReason.None) OfferStaffRetention(emp, payReasons);

            // 4. 倦怠→负灵感
            if (emp.Fatigue > 85 && rng.Next(100) < 20)
            {
                _res.Inspiration = Mathf.Max(0, _res.Inspiration - 3);
                ShowPopup(Loc.Tr("popup.burnout"), Loc.TrF("popup.burnout_msg", emp.DisplayName, emp.GetTraitsDesc()), new Color(0.6f, 0.3f, 0.6f));
            }

            // 5. 随机人格事件（降低频率）
            if (rng.Next(100) < 4)
                storyEvt.PickPersonalityEvent(emp);

            // 6. 病假
            if (rng.Next(100) < 6 && emp.Fatigue > 40)
            {
                emp.SickDays = 1 + rng.Next(3);
                ShowPopup(Loc.Tr("popup.sick"), Loc.TrF("popup.sick_msg", emp.DisplayName, emp.GetTraitsDesc(), emp.SickDays, emp.Fatigue), new Color(0.5f, 0.6f, 0.7f));
            }
        }

        // 7. 员工关系演化
        float avgSat = _empMgr.Employees
            .Where(e => e.Id != 1)
            .Select(e => e.Satisfaction)
            .DefaultIfEmpty(70).Average();
        bool allFatigued = _empMgr.Employees
            .Where(e => e.Id != 1)
            .All(e => e.Fatigue > 80);
        bool lowMorale = avgSat < 25 || (avgSat < 35 && allFatigued);

        if (lowMorale && _res.Money >= 25000)
        {
            // 自动团建安全网：全员强制带薪休假一周
            int relieved = 0;
            foreach (var t in _teamMgr.Teams)
            {
                if (_res.TeamBuilding(t)) relieved++;
            }
            if (relieved > 0)
            {
                string msg = Loc.TrF("popup.auto_teambuilding_msg", avgSat, relieved);
                ShowPopup(Loc.Tr("popup.auto_teambuilding"), msg, new Color(0.3f, 0.75f, 0.4f));
            }
        }

        if (!lowMorale && _empMgr.Employees.Count >= 2 && rng.Next(100) < 15)
        {
            var a = _empMgr.Employees[rng.Next(_empMgr.Employees.Count)];
            var b = _empMgr.Employees[rng.Next(_empMgr.Employees.Count)];
            if (a.Id != b.Id && !a.Friends.Contains(b.Id) && !a.Rivals.Contains(b.Id))
            {
                if (rng.Next(2) == 0)
                {
                    a.Friends.Add(b.Id);
                    b.Friends.Add(a.Id);
                    ShowPopup(Loc.Tr("popup.friend"), Loc.TrF("popup.friend_msg", a.DisplayName, b.DisplayName), new Color(0.3f, 0.8f, 0.4f));
                }
                else
                {
                    a.Rivals.Add(b.Id);
                    b.Rivals.Add(a.Id);
                    ShowPopup(Loc.Tr("popup.conflict_title"), Loc.TrF("popup.conflict_msg", a.DisplayName, b.DisplayName), new Color(0.9f, 0.5f, 0.2f));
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
                engine.AdvanceDevelopment(GameEngine.WorkPerMonth(engine.DevTeam, WorkMonthDays, settled: true));
                if (engine.DevMonthsRemaining <= 0)
                {
                    engine.IsDeveloping = false;
                    if (engine.DevTeam != null) engine.DevTeam.Task = TeamTask.None;
                    engine.DevTeam = null;
                    engine.Generation++;
                    _achMgr.TrackEngine(engine.Generation);
                    engine.Reputation += 5;
                    ShowPopup("🔧 " + Loc.Tr("ui.tech_complete"), Loc.TrF("ui.tech_complete_detail", engine.Name, engine.Generation), new Color(0.3f, 0.8f, 1f));
                }
                continue;
            }

            if (engine.BizModel == EngineBizModel.OpenSource)
                engine.Reputation += Math.Max(0, 100 - engine.Reputation) * .01f;
        }
    }

    internal void CheckEmptyOfficeEnding() => CheckEmptyOfficeEnding(Loc.Tr("ending.ending_empty_office.notice"));

    private void CheckEmptyOfficeEnding(string detail)
    {
        if (!Founder.HasCreated || _empMgr.Employees.Count != 0) return;
        ShowTerminalEnding(VictoryManager.EmptyOffice, Loc.Tr("ending.ending_empty_office.title"),
            detail, "EmptyOfficeNotice", "PlayEmptyOfficeEnding");
    }

    private void ShowGameOver() => ShowTerminalEnding(VictoryManager.Bankruptcy, Loc.Tr("ui.game_over").Split('\n', 2)[0],
        DefaultReport(), "BankruptcyNotice", "PlayBankruptcyEnding");

    private void ShowTerminalEnding(string endingId, string heading, string message, string noticeName, string buttonName)
    {
        if (_gameOver) return;
        var ending = VictoryManager.Endings.Single(entry => entry.Id == endingId);
        _gameOver = true;
        Paused = true;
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
        void PlayEnding()
        {
            if (layer.IsQueuedForDeletion() || !layer.IsInsideTree()) return;
            if (!EndingScreening.TryShow(this, ending, message, () =>
            {
                if (!IsInsideTree()) return;
                _finishedStudio = LegacyTalents;
                GetTree().Paused = false;
                BackToMainMenu();
            })) return;
            layer.QueueFree();
        }
        var play = WorkspaceUi.ActionButton(Loc.Tr("ending.play_bankruptcy"), PlayEnding, primary: true);
        play.Shortcut = new Shortcut { Events = new Godot.Collections.Array { new InputEventKey { Keycode = Key.Escape } } };
        play.Name = buttonName;
        content.AddChild(play);
        play.CallDeferred(Control.MethodName.GrabFocus);
        var delay = new Timer { WaitTime = 3, Autostart = true };
        layer.AddChild(delay);
        delay.Timeout += PlayEnding;
    }

    /// <summary>通用事件弹窗</summary>
    public void ShowEventPopup(string title, string message) => QueueStudioEvent(title, message, DeskTeal);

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

    internal DragPanel MakePanel(string title) => CreateManagementPanel(title, true);

    internal DragPanel MakeWorkspaceWindow(string title, Vector2 size, Vector2 minimumSize) =>
        CreateManagementPanel(title, true, size, minimumSize);

    private DragPanel CreateManagementPanel(string title, bool standardHeader,
        Vector2? preferredSize = null, Vector2? minimumSize = null)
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
        var matching = _openPanels.FirstOrDefault(window => !window.IsQueuedForDeletion() && !window.HasMeta("file_id") && window.GetMeta("desk_page_title", "").AsString() == title);
        Vector2? previousPosition = matching?.Position;
        if (matching != null)
        {
            if (matching.HasMeta(DeskReturnAction)) p.SetMeta(DeskReturnAction, matching.GetMeta(DeskReturnAction));
            p.Size = matching.Size;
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
        Theme.ApplyLabel(tl, 20, DeskPaper);

        var cb = Theme.CreateButton("✕", () => CloseManagementPanel(p));
        BusinessButtonColors(cb, DeskSlate, DeskPaper);
        cb.TooltipText = BusinessText("关闭（Esc）", "Close (Esc)");
        p.AddChild(cb);
        cb.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        cb.OffsetLeft = -UIScale * 46; cb.OffsetRight = -UIScale * 10;
        cb.OffsetTop = UIScale * 5; cb.OffsetBottom = UIScale * 35;
        p.AddMinimizeButton(title, cb);

        PushPanel(p);
        if (previousPosition.HasValue) p.Position = previousPosition.Value;
        if (animate)
        {
            p.Modulate = new Color(1, 1, 1, .68f);
            p.CreateTween().TweenProperty(p, "modulate:a", 1f, .16).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        }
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
    // 旧科技入口沿用原标签 ID，统一进入 AI 研发。

    private void ShowTechPanel() => OpenDeskChild(ShowAiResearchDesk, () => OnTabClick(0));

    /// <summary>引擎迭代抉择弹窗</summary>
    public void ShowEngineIterationPopup(TechInfo tech, TechManager techMgr)
    {
        CloseAll();


        var vp = GetViewport().GetVisibleRect().Size;
        var S = (Func<float, float>)(v => v * UIScale);
        float pw = S(480), ph = S(270);
        float px = (vp.X - pw) / 2, py = (vp.Y - ph) / 2;

        _openPanel = new DragPanel { Position = new(px, py), Size = new(pw, ph) };
        _openPanel.MouseFilter = Control.MouseFilterEnum.Stop;
        ((DragPanel)_openPanel).SetScale(UIScale);
        _openPanel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = Colors.White,
            BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
            BorderColor = new Color(0.8f, 0.5f, 0.2f, 0.6f),
            CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10, CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10
        });
        PushPanel(_openPanel);
        RegisterLesson(_openPanel, "engine_iteration", "tut.window.engine");

        var tl = new Label { Text = Loc.TrF("ui.engine_iter_title", techMgr.EngineGeneration, tech.Name), Position = new(S(20), S(16)), Size = new(pw - S(40), S(30)) };
        tl.AddThemeFontSizeOverride("font_size", 17);
        tl.AddThemeColorOverride("font_color", new Color(0.10f, 0.14f, 0.22f));
        _openPanel.AddChild(tl);

        var details = new Label { Text = Loc.Tr("ui.engine_iter_desc"), Position = new(S(20), S(56)), Size = new(pw - S(40), S(20)) };
        details.AddThemeFontSizeOverride("font_size", 12);
        details.AddThemeColorOverride("font_color", new Color(0.35f, 0.38f, 0.42f));
        _openPanel.AddChild(details);

        var addBtn = new Button { Text = Loc.Tr("dev.engine_add_feature"), Position = new(S(20), S(100)), Size = new(pw / 2 - S(30), S(70)) };
        addBtn.AddThemeFontSizeOverride("font_size", 12);
        addBtn.Pressed += () =>
        {
            techMgr.AddEngineFeature();
            var debtMgr = GetNode<TechDebtManager>("TechDebtManager");
            if (debtMgr != null) debtMgr.CheckThresholds();
            PopTopPanel();

        };
        _openPanel.AddChild(addBtn);

        var refactorBtn = new Button { Text = Loc.Tr("ui.engine_refactor"), Position = new(pw / 2 + S(10), S(100)), Size = new(pw / 2 - S(30), S(70)) };
        refactorBtn.AddThemeFontSizeOverride("font_size", 12);
        refactorBtn.Pressed += () =>
        {
            techMgr.FullEngineRefactor();
            var debtMgr = GetNode<TechDebtManager>("TechDebtManager");
            if (debtMgr != null) debtMgr.CheckThresholds();
            PopTopPanel();

        };
        _openPanel.AddChild(refactorBtn);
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

    private readonly Queue<(string title, string message, Color color)> _noticeQueue = new();

    // The duration argument is retained for existing callers. Notices stay until acknowledged.
    public void ShowToast(string title, string message, Color titleColor, float duration = 6f)
    {
        _noticeQueue.Enqueue((title, message, titleColor));
        ShowNextStudioNotice();
    }

    private void ShowNextStudioNotice()
    {
        if (!IsInstanceValid(_desk) || !_desk.IsInsideTree() ||
            IsInstanceValid(_noticePanel) && _noticePanel.IsInsideTree() ||
            !_noticeQueue.TryPeek(out var entry)) return;
        var (title, message, titleColor) = entry;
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
        _desk.AddChild(notice);
        _desk.MoveChild(notice, 0);
        notice.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight);
        notice.AddThemeStyleboxOverride("panel", Theme.Panel(new Color("faf7f0"),
            Theme.TextPrimary.Lerp(titleColor, .45f), 8, 1));

        var content = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        content.AddThemeConstantOverride("separation", (int)gap);
        notice.AddChild(content);
        content.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        content.OffsetLeft = content.OffsetTop = padding;
        content.OffsetRight = content.OffsetBottom = -padding;
        var heading = new Label { Name = "NoticeHeading", Text = title, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore };
        Theme.ApplyLabel(heading, 14, Theme.TextPrimary.Lerp(titleColor, .45f));
        content.AddChild(heading);
        var scroll = new ScrollContainer { Name = "NoticeBody", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            MouseFilter = Control.MouseFilterEnum.Pass, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        content.AddChild(scroll);
        var body = new Label { Text = message, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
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
            float width = Mathf.Min(Scale(340), viewportSize.X - Scale(32));
            float textWidth = Mathf.Max(1, width - padding * 2);
            float TextHeight(Label label) => label.GetThemeFont("font").GetMultilineStringSize(label.Text,
                HorizontalAlignment.Left, textWidth, label.GetThemeFontSize("font_size"),
                brkFlags: TextServer.LineBreakFlag.Mandatory | TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.Adaptive).Y;
            float titleHeight = Mathf.Max(TextHeight(heading), heading.GetMinimumSize().Y);
            float bodyHeight = Mathf.Max(TextHeight(body), body.GetMinimumSize().Y);
            float maxHeight = Mathf.Max(74, viewportSize.Y - DeskNewsBottomInset - StudioMessagesTop - StudioMessageGap - 110);
            float height = Mathf.Min(Mathf.Min(Mathf.Floor(viewportSize.Y * .45f), maxHeight),
                Mathf.Max(Scale(74), Mathf.Ceil(titleHeight + bodyHeight + padding * 2 + gap + Scale(2))));
            notice.OffsetRight = -Scale(16);
            notice.OffsetLeft = notice.OffsetRight - width;
            notice.OffsetBottom = -DeskNewsBottomInset;
            notice.OffsetTop = notice.OffsetBottom - height;
            ReserveStudioNoticeSpace(height);
        }
        viewport.SizeChanged += FitNotice;
        body.MinimumSizeChanged += FitNotice;
        heading.MinimumSizeChanged += FitNotice;
        notice.TreeExiting += () => { if (IsInstanceValid(viewport)) viewport.SizeChanged -= FitNotice; };
        FitNotice();
        notice.GuiInput += input =>
        {
            if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } || _noticePanel != notice) return;
            notice.AcceptEvent();
            AcknowledgeStudioNotice();
        };
        AnimateStudioMessage(notice, .20f, .35f);
    }

    private void AcknowledgeStudioNotice()
    {
        if (!_noticeQueue.TryDequeue(out _)) return;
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
        QueueStudioEvent(title, message, titleColor);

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

    private void ShowAnnualAwards()
    {
        int year = GameYear;
        var thisYearGames = _devMgr.CompletedProjects
            .Where(p => (int)(p.DevLog.FirstOrDefault()?.Length ?? 0) != 0)
            .ToList();
        if (thisYearGames.Count == 0) return;

        var bestGame = thisYearGames.OrderByDescending(p => p.FinalScore).First();
        var rng = new Random(year * 137);

        // 只发一条简短新闻通知，不弹窗
        _competitor.PushNews("🏆", Loc.TrF("misc.best_game", year), Loc.TrF("interface.awards.score", bestGame.Name, bestGame.FinalScore),
            new Color(0.9f, 0.75f, 0.15f));

        // AI公司也有概率拿奖
        var aiBest = _competitor.Studios
            .SelectMany(s => s.Releases.Where(r => r.ReleaseMonth > (GameMonth - 12)).Select(r => (s, r)))
            .OrderByDescending(x => x.r.Score)
            .FirstOrDefault();
        if (aiBest.s != null && rng.Next(100) < 40)
            _competitor.PushNews("🌟", Loc.TrF("interface.awards.rival_title", aiBest.s.Name), Loc.TrF("interface.awards.rival_score", aiBest.r.Name, aiBest.r.Score),
                new Color(0.7f, 0.7f, 0.75f));
    }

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
    private readonly Dictionary<Panel, Action> _rosterRefreshers = new();
    private double _rosterRefreshTime;

    private void RefreshRosterWindows()
    {
        if (_rosterRefreshers.Count == 0) return;
        _selectedEmployees.IntersectWith(_empMgr.Employees.Select(employee => employee.Id));
        foreach (var (panel, refresh) in _rosterRefreshers)
            if (!panel.IsQueuedForDeletion()) refresh();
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
        _rosterRefreshers.Add(panel, Update);
        panel.TreeExiting += () => _rosterRefreshers.Remove(panel);
        Update();
    }

    private void AddEmployeeRosterState(ref HashCode hash, Employee employee)
    {
        hash.Add(employee);
        hash.Add(employee.Name);
        hash.Add(employee.CurrentTalentRank);
        hash.Add(employee.MatchedPayRank);
        hash.Add(employee.AgeYears(GameMonth));
        int monthsBeforeRetirement = employee.MonthsBeforeRetirement(GameMonth);
        if (monthsBeforeRetirement <= 12) hash.Add(monthsBeforeRetirement);
        hash.Add(employee.TeamName);
        hash.Add(employee.Salary);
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
        foreach (var skill in employee.Skills.Values) hash.Add(skill.Level);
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
                header.AddChild(TeamCell(Loc.Tr(headers[col]), col, DeskSlate));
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
            body.AddChild(_teamScroll);
            var botBar = new HFlowContainer { Name = "TeamActions" };
            botBar.AddThemeConstantOverride("h_separation", 8);
            body.AddChild(botBar);

            var createTeamBtn = MkPButton(Loc.Tr("panel.btn_create_team"), 140, 32);
            WorkspaceUi.ButtonStyle(createTeamBtn, primary: true);
            createTeamBtn.Pressed += () => ShowTeamNameDialog(includeUnassigned: true);
            botBar.AddChild(createTeamBtn);
            var auto = Theme.CreateButton(Loc.Tr("interface.team.auto"), () => {
                _teamMgr.AutoOrganize();
                RefreshRosterWindows();
            });
            auto.TooltipText = Loc.TrF("interface.team.auto_hint", TeamManager.AutoTeamSize);
            botBar.AddChild(auto);

            var viewAllBtn = MkPButton(Loc.Tr("panel.btn_view_all"), 160, 32);
            WorkspaceUi.ButtonStyle(viewAllBtn);
            viewAllBtn.Pressed += () => ShowAllEmployeesPanel();
            botBar.AddChild(viewAllBtn);

            var recruitBtn = MakeTalentEntryButton();
            botBar.AddChild(recruitBtn);

            var list = _teamList;
            var scroll = _teamScroll;
            TrackRoster(p, TeamOverviewSignature, () => {
                auto.Disabled = _teamMgr.GetIdleEmployees().Count == 0;
                ReplaceRosterRows(list, scroll, () => BuildTeamOverviewRows(list));
            });
        }
        RaiseManagementPanel(_teamPanel);
    }

    internal int TeamOverviewSignature()
    {
        var hash = new HashCode();
        hash.Add(_empMgr.Employees.Count);
        hash.Add(_empMgr.Employees.Sum(e => e.Salary));
        hash.Add(_teamMgr.GetIdleEmployees().Count);
        foreach (var team in _teamMgr.Teams)
        {
            hash.Add(team);
            hash.Add(team.Name);
            hash.Add(team.Members.Count);
            hash.Add(team.Members.Sum(e => e.Salary));
            hash.Add(team.Task);
            hash.Add(team.CurrentProject?.Name);
            hash.Add(team.TargetTech?.Name);
            hash.Add(team.CurrentContract?.Name);
            hash.Add(team.OutsourceMonthsRemaining);
            hash.Add(team.VacationDaysRemaining);
            foreach (var member in team.Members) hash.Add(member.Fatigue);
        }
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
        }

        // ── 汇总行 ──
        int totalEmp = _empMgr.Employees.Count;
        float totalSalary = _empMgr.Employees.Sum(e => e.Salary);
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
        sumHb.AddChild(TeamCell(Loc.TrF("ui.people_count", totalEmp), 1, DeskInk));
        sumHb.AddChild(TeamCell(Loc.TrF("ui.monthly", totalSalary), 2, DeskTeal));
        sumHb.AddChild(TeamCell(Loc.TrF("panel.team_summary_unassigned", idleEmp), 3, DeskSlate));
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

    private Label TeamCell(string text, int column, Color color)
    {
        var label = MkPLabel(text, 12, color);
        label.MouseFilter = Control.MouseFilterEnum.Ignore;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.CustomMinimumSize = new(UIScale * (column switch { 0 => 94, 1 => 45, 2 => 75, 3 => 85, _ => 86 }), 0);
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

        float teamSalary = team.Members.Sum(m => m.Salary);
        string taskInfo = team.Task switch
        {
            TeamTask.DevelopGame when team.CurrentProject?.Phase == DevPhase.ConceptPlanning => Loc.Tr("stage_plan.concept"),
            TeamTask.DevelopGame => Loc.TrF("status.developing_game", team.CurrentProject?.Name ?? "???"),
            TeamTask.ResearchTech => Loc.TrF("status.researching", team.TargetTech?.Name ?? "???"),
            TeamTask.Outsource => Loc.TrF("status.outsourcing_n", team.CurrentContract?.Name ?? "?", team.OutsourceMonthsRemaining),
            TeamTask.Refactor => Loc.Tr("status.refactoring"),
            TeamTask.DevelopEngine => Loc.Tr("status.developing_engine"),
            _ => Loc.Tr("status.idle")
        };
        Color taskColor = team.Task == TeamTask.None ? new Color(0.15f, 0.5f, 0.15f) : new Color(0.55f, 0.35f, 0.1f);

        hb.AddChild(TeamCell(team.Name, 0, DeskInk));
        hb.AddChild(TeamCell(Loc.TrF("ui.people_count", team.Members.Count), 1, DeskInk));
        hb.AddChild(TeamCell(Loc.TrF("ui.monthly", teamSalary), 2, DeskInk));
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
        var p = MakeWorkspaceWindow(team.Name, new(650, 440), new(420, 270));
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
            var label = MkPLabel(Loc.Tr(columns[i]), 12, DeskInk);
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
        var bbq = Theme.CreateButton(Loc.Tr("panel.btn_bbq"), () => {
            if (!_teamMgr.Teams.Contains(team)) return;
            if (_res.TeamBuilding(team))
            {
                ShowToast(Loc.Tr("toast.team_building_title"), Loc.TrF("toast.team_building_msg", team.Name), new Color(0.3f, 0.7f, 0.4f));
                RefreshRosterWindows();
            }
            else ShowToast(Loc.Tr("toast.funds_low"), Loc.TrF("toast.funds_need", 20000), new Color(0.9f, 0.3f, 0.2f));
        });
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
            if (enabled) team.ScheduleAutoVacation();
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
            float teamSalary = source.Sum(e => e.Salary);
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
            AddL($"¥{emp.Salary:N0}", S(75), 38, 51, 76);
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

    /// <summary>单击3D小人：关闭所有弹窗，打开员工菜单</summary>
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
        menu.AddItem(Loc.Tr("menu.fire"), 5);
        menu.AddSeparator();
        menu.AddItem(Loc.Tr("menu.close"), 6);

        menu.Position = (Vector2I)(GetViewport().GetMousePosition());
        menu.Size = new Vector2I(180, 0);

        menu.IdPressed += (long id) =>
        {
            if (!_empMgr.Employees.Contains(emp)) { menu.QueueFree(); return; }
            if ((id == 1 || id == 3) && fromTeam != _teamMgr.TeamOf(emp)) { menu.QueueFree(); return; }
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
                    if (fromTeam != null)
                    {
                        if (fromTeam.Captain != null) fromTeam.Captain.IsCaptain = false;
                        emp.IsCaptain = true;
                        fromTeam.Captain = emp;
                        RefreshRosterWindows();
                        ShowToast(Loc.Tr("toast.captain_set"), Loc.TrF("toast.captain_msg", emp.DisplayName, fromTeam.Name), new Color(0.3f, 0.7f, 0.4f));
                    }
                    break;
                case talentId:
                    ShowEmployeeTalent(emp);
                    break;
                case trainId:
                    if (_res.TrainEmployee(emp, allSkills: true))
                    {
                        RefreshRosterWindows();
                        ShowToast(Loc.Tr("toast.training_start"), Loc.TrF("toast.training_msg", emp.DisplayName), Theme.Success);
                    }
                    else if (_res.Money < ResourceManager.TrainingFee)
                        ShowToast(Loc.Tr("toast.funds_low"), Loc.TrF("toast.funds_need", ResourceManager.TrainingFee), Theme.Danger);
                    break;
                case 5: // 解雇
                    _empMgr.DismissEmployee(emp);
                    RefreshRosterWindows();
                    if (!_empMgr.Employees.Contains(emp)) ShowToast(Loc.Tr("toast.fired"), Loc.TrF("toast.fired_msg", emp.DisplayName), new Color(0.8f, 0.2f, 0.2f));
                    break;
            }
            _ctxMenuOpen = false; menu.QueueFree();
        };
        menu.PopupHide += () => { _ctxMenuOpen = false; menu.QueueFree(); };

        _uiLayer.AddChild(menu);
        _ctxMenuOpen = true;
        menu.PopupHide += () => _ctxMenuOpen = false;
        menu.Popup();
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

        menu.Position = (Vector2I)(GetViewport().GetMousePosition());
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
                if (!_empMgr.Employees.Contains(emp) || idle.Count == 0) { menu.QueueFree(); return; }
                var members = idle.OrderByDescending(member => member == emp).Take(TeamManager.AutoTeamSize).ToList();
                var captain = members.FirstOrDefault(e => e.CanMentor);
                var newTeam = _teamMgr.CreateTeam(null, members, captain);
                ShowToast(Loc.Tr("toast.team_created"), Loc.TrF("toast.team_created_msg", newTeam.Name, members.Count), new Color(0.3f, 0.7f, 0.5f));
            }
            menu.QueueFree();
        };
        menu.PopupHide += () => menu.QueueFree();

        _uiLayer.AddChild(menu);
        menu.Popup();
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

        menu.Position = (Vector2I)(GetViewport().GetMousePosition());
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
                    int trained = 0;
                    foreach (var employee in tRef.Members.Where(e => e.CanTrain(GameMonth)).ToList())
                        if (_res.TrainEmployee(employee, allSkills: true)) trained++;
                    ShowToast(Loc.Tr("toast.group_train"), Loc.TrF("interface.team.trained", tRef.Name, trained, trained * ResourceManager.TrainingFee), new Color(0.3f, 0.7f, 0.5f));
                    RefreshRosterWindows();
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
        menu.Popup();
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
        menu.AddItem(Loc.Tr("menu.batch_fire_item"), 3);
        menu.AddItem(Loc.Tr("menu.close"), 4);

        menu.Position = (Vector2I)(GetViewport().GetMousePosition());
        menu.Size = new Vector2I(240, 0);

        menu.IdPressed += (long id) =>
        {
            switch (id)
            {
                case 1: // 批量培训
                    int cost = 0, done = 0;
                    foreach (var e in employees.Where(e => e.CanTrain(GameMonth)))
                    {
                        if (_res.TrainEmployee(e, allSkills: true))
                        {
                            done++;
                            cost += ResourceManager.TrainingFee;
                        }
                        else break;
                    }
                    ShowToast(Loc.Tr("toast.batch_train"), Loc.TrF("toast.batch_train_msg", done, cost), new Color(0.3f, 0.7f, 0.5f));
                    _selectedEmployees.Clear();
                    RefreshRosterWindows();
                    break;
                case 2: // 分配团队
                    ShowBatchAssignPopup(employees);
                    break;
                case 3: // 解雇全部
                    foreach (var e in employees)
                    {
                        _empMgr.DismissEmployee(e);
                        _selectedEmployees.Remove(e.Id);
                    }
                    int dismissed = employees.Count(employee => !_empMgr.Employees.Contains(employee));
                    ShowToast(Loc.Tr("toast.batch_fire"), Loc.TrF("toast.batch_fire_msg", dismissed), new Color(0.8f, 0.2f, 0.2f));
                    RefreshRosterWindows();
                    break;
            }
            _ctxMenuOpen = false; menu.QueueFree();
        };
        _ctxMenuOpen = true;
        menu.PopupHide += () => { _ctxMenuOpen = false; menu.QueueFree(); };
        _uiLayer.AddChild(menu);
        menu.Popup();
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
        menu.Position = (Vector2I)(GetViewport().GetMousePosition());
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
        menu.Popup();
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
        void AddHCol(string label, float w)
        {
            var l = MkPLabel(label, 12, new Color(0.08f, 0.12f, 0.2f));
            l.CustomMinimumSize = new(w, 0);
            l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            header.AddChild(l);
        }
        AddHCol(" "+Loc.Tr("panel.col_employee"), UIScale * 135);
        AddHCol(Loc.Tr("panel.col_level"), UIScale * 50);
        AddHCol(Loc.Tr("panel.col_status"), UIScale * 55);
        AddHCol(Loc.Tr("panel.col_team"), UIScale * 85);
        AddHCol(Loc.Tr("panel.col_salary"), UIScale * 80);
        AddHCol(Loc.Tr("panel.col_fatigue"), UIScale * 60);
        AddHCol(Loc.Tr("panel.col_satisfaction"), UIScale * 60);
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
            AddL($"¥{emp.Salary:N0}", UIScale * 80, 15, 25, 30);
            AddL($"{emp.Fatigue:F0}%", UIScale * 60, (int)(fatigueC.R * 255), (int)(fatigueC.G * 255), (int)(fatigueC.B * 255));
            AddL($"{emp.Satisfaction:F0}%", UIScale * 60, (int)(satC.R * 255), (int)(satC.G * 255), (int)(satC.B * 255));

            AttachEmpClickHandler(pc, emp, ei, source);
            list.AddChild(pc);
        }

        // 汇总行在列表末尾
        int totalEmp = source.Count;
        float totalSalary = source.Sum(e => e.Salary);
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
        var panel = MakeWorkspaceWindow(Loc.Tr("desk.nav_room"), new Vector2(560, 440), new Vector2(320, 270));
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
        var next = WorkspaceUi.Card(body);
        if (!HouseData.CanUpgrade(tier))
        {
            WorkspaceUi.Heading(next, BusinessText("已拥有最大地块", "Largest plot owned"));
            return;
        }
        var nextTier = HouseData.NextTier(tier);
        var info = HouseData.Data[nextTier];
        var grid = StudioRoom.BuildGridSize(nextTier);
        var rent = _roomMgr.TotalMonthlyRent + _roomMgr.RentWithTalent(info.MonthlyRent - HouseData.Data[tier].MonthlyRent);
        WorkspaceUi.Heading(next, BusinessText("下一块地 · ", "Next plot · ") + nextTier.Name(),
            BusinessText($"{grid.X} × {grid.Y} 格　·　每月 ¥{rent:N0}", Loc.InlineFormat($"{grid.X} × {grid.Y} tiles  ·  ¥{rent:N0}/month")));
        var buy = WorkspaceUi.ActionButton(BusinessText($"购买地块　¥{info.MoveCost:N0}", Loc.InlineFormat($"Buy plot　¥{info.MoveCost:N0}")), () => {
            if (_roomMgr.MoveToBiggerHouse()) ShowRoomPanel();
            else ShowToast(Loc.Tr("desk.nav_room"), BusinessText("未能购买地块，请检查可用资金。", "Could not buy this plot. Check available funds."), DeskGold);
        }, primary: true);
        next.AddChild(buy);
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
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var page = WorkspaceUi.Stack(12);
        scroll.AddChild(page);
        AddWindowGuide(page, "contracts");
        var content = WorkspaceUi.Stack(12);
        page.AddChild(content);
        void Render()
        {
            if (!IsInstanceValid(window) || window.IsQueuedForDeletion()) return;
            WorkspaceUi.Clear(content);
            TrimOutsourceOffers();
            WorkspaceUi.Heading(content, Loc.Tr("workui.contract.offers"), Loc.TrF("workui.contract.rotation", OpenOfferLimit));
            if (!OutsourceTaskPool.Any(t => !t.Accepted))
                WorkspaceUi.Card(content).AddChild(WorkspaceUi.Text(Loc.Tr("dev.no_contracts"), 13, WorkspaceUi.Muted));
            foreach (var task in Enumerable.Reverse(OutsourceTaskPool).Where(t => !t.Accepted))
            {
                var entry = WorkspaceUi.Card(content);
                entry.AddChild(WorkspaceUi.Text(task.Name, 16));
                entry.AddChild(WorkspaceUi.Text(Loc.TrF("workui.contract.terms", task.RequiredSkill.Name(), task.RequiredLevel, task.Duration), 13, WorkspaceUi.Muted));
                entry.AddChild(WorkspaceUi.Text(Loc.TrF("workui.contract.reward", task.Reward), 15, DeskTeal));
                var actions = WorkspaceUi.Actions();
                actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("dev.take_contract"), () => ShowContractTeamPicker(task, Render), primary: true));
                actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("popup.reject"), () => { if (RejectOutsourceOffer(task)) Render(); }));
                entry.AddChild(actions);
            }
            var active = _teamMgr.Teams.Where(team => team.Task == TeamTask.Outsource && team.CurrentContract is { DeliveryTask: null }).ToArray();
            var accepted = OutsourceTaskPool.Where(t => t.Accepted).ToArray();
            if (active.Length + accepted.Length == 0) return;
            WorkspaceUi.Heading(content, Loc.Tr("dev.outsource_in_progress"));
            foreach (var task in accepted)
            {
                var entry = WorkspaceUi.Card(content, rail: DeskTeal);
                entry.AddChild(WorkspaceUi.Text(task.Name, 16));
                entry.AddChild(WorkspaceUi.Text(Loc.TrF("devmenu.in_progress", task.MonthsSpent, task.Duration), 13, WorkspaceUi.Muted));
            }
            foreach (var team in active)
            {
                var entry = WorkspaceUi.Card(content, rail: DeskTeal);
                entry.AddChild(WorkspaceUi.Text(team.CurrentContract.Value.Name, 16));
                entry.AddChild(WorkspaceUi.Text(Loc.TrF("workui.contract.remaining", team.Name, team.OutsourceMonthsRemaining), 13, WorkspaceUi.Muted));
            }
        }
        Render();
        int lastMonth = GameMonth;
        var timer = new Timer { WaitTime = .5, Autostart = true };
        window.AddChild(timer);
        timer.Timeout += () => { if (lastMonth != GameMonth) { lastMonth = GameMonth; Render(); } };
    }

    private void ShowContractTeamPicker(OutsourceTask task, Action refresh)
    {
        if (task.Accepted || !OutsourceTaskPool.Contains(task)) return;
        var idleTeams = _teamMgr.Teams.Where(team => team.Task == TeamTask.None && team.Members.Count > 0).ToArray();
        if (idleTeams.Length == 0)
        {
            ShowToast(Loc.Tr("dev.no_idle_team"), Loc.Tr("dev.no_idle_team_msg"), DeskGold);
            return;
        }
        var picker = MakeWorkspaceWindow(Loc.Tr("dev.assign_team"), new(470, 360), new(350, 230));
        RegisterLesson(picker, "contract_team", "money.contracts");
        var scroll = AddScroll(picker);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var content = WorkspaceUi.Stack();
        scroll.AddChild(content);
        float quotedDeposit = OutsourceContract.DepositFor(task.Reward);
        WorkspaceUi.Heading(content, task.Name, Loc.TrF("development.contract.split", quotedDeposit, task.Reward - quotedDeposit));
        content.AddChild(WorkspaceUi.Text(Loc.TrF("development.contract.need_team", task.RequiredSkill.Name(), task.RequiredLevel), 13, WorkspaceUi.Muted));
        var choices = WorkspaceUi.Card(content);
        Team selected = null;
        var group = new ButtonGroup();
        var accept = WorkspaceUi.ActionButton(Loc.Tr("dev.take_contract"), () =>
        {
            if (!task.Accepted && OutsourceTaskPool.Contains(task))
            {
                if (!_teamMgr.CanTakeContract(selected, task.RequiredSkill, task.RequiredLevel))
                {
                    ShowToast(Loc.Tr("devmenu.no_team"), Loc.TrF("development.contract.need_team", task.RequiredSkill.Name(), task.RequiredLevel), DeskGold);
                    return;
                }
                OutsourceTaskPool.Remove(task);
                float deposit = _teamMgr.StartPrepaidContract(selected, new OutsourceContract
                {
                    Name = task.Name, Difficulty = task.Difficulty > .7f ? OutsourceDifficulty.Hard : task.Difficulty > .4f ? OutsourceDifficulty.Medium : OutsourceDifficulty.Easy,
                    RequiredMonths = task.Duration, Payment = task.Reward, PenaltyRate = .2f,
                    PrimarySkill = task.RequiredSkill, MinSkillLevel = task.RequiredLevel, ExpReward = 5
                });
                ShowToast(Loc.Tr("interface.contract.accepted"), Loc.TrF("workui.contract.deposit", task.Name, deposit), DeskMint);
                RebuildHUDTabs();
            }
            CloseManagementPanel(picker);
            refresh();
        }, primary: true);
        accept.Disabled = true;
        foreach (var team in idleTeams)
        {
            int level = team.GetTotalSkillLevel(task.RequiredSkill);
            var check = new CheckBox { Text = $"{team.Name}  ·  {task.RequiredSkill.Name()} Lv{level}",
                ButtonGroup = group, Disabled = !_teamMgr.CanTakeContract(team, task.RequiredSkill, task.RequiredLevel),
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, TooltipText = team.Name,
                CustomMinimumSize = new(0, 32) };
            Theme.StyleToggle(check, DeskInk);
            check.Toggled += enabled =>
            {
                if (!enabled) return;
                selected = team;
                accept.Disabled = false;
            };
            choices.AddChild(check);
        }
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
        void AddHCol(string label, float w)
        {
            var l = MkPLabel(label, 12, new Color(0.08f, 0.12f, 0.2f));
            l.CustomMinimumSize = new(w, 0);
            header.AddChild(l);
        }
        AddHCol(" " + Loc.Tr("panel.col_employee"), UIScale * 180);
        AddHCol(Loc.Tr("panel.col_level"), UIScale * 50);
        AddHCol(Loc.Tr("panel.col_team"), UIScale * 100);
        AddHCol(Loc.Tr("panel.col_satisfaction"), UIScale * 80);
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

        // 快捷操作按钮行
        var opsRow = WorkspaceUi.Actions();
        opsRow.AddThemeConstantOverride("h_separation", (int)(UIScale * 6));
        var pubBtn = MkPButton(Loc.Tr("fin.pub_center"), 100, 30);
        pubBtn.AddThemeFontSizeOverride("font_size", 12);
        pubBtn.Pressed += () => { _openPopup?.Close(); _openPopup = new DevMenu(this); _openPopup.RenderPublishingCenter(); };
        opsRow.AddChild(pubBtn);
        var finBtn = MkPButton(Loc.Tr("fin.finance_ops"), 80, 30);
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
        var cash = WorkspaceUi.Text("", 26, DeskGold); metrics.AddChild(cash);
        var flow = WorkspaceUi.Text("", 15, DeskPaper); metrics.AddChild(flow);
        var total = WorkspaceUi.Text("", 14, DeskMint); metrics.AddChild(total);
        var engine = WorkspaceUi.Text("", 14, DeskMint); metrics.AddChild(engine);
        var costs = WorkspaceUi.Text("", 14, DeskPaper); metrics.AddChild(costs);
        var refreshSolvency = AddSolvencyCard(c);
        c.AddChild(opsRow);
        var refreshCashbook = AddCashbook(c, cashbookTopic, exactDetail);
        if (cashbookTopic != null) c.MoveChild(c.GetNode("Cashbook"), 0);
        var audience = WorkspaceUi.Card(c);
        var fans = BusinessLabel(audience, "", "");
        var evtBtn = MkPButton(Loc.Tr("fin.fan_event_btn"), 200, 32);
        WorkspaceUi.ButtonStyle(evtBtn, primary: true);
        evtBtn.AddThemeStyleboxOverride("disabled", BusinessSurface(new Color("e2e5df"), 9, 5));
        evtBtn.AddThemeColorOverride("font_disabled_color", DeskMuted);
        evtBtn.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        audience.AddChild(evtBtn);
        var eventHint = BusinessLabel(audience, "", "");
        evtBtn.Pressed += () => { if (_fanMgr.HoldFanEvent(50000)) Refresh(); };
        void Refresh()
        {
            refreshSolvency();
            refreshCashbook();
            cash.Text = Loc.TrF("fin.cash_fmt", _res.Money);
            flow.Text = Loc.TrF(_res.MonthlyLedgerClosed ? "fin.closed_flow" : "fin.monthly_fmt", _res.MonthlyIncome, _res.MonthlyExpense);
            total.Text = Loc.TrF("fin.total_rev_fmt", _res.TotalRevenue);
            engine.Text = Loc.TrF("fin.engine_inc_fmt", _res.EngineIncome);
            costs.Text = Loc.TrF(_res.MonthlyLedgerClosed ? "fin.closed_payroll" : "fin.expense_fmt", _res.SalaryExpense, _roomMgr.TotalMonthlyRent);
            fans.Text = Loc.TrF("fin.fan_fmt", _fanMgr.CasualFans, _fanMgr.DiehardFans, _fanMgr.GetGuaranteedSales());
            evtBtn.Disabled = !_fanMgr.CanHoldFanEvent(50000);
            eventHint.Text = _fanMgr.FanEventCooldown > 0
                ? BusinessText($"距离下一次见面会还有 {_fanMgr.FanEventCooldown:F0} 个月。", Loc.InlineFormat($"Next fan event in {_fanMgr.FanEventCooldown:F0} months."))
                : _fanMgr.CasualFans < 10 ? BusinessText("有 10 名路人粉后可举办。", "You need at least 10 casual fans to hold an event.")
                : _res.Money < 50000 ? BusinessText("举办活动需要 ¥50,000。", "A fan event costs ¥50,000.")
                : BusinessText($"预计将 {_fanMgr.CasualFans / 10:N0} 名路人粉转为死忠粉。", Loc.InlineFormat($"This event will convert {_fanMgr.CasualFans / 10:N0} casual fans into diehard fans."));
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
            var indexLabel = WorkspaceUi.Text(Loc.TrF("ui.market_index", indexVal), 19);
            var phaseLabel = WorkspaceUi.Text(_competitor.MarketPhase, 13, DeskSlate);
            market.AddChild(indexLabel);
            market.AddChild(phaseLabel);
            void RefreshMarket()
            {
                if (p != _companyPanel || p.IsQueuedForDeletion() || !p.IsInsideTree()) return;
                indexLabel.Text = Loc.TrF("ui.market_index", CalcMarketIndex());
                phaseLabel.Text = _competitor.MarketPhase;
                ShowCompanyPanel();
            }
            _competitor.CompanyMarketChanged += RefreshMarket;
            p.TreeExiting += () => _competitor.CompanyMarketChanged -= RefreshMarket;
            if (devMgr.IsListed)
                market.AddChild(WorkspaceUi.Text(Loc.TrF("ui.star_listed", devMgr.SharePrice, devMgr.SharePrice * devMgr.SharesOutstanding / 1e6f), 13, DeskTeal));
            var toolbar = WorkspaceUi.Actions();
            var holdings = new CheckButton { Name = "CompanyHoldingsFilter", Text = BusinessText("我的持仓", "My holdings"), ButtonPressed = _companyHoldingsOnly };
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
            toolbar.AddChild(WorkspaceUi.ActionButton(BusinessText("上市与股东事务", "Listing & shareholders"), ShowIssuerDesk));
            if (HasCorporateDlc)
                toolbar.AddChild(WorkspaceUi.ActionButton(BusinessText("游戏销量榜", "Game sales chart"), () => CallCorporateDlc("open_market")));
            market.AddChild(toolbar);

            // 排序表头
            var header = new HBoxContainer();
            header.AddThemeConstantOverride("separation", (int)(UIScale * 4));
            var refreshSortIndicators = new List<Action>();
            void AddCol(string label, CompanySortBy sort, float width)
            {
                var cell = new Label { CustomMinimumSize = new(width, 0), MouseFilter = Control.MouseFilterEnum.Stop,
                    MouseDefaultCursorShape = Control.CursorShape.PointingHand, TooltipText = label,
                    HorizontalAlignment = sort == CompanySortBy.Name ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                    TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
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
            AddCol(Loc.Tr("ui.games"), CompanySortBy.GameCount, UIScale * 58);
            AddCol(Loc.Tr("ui.ip"), CompanySortBy.IPCount, UIScale * 52);
            AddCol(Loc.Tr("ui.listed_pct"), CompanySortBy.ListedPct, UIScale * 62);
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

        AddSL(_companyHoldingsOnly && allCompanies.Count == 0 ? BusinessText("暂无持仓", "No holdings") : Loc.TrF("comp.summary_fmt", allCompanies.Count), UIScale * 155, 20, 20, 25, firstColumn: true);
        AddSL(totalMktCap > 0 ? Loc.TrF("comp.market_cap_fmt", totalMktCap/1e6f) : "-", UIScale * 92, 20, 20, 25);
        AddSL(FormatMoney(totalCash), UIScale * 98, 20, 20, 25);
        AddSL($"{totalFans:N0}", UIScale * 82, 20, 20, 25);
        AddSL($"{totalGames}", UIScale * 58, 20, 20, 25);
        AddSL($"{totalIPs}", UIScale * 52, 20, 20, 25);
        AddSL(Loc.TrF("comp.listed_count", totalListed), UIScale * 62, 15, 55, 20);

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
            list.Add((s.Name, s.IsListed ? s.MarketCap : 0f, s.Money, s.Fans, s.Releases.Count, s.IPCount, listedPct, false, s));
        }
        var ordered = _companySort switch
        {
            CompanySortBy.MarketCap => _companySortAsc ? list.OrderBy(x => x.mktcap) : list.OrderByDescending(x => x.mktcap),
            CompanySortBy.Cash => _companySortAsc ? list.OrderBy(x => x.cash) : list.OrderByDescending(x => x.cash),
            CompanySortBy.Fans => _companySortAsc ? list.OrderBy(x => x.fans) : list.OrderByDescending(x => x.fans),
            CompanySortBy.GameCount => _companySortAsc ? list.OrderBy(x => x.games) : list.OrderByDescending(x => x.games),
            CompanySortBy.IPCount => _companySortAsc ? list.OrderBy(x => x.ips) : list.OrderByDescending(x => x.ips),
            CompanySortBy.ListedPct => _companySortAsc ? list.OrderBy(x => x.listedPct) : list.OrderByDescending(x => x.listedPct),
            _ => _companySortAsc ? list.OrderBy(x => x.name) : list.OrderByDescending(x => x.name),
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
        AddL(Loc.DisplayName(name), UIScale * 155, (int)(nc.R * 255), (int)(nc.G * 255), (int)(nc.B * 255), firstColumn: true);
        AddL(mktcap > 0 ? $"¥{mktcap/1e6f:F1}M" : "-", UIScale * 92, 13, 64, 20);
        AddL(FormatMoney((long)cash), UIScale * 98, 26, 31, 51);
        AddL($"{fans:N0}", UIScale * 82, 26, 31, 51);
        AddL($"{games}", UIScale * 58, 26, 31, 51);
        AddL($"{ips}", UIScale * 52, 26, 31, 51);
        AddL(listedPct > 0 ? $"{listedPct:P0}" : "-", UIScale * 62, listedPct > 0 ? 13 : 20, listedPct > 0 ? 64 : 26, listedPct > 0 ? 26 : 36);

        ShowCompanyRiskOnRow(hb.GetChild<Label>(0), name, studioRef);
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
        ShowCompanyRiskOnRow((Label)children[0], name, studioRef);
        ((Label)children[1]).Text = mktcap > 0 ? Loc.TrF("comp.market_cap_fmt", mktcap/1e6f) : "-";
        ((Label)children[2]).Text = FormatMoney((long)cash);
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

            var dateLbl = new Label { Text = CompetitorAI.NewsDate(n.Month), CustomMinimumSize = new(S(60), S(22)) };
            dateLbl.AddThemeFontSizeOverride("font_size", 10); dateLbl.AddThemeColorOverride("font_color", new Color(0.3f, 0.3f, 0.35f));
            row.AddChild(dateLbl);

            var icon = new Label { Text = n.Emoji ?? "", CustomMinimumSize = new(S(15), 0), HorizontalAlignment = HorizontalAlignment.Center };
            icon.AddThemeFontSizeOverride("font_size", 10);
            row.AddChild(icon);
            string headline = CompetitorAI.NewsHeadline(n, includeIcon: false);
            string detail = CompetitorAI.NewsDetail(n);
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

    /// <summary>根据房子尺寸自动调整相机距离，保证覆盖整栋房子</summary>
    public void AdjustCameraToHouse(Vector3 houseSize)
    {
        float diag = Mathf.Sqrt(houseSize.X * houseSize.X + houseSize.Z * houseSize.Z);
        // 需要距离保证房子对角线 + 边距在视野内
        _camDist = Mathf.Clamp(diag * 0.85f + 2f, 8f, _camMaxDist);
        _camTarget = new Vector3(0, houseSize.Y * 0.5f, 0);
    }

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
        body.AddChild(WorkspaceUi.ActionButton(Loc.Tr("proj.resume_btn"), ClosePauseMenu, primary: true));

        VBoxContainer AddActionGroup(string key, params (string Key, Action Action, bool Danger)[] entries)
        {
            var group = WorkspaceUi.Card(body);
            group.AddChild(WorkspaceUi.Text(Loc.Tr(key), 13, WorkspaceUi.Muted));
            var row = WorkspaceUi.Actions();
            foreach (var entry in entries)
                row.AddChild(WorkspaceUi.ActionButton(Loc.Tr(entry.Key), entry.Action, caution: entry.Danger));
            group.AddChild(row);
            return group;
        }
        AddActionGroup("pause.session_actions", ("ui.save_game", ShowSavePanel, false),
            ("ui.load_game", ShowLoadPanel, false), ("ui.settings", ShowSettingsPanel, false));
        var saveError = WorkspaceUi.Text(Loc.Tr("pause.save_quit_failed"), 13, WorkspaceUi.Warn);
        saveError.Visible = false;
        void SaveAndQuit()
        {
            if (SaveGame(GlobalSettings.GetAutoSavePath()))
            {
                QuitGame();
                return;
            }
            saveError.Text = Loc.Tr(_closingMonth && !_res.MonthlyLedgerClosed
                ? "pause.save_quit_settling" : "pause.save_quit_failed");
            saveError.Show();
            Callable.From(() =>
            {
                if (IsInstanceValid(scroll) && scroll.IsInsideTree()) scroll.EnsureControlVisible(saveError);
            }).CallDeferred();
        }
        var exitActions = AddActionGroup("pause.exit_actions", ("ui.back_menu", BackToMainMenu, false),
            ("pause.save_quit", SaveAndQuit, false), ("ui.quit_game", QuitGame, true));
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

        var vp = GetViewport().GetVisibleRect().Size;
        float S(float v) => v * UIScale;
        float width = vp.X - S(80);
        // Leave the guide beside the sprint form so the action buttons stay clear.
        if (_tutorialMgr.Active) width = Mathf.Min(width, S(880));
        var panel = new Panel { Position = new(S(40), S(40)), Size = new(width, vp.Y - S(80)) };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.97f, 0.96f, 0.94f, 0.97f),
            BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
            BorderColor = new Color(0.3f, 0.5f, 0.8f, 0.5f), CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10,
            CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10 });
        panel.AddToGroup(SprintPlanningGroup);
        PushPanel(panel);
        RegisterLesson(panel, "sprint", "page.sprint");
        panel.TreeExiting += () => proj.SprintPanelOpen = false;
        bool IsTop() => _openPanels.TryPeek(out var top) && top == panel && !panel.IsQueuedForDeletion();

        float y = 15;
        var titleL = new Label { Text = Loc.TrF("sprint.title", proj.Name), Position = new(S(20), y), Size = new(panel.Size.X - S(40), S(30)) };
        titleL.AddThemeFontSizeOverride("font_size", 20); titleL.AddThemeColorOverride("font_color", new Color(0.15f, 0.3f, 0.6f));
        panel.AddChild(titleL); y += S(40);

        int available = _sprintSys.GetAvailablePoints(team);
        string PointsText(int remaining) => Loc.TrF("sprint.points", $"{remaining}/{available}", Mathf.RoundToInt(proj.DevProgress * 100));
        var infoL = new Label { Text = PointsText(available), Position = new(S(20), y), Size = new(panel.Size.X - S(40), S(20)) };
        infoL.AddThemeFontSizeOverride("font_size", 12); infoL.AddThemeColorOverride("font_color", new Color(0.5f, 0.5f, 0.5f));
        panel.AddChild(infoL); y += S(26);
        var selected = new HashSet<SprintTask>();
        var confirmBtn = new Button { Text = Loc.Tr("sprint.confirm"), Disabled = true, Position = new(S(20), panel.Size.Y - S(60)), Size = new(panel.Size.X - S(156), S(36)) };
        var listContainer = new VBoxContainer { Position = new(S(20), y), Size = new(panel.Size.X - S(40), panel.Size.Y - y - S(70)) };
        panel.AddChild(listContainer);

        var scroll = new ScrollContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        listContainer.AddChild(scroll);
        var taskList = new VBoxContainer();
        scroll.AddChild(taskList);

        foreach (var task in SprintDefinitions.AllTasks)
        {
            var row = new HBoxContainer();
            var cb = new CheckBox();
            Theme.StyleToggle(cb);
            var label = new Label { Text = Loc.Tr(task.NameKey), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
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
                    if (selected.Add(task) && selected.Sum(t => t.StoryPoints) > available)
                        selected.Remove(task);
                }
                else selected.Remove(task);
                cb.SetPressedNoSignal(selected.Contains(task));
                infoL.Text = PointsText(available - selected.Sum(t => t.StoryPoints));
                confirmBtn.Disabled = selected.Count == 0;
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
            PopTopPanel();
            _sprintSys.ConfirmPlan(team, proj, selected.ToList());
            proj.SprintPlanningPending = false;
            RemoveStudioEvent(SprintMessageKey(team));
        };
        panel.AddChild(confirmBtn);
        var closeBtn = new Button { Text = Loc.Tr("ui.close"), Position = new(panel.Size.X - S(128), panel.Size.Y - S(60)), Size = new(S(108), S(36)) };
        closeBtn.Pressed += () => { if (IsTop()) PopTopPanel(); };
        panel.AddChild(closeBtn);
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
                actions.Name = "ActiveProjectRow";
                entry.AddChild(actions);
                if (project.Phase == DevPhase.Planning)
                {
                    actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("dev.assign_dev"), () => OpenProjectWorkspace(project), primary: true));
                    actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("workui.project.delete"), () =>
                    {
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
                            var dialog = new AcceptDialog { Title = Loc.Tr("proj.delay_title"),
                                DialogText = Loc.TrF("proj.delay_desc", project.Name) + "\n" + Loc.Tr("proj.delay_trust_warn") };
                            dialog.AddCancelButton(Loc.Tr("dlg.cancel"));
                            dialog.Confirmed += () => { _devMgr.DelayRelease(project, 1, 0); dialog.QueueFree(); RenderProjects(); };
                            dialog.Canceled += dialog.QueueFree;
                            window.AddChild(dialog);
                            dialog.PopupCentered();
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
                entry.AddChild(WorkspaceUi.Text($"{ProjectContext(project)}   ·   {ReleaseCatalogue.ReleaseInfo(project)}   ·   {Loc.Tr("ui.score")} {project.FinalScore:F0}   ·   {Loc.Tr("ui.sales")} {project.Sales:N0}", 13, WorkspaceUi.Muted));
            }, RenderProjects);
            var delivered = _devMgr.Projects.Where(p => p.IsReleased && GameDevManager.IsLightweightFollowup(p)).Reverse().ToArray();
            if (delivered.Length > 0) WorkspaceUi.Heading(records, Loc.Tr("development.project.delivery_history"));
            deliveries.AddTo(records, delivered, project =>
            {
                var card = WorkspaceUi.Card(records);
                card.AddChild(ReleaseCatalogue.Title(project, 16));
                card.AddChild(WorkspaceUi.Text(ProjectContext(project), 13, WorkspaceUi.Muted));
                card.AddChild(WorkspaceUi.ActionButton(Loc.Tr("proj.btn_detail"), () => OpenProjectWorkspace(project)));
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
            string current = Snapshot();
            if (current == previous || WorkspaceUi.HasPendingButtonPress(records)) return;
            previous = current;
            RenderProjects();
        };
    }

    private void BackToMainMenu()
    {

        _pausePanel?.QueueFree();
        _saveLoadPanel?.QueueFree();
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

    private void RenderSettingsContent(Panel hostPanel)
    {
        hostPanel.MouseFilter = Control.MouseFilterEnum.Ignore;
        var settings = SettingsSheet.Build(GetViewport().GetVisibleRect().Size, CloseSaveLoad,
            () => _soundMgr?.RefreshVolume(), ChangeDeskLanguage,
            DeskText("controls_list").Split('|'));
        hostPanel.AddChild(settings);
        RegisterLesson(settings, "settings", "page.settings");
    }

    private void QuitGame()
    {
        GetTree().Quit();
    }

    private void RebuildHUDTabs() => MarkHUDDirty();

    // ── 存档面板 ──

    private void ShowSavePanel()
    {
        CloseSaveLoad();
        _saveLoadPanel = BuildSlotPanel(Loc.Tr("ui.save_title"), Loc.Tr("ui.save_to"), true);
    }

    private void ShowLoadPanel()
    {
        CloseSaveLoad();
        _saveLoadPanel = BuildSlotPanel(Loc.Tr("pause.load_title"), Loc.Tr("pause.load_from"), false);
    }

    private Panel BuildSlotPanel(string title, string actionLabel, bool isSave)
    {
        var panel = new Panel();
        var vp = GetViewport().GetVisibleRect().Size;
        var S = (Func<float, float>)(v => v * UIScale);

        float pw = vp.X * 0.55f, ph = vp.Y * 0.55f;
        float px = (vp.X - pw) / 2, py = (vp.Y - ph) / 2;
        var card = new DragPanel { Position = new(px, py), Size = new(pw, ph) };
        card.SetScale(UIScale);
        card.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = Colors.White,
            BorderWidthLeft = 2, BorderWidthTop = 2,
            BorderWidthRight = 2, BorderWidthBottom = 2,
            BorderColor = new Color(0.3f, 0.5f, 0.8f, 0.6f),
            CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10,
            CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10
        });
        panel.AddChild(card);

        var tl = new Label { Text = title, Position = new(S(20), S(14)), Size = new(pw - S(80), S(30)) };
        tl.AddThemeFontSizeOverride("font_size", 20);
        tl.AddThemeColorOverride("font_color", new Color(0.15f, 0.4f, 0.7f));
        card.AddChild(tl);

        var closeBtn = new Button { Text = "✕", Position = new(pw - S(50), S(10)), Size = new(S(36), S(30)), Flat = true };
        closeBtn.AddThemeFontSizeOverride("font_size", 16);
        closeBtn.Pressed += CloseSaveLoad;
        card.AddChild(closeBtn);
        tl.Size = new(pw - S(116), S(30));
        tl.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        tl.MouseFilter = Control.MouseFilterEnum.Ignore;
        card.AddMinimizeButton(title, closeBtn);
        RegisterLesson(card, isSave ? "save" : "load", isSave ? "page.save" : "page.load");

        // ── 自动存档位（最上方） ──
        float rowH = S(52), startY = S(58), colW = pw - S(40);
        {
            float ry = startY;
            var autoBg = new ColorRect { Position = new(S(20), ry), Size = new(colW, rowH - S(6)), Color = new Color(0.85f, 0.90f, 0.95f, 0.55f) };
            card.AddChild(autoBg);
            var autoLbl = new Label { Text = Loc.Tr("save.autosave"), Position = new(S(30), ry + S(10)), Size = new(S(80), S(24)) };
            autoLbl.AddThemeFontSizeOverride("font_size", 11);
            autoLbl.AddThemeColorOverride("font_color", new Color(0.3f, 0.7f, 1.0f));
            autoLbl.ClipText = true;
            card.AddChild(autoLbl);
            string autoPath = GlobalSettings.GetAutoSavePath();
            bool canLoad = SaveFileIO.TryGetSummary(autoPath, out string autoMeta);
            var autoMetaLbl = new Label { Text = autoMeta, Position = new(S(130), ry + S(10)), Size = new(S(260), S(24)) };
            autoMetaLbl.AddThemeFontSizeOverride("font_size", 11);
            autoMetaLbl.AddThemeColorOverride("font_color", string.IsNullOrEmpty(autoMeta) ? new Color(0.6f, 0.58f, 0.55f) : new Color(0.25f, 0.28f, 0.32f));
            card.AddChild(autoMetaLbl);
            var autoBtn = new Button { Text = isSave ? Loc.Tr("ui.save_btn") : Loc.Tr("ui.load_btn"), Position = new(pw - S(110), ry + S(6)), Size = new(S(90), rowH - S(12)) };
            autoBtn.AddThemeFontSizeOverride("font_size", 12);
            autoBtn.Disabled = !isSave && !canLoad;
            autoBtn.Pressed += () => UseSaveSlot(autoPath, isSave, autoMetaLbl);
            card.AddChild(autoBtn);
            startY += rowH;
        }

        // 5 个手动存档位
        for (int slot = 1; slot <= 5; slot++)
        {
            float ry = startY + (slot - 1) * rowH;
            // 背景条
            var bg = new ColorRect { Position = new(S(20), ry), Size = new(colW, rowH - S(6)), Color = new Color(0.90f, 0.93f, 0.91f, 0.55f) };
            card.AddChild(bg);

            // 存档位标签（支持自定义名称）
            string slotLabel = GlobalSettings.GetSaveSlotName(slot);
            var lbl = new Label { Text = slotLabel, Position = new(S(30), ry + S(10)), Size = new(S(75), S(24)) };
            lbl.AddThemeFontSizeOverride("font_size", 11);
            lbl.AddThemeColorOverride("font_color", new Color(0.45f, 0.6f, 0.8f));
            lbl.ClipText = true;
            card.AddChild(lbl);

            // 重命名按钮（放在标签右侧）
            var renameBtn = new Button { Text = "✎", Position = new(S(112), ry + S(6)), Size = new(S(22), S(24)), Flat = true };
            renameBtn.AddThemeFontSizeOverride("font_size", 10);
            renameBtn.AddThemeColorOverride("font_color", new Color(0.5f, 0.5f, 0.5f));
            int sc = slot; Label sl = lbl;
            renameBtn.Pressed += () =>
            {
                ShowSlotRenamePopup(sc, sl, card);
            };
            card.AddChild(renameBtn);

            // 元信息（放在重命名按钮右侧）
            string path = isSave ? GlobalSettings.GetSlotPath(slot) : GlobalSettings.GetSlotReadPath(slot);
            bool canLoad = SaveFileIO.TryGetSummary(GlobalSettings.GetSlotReadPath(slot), out string meta);
            var metaLbl = new Label { Text = meta, Position = new(S(140), ry + S(10)), Size = new(S(240), S(24)) };
            metaLbl.AddThemeFontSizeOverride("font_size", 11);
            metaLbl.AddThemeColorOverride("font_color", string.IsNullOrEmpty(meta) ? new Color(0.6f, 0.58f, 0.55f) : new Color(0.25f, 0.28f, 0.32f));
            metaLbl.ClipText = true;
            card.AddChild(metaLbl);

            // 操作按钮
            var actBtn = new Button
            {
                Text = isSave ? Loc.Tr("ui.save_btn") : Loc.Tr("ui.load_btn"),
                Position = new(pw - S(110), ry + S(6)), Size = new(S(90), rowH - S(12))
            };
            actBtn.AddThemeFontSizeOverride("font_size", 12);
            actBtn.Disabled = !isSave && !canLoad;
            actBtn.Pressed += () => UseSaveSlot(path, isSave, metaLbl);
            card.AddChild(actBtn);
        }

        _uiLayer.AddChild(panel);
        return panel;
    }

    private void UseSaveSlot(string path, bool isSave, Label status)
    {
        if (!ApplySaveSlot(path, isSave)) status.Text = Loc.Tr(isSave ? "save.write_failed" : "save.load_failed");
    }

    internal bool ApplySaveSlot(string path, bool isSave)
    {
        if (!(isSave ? SaveGame(path) : LoadGame(path))) return false;
        CloseSaveLoad();
        if (isSave) return true;
        FounderOverlayCleanup();
        ClosePauseMenu();
        ClearHUD();
        Callable.From(BuildHUD).CallDeferred();
        if (_loadedEmployeeRoster) Callable.From(CheckEmptyOfficeEnding).CallDeferred();
        return true;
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
        if (IsInstanceValid(_desk))
        {
            _uiLayer.RemoveChild(_desk);
            _desk.QueueFree();
        }
        _noticeQueue.Clear();
        _noticePanel?.QueueFree();
        _noticePanel = null;
        _studioMessages = null;
        _studioMessageButtons.Clear();
        CloseStudioEventDetail();
        CardUI.ResetDrawer();
        _modalLock = 0;
        _moneyLabel = null; _inspirationLabel = null; _fanLabel = null;
        _deskDebtButton = null; _dateLabel = null; _empLabel = null;
        _trustLabel = null; _bestScoreLabel = null;
        _newsTickerLabel = null; _newsTickerButton = null; _desk = null;
        _focusProject = null; _lastNewsIdx = -1; _newsScrollTimer = 0;
        _tooltipPanel = null;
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
        SaveFileIO.TryGetSummary(path, out string summary);
        return summary;
    }

    /// <summary>弹窗重命名存档位</summary>
    private void ShowSlotRenamePopup(int slot, Label targetLabel, Panel parent)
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

        var edit = new LineEdit { Text = GlobalSettings.SaveSlotNames[slot] ?? "", Position = new(S(14), S(34)), Size = new(pw - S(28), S(28)), PlaceholderText = Loc.TrF("save.slot_fmt", slot), Editable = true };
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

    private bool SaveGame() => SaveGame(SavePath);
    private bool SaveGame(string path)
    {
        if (_closingMonth && !_res.MonthlyLedgerClosed) return false;
        try
        {
            ModAPI.FireHooks(ModAPI.GameHook.OnSaveGame);
            SaveFileIO.WriteAtomic(path, BuildSaveJson());
            GlobalSettings.RememberPlayedSave(path);
            GD.Print($"[SAVE] OK: {path}");
            return true;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[SAVE] {path}: {ex.Message}");
            return false;
        }
    }

    private string BuildSaveJson()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            return BuildSaveJsonCore();
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
    }

    private string BuildSaveJsonCore()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("{");

        // schema version for backward compat
        sb.Append("\"__version\":2,");

        // meta
        sb.Append("\"meta\":{");
        float curDebt = GetNode<TechDebtManager>("TechDebtManager")?.ComputeTotalDebt() ?? 0;
        sb.Append($"\"Month\":{GameMonth},\"MonthProgress\":{MonthProgress:R},\"Money\":{_res.Money},\"Inspiration\":{_res.Inspiration},\"TechDebt\":{curDebt}");
        sb.Append($",\"lastWorkMonth\":{_empMgr.LastWorkMonth}");
        sb.Append("},");

        sb.Append("\"outsourceOffers\":").Append(JsonSerializer.Serialize(
            OutsourceTaskPool.Where(t => !t.Accepted), OutsourceTask.SaveOptions)).Append(',');
        sb.Append("\"studioSolvency\":").Append(SaveSolvency()).Append(',');
        sb.Append("\"studioFinance\":").Append(SaveStudioFinance()).Append(',');
        sb.Append("\"studioInbox\":").Append(SaveStudioInbox()).Append(',');
        sb.Append("\"studioSocial\":").Append(SaveStudioSocial()).Append(',');
        sb.Append("\"studioEventMonths\":").Append(SaveStudioEventMonths()).Append(',');
        sb.Append("\"recordShop\":").Append(SaveRecordShop()).Append(',');
        sb.Append("\"endings\":").Append(_victoryMgr.SerializeState()).Append(',');
        sb.Append("\"aiResearch\":").Append(_techMgr.SaveAiResearch()).Append(',');
        sb.Append("\"talentDraft\":").Append(SaveTalentDraft()).Append(',');
        sb.Append("\"business\":").Append(SaveBusiness()).Append(',');

        // tutorial
        sb.Append("\"tutorial\":{");
        sb.Append($"\"Completed\":{JsonBool(_tutorialMgr.TutorialCompleted)},");
        sb.Append($"\"CurrentStep\":{_tutorialMgr.CurrentStepIndex},");
        sb.Append($"\"PageGuidesEnabled\":{JsonBool(_tutorialMgr.PageGuidesEnabled)},");
        sb.Append("\"SeenPages\":").Append(JsonSerializer.Serialize(_tutorialMgr.SeenPages));
        sb.Append("},");

        // debt
        sb.Append("\"debt\":{");
        sb.Append($"\"EngineIterationDebt\":{_techMgr.EngineTechDebt:R},");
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
        sb.Append($"\"Tier\":{(int)_roomMgr.CurrentTier},\"BonusRooms\":[");
        sb.Append(string.Join(",", _roomMgr.PurchasedBonusRooms.Select(b => $"{(int)b}")));
        sb.Append("],\"WorkstationLayout\":1,\"Furniture\":").Append(_roomMgr.SerializeFurniture()).Append("},");

        sb.Append("\"consoleCycle\":").Append(JsonSerializer.Serialize(new {
            currentGen = _currentConsoleGen, nextGen = _nextConsoleGen, cost = _consoleKitCost,
            currentKit = _hasDevKitCurrent, nextKit = _hasDevKitNext,
            monthsLeft = _monthsUntilNextConsole, switchMonth = ConsoleSwitchMonth
        })).Append(',');

        // server
        sb.Append("\"server\":").Append(_serverMgr.SerializeState()).Append(',');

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

        // techs
        sb.Append(SerializeTechs());
        sb.Append(",");

        // engines
        sb.Append("\"engines\":[");
        for (int i = 0; i < Engines.Count; i++)
        { if (i > 0) sb.Append(","); sb.Append(SerializeEngine(Engines[i])); }
        sb.Append("],");

        // competitors
        sb.Append("\"competitors\":[");
        for (int i = 0; i < _competitor.Studios.Count; i++)
        { if (i > 0) sb.Append(","); sb.Append(SerializeStudio(_competitor.Studios[i])); }
        sb.Append("],");

        sb.Append("\"rivalPipeline\":").Append(_competitor.SerializePipeline()).Append(',');

        // triggered events (反重复触发保护)
        var storyEvt = GetNode<StoryEvents>("StoryEvents");
        var triggered = storyEvt.GetTriggeredEvents();
        sb.Append("\"triggeredEvents\":[");
        for (int i = 0; i < triggered.Count; i++)
        { if (i > 0) sb.Append(","); sb.Append(JsonStr(triggered[i])); }
        sb.Append("],");

        sb.Append("\"achievements\":").Append(_achMgr.SerializeProgress()).Append(',');
        sb.Append("\"liveOps\":").Append(_liveOpsSys.SerializeState()).Append(',');
        sb.Append("\"crisisEvents\":").Append(_crisisSys.SerializeState()).Append(',');

        // founder
        sb.Append("\"founder\":{");
        sb.Append($"\"name\":{JsonStr(Founder.Name)},");
        sb.Append($"\"company\":{JsonStr(Founder.CompanyName)},");
        sb.Append($"\"prog\":{Founder.Programming},\"art\":{Founder.Art},\"audio\":{Founder.Audio},");
        sb.Append($"\"net\":{Founder.Network},\"ai\":{Founder.AI},\"planning\":{Founder.Planning},\"mgmt\":{Founder.Management},");
        sb.Append($"\"trait\":{JsonStr(Founder.Trait.ToString())},\"unused\":{Founder.UnusedPoints},\"created\":{JsonBool(Founder.HasCreated)}");
        sb.Append("},");

        // loan
        sb.Append("\"loan\":{");
        sb.Append($"\"outstandingPrincipal\":true,\"principal\":{Loan.Principal},\"rate\":{Loan.InterestRate},\"months\":{Loan.RemainingMonths},");
        sb.Append($"\"reducingBalance\":{JsonBool(Loan.ReducingBalance)},\"payment\":{Loan.MonthlyPayment},\"overdue\":{Loan.OverdueMonths},\"installments\":");
        sb.Append(JsonSerializer.Serialize(Loan.Installments));
        sb.Append("},");

        // corporate actions
        sb.Append("\"corpActions\":").Append(JsonSerializer.Serialize(CorpActions.Serialize()));

        // Mod 存档数据
        if (_files != null) sb.Append(",\"studioDesktop\":").Append(JsonSerializer.Serialize(_files));
        sb.Append(",\"studioLegacy\":").Append(JsonSerializer.Serialize(LegacyTalents));
        WriteModSlot(sb);
        string modData = ModAPI.BuildSaveData();
        if (!string.IsNullOrEmpty(modData))
            sb.Append($",\"modData\":{{{modData}}}");

        sb.Append("}");

        return sb.ToString();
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

    // Use the same project reader and finance DTO as the real load, on detached values.
    // A malformed row must be rejected before a hook or live collection can be touched.
    internal static void ValidateSavePayload(JsonElement root)
    {
        static void CheckProject(JsonElement row)
        {
            if (!row.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String)
                throw new JsonException("Expected a project name");
            if (!row.TryGetProperty("log", out var log) || log.ValueKind != JsonValueKind.Array)
                throw new JsonException("Expected a project log");
            DeserializeProj(row);
        }
        void CheckList(string key)
        {
            if (root.TryGetProperty(key, out var rows))
                foreach (var row in rows.EnumerateArray()) CheckProject(row);
        }
        ReadOpenContractOffers(root);
        CheckList("projects");
        CheckList("completed");
        if (root.TryGetProperty("teams", out var teams))
            foreach (var team in teams.EnumerateArray())
                if (team.TryGetProperty("project", out var project) && project.ValueKind != JsonValueKind.Null)
                    CheckProject(project);
        if (root.TryGetProperty("recordShop", out var records)) ReadRecordShop(records);
        TechManager.ReadAiResearch(root);
        ReadTalentDraft(root);
        EmployeeManager.ReadDepartures(root);
        _ = StudioLegacy.Read(root);
        var header = root.TryGetProperty("meta", out var meta) ? meta : root;
        ReadSolvency(root, header.GetProperty("Month").GetInt32());
        ReadStudioLoan(root);
        ValidateBusiness(root);
        if (root.TryGetProperty("studioFinance", out var finance)) finance.Deserialize<StudioFinance>();
        if (root.TryGetProperty("fans", out var fans))
        {
            fans.GetProperty("Casual").GetInt32();
            fans.GetProperty("Diehard").GetInt32();
            fans.GetProperty("Cooldown").GetSingle();
        }
    }

    private static OutsourceTask[] ReadOpenContractOffers(JsonElement root)
    {
        // Earlier slots recorded accepted jobs on their teams, but had no public offer board.
        if (!root.TryGetProperty("outsourceOffers", out var offers)) return [];
        var tasks = offers.Deserialize<OutsourceTask[]>(OutsourceTask.SaveOptions);
        if (tasks == null || tasks.Length > OpenOfferLimit || tasks.Any(task => task == null || task.Accepted ||
            string.IsNullOrWhiteSpace(task.Name) || task.Duration <= 0 || task.Remaining <= 0 ||
            !float.IsFinite(task.Reward) || task.Reward <= 0 || !Enum.IsDefined(task.RequiredSkill)))
            throw new JsonException("Invalid open contract offer board");
        return tasks;
    }

    private bool LoadGame() => LoadGame(SavePath);
    private bool LoadGame(string path)
    {
        try
        {
            using var doc = SaveFileIO.Read(path);
            var d = SaveFileIO.LoadRoot(doc.RootElement);
            ModAPI.FireHooks(ModAPI.GameHook.OnLoadGame);
            // schema version check for future compat
            int saveVersion = d.TryGetProperty("__version", out var verEl) ? verEl.GetInt32() : 1;

            // meta
            if (d.TryGetProperty("meta", out var meta))
            {
                GameMonth = TryGetPropInt(meta, "Month", 0);
                _empMgr.LastWorkMonth = TryGetPropInt(meta, "lastWorkMonth", GameMonth);
                MonthProgress = Mathf.Clamp(TryGetPropFloat(meta, "MonthProgress"), 0, MathF.BitDecrement(1));
                _res.Money = TryGetPropFloat(meta, "Money", 500000);
                _res.Inspiration = TryGetPropFloat(meta, "Inspiration", 30);
                float techDebtVal = TryGetPropFloat(meta, "TechDebt", 0);
                if (_res != null) _res.TechDebt = techDebtVal;
            }
            RestoreStudioInbox(d);
            RestoreStudioSocial(d);
            // tutorial
            ResetTutorialOverlaysForLoad();
            _tutorialMgr.SeenPages.Clear();
            _tutorialMgr.PageGuidesEnabled = true;
            if (d.TryGetProperty("tutorial", out var tutorial) && tutorial.ValueKind == JsonValueKind.Object)
            {
                bool tutCompleted = tutorial.TryGetProperty("Completed", out var tc) && tc.GetBoolean();
                int tutStep = tutorial.TryGetProperty("CurrentStep", out var ts) ? ts.GetInt32() : -1;
                _tutorialMgr.LoadProgress(tutStep, tutCompleted);
                _tutorialMgr.PageGuidesEnabled = !tutorial.TryGetProperty("PageGuidesEnabled", out var enabled) || enabled.ValueKind != JsonValueKind.False;
                if (tutorial.TryGetProperty("SeenPages", out var pages) && pages.ValueKind == JsonValueKind.Array)
                {
                    foreach (var page in pages.EnumerateArray())
                        if (page.ValueKind == JsonValueKind.String) _tutorialMgr.SeenPages.Add(page.GetString());
                }
                else if (!tutorial.TryGetProperty("PageGuidesEnabled", out _))
                {
                    // Pre-manual saves kept page hints in the player profile.
                    _tutorialMgr.PageGuidesEnabled = GlobalSettings.WindowGuidesEnabled;
                    _tutorialMgr.SeenPages.UnionWith(GlobalSettings.SeenWindowGuides);
                }
                _tutorialOfferPending = !tutCompleted && tutStep < 0;
            }
            else _tutorialMgr.LoadProgress(-1, true);
            // debt
            _techMgr.EngineTechDebt = 0;
            if (d.TryGetProperty("debt", out var debt))
            {
                _techMgr.EngineTechDebt = TryGetPropFloat(debt, "EngineIterationDebt", 0);
                if (debt.TryGetProperty("HasCrashed", out var hc)) _debtMgr.HasCrashed = hc.GetBoolean();
                if (debt.TryGetProperty("CrashRecoveryMonths", out var crm)) _debtMgr.CrashRecoveryMonths = crm.GetInt32();
                if (debt.TryGetProperty("CrunchMode", out var cm)) _debtMgr.CrunchMode = cm.GetBoolean();
            }
            // fans
            if (d.TryGetProperty("fans", out var fans))
            {
                _fanMgr.CasualFans = fans.GetProperty("Casual").GetInt32();
                _fanMgr.DiehardFans = fans.GetProperty("Diehard").GetInt32();
                _fanMgr.FanEventCooldown = fans.GetProperty("Cooldown").GetSingle();
            }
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
            _roomMgr.RestoreFurniture(room);
            // Legacy saves never recorded a console transition or an advance kit purchase.
            bool hasCycle = d.TryGetProperty("consoleCycle", out var cycle);
            _currentConsoleGen = hasCycle ? cycle.GetProperty("currentGen").GetInt32() : 1;
            _nextConsoleGen = hasCycle ? cycle.GetProperty("nextGen").GetInt32() : 2;
            _consoleKitCost = hasCycle ? cycle.GetProperty("cost").GetInt32() : 8000;
            _hasDevKitCurrent = !hasCycle || cycle.GetProperty("currentKit").GetBoolean();
            _hasDevKitNext = hasCycle && cycle.GetProperty("nextKit").GetBoolean();
            _monthsUntilNextConsole = hasCycle ? cycle.GetProperty("monthsLeft").GetInt32() : Math.Max(1, 72 - GameMonth);
            ConsoleSwitchMonth = hasCycle ? cycle.GetProperty("switchMonth").GetInt32() : 0;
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
            _files = StudioFiles.Load(d);
            _desktopLoaded = true;

            // teams (after employees)
            OutsourceTaskPool.Clear();
            OutsourceTaskPool.AddRange(ReadOpenContractOffers(d));
            _teamMgr.Teams.Clear();
            if (d.TryGetProperty("teams", out var teams))
            {
                var unassigned = _empMgr.Employees.ToDictionary(employee => employee.Id);
                foreach (var t in teams.EnumerateArray())
                    _teamMgr.Teams.Add(DeserializeTeam(t, unassigned));
            }

            // techs
            if (d.TryGetProperty("techs", out var techs))
                DeserializeTechs(techs);
            else {
                _techMgr.ResearchedTech.Clear();
                _techMgr.ResearchedTech["2d_v1"] = true;
                _techMgr.ResearchProgress.Clear();
            }
            _techMgr.RestoreAiResearch(TechManager.ReadAiResearch(d), _teamMgr.Teams);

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
                    AppliedTechs = _techMgr.ResearchedTech.Where(kv => kv.Value).Select(kv => kv.Key).ToList()
                };
                starter.UpdateCapabilities();
                starter.DerivePerks();
                if (techs.TryGetProperty("engineModel", out var em)) starter.BizModel = (EngineBizModel)em.GetInt32();
                if (techs.TryGetProperty("royalty", out var ry)) starter.RoyaltyRate = ry.GetSingle();
                if (techs.TryGetProperty("buyout", out var bo)) starter.BuyoutPrice = bo.GetSingle();
                if (techs.TryGetProperty("sub", out var sb)) starter.SubscriptionPrice = sb.GetSingle();
                if (techs.TryGetProperty("licCount", out var lc)) starter.LicenseCount = lc.GetInt32();
                if (techs.TryGetProperty("mktShare", out var ms)) starter.MarketShare = ms.GetSingle();
                if (techs.TryGetProperty("reputation", out var rp)) starter.Reputation = rp.GetSingle();
                Engines.Add(starter);
            }

            // Older saves recorded engine names, but not the version used at project creation.
            foreach (var project in _devMgr.Projects.Concat(_devMgr.CompletedProjects)
                .Concat(_teamMgr.Teams.Select(t => t.CurrentProject)).OfType<GameProject>())
            {
                if (project.UsedStarterEngine.HasValue) continue;
                var matches = string.IsNullOrEmpty(project.EngineName) ? Engines
                    : Engines.Where(e => e.Name == project.EngineName).ToList();
                project.UsedStarterEngine = matches.Count == 1 && matches[0] is { IsStarterEngine: true, Generation: 1 };
            }

            // competitors
            _competitor.Studios.Clear();
            if (d.TryGetProperty("competitors", out var comp))
                foreach (var s in comp.EnumerateArray())
                    _competitor.Studios.Add(DeserializeStudio(s));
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

            var draft = ReadTalentDraft(d);
            foreach (var candidate in draft.candidates) candidate.EnsureCareerAge(GameMonth);
            _empMgr.RestoreTalentDraft(draft.luck, draft.candidates.Where(emp => !emp.IsRetirementDue(GameMonth)));
            RestoreBusiness(d);

            // triggered events
            var events = new List<string>();
            if (d.TryGetProperty("triggeredEvents", out var trigArr))
                foreach (var t in trigArr.EnumerateArray()) events.Add(t.GetString());
            GetNode<StoryEvents>("StoryEvents").SetTriggeredEvents(events);
            _achMgr.RestoreProgress(d);
            _liveOpsSys.RestoreState(d, events.Contains("ddos"));

            // founder
            if (d.TryGetProperty("founder", out var founderEl))
            {
                Founder.Name = TryGetPropStr(founderEl, "name", DeskText("founder_default"));
                Founder.CompanyName = TryGetPropStr(founderEl, "company", DeskText("studio_default"));
                Founder.Programming = TryGetPropInt(founderEl, "prog", 3);
                Founder.Art = TryGetPropInt(founderEl, "art", 2);
                Founder.Audio = TryGetPropInt(founderEl, "audio", 1);
                Founder.Network = TryGetPropInt(founderEl, "net", 1);
                Founder.AI = TryGetPropInt(founderEl, "ai", 1);
                Founder.Planning = TryGetPropInt(founderEl, "planning", 0);
                Founder.Management = TryGetPropInt(founderEl, "mgmt", 2);
                var veteran = _empMgr.Employees.FirstOrDefault(e => e.IsFounder);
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
                Founder.Trait = Enum.TryParse<FounderTrait>(TryGetPropStr(founderEl, "trait", "Balanced"), out var ft) ? ft : FounderTrait.Balanced;
                Founder.UnusedPoints = TryGetPropInt(founderEl, "unused", 0);
                Founder.HasCreated = founderEl.TryGetProperty("created", out var cr) && cr.GetBoolean();
            }

            Loan = ReadStudioLoan(d);

            // corporate actions
            CorpActions = d.TryGetProperty("corpActions", out var corpEl) ? CorporateActions.Deserialize(corpEl) : new CorporateActions();
            CorpActions.Init(this, _competitor);

            // Rebuild house & employees
            GD.Print($"[LOAD] Replaying house tier={_roomMgr.CurrentTier}");
            _roomMgr.ReplayHouse(_roomMgr.CurrentTier);

            // Mod 存档数据加载
            ReadModSlot(d);
            if (d.TryGetProperty("modData", out var modDataEl))
            {
                var modDict = new Dictionary<string, string>();
                foreach (var kv in modDataEl.EnumerateObject())
                    modDict[kv.Name] = kv.Value.GetRawText();
                ModAPI.LoadSaveData(modDict);
            }

            _achMgr.ReconcileReleasedHistory();
            RestoreRecordShop(d);
            _victoryMgr.Restore(d);
            RestoreSolvency(d);
            _crisisSys.RestoreState(d);
            RestoreStaffRetention();
            RestoreSocialNotices();
            CallCorporateDlc("restore_slot");
            RestoreExpansionProgress();
            _modBridge?.RestoreExtensionSlots();
            _teamMgr.RestorePlanningRosters();
            GlobalSettings.RememberPlayedSave(path, loaded: true);
            GD.Print($"[LOAD] Complete - Month={GameMonth} Money={_res.Money} Debt={_res.TechDebt}");
            return true;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[LOAD] {path}: {ex.Message}");
            return false;
        }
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
        s.Append($",\"careerScale\":10,\"careerRole\":{(int)e.Profession},\"careerTarget\":{(int?)e.CareerTarget ?? -1}");
        if (e.LastGrowthSkill is {} growth) s.Append($",\"lastGrowthSkill\":{(int)growth}");
        if (e.PlanningLevel > 0) s.Append($",\"planningLevel\":{e.PlanningLevel}");
        if (e.SickDays > 0) s.Append($",\"sickDays\":{e.SickDays}");
        if (e.SickWorkdaysThisMonth > 0) s.Append($",\"sickWorkdays\":{e.SickWorkdaysThisMonth}");
        if (e.CrowdedWorkdaysThisMonth > 0) s.Append($",\"crowdedWorkdays\":{e.CrowdedWorkdaysThisMonth}");
        if (e.PendingRaise != null) s.Append(",\"salaryRequest\":").Append(JsonSerializer.Serialize(e.PendingRaise));
        if (e.TrainingReturnDay > 0) s.Append($",\"trainingReturnDay\":{e.TrainingReturnDay},\"trainingRoll\":{e.TrainingRoll}");
        if (e.TrainingPaySkill is {} course) s.Append($",\"trainingPaySkill\":{(int)course}");
        if (e.NextPayReviewMonth > 0) s.Append($",\"nextPayReview\":{e.NextPayReviewMonth}");
        if (e.ConsideringOffer)
            s.Append(",\"outsideOffer\":").Append(JsonSerializer.Serialize(new { amount = e.OfferAmount, months = e.OfferCountdown, rival = e.TargetCompanyName }));
        if (e.BirthMonth is int birth) s.Append($",\"birthMonth\":{birth}");
        s.Append($",\"months\":{e.MonthsEmployed},\"projDone\":{e.ProjectsCompleted},\"highScore\":{e.HighScoreProjects}");
        s.Append($",\"isZeroTalent\":{JsonBool(e.IsZeroTalent)},\"talentRank\":{e.TalentRank},\"promotedTalentRank\":{e.PromotedTalentRank},\"matchedPayRank\":{e.MatchedPayRank}");
        s.Append($",\"hw\":{JsonBool(e.IsHardwareEngineer)},\"architect\":{JsonBool(e.IsChiefArchitect)},\"captain\":{JsonBool(e.IsCaptain)}");
        s.Append($",\"teamName\":{JsonStr(e.TeamName ?? "")},\"fatigue\":{e.Fatigue},\"satisfaction\":{e.Satisfaction}");
        s.Append($",\"trained\":{JsonBool(e.TrainingThisYear)},\"mentored\":{JsonBool(e.HadMentorEvent)},\"lttm\":{e.LastTrainAbsoluteMonth}");
        s.Append($",\"trait\":{JsonStr(e.Trait.ToString())},\"customTrait\":{JsonStr(e.CustomTraitId ?? "")},\"trainingLeave\":{e.TrainingLeaveMonths}");
        s.Append($",\"onVacation\":{JsonBool(e.OnVacation)},\"mentalHealth\":{e.MentalHealth:R},\"hasCounselling\":{JsonBool(e.HasCounselling)}");
        s.Append(",\"skills\":[");
        int ki = 0;
        foreach (var kv in e.Skills)
        {
            if (ki++ > 0) s.Append(",");
            s.Append("{");
            s.Append($"\"type\":{(int)kv.Key},\"lv\":{kv.Value.Level},\"exp\":{kv.Value.Exp},\"eff\":{kv.Value.Efficiency}");
            s.Append("}");
        }
        s.Append("],\"friends\":["); s.Append(string.Join(",", e.Friends.Select(f => f.ToString()))); s.Append("]");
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
            Salary = e.GetProperty("salary").GetSingle(), MonthsEmployed = e.GetProperty("months").GetInt32(),
            ProjectsCompleted = e.GetProperty("projDone").GetInt32(), HighScoreProjects = e.GetProperty("highScore").GetInt32(),
            TalentRank = e.TryGetProperty("talentRank", out var rank) && rank.ValueKind == JsonValueKind.Number
                && rank.TryGetInt32(out int value) && value is >= 1 and <= 4 ? value : 0,
            IsZeroTalent = e.TryGetProperty("isZeroTalent", out var zero) && zero.ValueKind == JsonValueKind.True,
            IsHardwareEngineer = e.GetProperty("hw").GetBoolean(), IsChiefArchitect = e.GetProperty("architect").GetBoolean(),
            Fatigue = Mathf.Clamp(e.GetProperty("fatigue").GetSingle(), 0, 100), Satisfaction = e.GetProperty("satisfaction").GetSingle(),
            TrainingThisYear = e.GetProperty("trained").GetBoolean(), HadMentorEvent = e.GetProperty("mentored").GetBoolean(),
            LastTrainAbsoluteMonth = TryGetPropInt(e, "lttm"),
            TrainingLeaveMonths = e.GetProperty("trainingLeave").GetInt32(),
            OnVacation = e.TryGetProperty("onVacation", out var vacation) && vacation.ValueKind == JsonValueKind.True,
            MentalHealth = TryGetPropFloat(e, "mentalHealth", 100),
            HasCounselling = e.TryGetProperty("hasCounselling", out var counselling) && counselling.ValueKind == JsonValueKind.True
        };
        emp.SickDays = Math.Max(0, TryGetPropInt(e, "sickDays"));
        emp.SickWorkdaysThisMonth = Math.Clamp(TryGetPropInt(e, "sickWorkdays"), 0, 31);
        emp.CrowdedWorkdaysThisMonth = Math.Clamp(TryGetPropInt(e, "crowdedWorkdays"), 0, 31);
        emp.TrainingReturnDay = TryGetPropInt(e, "trainingReturnDay");
        emp.TrainingRoll = TryGetPropInt(e, "trainingRoll");
        int course = TryGetPropInt(e, "trainingPaySkill", -1);
        if (Enum.IsDefined((SkillType)course)) emp.TrainingPaySkill = (SkillType)course;
        emp.NextPayReviewMonth = TryGetPropInt(e, "nextPayReview");
        emp.PlanningLevel = TryGetPropInt(e, "planningLevel");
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
        foreach (var s in e.GetProperty("skills").EnumerateArray())
            emp.Skills[(SkillType)s.GetProperty("type").GetInt32()] = new SkillLevelInfo
            {
                Level = s.GetProperty("lv").GetInt32(), Exp = s.GetProperty("exp").GetInt32(),
                Efficiency = s.GetProperty("eff").GetSingle()
            };
        int growth = TryGetPropInt(e, "lastGrowthSkill", -1);
        if (Enum.IsDefined((SkillType)growth)) emp.LastGrowthSkill = (SkillType)growth;
        if (emp.TalentRank > 0)
        {
            emp.PromotedTalentRank = Math.Clamp(TryGetPropInt(e, "promotedTalentRank"), 0, 4);
            int payRank = TryGetPropInt(e, "matchedPayRank");
            // Older draws could match R to itself and carry that band through promotions. Keep the saved salary.
            if (emp.TalentRank >= 2 && payRank >= 1 && payRank < emp.CurrentTalentRank) emp.MatchedPayRank = payRank;
        }
        emp.RestoreCareer(TryGetPropInt(e, "careerScale") == 10, TryGetPropInt(e, "careerRole", -1), TryGetPropInt(e, "careerTarget", -1));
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

    private Team DeserializeTeam(JsonElement e, Dictionary<int, Employee> unassigned)
    {
        var t = new Team
        {
            DesktopId = e.TryGetProperty("desktopId", out var teamId) ? teamId.GetString() : Guid.NewGuid().ToString("N"),
            Name = _teamMgr.AvailableName(e.GetProperty("name").GetString()), Task = (TeamTask)e.GetProperty("task").GetInt32(),
            ProdSlider = e.GetProperty("prodSlider").GetSingle(), OutsourceMonthsRemaining = e.GetProperty("outsourceRemaining").GetInt32()
        };
        t.AutoVacation = !e.TryGetProperty("autoVacation", out var autoVacation) || autoVacation.ValueKind != JsonValueKind.False;
        static int VacationField(JsonElement team, string key) => team.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int count) ? count : 0;
        t.RestoreVacation(VacationField(e, "vacationRemaining"), VacationField(e, "vacationTaken"), 31);
        int capId = e.GetProperty("captainId").GetInt32();
        foreach (var id in e.GetProperty("memberIds").EnumerateArray())
        {
            int mid = id.GetInt32();
            if (!unassigned.Remove(mid, out var emp)) continue;
            t.Members.Add(emp);
            emp.TeamName = t.Name;
            if (mid == capId) { t.Captain = emp; emp.IsCaptain = true; }
        }
        int plannerId = TryGetPropInt(e, "plannerId");
        t.Planner = t.Members.Find(member => member.Id == plannerId && member.PlanningLevel > 0);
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
                if (!ct.TryGetProperty("careerScale", out _)) delivery.RequiredLevel *= 2;
                delivery.AssignedTeam = t;
                OutsourceTaskPool.Add(delivery);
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
        return t;
    }

    // ══════════════════ 项目 ══════════════════
    private static string SerializeProj(GameProject p) =>
        JsonSerializer.Serialize(new
        {
            desktopId = p.DesktopId, desktopLaunchDay = p.DesktopLaunchDay, name = p.Name, platformCatalogId = p.PlatformCatalogId, genre = (int)p.Genre, theme = (int)p.Theme, platform = (int)p.Platform, phase = (int)p.Phase,
            graphics = p.GraphicsScore, gameplay = p.GameplayScore, audio = p.AudioScore,
            network = p.NetworkScore, ai = p.AIScore, stability = p.StabilityScore,
            progress = p.DevProgress, estimated = p.EstimatedMonths, spent = p.MonthsSpent, bugs = p.BugCount, lastSprint = p.LastSprintMonth,
            directionPrompted = p.DirectionPrompted, releaseEvidence = p.ReleaseEvidence,
            marketing = (int)p.Marketing, mBudget = p.MarketingBudget, scale = p.Scale,
            campaignStarted = p.MarketingSprintStarted, campaignStartMonth = p.MarketingStartMonth,
            campaignMonths = p.MarketingSprintMonths, campaignSpent = p.MarketingSprintSpent, campaignHype = p.MarketingHype,
            trackedMarketingSpend = p.TrackedMarketingSpend,
            priceModel = (int)p.PriceModel, adIntensity = p.AdIntensity,
            story = p.StoryScore, price = p.SuggestedPrice,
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
            log = p.DevLog, continuation = SaveProjectContinuation(p)
        });

    private static GameProject DeserializeProj(JsonElement e)
    {
        var jn = JsonNode.Parse(e.GetRawText())!;
        var phase = (DevPhase)(int)jn["phase"]!;
        float lastSprint = (float?)jn["lastSprint"] ?? -3f;
        // Legacy saves recorded settlement, but not a dismissed or queued choice. Only
        // pre-development projects can safely be treated as never prompted in that format.
        bool alreadyStarted = phase is not (DevPhase.Idle or DevPhase.Planning or DevPhase.ConceptPlanning);
        bool prompted = lastSprint >= 0 || ((bool?)jn["directionPrompted"] ?? alreadyStarted);
        var project = new GameProject()
        {
            PlatformCatalogId = Guid.TryParseExact((string)jn["platformCatalogId"], "N", out var catalogId) ? catalogId.ToString("N") : Guid.NewGuid().ToString("N"),
            DesktopLaunchDay = (int?)jn["desktopLaunchDay"] ?? 0, DesktopId = (string)jn["desktopId"] ?? Guid.NewGuid().ToString("N"), Name = (string)jn["name"]!, Genre = (GameGenre)(int)jn["genre"]!, Theme = (GameTheme)(int)jn["theme"]!,
            Platform = (Platform)(int)jn["platform"]!, Phase = phase,
            GraphicsScore = (float)jn["graphics"]!, GameplayScore = (float)jn["gameplay"]!,
            AudioScore = (float)jn["audio"]!, StoryScore = (float)jn["story"]!,
            NetworkScore = (float)jn["network"]!, AIScore = (float)jn["ai"]!,
            StabilityScore = (float)jn["stability"]!,
            DevProgress = (float)jn["progress"]!, EstimatedMonths = (float)jn["estimated"]!,
            ReleaseEvidence = jn["releaseEvidence"]?.Deserialize<ReleaseAchievementEvidence>(),
            MonthsSpent = (float)jn["spent"]!, LastSprintMonth = lastSprint, DirectionPrompted = prompted, BugCount = (int)jn["bugs"]!,
            Marketing = (MarketingStrategy)(int)jn["marketing"]!, MarketingBudget = (float)jn["mBudget"]!,
            MarketingSprintStarted = (bool?)jn["campaignStarted"] ?? (phase == DevPhase.Marketing || (float)jn["progress"]! >= 0.9f),
            MarketingStartMonth = (int?)jn["campaignStartMonth"] ?? -1,
            MarketingSprintMonths = (int?)jn["campaignMonths"] ?? (phase == DevPhase.Marketing ? 3 : 0),
            MarketingSprintSpent = (int?)jn["campaignSpent"] ?? 0,
            MarketingHype = (float?)jn["campaignHype"] ?? (phase == DevPhase.Marketing ? 10f : 0f),
            TrackedMarketingSpend = (double?)jn["trackedMarketingSpend"],
            Scale = (float)jn["scale"]!, PriceModel = (PriceModel)(int)jn["priceModel"]!,
            AdIntensity = (float)jn["adIntensity"]!, SuggestedPrice = (float)jn["price"]!,
            OriginalReleaseMonth = (int)jn["originMonth"]!, MonthsOnMarket = (int)(float)jn["monthsOnMarket"]!,
            BrandPower = (float)jn["brandPower"]!, HasModKit = (bool)jn["hasModKit"]!, IsLongTail = (bool)jn["isLongTail"]!,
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
            UsedStarterEngine = (bool?)jn["usedStarterEngine"], PublishedReviewScore = (int?)jn["reviewScore"],
            EngineName = (string)jn["engine"]!, PredecessorScore = (float)jn["predecessorScore"]!,
            IPName = (string)jn["ipName"]!,
            DevLog = jn["log"]!.AsArray().Select(x => (string)x!).ToList()
        };
        RestoreProjectContinuation(e, project);
        if (!project.IsReleased && GameDevManager.IsSequelProject(project) &&
            project.Phase is DevPhase.Planning or DevPhase.ConceptPlanning or DevPhase.Developing or DevPhase.Marketing)
            project.EstimatedMonths = Mathf.Max(GameDevManager.SequelMinimumMonths, project.EstimatedMonths);
        return project;
    }

    // ══════════════════ 科技 ══════════════════
    private string SerializeTechs()
    {
        var s = new System.Text.StringBuilder();
        s.Append("\"techs\":{");
        s.Append($"\"engineOpen\":{JsonBool(_techMgr.EngineOpenForLicense)},");
        s.Append("\"researched\":[");
        int ri = 0;
        foreach (var t in _techMgr.ResearchedTech.Where(entry => entry.Value))
        { if (ri++ > 0) s.Append(","); s.Append(JsonStr(t.Key)); }
        s.Append("],\"progress\":[");
        ri = 0;
        foreach (var kv in _techMgr.ResearchProgress)
        { if (ri++ > 0) s.Append(","); s.Append($"{{\"k\":{JsonStr(kv.Key)},\"v\":{kv.Value}}}"); }
        s.Append("]}");
        return s.ToString();
    }

    private void DeserializeTechs(JsonElement e)
    {
        _techMgr.ResearchedTech.Clear();
        foreach (var t in e.GetProperty("researched").EnumerateArray())
            _techMgr.ResearchedTech[t.GetString()] = true;
        _techMgr.ResearchProgress.Clear();
        foreach (var p in e.GetProperty("progress").EnumerateArray())
            _techMgr.ResearchProgress[p.GetProperty("k").GetString()] = p.GetProperty("v").GetSingle();
        // engineOpenForLicense
        if (e.TryGetProperty("engineOpen", out var eo))
            _techMgr.EngineOpenForLicense = eo.GetBoolean();
    }

    // ══════════════════ 引擎 ══════════════════
    private string SerializeEngine(GameEngine e)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("{");
        sb.Append($"\"starter\":{JsonBool(e.IsStarterEngine)},\"name\":{JsonStr(e.Name)},\"gen\":{e.Generation},\"ver\":{JsonStr(e.VersionTag)}");
        sb.Append($",\"debt\":{e.TechDebt},\"stab\":{e.Stability},\"perf\":{e.Performance},\"eff\":{e.DevEfficiency}");
        sb.Append($",\"position\":{(int)e.Position}");
        sb.Append($",\"biz\":{(int)e.BizModel},\"buyout\":{e.BuyoutPrice},\"sub\":{e.SubscriptionPrice},\"royalty\":{e.RoyaltyRate}");
        sb.Append($",\"licCount\":{e.LicenseCount},\"share\":{e.MarketShare},\"rep\":{e.Reputation}");
        sb.Append($",\"monRev\":{e.MonthlyRevenue},\"totalRev\":{e.TotalRevenue}");
        sb.Append($",\"deprecated\":{JsonBool(e.IsDeprecated)},\"isDev\":{JsonBool(e.IsDeveloping)},\"devRemaining\":{e.DevMonthsRemaining}");
        if (e.IsDeveloping) sb.Append(",\"scheduleVersion\":1,\"workCredit\":").Append(JsonSerializer.Serialize(e.WorkCredit));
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
        if (!e.TryGetProperty("scheduleVersion", out _)) eng.MigrateLegacySchedule();
        eng.UpdateCapabilities();
        eng.DerivePerks();
        return eng;
    }

    // ══════════════════ 对手 ══════════════════
    private static string SerializeStudio(AIStudio s)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("{");
        sb.Append($"\"name\":{JsonStr(s.Name)},\"founded\":{s.FoundedMonth},\"rep\":{s.Reputation}");
        sb.Append($",\"money\":{s.Money},\"empCount\":{s.EmployeeCount},\"hasEngine\":{JsonBool(s.HasPlayerEngine)}");
        sb.Append($",\"listed\":{JsonBool(s.IsListed)},\"sPrice\":{s.SharePrice},\"sOut\":{s.SharesOutstanding}");
        sb.Append($",\"expProfit\":{s.ExpectedProfit},\"divRate\":{s.DividendRate},\"bkCounter\":{s.BankruptcyCounter}");
        sb.Append($",\"trVol\":{s.TradingVolume},\"lastQRev\":{s.LastQuarterRevenue},\"lastQExp\":{s.LastQuarterExpense},\"lastQProfit\":{s.LastQuarterProfit}");
        sb.Append($",\"priceWarLeft\":{s.PriceWarReleasesLeft}");
        sb.Append(",\"engineContract\":").Append(JsonSerializer.Serialize(s.License));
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
            sb.Append($"{{\"n\":{JsonStr(r.Name)},\"sc\":{r.Score},\"sa\":{r.Sales},\"m\":{r.ReleaseMonth},\"g\":{(int)r.Genre},\"t\":{(int)r.Theme}}}");
        }
        sb.Append("]}");
        return sb.ToString();
    }

    private static AIStudio DeserializeStudio(JsonElement e)
    {
        var s = new AIStudio
        {
            Name = e.GetProperty("name").GetString(), FoundedMonth = e.GetProperty("founded").GetInt32(),
            Reputation = e.GetProperty("rep").GetInt32(), Money = e.GetProperty("money").GetSingle(),
            EmployeeCount = e.GetProperty("empCount").GetInt32(), HasPlayerEngine = e.GetProperty("hasEngine").GetBoolean()
        };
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
        s.QuarterLicenseExpense = TryGetPropFloat(e, "engineExpense", 0);
        s.RestoreMarketRecord(e);
        // PriceHistory
        if (e.TryGetProperty("ph", out var ph))
        {
            foreach (var p in ph.EnumerateArray())
                StudioShares.RecordClose(s.PriceHistory, p.GetProperty("m").GetInt32(), p.GetProperty("p").GetSingle());
        }
        // Releases
        foreach (var r in e.GetProperty("releases").EnumerateArray())
            s.Releases.Add(new AIStudio.AIGameRelease
            {
                Name = GameTitles.RepairLegacy(CompetitorAI.RepairLegacySniperName(r.GetProperty("n").GetString(), s.Name), s.Name), Score = r.GetProperty("sc").GetSingle(),
                Sales = r.GetProperty("sa").GetInt32(), ReleaseMonth = r.GetProperty("m").GetInt32(),
                Genre = (GameGenre)TryGetPropInt(r, "g", (int)GameGenre.RPG),
                Theme = (GameTheme)TryGetPropInt(r, "t", (int)GameTheme.Fantasy)
            });
        return s;
    }

    // ══════════════════ 主机生命周期 ══════════════════
    private int _currentConsoleGen = 1;
    private int _consoleKitCost = 8000;
    public int ConsoleKitCost => _consoleKitCost;
    private bool _hasDevKitCurrent = true;
    private bool _hasDevKitNext = false;
    private int _monthsUntilNextConsole = 72;
    private int _nextConsoleGen = 2;
    public int ConsoleSwitchMonth { get; private set; } // 最近一次主机换代的月份

    public int CurrentConsoleGen => _currentConsoleGen;
    public bool HasDevKitForPlatform(Platform p)
    {
        if (p == Platform.PC) return true;
        return _hasDevKitCurrent; // 主机需要开发套件
    }

    private void CheckConsoleLifecycle()
    {
        _monthsUntilNextConsole--;
        if (_monthsUntilNextConsole <= 0)
        {
            _currentConsoleGen = _nextConsoleGen;
            _nextConsoleGen++;
            _hasDevKitCurrent = _hasDevKitNext;
            _hasDevKitNext = false;
            _consoleKitCost = (int)(_consoleKitCost * 1.3f);
            _monthsUntilNextConsole = 60 + new Random().Next(24);
            ConsoleSwitchMonth = GameMonth;

            ShowPopup(Loc.Tr("comp.console_gen_title"),
                Loc.TrF("comp.console_gen_body", _currentConsoleGen, _consoleKitCost),
                new Color(0.2f, 0.7f, 1f));
        }

        // 旧主机退市提醒（最后一年）
        if (_monthsUntilNextConsole < 12 && _monthsUntilNextConsole == 11)
        {
            ShowToast(Loc.Tr("comp.console_gen_warn"),
                    Loc.TrF("comp.console_gen_warn_body", _nextConsoleGen),
                    new Color(1f, 0.7f, 0.2f));
        }
    }

    public bool BuyDevKitNext()
    {
        if (_hasDevKitNext) return true;
        if (_res.SpendMoney(_consoleKitCost, "dev_kit"))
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
