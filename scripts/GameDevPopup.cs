using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// 游戏开发弹出窗口 - 独立Popup处理开发全流程
/// </summary>
public class GameDevPopup
{
    private readonly GameManager _gm;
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
    internal bool OwnsPanel(Panel panel) => panel == _panel;

    private void WatchProjectStatus()
    {
        _lastStatusMonth = _gm.GameMonth;
        if (_statusTimer != null) return;
        _statusTimer = new Timer { Name = "ProjectStatusRefresh", WaitTime = 0.2, Autostart = true };
        _panel.AddChild(_statusTimer);
        _statusTimer.Timeout += () =>
        {
            if (!_gm.IsTopManagementPanel(_panel) || _panel.IsQueuedForDeletion() || _lastStatusMonth == _gm.GameMonth) return;
            int scrollPosition = _scroll.ScrollVertical;
            RenderStep3_Status();
            _scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, scrollPosition);
        };
    }

    private GameGenre? _selectedGenre;
    private GameTheme? _selectedTheme;
    private Platform _selectedPlatform = Platform.PC;
    private MarketingStrategy _selectedMkt = MarketingStrategy.Normal;
    private float _selectedMonths = 12f;
    private bool _onlineServices;
    private float _selectedBudget = 50000f;
    private float _selectedScale = 0.5f;            // 规模 0~1
    private string _projectName;
    private HBoxContainer _planFooter;
    private string _defaultName;
    private string _defaultNameTheme;
    private float _graphicsShare = 0.33f, _audioShare = 0.33f;
    private string _selectedIPName = "";             // IP系列名
    private PriceModel _selectedPrice = PriceModel.BuyToPlay;
    private float _selectedAdIntensity;              // 广告强度 0~1
    private float _selectedCustomPrice = -1f;         // 自定义售价，-1=使用推荐
    private float[] _selectedDesign = new float[] { 20f, 20f, 20f, 20f, 20f };
    private static readonly string[] DesignKeys = { "difficulty", "freedom", "narrative", "strategy", "social" };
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

    public void Close() { if (_panel != null && GodotObject.IsInstanceValid(_panel)) { _panel.QueueFree(); _panel = null; } }

    /// <summary>直接从外部打开指定项目的开发状态页（不经过创建立项流程）</summary>
    public void ShowProjectStatus(GameProject proj)
    {
        if (_panel == null || !GodotObject.IsInstanceValid(_panel) || _panel.IsQueuedForDeletion()) Show();
        // 跳过 Step0/1/2，直接进入状态面板。_currentProj 用于 RenderStep3 选中目标项目
        _readOnly = true;
        _currentProj = proj;
        RenderStep3_Status();
    }

    public void Show()
    {
        var vp = _gm.GetViewport().GetVisibleRect().Size;
        float margin = S(40);

        _panel = new Panel
        {
            Position = new(margin, margin),
            Size = new(vp.X - margin * 2, vp.Y - margin * 2),
        };
        Theme.ApplyPanel(_panel, new Color(0.97f, 0.96f, 0.94f, 0.98f), new Color(0.2f, 0.4f, 0.8f, 0.5f), 10, 2, 4);

        var title = new Label { Text = Loc.Tr("devpop.title"), Position = new(S(20), S(12)), Size = new(_panel.Size.X - S(80), S(30)) };
        title.AddThemeFontSizeOverride("font_size", 22);
        title.AddThemeColorOverride("font_color", Theme.AccentDark);
        _panel.AddChild(title);

        var closeBtn = new Button { Text = "✕", Position = new(_panel.Size.X - S(50), S(8)), Size = new(S(35), S(30)), Flat = true };
        closeBtn.AddThemeFontSizeOverride("font_size", 18);
        closeBtn.AddThemeColorOverride("font_color", Theme.Danger);
        closeBtn.AddThemeColorOverride("font_hover_color", Theme.TextMuted);
        closeBtn.AddThemeColorOverride("font_pressed_color", Theme.TextPrimary);
        closeBtn.Pressed += () => _gm.CloseAll();
        _panel.AddChild(closeBtn);

        _scroll = new ScrollContainer { Position = new(S(20), S(50)), Size = new(_panel.Size.X - S(40), _panel.Size.Y - S(60)) };
        _scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        _content = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _scroll.AddChild(_content);
        _panel.AddChild(_scroll);

        _gm.PushPanel(_panel);
    }

    private void ClearContent()
    {
        if (_planFooter != null)
        {
            _planFooter.QueueFree();
            _planFooter = null;
            _scroll.Size = new(_scroll.Size.X, _panel.Size.Y - S(60));
        }
        foreach (var c in _content.GetChildren()) { _content.RemoveChild(c); c.QueueFree(); }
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
        if (!useTheme) b.AddThemeColorOverride("font_color", Theme.TextPrimary);
        return b;
    }

    // ===== Step 0: 选择项目 =====
    public void RenderStep0_SelectProject()
    {
        _currentProj = null;
        _readOnly = false;
        ClearContent();
        _content.AddChild(MakeLabel(Loc.Tr("dev.select"), 18, Theme.AccentDark));
        _content.AddChild(new MarginContainer { CustomMinimumSize = new(0, 6) });

        _content.AddChild(MakeLabel(Loc.Tr("dev.select_genre"), 13, Theme.TextSecondary));
        var grid = new GridContainer { Columns = 5 };
        var unlockedGenres = GetUnlockedGenres();

        foreach (var genre in unlockedGenres)
        {
            var g = genre;
            bool sel = _selectedGenre == g;
            var btn = MakeBtn(sel ? "▸ " + g.Name() : g.Name(), 120, 36, 12);
            if (sel) btn.AddThemeColorOverride("font_color", new Color(0.20f, 0.40f, 0.70f));
            btn.Pressed += () => { _selectedGenre = g; RenderStep0_SelectProject(); };
            grid.AddChild(btn);
        }
        _content.AddChild(grid);

        _content.AddChild(new MarginContainer { CustomMinimumSize = new(0, 8) });
        _content.AddChild(MakeLabel(Loc.Tr("dev.select_theme"), 13, Theme.TextSecondary));
        var grid2 = new GridContainer { Columns = 5 };
        var unlockedThemes = GetUnlockedThemes();

        foreach (var theme in unlockedThemes)
        {
            var t = theme;
            bool sel = _selectedTheme == t;
            var btn = MakeBtn(sel ? "▸ " + t.Name() : t.Name(), 120, 36, 12);
            if (sel) btn.AddThemeColorOverride("font_color", new Color(0.70f, 0.40f, 0.15f));
            btn.Pressed += () => { _selectedTheme = t; RenderStep0_SelectProject(); };
            grid2.AddChild(btn);
        }
        _content.AddChild(grid2);

        if (_selectedGenre != null && _selectedTheme != null)
        {
            _content.AddChild(new MarginContainer { CustomMinimumSize = new(0, 8) });
            var selPanel = new Panel();
            selPanel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
            {
                BgColor = new Color(0.95f, 0.97f, 0.99f),
                BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
                BorderColor = new Color(0.20f, 0.40f, 0.70f, 0.5f),
                CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6
            });
            selPanel.CustomMinimumSize = new(0, 42);
            var selRow = new HBoxContainer { Position = new(10, 6), Size = new(S(400), 30) };
            selRow.AddChild(MakeLabel(Loc.TrF("dev.selected", _selectedGenre.Value.Name(), _selectedTheme.Value.Name()), 14, new Color(0.20f, 0.40f, 0.70f)));
            selPanel.AddChild(selRow);
            _content.AddChild(selPanel);

            _content.AddChild(new MarginContainer { CustomMinimumSize = new(0, 6) });
            var nextBtn = MakeBtn(Loc.Tr("dev.next_step"), 200, 36, 14);
            nextBtn.Pressed += () => { RenderStep1_Planning(); };
            _content.AddChild(nextBtn);
        }
    }

    private List<GameGenre> GetUnlockedGenres()
    {
        var list = new List<GameGenre>(GameInitialUnlocks.StartGenres);
        var map = new Dictionary<string, GameGenre>
        {
            ["rac"] = GameGenre.RAC, ["sim"] = GameGenre.SIM,
            ["spo"] = GameGenre.SPO, ["mus"] = GameGenre.MUS,
            ["ftg"] = GameGenre.FTG, ["moba"] = GameGenre.MOBA,
            ["mmo"] = GameGenre.MMO, ["rts"] = GameGenre.RTS,
            ["hor"] = GameGenre.HOR, ["san"] = GameGenre.SAN,
            ["rog"] = GameGenre.ROG, ["vis"] = GameGenre.VIS,
            ["pzl"] = GameGenre.PZL,
        };
        foreach (var kv in _techMgr.ResearchedTech)
        {
            if (kv.Value && kv.Key.StartsWith("genre_"))
            {
                string suffix = kv.Key.Replace("genre_", "");
                if (map.TryGetValue(suffix, out var g) && !list.Contains(g))
                    list.Add(g);
            }
        }
        // 新手教程过滤
        var tutMgr = _gm.GetNode<TutorialManager>("TutorialManager");
        if (tutMgr != null)
            list = list.Where(g => tutMgr.GetAvailableGenres().Contains(g)).ToList();
        return list;
    }

    private List<GameTheme> GetUnlockedThemes()
    {
        var list = new List<GameTheme>(GameInitialUnlocks.StartThemes);
        // 技术ID → 枚举 映射表
        var map = new Dictionary<string, GameTheme>
        {
            ["cyber"] = GameTheme.Cyberpunk, ["steam"] = GameTheme.Steampunk,
            ["horror"] = GameTheme.Horror, ["comedy"] = GameTheme.Comedy,
            ["romance"] = GameTheme.Romance, ["war"] = GameTheme.War,
            ["mystery"] = GameTheme.Mystery, ["school"] = GameTheme.School,
            ["myth"] = GameTheme.Myth, ["western"] = GameTheme.Western,
            ["space"] = GameTheme.Space, ["fantasy"] = GameTheme.Fantasy,
            ["scifi"] = GameTheme.SciFi, ["modern"] = GameTheme.Modern,
            ["historical"] = GameTheme.Historical, ["postapoc"] = GameTheme.PostApoc,
        };
        foreach (var kv in _techMgr.ResearchedTech)
        {
            if (kv.Value && kv.Key.StartsWith("theme_"))
            {
                string suffix = kv.Key.Replace("theme_", "");
                if (map.TryGetValue(suffix, out var t) && !list.Contains(t))
                    list.Add(t);
            }
        }
        // 新手教程过滤
        var tutMgr2 = _gm.GetNode<TutorialManager>("TutorialManager");
        if (tutMgr2 != null)
            list = list.Where(t => tutMgr2.GetAvailableThemes().Contains(t)).ToList();
        return list;
    }

    private static float GetCompatibility(GameGenre genre, GameTheme theme)
    {
        var dict = new Dictionary<(GameGenre, GameTheme), float>
        {
            [(GameGenre.RPG, GameTheme.Fantasy)] = 1.0f,
            [(GameGenre.RPG, GameTheme.SciFi)] = 0.85f,
            [(GameGenre.RPG, GameTheme.Historical)] = 0.8f,
            [(GameGenre.RPG, GameTheme.Myth)] = 0.95f,
            [(GameGenre.ACT, GameTheme.Fantasy)] = 0.85f,
            [(GameGenre.ACT, GameTheme.PostApoc)] = 0.9f,
            [(GameGenre.FPS, GameTheme.Modern)] = 0.95f,
            [(GameGenre.FPS, GameTheme.War)] = 1.0f,
            [(GameGenre.FPS, GameTheme.SciFi)] = 0.9f,
            [(GameGenre.FPS, GameTheme.Cyberpunk)] = 0.95f,
            [(GameGenre.HOR, GameTheme.Horror)] = 1.0f,
            [(GameGenre.HOR, GameTheme.Mystery)] = 0.9f,
            [(GameGenre.SLG, GameTheme.Historical)] = 0.9f,
            [(GameGenre.SLG, GameTheme.War)] = 1.0f,
            [(GameGenre.AVG, GameTheme.Fantasy)] = 0.9f,
            [(GameGenre.AVG, GameTheme.Mystery)] = 0.85f,
            [(GameGenre.RAC, GameTheme.Modern)] = 0.95f,
            [(GameGenre.SPO, GameTheme.Modern)] = 0.95f,
            [(GameGenre.MUS, GameTheme.Comedy)] = 0.85f,
            [(GameGenre.FTG, GameTheme.Fantasy)] = 0.85f,
            [(GameGenre.MOBA, GameTheme.Fantasy)] = 0.9f,
            [(GameGenre.MMO, GameTheme.Fantasy)] = 0.95f,
            [(GameGenre.RTS, GameTheme.SciFi)] = 0.9f,
            [(GameGenre.RTS, GameTheme.War)] = 0.95f,
            [(GameGenre.SAN, GameTheme.Modern)] = 0.95f,
            [(GameGenre.SAN, GameTheme.Space)] = 0.9f,
            [(GameGenre.PZL, GameTheme.Comedy)] = 0.85f,
            [(GameGenre.VIS, GameTheme.Romance)] = 0.9f,
            [(GameGenre.VIS, GameTheme.School)] = 0.85f,
        };
        return dict.TryGetValue((genre, theme), out var v) ? v : 0.4f + ((int)genre % 5) * 0.08f;
    }

    // ===== Step 1: 立项详情 =====
    private CheckBox _reuseCheck;
    private bool _canReuse;

    private void RenderStep1_Planning()
    {
        ClearContent();
        _content.AddChild(MakeLabel(Loc.TrF("devpop.plan_title", _selectedGenre.Value.Name(), _selectedTheme.Value.Name()), 18, Theme.TextPrimary));

        string themeName = _selectedTheme.Value.Name();
        if (_defaultNameTheme != themeName || _defaultName == null || _devMgr.Projects.Any(p => p.Name == _defaultName))
        {
            string stem = PlaytestText.Get("plan.default", themeName);
            _defaultName = stem;
            int suffix = 2;
            while (_devMgr.Projects.Any(p => p.Name == _defaultName)) _defaultName = $"{stem} {suffix++}";
            _defaultNameTheme = themeName;
        }
        var nameRow = new HBoxContainer();
        nameRow.AddChild(MakeLabel(PlaytestText.Get("plan.name"), 14, Theme.TextPrimary));
        var nameInput = new LineEdit { Name = "ProjectName", Text = _projectName ?? _defaultName, PlaceholderText = _defaultName,
            MaxLength = 60, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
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
        _content.AddChild(nameRow);

        BoxContainer columns = _scroll.Size.X >= S(760) ? new HBoxContainer() : new VBoxContainer();
        columns.Name = "PlanningColumns";
        columns.AddThemeConstantOverride("separation", (int)S(14));
        _content.AddChild(columns);
        VBoxContainer Card(string title)
        {
            var card = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
            var style = Theme.Card(8, 0);
            style.ContentMarginLeft = style.ContentMarginRight = S(16);
            style.ContentMarginTop = style.ContentMarginBottom = S(12);
            card.AddThemeStyleboxOverride("panel", style);
            var box = new VBoxContainer();
            box.AddThemeConstantOverride("separation", (int)S(5));
            box.AddChild(MakeLabel(title, 16, Theme.AccentDark));
            card.AddChild(box);
            columns.AddChild(card);
            return box;
        }
        var production = Card(PlaytestText.Get("plan.production"));
        var business = Card(PlaytestText.Get("plan.business"));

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
            _reuseCheck.AddThemeColorOverride("font_color", new Color(1f, 0.7f, 0.3f));
            _reuseCheck.AddThemeColorOverride("font_hover_color", new Color(0.40f, 0.40f, 0.40f));
            _reuseCheck.AddThemeColorOverride("icon_hover_color", new Color(0.40f, 0.40f, 0.40f));
            production.AddChild(_reuseCheck);
        }

        // 平台选择
        var platRow = new HBoxContainer();
        platRow.AddChild(MakeLabel(Loc.Tr("dev.platform") + ":", 14, Theme.TextPrimary));
        var platOpt = new OptionButton();
        foreach (Platform p in System.Enum.GetValues<Platform>())
        {
            bool canUse = _devMgr.PlatformAvailable(p);
            platOpt.AddItem(p.Name());
            if (!canUse) platOpt.SetItemDisabled(platOpt.ItemCount - 1, true);
        }
        platOpt.Selected = (int)_selectedPlatform;
        platOpt.ItemSelected += (long i) => _selectedPlatform = (Platform)i;
        platRow.AddChild(platOpt);
        production.AddChild(platRow);
        var online = new CheckBox { Name = "OnlineServices", Text = Loc.Tr("dev.online_option"),
            TooltipText = Loc.Tr("dev.online_hint"), ButtonPressed = _onlineServices };
        online.AddThemeColorOverride("font_color", Theme.TextPrimary);
        online.AddThemeColorOverride("font_focus_color", Theme.TextPrimary);
        online.AddThemeColorOverride("font_hover_color", Theme.TextPrimary);
        online.Toggled += enabled => _onlineServices = enabled;
        production.AddChild(online);

        // 预计月份
        var monthsRow = new HBoxContainer();
        monthsRow.AddChild(MakeLabel(Loc.Tr("dev.est_months") + ":", 14, Theme.TextPrimary));
        var monthsSpin = new SpinBox { MinValue = 1, MaxValue = 60, Value = _selectedMonths };
        monthsSpin.ValueChanged += (v) => _selectedMonths = (float)v;
        monthsRow.AddChild(monthsSpin);
        production.AddChild(monthsRow);

        // 宣发策略
        var mktRow = new HBoxContainer();
        mktRow.AddChild(MakeLabel(Loc.Tr("devpop.marketing"), 14, Theme.TextPrimary));
        var mktOpt = new OptionButton();
        foreach (MarketingStrategy m in System.Enum.GetValues<MarketingStrategy>())
            mktOpt.AddItem(m.Name());
        mktOpt.Selected = (int)_selectedMkt;
        mktOpt.ItemSelected += (long i) => _selectedMkt = (MarketingStrategy)i;
        mktRow.AddChild(mktOpt);
        business.AddChild(mktRow);

        // 预算（输入框）
        var budgetRow = new HBoxContainer();
        budgetRow.AddChild(MakeLabel(Loc.Tr("devpop.mkt_budget"), 14, Theme.TextPrimary));
        var budgetInput = new LineEdit { Name = "MarketingBudget", Text = _selectedBudget.ToString("F0"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MaxLength = 10 };
        bool ReadBudget(out long amount) => long.TryParse(budgetInput.Text.Trim(), out amount) && amount >= 0 && amount <= 5_000_000;
        StyleInput(budgetInput);
        budgetRow.AddChild(budgetInput);
        business.AddChild(budgetRow);

        // ── 项目规模滑块 ──
        var scaleRow = new HBoxContainer();
        string scaleText = Loc.TrF("devpop.scale_only", _selectedScale * 100f);
        var scaleLabel = MakeLabel(scaleText, 14, Theme.TextPrimary);
        scaleRow.AddChild(scaleLabel);
        var scaleSlider = new HSlider { MinValue = 0, MaxValue = 1, Step = 0.01, Value = (_selectedScale - 0.1f) / 0.9f, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new(S(100), S(16)) };
        scaleSlider.ValueChanged += (v) => { _selectedScale = Mathf.Clamp((float)v * 0.9f + 0.1f, 0.1f, 1f); scaleLabel.Text = Loc.TrF("devpop.scale_only", _selectedScale * 100f); };
        scaleRow.AddChild(scaleSlider);
        production.AddChild(scaleRow);
        production.AddChild(MakeLabel(Loc.Tr("devpop.scale_hint"), 11, Theme.TextSecondary));

        // ── IP名称（留空=新IP） ──
        var ipRow = new HBoxContainer();
        ipRow.AddChild(MakeLabel(Loc.Tr("devpop.ip_series"), 14, Theme.TextPrimary));
        var ipInput = new LineEdit { Text = _selectedIPName, PlaceholderText = Loc.Tr("dev.ip_placeholder"), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        ipInput.TextChanged += (s) => _selectedIPName = s.Trim();
        StyleInput(ipInput);
        ipRow.AddChild(ipInput);
        production.AddChild(ipRow);
        production.AddChild(MakeLabel(Loc.Tr("devpop.ip_hint"), 11, Theme.TextSecondary));

        // ── 付费模式 ──
        var priceRow = new HBoxContainer();
        priceRow.AddChild(MakeLabel(Loc.Tr("dev.price_model") + ":", 14, Theme.TextPrimary));
        var priceOpt = new OptionButton();
        priceOpt.AddItem(Loc.Tr("dev.buy_to_play"));
        priceOpt.AddItem(Loc.Tr("dev.free_play"));
        priceOpt.Selected = _selectedPrice == PriceModel.BuyToPlay ? 0 : 1;
        priceRow.AddChild(priceOpt);
        business.AddChild(priceRow);

        var custRow = new HBoxContainer();
        custRow.AddChild(MakeLabel(Loc.Tr("dev.custom_price"), 14));
        float Recommended() => MathF.Round(Mathf.Lerp(5, 60, _selectedScale), MidpointRounding.AwayFromZero);
        var priceSpin = new SpinBox { MinValue = 5, MaxValue = 100, Value = _selectedCustomPrice < 0 ? Recommended() : _selectedCustomPrice, Step = 1 };
        priceSpin.ValueChanged += v => _selectedCustomPrice = (float)v;
        custRow.AddChild(priceSpin);
        var priceNote = MakeLabel(PlaytestText.Get("price", Recommended()), 12, Theme.TextSecondary);
        scaleSlider.ValueChanged += _ => {
            priceNote.Text = PlaytestText.Get("price", Recommended());
            if (_selectedCustomPrice < 0) priceSpin.SetValueNoSignal(Recommended());
        };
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
        void ShowPriceFields()
        {
            bool paid = _selectedPrice == PriceModel.BuyToPlay;
            custRow.Visible = paid;
            adRow.Visible = !paid;
            priceHint.Text = Loc.Tr(paid ? "dev.buy_hint" : "dev.ad_hint");
        }
        priceOpt.ItemSelected += i => { _selectedPrice = i == 0 ? PriceModel.BuyToPlay : PriceModel.Free; ShowPriceFields(); };
        ShowPriceFields();

        // ── 开发资源分配 ──
        production.AddChild(MakeLabel(Loc.Tr("devmenu.res_alloc"), 14, Theme.TextPrimary));
        float sG = _graphicsShare, sA = _audioShare, sP = 1 - sG - sA;
        Label aLabel2 = null!, pLabel2 = null!; HSlider aS = null!;
        var gRow = new HBoxContainer();
        var gLabel = MakeLabel($"{Loc.Tr("review.graphics")} {sG*100:F0}%", 13, new Color(0.2f, 0.4f, 0.8f));
        gRow.AddChild(gLabel);
        var gS = new HSlider { MinValue = 0, MaxValue = 1, Step = 0.01, Value = sG, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new(S(80), S(16)) };
        gS.ValueChanged += (v) => {
            sG = _graphicsShare = (float)v; sA = _audioShare = Mathf.Min(sA, 1 - sG); sP = 1 - sG - sA;
            gLabel.Text = $"{Loc.Tr("review.graphics")} {sG*100:F0}%"; aLabel2.Text = $"{Loc.Tr("review.audio")} {sA*100:F0}%"; pLabel2.Text = $"{Loc.Tr("review.gameplay")} {sP*100:F0}%";
            aS.MaxValue = 1 - sG; aS.Value = Mathf.Min((float)aS.Value, (float)aS.MaxValue);
        };
        gRow.AddChild(gS); production.AddChild(gRow);

        var aRow = new HBoxContainer();
        aLabel2 = MakeLabel($"{Loc.Tr("review.audio")} {sA*100:F0}%", 13, new Color(0.5f, 0.3f, 0.8f));
        aRow.AddChild(aLabel2);
        aS = new HSlider { MinValue = 0, MaxValue = 1 - sG, Step = 0.01, Value = sA, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new(S(80), S(16)) };
        aS.ValueChanged += (v) => { sA = _audioShare = (float)v; sP = 1 - sG - sA; aLabel2.Text = $"{Loc.Tr("review.audio")} {sA*100:F0}%"; pLabel2.Text = $"{Loc.Tr("review.gameplay")} {sP*100:F0}%"; };
        aRow.AddChild(aS); production.AddChild(aRow);

        var pRow = new HBoxContainer();
        pLabel2 = MakeLabel($"{Loc.Tr("review.gameplay")} {sP*100:F0}%", 13, new Color(0.8f, 0.3f, 0.2f));
        pRow.AddChild(pLabel2);
        pRow.AddChild(MakeLabel(Loc.Tr("devmenu.auto"), 10, new Color(0.15f, 0.15f, 0.15f)));
        production.AddChild(pRow);

        // ── 设计方向：5项分配，总和100% ──
        business.AddChild(MakeLabel("", 4, Colors.Transparent));
        business.AddChild(MakeLabel(Loc.Tr("devmenu.design_direction"), 14, Theme.TextPrimary));
        HSlider[] designSliders = new HSlider[5];
        Label[] designValLabels = new Label[5];
        for (int i = 0; i < 5; i++)
        {
            int idx = i;
            var row = new HBoxContainer();
            var nameL = MakeLabel(Loc.Tr($"design.{DesignKeys[i]}.name"), 12, Theme.TextPrimary);
            nameL.CustomMinimumSize = new(S(80), 0);
            row.AddChild(nameL);
            var slider = new HSlider { MinValue = 0, MaxValue = 100, Value = _selectedDesign[i], Step = 1, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new(S(80), S(16)) };
            designSliders[i] = slider;
            var valL = MakeLabel($"{_selectedDesign[i]:F0}%", 11, new Color(0.3f, 0.5f, 0.3f));
            valL.CustomMinimumSize = new(S(35), 0);
            designValLabels[i] = valL;
            slider.ValueChanged += (v) =>
            {
                float newVal = Mathf.Round((float)v);
                float old = _selectedDesign[idx];
                float delta = newVal - old;
                if (Mathf.Abs(delta) < 0.5f) return;
                _selectedDesign[idx] = Mathf.Clamp(newVal, 0, 100);
                if (delta > 0)
                {
                    float remaining = delta;
                    for (int iter = 0; iter < 10 && remaining > 0.5f; iter++)
                    {
                        float each = remaining / 4f;
                        float reduced = 0;
                        for (int j = 0; j < 5; j++)
                        {
                            if (j == idx) continue;
                            float dec = Mathf.Min(each, _selectedDesign[j]);
                            _selectedDesign[j] -= dec;
                            reduced += dec;
                        }
                        remaining -= reduced;
                        if (remaining < 0.5f) break;
                    }
                }
                else
                {
                    float remaining = -delta;
                    for (int iter = 0; iter < 10 && remaining > 0.5f; iter++)
                    {
                        float each = remaining / 4f;
                        float added = 0;
                        for (int j = 0; j < 5; j++)
                        {
                            if (j == idx) continue;
                            float inc = Mathf.Min(each, 100f - _selectedDesign[j]);
                            _selectedDesign[j] += inc;
                            added += inc;
                        }
                        remaining -= added;
                        if (remaining < 0.5f) break;
                    }
                }
                float sum = 0;
                for (int j = 0; j < 5; j++) { _selectedDesign[j] = Mathf.Round(_selectedDesign[j]); sum += _selectedDesign[j]; }
                int corr = 100 - (int)sum;
                if (corr != 0) { _selectedDesign[idx] = Mathf.Clamp(_selectedDesign[idx] + corr, 0, 100); }
                for (int j = 0; j < 5; j++)
                {
                    designValLabels[j].Text = $"{_selectedDesign[j]:F0}%";
                    if (j != idx) designSliders[j].SetValueNoSignal(_selectedDesign[j]);
                }
            };
            row.AddChild(slider);
            row.AddChild(valL);
            business.AddChild(row);
        }

        var btnRow = new HBoxContainer { Position = new(S(20), _panel.Size.Y - S(56)), Size = new(_scroll.Size.X, S(40)) };
        _planFooter = btnRow;
        _scroll.Size = new(_scroll.Size.X, _panel.Size.Y - S(118));
        var backBtn = MakeBtn(Loc.Tr("dev.back"), 100, 36);
        backBtn.Pressed += () => { RenderStep0_SelectProject(); };
        btnRow.AddChild(backBtn);

        var createBtn = MakeBtn(Loc.Tr("dev.create_assign"), 180, 36);
        Theme.ApplyPrimaryButton(createBtn);
        var budgetNote = MakeLabel("", 13, Theme.TextPrimary, HorizontalAlignment.Center);
        budgetNote.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        budgetNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        btnRow.AddChild(budgetNote);
        bool submitting = false;
        void UpdateCost()
        {
            bool valid = ReadBudget(out long budget);
            bool affordable = valid && (budget == 0 || budget <= _res.Money);
            if (valid) _selectedBudget = budget;
            createBtn.Disabled = submitting || !affordable;
            budgetNote.Text = !valid ? PlaytestText.Get("plan.invalid") : !affordable
                ? PlaytestText.Get("plan.broke", budget, budget - _res.Money)
                : PlaytestText.Get("plan.spend", budget, _res.Money - budget);
            budgetNote.AddThemeColorOverride("font_color", affordable ? Theme.TextPrimary : Theme.Danger);
        }
        budgetInput.TextChanged += _ => UpdateCost();
        UpdateCost();
        createBtn.Pressed += () =>
        {
            UpdateCost();
            if (createBtn.Disabled) return;
            submitting = createBtn.Disabled = true;
            float months = _selectedMonths;
            // 查询同IP前作数据
            float predScore = 0;
            int predSales = 0;
            string ipName = _selectedIPName;
            if (!string.IsNullOrWhiteSpace(ipName))
            {
                var pred = _devMgr.CompletedProjects.Where(p => p.IPName == ipName)
                    .OrderByDescending(p => p.FinalScore).FirstOrDefault();
                if (pred != null) { predScore = pred.FinalScore; predSales = pred.Sales; }
            }
            var proj = _devMgr.CreateProject(
                true, string.IsNullOrWhiteSpace(nameInput.Text) ? _defaultName : nameInput.Text.Trim(),
                _selectedGenre!.Value, _selectedTheme!.Value, _selectedPlatform,
                months, _selectedMkt, _selectedBudget,
                _selectedScale, _selectedPrice, _selectedAdIntensity,
                ipName: ipName, predScore: predScore, predSales: predSales,
                budgetGraphics: sG, budgetAudio: sA, budgetGameplay: sP,
                customPrice: _selectedPrice == PriceModel.BuyToPlay ? (float)priceSpin.Value : -1, designProfile: _selectedDesign.Select(v => v / 100f).ToArray(), onlineServices: _onlineServices);
            if (proj != null)
            {
                if (_canReuse && _reuseCheck != null && _reuseCheck.ButtonPressed)
                {
                    _debtMgr.ApplyCodeReuse(proj);
                }
                _onlineServices = false;
                _currentProj = proj;
                RenderStep2_AssignTeam();
            }
            else { submitting = false; UpdateCost(); }
        };
        createBtn.AddThemeColorOverride("font_disabled_color", Theme.TextSecondary);
        btnRow.AddChild(createBtn);
        _panel.AddChild(btnRow);
    }

    // ===== Step 2: 分配团队 =====
    /// <summary>从项目面板直接跳转到团队分配</summary>
    public void ShowAssignTeam(GameProject targetProj)
    {
        Show();
        ClearContent();
        _content.AddChild(MakeLabel(Loc.TrF("devpop.pending_fmt", targetProj.Name, targetProj.Genre.Name(), targetProj.Theme.Name(), targetProj.Platform.Name()), 16, Theme.TextPrimary));
        _content.AddChild(MakeLabel(Loc.Tr("dev.assign_team"), 14, new Color(0.3f, 0.5f, 0.7f)));
        _content.AddChild(MakeLabel("", 6, Colors.White));

        var idleTeams = _teamMgr.Teams.FindAll(t => t.Task == TeamTask.None);
        if (idleTeams.Count == 0)
        {
            _content.AddChild(MakeLabel(Loc.Tr("dev.no_idle_team"), 14, new Color(0.9f, 0.3f, 0.3f)));
        }
        else
        {
            foreach (var team in idleTeams)
            {
                var row = new HBoxContainer();
                row.AddChild(MakeLabel(Loc.TrF("dev.team_row", team.Name, team.Members.Count), 14, Theme.TextPrimary));
                foreach (var emp in team.Members)
                {
                    string skills = "";
                    foreach (var sk in emp.Skills) skills += $"{sk.Key.Name()}Lv{sk.Value.Level} ";
                    row.AddChild(MakeLabel($"{emp.Name}({skills.Trim()}) ", 11, new Color(0.5f, 0.6f, 0.7f)));
                }
                var assignBtn = MakeBtn(Loc.Tr("dev.assign_dev"), 100, 30);
                var capturedTeam = team;
                assignBtn.Pressed += () =>
                {
                    if (_devMgr.StartDevelopment(targetProj, capturedTeam))
                    {
                        ShowProjectStatus(targetProj);
                    }
                };
                row.AddChild(assignBtn);
                _content.AddChild(row);
            }
        }

        var backBtn = MakeBtn(Loc.Tr("dev.back"), 100, 36);
        backBtn.Pressed += () => { _gm.CloseAll(); _gm.RefreshHUD(); };
        _content.AddChild(backBtn);
    }

    public void RenderStep2_AssignTeam()
    {
        ClearContent();
        _content.AddChild(MakeLabel(Loc.Tr("dev.assign_team"), 18, Theme.TextPrimary));

        var pending = _devMgr.Projects.FindAll(p => p.Phase == DevPhase.Planning && (_currentProj == null || p == _currentProj));
        foreach (var proj in pending)
        {
            _content.AddChild(MakeLabel(Loc.TrF("devpop.pending_fmt", proj.Name, proj.Genre.Name(), proj.Theme.Name(), proj.Platform.Name()), 14, new Color(0.15f, 0.45f, 0.15f)));
        }

        _content.AddChild(MakeLabel("", 8, Colors.White));

        var idleTeams = _teamMgr.Teams.FindAll(t => t.Task == TeamTask.None);
        if (idleTeams.Count == 0)
        {
            _content.AddChild(MakeLabel(Loc.Tr("dev.no_idle_team"), 14, new Color(0.9f, 0.3f, 0.3f)));
        }
        else
        {
            foreach (var team in idleTeams)
            {
                var row = new HBoxContainer();
                row.AddChild(MakeLabel(Loc.TrF("dev.team_row", team.Name, team.Members.Count), 14, Theme.TextPrimary));
                foreach (var emp in team.Members)
                {
                    string skills = "";
                    foreach (var sk in emp.Skills) skills += $"{sk.Key.Name()}Lv{sk.Value.Level} ";
                    row.AddChild(MakeLabel($"{emp.Name}({skills.Trim()}) ", 11, new Color(0.5f, 0.6f, 0.7f)));
                }
                var assignBtn = MakeBtn(Loc.Tr("dev.assign_dev"), 100, 30);
                assignBtn.Pressed += () =>
                {
                    var proj = pending.Count > 0 ? pending[0] : null;
                    if (proj != null && _devMgr.StartDevelopment(proj, team))
                    {
                        RenderStep3_Status();
                    }
                };
                row.AddChild(assignBtn);
                _content.AddChild(row);
            }
        }

        var backBtn = MakeBtn(Loc.Tr("dev.back"), 100, 36);
        backBtn.Pressed += () => { _gm.CloseAll(); _gm.RefreshHUD(); };
        _content.AddChild(backBtn);
    }

    // ===== Step 3: 项目状态 =====
    private void RenderStep3_Status()
    {
        WatchProjectStatus();
        ClearContent();
        _content.AddChild(MakeLabel(Loc.Tr("dev.project_status"), 18, Theme.TextPrimary));

        var activeProjects = _currentProj != null ? new List<GameProject> { _currentProj } : _devMgr.Projects.FindAll(p => !p.IsReleased);
        if (_readOnly)
        {
            foreach (var proj in activeProjects) RenderReadOnlySpec(proj);
        }
        else
        {
            foreach (var proj in activeProjects) RenderActiveProjectPanel(proj);
        }

        if (_devMgr.Projects.FindAll(p => !p.IsReleased).Count == 0)
            _content.AddChild(MakeLabel(Loc.Tr("dev.no_active"), 14, Theme.TextSecondary));

        var closeBtn = MakeBtn(Loc.Tr("dev.close"), 100, 36);
        closeBtn.Pressed += () => _gm.CloseAll();
        _content.AddChild(closeBtn);
    }

    /// ── 只读参数一览（进度查看入口）──
    private void RenderReadOnlySpec(GameProject proj)
    {
        var c = new Color(0.08f, 0.12f, 0.20f); // 标题色
        var v = new Color(0.16f, 0.19f, 0.24f); // 值色
        var d = new Color(0.28f, 0.31f, 0.36f); // 次级色
        var btnColor = new Color(0.55f, 0.55f, 0.55f);
        int fs = 12;

        // 页眉
        string phase = proj.Phase switch
        {
            DevPhase.Developing => Loc.TrF("dev.dev_progress", proj.DevProgress * 100),
            DevPhase.Polishing => Loc.TrF("dev.polish_progress", proj.BugCount),
            _ => proj.Phase.Name()
        };
        _content.AddChild(MakeLabel($"▎{proj.Name}  [{proj.Genre.Name()}×{proj.Theme.Name()}]", 15, c));
        _content.AddChild(MakeLabel(phase, 12, new Color(0.15f, 0.45f, 0.15f)));
        _content.AddChild(MakeLabel("", S(4), Colors.Transparent));

        RenderPlaytestAndRelease(proj);

        // ══ 1. 基本配置 ══
        _content.AddChild(MakeLabel("══ " + Loc.Tr("dev.ro_basic") + " ══", 13, c));
        _content.AddChild(MakeLabel(Loc.TrF("dev.ro_engine", string.IsNullOrEmpty(proj.EngineName) ? Loc.Tr("dev.ro_none") : proj.EngineName), fs, v));
        _content.AddChild(MakeLabel(Loc.TrF("dev.ro_platform", proj.Platform.Name()), fs, v));
        _content.AddChild(MakeLabel(Loc.Tr(proj.OnlineServices ? "dev.online_on" : "dev.online_off"), fs, v));
        _content.AddChild(MakeLabel(Loc.TrF("dev.ro_scale", proj.Scale * 100), fs, v));
        _content.AddChild(MakeLabel(Loc.TrF("dev.ro_progress", proj.DevProgress * 100), fs, v));
        float bSum = proj.BudgetGraphics + proj.BudgetAudio + proj.BudgetGameplay;
        if (bSum < 0.01f) bSum = 1f;
        _content.AddChild(MakeLabel(Loc.TrF("dev.ro_res_alloc", proj.BudgetGraphics / bSum * 100, proj.BudgetAudio / bSum * 100, proj.BudgetGameplay / bSum * 100), fs, v));

        // ══ 2. 商业化配置 ══
        _content.AddChild(MakeLabel("══ " + Loc.Tr("dev.ro_monet") + " ══", 13, c));
        string priceStr = proj.PriceModel switch
        {
            PriceModel.Free => Loc.Tr("dev.ro_price_free"),
            PriceModel.BuyToPlay => Loc.TrF("dev.ro_price_buy", proj.SuggestedPrice),
            _ => proj.SuggestedPrice.ToString()
        };
        _content.AddChild(MakeLabel(Loc.TrF("dev.ro_price_model", priceStr), fs, v));
        _content.AddChild(MakeLabel(Loc.TrF("dev.ro_ad_intensity", proj.AdIntensity * 100), fs, v));
        _content.AddChild(MakeLabel(Loc.TrF("dev.ro_mkt_strat", proj.Marketing.Name(), proj.MarketingBudget), fs, v));
        _content.AddChild(MakeLabel(Loc.TrF("dev.ro_plat_params", proj.PlatformMemoryLimit, proj.PlatformFpsTarget), fs, d));

        // ══ 3. 六大模块进度 ══
        _content.AddChild(MakeLabel("══ " + Loc.Tr("dev.quad_content") + " ══", 13, c));
        AddModuleBar(Loc.Tr("dev.core_gameplay"), proj.ModuleProgressCore, SkillType.Program);
        AddModuleBar(Loc.Tr("dev.visual"), proj.ModuleProgressVisual, SkillType.Art);
        AddModuleBar(Loc.Tr("dev.audio_design"), proj.ModuleProgressAudio, SkillType.Audio);
        AddModuleBar(Loc.Tr("dev.story_text"), proj.ModuleProgressStory, SkillType.Program);
        AddModuleBar(Loc.Tr("dev.program_stable"), proj.ModuleProgressStability, SkillType.Program);
        AddModuleBar(Loc.Tr("dev.online_service"), proj.ModuleProgressOnline, SkillType.Network);
        float estRaw = proj.GraphicsScore * 0.2f + proj.GameplayScore * 0.3f + proj.AudioScore * 0.1f + proj.StoryScore * 0.15f + proj.NetworkScore * 0.1f + proj.StabilityScore * 0.15f;
        float est = estRaw * (0.9f + proj.Scale * 0.2f) - proj.BugCount * 0.3f;
        string estGrade = est >= 85 ? "A" : est >= 70 ? "B" : est >= 50 ? "C" : "D";
        _content.AddChild(MakeLabel(Loc.TrF("dev.est_score", Mathf.Clamp(est, 0, 100), estGrade), fs, new Color(0.35f, 0.50f, 0.65f)));

        // ══ 4. 技术指标 ══
        _content.AddChild(MakeLabel("══ " + Loc.Tr("dev.quad_tech") + " ══", 13, c));
        float memPct = proj.PlatformMemoryLimit > 0 ? Mathf.Clamp(proj.MemoryUsage / proj.PlatformMemoryLimit, 0, 1.5f) : 0;
        Color mc = memPct > 1f ? new Color(0.9f, 0.1f, 0.1f) : memPct > 0.8f ? new Color(0.9f, 0.6f, 0.1f) : new Color(0.2f, 0.65f, 0.3f);
        _content.AddChild(MakeLabel(Loc.TrF("dev.mem_gauge", proj.MemoryUsage, proj.PlatformMemoryLimit), fs, mc));
        Color fc = proj.FpsBelowTarget ? new Color(0.9f, 0.1f, 0.1f) : proj.FpsEstimate < 45 ? new Color(0.9f, 0.6f, 0.1f) : new Color(0.2f, 0.65f, 0.3f);
        _content.AddChild(MakeLabel(Loc.TrF("dev.fps_label", proj.FpsEstimate, proj.PlatformFpsTarget), fs, fc));
        float cp = proj.CrashRate * 100;
        Color cc = cp > 30 ? new Color(0.9f, 0.1f, 0.1f) : cp > 15 ? new Color(0.9f, 0.6f, 0.1f) : new Color(0.2f, 0.65f, 0.3f);
        _content.AddChild(MakeLabel(Loc.TrF("dev.crash_label", cp), fs, cc));
        string psStr = proj.PlatformStressLevel == "danger" ? Loc.Tr("dev.plat_fail") : proj.PlatformStressLevel == "warn" ? Loc.Tr("dev.plat_warn") : Loc.Tr("dev.plat_ok");
        Color pc = proj.PlatformStressLevel == "danger" ? new Color(0.9f, 0.2f, 0.2f) : proj.PlatformStressLevel == "warn" ? new Color(0.9f, 0.6f, 0.1f) : new Color(0.2f, 0.65f, 0.3f);
        _content.AddChild(MakeLabel(Loc.TrF("dev.plat_status", proj.Platform.Name(), psStr), fs, pc));

        // ══ 5. 技术债务 ══
        _content.AddChild(MakeLabel("══ " + Loc.Tr("dev.quad_risk") + " ══", 13, c));
        Color dt = proj.TechDebt > 50 ? new Color(0.75f, 0.15f, 0.05f) : proj.TechDebt > 30 ? new Color(0.7f, 0.45f, 0.05f) : v;
        _content.AddChild(MakeLabel(Loc.TrF("dev.debt_val", proj.TechDebt), fs, dt));
        if (proj.TechDebt > 30)
            _content.AddChild(MakeLabel(Loc.TrF("dev.debt_interest", proj.NextMonthBugFromDebt, proj.NextMonthSlowFromDebt * 100), fs, new Color(0.8f, 0.3f, 0.1f)));
        if (proj.TechDebt > 60)
            _content.AddChild(MakeLabel(Loc.Tr("dev.spaghetti"), fs, new Color(0.9f, 0.15f, 0.1f)));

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
            _content.AddChild(crunchBtn);
            if (crunch)
                _content.AddChild(MakeLabel(Loc.TrF("debt.crunch_active", _debtMgr.ActiveCrunchMonths), 11, new Color(0.9f, 0.2f, 0.1f)));
        }

        // ══ 6. 灵感 & 碎片 ══
        _content.AddChild(MakeLabel("══ " + Loc.Tr("dev.quad_res") + " ══", 13, c));
        _content.AddChild(MakeLabel(Loc.TrF("dev.inspire_cost", _res.Inspiration), fs, new Color(0.3f, 0.35f, 0.4f)));
        var storyEvt = _gm.GetNode<StoryEvents>("StoryEvents");
        if (storyEvt != null && storyEvt.Fragments.Count > 0)
            _content.AddChild(MakeLabel(Loc.TrF("dev.frag_count", storyEvt.Fragments.Count, storyEvt.Fragments[0].Bonus), fs, new Color(0.7f, 0.3f, 0.6f)));

        // ══ 7. 打磨 / QA / 发售 ══
        if (proj.Phase == DevPhase.Polishing || proj.Phase == DevPhase.Testing || proj.Phase == DevPhase.ReadyToRelease)
        {
            _content.AddChild(MakeLabel("══ " + Loc.Tr("dev.ro_polish") + " ══", 13, c));
            string polName = proj.PolishStrat switch
            {
                PolishStrategy.Standard => Loc.Tr("dev.polish_standard"),
                PolishStrategy.Deep => Loc.Tr("dev.polish_deep"),
                _ => Loc.Tr("dev.polish_extreme")
            };
            _content.AddChild(MakeLabel(Loc.TrF("dev.polish_progress_fmt", proj.PolishMonths, polName), fs, v));

        }

        // ══ 8. 续作 / IP ══
        if (proj.PredecessorScore > 0)
        {
            _content.AddChild(MakeLabel("══ IP " + Loc.Tr("dev.ro_sequel_hdr") + " ══", 13, new Color(0.8f, 0.35f, 0.1f)));
            _content.AddChild(MakeLabel(Loc.TrF("dev.ro_sequel", proj.PredecessorScore, proj.PredecessorSales), fs, new Color(0.8f, 0.35f, 0.1f)));
            string seqName = proj.SequelStrat switch
            {
                SequelStrategy.Cautious => Loc.Tr("devmenu.seq_stable"),
                SequelStrategy.Revolutionary => Loc.Tr("devmenu.seq_innovate"),
                SequelStrategy.Derivative => Loc.Tr("devmenu.seq_spinoff"),
                _ => ""
            };
            _content.AddChild(MakeLabel(Loc.TrF("dev.ro_sequel_strat", seqName), fs, new Color(0.8f, 0.35f, 0.1f)));
        }

        // ══ 9. 开发日志 ══
        if (proj.DevLog.Count > 0)
        {
            _content.AddChild(MakeLabel("══ " + Loc.Tr("dev.log_title") + " ══", 11, btnColor));
            foreach (var line in proj.DevLog.TakeLast(5))
                if (!string.IsNullOrWhiteSpace(line))
                    _content.AddChild(MakeLabel(line, 9, new Color(0.25f, 0.22f, 0.45f)));
        }
        _content.AddChild(MakeLabel("", S(8), Colors.Transparent));
    }

    /// ── 可操作项目面板（四象限仪表盘）──
    private void RenderActiveProjectPanel(GameProject proj)
    {
        string phase = proj.Phase switch
        {
            DevPhase.Developing => Loc.TrF("dev.dev_progress", proj.DevProgress * 100),
            DevPhase.Polishing => Loc.TrF("dev.polish_progress", proj.BugCount),
            _ => proj.Phase.Name()
        };
        string monet = proj.PriceModel == PriceModel.Free ? Loc.TrF("dev.free_ad", proj.AdIntensity * 100) : Loc.TrF("dev.buy_price", proj.SuggestedPrice);
        _content.AddChild(MakeLabel($"{proj.Name} {proj.Genre.Name()} × {proj.Theme.Name()} {Loc.Tr("dev.scale")}{proj.Scale * 100:F0}% {monet}", 13, Theme.TextPrimary));
        _content.AddChild(MakeLabel(phase, 12, new Color(0.15f, 0.45f, 0.15f)));

        RenderPlaytestAndRelease(proj);

        if (proj.Phase == DevPhase.Developing)
        {
                float quadW = (_panel.Size.X - S(50)) / 2;
                float quadH = S(170);

                var topRow = new HBoxContainer();
                topRow.AddThemeConstantOverride("separation", (int)S(8));

                // ── 左上：内容象限 ──
                var qContent = new Panel { CustomMinimumSize = new(quadW, quadH) };
                qContent.AddThemeStyleboxOverride("panel", Theme.Panel(Theme.InfoBg, new Color(0.3f, 0.5f, 0.8f, 0.3f), 4, 1));
                var vQ1 = new VBoxContainer { Position = new(S(6), S(4)) };
                vQ1.AddChild(MakeLabel("\U0001F9E9 " + Loc.Tr("dev.quad_content"), 11, Theme.AccentDark));
                AddModuleBar(Loc.Tr("dev.core_gameplay"), proj.ModuleProgressCore, SkillType.Program);
                AddModuleBar(Loc.Tr("dev.visual"), proj.ModuleProgressVisual, SkillType.Art);
                AddModuleBar(Loc.Tr("dev.audio_design"), proj.ModuleProgressAudio, SkillType.Audio);
                AddModuleBar(Loc.Tr("dev.story_text"), proj.ModuleProgressStory, SkillType.Program);
                AddModuleBar(Loc.Tr("dev.program_stable"), proj.ModuleProgressStability, SkillType.Program);
                AddModuleBar(Loc.Tr("dev.online_service"), proj.ModuleProgressOnline, SkillType.Network);
                float estRaw = proj.GraphicsScore * 0.2f + proj.GameplayScore * 0.3f + proj.AudioScore * 0.1f + proj.StoryScore * 0.15f + proj.NetworkScore * 0.1f + proj.StabilityScore * 0.15f;
                float est = estRaw * (0.9f + proj.Scale * 0.2f) - proj.BugCount * 0.3f;
                string estGrade = est >= 85 ? "A" : est >= 70 ? "B" : est >= 50 ? "C" : "D";
                vQ1.AddChild(MakeLabel(Loc.TrF("dev.est_score", Mathf.Clamp(est, 0, 100), estGrade), 10, new Color(0.4f, 0.55f, 0.7f)));
                qContent.AddChild(vQ1);
                topRow.AddChild(qContent);

                // ── 右上：技术象限 ──
                var qTech = new Panel { CustomMinimumSize = new(quadW, quadH) };
                qTech.AddThemeStyleboxOverride("panel", Theme.Panel(new Color(0.98f, 0.94f, 0.92f, 0.9f), new Color(0.8f, 0.3f, 0.2f, 0.35f), 4, 1));
                var vQ2 = new VBoxContainer { Position = new(S(6), S(4)) };
                bool memDanger = proj.MemoryOverLimit, fpsDanger = proj.FpsBelowTarget;
                Color techTitleColor = (memDanger || fpsDanger) ? new Color(0.85f, 0.15f, 0.1f) : new Color(0.55f, 0.25f, 0.15f);
                vQ2.AddChild(MakeLabel("\u2699\uFE0F " + Loc.Tr("dev.quad_tech"), 11, techTitleColor));
                float memPct = proj.PlatformMemoryLimit > 0 ? Mathf.Clamp(proj.MemoryUsage / proj.PlatformMemoryLimit, 0, 1.5f) : 0;
                Color memColor = memPct > 1f ? new Color(0.9f, 0.1f, 0.1f) : memPct > 0.8f ? new Color(0.9f, 0.6f, 0.1f) : new Color(0.2f, 0.7f, 0.3f);
                vQ2.AddChild(MakeLabel(Loc.TrF("dev.mem_gauge", proj.MemoryUsage, proj.PlatformMemoryLimit), 11, memColor));
                float mbw = quadW - S(90), mbh = S(12);
                var memWrap = new Control { CustomMinimumSize = new(0, mbh + S(2)), MouseFilter = Control.MouseFilterEnum.Ignore };
                memWrap.AddChild(new ColorRect { Position = new(0, 0), Size = new(mbw, mbh), Color = new Color(0.25f, 0.25f, 0.28f, 0.4f) });
                memWrap.AddChild(new ColorRect { Position = new(0, 0), Size = new(mbw * Mathf.Min(memPct, 1.5f) / 1.5f, mbh), Color = memColor });
                if (memDanger)
                {
                    var warnLb = new Label { Text = "\u26A0", Position = new(mbw + S(4), -S(2)), Size = new(S(18), mbh + S(4)) };
                    warnLb.AddThemeFontSizeOverride("font_size", 12);
                    warnLb.AddThemeColorOverride("font_color", new Color(0.9f, 0.2f, 0.2f));
                    memWrap.AddChild(warnLb);
                }
                vQ2.AddChild(memWrap);
                Color fpsColor = fpsDanger ? new Color(0.9f, 0.1f, 0.1f) : proj.FpsEstimate < 45 ? new Color(0.9f, 0.6f, 0.1f) : new Color(0.2f, 0.65f, 0.3f);
                vQ2.AddChild(MakeLabel(Loc.TrF("dev.fps_label", proj.FpsEstimate, proj.PlatformFpsTarget), 11, fpsColor));
                float crashPct = proj.CrashRate * 100;
                Color crashColor = crashPct > 30 ? new Color(0.9f, 0.1f, 0.1f) : crashPct > 15 ? new Color(0.9f, 0.6f, 0.1f) : new Color(0.2f, 0.65f, 0.3f);
                vQ2.AddChild(MakeLabel(Loc.TrF("dev.crash_label", crashPct), 11, crashColor));
                string platStatus = proj.PlatformStressLevel == "danger" ? Loc.Tr("dev.plat_fail") : proj.PlatformStressLevel == "warn" ? Loc.Tr("dev.plat_warn") : Loc.Tr("dev.plat_ok");
                Color platColor = proj.PlatformStressLevel == "danger" ? new Color(0.9f, 0.2f, 0.2f) : proj.PlatformStressLevel == "warn" ? new Color(0.9f, 0.6f, 0.1f) : new Color(0.2f, 0.65f, 0.3f);
                vQ2.AddChild(MakeLabel(Loc.TrF("dev.plat_status", proj.Platform.Name(), platStatus), 11, platColor));
                qTech.AddChild(vQ2); topRow.AddChild(qTech);
                _content.AddChild(topRow);

                // ── 左下：资源象限 ──
                var botRow = new HBoxContainer();
                botRow.AddThemeConstantOverride("separation", (int)S(8));
                var qRes = new Panel { CustomMinimumSize = new(quadW, quadH) };
                qRes.AddThemeStyleboxOverride("panel", Theme.Panel(Theme.SuccessBg, new Color(0.3f, 0.7f, 0.3f, 0.3f), 4, 1));
                var vQ3 = new VBoxContainer { Position = new(S(6), S(4)) };
                vQ3.AddChild(MakeLabel("\U0001F4A1 " + Loc.Tr("dev.quad_res"), 11, new Color(0.15f, 0.5f, 0.15f)));
                if (!_readOnly)
                {
                    string[] modNames = Loc.ParseModNames();
                    var inspRow = new HBoxContainer();
                    for (int i = 0; i < 6; i++)
                    {
                        int idx = i; string sn = modNames[i]; string sl = sn.Length > 2 ? sn[..2] : sn;
                        var btn = MakeBtn(sl, 48, 20, 9);
                        btn.TooltipText = Loc.TrF("dev.inspire_btn", sn);
                        btn.Pressed += () => { InjectInspiration(proj, idx); RenderStep3_Status(); };
                        inspRow.AddChild(btn);
                    }
                    vQ3.AddChild(inspRow);
                    vQ3.AddChild(MakeLabel(Loc.TrF("dev.inspire_cost", _res.Inspiration), 10, new Color(0.3f, 0.35f, 0.4f)));
                }
                else
                {
                    vQ3.AddChild(MakeLabel(Loc.TrF("dev.inspire_cost", _res.Inspiration), 10, new Color(0.3f, 0.35f, 0.4f)));
                }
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
                var qRisk = new Panel { CustomMinimumSize = new(quadW, quadH) };
                Color riskBg = proj.TechDebt > 50 ? new Color(0.98f, 0.90f, 0.82f, 0.95f) : new Color(0.95f, 0.95f, 0.90f, 0.9f);
                qRisk.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = riskBg, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, BorderColor = new Color(0.8f, 0.6f, 0.1f, 0.35f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
                var vQ4 = new VBoxContainer { Position = new(S(6), S(4)) };
                Color riskTitle = proj.TechDebt > 50 ? new Color(0.75f, 0.15f, 0.05f) : new Color(0.45f, 0.35f, 0.15f);
                vQ4.AddChild(MakeLabel("\u26A0 " + Loc.Tr("dev.quad_risk"), 11, riskTitle));
                vQ4.AddChild(MakeLabel(Loc.TrF("dev.debt_val", proj.TechDebt), 11, riskTitle));
                if (proj.TechDebt > 30)
                    vQ4.AddChild(MakeLabel(Loc.TrF("dev.debt_interest", proj.NextMonthBugFromDebt, proj.NextMonthSlowFromDebt * 100), 10, new Color(0.8f, 0.3f, 0.1f)));
                if (!_readOnly && proj.TechDebt >= 20)
                {
                    float refCost = 1f + proj.TechDebt * 0.015f;
                    string refLabel = proj.TechDebt > 50 ? Loc.TrF("dev.refactor_urgent", proj.TechDebt * 0.5f, refCost) : Loc.TrF("dev.refactor_btn", proj.TechDebt * 0.5f, refCost);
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
                    _content.AddChild(MakeLabel(Loc.Tr("dev.log_title"), 10, Theme.TextSecondary));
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
                    var polRow = new HBoxContainer();
                    foreach (PolishStrategy ps in Enum.GetValues<PolishStrategy>())
                    {
                        var polBtn = MakeBtn(
                            ps == PolishStrategy.Standard ? Loc.Tr("dev.polish_standard") :
                            ps == PolishStrategy.Deep ? Loc.Tr("dev.polish_deep") : Loc.Tr("dev.polish_extreme"),
                            ps == PolishStrategy.Standard ? 90 : ps == PolishStrategy.Deep ? 130 : 120,
                            24, 10);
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
        void Note(string text)
        {
            var label = MakeLabel(text, 13, Theme.TextPrimary);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.CustomMinimumSize = new(Mathf.Max(100, _scroll.Size.X - S(36)), 0);
            _content.AddChild(label);
        }

        if (GameDevManager.NeedsPlaytestReview(proj))
        {
            var offer = GameDevManager.PreviewPlaytest(proj);
            string focus = PlaytestText.FocusName(offer.Focus);
            bool developing = proj.Phase == DevPhase.Developing;
            _content.AddChild(MakeLabel(PlaytestText.Get("title"), 16, Theme.AccentDark));
            Note(PlaytestText.Get("issue." + offer.Focus));
            Note(PlaytestText.Get("evidence", focus, offer.Before, proj.BugCount));

            void Option(PlaytestChoice choice, string details, bool affordable = true)
            {
                var row = new HBoxContainer();
                var button = MakeBtn(PlaytestText.Get(choice.ToString()), 168, 32, 13);
                button.Disabled = !affordable;
                if (!affordable) details += " " + Loc.Tr("ui.insufficient_funds");
                button.Pressed += () =>
                {
                    if (!_devMgr.TryApplyPlaytest(proj, choice) && GameDevManager.NeedsPlaytestReview(proj))
                        _gm.ShowToast(PlaytestText.Get("title"), Loc.Tr("ui.insufficient_funds"), Theme.Danger);
                    RenderStep3_Status();
                };
                row.AddChild(button);
                var terms = MakeLabel(details, 12, Theme.TextSecondary);
                terms.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                terms.CustomMinimumSize = new(Mathf.Max(100, _scroll.Size.X - S(218)), 0);
                row.AddChild(terms);
                _content.AddChild(row);
            }
            string Progress(float after) => PlaytestText.Get("progress", proj.DevProgress * 100, after * 100);
            Option(PlaytestChoice.Rework, PlaytestText.Get("rework", offer.Fee, focus, offer.Before, offer.After,
                offer.ReworkBugs, GameDevManager.PlaytestDemand(PlaytestChoice.Rework)) + " " +
                (developing ? Progress(offer.ReworkProgress) : PlaytestText.Get("hold")), _res.Money >= offer.Fee);
            Option(PlaytestChoice.Trim, PlaytestText.Get("trim", offer.TrimBugs, GameDevManager.PlaytestDemand(PlaytestChoice.Trim)) +
                (developing ? " " + Progress(offer.TrimProgress) : ""));
            Option(PlaytestChoice.Keep, PlaytestText.Get("keep"));
        }
        else if (proj.Playtest is { } decision) Note(PlaytestText.Result(decision));
        else if (proj.Phase == DevPhase.Developing && proj.PostRelease == PostReleaseType.None) Note(PlaytestText.Get("locked"));

        if (GameDevManager.IsReleaseCandidate(proj))
        {
            string report = _devMgr.GetQAReport(proj);
            if (!string.IsNullOrEmpty(report)) Note(report);
            else
            {
                var qa = MakeBtn(PlaytestText.Get("qa.run"), 168, 32);
                qa.Pressed += () => { _devMgr.RunQATest(proj); RenderStep3_Status(); };
                _content.AddChild(qa);
            }
        }
        if (!GameDevManager.IsReleaseCandidate(proj) || GameDevManager.NeedsPlaytestReview(proj)) return;
        if (_devMgr.CanDelayRelease(proj))
        {
            var delay = MakeBtn(Loc.Tr("proj.btn_delay"), 168, 32);
            delay.TooltipText = Loc.Tr("proj.delay_trust_warn");
            delay.Pressed += () => { if (_devMgr.DelayRelease(proj, 1, 0)) RenderStep3_Status(); };
            _content.AddChild(delay);
        }
        var release = MakeBtn(Loc.Tr("proj.btn_release"), 168, 34);
        release.Disabled = !_devMgr.CanReleaseNow(proj);
        if (release.Disabled) Note(PlaytestText.Get("hold"));
        release.Pressed += () =>
        {
            if (!_devMgr.CanReleaseNow(proj)) return;
            _devMgr.ReleaseGameDirect(proj);
            if (proj.IsReleased) ShowReleaseResult(proj);
        };
        _content.AddChild(release);
    }

    private void AddModuleBar(string label, float progress, SkillType skill)
    {
        float pct = Mathf.Clamp(progress * 100, 0, 100);
        var barColor = pct switch
        {
            < 25 => new Color(0.9f, 0.3f, 0.2f),
            < 50 => new Color(0.95f, 0.6f, 0.2f),
            < 75 => new Color(0.85f, 0.8f, 0.15f),
            _ => new Color(0.2f, 0.75f, 0.3f)
        };

        float lw = S(70), bw = S(140), bh = S(12), rowH = S(18);

        // 裸 Control 承载所有子元素：VBoxContainer 只给 Control 分空间，不动内部
        var ctrl = new Control { CustomMinimumSize = new(0, rowH), MouseFilter = Control.MouseFilterEnum.Ignore };
        // 标签
        var lb = new Label { Text = label, Position = new(0, 0), Size = new(lw, rowH) };
        lb.AddThemeFontSizeOverride("font_size", 11);
        lb.AddThemeColorOverride("font_color", new Color(0.25f, 0.28f, 0.32f));
        ctrl.AddChild(lb);
        // 底条
        ctrl.AddChild(new ColorRect { Position = new(lw, S(2)), Size = new(bw, bh), Color = new Color(0.25f, 0.25f, 0.28f, 0.4f) });
        // 填充条
        ctrl.AddChild(new ColorRect { Position = new(lw, S(2)), Size = new(bw * pct / 100f, bh), Color = barColor });
        // 百分比
        var pctLb = new Label { Text = $"{pct:F0}%", Position = new(lw + bw + S(4), 0), Size = new(S(36), rowH) };
        pctLb.AddThemeFontSizeOverride("font_size", 9);
        pctLb.AddThemeColorOverride("font_color", new Color(0.30f, 0.33f, 0.37f));
        ctrl.AddChild(pctLb);
        _content.AddChild(ctrl);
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
            case 0: proj.ModuleProgressCore += boost; proj.GameplayScore += 2; break;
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
            _content.AddChild(MakeLabel(Loc.TrF("legend.story", proj.Name), 14, new Color(0.9f, 0.8f, 0.3f)));
            _content.AddChild(MakeLabel("", 6, new Color(1f, 0.85f, 0.1f)));
            _content.AddChild(MakeLabel(Loc.Tr("legend.media_frenzy"), 13, new Color(0.85f, 0.75f, 0.4f)));
            _content.AddChild(MakeLabel(Loc.Tr("legend.studio_buzz"), 13, new Color(0.8f, 0.7f, 0.5f)));
            _content.AddChild(MakeLabel("", 6, new Color(1f, 0.85f, 0.1f)));
            _content.AddChild(MakeLabel(Loc.TrF("legend.bonus", "+20"), 15, new Color(1f, 0.9f, 0.2f)));
            _content.AddChild(MakeLabel("", 10, new Color(1f, 0.85f, 0.1f)));
        }

        _content.AddChild(MakeLabel(Loc.TrF("dev.release_result", proj.Name), 20, new Color(0.3f, 0.9f, 1.0f)));
        _content.AddChild(MakeLabel(Loc.TrF("dev.sales_count", proj.Sales), 16, Theme.TextPrimary));
        _content.AddChild(MakeLabel(Loc.TrF("dev.revenue_count", proj.Revenue), 16, new Color(0.15f, 0.4f, 0.15f)));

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
        closeBtn.Pressed += () => _gm.CloseAll();
        _content.AddChild(closeBtn);
    }
}
