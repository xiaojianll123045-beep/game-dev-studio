using Godot;
using System;
using System.Linq;

internal partial class CampusView
{
    internal Action<Vector2, bool> StudioPointer;
    internal Action CancelStudio;
    internal Func<Vector2, Vector2, Rect2?> StudioBuildConflict;
    private bool _draggingBuildPiece;
    internal Action<string> StudioPicked;
    internal Func<CampusTitle, CampusLevelPlan, StudioFloorSnapshot> PlanStudios;
    private StudioFloorSnapshot _planStudios;
    private Transform3D _planStudioFrame;

    internal static Transform3D StudioFloorPose(CampusRenderSnapshot s)
    {
        if (s.StarterGarage) return Transform3D.Identity;
        if (s.Floor == 1 || s.Survey == null) return new(Basis.Identity,new Vector3(0,.19f,0));
        var ring = s.Survey.Level.Outline;
        double x = ring.Min(p => p.X), z = ring.Min(p => p.Z);
        double w = ring.Max(p => p.X) - x, d = ring.Max(p => p.Z) - z;
        float scale = (float)Math.Min(22 / w, 13 / d);
        return new(Basis.Identity.Scaled(Vector3.One * scale),
            new(12 - (float)(x + w / 2) * scale, 0, 7 - (float)(z + d / 2) * scale));
    }

    private void DrawPlanStudios(CampusTitle title, CampusLevelPlan level)
    {
        _planStudios = PlanStudios?.Invoke(title, level);
        _planStudioFrame = title.StarterGarage ? At((float)level.Outline.Min(p => p.X), 0,
            (float)level.Outline.Min(p => p.Z)) : Transform3D.Identity;
        DrawStudioRooms(_planStudios, _planStudioFrame);
    }

    internal void RefreshStudioPlan()
    {
        if (_planPreview is {} p) PresentPlan(p.Site, p.Plan, p.Level, p.Props, p.Survey);
    }

    internal bool PickStudio(Vector2 pixel)
    {
        var floor = ShowingPlan ? _planStudios : _snapshot?.Studios;
        if (floor == null || floor.Modules.Length == 0 || StudioPicked == null) return false;
        var inverse = (ShowingPlan ? _model.Transform * _planStudioFrame : StudioFloorPose(_snapshot)).AffineInverse();
        var ray = inverse * _camera.ProjectRayOrigin(pixel);
        var direction = inverse.Basis * _camera.ProjectRayNormal(pixel);
        float best = float.PositiveInfinity;
        string id = null;
        foreach (var module in floor.Modules)
        {
            var b = module.Bounds;
            float hit = RayEntry(new Aabb(new(b.Position.X, 0, b.Position.Y), new(b.Size.X, 2.1f, b.Size.Y)), ray, direction);
            if (hit < best) { best = hit; id = module.ModuleId; }
        }
        if (id == null) return false;
        StudioPicked(id);
        return true;
    }

    internal Vector3 StudioGround(Vector2 pixel, float elevation)
    {
        var origin = _camera.ProjectRayOrigin(pixel);
        var direction = _camera.ProjectRayNormal(pixel);
        return origin + direction * ((elevation - origin.Y) / direction.Y);
    }
    internal void FocusStudio(Vector3 world)
    {
        CancelCampusDrag();
        _targetZoom = 14;
        _zoom = 14;
        if (_lod != DetailLevel(_zoom)) Present(_snapshot); else PlaceCamera();
        _targetPan = _pan + world - Ground(Size * .5f);
        _targetPan.Y = 0;
    }
}

public partial class GameManager
{
    private static readonly BonusRoom[] StudioChoices = [BonusRoom.AudioLab, BonusRoom.ArtStudio,
        BonusRoom.ServerRoom, BonusRoom.MeetingRoom, BonusRoom.Lounge];
    private Action<Action> _leaveSpatialDraft;

    private void BindStudioScene()
    {
        StudioGeometryValidator = ValidateStudioGeometry3D;
        StudioRouteValidator = ValidateStudioRoutes3D;
        StudioPlacementRequested -= StartStudioTool;
        StudioPlacementRequested += StartStudioTool;
        StudioMoveRequested -= MoveStudioTool;
        StudioMoveRequested += MoveStudioTool;
        StudioLocateRequested -= LocateStudioTool;
        StudioLocateRequested += LocateStudioTool;
        StudioChanged -= RefreshStudioScene;
        StudioChanged += RefreshStudioScene;
    }

    private int PlanStudioFloor(CampusTitle site, CampusLevelPlan level) => level == null ? 0 :
        site.StarterGarage ? (InStarterGarage ? 1 : 0) :
        Estate.Floors.Find(f => f.TitleId == site.Id && f.PlanLevel == level.Id)?.Id ?? 0;

    private Rect2? StudioPieceConflict(Vector2 a, Vector2 b)
    {
        if (_campusGallery || StudioModules.Count == 0 || SelectedFloor is not {TitleId:0} floor ||
            _campusPage != CampusShelf.Layout || _campusTool is "inspect" or "remove") return null;
        if (_campusSnap) { a = a.Snapped(Vector2.One * .5f); b = b.Snapped(Vector2.One * .5f); }
        var box = new Rect2(b - Vector2.One * .12f, Vector2.One * .24f);
        if (_campusTool is "place" or "replace" or "move")
        {
            var prop = new CampusProp(_campusPiece, b.X, b.Y, _campusAngle);
            if (_campusTool != "place")
            {
                var nearest = CampusFurniture(floor).Concat(CurrentInterior?.Props ?? []).MinBy(p => a.DistanceSquaredTo(new(p.X,p.Z)));
                if (nearest == null || a.DistanceSquaredTo(new(nearest.X, nearest.Z)) > 2.56f) return null;
                prop = _campusTool == "move" ? nearest with { X=b.X, Z=b.Y, Angle=_campusAngle } :
                    prop with { X=nearest.X, Z=nearest.Z };
            }
            var hull = CampusLayoutAccess.SurveyBounds(prop);
            box = new Rect2(hull[0], Vector2.Zero);
            foreach (var v in hull) box = box.Expand(v);
            if (!CheckStudioBuildBlock(floor.Id, box)) return null;
            var polygon = hull.Select(v => new CampusPoint(v.X, v.Y)).ToArray();
            return StudioModules.Any(m => !m.PendingPlacement && m.FloorId == floor.Id &&
                CampusBoundary.Overlap(StudioBox(m.Bounds), polygon)) ? box : null;
        }
        if (_campusTool is "zone" or "desk")
        {
            var delta = (a-b).Abs();
            box = new Rect2((int)Math.Min(a.X,b.X), (int)Math.Min(a.Y,b.Y),
                _campusTool == "desk" ? 3 : Math.Max(2, Mathf.RoundToInt(delta.X)),
                _campusTool == "desk" ? 2 : Math.Clamp(Mathf.RoundToInt(delta.Y),2,CR.RoomDepth));
        }
        if (_campusTool is "wall" or "curve" or "corridor" && a != b)
        {
            int count = _campusTool == "curve" ? 6 : 1;
            var start = a;
            for (int i = 1; i <= count; i++)
            {
                float t = (float)i/count;
                var end = a.Lerp(b,t) + (b-a).Orthogonal() * (.88f*t*(1-t));
                var line = CampusBoundary.BridgeDeck(new(start.X,start.Y),new(end.X,end.Y),.18);
                if (StudioModules.Any(m => !m.PendingPlacement && m.FloorId == floor.Id && CampusBoundary.Overlap(StudioBox(m.Bounds),line)))
                    return new Rect2(start,end-start).Abs().Grow(.09f);
                start = end;
            }
            return null;
        }
        return CheckStudioBuildBlock(floor.Id, box) ? box : null;
    }

    private bool StudioDraftBlocked(CampusTitle site, CampusLevelPlan level, string tool, CampusPoint center,
        Vector3 size, float yaw, CampusBuildPlan plan)
    {
        if (StudioModules.Count == 0 || level == null) return false;
        int floor = PlanStudioFloor(site, level);
        if (floor == 0) return false;
        if (StudioConstructionBlocked(site, plan)) return true;
        var c = new Vector2((float)center.X, (float)center.Z);
        if (site.StarterGarage) c -= new Vector2((float)level.Outline.Min(p => p.X), (float)level.Outline.Min(p => p.Z));
        var half = tool == "device" ? new Vector2(.6f, .6f) : new Vector2(size.X, size.Z) * .5f;
        var u = new Vector2(half.X, 0).Rotated(-yaw);
        var v = new Vector2(0, half.Y).Rotated(-yaw);
        var extent = u.Abs() + v.Abs();
        if (!CheckStudioBuildBlock(floor, new Rect2(c - extent, extent * 2))) return false;
        if (yaw == 0 || tool == "device") return true;
        CampusPoint Point(Vector2 point) => new(point.X, point.Y);
        CampusPoint[] poly = [Point(c-u-v), Point(c+u-v), Point(c+u+v), Point(c-u+v)];
        return StudioModules.Any(m => !m.PendingPlacement && m.FloorId == floor && CampusBoundary.Overlap(StudioBox(m.Bounds), poly));
    }

    private StudioFloorSnapshot PlanStudios(CampusTitle site, CampusLevelPlan level) =>
        GetStudioFloorSnapshot(PlanStudioFloor(site, level));

    private void RefreshStudioScene()
    {
        if (StudioModules.Count == 0 && (!Alive(_campusView) || !_campusView.ShowingPlan &&
            _campusView.PresentedSite?.Studios is not { Modules.Length: > 0 })) return;
        _campusRevision++;
        MarkHUDDirty();
        if (!HasIndustryCampaign && Alive(_campusView)) PresentClassicStudio();
        if (Alive(_campusView) && _campusView.ShowingPlan) _campusView.RefreshStudioPlan();
    }

    private void AddStudioChoices(Container parent)
    {
        var row = CampusActions(parent);
        var list = new VBoxContainer { Visible = false };
        CampusAction(row, Loc.Tr("indoor_studio.category"), () => list.Visible = !list.Visible);
        parent.AddChild(list);
        foreach (var type in StudioChoices)
            CampusAction(list, Loc.Tr("room." + type), () => BeginIndoorStudioPlacement(type));
    }

    private void MoveStudioTool(string id)
    {
        if (StudioModules.Find(m => m.ModuleId == id) is {} module) StartStudioTool(module.Type, id);
    }

    // Classic office saves have no estate or persistent campus viewport.
    private bool EnsureStudioViewport()
    {
        if (Alive(_campusView)) return true;
        if (!Alive(_wallpaper) || DisplayServer.GetName() == "headless") return false;
        if (HasIndustryCampaign) { RefreshCampusPresentation(); return Alive(_campusView); }
        _campusView = new CampusBuildViewport { Name = "OfficeStudioViewport", StudioPicked = OpenIndoorStudioManagement };
        _wallpaper.AddChild(_campusView);
        _campusView.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _campusView.SetInspection(true);
        _campusView.CanProcessCameraInput = () => !IsUIPanelOpen;
        return true;
    }

    private void PresentClassicStudio()
    {
        var studios = GetStudioFloorSnapshot(1);
        var population = CampusFloorPopulation(null, studios);
        _campusView.Present(new CampusRenderSnapshot(CalendarYearAt(GameMonth), CalendarYearAt(GameMonth), population.Named, false, population.Staff, 1,
            false, false, false, false, false, false, false, 1, [], _roomMgr.CampusGaragePlacements().ToArray(),
            [], [], "era", [], false, [], false, false, [], 0) {
            Studios = studios, StudioPaths = StudioPaths3D(studios), StarterGarage = _roomMgr.InStarterGarage,
            ExpansionPurchased = _roomMgr.StudioExpansionPurchased });
    }

    private void ShowStudioFloor(int floor, IndoorStudioModule focus)
    {
        SetCompanyPane(0);
        _campusFloor = floor;
        if (HasIndustryCampaign) _campusRegion = SelectedFloor?.Region ?? HomeRegion;
        _campusGallery = _campusGaragePreview = false;
        _campusToolsCollapsed = true;
        SetCampusToolsVisibility();
        locatedSite = null;
        _campusTool = "inspect";
        _campusView.Editing = false;
        _campusRevision++;
        if (HasIndustryCampaign) PresentCampusScene(); else PresentClassicStudio();
        if (focus != null)
        {
            var center = focus.Bounds.GetCenter();
            _campusView.FocusStudio(CampusView.StudioFloorPose(_campusView.PresentedSite) * new Vector3(center.X, 0, center.Y));
        }
    }

    private void LocateStudioTool(string id)
    {
        if (!EnsureStudioViewport()) return;
        if (_leaveSpatialDraft != null) { _leaveSpatialDraft(() => LocateStudioTool(id)); return; }
        _campusView.CancelStudio?.Invoke();
        if (StudioModules.Find(m => m.ModuleId == id && !m.PendingPlacement) is {} module)
            ShowStudioFloor(module.FloorId, module);
    }

    private void StartStudioTool(BonusRoom type, string id)
    {
        if (!EnsureStudioViewport()) return;
        if (_leaveSpatialDraft != null) { _leaveSpatialDraft(() => StartStudioTool(type, id)); return; }
        var view = _campusView;
        view.CancelStudio?.Invoke();
        var original = StudioModules.Find(m => m.ModuleId == id && !m.PendingPlacement);
        int floor = original?.FloorId ?? (HasIndustryCampaign ? SelectedFloor?.Id ?? 1 : 1);
        ShowStudioFloor(floor, original);
        var pose = CampusView.StudioFloorPose(view.PresentedSite);
        var inverse = pose.AffineInverse();
        if (view is CampusBuildViewport build) build.ClearMark();
        view.PrepareStudioRoomPreview(type);
        var paper = spatialOverlay = new PanelContainer { Name = "IndoorStudioPlacement" };
        _normalShelf.Hide();
        SwitchCompanyRail(true);
        _desktopBar.AddChild(paper);
        paper.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        paper.OffsetLeft = 150;
        paper.OffsetTop = -124;
        paper.OffsetBottom = -4;
        paper.AddThemeStyleboxOverride("panel", Theme.Panel(WorkspaceUi.Paper));
        var stack = WorkspaceUi.Stack(3);
        paper.AddChild(stack);
        var row = CampusActions(stack);
        row.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(WorkspaceUi.Title(Loc.Tr("room." + type)));
        row.AddChild(WorkspaceUi.Text(id == null ? Loc.TrF("indoor_studio.price_fmt", BonusRoomData.Data[type].Cost) :
            Loc.Tr(original == null ? "indoor_studio.place_free" : "indoor_studio.move"), 15, WorkspaceUi.Ink));
        var status = WorkspaceUi.Text(Loc.Tr("indoor_studio.place"), 15, WorkspaceUi.Ink);
        stack.AddChild(status);
        stack.AddChild(WorkspaceUi.Text(Loc.Tr("indoor_studio.place_hint"), 14, WorkspaceUi.Muted));
        int turn = original?.QuarterTurns ?? 0;
        StudioPlacementRequest request = null;
        StudioPlacementPreview preview = null;
        Vector2? last = null;
        int campusRevision = -1;
        void Cancel()
        {
            if (spatialOverlay != paper) return;
            view.HideStudioRoomPreview();
            view.StudioPointer = null;
            view.CancelStudio = null;
            spatialOverlay = null;
            spatialExit = spatialRotate = null;
            _normalShelf.Show();
            SwitchCompanyRail(false);
            paper.Hide();
            paper.QueueFree();
            MarkHUDDirty();
        }
        void Pointer(Vector2 pixel, bool commit)
        {
            last = pixel;
            var point = inverse * view.StudioGround(pixel,pose.Origin.Y);
            int x = Mathf.RoundToInt(point.X * 2) - (turn % 2 == 0 ? 6 : 5);
            int z = Mathf.RoundToInt(point.Z * 2) - (turn % 2 == 0 ? 5 : 6);
            if (request == null || request.GridX != x || request.GridZ != z || request.QuarterTurns != turn ||
                preview.Floor.Revision != StudioRevision || campusRevision != _campusRevision)
            {
                campusRevision = _campusRevision;
                request = new(type, floor == 1 ? "office" : "campus", floor, 0, x, z, turn, id);
                preview = PreviewStudioEdit(request);
                var module = preview.Module;
                int open = 0, shared = 0, host = 0;
                if (preview.Valid) foreach (var wall in preview.Floor.WallSegments)
                {
                    bool owner = wall.ModuleId == module.ModuleId;
                    if (!owner && wall.OtherModuleId != module.ModuleId) continue;
                    int bit = CampusView.StudioLocalEdgeBit(owner ? wall.Outward : -wall.Outward, turn);
                    switch (wall.Kind)
                    {
                        case StudioWallKind.OpenSeam: open |= bit; break;
                        case StudioWallKind.SharedPartition: shared |= bit; break;
                        case StudioWallKind.HostWall: host |= bit; break;
                    }
                }
                var c = module.Bounds.GetCenter();
                view.UpdateStudioRoomPreview(type, pose * CampusView.StudioModulePose(new(c.X, 0, c.Y), turn),
                    preview.Valid, open, shared, host);
                if (preview.Valid) view.ShowStudioContacts(preview,pose);
                status.Text = preview.Message;
                status.AddThemeColorOverride("font_color", new Color(preview.Valid ? "216342" : "a53232"));
            }
            if (!commit || !preview.Valid) return;
            var result = TryCommitStudioEdit(request, preview.Floor.Revision);
            if (result.Success) Cancel();
            else { status.Text = result.Message; status.AddThemeColorOverride("font_color", new Color("a53232")); }
        }
        spatialExit = view.CancelStudio = Cancel;
        spatialRotate = () => { turn = (turn + 1) & 3; if (last is {} pixel) Pointer(pixel, false); };
        CampusAction(row, Loc.Tr("indoor_studio.rotate"), spatialRotate);
        CampusAction(row, Loc.Tr("ui.cancel"), Cancel);
        view.StudioPointer = Pointer;
        view.GrabFocus();
    }
}
