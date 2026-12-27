using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    // All bounds here are in the host floor's x/z plane, never in camera coordinates.
    internal bool CheckStudioBuildBlock(int floorId, Rect2 bounds) => CheckIndoorStudioBuildBlock(floorId, bounds);
    internal bool CheckIndoorStudioBuildBlock(int floorId, Rect2 bounds) => StudioModules.Any(m =>
        !m.PendingPlacement && m.FloorId == floorId && m.Bounds.Intersects(bounds));

    internal void RegisterStudioLayoutGuard()
    {
        if (HasIndustryCampaign) Estate.StudioRoomBlocked = StudioRoomBlocked;
    }

    private static CampusPoint[] StudioBox(Rect2 b) => CampusBoundary.Box(b.Position.X, b.Position.Y, b.Size.X, b.Size.Y);
    private bool StudioRoomBlocked(int id, CampusRoom room) => StudioModules.Any(m => !m.PendingPlacement && m.FloorId == id &&
        CampusBoundary.Overlap(StudioBox(m.Bounds), CampusFootprint.Boundary(room)));

    private CampusFloor StudioHostFloor(int id) => HasIndustryCampaign ? Estate.Floors.FirstOrDefault(f => f.Id == id) : null;
    private CampusTitle StudioSite(CampusFloor floor) => floor?.TitleId > 0 ? Estate.Sites().FirstOrDefault(t => t.Id == floor.TitleId) : null;
    private CampusPoint[] StudioOutline(int id, CampusFloor floor)
    {
        if (id == 1) return _roomMgr == null ? null : _roomMgr.InStarterGarage ?
            CampusBoundary.Box(0, 0, OfficeSpaceRules.StarterWidth, OfficeSpaceRules.StarterDepth) :
            CampusBoundary.Box(0, 0, _roomMgr.GridSize.X, _roomMgr.GridSize.Y);
        if (floor == null || !floor.Owned || floor.Division == CampusEstate.Vacant) return null;
        if (floor.TitleId == 0)
        {
            var r = FloorRules(floor);
            return CampusBoundary.Box(0, 0, r.FloorWidth, r.FloorDepth);
        }
        var site = StudioSite(floor);
        if (site == null || !site.Available || site.LetLevels.Contains(floor.PlanLevel) || site.Work > 0) return null;
        return site.Layout.Levels.FirstOrDefault(l => l.Id == floor.PlanLevel)?.Outline;
    }

    internal IEnumerable<IndoorStudioModule> StudioPlacementCandidates(IndoorStudioModule pending)
    {
        var floors = HasIndustryCampaign ? Estate.Floors.Select(f => f.Id).Where(id => id > 1).Order().AsEnumerable() : Enumerable.Empty<int>();
        foreach (int id in floors.Prepend(1))
        {
            var ring = StudioOutline(id, StudioHostFloor(id));
            if (ring == null) continue;
            int x0 = (int)Math.Ceiling(ring.Min(p => p.X) * 2), z0 = (int)Math.Ceiling(ring.Min(p => p.Z) * 2);
            int x1 = (int)Math.Floor(ring.Max(p => p.X) * 2), z1 = (int)Math.Floor(ring.Max(p => p.Z) * 2);
            for (int turn = 0; turn < 2; turn++)
            for (int z = z0; z <= z1 - (turn == 0 ? 10 : 12); z++)
            for (int x = x0; x <= x1 - (turn == 0 ? 12 : 10); x++)
                yield return pending with { FloorId = id, HostKind = id == 1 ? "office" : "campus", SpaceId = 0,
                    GridX = x, GridZ = z, QuarterTurns = turn, PendingPlacement = false };
        }
    }

    // Survey interiors use the projected 24 x 14 view; floor plans themselves retain survey metres.
    private static bool StudioStyleHits(CampusInterior style, CampusPoint[] box, CampusLevelPlan level = null)
    {
        if (style == null) return false;
        if (level != null)
        {
            double x = level.Outline.Min(p => p.X), z = level.Outline.Min(p => p.Z);
            double w = level.Outline.Max(p => p.X) - x, d = level.Outline.Max(p => p.Z) - z;
            double scale = Math.Min(22 / w, 13 / d);
            box = box.Select(p => new CampusPoint(12 + (p.X - x - w / 2) * scale, 7 + (p.Z - z - d / 2) * scale)).ToArray();
        }
        foreach (var prop in style.Props.Concat(style.GalleryProps).Concat(style.MovedFurniture))
            if (CampusBoundary.Overlap(box, CampusLayoutAccess.SurveyBounds(prop).Select(v => new CampusPoint(v.X, v.Y)).ToArray())) return true;
        foreach (var wall in style.Walls)
            if ((wall.X != wall.EndX || wall.Z != wall.EndZ) && CampusBoundary.Overlap(box,
                CampusBoundary.BridgeDeck(new(wall.X, wall.Z), new(wall.EndX, wall.EndZ), .18))) return true;
        return false;
    }

    internal bool StudioInteriorBlocked(CampusFloor floor, CampusInterior style)
    {
        var level = StudioSite(floor)?.Layout.Levels.FirstOrDefault(l => l.Id == floor.PlanLevel);
        return StudioModules.Any(m => !m.PendingPlacement && m.FloorId == floor.Id &&
            (StudioStyleHits(style, StudioBox(m.Bounds), level) || floor.Spaces().Any(r =>
                CampusBoundary.Overlap(StudioBox(m.Bounds), CampusFootprint.Boundary(r)))));
    }

    private bool StudioSurveyClear(CampusBuildPlan plan, int levelId, CampusPoint[] box, int spaceId, bool door)
    {
        var level = plan.Levels.FirstOrDefault(l => l.Id == levelId);
        if (level == null || !CampusBoundary.Covers(level.Outline, box) || level.Voids.Any(v => CampusBoundary.Overlap(v, box))) return false;
        foreach (var wall in level.Partitions ?? [])
            if (wall.A != wall.B && CampusBoundary.Overlap(box, CampusBoundary.BridgeDeck(wall.A, wall.B, .20))) return false;
        var spaces = plan.Spaces.Where(s => s.Level == levelId).ToArray();
        if (spaceId != 0 && !spaces.Any(s => s.Id == spaceId && CampusBoundary.Covers(s.Outline, box))) return false;
        foreach (var space in spaces)
        {
            if (!CampusBoundary.Overlap(space.Outline, box)) continue;
            if (space.Cutouts.Any(h => CampusBoundary.Covers(h, box))) continue;
            // Never convert an occupied facility into free floor, or bridge two unrelated spaces.
            if (!CampusBoundary.Covers(space.Outline, box) || space.Cutouts.Any(h => CampusBoundary.Overlap(h, box)) ||
                !door && (space.Units > 0 || space.Kind is "corridor" or "lobby")) return false;
        }
        var ids = spaces.Select(s => s.Id).ToHashSet();
        bool CrossesLevel(CampusOpening opening)
        {
            if (ids.Contains(opening.From) || ids.Contains(opening.To)) return true;
            if (opening.ShaftId == 0 || opening.To == 0) return false;
            var from = plan.Spaces.FirstOrDefault(s => s.Id == opening.From);
            var to = plan.Spaces.FirstOrDefault(s => s.Id == opening.To);
            var a = plan.Levels.FirstOrDefault(l => l.Id == from?.Level);
            var b = plan.Levels.FirstOrDefault(l => l.Id == to?.Level);
            return a != null && b != null && a.Building == level.Building && b.Building == level.Building &&
                level.Storey > Math.Min(a.Storey, b.Storey) && level.Storey < Math.Max(a.Storey, b.Storey);
        }
        foreach (var opening in plan.Openings.Where(CrossesLevel))
        {
            var shaft = BuildRules.Lifts.FirstOrDefault(l => l.Id == opening.Kind)?.ShaftM;
            double w = shaft?[0] ?? Math.Max(opening.Width, 1.2), d = shaft?[1] ?? Math.Max(opening.Width, 1.2);
            bool Hits(CampusPoint p) => CampusBoundary.Overlap(box, CampusBoundary.Box(p.X - w / 2, p.Z - d / 2, w, d));
            if (Hits(opening.At) || opening.Far is {} far && Hits(far)) return false;
        }
        return !plan.Terminals.Any(t => ids.Contains(t.Space) && t.At is {} p &&
            CampusBoundary.Overlap(box, CampusBoundary.Box(p.X - .6, p.Z - .6, 1.2, 1.2)));
    }

    internal bool StudioConstructionBlocked(CampusTitle site, CampusBuildPlan candidate)
    {
        if (StudioModules.Count == 0) return false;
        foreach (var floor in Estate.Floors.Where(f => f.TitleId == site.Id && f.TitleId > 0))
        foreach (var module in StudioModules.Where(m => m.FloorId == floor.Id && !m.PendingPlacement))
            if (!StudioSurveyClear(candidate, floor.PlanLevel, StudioBox(module.Bounds), module.SpaceId, false)) return true;
        return false;
    }

    private bool StudioHostClear(int id, CampusFloor floor, Rect2 bounds, int spaceId, bool door)
    {
        if (id == 1)
        {
            var cells = new Rect2I((int)Math.Floor(bounds.Position.X), (int)Math.Floor(bounds.Position.Y),
                (int)Math.Ceiling(bounds.End.X) - (int)Math.Floor(bounds.Position.X),
                (int)Math.Ceiling(bounds.End.Y) - (int)Math.Floor(bounds.Position.Y));
            if (_roomMgr.FurnitureIn(cells).Any(p => !OfficeFurniture.ExtraRoom(p.Id).HasValue)) return false;
        }
        if (floor == null) return spaceId == 0;
        var box = StudioBox(bounds);
        var style = Industry.CampusInteriors.GetValueOrDefault(id);
        if (id != 1 && StudioSite(floor) is {} site)
        {
            var level = site.Layout.Levels.FirstOrDefault(l => l.Id == floor.PlanLevel);
            return StudioSurveyClear(site.Layout, floor.PlanLevel, box, spaceId, door) && !StudioStyleHits(style, box, level);
        }
        if (spaceId != 0 || StudioStyleHits(style, box)) return false;
        if (id != 1 && !door)
        {
            var rules = FloorRules(floor);
            if (bounds.Position.Y < rules.FloorDepth - rules.RoomDepth && bounds.End.Y > rules.RoomDepth) return false;
        }
        return !floor.Rooms.Any(r => CampusBoundary.Overlap(box, CampusFootprint.Boundary(r.Room))) &&
            (door || !floor.Corridors.Any(c => CampusBoundary.Overlap(box, CampusFootprint.Boundary(c.Shape))));
    }

    internal string StudioPlacementError(IndoorStudioModule module)
    {
        var floor = StudioHostFloor(module.FloorId);
        var ring = StudioOutline(module.FloorId, floor);
        if (ring is { Length: > 0 } &&
            ring.Max(p => p.X) - ring.Min(p => p.X) < module.Bounds.Size.X + IndoorStudioModule.DoorClearance &&
            ring.Max(p => p.Z) - ring.Min(p => p.Z) < module.Bounds.Size.Y + IndoorStudioModule.DoorClearance)
            return Loc.TrF("indoor_studio.need_space_fmt", module.Bounds.Size.X, module.Bounds.Size.Y);
        if (module.QuarterTurns is < 0 or > 3 || module.HostKind != (module.FloorId == 1 ? "office" : "campus"))
            return Loc.Tr("indoor_studio.indoor_only");
        if (ring == null) return Loc.Tr("indoor_studio.indoor_only");
        if (!CampusBoundary.Covers(ring, StudioBox(module.Bounds))) return Loc.Tr("indoor_studio.indoor_only");
        return StudioHostClear(module.FloorId, floor, module.Bounds, module.SpaceId, false) ? null : Loc.Tr("indoor_studio.obstructed");
    }

    internal bool StudioDoorClear(int floorId, Rect2 clearance)
    {
        var floor = StudioHostFloor(floorId);
        var ring = StudioOutline(floorId, floor);
        return ring != null && CampusBoundary.Covers(ring, StudioBox(clearance)) && StudioHostClear(floorId, floor, clearance, 0, true);
    }

    internal bool StudioHostWall(int floorId, Vector2 midpoint, Vector2 outward)
    {
        var floor = StudioHostFloor(floorId);
        var ring = StudioOutline(floorId, floor);
        if (ring == null) return false;
        var tangent = new Vector2(-outward.Y, outward.X) * .249f;
        bool Matches(CampusPoint[] outline) => CampusBoundary.Rim(outline, new(midpoint.X - tangent.X, midpoint.Y - tangent.Y)) &&
            CampusBoundary.Rim(outline, new(midpoint.X + tangent.X, midpoint.Y + tangent.Y));
        if (Matches(ring)) return true;
        if (floor == null) return false;
        if (floor.Rooms.Any(r => Matches(CampusFootprint.Boundary(r.Room)))) return true;
        var site = StudioSite(floor);
        var level = site?.Layout.Levels.FirstOrDefault(l => l.Id == floor.PlanLevel);
        return level != null && (level.Voids.Any(Matches) || site.Layout.Spaces.Any(s => s.Level == level.Id && Matches(s.Outline)));
    }
}
