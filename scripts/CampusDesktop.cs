using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private CampusView _campusView;
    private bool _campusInspect => true;
    private ScrollContainer _campusDock, _campusIcons;
    private VBoxContainer _campusTools;
    private bool _campusSnap=true;
    private int _campusFloor=1,_campusQuality=-1,_campusMonth=-1,_campusDrawn=-1;
    private string _campusPiece="desk";
    private string _campusRegion="NA", _campusOwner="Studio", _campusTool="inspect",_campusFeedback="";
    private CampusTier ActiveCampusTier => SelectedFloor?.Tier ?? Estate.PreferredTier;
    private CampusUse _campusUse;
    private CampusFacilityAccess _drawnFacilityAccess;
    private bool _campusGallery,_campusNight,_campusGaragePreview;
    private enum CampusShelf { Property, Layout, Blueprints }
    private CampusShelf _campusPage;
    private enum WorkplacePane { Seats, Home, Computers, Land }
    private WorkplacePane _workplacePane;
    private bool _campusViewOptions;
    private int _campusShelf, _campusBridgeTarget;
    private readonly List<CampusPoint> _campusPolygon=new();
    private float _campusAngle,_campusHeight=2.4f;
    private readonly List<Control> _campusFolded=new();
    private static string CText(string key)=>Loc.Tr("campus."+key);
    private CampusFloor SelectedFloor => Estate.Floors.Find(f=>f.Id==_campusFloor);
    private CampusInterior CurrentInterior => Industry.CampusInteriors.GetValueOrDefault(_campusFloor);
    private CampusInterior EditInterior() { if(CurrentInterior==null) Industry.CampusInteriors[_campusFloor]=new(); return CurrentInterior; }
    private void ResetCampusPresentation()
    {
        _leaveSpatialDraft = null;
        spatialOverlay = null;
        spatialExit = spatialRotate = null;
        foreach(var p in _campusFolded) if(Alive(p)) p.Show();
        _campusFolded.Clear(); _campusPolygon.Clear(); _campusGallery=_campusNight=_campusGaragePreview=false; _campusShelf=_campusGalleryLayout=0; _campusQuality=_campusMonth=_campusDrawn=-1;
        _campusFacility=null;
        _browseCampusPresets = false;
        _campusTool="inspect"; _campusPage=CampusShelf.Property; _campusFeedback=""; _campusFloor=1; _campusRegion=HomeRegion;
        locatedSite=null;_campusView=null; _campusTools=null; _campusDock=null;
        _campusToolsToggle=null; _campusToolsCollapsed=false; _campusViewOptions=false; _workplacePane=WorkplacePane.Seats;
    }
    private Button _campusToolsToggle;
    private bool _campusToolsCollapsed;

    private void BuildCampusControls(ScrollContainer icons)
    {
        _campusIcons=icons;
        _roomMgr.LayoutChanged -= CampusChanged; _roomMgr.LayoutChanged += CampusChanged;
        _campusToolsCollapsed=true;
        _campusDock = new ScrollContainer { Name = "CampusConstruction", Theme = UiTheme.Current, Visible = false,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        _wallpaper.AddChild(_campusDock);
        _campusTools = WorkspaceUi.Stack(UiTheme.Metric("gap_tight"));
        _campusDock.AddChild(_campusTools);
        _campusToolsToggle = WorkspaceUi.ActionButton("", () =>
        {
            _campusToolsCollapsed = !_campusToolsCollapsed;
            SetCampusToolsVisibility();
            _campusToolsToggle.GrabFocus();
        });
        _campusToolsToggle.Name = "CampusToolsToggle";
        _campusToolsToggle.Theme = UiTheme.Current;
        _campusToolsToggle.AddThemeColorOverride("icon_normal_color", WorkspaceUi.Ink);
        _wallpaper.AddChild(_campusToolsToggle);
        void FitDock()
        {
            if (!Alive(_campusDock) || !Alive(_campusToolsToggle)) return;
            float width = Mathf.Min(UiTheme.Metric("build_sidebar_width"), _wallpaper.Size.X * .29f);
            float x = Loc.IsRTL ? _wallpaper.Size.X - width - 12 : 12;
            _campusToolsToggle.Position = new Vector2(x, 44);
            _campusToolsToggle.Size = new Vector2(width, _campusToolsToggle.GetCombinedMinimumSize().Y);
            float top = _campusToolsToggle.Position.Y + _campusToolsToggle.Size.Y + UiTheme.Metric("gap_tight");
            _campusDock.Position = new Vector2(x, top);
            _campusDock.Size = new Vector2(width, Mathf.Max(0, _wallpaper.Size.Y - top - 148));
        }
        _campusToolsToggle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _campusToolsToggle.MinimumSizeChanged += () => Callable.From(FitDock).CallDeferred();
        _wallpaper.Resized += FitDock;
        SetCampusToolsVisibility();
        Callable.From(FitDock).CallDeferred();
    }

    private void SetCampusToolsVisibility()
    {
        if (!Alive(_campusToolsToggle) || !Alive(_campusDock)) return;
        _campusToolsToggle.Visible = !_campusToolsCollapsed;
        _campusDock.Visible = _campusInspect && !_campusToolsCollapsed;
        string caption = Loc.Tr(_campusToolsCollapsed ? "interface.build.expand_tools" : "interface.build.collapse_tools");
        _campusToolsToggle.AccessibilityName = caption;
        _campusToolsToggle.SetMeta("selected_piece", _campusPiece);
        _campusToolsToggle.SetMeta("selected_tool", _campusTool);
        _campusToolsToggle.SetMeta("selected_floor", _campusFloor.ToString());
        _campusToolsToggle.SetMeta("selected_category", _campusPage.ToString());
        UiIcons.ForButton(_campusToolsToggle, _campusToolsCollapsed ? "down" : "up", caption);
    }

    private void RefreshCampusPresentation()
    {
        if(!Alive(_campusDock)) return;
        if (_campusQuality != GlobalSettings.CampusQuality ||
            (!Alive(_campusView) && DisplayServer.GetName() != "headless")) {
            if (Alive(_campusView)) _campusView.CancelStudio?.Invoke();
            _campusQuality=GlobalSettings.CampusQuality;
            var previousView=Alive(_campusView) ? _campusView : null;
            if(Alive(_campusView)){ _wallpaper.RemoveChild(_campusView); _campusView.QueueFree(); _campusView=null; }
            if(DisplayServer.GetName()!="headless"){ _campusView=new CampusBuildViewport {Name="CampusViewport", FounderVisualSkin = CampusAvatarSkin.ReadFounder}; _wallpaper.AddChild(_campusView); _wallpaper.MoveChild(_campusView,1);
                if(previousView!=null) _campusView.TakeJourneys(previousView);
                _campusView.CanProcessCameraInput = () => !IsUIPanelOpen &&
                    !(Alive(_managementBackdrop) && _managementBackdrop.IsVisibleInTree());
                _campusView.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); _campusView.SetInspection(_campusInspect);
                _campusView.ComputerPicked=(seat,point)=>OpenComputerContext(_campusView,seat,_campusView.PresentedSite.Floor,point);
                _campusView.StudioBuildConflict = StudioPieceConflict;
                _campusView.StudioPicked = OpenIndoorStudioManagement;
                _campusView.PlanStudios = PlanStudios;
                _campusView.GroundGesture=BuildOnCampus; _campusView.Landmark=OpenCampusWindow; }
            _campusDrawn=-1;
        }
        if(Alive(spatialOverlay))return;
        bool facilityTools = _campusInspect && !_campusGallery && _campusPage is CampusShelf.Layout or CampusShelf.Blueprints;
        var access = facilityTools ? FacilityAccess : default;
        if(_campusDrawn==_campusRevision && _campusMonth==GameMonth && !CampusExhibitsChanged()) {
            if (facilityTools && access != _drawnFacilityAccess) DrawCampusTools();
            _drawnFacilityAccess = access;
            return;
        }
        _drawnFacilityAccess = access;
        if(SelectedFloor==null) _campusFloor=Estate.Floors.FirstOrDefault(f=>f.Region==_campusRegion)?.Id ?? 0;
        if (Alive(_campusView) && (!_campusView.ShowingPlan || locatedSite == null ||
            _campusView.PresentedSite?.Floor != _campusFloor)) {
            locatedSite = null;
            PresentCampusScene();
        }
        _campusMonth=GameMonth; _campusDrawn=_campusRevision;
        if(_campusInspect) DrawCampusTools();
    }
    private CampusProp[] CampusFurniture(CampusFloor floor) => CampusFurniture(floor, floor==null?null:Industry.CampusInteriors.GetValueOrDefault(floor.Id));
    private CampusProp[] CampusFurniture(CampusFloor floor,CampusInterior style) =>
        GenerateCampusFurniture(floor,style,floor?.Id==1?_roomMgr.CampusGaragePlacements():[])
            .Select(piece=>BindComputer(piece,floor?.Id??0)).ToArray();
    private static CampusProp[] GenerateCampusFurniture(CampusFloor floor,CampusInterior style,IEnumerable<CampusProp> garage)
    {
        var items = new List<CampusProp>(garage);
        if (floor == null) return items.ToArray();
        style = RoomLayout(floor, style);
        if (style.MovedFurniture.Count > 0) {
            var saved = style.MovedFurniture.ToDictionary(CampusPieces.Slot, StringComparer.Ordinal);
            for (int i = 0; i < items.Count; i++)
                if (saved.TryGetValue(items[i].Kind, out var moved)) items[i] = CampusPieces.Restore(items[i], moved);
        }
        foreach (var room in style.GeneratedRooms) items.AddRange(room.Pieces);
        return items.ToArray();
    }
    private CampusRenderSnapshot CampusSnapshot()
    {
        var floor=SelectedFloor; var interior=CurrentInterior;
        bool garagePreview=_campusInspect && _campusGaragePreview && !InStarterGarage && StarterGarageTitle!=null;
        bool renderGarage=garagePreview || InStarterGarage && (!_campusInspect || floor?.Id is null or 1);
        bool Here(EmpireKind k)=>Empire.Find(k)?.Hubs.Contains(_campusRegion)==true;
        string[] trophies=_campusGallery ? CampusExhibitIds() : [];
        _campusExhibitCount=trophies.Length;
        _campusShelf=Math.Clamp(_campusShelf,0,Math.Max(0,(_campusExhibitCount-1)/CampusShelfSize));
        var blocks = CampusBuildingsIn(_campusRegion);
        var buildingOf = blocks.SelectMany((block,index) => block.FloorIds.Select(id => (id,index))).ToDictionary(p => p.id,p => p.index);
        var passages = Estate.Bridges.Where(b => buildingOf.ContainsKey(b.From) && buildingOf.ContainsKey(b.To))
            .Select(b => new CampusPassage(buildingOf[b.From],buildingOf[b.To])).ToArray();
        var industrial = CampusIndustrialSignals(_campusRegion);
        var studios = garagePreview || _campusGallery ? null : GetStudioFloorSnapshot(floor?.Id ?? 1);
        var workforce = CampusFloorPopulation(floor, studios);
        int rigor=floor!=null && CampusDivision(floor.Division) is {} unit ? unit.Rigor:LeadershipAxes(IndustryDepartment.Production).Rigor switch {>=75=>2,<35=>0,_=>1};
        return new CampusRenderSnapshot(IndustryYear, floor == null ? IndustryYear : CalendarYearAt(floor.Opened),
            garagePreview ? [] : workforce.Named, !garagePreview && floor != null && CampusShock(floor.Division), garagePreview ? 0 : workforce.Staff, buildingOf.Count,
            industrial.Fab, industrial.Cloud, Here(EmpireKind.ArchitectureLab) || Here(EmpireKind.Hardware),
            Estate.HeritageFloor > 0 && buildingOf.ContainsKey(Estate.HeritageFloor), industrial.Alert, industrial.Idle, industrial.Plant.GridBlocked,
            floor?.Id ?? 0, floor?.Rooms.Select(x => x.Room with { Outline = x.Room.Outline?.ToArray() }).ToArray() ?? [],
            garagePreview ? [] : CampusFurniture(floor,interior), (interior?.Props.AsEnumerable() ?? Enumerable.Empty<CampusProp>()).Concat(!garagePreview && floor?.Id==1 ? _roomMgr.OfficeRugs() : Enumerable.Empty<CampusProp>()).ToArray(), interior?.Walls.ToArray() ?? [], interior?.Facade ?? "era",
            trophies.Skip(_campusShelf * CampusShelfSize).Take(CampusShelfSize).ToArray(), _campusInspect && _campusGallery,
            _campusGallery ? CampusGalleryInterior(floor)?.GalleryProps.ToArray() ?? [] : [], _campusNight, interior?.WarmLight == true, blocks, rigor, passages) {
            Studios=studios, StudioPaths=StudioPaths3D(studios),
            GarageSurvey=renderGarage ? GarageSurvey(StarterGarageTitle, !garagePreview) : null,
            Survey=BindSurveyComputers(SurveyView(floor),floor?.Id??0), Corridors=floor?.Corridors.ToArray()??[], Plant = industrial.Plant, SeniorShare = workforce.SeniorShare, Leaving = workforce.Leaving,
            Climate = ClimateAppearance(floor,_campusRegion), LegacyRetrofit = LegacyRetrofit(floor),
            Construction = CampusConstructionDisplay(_campusRegion), StarterGarage = renderGarage, ExpansionPurchased = _roomMgr.StudioExpansionPurchased,
            CompanyHeadcount = _empMgr.Employees.Count + Empire.Divisions.Sum(d => d.Staff)
        };
    }
    private void OpenCampusTools(){_campusToolsCollapsed=false;DrawCampusTools();SetCampusToolsVisibility();}
    private static HFlowContainer CampusActions(Container parent)
    {
        var row = WorkspaceUi.Actions();
        row.AddThemeConstantOverride("h_separation", UiTheme.Metric("section_gap"));
        row.AddThemeConstantOverride("v_separation", UiTheme.Metric("gap_tight"));
        parent.AddChild(row);
        return row;
    }

    private static HBoxContainer CampusFields(Container parent)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", UiTheme.Metric("section_gap"));
        parent.AddChild(row);
        return row;
    }

    private static OptionButton CampusChoice(Container parent, string[] labels, int selected, Action<int> change, string name = null)
    {
        var option = new OptionButton { FitToLongestItem = false, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        if (name != null) option.Name = name;
        Theme.StyleOptionButton(option);
        for (int i = 0; i < labels.Length; i++) option.AddItem(labels[i], i);
        option.Select(Math.Max(0, selected));
        option.ItemSelected += i => change((int)i);
        if (parent is HFlowContainer) option.CustomMinimumSize = new(144, 0);
        parent.AddChild(option);
        return option;
    }

    private static Button CampusAction(Container parent, string caption, Action run, bool enabled = true)
    {
        var button = WorkspaceUi.ActionButton(caption, run);
        button.Disabled = !enabled;
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        parent.AddChild(button);
        if (parent is HFlowContainer)
        {
            var width = UiTheme.Body.GetStringSize(caption, fontSize: UiTheme.Size("body")).X;
            width += button.GetThemeStylebox("normal").GetMinimumSize().X;
            button.CustomMinimumSize = new(Mathf.Min(Mathf.Ceil(width), 192), button.CustomMinimumSize.Y);
        }
        return button;
    }

    private void AddConstructionPropertyEntries(Container parent, string region = null)
    {
        region ??= _campusRegion;
        foreach(var plot in Estate.Sites(region).Where(s=>s.Layout!=null)){var target=plot;CampusAction(parent,Loc.Tr("campus_build.field.lot")+" #"+plot.Id,()=>{LocateBuildSite(target);_campusToolsCollapsed=true;SetCampusToolsVisibility();}).Name="LocateLot"+plot.Id;}
        var row = CampusActions(parent);
        if ((InStarterGarage || StarterGarageTitle != null) && region == HomeRegion)
            CampusAction(row, Loc.Tr("campus_build.spatial"), () => {
                if (_campusInspect && !InStarterGarage) { _campusGaragePreview=true; CampusChanged(); }
                OpenSpatialDesk(EnsureStarterGarageTitle());
            }).Name = "CampusGarageConstruction";
        CampusAction(row, Loc.Tr("campus_build.action.buy_land"), () => OpenConstructionDesk(region, InStarterGarage ? "Studio" : _campusOwner, ActiveCampusTier)).Name = "CampusBuyVacantLand";
    }

    private void DrawCampusTools()
    {
        if(!Alive(_campusTools))return;
        var focus = _campusTools.GetViewport().GuiGetFocusOwner();
        string focusName = focus != null && _campusTools.IsAncestorOf(focus) && focus.Name.ToString().StartsWith("Campus", StringComparison.Ordinal)
            ? focus.Name.ToString() : null;
        WorkspaceUi.Clear(_campusTools);
        if (focusName != null) Callable.From(() => {
            if (Alive(_campusTools) && _campusTools.IsVisibleInTree() && _campusTools.GetViewport().GuiGetFocusOwner() == null &&
                _campusTools.FindChild(focusName, true, false) is Control replacement && replacement.IsVisibleInTree()) replacement.GrabFocus();
        }).CallDeferred();
        _campusDock.Theme = UiTheme.Current;
        SetCampusToolsVisibility();
        int inset = UiTheme.Metric("pad_input_x");
        bool viewingPlan = Alive(_campusView) && _campusView.ShowingPlan;
        void ReturnToCampus()
        {
            locatedSite = null;
            CampusChanged();
        }
        if (InStarterGarage)
        {
            _campusTool = "inspect";
            if (Alive(_campusView)) _campusView.Editing = false;
            var offer = StudioSurfaces.Section(_campusTools, WorkspaceUi.Paper, inset, UiTheme.Color("rule"));
            AddConstructionPropertyEntries(offer);
            AddStudioChoices(offer);
            var built = Estate.Floors.Where(f=>f.Region==HomeRegion && (f.Id==1 || f.TitleId>0)).ToArray();
            if (built.Length>1 || viewingPlan && built.Length>0) CampusChoice(offer,built.Select(f=>f.Id==1?Loc.Tr("campus_build.garage.renovate"):CText("floor")+" "+f.Id).ToArray(),
                Array.FindIndex(built,f=>f.Id==_campusFloor),i=>{_campusFloor=built[i].Id;ReturnToCampus();}).AllowReselect = viewingPlan;
            CampusAction(offer, Loc.Tr("campus_build.garage.view_office"), ShowRoomPanel).Name = "CampusGarageOffer";
            return;
        }
        var header = StudioSurfaces.Section(_campusTools, UiTheme.Color("well"), inset, UiTheme.Color("rule"));
        var location = CampusFields(header);
        var mode = CampusFields(header);
        var body = StudioSurfaces.Section(_campusTools, WorkspaceUi.Paper, inset, UiTheme.Color("rule"));
        if (_campusPage == CampusShelf.Property) AddConstructionPropertyEntries(body);
        void Choose(Container row, string[] labels, int index, Action<int> act, string name = null) => CampusChoice(row, labels, index, act, name);
        void Button(Container row, string label, Action act, bool enabled = true) => CampusAction(row, label, act, enabled);
        var regions=OpeningRegionalRules.Regions.ToArray();
        CampusChoice(location,regions.Select(r=>CampusRegionName(r.Id)).ToArray(),Array.FindIndex(regions,r=>r.Id==_campusRegion),i=>{_campusGaragePreview=false;_campusPolygon.Clear();_campusRegion=regions[i].Id;_campusFloor=Estate.Floors.Find(f=>f.Region==_campusRegion)?.Id??0;ReturnToCampus();},"CampusRegion").SizeFlagsStretchRatio = .72f;
        var floors=Estate.Floors.Where(f=>f.Region==_campusRegion).ToArray();
        if(floors.Length>0) CampusChoice(location,floors.Select(f=>CText("floor")+" "+f.Id+" · "+CampusOwnerName(f.Division)).ToArray(),Array.FindIndex(floors,f=>f.Id==_campusFloor),i=>{_campusGaragePreview=false;_campusPolygon.Clear();_campusFloor=floors[i].Id;ReturnToCampus();},"CampusFloor").AllowReselect = viewingPlan;
        if (!_campusGallery) Choose(mode, Enum.GetValues<CampusTier>().Select(k => CText(k.ToString())).ToArray(), (int)ActiveCampusTier,
            i => ConfirmCampusManagement((CampusTier)i, () => ApplyTier(i)), "CampusTier");
        void ApplyTier(int i) {
            Estate.PreferredTier = (CampusTier)i;
            if (SelectedFloor != null)
            {
                SelectedFloor.Tier = (CampusTier)i;
                if (SelectedFloor.TitleId > 0)
                {
                    var site = Estate.Sites().First(s => s.Id == SelectedFloor.TitleId);
                    site.Tier = i;
                    foreach (var level in Estate.Floors.Where(l => l.TitleId == site.Id)) level.Tier = (CampusTier)i;
                }
            }
            _campusPolygon.Clear();
            _campusTool = i == 0 ? "place" : i == 1 ? "zone" : "inspect";
            _campusPage = i == 3 ? CampusShelf.Property : i == 2 ? CampusShelf.Blueprints : CampusShelf.Layout;
            if ((CampusTier)i == CampusTier.AUTO_ARCHITECT) _workplacePane = WorkplacePane.Land;
            CampusChanged();
        }
        var f=SelectedFloor;
        if (!_campusGallery) AddStudioChoices(body);
        var viewActions = CampusActions(header);
        viewActions.Visible = _campusViewOptions;
        if (HasIndustryCampaign) Button(viewActions, H("title"), () => OpenClimateDesk(f?.Id ?? 1));
        if (Alive(_campusView))
        {
            var daylight = CampusAction(viewActions, _campusNight ? "☀" : "☾", () => { _campusNight = !_campusNight; CampusChanged(); });
            daylight.AccessibilityName = daylight.TooltipText = Loc.Tr("tech.daynight");
            if (f != null)
            {
                var gallery = CampusAction(mode, CText(_campusGallery ? "floor" : "gallery"), () => {
                    _campusGallery = !_campusGallery; _campusTool = "inspect"; ReturnToCampus();
                });
                gallery.Name = "CampusGallery";
                gallery.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            }
        }
        if (viewActions.GetChildCount() > 0)
        {
            var views = new Button { Name = "CampusViewOptions", ToggleMode = true, ButtonPressed = _campusViewOptions };
            views.AccessibilityName = views.TooltipText = string.Join(" · ", viewActions.GetChildren().OfType<Button>()
                .Select(b => string.IsNullOrEmpty(b.AccessibilityName) ? b.Text : b.AccessibilityName));
            views.AddThemeColorOverride("icon_normal_color", WorkspaceUi.Ink);
            mode.AddChild(views);
            void ShowViewOptions(bool open)
            {
                _campusViewOptions = viewActions.Visible = open;
                UiIcons.ForButton(views, open ? "up" : "down");
            }
            ShowViewOptions(_campusViewOptions);
            views.Toggled += ShowViewOptions;
        }
        if(_campusGallery && Alive(_campusView) && f!=null){
            var gallery=WorkspaceUi.Actions();body.AddChild(gallery);
            AddCampusGalleryLayouts(gallery,f);
            string[] choices=["inspect",..CampusPieces.Gallery,"move","remove"];
            Choose(gallery,choices.Select(CText).ToArray(),Array.IndexOf(choices,_campusTool),i=>{_campusTool=choices[i];CampusChanged();});
            Button(gallery,"◀",()=>{_campusShelf--;CampusChanged();},_campusShelf>0);
            Button(gallery,"▶",()=>{_campusShelf++;CampusChanged();},_campusShelf+1<(_campusExhibitCount+CampusShelfSize-1)/CampusShelfSize);
            AddCampusAngle(gallery);
            if(_campusFeedback.Length>0)body.AddChild(WorkspaceUi.Text(_campusFeedback,14,WorkspaceUi.Muted));
            _campusView.Editing=_campusTool!="inspect";return;
        }
        bool manual=f!=null && f.Division!=CampusEstate.Vacant;
        if(!manual)_campusPage=CampusShelf.Property;
        if(manual){
            var tabs=WorkspaceUi.Actions();body.AddChild(tabs);
            foreach(var (page,key) in new[]{(CampusShelf.Property,"floor"),(CampusShelf.Layout,"zone"),(CampusShelf.Blueprints,"BLUEPRINT_SNAP")}){
                var tab=WorkspaceUi.ActionButton(CText(key),()=>{_campusPage=page;_campusTool="inspect";_campusPolygon.Clear();DrawCampusTools();});
                tab.Name = "CampusShelf_" + page;
                tabs.AddChild(tab);StudioSurfaces.ButtonSkin(tab,page==_campusPage);
            }
        }
        if (f?.TitleId > 0) {
            AddTitledFloorTools(body, f);
            if (ActiveCampusTier == CampusTier.AUTO_ARCHITECT) AddManagedCampusTools(body, f);
            if (_campusPage == CampusShelf.Property) AddCampusPresetBrowser(body, null, true, Button);
            if (_campusPage == CampusShelf.Blueprints && manual) AddCampusPresetBrowser(body, f, false, Button);
            if (Alive(_campusView)) _campusView.Editing = false;
            return;
        }
        if(f!=null){
            var stats=WorkplaceSiteStats(WorkplaceCampus(f));
            var occupancy = WorkspaceUi.Text(Loc.TrF("industry.desktop.seats", CampusStaffAt(WorkplaceCampus(f)), stats.Seats), UiTheme.Size("action"));
            body.AddChild(occupancy);
            var summary = CampusActions(body);
            foreach (var caption in new[] { $"{CText("rent")}  ¥{f.MonthlyRent(CR,GameMonth):N0}", $"NAV  ¥{f.RealEstateNav(CR,GameMonth):N0}" })
            {
                var label = WorkspaceUi.Text(caption, UiTheme.Size("caption"), WorkspaceUi.Muted);
                label.AutowrapMode = TextServer.AutowrapMode.Off;
                summary.AddChild(label);
            }
        }
        double index=CampusLandIndex(_campusRegion);
        if (_campusPage == CampusShelf.Property)
        {
            if (_workplace != null) DrawWorkplacePaneSelector(body);
            if (_workplace != null && _workplacePane != WorkplacePane.Land) DrawWorkplaceDesk(body);
            else
            {
                var land=WorkspaceUi.Actions();body.AddChild(land);
                string[] owners=new[]{"Studio"}.Concat(Empire.Divisions.Select(CampusOwner)).ToArray();
                if(!owners.Contains(_campusOwner)) _campusOwner=owners[0];
                Choose(land,owners.Select(CampusOwnerName).ToArray(),Array.IndexOf(owners,_campusOwner),i=>{_campusOwner=owners[i];CampusChanged();});
                double area=CR.FloorWidth*CR.FloorDepth;
                void Open(bool owned){var floor=Estate.Open(CR,_campusRegion,_campusOwner,GameMonth,index,owned,PayCampus);if(floor!=null){_campusFloor=floor.Id;CampusChanged();}}
                if(f?.Tier==CampusTier.AUTO_ARCHITECT && f.Division!=CampusEstate.Vacant) {
                    int crew=CampusStaff(f.Division,f.Region);
                    int desks=f.Division=="Studio" && f.Region==HomeRegion?_roomMgr.PhysicalDeskCount:0;
                    int Seats()=>Estate.Evaluate(CR,f.Division,crew,desks,f.Region,facilityAccess:FacilityAccess).Seats;
                    Button(land,CText("AUTO_ARCHITECT"),()=>{
                        int before=Seats();SupplyCampusSeats(f.Division,f.Region,crew,desks);Feedback(Seats()>before);
                    },crew>Seats()*CR.AutoOccupancy);
                }
                Button(land,CText("lease")+$" ¥{area*CR.LeasePerArea*index:N0}",()=>Open(false));
                if(f?.Owned==true){
                    var peers=floors.Where(p=>Estate.CanLink(f,p)).ToArray();
                    if(peers.Length>0){var links=WorkspaceUi.Actions();body.AddChild(links);
                        int pos=Math.Max(0,Array.FindIndex(peers,p=>p.Id==_campusBridgeTarget));_campusBridgeTarget=peers[pos].Id;
                        Choose(links,peers.Select(p=>CText("floor")+" "+p.Id+" · "+CampusOwnerName(p.Division)).ToArray(),pos,i=>_campusBridgeTarget=peers[i].Id);
                        double price=CR.BridgeArea*CR.FitoutPerArea*index;
                        Button(links,CText("bridge")+$" ¥{price:N0}",()=>Feedback(Estate.Connect(CR,f,Estate.Floors.Find(p=>p.Id==_campusBridgeTarget),GameMonth,index,PayCampus)),GovernanceCash>=price);}

                    double storeyCost=area*CR.ShellPerArea*index;
                    Button(land,"+ "+CText("floor")+$" ¥{storeyCost:N0}",()=>{var added=Estate.Open(CR,f.Region,_campusOwner,GameMonth,index,true,PayCampus,f);if(added!=null){_campusFloor=added.Id;CampusChanged();}},GovernanceCash>=storeyCost);
                    Button(land,CText("sell")+$" ¥{Estate.SaleQuote(CR,f,GameMonth,CampusDistress):N0}",()=>{double proceeds=Estate.Sell(CR,f,GameMonth,CampusDistress);if(proceeds>0){ReceiveDivisionCash(proceeds,"division_sale");CampusChanged();}});
                    if(CanBuildCampusHeritage(f))Button(land,CText("heritage")+$" ¥{CR.LandmarkCost:N0}",()=>Feedback(BuildCampusHeritage(f)),GovernanceCash>=CR.LandmarkCost); }
                else if(f!=null && f.Id!=1 && !f.Leaseback) Button(land,CText("return"),()=>{if(Estate.ReturnLease(f,GameMonth)){Industry.CampusInteriors.Remove(f.Id);_campusFloor=0;CampusChanged();}},Estate.CanReturnLease(f,GameMonth));
                AddCampusPresetBrowser(body, null, true, Button);
            }
        }
        if (_campusPage == CampusShelf.Blueprints && manual) {
            var blueprints = WorkspaceUi.Actions(); body.AddChild(blueprints);
            AddCampusBlueprints(blueprints, f, Button);
            AddCampusPresetBrowser(body, f, false, Button);
        }
        if(_campusPage==CampusShelf.Layout && manual){
            var settings = CampusFields(body);
            var tools = CampusFields(body);
            Choose(settings,Enum.GetValues<CampusUse>().Select(u=>CText(u.ToString())).ToArray(),(int)_campusUse,i=>{if(_campusUse!=(CampusUse)i)_campusFacility=null;_campusUse=(CampusUse)i;_campusTool="zone";CampusChanged();});
            AddCampusFacilityPicker(settings);
            var facility = settings.GetNode<OptionButton>("CampusFacilityPicker");
            facility.CustomMinimumSize = Vector2.Zero;
            facility.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            facility.SizeFlagsStretchRatio = 1.4f;
            facility.ClipText = false;
            facility.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            var toolIds=ActiveCampusTier is CampusTier.ARCHITECT_FREEFORM or CampusTier.AUTO_ARCHITECT ? new[]{"inspect","zone","polygon","desk","corridor","wall","curve","place","replace","move","remove"} : new[]{"inspect","zone","polygon"};
            Choose(tools,toolIds.Select(CText).ToArray(),Array.IndexOf(toolIds,_campusTool),i=>{_campusTool=toolIds[i];if(_campusTool=="desk" && _campusUse!=CampusUse.Office){_campusUse=CampusUse.Office;_campusFacility=null;}CampusChanged();},"CampusLayoutTool");
            if(_campusTool is "place" or "replace")
                Choose(tools,CampusPieces.Office.Select(CText).ToArray(),Array.IndexOf(CampusPieces.Office,_campusPiece),i=>{_campusPiece=CampusPieces.Office[i];SetCampusToolsVisibility();},"CampusPiece");
            var edits = CampusActions(body);
            if(_campusTool=="polygon") {
                Button(edits,"✓ ("+_campusPolygon.Count+")",()=>CommitCampusPolygon(f),_campusPolygon.Count>=3);
                Button(edits,"↶",()=>{_campusPolygon.Clear();CampusChanged();});
            }
            Button(edits,CText("snap")+(_campusSnap?" ✓":""),()=>{_campusSnap=!_campusSnap;DrawCampusTools();});
            if(_campusTool is "place" or "replace" or "move")AddCampusAngle(edits);
            Button(edits,$"↕ {_campusHeight:F1} m",()=>{_campusHeight=_campusHeight>=5?1.8f:_campusHeight+.6f;DrawCampusTools();});
            Button(edits,"☀ / ☼",()=>{var c=EditInterior();c.WarmLight=!c.WarmLight;CampusChanged();});
            AddLegacyRetrofitTools(body, f);
            Button(edits,CText("template"),()=>InstallStandard(f));

        }
        bool pickingRoom=manual && _campusPage==CampusShelf.Blueprints && _blueprintScope==0;
        bool editing=manual && _campusPage==CampusShelf.Layout && _campusTool!="inspect";
        if(_campusView!=null)_campusView.Editing=editing || pickingRoom;
        StudioSurfaces.Rule(body,UiTheme.Color("rule"));
        body.AddChild(WorkspaceUi.Text(_campusFeedback.Length>0?_campusFeedback:CText(_campusQuality==0?"2dhint":pickingRoom?"selectroom":editing?"draw":"orbit"),UiTheme.Size("body"),WorkspaceUi.Muted));
    }
    private void AddCampusAngle(Container row)
    {
        var angle=new SpinBox {MinValue=0, MaxValue=360, Step=.01, Value=_campusAngle, Suffix="°", CustomMinimumSize=new(110,0)};
        angle.GetLineEdit().SelectAllOnFocus=true;
        angle.ValueChanged+=v=>_campusAngle=(float)(v%360);
        row.AddChild(angle);
    }
    private string CampusOwnerName(string id) => id == CampusEstate.Vacant ? Loc.Tr("interface.team.unassigned") :
        CampusDivision(id) is {} unit ? EmpireName(unit.Kind) + $" #{unit.Id}" : Loc.Tr("industry.desktop.independent");
    private void InstallStandard(CampusFloor f)
    {
        for(int side=0;side<2;side++)for(int x=0;x<=CR.FloorWidth-6;x+=2){var room=RoomFor(x,side==0?0:CR.FloorDepth-CR.RoomDepth,6,CR.RoomDepth,_campusUse);
            if(InstallCampusRoom(f,room)){Feedback(true);return;}}
        Feedback(false, FacilityLockReason(_campusFacility));
    }
    private static CampusRoom RoomFor(int x,int z,int w,int h,CampusUse use)=> new(use,x,z,w,h,w*h/(use switch{CampusUse.Office=>CR.SeatArea,CampusUse.Lab=>CR.LabArea,CampusUse.Amenity=>CR.AmenityArea,_=>1}));
    private void CommitCampusPolygon(CampusFloor floor)
    {
        var p=_campusPolygon.ToArray(); if(p.Length<3)return;
        int x=(int)Math.Floor(p.Min(v=>v.X)),z=(int)Math.Floor(p.Min(v=>v.Z));
        int w=(int)Math.Ceiling(p.Max(v=>v.X))-x,h=(int)Math.Ceiling(p.Max(v=>v.Z))-z;
        var room=RoomFor(x,z,w,h,_campusUse) with {Outline=p};
        room=room with {Units=room.Capacity(CR)};
        bool ok=InstallCampusRoom(floor,room);
        if(ok)_campusPolygon.Clear();Feedback(ok, FacilityLockReason(_campusFacility));
    }
    private bool InstallCampusRoom(CampusFloor floor, CampusRoom room)
    {
        if (room.FacilityId == null) {
            var selected = SelectedFacility(room.Use);
            if (selected == null) return false;
            room = room with { FacilityId = selected.Id };
        }
        return InstallFurnishedRoom(floor, room, CampusLandIndex(floor.Region), managed: false);
    }
    private bool DrawCorridor(CampusFloor floor,Vector2 a,Vector2 b)
    {
        bool horizontal=Math.Abs(a.X-b.X)>Math.Abs(a.Y-b.Y);
        int line=(int)Math.Floor(horizontal?a.Y:a.X);
        int start=Mathf.RoundToInt(horizontal?Math.Min(a.X,b.X):Math.Min(a.Y,b.Y));
        int end=Math.Max(start+1,Mathf.RoundToInt(horizontal?Math.Max(a.X,b.X):Math.Max(a.Y,b.Y)));
        var candidate=floor.Corridors.ToList();int run=start;
        for(int i=start;i<=end;i++){
            int x=horizontal?i:line,z=horizontal?line:i;
            bool covered=i==end || z>=CR.RoomDepth && z<CR.FloorDepth-CR.RoomDepth ||
                floor.Corridors.Any(c=>x>=c.X && x<c.X+c.Width && z>=c.Z && z<c.Z+c.Depth);
            if(!covered)continue;
            if(run<i)candidate.Add(horizontal?new(run,line,i-run,1):new(line,run,1,i-run));
            run=i+1;
        }
        return candidate.Count>floor.Corridors.Count && ChangeCorridors(floor,candidate);
    }
    private bool ChangeCorridors(CampusFloor floor,List<CampusCorridor> corridors)
    {
        var copy=new CampusFloor {Id=floor.Id,Rooms=floor.Rooms,Corridors=corridors};
        var style=Industry.CampusInteriors.GetValueOrDefault(floor.Id)??new();
        if(!CheckFittedInterior(copy,style))return false;
        floor.Corridors=corridors;Estate.GeometryChanged();return true;
    }
    private void Feedback(bool okay, string reason=null){_campusFeedback=okay?CText("saved"):reason??CText("invalid");CampusChanged();}
    private void BuildOnCampus(Vector2 a,Vector2 b)
    {
        var f=SelectedFloor; if(f==null || f.TitleId!=0 || !_campusInspect || f.Division==CampusEstate.Vacant && !_campusGallery)return;
        if(!_campusGallery && _campusPage==CampusShelf.Blueprints && _blueprintScope==0 && ActiveCampusTier!=CampusTier.AUTO_ARCHITECT){
            var box=new Rect2(a,b-a).Abs();
            var picked=f.Rooms.Select((entry,index)=>(entry.Room,index)).Where(r=>box.Size.Length()<.65f?
                InRoom(r.Room,b.X,b.Y):CampusFootprint.Boundary(r.Room).All(p=>p.X>=box.Position.X && p.X<=box.End.X && p.Z>=box.Position.Y && p.Z<=box.End.Y)).ToArray();
            if(picked.Length==1){_blueprintRoom=picked[0].index;_campusFeedback=CampusFacilityCatalog.RoomName(picked[0].Room.FacilityId,picked[0].Room.Use);CampusChanged();}else Feedback(false);
            return;
        }
        if(_campusTool=="inspect")return;
        if(!_campusGallery && (_campusPage!=CampusShelf.Layout ||
            ActiveCampusTier is not (CampusTier.ARCHITECT_FREEFORM or CampusTier.AUTO_ARCHITECT) &&
            _campusTool is not ("zone" or "polygon" or "legacy_door" or "legacy_extinguisher" or "legacy_access")))return;
        if(a.X<0||a.Y<0||b.X<0||b.Y<0||a.X>=CR.FloorWidth||b.X>=CR.FloorWidth||a.Y>=CR.FloorDepth||b.Y>=CR.FloorDepth){Feedback(false);return;}
        if (StudioPieceConflict(a,b).HasValue) { Feedback(false,Loc.Tr("indoor_studio.build_forbidden"));return; }
        if(_campusSnap){a=a.Snapped(Vector2.One*.5f);b=b.Snapped(Vector2.One*.5f);}
        if(_campusGallery){
            var style=CampusGalleryInterior(f, edit:true);var gallery=style.GalleryProps;
            var nearest=gallery.MinBy(p=>a.DistanceSquaredTo(new(p.X,p.Z)));
            if(_campusTool is "remove" or "move"){
                if(nearest==null||a.DistanceTo(new(nearest.X,nearest.Z))>1.4f){Feedback(false);return;}
                if(_campusTool=="remove")gallery.Remove(nearest);
                else {
                    var moved=nearest with {X=b.X,Z=b.Y,Angle=_campusAngle};
                    if(!CampusLayoutAccess.FitsPiece(CR,style,moved,[],nearest,gallery:true)){Feedback(false);return;}
                    gallery[gallery.IndexOf(nearest)]=moved;
                }
            }else {
                var piece=new CampusProp(_campusTool,b.X,b.Y,_campusAngle);
                if(!CampusPieces.Gallery.Contains(_campusTool)||gallery.Count>=2000||!CampusLayoutAccess.FitsPiece(CR,style,piece,[],gallery:true)){Feedback(false);return;}
                gallery.Add(piece);
            }
            Feedback(true);return;
        }
        if(_campusTool=="polygon") {
            var p=new CampusPoint(b.X,b.Y);
            if(_campusPolygon.Count>=3 && _campusPolygon[0]==p) {CommitCampusPolygon(f);return;}
            if(_campusPolygon.Count<64) _campusPolygon.Add(p);
            CampusChanged();return;
        }
        if (EditLegacyRetrofitAt(f, b)) return;
        if(_campusTool=="corridor"){Feedback(DrawCorridor(f,a,b));return;}
        if(_campusTool is "zone" or "desk") {
            int w=_campusTool=="desk"?3:Math.Clamp((int)Math.Round(Math.Abs(a.X-b.X)),2,CR.FloorWidth);
            int maxDepth = LegacyRetrofit(f) is { } retrofit ? Math.Min(retrofit.CorridorStart, CR.FloorDepth - retrofit.CorridorEnd) : CR.RoomDepth;
            int h=_campusTool=="desk"?2:Math.Clamp((int)Math.Round(Math.Abs(a.Y-b.Y)),2,maxDepth);
            var room=RoomFor((int)Math.Min(a.X,b.X),(int)Math.Min(a.Y,b.Y),w,h,_campusTool=="desk"?CampusUse.Office:_campusUse);
            Feedback(InstallCampusRoom(f,room), FacilityLockReason(_campusFacility));return;
        }
        var c=RoomLayout(f,CurrentInterior); var furnishings=CampusFurniture(f,c); var rooms=f.Spaces();
        if(_campusTool is "curve" or "wall" && c.Walls.Count+(_campusTool=="curve"?6:1)>200){Feedback(false);return;}
        if(_campusTool=="curve") {
            var normal=(b-a).Orthogonal()*.22f;var start=a;
            var candidate=new CampusInterior {Props=c.Props,Walls=new List<CampusWall>(c.Walls)};
            for(int k=1;k<=6;k++) {float t=k/6f;var end=a.Lerp(b,t)+normal*(4*t*(1-t));
                if(end.X<0||end.Y<0||end.X>CR.FloorWidth||end.Y>CR.FloorDepth||!CampusLayoutAccess.CanWall(CR,candidate,start,end,furnishings,rooms)){Feedback(false);return;}
                candidate.Walls.Add(new(start.X,start.Y,end.X,end.Y,_campusHeight));start=end;}
            c.Walls=candidate.Walls;
        }
        if(_campusTool=="wall") { if(!CampusLayoutAccess.CanWall(CR,c,a,b,furnishings,rooms)) {Feedback(false);return;} c.Walls.Add(new(a.X,a.Y,b.X,b.Y,_campusHeight)); }
        if(_campusTool=="place"){
            var piece=new CampusProp(_campusPiece,b.X,b.Y,_campusAngle);
            if(c.Props.Count+c.MovedFurniture.Count>=2000||!CampusLayoutAccess.FitsPiece(CR,c,piece,furnishings,rooms:rooms) || !CampusLayoutAccess.Walkable(CR,rooms,c.Walls,furnishings.Concat(c.Props).Append(piece))){Feedback(false);return;}
            c.Props.Add(piece);
        }
        if(_campusTool is "move" or "replace"){
            var p=furnishings.Concat(c.Props).MinBy(x=>a.DistanceSquaredTo(new(x.X,x.Z)));
            if(p==null||a.DistanceTo(new(p.X,p.Z))>1.6f){Feedback(false);return;}
            bool loose=c.Props.Contains(p),replace=_campusTool=="replace";
            var moved=p with { X=replace?p.X:b.X,Z=replace?p.Z:b.Y,Angle=_campusAngle,
                Kind=loose && replace?_campusPiece:p.Kind,VisualId=!loose && replace?_campusPiece:p.VisualId };
            if(!CampusLayoutAccess.FitsPiece(CR,c,moved,furnishings,p,rooms) || !CampusLayoutAccess.Walkable(CR,rooms,c.Walls,furnishings.Concat(c.Props).Where(item=>!ReferenceEquals(item,p)).Append(moved))){Feedback(false);return;}
            if(loose)c.Props[c.Props.IndexOf(p)]=moved;
            else if(!IsGarageSlot(p.Kind)) {
                if (!CampusGeneratedLayout.Edit(c,p,moved)) {Feedback(false);return;}
            } else {
                var previous=c.MovedFurniture.Find(s=>CampusPieces.Slot(s)==p.Kind);
                if(previous==null && c.Props.Count+c.MovedFurniture.Count>=2000){Feedback(false);return;}
                var saved=moved with {Kind=replace?p.Kind+"#"+_campusPiece:previous?.Kind??p.Kind};
                if(previous==null)c.MovedFurniture.Add(saved);else c.MovedFurniture[c.MovedFurniture.IndexOf(previous)]=saved;
            }
        }
        if(_campusTool=="remove"){int n=c.Props.RemoveAll(p=>b.DistanceTo(new(p.X,p.Z))<.7f);if(n==0)n=c.Walls.RemoveAll(w=>Geometry2D.GetClosestPointToSegment(b,new(w.X,w.Z),new(w.EndX,w.EndZ)).DistanceTo(b)<.5f);if(n==0){
                var fixture=furnishings.Where(p=>!IsGarageSlot(p.Kind) && b.DistanceTo(new(p.X,p.Z))<.7f)
                    .MinBy(p=>b.DistanceSquaredTo(new(p.X,p.Z)));
                if(fixture!=null) {
                    if(!CampusGeneratedLayout.Edit(c,fixture,null)){Feedback(false);return;}
                }
                else {
                    var aisle=f.Corridors.FindIndex(p=>b.X>=p.X && b.X<p.X+p.Width && b.Y>=p.Z && b.Y<p.Z+p.Depth);
                    if(aisle>=0){Feedback(ChangeCorridors(f,f.Corridors.Where((_,i)=>i!=aisle).ToList()));return;}
                    int index=f.Rooms.FindIndex(i=>InRoom(i.Room,b.X,b.Y));if(index<0){Feedback(false);return;}
                    var remaining=f.Rooms.Where((_,i)=>i!=index).ToList();
                    var after=c with {GeneratedRooms=c.GeneratedRooms.Where((_,i)=>i!=index).ToList()};
                    var copy=new CampusFloor {Id=f.Id,Rooms=remaining,Corridors=f.Corridors};
                    if(!CheckFittedInterior(copy,after)){Feedback(false);return;}
                    f.Rooms.RemoveAt(index);c.GeneratedRooms.RemoveAt(index);Estate.GeometryChanged();
                }
            }}
        Industry.CampusInteriors[f.Id]=c;
        Feedback(true);
    }
}
public partial class RoomManager
{
    internal IEnumerable<CampusProp> OfficeRugs() => _floorCoverings.Values.Select(GarageCandidate);
    internal IEnumerable<CampusProp> CampusGaragePlacements()
    {
        var grid = GridSize;
        foreach (var p in _furniture.Values)
        {
            string kind = p.Id == OfficeFurniture.WorkstationId ? "Office" : "plant";
            float x = .10f + 5.80f * (p.X + .5f) / grid.X;
            float z = .14f + 5.08f * (p.Y + .5f) / grid.Y;
            if (InStarterGarage && p.StarterWallDesk && p.X == 0 && p.Facing == 1)
                x = Rules.StarterDeskWallDistance;
            yield return new(kind + "/garage/" + p.X + "/" + p.Y, x, z, p.Facing * 90)
                { VisualId = p.Id, Spacing = Math.Min(5.80f / grid.X, 5.08f / grid.Y) };
        }
    }
}
