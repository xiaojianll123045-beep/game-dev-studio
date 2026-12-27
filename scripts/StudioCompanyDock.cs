using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private ScrollContainer _normalShelf,_dockList;
    private HoverHintText _companyStatus;
    private void RefreshCommandShelf()
    {
        if (!Alive(_normalShelf)) return;
        WorkspaceUi.Clear(_normalShelf);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 16);
        _normalShelf.AddChild(row);

        // Sort only the shelf. Keep desktop order within each group, including custom links.
        static int GroupOrder(string target) => target switch
        {
            "app:dev" => 0,
            "app:tasks" or "app:work" => 1,
            "app:teams" or "app:staff" => 2,
            "desk-market" or "app:contracts" or "app:bank" or "app:finance" or "app:business" => 3,
            _ => 4
        };
        var groups = _files.Children("desktop").Where(VisibleFile)
            .Select(id => (Id: id, Target: DisplayTarget(id)))
            .GroupBy(item => GroupOrder(item.Target)).OrderBy(group => group.Key);
        foreach (var group in groups)
        {
            var buttons = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
            buttons.AddThemeConstantOverride("separation", 5);
            row.AddChild(buttons);
            foreach (var (id, target) in group)
            {
                var b = WorkspaceUi.ActionButton("", () => OpenFile(id));
                b.Name = "Launch_" + id;
                b.Text = b.AccessibilityName = FileName(id);
                b.TooltipText = target switch
                {
                    "app:dev" => Loc.Tr("devmenu.new_project_desc"),
                    "app:teams" => Loc.Tr("tut.window.teams.body").Split('。')[0],
                    "app:contracts" => Loc.Tr("tut.window.contracts.body").Split('。')[0],
                    _ => Loc.TrF("campus_build.browse_actions", b.Text)
                };
                b.Icon = FileIcon(Symbol(id));
                if (target == "app:dev") BusinessButtonColors(b, DeskTeal, Colors.White);
                else StyleSpatialButton(b);
                buttons.AddChild(b);
                HudHint(b);
                if (target != "app:dev") continue;
                var types = WorkspaceUi.ActionButton(StoreClockText.Current.Type, () =>
                {
                    if (!CanUseDeskWindows) return;
                    _openPopup?.Close();
                    _openPopup = new DevMenu(this);
                    _openPopup.Show();
                });
                types.Name = "ChooseDevelopmentType";
                types.Icon = FileIcon("tools");
                types.TooltipText = Loc.TrF("campus_build.browse_actions", StoreClockText.Current.Type) + " " + Loc.Tr("devmenu.new_project_desc");
                StyleSpatialButton(types);
                buttons.AddChild(types);
                HudHint(types);
            }
        }
    }

    private PanelContainer _commandPanel;
    private Label _dockHeading,_dockHint;
    private bool _dockFiles;
    private int _dockPane;
    private string DockTitle(int pane)=>pane switch{1=>T("工作室工具","Studio tools"),2=>T("我的文档","Documents"),_=>T("经营中心","Business center")};
    private void SetCompanyPane(int pane){
        if(!Alive(_commandPanel))return;
        _dockPane=pane;_dockFiles=pane==2;_commandPanel.Visible=pane!=0;_dockList.Visible=pane is 1 or 2;_industryBoard.Visible=pane==3;
        _dockHeading.Text=DockTitle(pane);_dockHint.Text="";LayoutDesktopIcons();
    }
    private Action _refitActiveNotice;
    private HoverHintText _railStatus;
    private float _taskCaptionWidth;
    private (bool Build, int Floor, string Title, string Detail, string Hint)? _railHintState;
    private void UpdateRailStatus()
    {
        if (!Alive(_railStatus)) return;
        bool build = Alive(spatialOverlay);
        int floor = build ? Math.Max(1, _campusFloor) : 0;
        bool teaching = _tutorialMgr.Active;
        string title = build ? CText("floor") : teaching ? _tutorialMgr.ChapterHeading : _briefTitle.Text;
        string detail = build ? floor.ToString() : teaching ? "" : _briefButton.Text;
        string hint = build ? title : teaching ? Loc.Tr("tut.active_tip") : _briefNote.Text;
        var state = (build, floor, title, detail, hint);
        if (_railHintState != state)
        {
            _railHintState = state;
            _railStatus.Text = string.IsNullOrEmpty(detail) ? title : title + "   ·   " + detail;
            _railStatus.SetHint(_railStatus.Text + "\n" + hint);
            _taskCaptionWidth = DeskTextWidth(_railStatus, _railStatus.Text) + 26;
            if (build) _railStatus.Size = new(_taskCaptionWidth, 28);
            else _railStatus.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        }
        if (build || !Alive(_normalShelf)) return;
        // Use the resolved rect: the horizontal scrollbar can increase the minimum height.
        var shelf = _normalShelf.GetRect();
        float width = Math.Min(shelf.Size.X, _taskCaptionWidth);
        if (Alive(_executiveBrief))
        {
            float available = shelf.Size.X;
            bool stacked = available < 560;
            float briefWidth = stacked ? available : Math.Min(450, available * .56f);
            if (!stacked) width = Math.Min(width, available - briefWidth - 8);
            float bottom = shelf.Position.Y - 6;
            if (stacked) bottom -= Math.Max(28, _railStatus.GetCombinedMinimumSize().Y) + 4;
            var size = new Vector2(briefWidth, Math.Max(32, _executiveBrief.GetCombinedMinimumSize().Y));
            var pos = new Vector2(shelf.Position.X + (stacked ? 0 : width + 8), bottom - size.Y);
            if (_executiveBrief.Size != size) _executiveBrief.Size = size;
            if (_executiveBrief.Position != pos) _executiveBrief.Position = pos;
        }
        float height = Math.Max(28, _railStatus.GetCombinedMinimumSize().Y);
        if (_railStatus.Size != new Vector2(width, height)) _railStatus.Size = new(width, height);
        var position = new Vector2(shelf.Position.X, shelf.Position.Y - _railStatus.Size.Y - 6);
        if (_railStatus.Position != position) _railStatus.Position = position;
    }
    private void SwitchCompanyRail(bool build)
    {
        _refitActiveNotice?.Invoke();
        var rail = _desktopBar?.GetNodeOrNull<VBoxContainer>("CompanyRail");
        if (rail == null) return;
        foreach (var b in rail.GetChildren().OfType<Button>())
        {
            string id = b.Name.ToString();
            b.Visible = build ? id is "BuildRotate" or "BuildView" : id is not ("BuildRotate" or "BuildView" or "MainClock");
            if (id != "MainClock") b.CustomMinimumSize = build && id == "BuildMode" ? new(48, 52) : new(42, 32);
            if (id == "BuildMode") b.Text = build ? Loc.Tr("ui.close") : T("建造模式", "Build mode");
        }
    }
    private void BuildCompanyDock(ScrollContainer list){
        BindStudioScene();
        _dockList=list;
        var rail=new VBoxContainer{Name="CompanyRail"};_desktopBar.AddChild(rail);rail.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);rail.GrowVertical=Control.GrowDirection.Begin;rail.OffsetLeft=6;rail.OffsetTop=-10;rail.OffsetBottom=-8;
        foreach(int i in new[]{3,2,1}){var b=WorkspaceUi.ActionButton("",()=>SetCompanyPane(_dockPane==i?0:i));b.Name="CompanyGroup"+i;b.Icon=FileIcon(i==1?"tools":i==2?"folder":"market");b.CustomMinimumSize=new(46,42);b.Text=b.AccessibilityName=DockTitle(i);b.TooltipText=Loc.TrF("campus_build.browse_actions",b.Text);StyleSpatialButton(b);rail.AddChild(b);HudHint(b,true);}
        void Rail(string id,string caption,string icon,Action action){var b=WorkspaceUi.ActionButton("",action);b.Name=id;b.Icon=FileIcon(icon);b.Text=b.AccessibilityName=caption;b.TooltipText=!HasIndustryCampaign ? caption : id switch{"BuildMode"=>Loc.Tr("campus_build.place_on_site")+" (Tab)","BuildView"=>Loc.Tr("campus_build.camera")+" → "+Loc.Tr("design.persp_top_down")+" (V)","BuildRotate"=>caption+" (R)",_=>Loc.TrF("campus_build.browse_actions",caption+" · "+Loc.Tr("campus_build.land_and_floor"))};StyleSpatialButton(b);rail.AddChild(b);HudHint(b,true);}
        if (HasIndustryCampaign)
        {
            Rail("CampusPanel",CText("view"),"office",()=>{SetCompanyPane(0);if(_campusToolsCollapsed)OpenCampusTools();else{_campusToolsCollapsed=true;SetCampusToolsVisibility();}});Rail("BuildMode",Loc.Tr("campus_build.spatial")+" (Tab)","tools",ToggleBuildOverlay);
        }
        else
        {
            Rail("CampusPanel", Loc.Tr("desk.nav_room"), "office", () => { SetCompanyPane(0); ShowRoomPanel(); });
            Rail("BuildMode", T("建造模式", "Build mode"), "tools", () => { SetCompanyPane(0); PresentOffice(true); OpenOfficeBuilder(); });
        }
        Rail("MainClock",DeskText("clock_stop"),"project",ToggleStudioClock);
        Rail("BuildRotate",Loc.Tr("campus_build.rotate_device"),"tools",()=>spatialRotate?.Invoke());Rail("BuildView",Loc.Tr("campus_build.camera")+" (V)","office",()=> (_campusView as CampusBuildViewport)?.ToggleCamera());SwitchCompanyRail(false);
        _railHintState = null;
        _railStatus = WorkspaceUi.HintText("", "", 14, WorkspaceUi.Ink);
        _railStatus.Name = "CompanyCurrentTask";
        _railStatus.GuiInput += input =>
        {
            if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } ||
                Alive(spatialOverlay) || !CanUseDeskWindows) return;
            _railStatus.AcceptEvent();
            if (_tutorialMgr.Active) ShowStudioTasks();
            else OpenBriefAction();
        };
        _railStatus.AutowrapMode = TextServer.AutowrapMode.Off;
        _railStatus.ClipText = true;
        _railStatus.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _railStatus.VerticalAlignment = VerticalAlignment.Center;
        _railStatus.HorizontalAlignment = HorizontalAlignment.Center;
        _railStatus.AddThemeStyleboxOverride("normal", Theme.Panel(WorkspaceUi.Paper, WorkspaceUi.Accent, 6, 1));
        _desktopBar.AddChild(_railStatus);
        _normalShelf = new ScrollContainer { Name = "CompanyShelf", FollowFocus = true,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _desktopBar.AddChild(_normalShelf);
        _normalShelf.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        _normalShelf.GrowHorizontal = Control.GrowDirection.End;
        _normalShelf.GrowVertical = Control.GrowDirection.Begin;
        _normalShelf.OffsetRight = -8;
        _normalShelf.OffsetTop = -66;
        _normalShelf.OffsetBottom = -8;
        BuildExecutiveBrief();
        _companyStatus = WorkspaceUi.HintText("", "", 16, WorkspaceUi.Ink);
        _companyStatus.Name = "CompanySummary";
        _companyStatus.AutowrapMode = TextServer.AutowrapMode.Off;
        _companyStatus.ClipText = true;
        _companyStatus.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _companyStatus.HorizontalAlignment = HorizontalAlignment.Center;
        _companyStatus.VerticalAlignment = VerticalAlignment.Center;
        _companyStatus.AddThemeStyleboxOverride("normal", Theme.Panel(WorkspaceUi.Paper, new Color("bda788"), 6, 1));
        _desktopShell.AddChild(_companyStatus);
        _companyStatus.Position = new(8, 8);
        BuildStudioProjectCards(rail);
        if(GlobalSettings.CampusQualityMigrated){GlobalSettings.CampusQualityMigrated=false;GlobalSettings.Save();GD.Print("QUALITY_MIGRATED 2D -> Standard");ShowToast(CText("view"),Loc.Tr("campus_build.quality_migration"),DeskTeal);}
        _commandPanel=new PanelContainer{Name="CompanyDrawer"};_desktopBar.AddChild(_commandPanel);_commandPanel.AddThemeStyleboxOverride("panel",Theme.Panel(WorkspaceUi.Paper,WorkspaceUi.Accent,8,2));
        var stack=WorkspaceUi.Stack(4);_commandPanel.AddChild(stack);var header=new HBoxContainer();stack.AddChild(header);_dockHeading=WorkspaceUi.Title("");_dockHeading.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;header.AddChild(_dockHeading);header.AddChild(WorkspaceUi.ActionButton("×",()=>SetCompanyPane(0)));
        stack.AddChild(list);list.SizeFlagsVertical=Control.SizeFlags.ExpandFill;_industryBoard.Reparent(stack);_industryBoard.SizeFlagsVertical=Control.SizeFlags.ExpandFill;
        _dockHint=WorkspaceUi.Text("",13,WorkspaceUi.Ink);_dockHint.ClipText=true;_dockHint.MaxLinesVisible=1;stack.AddChild(_dockHint);
        var footer=new HBoxContainer();stack.AddChild(footer);footer.AddChild(WorkspaceUi.ActionButton(T("搜索应用","Search apps"),()=>{SetCompanyPane(0);OpenStartMenu();}));var version=WorkspaceUi.Text("v"+ModManager.GameVersion,12,WorkspaceUi.Muted);version.AutowrapMode=TextServer.AutowrapMode.Off;footer.AddChild(version);
        void FitShelf()
        {
            if (!Alive(rail) || !Alive(_normalShelf) || Alive(spatialOverlay)) return;
            // Siblings share local units. A background window must also fit its first layout.
            var size = _desktopShell.Size;
            float inset = Mathf.Ceil(rail.Position.X + Math.Max(rail.Size.X, rail.GetCombinedMinimumSize().X) + 12);
            if (_normalShelf.OffsetLeft != inset) _normalShelf.OffsetLeft = inset;
            float h = Math.Min(440, size.Y * .58f);
            _commandPanel.Position = new(inset, -h - 6);
            _commandPanel.Size = new(Math.Min(370, Math.Max(1, size.X - inset - 8)), h);
            _companyStatus.Size = new(Math.Min(size.X * .30f, DeskTextWidth(_companyStatus, _companyStatus.Text) + 32), 34);
            UpdateRailStatus();
        }
        rail.Resized += FitShelf;
        rail.MinimumSizeChanged += FitShelf;
        _normalShelf.Resized += UpdateRailStatus;
        _desktopBar.Resized += FitShelf;
        _normalShelf.VisibilityChanged += () => Callable.From(FitShelf).CallDeferred();
        Callable.From(FitShelf).CallDeferred();
        SetCompanyPane(0);
    }
}
