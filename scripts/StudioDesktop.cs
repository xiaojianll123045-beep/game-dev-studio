using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private StudioFiles _files;
    private bool _desktopLoaded;
    private Button _officeHint;
    private Control _desktopShell, _wallpaper, _officeCaption;
    private Panel _desktopBar;
    private DragPanel _officeFrame;
    private SubViewport _officeView;
    private Camera3D _officeMirror;
    private StudioFileGrid _iconGrid;
    private HBoxContainer _runningApps;
    private Label _desktopCash;
    private string _desktopSelection;
    private string[] _clipboardFiles = Array.Empty<string>();
    private bool _tasksDirty = true;
    private long _displayedCash = long.MinValue;
    private Button _inboxButton;
    private int _inboxCount = -1;
    private bool _clipboardCut;
    private readonly Dictionary<string, Texture2D> _fileTextures = new();
    private sealed record DeskApp(string Id, string Zh, string En, string Icon, string Group, Action Open, Func<bool> Available = null)
    {
        internal Func<string> LocalizedTitle { get; init; }
        internal string DisplayName => LocalizedTitle?.Invoke() ?? T(Zh, En);
    }
    private Dictionary<string, DeskApp> _deskApps;
    private static readonly string[] FileSymbols =
    {
        "folder",
        "text",
        "office",
        "dev",
        "project",
        "library",
        "bank",
        "people",
        "pc",
        "trash",
        "disk",
        "locked",
        "market",
        "tools",
        "game",
        "social"
    };
    private static bool Alive(Node n) => IsInstanceValid(n) && !n.IsQueuedForDeletion();
    private bool OfficeTakesInput => _files == null || _files.OfficeVisible && (!_files.CompactOffice || Alive(_officeFrame) && _officeFrame.GetGlobalRect().HasPoint(GetViewport().GetMousePosition()));

    private static string T(string zh, string en) => BusinessText(zh, en);
    private string FileName(string id)
    {
        var item = _files.Get(id);
        if (item?.EnglishName != null && item.Target?.StartsWith("app:extension/", StringComparison.Ordinal) == true &&
            _extensionApps.TryGetValue(item.Target[4..], out var app) && item.EnglishName == app.En && app.LocalizedTitle != null)
            return app.DisplayName;
        return _files.Name(id, Loc.CurrentLang == 0) ?? id;
    }
    private Texture2D FileIcon(string symbol)
    {
        if (_fileTextures.TryGetValue(symbol, out var image))
            return image;
        int i = Math.Max(0, Array.IndexOf(FileSymbols, symbol));
        return _fileTextures[symbol] = new AtlasTexture
        {
            Atlas = GD.Load<Texture2D>("res://assets/icons/studio-desktop.svg"),
            Region = new(i % 8 * 48, i / 8 * 48, 48, 48)
        };
    }

    private readonly Dictionary<string, DeskApp> _extensionApps = new();
    internal void RegisterExtensionApp(string id, string zh, string en, Callable callback, Func<string> localizedTitle = null)
    {
        string key = "extension/" + id;
        var app = new DeskApp(key, zh, en, "tools", "tools", () =>
        {
            if (ModBridge.ExtensionCallbackAlive(callback))
                callback.Call();
        }, () => ModBridge.ExtensionCallbackAlive(callback)) { LocalizedTitle = localizedTitle };
        _extensionApps[key] = app;
        if (_deskApps == null)
            return;
        _deskApps[key] = app;
        if (_files != null)
        {
            InstallAppLink(app);
            if (Alive(_iconGrid))
                RefreshFiles();
        }
    }

    private void InstallAppLink(DeskApp app)
    {
        if (!_files.KnownExtensions.Add(app.Id) || !_files.Writable("desk-tools"))
            return;
        var item = _files.Create("desk-tools", "link", _files.AvailableName("desk-tools", app.Zh), "app:" + app.Id);
        if (item != null)
            item.EnglishName = app.En;
    }

    private void RegisterDesktopApps()
    {
        var apps = new DeskApp[]
        {
            new("office", "工作室现场", "Studio office", "office", "desktop", () => PresentOffice(true)),
            new("dev", "产品开发", "Product development", "dev", "desktop", () => OnTabClick(0)),
            new("work", "项目操作", "Active projects", "project", "desktop", () => OnTabClick(1)),
            new("bank", "银行", "Bank", "bank", "desktop", OpenStudioCredit, () => ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem)),
            new("teams", "团队管理", "Teams", "people", "desktop", () => OnTabClick(3)),
            new("staff", "员工管理", "Employees", "people", "desktop", () => OnTabClick(4)),
            new("tasks", "工作室待办", "Studio tasks", "project", "desktop", ShowStudioTasks),
            new("business", "经营中心", "Business center", "market", "market", ShowBusinessHub),
            new("market", "证券交易所", "Stock exchange", "market", "market", ShowExchangeDesk),
            new("contracts", "外包合同", "Contracts", "text", "market", ShowContractsPanel),
            new("finance", "财务报表", "Financial reports", "bank", "market", ShowFinancePanel),
            new("server", "服务器", "Servers", "disk", "market", ShowServerPanel),
            new("company", "公司管理", "Company", "office", "market", ShowCompanyPanel),
            new("social", "社交平台", "Social feed", "social", "market", () => ShowStudioSocial()),
            new("attack", "商战", "Business rivalry", "market", "market", () => ShowAttackPanel()),
            new("software", "软件工作台", "Software studio", "pc", "market", ShowSoftwareDesk),
            new("voice", "声库制作", "Voice banks", "tools", "market", ShowVoiceDesk),
            new("lottery", "彩票销售站", "Lottery counter", "market", "market", ShowLotteryDesk),
            new("packs", "经营礼包", "Studio packs", "tools", "market", ShowBusinessPacks),
            new("earnings", "赚钱方式", "Ways to earn", "market", "tools", OpenTutorialEarningsMap),
            new("research", "AI 研发", "AI research", "dev", "tools", ShowAiResearchDesk),
            new("talent", "天赋树", "Talent tree", "people", "tools", ShowTalentTree),
            new("room", "办公室地块", "Office plots", "office", "tools", ShowRoomPanel),
            new("build", "建造模式", "Build mode", "tools", "tools", () =>
            {
                PresentOffice(true);
                OpenOfficeBuilder();
            }),
            new("cards", "卡牌", "Cards", "tools", "tools", CardUI.ToggleDrawer),
            new("awards", "成就", "Achievements", "library", "tools", () => _uiSysEx.ShowAchievementGallery()),
            new("guide", "百科", "Encyclopedia", "library", "tools", () => _uiSysEx.ShowEncyclopedia()),
            new("arcade", "小游戏", "Arcade", "game", "tools", () => OnTabClick(10)),
            new("records", "唱片店", "Record shop", "disk", "tools", ShowRecordShop),
            new("endings", "结局", "Endings", "library", "tools", ShowEndingAlbum),
            new("more", "更多与扩展", "More & extensions", "tools", "tools", ShowMorePanel),
            new("group", "集团管理", "Group management", "bank", "tools", () => CallCorporateDlc("open_desk"), () => IsCorporateSession),
            new("foundry", "造机时代", "Console Foundry", "dev", "tools", OpenFoundryFromMore, () => FoundryAvailable || DlcManager.IsDlcEnabled(FoundrySlot)),
            new("franchise", "常青系列", "Franchise Legacy", "game", "tools", () => OpenFranchiseDesk(), () => FranchiseAvailable),
            new("network", "联机玩家", "Office players", "people", "tools", ShowOfficePlayers, () => GlobalSettings.MultiplayerCareerSaves)
        };
        _deskApps = apps.ToDictionary(a => a.Id);
    }

    private void BuildStudioDesktop()
    {
        foreach (var old in new Control[]
        {
            _desktopShell,
            _desktopBar
        })
            if (Alive(old))
            {
                old.Hide();
                old.QueueFree();
            }

        _explorer = null;
        _clipboardFiles = Array.Empty<string>();
        _desktopSelection = _fileSelection = null;
        _desktopPicked.Clear();
        _explorerPicked.Clear();
        _tasksDirty = true;
        _displayedCash = long.MinValue;
        _inboxCount = -1;
        RegisterDesktopApps();
        if (_files == null)
        {
            _files = new StudioFiles
            {
                OfficeOpen = _desktopLoaded,
                OfficeVisible = _desktopLoaded
            };
            void Seed(string parent, string kind, string zh, string en, string target, string id = null)
            {
                var item = _files.Create(parent, kind, zh, target);
                if (id != null)
                    item.Id = id;
                item.EnglishName = en;
            }

            Seed("desktop", "link", "工作室现场", "Studio office", "app:office");
            Seed("desktop", "link", "已有项目", "Released projects", "projects");
            foreach (var a in _deskApps.Values.Where(a => a.Group == "desktop" && a.Id != "office"))
                Seed("desktop", "link", a.Zh, a.En, "app:" + a.Id);
            Seed("desktop", "folder", "经营与市场", "Business & markets", null, "desk-market");
            Seed("desktop", "folder", "工作室工具", "Studio tools", null, "desk-tools");
            foreach (var a in _deskApps.Values.Where(a => a.Group != "desktop"))
                Seed("desk-" + a.Group, "link", a.Zh, a.En, "app:" + a.Id);
            Seed("desktop", "link", "此电脑", "This PC", "pc");
            Seed("desktop", "link", "我的文档", "Documents", "documents");
            Seed("desktop", "link", "回收站", "Recycle Bin", "trash");
        }

        _files.OpenSessionLogs(Loc.TrF("modui.log.started", ModManager.GameVersion) + " · " + Loc.Tr(_desktopLoaded ? "menu.continue" : "menu.new_game"));
        foreach (var app in _extensionApps.Values)
        {
            _deskApps[app.Id] = app;
            InstallAppLink(app);
        }

        _desktopShell = new Control
        {
            Name = "StudioDesktop",
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _uiLayer.AddChild(_desktopShell);
        _uiLayer.MoveChild(_desktopShell, 0);
        _desktopShell.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _wallpaper = new Control
        {
            Name = "Wallpaper",
            ClipContents = true
        };
        _desktopShell.AddChild(_wallpaper);
        _wallpaper.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var art = new TextureRect
        {
            Texture = GD.Load<Texture2D>("res://assets/endings/holiday_studio_view.png"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _wallpaper.AddChild(art);
        art.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var shade = new ColorRect
        {
            Color = new Color("142e4069"),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _wallpaper.AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        _wallpaper.AddChild(scroll);
        scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        scroll.OffsetLeft = 14;
        scroll.OffsetTop = 16;
        scroll.OffsetBottom = -46;
        _iconGrid = new StudioFileGrid
        {
            Name = "DesktopIcons",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        scroll.AddChild(_iconGrid);
        _iconGrid.FocusMode = Control.FocusModeEnum.Click;
        _iconGrid.AcceptDrop = drag => CanDropFiles(drag, StudioFiles.Desktop);
        _iconGrid.Dropped = (pos, drag) => DropFiles(drag, StudioFiles.Desktop, DesktopIndex(pos));
        _iconGrid.Held = point => FileMenuAt(null, StudioFiles.Desktop, point, true);
        _iconGrid.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true } m)
            {
                _iconGrid.GrabFocus();
                PickTile(true, null, false, false, false);
                if (m.ButtonIndex == MouseButton.Right)
                    FileMenu(null, StudioFiles.Desktop, true);
            }
        };
        scroll.Resized += () =>
        {
            if (Alive(_iconGrid))
                LayoutDesktopIcons();
        };
        _officeHint = WorkspaceUi.ActionButton(T("双击「工作室现场」开始教程  ↗", "Double-click Studio office to start the tutorial  ↗"), () => PresentOffice(true), true);
        _wallpaper.AddChild(_officeHint);
        _officeHint.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight);
        var hint = _officeHint;
        float hintWidth = Math.Max(350, DeskTextWidth(hint, hint.Text) + hint.GetThemeStylebox("normal").GetMinimumSize().X + 2);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.GrowVertical = Control.GrowDirection.Begin;
        void FitOfficeHint()
        {
            hint.OffsetLeft = -15 - Math.Min(hintWidth, _wallpaper.Size.X - 30);
            scroll.OffsetBottom = hint.Visible ? -63 - hint.Size.Y : -46;
        }
        _wallpaper.Resized += FitOfficeHint;
        hint.Resized += FitOfficeHint;
        hint.VisibilityChanged += FitOfficeHint;
        _officeHint.OffsetRight = -15;
        _officeHint.OffsetTop = -95;
        _officeHint.OffsetBottom = -55;
        FitOfficeHint();
        BuildOfficeFrame();
        BuildDesktopBar();
        RenderDesktopIcons();
        ApplyDesktopView();
    }

    private string Target(string id) => _files.Kind(id) == "link" ? _files.Get(id).Target : id;
    private bool VisibleFile(string id) => Target(id) is not { } key || !key.StartsWith("app:") || _deskApps.TryGetValue(key[4..], out var app) && (app.Available?.Invoke() ?? true);
    private string Symbol(string id)
    {
        string key = Target(id) ?? "";
        if (key.StartsWith("app:") && _deskApps.TryGetValue(key[4..], out var app))
            return app.Icon;
        if (key.StartsWith("team:"))
            return "people";
        if (key.StartsWith("game:"))
            return "game";
        if (key.StartsWith("soft:"))
            return "dev";
        return _files.Kind(key) switch
        {
            "read" or "text" or "log" => "text",
            "library" => "library",
            "locked" => "locked",
            "folder" => "folder",
            "pc" => "pc",
            "trash" => "trash",
            "disk" => "disk",
            _ => "text"
        };
    }

    private StudioFileTile MakeTile(string id, string name, string symbol, Action open, Action menu, bool dark)
    {
        var tile = new StudioFileTile
        {
            FileId = id,
            Text = name,
            Icon = FileIcon(symbol),
            TooltipText = name,
            VerticalIconAlignment = VerticalAlignment.Top,
            IconAlignment = HorizontalAlignment.Center,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Alignment = HorizontalAlignment.Center,
            ClipText = true,
            OpenItem = open,
            SelectItem = (ctrl, shift, keep) => PickTile(dark, id, ctrl, shift, keep),
            DragSelection = key => SelectedFiles(dark, key),
            DragPreview = FileDragPreview,
            Context = menu
        };
        tile.AddThemeConstantOverride("icon_max_width", 40);
        tile.AddThemeFontSizeOverride("font_size", 13);
        StyleBoxFlat TileStyle(Color fill, Color? border = null)
        {
            var style = Theme.Panel(fill, border, 5, border.HasValue ? 1 : 0);
            style.SetContentMarginAll(1);
            return style;
        }
        tile.IdleStyle = TileStyle(Colors.Transparent);
        tile.HoverStyle = TileStyle(dark ? new Color("376379db") : WorkspaceUi.Soft);
        tile.SelectedStyle = TileStyle(dark ? new Color("376379ef") : DeskMint, dark ? DeskGold : DeskTeal);
        tile.AddThemeStyleboxOverride("normal", tile.IdleStyle);
        tile.AddThemeStyleboxOverride("hover", tile.HoverStyle);
        tile.AddThemeStyleboxOverride("pressed", tile.SelectedStyle);
        tile.AddThemeStyleboxOverride("hover_pressed", tile.SelectedStyle);
        var focus = TileStyle(Colors.Transparent, dark ? DeskGold : DeskTeal);
        focus.DrawCenter = false;
        tile.AddThemeStyleboxOverride("focus", focus);
        Theme.ApplyButtonTextColor(tile, dark ? Colors.White : DeskInk);
        if (dark)
        {
            tile.AddThemeConstantOverride("outline_size", 3);
            tile.AddThemeColorOverride("font_outline_color", new Color("203947"));
        }

        return tile;
    }

    private int DesktopRows => Math.Max(1, (int)(_iconGrid.GetParent<Control>().Size.Y - 2) / 88);

    private int DesktopIndex(Vector2 pos) => Math.Max(0, (int)pos.X / 108) * DesktopRows + Math.Clamp((int)pos.Y / 88, 0, DesktopRows - 1);
    private void RenderDesktopIcons()
    {
        _desktopPicked.IntersectWith(_files.Children("desktop"));
        WorkspaceUi.Clear(_iconGrid);
        foreach (string id in _files.Children("desktop").Where(VisibleFile))
        {
            var tile = MakeTile(id, FileName(id), Symbol(id), () => OpenFile(id), () => FileMenu(id, "desktop", true), true);
            tile.Name = "DeskIcon_" + id;
            string dest = DropTarget(id, "desktop");
            tile.CanDrop = drag => !drag.Ids.Contains(id) && CanDropFiles(drag, dest);
            tile.Drop = drag => DropFiles(drag, dest, dest == "desktop" ? DesktopIndex(tile.Position) : -1);
            PaintTile(tile, _desktopPicked);
            _iconGrid.AddChild(tile);
        }

        LayoutDesktopIcons();
    }

    private void LayoutDesktopIcons()
    {
        int rows = DesktopRows;
        var icons = _iconGrid.GetChildren().OfType<StudioFileTile>().ToArray();
        var reserved = new Dictionary<int, StudioFileTile>();
        foreach (var icon in icons)
        {
            var entry = _files.Get(icon.FileId);
            if (entry.Column is >= 0 and < 1024 && entry.Row >= 0 && entry.Row < rows)
                reserved.TryAdd(entry.Column * rows + entry.Row, icon);
        }

        var placed = reserved.Values.ToHashSet();
        int available = 0;
        foreach (var icon in icons.Where(icon => !placed.Contains(icon)))
        {
            while (reserved.ContainsKey(available))
                available++;
            reserved[available] = icon;
        }

        foreach (var(slot, tile)in reserved)
        {
            tile.Position = new(slot / rows * 108, slot % rows * 88);
            tile.Size = new(102, 82);
        }

        _iconGrid.CustomMinimumSize = new((reserved.Count == 0 ? 1 : reserved.Keys.Max() / rows + 1) * 108, 0);
    }

    private void PlaceDesktopFiles(string[] ids, int first)
    {
        var slots = _iconGrid.GetChildren().OfType<StudioFileTile>().Where(t => !ids.Contains(t.FileId))
            .ToDictionary(t => t.FileId, t => DesktopIndex(t.Position));
        var used = slots.Values.ToHashSet();
        for (int i = 0; i < ids.Length; i++) used.Add(first + i);
        int free = 0;
        void Place(string id, int slot)
        {
            var entry = _files.Get(id);
            entry.Column = slot / DesktopRows;
            entry.Row = slot % DesktopRows;
        }
        foreach (var (id, original) in slots)
        {
            if (original < first || original >= first + ids.Length) Place(id, original);
            else
            {
                while (used.Contains(free)) free++;
                Place(id, free++);
            }
        }
        for (int i = 0; i < ids.Length; i++) Place(ids[i], first + i);
    }

    private void BuildDesktopBar()
    {
        _desktopBar = new Panel
        {
            Name = "DesktopTaskbar"
        };
        _uiLayer.AddChild(_desktopBar);
        _uiLayer.MoveChild(_desktopBar, Math.Min(_desk.GetIndex() + 1, _uiLayer.GetChildCount() - 1));
        _desktopBar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        _desktopBar.OffsetTop = -40;
        _desktopBar.AddThemeStyleboxOverride("panel", Theme.Panel(DeskInk));
        var line = new HBoxContainer();
        _desktopBar.AddChild(line);
        line.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        line.OffsetLeft = 6;
        line.OffsetRight = -6;
        line.OffsetTop = 3;
        line.OffsetBottom = -3;
        Button StartButton(string name, Action act)
        {
            var b = WorkspaceUi.ActionButton(name, act);
            BusinessButtonColors(b, DeskSlate, Colors.White);
            line.AddChild(b);
            return b;
        }

        StartButton(T("开始", "Start"), () => OpenStartMenu());
        StartButton("⌕", () => OpenStartMenu()).TooltipText = T("搜索应用", "Search apps");
        // Reserve the longest localized reason so entering a hold never moves the other task buttons.
        float pauseWidth = Math.Max(130, new[] { "hold_guide", "hold_event", "hold_menu", "clock_run", "clock_stop" }
            .Max(key => DeskTextWidth(_pauseBtn, DeskText(key))) + _pauseBtn.GetThemeStylebox("normal").GetMinimumSize().X + 2);
        float speedWidth = Math.Max(68, _speedOpt.GetCombinedMinimumSize().X);
        var clockSlot = new Control
        {
            CustomMinimumSize = new(pauseWidth + 4 + speedWidth, 32),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        line.AddChild(clockSlot);
        void PlaceClockControls()
        {
            if (!Alive(clockSlot) || !Alive(_clockBar))
                return;
            float x = clockSlot.GetGlobalRect().Position.X;
            bool rtl = clockSlot.IsLayoutRtl();
            _pauseBtn.Size = new(pauseWidth, 32);
            _pauseBtn.Position = new(x + (rtl ? speedWidth + 4 : 0), 4);
            _speedOpt.Size = new(speedWidth, 32);
            _speedOpt.Position = new(x + (rtl ? 0 : pauseWidth + 4), 4);
        }

        clockSlot.ItemRectChanged += PlaceClockControls;
        Callable.From(PlaceClockControls).CallDeferred();
        var sc = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            HorizontalScrollMode = ScrollContainer.ScrollMode.ShowNever
        };
        line.AddChild(sc);
        _runningApps = new HBoxContainer();
        sc.AddChild(_runningApps);
        _desktopCash = WorkspaceUi.Text("", 14, DeskMint);
        _desktopCash.AutowrapMode = TextServer.AutowrapMode.Off;
        _desktopCash.VerticalAlignment = VerticalAlignment.Center;
        line.AddChild(_desktopCash);
        _inboxButton = StartButton("", OpenDesktopInbox);
        _inboxButton.TooltipText = T("工作室消息", "Studio notifications");
        var spacer = new Control
        {
            Name = "ClockSpace",
            CustomMinimumSize = new(StudioClockWidth + 8, 0)
        };
        line.AddChild(spacer);
    }

    private void OpenDesktopInbox()
    {
        if (!CanUseDeskWindows)
            return;
        var panel = MakeWorkspaceWindow(T("通知中心", "Notifications"), new(490, 430), new(295, 225));
        var body = WorkspaceUi.Stack();
        AddScroll(panel).AddChild(body);
        void Refresh()
        {
            WorkspaceUi.Clear(body);
            if (_noticeQueue.TryPeek(out var toast))
            {
                WorkspaceUi.Heading(body, toast.title, toast.message);
                var notice = _noticePanel;
                body.AddChild(WorkspaceUi.ActionButton(T("标为已读", "Mark as read"), () =>
                {
                    if (_noticePanel == notice)
                        AcknowledgeStudioNotice();
                    Refresh();
                }));
            }
            foreach (var item in _studioEvents.AsEnumerable().Reverse())
                body.AddChild(WorkspaceUi.ActionButton(item.Title, () => OpenStudioEventDetail(item)));
            if (_studioEvents.Count == 0 && _noticeQueue.Count == 0)
                body.AddChild(WorkspaceUi.Text(Loc.Tr("inbox.empty")));
            body.AddChild(WorkspaceUi.ActionButton(T("行业新闻", "Industry news"), ShowNewsHistoryPanel));
        }
        Refresh();
    }

    private void BuildOfficeFrame()
    {
        _officeFrame = new DragPanel
        {
            Name = "OfficeWindow",
            ClipContents = true,
            MinimumWindowSize = new(390, 245),
            DragZoneHeight = 28
        };
        _desktopShell.AddChild(_officeFrame);
        _officeFrame.AddThemeStyleboxOverride("panel", Theme.Panel(DeskInk, null, 4));
        var vp = GetViewport().GetVisibleRect().Size;
        _officeFrame.Size = vp * .74f;
        _officeFrame.Position = (vp - _officeFrame.Size) * .5f;
        if (_files.OfficeBounds is { Length: 4 } b && b.All(float.IsFinite))
        {
            _officeFrame.Size = new Vector2(b[2], b[3]).Clamp(new(300, 180), vp);
            _officeFrame.Position = new Vector2(b[0], b[1]).Clamp(Vector2.Zero, (vp - _officeFrame.Size).Max(Vector2.Zero));
        }

        var surface = new Control
        {
            Name = "OfficeSceneArea",
            LayoutDirection = Control.LayoutDirectionEnum.Ltr,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _officeFrame.AddChild(surface);
        surface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        surface.OffsetTop = 28;
        surface.OffsetBottom = -4;
        surface.OffsetLeft = 4;
        surface.OffsetRight = -4;
        var container = new SubViewportContainer
        {
            Stretch = true,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        surface.AddChild(container);
        _officeView = new SubViewport
        {
            PhysicsObjectPicking = true,
            World3D = GetViewport().World3D,
            Msaa3D = GetViewport().Msaa3D,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };
        container.AddChild(_officeView);
        _officeMirror = new Camera3D();
        _officeView.AddChild(_officeMirror);

        void FitOfficeRenderTarget()
        {
            if (!surface.IsVisibleInTree() || surface.Size.X <= 0 || surface.Size.Y <= 0)
                return;
            // The canvas uses logical units; the 3D texture needs one texel per displayed pixel.
            var toPixels = surface.GetViewportTransform() * surface.GetGlobalTransform();
            var pixels = (surface.Size * toPixels.Scale.Abs()).Round().Max(new Vector2(2, 2));
            container.Size = pixels;
            container.Scale = surface.Size / pixels;
        }
        surface.Resized += FitOfficeRenderTarget;
        surface.VisibilityChanged += FitOfficeRenderTarget;
        var viewport = GetViewport();
        viewport.SizeChanged += FitOfficeRenderTarget;
        surface.TreeExiting += () => viewport.SizeChanged -= FitOfficeRenderTarget;
        FitOfficeRenderTarget();
        _officeCaption = new Control
        {
            Name = "OfficeCaption",
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _desktopShell.AddChild(_officeCaption);
        _officeCaption.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        _officeCaption.OffsetBottom = 28;
        void Controls(Control host, bool compact)
        {
            DeskLabel(host, T("工作室现场", "Studio office"), 13, Colors.White, 11, 0, 180, 27);
            foreach (var (name, hint, off, act) in new (string, string, int, Action)[]
            {
                ("OfficeMinimize", T("最小化到桌面", "Minimize to desktop"), -105, () => PresentOffice(false)),
                (compact ? "OfficeMaximize" : "OfficeRestore", T("最大化 / 还原", "Maximize / restore"), -70, () =>
                {
                    _files.CompactOffice = !_files.CompactOffice;
                    ApplyDesktopView();
                }),
                ("OfficeClose", T("关闭现场窗口", "Close office window"), -35, () =>
                {
                    _files.OfficeOpen = false;
                    PresentOffice(false);
                })
            })
            {
                var btn = DeskButton(host, "", act, 0, 0, 32, 24, DeskSlate, Colors.White);
                btn.Name = name;
                btn.AccessibilityName = btn.TooltipText = hint;
                btn.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
                btn.OffsetLeft = off;
                btn.OffsetRight = off + 32;
                btn.OffsetTop = 2;
                btn.OffsetBottom = 26;
                btn.Draw += () => DrawOfficeCaptionIcon(btn, name);
            }
        }

        var band = new ColorRect
        {
            Color = DeskInk,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _officeCaption.AddChild(band);
        band.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        Controls(_officeCaption, false);
        Controls(_officeFrame, true);
    }

    private static void DrawOfficeCaptionIcon(Button button, string name)
    {
        var center = button.Size * .5f;
        void Line(float x1, float y1, float x2, float y2) => button.DrawLine(
            center + new Vector2(x1, y1), center + new Vector2(x2, y2), Colors.White, 1.5f, true);
        switch (name)
        {
            case "OfficeMinimize": Line(-4.5f, 0, 4.5f, 0); break;
            case "OfficeMaximize": button.DrawRect(new Rect2(center - new Vector2(4, 4), new Vector2(8, 8)), Colors.White, false, 1.5f); break;
            case "OfficeRestore":
                button.DrawRect(new Rect2(center + new Vector2(-5, -2), new Vector2(7, 7)), Colors.White, false, 1.5f);
                Line(-2, -2, -2, -5); Line(-2, -5, 5, -5); Line(5, -5, 5, 2); Line(5, 2, 2, 2);
                break;
            case "OfficeClose": Line(-4, -4, 4, 4); Line(4, -4, -4, 4); break;
        }
    }

    private void PresentOffice(bool show)
    {
        if (!Alive(_desktopShell))
            return;
        if (show)
            _files.OfficeOpen = true;
        _files.OfficeVisible = show;
        _isRotating = false;
        ApplyDesktopView();
        if (show && _files.OfficeTutorialPending)
        {
            _files.OfficeTutorialPending = false;
            _officeHint.Hide();
            StartSpotlight();
        }
    }

    private void ApplyDesktopView()
    {
        if (!Alive(_desktopShell))
            return;
        _officeHint.Visible = _files.OfficeTutorialPending;
        bool visible = _files.OfficeVisible, compact = visible && _files.CompactOffice;
        _wallpaper.Visible = !visible || compact;
        _officeFrame.Visible = compact;
        _officeCaption.Visible = visible && !compact;
        _officeView.RenderTargetUpdateMode = compact ? SubViewport.UpdateMode.WhenParentVisible : SubViewport.UpdateMode.Disabled;
        _desk.Visible = visible;
        _desktopBar.Visible = true;
        _desktopShell.Visible = true;
        _desk.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _desk.Scale = Vector2.One;
        _desk.OffsetTop = 28;
        _desk.OffsetBottom = -40;
        _tasksDirty = true;
        UpdateDesktopPresentation();
    }

    private void UpdateDesktopPresentation()
    {
        if (!Alive(_desktopShell) || !Alive(_desktopBar) || !_desktopBar.IsVisibleInTree())
            return;
        if (_files.OfficeVisible && _files.CompactOffice && _camera != null)
        {
            _officeMirror.GlobalTransform = _camera.GlobalTransform;
            _officeMirror.Fov = _camera.Fov;
            _officeMirror.Projection = _camera.Projection;
            _officeMirror.Size = _camera.Size;
            Vector2 space = _officeFrame.Size - new Vector2(8, 32), baseSize = GetViewport().GetVisibleRect().Size;
            float scale = Math.Min(space.X / baseSize.X, space.Y / baseSize.Y);
            _desk.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
            _desk.Size = baseSize;
            _desk.Scale = Vector2.One * scale;
            _desk.Position = _officeFrame.Position + new Vector2(4, 28) + (space - baseSize * scale) * .5f;
            _files.OfficeBounds ??= new float[4];
            var b = _files.OfficeBounds;
            b[0] = _officeFrame.Position.X;
            b[1] = _officeFrame.Position.Y;
            b[2] = _officeFrame.Size.X;
            b[3] = _officeFrame.Size.Y;
        }

        long cash = (long)_res.Money;
        if (_displayedCash != cash)
        {
            _displayedCash = cash;
            _desktopCash.Text = $"¥{cash:N0}";
        }

        int notices = _studioEvents.Count + _noticeQueue.Count;
        if (notices != _inboxCount)
        {
            _inboxCount = notices;
            _inboxButton.Text = T("消息", "Inbox") + (notices > 0 ? $" {notices}" : "");
        }

        if (!_tasksDirty)
            return;
        _tasksDirty = false;
        WorkspaceUi.Clear(_runningApps);
        var windows = _openPanels.OfType<DragPanel>().Where(Alive).Reverse().ToArray();
        void Task(string text, Action act, bool active)
        {
            var b = WorkspaceUi.ActionButton(text, () =>
            {
                if (CanUseDeskWindows)
                    act();
            });
            b.ClipText = true;
            b.TooltipText = text;
            b.CustomMinimumSize = new(96, 30);
            BusinessButtonColors(b, active ? DeskTeal : DeskSlate, Colors.White);
            _runningApps.AddChild(b);
        }

        if (_files.OfficeOpen)
            Task(T("工作室现场", "Studio office"), () => PresentOffice(!_files.OfficeVisible), _files.OfficeVisible);
        foreach (var w in windows)
            Task(w.GetMeta("desk_page_title", w.Name.ToString()).AsString(), () =>
            {
                if (Alive(w))
                {
                    w.ShowOrRestore();
                    RaiseManagementPanel(w);
                }
            }, !w.IsMinimized && w == _openPanel);
    }

    private void OpenStartMenu()
    {
        if (!CanUseDeskWindows)
            return;
        var p = MakeWorkspaceWindow(T("开始", "Start"), new(440, 505), new(315, 250));
        var body = WorkspaceUi.Body(p);
        var search = new LineEdit
        {
            PlaceholderText = T("搜索功能，例如：借钱", "Search apps, e.g. loan")
        };
        StyleBusinessInput(search);
        body.AddChild(search);
        var sc = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        body.AddChild(sc);
        var list = WorkspaceUi.Stack(3);
        sc.AddChild(list);
        void Result(string id, string name, string symbol)
        {
            var button = WorkspaceUi.ActionButton(name, () =>
            {
                CloseManagementPanel(p);
                OpenFile(id);
            });
            button.Icon = FileIcon(symbol);
            button.SetDragForwarding(Callable.From<Vector2, Variant>(_ =>
            {
                button.SetDragPreview(FileDragPreview(button.Icon, 1));
                Callable.From(() => { if (Alive(p)) CloseManagementPanel(p); }).CallDeferred();
                return StudioFileDrag.Shortcut(id);
            }), default, default);
            button.AddThemeConstantOverride("icon_max_width", 22);
            button.Alignment = HorizontalAlignment.Left;
            list.AddChild(button);
            button.GuiInput += e =>
            {
                if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
                    FileMenu(id, "desktop");
            };
        }

        void Render()
        {
            WorkspaceUi.Clear(list);
            bool Match(string text) => text.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase);
            foreach (var key in new[]
            {
                "pc",
                "documents",
                "projects",
                "trash"
            })
                if (Match(_files.Name(key, true) + " " + _files.Name(key, false)))
                    Result(key, FileName(key), Symbol(key));
            foreach (var a in _deskApps.Values.Where(a => a.Available?.Invoke() ?? true))
            {
                string words = a.DisplayName + " " + a.Zh + " " + a.En + (a.Id == "bank" ? " 贷款 借钱 credit loan borrow" : a.Id == "earnings" ? " 怎么赚钱 make money" : "");
                if (Match(words))
                    Result("app:" + a.Id, a.DisplayName, a.Icon);
            }

            if (search.Text.Trim().Length == 0)
                return;
            foreach (var item in _files.Items.Where(e => e.Kind != "link" && !_files.Inside(e.Id, "trash") && Match(FileName(e.Id))))
                Result(item.Id, FileName(item.Id), Symbol(item.Id));
            foreach (var product in StudioProducts().Where(p => Match(p.Name)))
                Result(product.Id, product.Name, Symbol(product.Id));
        }

        search.TextChanged += _ => Render();
        Render();
        search.GrabFocus();
    }
}
