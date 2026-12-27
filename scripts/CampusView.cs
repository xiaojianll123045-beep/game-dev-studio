using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// Values are copied by the presentation controller after settlement or a committed building edit.
internal sealed record CampusPassage(int From,int To);
internal sealed record CampusBlock(int Year,int Floors)
{
    internal int[] FloorIds { get; init; } = [];
    internal bool[] QuietFloors { get; init; } = [];
    // Stable identity so every building can derive its own look.
    internal int Building { get; init; }
    internal string Division { get; init; } = "Studio";
    internal string Region { get; init; } = "NA";
    // Built-in preset (BP01-BP40) and the base level's materials; null for legacy floors.
    internal string PresetId { get; init; }
    internal string Wall { get; init; }
    internal string Roof { get; init; }
    internal string Glass { get; init; }
    internal string Window { get; init; }
    internal string Structure { get; init; }
    internal int Variant => (int)(((uint)Building * 2654435761u) >> 16);
}
internal sealed record CampusActor(int Id, int Age, string Name = "", string Desk = null, int Tenure = 0, bool Retiring = false)
{
    internal CampusAvatarSkin Skin { get; init; }
}
internal sealed record CampusRenderSnapshot(int Year, int BuiltYear,CampusActor[] Named,bool Layoffs, int Staff, int Storeys, bool Fab, bool Cloud, bool Chip,
    bool Heritage, bool Alert, bool IdleFab, bool DarkCloud, int Floor, CampusRoom[] Rooms,
    CampusProp[] Furniture, CampusProp[] Props, CampusWall[] Walls, string Facade, string[] ArchiveIds,bool Gallery,CampusProp[] GalleryProps,bool Night,bool Warm,CampusBlock[] Blocks,int Rigor,CampusPassage[] Passages=null)
{
    internal Dictionary<string, Vector2[]> StudioPaths { get; init; }
    internal StudioFloorSnapshot Studios { get; init; }
    internal CampusSurveyView Survey {get;init;}
    internal CampusSurveyView GarageSurvey {get;init;}
    // Explicit starter-garage state keeps visuals independent of selectable start year.
    internal bool StarterGarage { get; init; }
    internal bool ExpansionPurchased { get; init; }
    internal CampusLegacyRetrofit LegacyRetrofit { get; init; }
    internal CampusCorridor[] Corridors {get;init;}=[];
    internal CampusPlant Plant { get; init; } = new();
    internal double SeniorShare { get; init; }
    internal int Leaving { get; init; }
    internal int CompanyHeadcount { get; init; }
    internal ClimateScene Climate {get; init;} = ClimateScene.Empty;
    internal CampusWorkDisplay[] Construction { get; init; } = [];
}

internal partial class CampusView : SubViewportContainer
{
    private SubViewport _world;
    private Camera3D _camera;
    private DirectionalLight3D _sun;
    private Godot.Environment _light;
    private readonly CampusRenderSnapshot[] _frames=new CampusRenderSnapshot[2];
    private int _front;
    internal CampusRenderSnapshot PresentedSite => _snapshot;
    private Node3D _model;
    private CampusVisualHost _visualHost;
    internal bool ModVisualsVisible => _renderingCampus && IsVisibleInTree() && GetWindow().Mode != Window.ModeEnum.Minimized;
    internal Func<CampusAvatarSkin> FounderVisualSkin { get; set; }

    internal bool RefreshFounderVisual()
    {
        if (_snapshot is not { Gallery: false } scene || ShowingPlan) return false;
        var updated = WithCurrentFounderSkin(scene);
        if (ReferenceEquals(scene,updated)) return false;
        Present(updated);
        return true;
    }

    private CampusRenderSnapshot WithCurrentFounderSkin(CampusRenderSnapshot scene)
    {
        var founder = scene.Named.FirstOrDefault(a => a.Id == 1);
        if (founder == null) return scene;
        var skin = FounderVisualSkin != null ? FounderVisualSkin() : CampusAvatarSkin.ReadFounder();
        return founder.Skin == skin ? scene : scene with {
            Named = scene.Named.Select(a => a.Id == 1 ? a with { Skin = skin } : a).ToArray() };
    }
    internal Action<int,bool> SectionPicked;
    internal Action<string,Vector2> ComputerPicked;
    private Vector2 _computerPress;
    private bool _computerPressed, _turnedComputer;
    private int _lod=2;
    private BoxMesh _box;
    private CampusPalette _palette;
    private ShaderMaterial _glass;
    private static readonly Color NightSun=new("97b6da"), WarmSun=new("ffdfbd"), DaySun=new("fff3df");
    private static readonly Color NightSky=new("1e3043"), DaySky=new("45616a");
    private static readonly StringName LampEnergyParameter=new("lamp_energy");
    private float _lampEnergy;
    private CampusRenderSnapshot _snapshot=>_frames[_front];
    private readonly List<(Aabb Box,string Id)> _links=new();
    private float _yaw=.56f, _zoom=27, _phase;
    private float _targetZoom = 27;
    private Vector3 _targetPan;
    private bool _refreshingDetail;
    private Vector2 _press;
    private Vector3 _pan;
    private Vector2 _pendingPanPixels;
    private bool _dragOnPlan;
    internal bool IsCameraDragging { get; private set; }

    private void CancelCampusDrag()
    {
        _pendingPanPixels=Vector2.Zero;
        IsCameraDragging=false;
    }
    private bool _inspection;
    private (float Zoom,Vector3 Pan) _floorCamera;
    internal Action<Vector2,Vector2> GroundGesture;
    internal Action<string> Landmark;
    internal Func<bool> CanProcessCameraInput;
    internal bool Editing {get;set;}
    public override void _Ready()
    {
        Stretch=true;
        StretchShrink=1;
        _world=new SubViewport {OwnWorld3D=true, HandleInputLocally=false, Scaling3DScale=1f,
            Msaa3D=GlobalSettings.CampusQuality==2 ? Viewport.Msaa.Msaa4X : Viewport.Msaa.Msaa2X,
            RenderTargetUpdateMode=SubViewport.UpdateMode.Disabled};
        AddChild(_world);
        _model=new Node3D(); _world.AddChild(_model);
        // Keep mod visuals outside _model, whose children are freed during rebuilds.
        var visualRoot = new Node3D { Name = "CampusVisualRoot" };
        _world.AddChild(visualRoot);
        _visualHost = new CampusVisualHost(this, visualRoot);
        // Draft geometry bypasses Present and starts adding children after ShowingPlan flips.
        _model.ChildEnteredTree += _ => { if (ShowingPlan) _visualHost.Clear(); };
        _camera=new Camera3D {Projection=Camera3D.ProjectionType.Orthogonal, Near=.1f, Far=380}; _world.AddChild(_camera);
        _sun=new DirectionalLight3D { RotationDegrees=new(-56,-32,0), LightEnergy=.53f,ShadowEnabled=true,DirectionalShadowMaxDistance=85,ShadowOpacity=.58f };_world.AddChild(_sun);
        var env=new Godot.Environment {BackgroundMode=Godot.Environment.BGMode.Color, BackgroundColor=new("45616a"),
            AmbientLightSource=Godot.Environment.AmbientSource.Color, AmbientLightColor=new("d4dfdf"), AmbientLightEnergy=.57f};
        _light=env; if(GlobalSettings.CampusQuality==2 && RenderingServer.GetCurrentRenderingMethod()=="forward_plus")env.SsaoEnabled=true;
        _world.AddChild(new WorldEnvironment { Environment=env });
        _palette=new CampusPalette();
        _glass=_palette.Material(.32f,.18f);
        SetupForms();
        if(GlobalSettings.CampusQuality==2 && RenderingServer.GetCurrentRenderingMethod()=="gl_compatibility"){
            var effect=new MeshInstance3D {Mesh=new QuadMesh {Size=new(2,2)},CastShadow=GeometryInstance3D.ShadowCastingSetting.Off,ExtraCullMargin=400,
                MaterialOverride=new ShaderMaterial {Shader=GD.Load<Shader>("res://scripts/campus_occlusion.gdshader")}};
            _camera.AddChild(effect);
        }
        SetInspection(false);
        var window=GetWindow();
        window.FocusExited += CancelCampusDrag;
        TreeExiting += () => { window.FocusExited -= CancelCampusDrag; CancelCampusDrag(); _visualHost.Dispose(); };
        VisibilityChanged += UpdateCampusVisibility;
        UpdateCampusVisibility();
    }

    private bool _renderingCampus;

    private void UpdateCampusVisibility()
    {
        bool visible = IsVisibleInTree();
        SetProcess(visible);
        SetCampusRendering(visible && GetWindow().Mode != Window.ModeEnum.Minimized);
    }

    private void SetCampusRendering(bool enabled)
    {
        if (!enabled) CancelCampusDrag();
        _renderingCampus = enabled;
        _world.RenderTargetUpdateMode = enabled ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
    }
    internal void SetInspection(bool value)
    {
        if (!value || !_inspection) CancelCampusDrag();
        _inspection=value;
        _computerPressed=false;
        MouseFilter=value ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        PlaceCamera();
    }
    private bool _overhead;
    internal void ToggleCampusAngle(){_overhead=!_overhead;PlaceCamera();}
    internal void LocateSurvey(){CancelCampusDrag();_pan=_targetPan=Vector3.Zero;_zoom=_targetZoom=28;PlaceCamera();}
    private void PlaceCamera()
    {
        if (_camera == null || _snapshot == null) return;
        var site = _snapshot;
        bool garage = site.StarterGarage || site is { ExpansionPurchased:false, Survey:null, BuiltYear: < 1990, Storeys: 1, Gallery: false, Rooms.Length: 0 };
        var interior = site.StarterGarage ? new Vector3(GameManager.OfficeSpaceRules.StarterWidth / 2f, .6f, GameManager.OfficeSpaceRules.StarterDepth / 2f) : garage ? new Vector3(3.4f,.6f,3.2f) : new Vector3(12,.6f,7);
        int blocks = site?.Blocks.Length ?? 0;
        float east = blocks > 1 ? 33 + Math.Min(blocks - 1, 4) * 10 : 24;
        if (site?.Cloud == true) east = Math.Max(east, 32 + Math.Min(4,site.Plant.CloudHalls) * 4.5f);
        float north = blocks > 1 ? -7 - (blocks - 1) / 5 * 9 : 0;
        if (site is { Fab: true } or { Chip: true }) north = Math.Min(north, -12);
        float west = site is { Fab: true } or { Heritage: true } || site?.Plant.Packaging > 0 ? -14 : 0;
        float overview = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(21,58,Math.Clamp(_zoom,21,58)));
        var center = interior.Lerp(new((east + west) / 2, 1.6f, (17 + north) / 2),overview) + _pan;
        if (_inspection) center.Z += Math.Min(26,_zoom) * (site.StarterGarage ? GarageMetric("InspectionOffset") : .13f);
        float altitude = _overhead?5.2f:Mathf.Lerp(.76f,1.17f,overview), reach = Math.Max(34,_zoom);
        _camera.Size = _zoom;
        _camera.Position = center + new Vector3(Mathf.Sin(_yaw),altitude,Mathf.Cos(_yaw)) * reach;
        _camera.LookAt(center);
        _camera.HOffset = _inspection ? 0 : _zoom * (site.StarterGarage ? GarageMetric("DesktopOffset") : -.24f);
        _camera.Far = Math.Max(380f, _camera.Position.DistanceTo(center) + 180f);
    }
    private static int DetailLevel(float zoom) => zoom >= 54 ? 0 : zoom >= 32 ? 1 : 2;
    private static float StartingDistance(CampusRenderSnapshot s)
    {
        if (s.StarterGarage) return GarageMetric("CameraSize");
        int staff = Math.Max(s.CompanyHeadcount, s.Staff);
        if (staff >= 10000 || s.Year >= 2008 && (s.Blocks.Length >= 3 || s.Storeys > 1 && s.Cloud && s.Fab))
            return Math.Clamp(60 + Math.Max(0, s.Blocks.Length / 5 - 1) * 5, 60, 145);
        if (s.Storeys > 1 || staff >= 100) return 37;
        return !s.ExpansionPurchased && s.BuiltYear < 1990 && s.Rooms.Length == 0 ? 12.8f : 22;
    }
    internal void Present(CampusRenderSnapshot s)
    {
        if (s == null) return;
        s = WithCurrentFounderSkin(s);
        if (ShowingPlan || _snapshot is not {} previous || previous.Floor!=s.Floor ||
            previous.Gallery!=s.Gallery || previous.StarterGarage!=s.StarterGarage) CancelCampusDrag();
        _planPreview = null;
        _model.Transform=Transform3D.Identity;
        bool first = _snapshot == null;
        bool moved = !first && s.StarterGarage != _snapshot.StarterGarage;
        if (!first && s.Gallery != _snapshot.Gallery) {
            if (s.Gallery) { _floorCamera = (_targetZoom,_targetPan); _targetZoom = 21; _targetPan = Vector3.Zero; }
            else (_targetZoom,_targetPan) = _floorCamera;
        }
        int back=1-_front;_frames[back]=s;_front=back;
        if (first || moved) { _pan = _targetPan = Vector3.Zero; _zoom = _targetZoom = StartingDistance(s); }
        _lod = DetailLevel(_zoom);
        PlaceCamera();
        foreach(var pieces in _instances.Values)pieces.Clear(); foreach(var c in _custom.Values)c.Parts.Clear();
        _links.Clear();_frame=Transform3D.Identity;
        _crewStations.Clear();
        _ordinaryParkingBay = null;
        _ordinaryParkingMeshes.Clear();
        if (s.StarterGarage) {
            foreach (Node child in _model.GetChildren()) { _model.RemoveChild(child); child.QueueFree(); }
            if(s.GarageSurvey is {} garage) {
                var width=GameManager.OfficeSpaceRules.StarterWidth;var depth=GameManager.OfficeSpaceRules.StarterDepth;
                Box(width/2,-.17f,depth/2,width,.3f,depth,"595951");
                DrawSurvey(garage);
            } else StarterGarageGrounds();
            foreach (var rug in s.Props.Where(p => OfficeFurniture.IsFloorCovering(p.VisualId))) Furniture(rug);
            foreach (var piece in s.Furniture) Furniture(piece);
            DrawStudioRooms(s.Studios, StudioFloorPose(s));
            MakeBatches();
            BuildConstructionCrew();
            BuildActors(s); BuildIndustrialMotion(s with { Fab=false, Alert=false });
            FinishModVisuals(s);
            _palette.Upload(); if (!_refreshingDetail) Animate(0);
            return;
        }
        if(s.Survey!=null && !s.Gallery) {
            foreach(Node child in _model.GetChildren()){_model.RemoveChild(child);child.QueueFree();}
            DrawSurvey(s.Survey); foreach(var desk in s.Survey.WorkDesks)Furniture(desk);
            DrawStudioRooms(s.Studios, StudioFloorPose(s));
            if (s.Construction.FirstOrDefault(w => w.Floors.Contains(s.Floor)) is {} work)
            {
                var outline = s.Survey.Level.Outline;
                double width = outline.Max(p => p.X) - outline.Min(p => p.X);
                double depth = outline.Max(p => p.Z) - outline.Min(p => p.Z);
                double scale = Math.Min(22 / width, 13 / depth);
                MarkConstruction(new(12, 0, 7), (float)(width * scale) + 1.2f, (float)(depth * scale) + 1.2f, work);
            }
            MakeBatches();
            BuildConstructionCrew();
            var shift=s with {Furniture=s.Survey.WorkDesks,Fab=false,Alert=false};BuildActors(shift);BuildIndustrialMotion(shift);FinishModVisuals(s);_palette.Upload(); if (!_refreshingDetail) Animate(0);return;
        }
        Grounds(s);
        if(!s.ExpansionPurchased && s.BuiltYear<1990 && s.Facade!="glass" && !s.Gallery){WorkshopApron();Garage();}else ModernFloor(s);
        string wall=s.Facade=="wood"||s.BuiltYear<1990?"a88462":"859a96";
        if(!s.Gallery) {
        DrawCampusRoomShells(s.Rooms);
        DrawLegacyFixtures(s.LegacyRetrofit);
        foreach(var p in s.Furniture){
                if (_lod>0 || CampusPieces.IsWorkstation(p)) Furniture(p);
        }
        foreach(var p in s.Props) Furniture(p);
        foreach(var w in s.Walls) {
            float dx=w.EndX-w.X,dz=w.EndZ-w.Z;
            Box((w.X+w.EndX)/2,w.Height/2,(w.Z+w.EndZ)/2,Mathf.Sqrt(dx*dx+dz*dz),w.Height,.17f,wall,-Mathf.RadToDeg(Mathf.Atan2(dz,dx)));
        }
        DrawStudioRooms(s.Studios, StudioFloorPose(s));
        if (s.Layoffs) DimSelectedFloor();
        if (s.Storeys > 1) for (int i = 0; i < s.Blocks.Length; i++)
        {
            var block = s.Blocks[i];
            var work = s.Construction.FirstOrDefault(w => w.Floors.Any(block.FloorIds.Contains));
            if (work?.Stage != CampusWorkStage.Foundation) BlockBuilding(block, i, s.Layoffs);
            if (work != null) MarkConstruction(new(29 + i % 5 * 10, 0, -3 - i / 5 * 9), 9.2f, 7.2f, work, block.Floors);
        }
        foreach(var link in s.Passages??[])Passage(link);
        ShowClimateEquipment(s);
        IndustrialLandmarks(s);
        } else {
            GalleryInterior(s.ArchiveIds);
            foreach(var item in s.GalleryProps)Furniture(item);
        }
        foreach(Node n in _model.GetChildren()) { _model.RemoveChild(n); n.QueueFree(); }
        MakeBatches();
        ShowClimateSnow(s.Climate);
        BuildConstructionCrew();
        BuildActors(s);
        BuildIndustrialMotion(s);
        FinishModVisuals(s);
        _palette.Upload();
        if (!_refreshingDetail) Animate(0);
    }
    // Desaturate just the fitted interior. Exterior lawns and operating plant keep their colours.
    private void DimSelectedFloor()
    {
        var panes = _instances[Form.Pane];
        for (int i = panes.Count - 1; i >= 0; i--) {
            var part = panes[i]; var pos = part.Pose.Origin;
            if (pos.X < -.2f || pos.X > 24.2f || pos.Z < -.2f || pos.Z > 14.2f) continue;
            _instances[Form.Block].Add(part);
            panes.RemoveAt(i);
        }
        var gray = new Color("626966");
        foreach (var parts in _instances.Values.Concat(_custom.Values.Select(c => c.Parts))) for (int i = 0; i < parts.Count; i++) {
            var part = parts[i]; var pos = part.Pose.Origin;
            if (pos.X >= -.2f && pos.X <= 24.2f && pos.Z >= -.2f && pos.Z <= 14.2f && pos.Y >= 0)
                parts[i] = (part.Pose, part.Tint.Lerp(gray, .63f));
        }
    }
    public override void _Process(double delta)
    {
        var window = GetWindow();
        bool rendering = IsVisibleInTree() && window.Mode != Window.ModeEnum.Minimized;
        if (rendering != _renderingCampus) SetCampusRendering(rendering);
        if (!rendering || _snapshot is not {} s) return;
        bool canMove=IsVisibleInTree() && window.HasFocus() && CanProcessCameraInput?.Invoke() != false;
        if (IsCameraDragging || _pendingPanPixels!=Vector2.Zero) {
            if (!canMove || _dragOnPlan!=ShowingPlan) CancelCampusDrag();
            // A popup can receive the release instead of this control. Keep the pending tail.
            else if (!Input.IsMouseButtonPressed(MouseButton.Right)) IsCameraDragging=false;
        }
        var previousPan=_pan;
        // Orthographic ground projection is affine: the sum of relative deltas needs just one pair of rays.
        if (_pendingPanPixels!=Vector2.Zero) {
            var center=Size*.5f;
            _pan+=Ground(center-_pendingPanPixels)-Ground(center);
            _targetPan=_pan;
            _pendingPanPixels=Vector2.Zero;
        }
        // Global key polling also sees keys consumed by a foreground window.
        if (canMove && !UiKeyboard.IsTextInput(window.GuiGetFocusOwner())) {
            bool Hit(Key a,Key b)=>Input.IsKeyPressed(a)||Input.IsKeyPressed(b);
            var motion=new Vector2((Hit(Key.D,Key.Right)?1:0)-(Hit(Key.A,Key.Left)?1:0),(Hit(Key.S,Key.Down)?1:0)-(Hit(Key.W,Key.Up)?1:0));
            if(motion!=Vector2.Zero){motion=motion.Normalized().Rotated(-_yaw);_targetPan+=new Vector3(motion.X,0,motion.Y)*_zoom*(float)delta;}}
        if (_zoom != _targetZoom || _pan != _targetPan) {
            float blend = 1 - Mathf.Exp(-10 * (float)delta);
            _zoom = Mathf.Lerp(_zoom, _targetZoom, blend);
            _pan = _pan.Lerp(_targetPan, blend);
            if (Math.Abs(_targetZoom - _zoom) < .012f) _zoom = _targetZoom;
            if (_pan.DistanceSquaredTo(_targetPan) < .0001f) _pan = _targetPan;
            int detail = DetailLevel(_zoom);
            if (detail != _lod && _planPreview is {} preview) {
                PlaceCamera();
                PresentPlan(preview.Site, preview.Plan, preview.Level, preview.Props, preview.Survey);
            } else if (detail != _lod) {
                _refreshingDetail = true;
                try { Present(s); } finally { _refreshingDetail = false; }
            } else PlaceCamera();
        } else if (_pan!=previousPan) {
            // Translation preserves orientation, projection size, offset and clipping range.
            _camera.Position+=_pan-previousPan;
        }
        if (canMove && StudioPointer != null && !IsCameraDragging && GetViewport().GuiGetHoveredControl() == this)
            StudioPointer(GetLocalMousePosition(), false);
        Animate((float)delta);
        if (ModVisualsVisible) _visualHost.Tick((float)delta);
        float ease=1-Mathf.Exp(-3*(float)delta);
        static float Approach(float value,float target,float amount) =>
            Math.Abs(value-target)<.0001f ? target : Mathf.Lerp(value,target,amount);
        static Color TintToward(Color value,Color target,float amount) =>
            value.IsEqualApprox(target) ? target : value.Lerp(target,amount);
        float sun=_sun.LightEnergy, ambient=_light.AmbientLightEnergy;
        float nextSun=Approach(sun,s.Night?.22f:.53f,ease);
        float nextAmbient=Approach(ambient,s.Night?.33f:.57f,ease);
        if (nextSun!=sun) _sun.LightEnergy=nextSun;
        if (nextAmbient!=ambient) _light.AmbientLightEnergy=nextAmbient;
        var tint=_sun.LightColor;
        var nextTint=TintToward(tint,s.Night ? NightSun : s.Warm ? WarmSun : DaySun,ease);
        if (nextTint!=tint) _sun.LightColor=nextTint;
        var sky=_light.BackgroundColor;
        var nextSky=TintToward(sky,s.Night ? NightSky : DaySky,ease);
        if (nextSky!=sky) _light.BackgroundColor=nextSky;
        float lamp=Approach(_lampEnergy,s.Night?(s.Rigor>=2?.58f:.31f):0,ease);
        if (lamp!=_lampEnergy) {
            _lampEnergy=lamp;
            _glass.SetShaderParameter(LampEnergyParameter,lamp);
        }
    }
    private Label _objectBadge;
    internal string PickedKind {get;private set;}
    internal Vector2? ActorProbePoint=>_actorHeads.FirstOrDefault(p=>p.Y>0) is var v && v.Y>0?_camera.UnprojectPosition(v):null;
    private bool SelectObject(Vector2 pixel){
        if(_snapshot is not {} s)return false;
        var origin=_camera.ProjectRayOrigin(pixel);var ray=_camera.ProjectRayNormal(pixel);
        float nearest=float.PositiveInfinity;string label=null;Vector3 hit=default;PickedKind=null;
        for(int i=0;i<_actorHeads.Length;i++){var head=_actorHeads[i];if(head.Y<0)continue;float t=RayEntry(new Aabb(head-new Vector3(.28f,.7f,.28f),new(.56f,.95f,.56f)),origin,ray);if(t<nearest){nearest=t;label=_actors[i].Person?.Name??Loc.Tr("hud.employees");hit=head;PickedKind="employee";}}
        if(label==null)foreach(var item in (s.Survey?.WorkDesks??s.Furniture).Concat(s.Props)){var pos=new Vector3(item.X,0,item.Z);float t=RayEntry(new Aabb(pos-new Vector3(.48f,0,.38f),new(.96f,1,.76f)),origin,ray);if(t<nearest){nearest=t;label=Loc.Tr("campus.inspect")+$" · {item.X:0.#}, {item.Z:0.#} m";hit=pos+Vector3.Up;PickedKind="furniture";}}
        if(label==null){_objectBadge?.Hide();return false;}
        if(_objectBadge==null){
            _objectBadge=new Label{MouseFilter=MouseFilterEnum.Ignore, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center};
            AddChild(_objectBadge);
            var badgeStyle=global::Theme.Panel(WorkspaceUi.Ink);
            badgeStyle.ContentMarginTop=badgeStyle.ContentMarginBottom=3;
            _objectBadge.AddThemeStyleboxOverride("normal",badgeStyle);
            _objectBadge.AddThemeColorOverride("font_color", WorkspaceUi.Paper);
        }
        _objectBadge.Text="  ◇  "+label+"  ";_objectBadge.Position=_camera.UnprojectPosition(hit)+new Vector2(8,-32);_objectBadge.Show();return true;
    }
    internal bool PickLandmark(Vector2 pixel)
    {
        return PickStudio(pixel) || PickCampusEntity(pixel, false);
    }
    private bool PickCampusEntity(Vector2 pixel, bool zoomGesture)
    {
        if (_snapshot is not {} s || _camera == null) return false;
        var ray = _camera.ProjectRayOrigin(pixel); var direction = _camera.ProjectRayNormal(pixel);
        float nearest = _camera.Far; string landmark = null;
        foreach (var link in _links) {
            float t = RayEntry(link.Box, ray, direction);
            if (t < nearest) { nearest = t; landmark = link.Id; }
        }
        int floor = 0; bool roof = false;
        if (!s.Gallery && s.Storeys > 1 && SectionPicked != null) {
            for (int i = 0; i < s.Blocks.Length; i++) {
                var block = s.Blocks[i]; var ids = block.FloorIds;
                if (ids.Length == 0) continue;
                float x = 29 + i % 5 * 10, z = -3 - i / 5 * 9;
                float h = Math.Min(20, block.Floors) * 1.87f + .21f;
                bool ring = block.Year >= 2010;
                var bounds = new Aabb(new(x-4,0,z-(ring?4:2.9f)),new(8,h,ring?8:5.8f));
                float t = RayEntry(bounds,ray,direction);
                if (t >= nearest) continue;
                var hit = ray + direction * t;
                roof = hit.Y >= h - .035f;
                int level = Math.Clamp((int)(Math.Max(0,hit.Y) / (h-.21f) * ids.Length),0,ids.Length-1);
                nearest = t; floor = ids[level]; landmark = null;
            }
        }
        if (floor > 0) {
            if (!roof) { _targetZoom = 21; _targetPan = Vector3.Zero; }
            SectionPicked(floor, roof);
            return true;
        }
        if (landmark == null || zoomGesture) return false;
        Landmark?.Invoke(landmark); return true;
    }
    private static float RayEntry(Aabb box, Vector3 origin, Vector3 direction)
    {
        float enter = 0, leave = float.PositiveInfinity;
        for (int i = 0; i < 3; i++) {
            if (Math.Abs(direction[i]) < .00001f) {
                if (origin[i] < box.Position[i] || origin[i] > box.End[i]) return float.PositiveInfinity;
                continue;
            }
            float a = (box.Position[i]-origin[i])/direction[i], b = (box.End[i]-origin[i])/direction[i];
            enter = Math.Max(enter,Math.Min(a,b)); leave = Math.Min(leave,Math.Max(a,b));
            if (leave < enter) return float.PositiveInfinity;
        }
        return enter;
    }
    private Vector3 Ground(Vector2 pixel)
    {
        var origin=_camera.ProjectRayOrigin(pixel); var direction=_camera.ProjectRayNormal(pixel);
        return origin+direction*(-origin.Y/direction.Y);
    }
    public override void _GuiInput(InputEvent e)
    {
        if (!_inspection || _camera == null || CanProcessCameraInput?.Invoke() == false) return;
        if(e is InputEventMouseMotion pan && (pan.ButtonMask & MouseButtonMask.Right)!=0) {
            _dragOnPlan=ShowingPlan;
            IsCameraDragging=true;
            _pendingPanPixels+=pan.Relative;
            AcceptEvent();return;
        }
        // Normal release ends hover suppression, but the last delta still belongs to this frame.
        if(e is InputEventMouseButton {ButtonIndex:MouseButton.Right,Pressed:false} release) {
            IsCameraDragging=false;
            if(release.Canceled) CancelCampusDrag();
        }
        if(e is InputEventMouseMotion m && m.ButtonMask.HasFlag(MouseButtonMask.Middle)){_yaw-=m.Relative.X*.012f;PlaceCamera();AcceptEvent();return;}
        if (e is InputEventMouseMotion hover && Editing && !ShowingPlan && StudioPointer == null &&
            _snapshot?.Studios is { Modules.Length: > 0 } && this is CampusBuildViewport viewport)
        {
            var end = Ground(hover.Position);
            var start = _draggingBuildPiece ? Ground(_press) : end;
            viewport.ShowStudioConflict(StudioBuildConflict?.Invoke(new(start.X,start.Z),new(end.X,end.Z)), hover.Position);
        }
        if(e is not InputEventMouseButton b) return;
        if (b.Pressed && b.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown) {
            float previous = _targetZoom;
            float steps = b.Factor > 0 ? b.Factor : 1;
            _targetZoom = Math.Clamp(previous * Mathf.Pow(1.18f, b.ButtonIndex == MouseButton.WheelUp ? -steps : steps),8,160);
            if (!ShowingPlan && !Editing && StudioPointer == null && previous >= 32 && _targetZoom < 32) PickCampusEntity(b.Position,true);
            AcceptEvent();return;
        }
        if(b.ButtonIndex==MouseButton.Left && b.CtrlPressed) {
            if(b.Pressed) { _computerPressed=true; _computerPress=b.Position; _turnedComputer=false; }
            else if(_computerPressed && !b.Canceled && !_turnedComputer && b.Position.DistanceTo(_computerPress)<=GetViewport().GetVisibleRect().Size.X*.005f
                && _snapshot is { Gallery:false } snapshot && Size.X>0 && Size.Y>0) {
                var pixel=b.Position*_world.GetVisibleRect().Size/Size;
                var ray=_camera.ProjectRayOrigin(pixel); var direction=_camera.ProjectRayNormal(pixel);
                float best=float.PositiveInfinity; string selected=null;
                foreach(var p in (snapshot.Survey?.WorkDesks ?? snapshot.Furniture).Where(p=>p.ComputerSeat!=null)) {
                    float half=Math.Min(.75f,p.Spacing/2);
                    float t=RayEntry(new Aabb(new(p.X-half,0,p.Z-half),new(half*2,1.8f,half*2)),ray,direction);
                    if(t<best) {best=t;selected=p.ComputerSeat;}
                }
                if(selected!=null) ComputerPicked?.Invoke(selected,GetGlobalTransformWithCanvas()*b.Position);
            }
            if(!b.Pressed) _computerPressed=false;
            AcceptEvent();return;
        }
        if(b.ButtonIndex!=MouseButton.Left) return;
        _draggingBuildPiece = b.Pressed && Editing;
        if(b.Pressed) {_press=b.Position;return;}
        if (this is CampusBuildViewport build) build.ShowStudioConflict(null,b.Position);
        if (!b.Canceled && _press.DistanceSquaredTo(b.Position)<25 && PickStudio(b.Position)) { AcceptEvent(); return; }
        if(!Editing) {
            if(!SelectObject(b.Position))PickLandmark(b.Position);
        } else { var a=Ground(_press);var z=Ground(b.Position);GroundGesture?.Invoke(new(a.X,a.Z),new(z.X,z.Z)); }
        AcceptEvent();
    }
}
