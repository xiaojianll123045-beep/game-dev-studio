using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private StudioFiles _files;
    private bool _desktopLoaded;
    private Control _desktopShell, _wallpaper;
    private Panel _desktopBar;

    private StudioFileGrid _iconGrid;
    private HBoxContainer _runningApps;
    private readonly Dictionary<ulong, Button> _taskButtons = new();
    private Control _taskbarReturnFocus;
    private HoverHintText _desktopCash;
    private int _cashHintLanguage = -1;
    private string _desktopSelection;
    private string[] _clipboardFiles = Array.Empty<string>();
    private bool _tasksDirty = true;
    private long _displayedCash = long.MinValue;
    private (int Fans, int Core, float? Score, int Language, int Staff, int Seats, string Company)? _displayedCompanyStatus;
    private Button _inboxButton;
    private (int Total, int Red, int Language) _inboxCount = (-1, -1, -1);
    private ulong _desktopInboxRefreshAt;
    private DragPanel _desktopInboxWindow;
    private Action _refreshDesktopInbox;
    private bool _clipboardCut;
    private sealed record DeskApp(string Id, string Zh, string En, string Icon, string Group, Action Open, Func<bool> Available = null)
    {
        internal Func<string> LocalizedTitle { get; init; }
        internal string DisplayName => LocalizedTitle?.Invoke() ?? T(Zh, En);
    }
    private Dictionary<string, DeskApp> _deskApps;
    private static bool Alive(Node n) => IsInstanceValid(n) && !n.IsQueuedForDeletion();


    private static string T(string zh, string en) => BusinessText(zh, en);
    private string FileName(string id)
    {
        var item = _files.Get(id);
        if (item?.EnglishName != null && item.Target?.StartsWith("app:", StringComparison.Ordinal) == true &&
            _deskApps.TryGetValue(item.Target[4..], out var app) && (item.EnglishName == app.En || (app.Id == "research" && item.EnglishName == "AI research")) && app.LocalizedTitle != null)
            return app.DisplayName;
        return _files.Name(id, Loc.CurrentLang == 0) ?? id;
    }
    private static readonly Dictionary<string, Texture2D> LockedFileIcons = new();
    private static Texture2D FileIcon(string symbol, bool locked = false)
    {
        var icon = StudioExplorerView.Icon(symbol);
        if (!locked || DisplayServer.GetName() == "headless") return icon;
        if (LockedFileIcons.TryGetValue(symbol, out var grey)) return grey;
        using var image = icon.GetImage();
        image.Convert(Image.Format.La8);
        return LockedFileIcons[symbol] = ImageTexture.CreateFromImage(image);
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
            new("office", "工作室现场", "Studio office", "office", "desktop", () => PresentOffice(true), () => !HasIndustryCampaign),
            new("dev", "产品开发", "Product development", "dev", "desktop", () => OnTabClick(0)),
            new("work", "项目操作", "Active projects", "project", "desktop", () => OnTabClick(1)),
            new("bank", "银行", "Bank", "bank", "desktop", OpenStudioCredit, () => ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem)),
            new("teams", "团队管理", "Teams", "people", "desktop", () => OnTabClick(3)),
            new("staff", "员工管理", "Employees", "people", "desktop", () => OnTabClick(4)),
            new("tasks", "工作室待办", "Studio tasks", "project", "desktop", ShowStudioTasks),
            new("business", "经营中心", "Business center", "market", "market", ShowBusinessHub),
            new("market_advisor", "市场顾问", "Market advisor", "market", "market", ShowDesktopMarketAdvisor),
            new DeskApp("market_research", "市场调研", "Market research", "market", "market", ShowDmResearch, () => HasIndustryCampaign)
                { LocalizedTitle = () => DmText("title") },
            new("market", "证券交易所", "Stock exchange", "market", "market", ShowExchangeDesk),
            new("contracts", "外包合同", "Contracts", "text", "market", ShowContractsPanel),
            new("finance", "财务报表", "Financial reports", "bank", "market", ShowFinancePanel),
            new("server", "服务器", "Servers", "disk", "market", ShowServerPanel),
            new("company", "公司管理", "Company", "office", "market", ShowCompanyPanel),
            new DeskApp("social", "社交平台", "Social feed", "social", "market", () => ShowStudioSocial())
                { LocalizedTitle = () => StudioSocialTitle },
            new("attack", "商战", "Business rivalry", "market", "market", () => ShowAttackPanel()),
            new("software", "软件工作台", "Software studio", "pc", "market", ShowSoftwareDesk),
            new("voice", "声库制作", "Voice banks", "tools", "market", ShowVoiceDesk),
            new("lottery", "彩票销售站", "Lottery counter", "market", "market", ShowLotteryDesk),
            new("packs", "经营礼包", "Studio packs", "tools", "market", ShowBusinessPacks),
            new("earnings", "赚钱方式", "Ways to earn", "market", "tools", OpenTutorialEarningsMap),
            new DeskApp("research", "研发", "Research", "dev", "tools", ShowTeamResearchDesk)
                { LocalizedTitle = () => TeamResearchLabel },
            new("talent", "天赋树", "Talent tree", "people", "tools", ShowTalentTree),
            new DeskApp("room", "办公室地块", "Office plots", "office", "tools", ShowRoomPanel)
                { LocalizedTitle = () => HasIndustryCampaign ? Loc.Tr("industry.desktop.capacity") : Loc.Tr("desk.nav_room") },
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
            new DeskApp("industry", "产业编年史", "Industry chronicle", "library", "tools", () => ShowIndustryDesk(), () => HasIndustryCampaign) { LocalizedTitle = () => Loc.Tr("industry.title") },
            new DeskApp("world_directory", "世界榜单", "World Rankings", "market", "market", ToggleWorldDirectoryDesk) { LocalizedTitle = () => DirectoryLabel("world_dir.title") },
            new("more", "更多与扩展", "More & extensions", "tools", "tools", ShowMorePanel),
            new("group", "集团管理", "Group management", "bank", "tools", () => CallCorporateDlc("open_desk"), () => IsCorporateSession),
            new("foundry", "造机时代", "Console Foundry", "dev", "tools", OpenFoundryFromMore, () => FoundryAvailable || DlcManager.IsDlcEnabled(FoundrySlot)),
            new("franchise", "常青系列", "Franchise Legacy", "game", "tools", () => OpenFranchiseDesk(), () => FranchiseAvailable),
            new("network", "联机玩家", "Office players", "people", "tools", ShowOfficePlayers, () => GlobalSettings.MultiplayerCareerSaves)
        };
        _deskApps = apps.ToDictionary(a => a.Id);
    }

    private void InitializeDesktopFiles()
    {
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

            if (!HasIndustryCampaign) Seed("desktop", "link", "工作室现场", "Studio office", "app:office");
            Seed("desktop", "link", "已有项目", "Released projects", "projects", HasIndustryCampaign ? "garage-projects" : null);
            foreach (var a in _deskApps.Values.Where(a => a.Group == "desktop" && a.Id != "office"))
                Seed("desktop", "link", a.Zh, a.En, "app:" + a.Id);
            Seed("desktop", "folder", "经营与市场", "Business & markets", null, "desk-market");
            Seed("desktop", "folder", "工作室工具", "Studio tools", null, "desk-tools");
            foreach (var a in _deskApps.Values.Where(a => a.Group != "desktop"))
                Seed(HasIndustryCampaign && a.Id is ("contracts" or "industry") ? "desktop" : "desk-" + a.Group,
                    "link", a.Zh, a.En, "app:" + a.Id);
            Seed("desktop", "link", "此电脑", "This PC", "pc", HasIndustryCampaign ? "garage-pc" : null);
            Seed("desktop", "link", "我的文档", "Documents", "documents", HasIndustryCampaign ? "garage-documents" : null);
            Seed("desktop", "link", "回收站", "Recycle Bin", "trash", HasIndustryCampaign ? "garage-trash" : null);
        }

        SyncDivisionDesktopApps(rebuild: true);
        _files.OpenSessionLogs(Loc.TrF("modui.log.started", ModManager.GameVersion) + " · " + Loc.Tr(_desktopLoaded ? "menu.continue" : "menu.new_game"));
        foreach (var app in _extensionApps.Values)
        {
            _deskApps[app.Id] = app;
            InstallAppLink(app);
        }
    }

    private void BuildStudioDesktop()
    {
        foreach (var old in new Control[]
        {
            _desktopShell,
            _desktopBar
        })
            if (IsInstanceValid(old))
            {
                old.Hide();
                old.GetParent()?.RemoveChild(old);
                old.QueueFree();
            }

        ResetCampusPresentation();
        _explorer = null;
        _clipboardFiles = Array.Empty<string>();
        _desktopSelection = _fileSelection = null;
        _desktopPicked.Clear();
        _explorerPicked.Clear();
        _taskButtons.Clear();
        _taskbarReturnFocus = null;
        _tasksDirty = true;
        _displayedCash = long.MinValue;
        _displayedCompanyStatus = null;
        _inboxCount = (-1, -1, -1);
        _desktopInboxRefreshAt = 0;
        _lastGarageProgress = null;
        InitializeDesktopFiles();

        _desktopShell = new Control
        {
            Name = "CompanyScene",
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _uiLayer.AddChild(_desktopShell);
        _uiLayer.MoveChild(_desktopShell, 0);
        _desktopShell.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _wallpaper = new Control
        {
            Name = "CompanyWorld",
            ClipContents = true
        };
        _desktopShell.AddChild(_wallpaper);
        _wallpaper.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        if (HasIndustryCampaign)
        {
            var paper = new IndustryDesktopBackdrop { Name = "EngineeringWallpaper", MouseFilter = Control.MouseFilterEnum.Ignore };
            _wallpaper.AddChild(paper);
            paper.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }
        else
        {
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
        }
        var scroll = new ScrollContainer {Name="CompanyCommands", FollowFocus=true, HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};
        _iconGrid = new StudioFileGrid
        {
            Name = "CompanyCommandList",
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
                if (m.ButtonIndex==MouseButton.Left && Alive(_campusView) && _campusView.PickLandmark(_campusView.GetLocalMousePosition())) return;
                _iconGrid.GrabFocus();
                PickTile(true, null, false, false, false);
                if (m.ButtonIndex == MouseButton.Right)
                    FileMenu(null, StudioFiles.Desktop, true);
            }
        };
        scroll.Resized += LayoutDesktopIcons;
        if (HasIndustryCampaign)
        {
            _files.OfficeVisible = _files.OfficeOpen = false;
            InstallIndustryDisplayFilter();
        }
        else _files.OfficeVisible = true;
        BuildIndustryDesktopBoard(scroll);
        if (HasIndustryCampaign) BuildCampusControls(scroll);
        BuildDesktopBar();
        BuildCompanyDock(scroll);
        RenderDesktopIcons();
        ApplyDesktopView();
        if (Loc.IsRTL) ShowFirstDesktopIcon();
    }

    private string Target(string id) => _files.Get(id) is { Kind: "link" } link ? link.Target : id;
    private string DisplayTarget(string id)
    {
        // Older shortcuts can point to another shortcut. Bound the walk for damaged saves.
        for (int hops = 0; _files.Get(id) is { Kind: "link" } link; hops++)
        {
            if (hops >= _files.Items.Count) return null;
            id = link.Target;
        }
        return id;
    }

    private bool AppDisclosed(DeskApp app) => EraDisclosesApp(app.Id) && (app.Available?.Invoke() ?? true);

    private readonly record struct AppTechnology(bool Locked, string Title, string Detail);
    private AppTechnology FileTechnology(string id)
    {
        if (DisplayTarget(id) is not string key || !key.StartsWith("app:", StringComparison.Ordinal)) return default;
        string appId = key[4..];
        string tech = RequiredAppTech(appId);
        // The same shortcut opens the release archive before social technology exists.
        if (HasIndustryCampaign && appId == "social" && WorldTechnology.IsAvailable("social")) tech = "social";
        if (tech == null) return default;
        var definition = WorldTechCatalog.BuiltIn.Find(tech);
        string title = TopologyTitle(definition);
        if (AvailableAppOrigin(tech) is not { } origin)
            return new(true, title, TopologyText("requires", title) + " · " + TopologyText("await_result"));
        return new(false, title, title + " · " + TopologyText("origin", TopologyEvidence(definition, origin, TopologyCompanyNames(out _))));
    }
    private bool VisibleFile(string id)
    {
        if (HasIndustryCampaign && _files.Parent(id) == "desktop" && !EraShowsApp("files") &&
            id is "desk-market" or "desk-tools" or "garage-projects" or "garage-pc" or "garage-documents" or "garage-trash") return false;
        return DisplayTarget(id) is not { } key || !key.StartsWith("app:") || _deskApps.TryGetValue(key[4..], out var app) && AppDisclosed(app);
    }
    private string Symbol(string id)
    {
        string key = DisplayTarget(id) ?? "";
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

    private StudioFileTile MakeTile(string id, string name, string symbol, Action open, Action<Vector2> menu, bool dark)
    {
        var tech = FileTechnology(id);
        var tile = new StudioFileTile
        {
            FileId = id,
            Text = name,
            Icon = FileIcon(symbol, tech.Locked),
            TooltipText = tech.Detail == null ? name : name + "\n" + tech.Detail,
            AccessibilityName = name,
            AccessibilityDescription = tech.Detail ?? "",
            VerticalIconAlignment = VerticalAlignment.Top,
            IconAlignment = HorizontalAlignment.Center,
            ClipText = true,
            ClipContents = true,
            OpenItem = open,
            SelectItem = (ctrl, shift, keep) => PickTile(dark, id, ctrl, shift, keep),
            DragSelection = key => SelectedFiles(dark, key),
            DragPreview = FileDragPreview,
            Context = menu
        };
        bool onBoard = dark && HasIndustryCampaign;
        var captionText = tech.Locked ? name + "\n" + tech.Title : name;
        int captionSize = onBoard ? UiTheme.Size("body") : 13;
        tile.AddThemeConstantOverride("icon_max_width", 40);
        tile.AddThemeFontSizeOverride("font_size", 13);
        StyleBoxFlat TileStyle(Color fill, Color? border = null)
        {
            var style = Theme.Panel(fill, border, 5, border.HasValue ? 1 : 0);
            style.SetContentMarginAll(1);
            return style;
        }
        tile.IdleStyle = onBoard ? TileStyle(WorkspaceUi.Soft, UiTheme.Color("rule")) : TileStyle(Colors.Transparent);
        tile.HoverStyle = TileStyle(onBoard ? UiTheme.Color("hover") : dark ? new Color("376379db") : WorkspaceUi.Soft);
        tile.SelectedStyle = onBoard ? TileStyle(UiTheme.Color("pressed"), WorkspaceUi.Accent)
            : TileStyle(dark ? new Color("376379ef") : DeskMint, dark ? DeskGold : DeskTeal);
        tile.AddThemeStyleboxOverride("normal", tile.IdleStyle);
        tile.AddThemeStyleboxOverride("hover", tile.HoverStyle);
        tile.AddThemeStyleboxOverride("pressed", tile.SelectedStyle);
        tile.AddThemeStyleboxOverride("hover_pressed", tile.SelectedStyle);
        var focus = TileStyle(Colors.Transparent, onBoard ? WorkspaceUi.Accent : dark ? DeskGold : DeskTeal);
        focus.DrawCenter = false;
        tile.AddThemeStyleboxOverride("focus", focus);
        Theme.ApplyButtonTextColor(tile, Colors.Transparent);
        tile.AddThemeColorOverride("font_disabled_color", Colors.Transparent);
        tile.AddThemeColorOverride("font_outline_color", Colors.Transparent);

        Color ink = onBoard ? WorkspaceUi.Ink : dark ? Colors.White : DeskInk;
        if (tech.Locked) ink = onBoard ? WorkspaceUi.Muted : dark ? new Color("d2d2d2") : DeskMuted;
        var caption = WorkspaceUi.Text(captionText, captionSize, ink);
        caption.Name = "FileCaption";
        caption.MouseFilter = Control.MouseFilterEnum.Ignore;
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        if (!onBoard)
        {
            caption.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            caption.MaxLinesVisible = 2;
        }
        caption.AddThemeConstantOverride("line_spacing", -3);
        caption.ClipText = !onBoard;
        if (dark && !onBoard)
        {
            caption.AddThemeConstantOverride("outline_size", 3);
            caption.AddThemeColorOverride("font_outline_color", new Color("203947"));
        }

        tile.AddChild(caption);
        caption.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        caption.OffsetLeft = 3;
        caption.OffsetTop = onBoard ? 43 : 46;
        caption.OffsetRight = -3;
        caption.OffsetBottom = -2;
        return tile;
    }

    private int _desktopRowHeight = 88;
    private int DesktopRows => Math.Max(1, (int)(_iconGrid.GetParent<Control>().Size.Y - 2) / _desktopRowHeight);

    private int DesktopIndex(Vector2 pos)
    {
        float logicalX = Loc.IsRTL ? _iconGrid.Size.X - pos.X : pos.X;
        return Math.Max(0, (int)logicalX / 108) * DesktopRows + Math.Clamp((int)pos.Y / _desktopRowHeight, 0, DesktopRows - 1);
    }
    private void RenderDesktopIcons()
    {
        _desktopPicked.IntersectWith(_files.Children("desktop"));
        WorkspaceUi.Clear(_iconGrid);
        foreach (string id in _files.Children("desktop"))
        {
            if (RenderDivisionInstallProgress(id) || !VisibleFile(id)) continue;
            var tile = MakeTile(id, FileName(id), Symbol(id), () => { SetCompanyPane(0); OpenFile(id); }, point => FileMenuAt(id, "desktop", point, true), true);
            tile.OpenOnSingleClick = true;
            tile.Name = "DeskIcon_" + id;
            tile.IconAlignment=HorizontalAlignment.Left;tile.VerticalIconAlignment=VerticalAlignment.Center;tile.AddThemeConstantOverride("icon_max_width",24);
            var caption=tile.GetNode<Label>("FileCaption");caption.HorizontalAlignment=HorizontalAlignment.Left;caption.VerticalAlignment=VerticalAlignment.Center;caption.OffsetTop=0;caption.OffsetLeft=38;caption.ClipText=true;caption.MaxLinesVisible=1;
            caption.AddThemeColorOverride("font_color",WorkspaceUi.Ink);caption.AddThemeConstantOverride("outline_size",0);
            tile.TooltipText=string.Join(" · ",new[]{T("打开","Open"),FileName(id),FileTechnology(id).Detail}.Where(s=>!string.IsNullOrEmpty(s)));
            tile.SetMeta("desk_target", DisplayTarget(id) ?? "");
            tile.MouseEntered+=()=>_dockHint.Text=tile.TooltipText;tile.FocusEntered+=()=>_dockHint.Text=tile.TooltipText;
            string dest = DropTarget(id, "desktop");
            tile.CanDrop = drag => !drag.Ids.Contains(id) && CanDropFiles(drag, dest);
            tile.Drop = drag => DropFiles(drag, dest, dest == "desktop" ? DesktopIndex(tile.GetRect().GetCenter()) : -1);
            PaintTile(tile, _desktopPicked);
            _iconGrid.AddChild(tile);
        }

        LayoutDesktopIcons();RefreshCommandShelf();
    }

    private void ShowFirstDesktopIcon()
    {
        var grid = _iconGrid;
        Callable.From(() =>
        {
            if (Alive(grid) && grid.GetParent() is ScrollContainer scroll && grid.GetChildCount() > 0)
                scroll.EnsureControlVisible(grid.GetChild<Control>(0));
        }).CallDeferred();
    }

    private void LayoutDesktopIcons()
    {
        if (!Alive(_iconGrid) || !Alive(_dockList)) return;
        float y=0,width=Math.Max(1,_dockList.Size.X-18);
        foreach(var tile in _iconGrid.GetChildren().OfType<StudioFileTile>()){
            bool file=!(DisplayTarget(tile.FileId)??"").StartsWith("app:");tile.Visible=file==_dockFiles;
            if(!tile.Visible)continue;
            tile.Position=new(0,y);tile.Size=new(width,36);y+=40;
        }
        _iconGrid.CustomMinimumSize=new(0,y);
    }

    private void PlaceDesktopFiles(string[] ids, int first)
    {
        var slots = _iconGrid.GetChildren().OfType<StudioFileTile>().Where(t => !ids.Contains(t.FileId))
            .ToDictionary(t => t.FileId, t => DesktopIndex(t.GetRect().GetCenter()));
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
        _uiLayer.MoveChild(_desktopBar, _desktopShell.GetIndex() + 1);
        _desktopBar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        _desktopBar.OffsetTop = -48;
        _desktopBar.AddThemeStyleboxOverride("panel", Theme.Panel(WorkspaceUi.Paper,new Color("bda788"),6,1));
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
            BusinessButtonColors(b, new Color("eadfc9"), WorkspaceUi.Ink);
            line.AddChild(b);
            return b;
        }

        _desktopStart = StartButton(T("开始", "Start"), () => OpenStartMenu());
        _desktopStart.Name = "DesktopStart";
        _desktopStart.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        _shownDesktopBrand = null;
        UpdateDesktopBrand();
        var searchApps = StartButton("", () => OpenStartMenu());
        searchApps.AccessibilityName=T("搜索应用","Search apps");searchApps.TooltipText=Loc.TrF("campus_build.browse_actions",T("工作室工具","Studio tools"));
        UiIcons.ForButton(searchApps, "search");
        searchApps.AddThemeColorOverride("icon_normal_color", WorkspaceUi.Ink);
        var world = StartButton(DirectoryLabel("world_dir.title"), ToggleWorldDirectoryDesk);
        world.Name = "DesktopWorldDirectory";
        world.TooltipText = world.Text;
        var advisor = StartButton(BusinessText("市场顾问", "Market advisor"), ShowDesktopMarketAdvisor);
        advisor.Name = "DesktopMarketAdvisor";
        advisor.TooltipText = advisor.Text;
        BuildStudioClockBar();
        BusinessButtonColors(_speedOpt,new Color("eadfc9"),WorkspaceUi.Ink);
        _speedOpt.AddThemeConstantOverride("modulate_arrow", 1);
        // Reserve the longest localized reason so entering a hold never moves the other task buttons.
        float pauseWidth = Math.Max(130, new[] { "hold_guide", "hold_event", "hold_menu", "clock_run", "clock_stop" }
            .Select(key => DeskText(key)).Append(Loc.UiText("继续", "Continue")).Append(Loc.UiText("暂停", "Pause"))
            .Max(text => DeskTextWidth(_pauseBtn, text)) + _pauseBtn.GetThemeStylebox("normal").GetMinimumSize().X + 2);
        float speedWidth = Math.Max(68, _speedOpt.GetCombinedMinimumSize().X);
        float nextMonthWidth = HasIndustryCampaign ? Math.Max(112,
            DeskTextWidth(_nextMonthBtn, _nextMonthBtn.Text) + _nextMonthBtn.GetThemeStylebox("normal").GetMinimumSize().X + 4) + 4 : 0;
        var clockSlot = new Control
        {
            CustomMinimumSize = new(nextMonthWidth + pauseWidth + 4 + speedWidth, 32),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        line.AddChild(clockSlot);
        void PlaceClockControls()
        {
            if (!Alive(clockSlot) || !Alive(_clockBar))
                return;
            float x = (_clockBar.GetGlobalTransform().AffineInverse() * clockSlot.GlobalPosition).X;
            bool rtl = clockSlot.IsLayoutRtl();
            if (HasIndustryCampaign) {
                _nextMonthBtn.Size = new(nextMonthWidth - 4, 32);
                _nextMonthBtn.Position = new(x + (rtl ? pauseWidth + speedWidth + 8 : 0), 4);
                if (!rtl) x += nextMonthWidth;
            }
            _pauseBtn.Size = new(pauseWidth, 32);
            _pauseBtn.Position = new(x + (rtl ? speedWidth + 4 : 0), 4);
            _speedOpt.Size = new(speedWidth, 32);
            _speedOpt.Position = new(x + (rtl ? 0 : pauseWidth + 4), 4);
        }

        clockSlot.ItemRectChanged += PlaceClockControls;
        Callable.From(PlaceClockControls).CallDeferred();
        var sc = new ScrollContainer
        {
            Name = "DesktopTasksScroll",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            HorizontalScrollMode = ScrollContainer.ScrollMode.ShowNever,
            FollowFocus = true
        };
        line.AddChild(sc);
        _runningApps = new HBoxContainer();
        sc.AddChild(_runningApps);
        sc.Resized += RevealDesktopTask;
        _desktopCash = WorkspaceUi.HintText("", "", 16, WorkspaceUi.Ink);
        _desktopCash.AutowrapMode = TextServer.AutowrapMode.Off;
        _desktopCash.VerticalAlignment = VerticalAlignment.Center;
        _desktopCash.HorizontalAlignment = HorizontalAlignment.Right;
        _desktopCash.ClipText = true;
        _desktopCash.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        line.AddChild(_desktopCash);
        _inboxButton = StartButton("", OpenDesktopInbox);
        _inboxButton.Name = "DesktopInboxButton";
        _inboxButton.ClipText = true;
        _inboxButton.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _inboxButton.TooltipText = T("工作室消息", "Studio notifications");
        var spacer = new Control
        {
            Name = "ClockSpace",
            CustomMinimumSize = new(StudioClockWidth + 8, 0)
        };
        line.AddChild(spacer);
        // Only the bar width can compress these slots. Live balances and badges never set the budget.
        float cashPreferred = DeskTextWidth(_desktopCash, $"¥{-88888888888L:N0}") + 4;
        float inboxPreferred = DeskTextWidth(_inboxButton, T("消息", "Inbox") + " 888 · !88")
            + _inboxButton.GetThemeStylebox("normal").GetMinimumSize().X + 4;
        bool stripQueued = false;
        void FitStrip()
        {
            stripQueued = false;
            if (!Alive(line) || !line.IsInsideTree() || !WindowLayoutStability.Ready(line, QueueStrip)) return;
            int gap = line.GetThemeConstant("separation");
            float budget = _desktopBar.Size.X - 12 - clockSlot.CustomMinimumSize.X - spacer.CustomMinimumSize.X - 4 * gap;
            float scale = Mathf.Clamp(budget / (cashPreferred + inboxPreferred), 0, 1);
            float cashWidth = Math.Max(40, Mathf.Floor(cashPreferred * scale));
            float urgentWidth = DeskTextWidth(_inboxButton, "!8888888888") + _inboxButton.GetThemeStylebox("normal").GetMinimumSize().X + 4;
            float inboxWidth = Math.Max(urgentWidth, Mathf.Floor(inboxPreferred * scale));
            if (_desktopCash.CustomMinimumSize.X != cashWidth) _desktopCash.CustomMinimumSize = new(cashWidth, 0);
            if (_inboxButton.CustomMinimumSize.X != inboxWidth)
                _inboxButton.CustomMinimumSize = new(inboxWidth, _inboxButton.CustomMinimumSize.Y);

            float available = budget - cashWidth - inboxWidth;
            bool Fits(Button button, float required) => available >= required + (button.Visible ? 0 : 16);
            float start = _desktopStart.GetCombinedMinimumSize().X + gap;
            float worldWidth = world.GetCombinedMinimumSize().X + gap;
            bool showStart = Fits(_desktopStart, start);
            bool showWorld = showStart && Fits(world, start + worldWidth + 96);
            float advisorWidth = advisor.GetCombinedMinimumSize().X + gap;
            bool showAdvisor = showWorld && Fits(advisor, start + worldWidth + advisorWidth + 96);
            advisor.Visible = showAdvisor;
            float searchBudget = start + (showWorld ? worldWidth : 0) + (showAdvisor ? advisorWidth : 0) + searchApps.GetCombinedMinimumSize().X + gap + 96;
            bool showSearch = showStart && Fits(searchApps, searchBudget);
            if (_desktopStart.Visible != showStart) _desktopStart.Visible = showStart;
            if (world.Visible != showWorld) world.Visible = showWorld;
            if (searchApps.Visible != showSearch) searchApps.Visible = showSearch;
        }
        void QueueStrip()
        {
            if (stripQueued) return;
            stripQueued = true;
            Callable.From(FitStrip).CallDeferred();
        }
        _desktopBar.Resized += QueueStrip;
        _desktopStart.MinimumSizeChanged += QueueStrip;
        world.MinimumSizeChanged += QueueStrip;
        searchApps.MinimumSizeChanged += QueueStrip;
        QueueStrip();
    }

    private void RefreshDesktopInboxCount()
    {
        if (!Alive(_inboxButton)) return;
        _desktopInboxRefreshAt = Time.GetTicksMsec() + 200;
        int pendingRed = 0, total = _monthlyInbox.TaskCount;
        foreach (var item in _studioEvents)
        {
            if (item.Tone != IndustryAlertTone.Red) total++;
            else if (IsPendingStudioRed(item)) pendingRed++;
        }
        total += pendingRed;
        int red = pendingRed + _monthlyInbox.CriticalTaskCount;
        var counts = (total, red, Loc.CurrentLang);
        if (_inboxCount == counts) return;
        if (red > 0 && _inboxCount.Red <= 0) StyleIndustryAlertButton(_inboxButton, IndustryAlertTone.Red);
        else if (red == 0 && _inboxCount.Red > 0) BusinessButtonColors(_inboxButton, new Color("eadfc9"), WorkspaceUi.Ink);
        _inboxCount = counts;
        _inboxButton.Text = (red > 0 ? $"!{red} · " : "") + T("消息", "Inbox") + (total > 0 ? $" {total}" : "");
        string hint = red > 0
            ? Loc.TrF("interface.inbox.pending_red", red) : Loc.TrF("campus_build.browse_actions",T("工作室消息", "Studio notifications"));
        _inboxButton.AccessibilityName = _inboxButton.Text;
        _inboxButton.AccessibilityDescription = hint;
        _inboxButton.TooltipText = _inboxButton.Text + "\n" + hint;
    }

    private void OpenDesktopInbox()
    {
        if (!CanUseDeskWindows)
            return;
        if (Alive(_desktopInboxWindow))
        {
            RaiseManagementPanel(_desktopInboxWindow);
            return;
        }

        var panel = MakeWorkspaceWindow(T("通知中心", "Notifications"), new(490, 430), new(295, 225));
        panel.Name = "DesktopInbox";
        _desktopInboxWindow = panel;
        BuildDesktopInboxContents(panel);
    }

    private static VBoxContainer MakeDesktopInboxRow(string title, string message, string actionLabel, Action action)
    {
        var row = WorkspaceUi.Stack(3);
        string summary = (title ?? "").Trim();
        // Some notices use an emoji as their entire title. Include the first line so the list is readable.
        if (!summary.Any(char.IsLetterOrDigit))
            summary = (summary + " " + (message ?? "").TrimStart().Split('\n', 2)[0]).Trim();
        summary = summary.ReplaceLineEndings(" ");
        var header = new Button { Name = "Summary", ToggleMode = true, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Alignment = Loc.IsRTL ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            TooltipText = summary, AccessibilityName = summary };
        header.AddThemeFontSizeOverride("font_size", 14);
        WorkspaceUi.ButtonStyle(header);
        row.AddChild(header);
        var content = WorkspaceUi.Card(row);
        var card = (Control)content.GetParent();
        card.Name = "Detail";
        if (EventResourceText.HasAmounts(message))
            content.AddChild(EventResourceText.Format(message, 14, DeskInk, content.GetThemeDefaultFont()));
        else
            content.AddChild(WorkspaceUi.Text(message, 14));
        content.AddChild(WorkspaceUi.ActionButton(actionLabel, action));
        void Toggle(bool expanded)
        {
            header.Text = (expanded ? "▾  " : header.IsLayoutRtl() ? "◂  " : "▸  ") + summary;
            card.Visible = expanded;
        }
        header.Toggled += Toggle;
        Toggle(false);
        return row;
    }

    private void PresentOffice(bool show)
    {
        if (!Alive(_desktopShell))
            return;
        if (HasIndustryCampaign) return;
        if (show)
            _files.OfficeOpen = true;
        _files.OfficeVisible = show;
        ApplyDesktopView();
    }

    private void ApplyDesktopView()
    {
        if (!Alive(_desktopShell))
            return;
        // Both scenarios use CompanyShelf. Classic saves only toggle the 3D office behind it.
        _wallpaper.Show();
        if (!HasIndustryCampaign)
        {
            if (_files.OfficeVisible && EnsureStudioViewport())
            {
                if (_campusView.PresentedSite == null) PresentClassicStudio();
                _campusView.Show();
            }
            else if (Alive(_campusView)) _campusView.Hide();
        }
        _desktopBar.Visible = true;
        _desktopShell.Visible = true;
        _tasksDirty = true;
        UpdateDesktopPresentation();
    }

    private void UpdateDesktopPresentation()
    {
        if (!Alive(_desktopShell) || !Alive(_desktopBar) || !_desktopBar.IsVisibleInTree())
            return;
        UpdateIndustryDesktopBoard();

        long cash = (long)_res.Money;
        if (_displayedCash != cash || _cashHintLanguage != Loc.CurrentLang)
        {
            _displayedCash = cash;
            _cashHintLanguage = Loc.CurrentLang;
            _desktopCash.SetHint(Loc.TrF("tut.tooltip.cash", $"{cash:N0}"));
            _desktopCash.Text = $"¥{cash:N0}";
            _desktopCash.AddThemeColorOverride("font_color", cash < 0 ? new Color("923e27") : WorkspaceUi.Ink);
        }

        UpdateRailStatus();
        UpdateExecutiveBrief();
        RefreshStudioProjectCards();
        int language = Loc.CurrentLang;
        if (Alive(_companyStatus))
        {
            var status = (Fans: _fanMgr.TotalFans, Core: _fanMgr.DiehardFans, Score: _devMgr.CompletedProjects.LastOrDefault()?.FinalScore,
                Language: language, Staff: _empMgr.Employees.Count, Seats: _roomMgr.TotalCapacity, Company: IronmanCompanyCaption);
            if (_displayedCompanyStatus != status)
            {
                _displayedCompanyStatus = status;
                _companyStatus.Text = status.Company + "   ·   " + Loc.Tr("ui.employees") + "  " + status.Staff;
                _companyStatus.Size = new(Math.Min(_desktopBar.Size.X * .30f, DeskTextWidth(_companyStatus, _companyStatus.Text) + 32), 34);
                _companyStatus.SetHint(status.Company + "\n" + Loc.TrF("tut.tooltip.staff", status.Staff, status.Seats) +
                    "\n" + Loc.TrF("tut.tooltip.fans", status.Fans, status.Core) +
                    (status.Score is float score ? $"\n★ {score:0.#}  " + Loc.Tr("tut.tooltip.latest_score") : ""));
            }
        }
        // Message changes refresh immediately. Poll for validity predicates that depend on other state.
        if (_inboxCount.Language != language || Time.GetTicksMsec() >= _desktopInboxRefreshAt)
            RefreshDesktopInboxCount();

        if (!_tasksDirty)
            return;
        _tasksDirty = false;
        RefreshDesktopTasks();
    }

    private Button ActiveDesktopTask() => Alive(_openPanel) && _openPanel is DragPanel { IsMinimized: false }
        ? _taskButtons.GetValueOrDefault(_openPanel.GetInstanceId()) : null;

    private void RevealDesktopTask()
    {
        var row = _runningApps;
        var scroll = row.GetParent<ScrollContainer>();
        // The range updates after the container sorts newly shaped button widths.
        GetTree().Connect(SceneTree.SignalName.ProcessFrame, Callable.From(() =>
        {
            if (!Alive(row) || !Alive(scroll)) return;
            var focused = GetViewport().GuiGetFocusOwner();
            var target = focused != null && row.IsAncestorOf(focused) ? focused : ActiveDesktopTask();
            if (Alive(target) && row.IsAncestorOf(target)) scroll.EnsureControlVisible(target);
        }), (uint)GodotObject.ConnectFlags.OneShot);
    }

    private void RefreshDesktopTasks()
    {
        const ulong office = 0;
        var windows = _openPanels.OfType<DragPanel>().Where(Alive).Reverse().ToArray();
        var remaining = _taskButtons.Keys.ToHashSet();
        // Keep a button in its original slot as its window moves up and down the window stack.
        void Task(ulong id, string text, Action act, bool active, Action close)
        {
            remaining.Remove(id);
            if (!_taskButtons.TryGetValue(id, out var b))
            {
                b = WorkspaceUi.ActionButton(text, () =>
                {
                    if (CanUseDeskWindows) act();
                });
                b.CustomMinimumSize = new(96, 30);
                b.GuiInput += input =>
                {
                    if (!CanUseDeskWindows) return;
                    if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Middle })
                    {
                        b.AcceptEvent();
                        close();
                        return;
                    }
                    bool keyboard = UiContextMenu.IsShortcut(input);
                    if (!keyboard && input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right }) return;
                    b.AcceptEvent();
                    var menu = new PopupMenu();
                    b.AddChild(menu);
                    menu.AddItem(b.Text, 0);
                    menu.AddItem(Loc.Tr("menu.close"), 1);
                    menu.IdPressed += choice => { if (CanUseDeskWindows) { if (choice == 0) act(); else close(); } };
                    menu.PopupHide += menu.QueueFree;
                    UiContextMenu.Open(menu, b, keyboard ? b.GetGlobalTransformWithCanvas() * (b.Size / 2) : b.GetViewport().GetMousePosition(), b);
                };
                _runningApps.AddChild(b);
                if (id == office) _runningApps.MoveChild(b, 0);
                _taskButtons.Add(id, b);
            }
            b.Text = b.TooltipText = b.AccessibilityName = text;
            b.AutowrapMode = TextServer.AutowrapMode.Off;
            BusinessButtonColors(b, active ? DeskTeal : DeskSlate, Colors.White);
        }

        if (_files.OfficeOpen)
            Task(office, T("工作室现场", "Studio office"), () => PresentOffice(!_files.OfficeVisible), _files.OfficeVisible, () =>
            {
                _files.OfficeOpen = false;
                PresentOffice(false);
            });
        foreach (var w in windows)
            Task(w.GetInstanceId(), w.GetMeta("desk_page_title", w.Name.ToString()).AsString(), () =>
            {
                if (Alive(w))
                {
                    w.ShowOrRestore();
                    RaiseManagementPanel(w);
                }
            }, !w.IsMinimized && w == _openPanel, () => { if (Alive(w)) CloseManagementPanel(w); });

        bool removedFocus = false;
        foreach (ulong id in remaining)
        {
            var button = _taskButtons[id];
            removedFocus |= button.HasFocus();
            _runningApps.RemoveChild(button);
            button.QueueFree();
            _taskButtons.Remove(id);
        }
        var buttons = _runningApps.GetChildren().OfType<Button>().ToArray();
        int right = _runningApps.IsLayoutRtl() ? -1 : 1;
        for (int i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];
            button.FocusNeighborLeft = button.GetPathTo(buttons[(i - right + buttons.Length) % buttons.Length]);
            button.FocusNeighborRight = button.GetPathTo(buttons[(i + right + buttons.Length) % buttons.Length]);
        }
        if (removedFocus) (ActiveDesktopTask() ?? buttons.FirstOrDefault())?.GrabFocus();
        RevealDesktopTask();
    }

    private bool HandleTaskbarKey(InputEvent input)
    {
        if (input is not InputEventKey { Keycode: Key.F6, Pressed: true, Echo: false,
                CtrlPressed: false, AltPressed: false, MetaPressed: false, ShiftPressed: false } ||
            !CanUseDeskWindows || !Alive(_runningApps) || !_runningApps.IsVisibleInTree()) return false;

        var viewport = GetViewport();
        var focus = viewport.GuiGetFocusOwner();
        if (UiKeyboard.IsTextInput(focus) || focus is OptionButton picker && picker.GetPopup().Visible) return false;
        if (focus != null && _runningApps.IsAncestorOf(focus))
        {
            var window = _openPanels.FirstOrDefault(w => Alive(w) && w.Visible);
            if (Alive(_taskbarReturnFocus) && _taskbarReturnFocus.IsVisibleInTree() &&
                (window == null || window.IsAncestorOf(_taskbarReturnFocus))) _taskbarReturnFocus.GrabFocus();
            else if (window?.FindChild("WindowClose", owned: false) is Control close) close.GrabFocus();
            else focus.ReleaseFocus();
            _taskbarReturnFocus = null;
        }
        else
        {
            var task = ActiveDesktopTask() ?? _runningApps.GetChildren().OfType<Button>().FirstOrDefault();
            if (task == null) return false;
            _taskbarReturnFocus = focus;
            task.GrabFocus();
        }
        viewport.SetInputAsHandled();
        return true;
    }

    private void OpenStartMenu()
    {
        if (!CanUseDeskWindows)
            return;
        var p = MakeWorkspaceWindow(T("开始", "Start"), new(440, 505), new(315, 250));
        var body = WorkspaceUi.Body(p);
        var search = new LineEdit
        {
            PlaceholderText = EraShowsApp("bank") ? T("搜索功能，例如：借钱", "Search apps, e.g. loan") : T("搜索应用", "Search apps")
        };
        StyleBusinessInput(search);
        body.AddChild(search);
        var sc = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        body.AddChild(sc);
        var list = WorkspaceUi.Stack(3);
        list.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        sc.AddChild(list);
        void Result(string id, string name, string symbol, string location = null)
        {
            var button = WorkspaceUi.ActionButton(name, () =>
            {
                CloseManagementPanel(p);
                OpenFile(id);
            });
            if (id == "app:market_advisor") button.Name = "StartMarketAdvisor";
            var tech = FileTechnology(id);
            button.Icon = FileIcon(symbol, tech.Locked);
            button.SetDragForwarding(Callable.From<Vector2, Variant>(_ =>
            {
                button.SetDragPreview(FileDragPreview(button.Icon, 1));
                Callable.From(() => { if (Alive(p)) CloseManagementPanel(p); }).CallDeferred();
                return StudioFileDrag.Shortcut(id);
            }), default, default);
            button.AddThemeConstantOverride("icon_max_width", 22);
            button.Alignment = Loc.IsRTL ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            button.ClipText = true;
            button.TooltipText = location == null ? name : $"{name}\n{location}";
            if (tech.Detail != null) button.TooltipText += "\n" + tech.Detail;
            button.AccessibilityName = name;
            button.AccessibilityDescription = button.TooltipText;
            if (location != null) button.Text = $"{name}  ·  {location}";
            if (tech.Locked) button.Text += " · " + TopologyText("requires", tech.Title);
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
            foreach (var a in _deskApps.Values.Where(AppDisclosed))
            {
                string words = a.DisplayName + " " + a.Zh + " " + a.En + (a.Id == "bank" ? " 贷款 借钱 credit loan borrow" : a.Id == "earnings" ? " 怎么赚钱 make money" : "");
                if (Match(words))
                    Result("app:" + a.Id, a.DisplayName, a.Icon);
            }

            if (search.Text.Trim().Length == 0)
                return;
            var matches = _files.Items.Where(e => e.Kind != "link" && !_files.Inside(e.Id, "trash") && VisibleFile(e.Id) && Match(FileName(e.Id)))
                .ToLookup(e => FileName(e.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var group in matches)
                foreach (var item in group)
                    Result(item.Id, group.Key, Symbol(item.Id), group.Count() > 1 ? _files.Path(item.Parent) : null);
            foreach (var product in StudioProducts().Where(p => Match(p.Name)))
                Result(product.Id, product.Name, Symbol(product.Id));
        }

        if (HasIndustryCampaign)
        {
            var toggle = new CheckButton { Text = Loc.Tr("industry.era.full"), ButtonPressed = _files.FullIndustryDesktop };
            Theme.StyleToggle(toggle);
            body.AddChild(toggle);
            toggle.Toggled += enabled => { _files.FullIndustryDesktop = enabled; RefreshGarageDesktop(); };
        }
        _refreshGarageSearch += Render;
        p.TreeExiting += () => _refreshGarageSearch -= Render;
        search.TextChanged += _ => Render();
        Render();
        search.GrabFocus();
    }
}
