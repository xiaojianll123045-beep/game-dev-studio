using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private bool ValidateStudioGeometry3D(IndoorStudioModule module)
    {
        if (module.PendingPlacement || StudioPlacementError(module) != null) return false;
        var floor = StudioHostFloor(module.FloorId);
        var survey = module.FloorId == 1 ? null : SurveyView(floor);
        var box = StudioBox(module.Bounds);
        return !StudioSolids(floor, survey).Any(p => CampusBoundary.Overlap(p, box));
    }

    // Survey furniture is already projected by SurveyWorkDesks, while the navigation grid is in metres.
    private IEnumerable<CampusPoint[]> StudioSolids(CampusFloor floor, CampusSurveyView survey, List<Vector2> approaches = null)
    {
        var style = floor == null ? null : Industry.CampusInteriors.GetValueOrDefault(floor.Id);
        var pieces = survey?.WorkDesks ?? (floor == null ? _roomMgr.CampusGaragePlacements().ToArray() : CampusFurniture(floor));
        double x = 0, z = 0, scale = 1;
        if (survey != null)
        {
            var ring = survey.Level.Outline;
            x = ring.Min(p => p.X); z = ring.Min(p => p.Z);
            double w = ring.Max(p => p.X) - x, d = ring.Max(p => p.Z) - z;
            scale = Math.Min(22 / w, 13 / d);
            x += w / 2 - 12 / scale; z += d / 2 - 7 / scale;
        }
        CampusPoint Plan(Vector2 v) => new(x + v.X / scale, z + v.Y / scale);
        if (approaches != null) foreach (var desk in pieces.Where(CampusPieces.IsWorkstation))
        {
            var direction = Vector2.Down.Rotated(-Mathf.DegToRad(desk.Angle));
            float distance = (CampusPieces.CatalogSeat(desk) ? .58f : .89f) * CampusPieces.FurnitureScale(desk).Z + .28f;
            var at = Plan(new Vector2(desk.X,desk.Z) + direction * distance);
            approaches.Add(new((float)at.X,(float)at.Z));
        }
        foreach (var piece in pieces.Concat(style?.Props ?? []).Concat(style?.MovedFurniture ?? []))
            yield return CampusLayoutAccess.SurveyBounds(piece).Select(Plan).ToArray();
        if (style != null) foreach (var wall in style.Walls)
            if (wall.X != wall.EndX || wall.Z != wall.EndZ)
                yield return CampusBoundary.BridgeDeck(Plan(new(wall.X,wall.Z)),Plan(new(wall.EndX,wall.EndZ)),.18 / scale);
    }

    private bool ValidateStudioRoutes3D(StudioFloorSnapshot studios) => StudioNavigation(studios, null);

    private Dictionary<string, Vector2[]> StudioPaths3D(StudioFloorSnapshot studios)
    {
        var paths = new Dictionary<string, Vector2[]>();
        if (studios != null && studios.Seats.Any(s => s.Present)) StudioNavigation(studios, paths);
        return paths;
    }

    // Preview topologies deliberately have no Seats. Test all five approaches per unit, not just today's roster.
    private bool StudioNavigation(StudioFloorSnapshot studios, Dictionary<string, Vector2[]> paths)
    {
        if (studios.Modules.Length == 0) return true;
        if (studios.Clusters.Length == 0) return false;
        int id = studios.FloorId;
        var floor = StudioHostFloor(id);
        var outline = StudioOutline(id, floor);
        if (outline == null) return false;
        var survey = id == 1 ? null : SurveyView(floor);
        var preserve = new List<Vector2>();
        var solids = StudioSolids(floor, survey, preserve).ToList();
        var barriers = new List<(Vector2 A,Vector2 B)>();
        var entries = new List<Vector2>();
        static Vector2 V(CampusPoint p) => new((float)p.X,(float)p.Z);
        if (survey != null)
        {
            var site = StudioSite(floor);
            solids.AddRange(survey.Level.Voids);
            foreach (var run in survey.Level.Partitions ?? []) barriers.Add((V(run.A),V(run.B)));
            foreach (var space in survey.Spaces)
            {
                solids.AddRange(space.Cutouts);
                var route = CampusEgress.WalkingRoute(site,space.Id);
                var openings = survey.Doors.Where(o => o.From == space.Id || o.To == space.Id).ToArray();
                foreach (var edge in CampusBoundary.Edges(space.Outline))
                {
                    var a = V(edge.A); var b = V(edge.B); var dir = (b-a).Normalized();
                    var cursor = a;
                    foreach (var door in openings.Where(o => CampusBoundary.On(edge.A,edge.B,o.At)).OrderBy(o => a.DistanceTo(V(o.At))))
                    {
                        var gap = dir * (float)(door.Width / 2);
                        var start = V(door.At)-gap;
                        if ((start-cursor).Dot(dir)>0) barriers.Add((cursor,start));
                        cursor = V(door.At)+gap;
                    }
                    if ((b-cursor).Dot(dir)>0) barriers.Add((cursor,b));
                }
                if (site.Facts.HostLease?.LandingSpace == space.Id)
                    entries.AddRange(openings.Select(o => V(o.At)));
                if (route.Length == 0) continue;
                var last = route[^1];
                var other = last.From == space.Id ? last.To : last.From;
                if (!survey.Spaces.Any(s => s.Id == other))
                {
                    var landing = V(last.To == space.Id ? last.Far ?? last.At : last.At);
                    var lift = BuildRules.Lifts.FirstOrDefault(l => l.Id == last.Kind)?.ShaftM;
                    if (lift == null) entries.Add(landing);
                    else foreach (var dir in new[] {Vector2.Up,Vector2.Down,Vector2.Left,Vector2.Right})
                    {
                        var apron = landing + dir * (.42f + (float)lift[dir.X == 0 ? 1 : 0] * .5f);
                        if (CampusBoundary.Inside(space.Outline,new(apron.X,apron.Y))) entries.Add(apron);
                    }
                }
                foreach (var door in openings) preserve.Add(V(door.At));
            }
            foreach (var opening in survey.PassingLifts.Concat(survey.Doors))
            {
                var shaft = BuildRules.Lifts.FirstOrDefault(l => l.Id == opening.Kind)?.ShaftM;
                if (shaft != null) solids.Add(CampusBoundary.Box(opening.At.X-shaft[0]/2,opening.At.Z-shaft[1]/2,shaft[0],shaft[1]));
            }
        }
        else
        {
            var rules = floor == null ? CR : FloorRules(floor);
            var rooms = floor?.Spaces() ?? [];
            foreach (var room in rooms)
            foreach (var edge in CampusRoomEdges.For(room,rooms,rules.RoomDepth,rules.FloorDepth-rules.RoomDepth))
                if (edge.Opening) preserve.Add((edge.A+edge.B)*.5f); else barriers.Add((edge.A,edge.B));
            if (id == 1 && InStarterGarage)
                entries.Add(new CampusLayoutAccess.GarageLayout(rules,HasIndustryCampaign ? GarageSurvey(StarterGarageTitle,true) : null).Entrance);
            else
            {
                float width = Math.Min(rules.FloorWidth,(float)outline.Max(p => p.X));
                float depth = Math.Min(rules.FloorDepth,(float)outline.Max(p => p.Z));
                entries.Add(new(width-.33f,Math.Min(depth-.33f,rules.FloorDepth*.5f)));
                if (id == 1)
                {
                    var garage = new CampusRoom(CampusUse.Office,0,0,6,rules.RoomDepth,0);
                    foreach (var edge in CampusRoomEdges.For(garage,[garage],rules.RoomDepth,rules.FloorDepth-rules.RoomDepth))
                        if (!edge.Opening) barriers.Add((edge.A,edge.B));
                }
            }
        }
        if (entries.Count == 0) return false;
        var publicGrid = new StudioWalkGrid(outline,solids,barriers);
        var blocked = studios.ReservedFootprints.Select(b => b.Grow(.2f)).ToArray();
        var outside = publicGrid.Flood(entries, p => !blocked.Any(b => b.HasPoint(p)));
        if (outside.Count == 0) return false;
        if (paths == null && preserve.Any(p => !StudioWalkGrid.Near(outside,p,.45f,out _)))
        {
            var before = publicGrid.Flood(entries, _ => true);
            if (preserve.Any(p => StudioWalkGrid.Near(before,p,.45f,out _) && !StudioWalkGrid.Near(outside,p,.45f,out _))) return false;
        }
        var modules = studios.Modules.ToDictionary(m => m.ModuleId);
        foreach (var cluster in studios.Clusters)
        {
            var units = cluster.ModuleIds.Select(k => modules[k]).ToArray();
            if (units.Length == 0) return false;
            var doors = studios.DoorSegments.Where(d => cluster.ModuleIds.Contains(d.ModuleId)).ToArray();
            if (doors.Length == 0) return false;
            var door = doors[0];
            var mid = (door.From + door.To) * .5f;
            if (!StudioWalkGrid.Near(outside,mid + door.Outward * .34f,.16f,out var approach)) return false;
            var prefix = StudioWalkGrid.Trace(outside,approach);
            prefix.Add(mid);
            // Only OpenSeam is removable; even the door is closed from inside the flood.
            var walls = studios.WallSegments.Where(w => w.Kind != StudioWallKind.OpenSeam &&
                (cluster.ModuleIds.Contains(w.ModuleId) || cluster.ModuleIds.Contains(w.OtherModuleId)))
                .Select(w => (w.From,w.To)).ToList();
            var inner = new StudioWalkGrid(outline,[],walls);
            bool Aisle(Vector2 p)
            {
                foreach (var m in units) if (m.Bounds.HasPoint(p))
                {
                    var local = (p-m.Bounds.GetCenter()).Rotated(-m.QuarterTurns*Mathf.Pi/2).Abs();
                    if (local.X < .46f || local.Y < .58f) return true;
                    // Offset seams can turn along the open rear strip or the free end of a desk row.
                    if (local.Y > 2.37f || local.X > 2.98f) return true;
                    var q = (p-m.Bounds.GetCenter()).Rotated(-m.QuarterTurns*Mathf.Pi/2);
                    return q.X > 1.96f || (q.Y > 0 && q.X < -1.96f);
                }
                return false;
            }
            var inside = inner.Flood([mid-door.Outward*.34f],Aisle);
            foreach (var m in units)
            for (int n=1; n<=IndoorStudioSpec.Capacity; n++)
            {
                var jig = CampusView.StudioLocalSeat(n);
                var target = m.Bounds.GetCenter()+new Vector2(jig.Approach.X,jig.Approach.Z).Rotated(m.QuarterTurns*Mathf.Pi/2);
                if (!StudioWalkGrid.Near(inside,target,.16f,out var end)) return false;
                if (paths != null) paths[StudioSocketKey(m,n)] = prefix.Concat(StudioWalkGrid.Trace(inside,end)).Append(target).ToArray();
            }
        }
        return true;
    }

    private sealed class StudioWalkGrid
    {
        private const int Scale = CampusLayoutAccess.CommuteScale;
        private static readonly Vector2I[] Steps = [Vector2I.Right,Vector2I.Down,Vector2I.Left,Vector2I.Up];
        private readonly Vector2[] boundary;
        private readonly (Rect2 Bounds,Vector2[] Ring)[] solids;
        private readonly (Vector2 A,Vector2 B)[] walls;
        internal StudioWalkGrid(CampusPoint[] ring,List<CampusPoint[]> boxes,List<(Vector2 A,Vector2 B)> segments)
        {
            static Vector2 V(CampusPoint p) => new((float)p.X,(float)p.Z);
            boundary = ring.Select(V).ToArray();
            solids = boxes.Select(box => {
                var points = box.Select(V).ToArray();
                var bounds = new Rect2(points[0],Vector2.Zero);
                foreach (var point in points) bounds = bounds.Expand(point);
                return (bounds,points);
            }).ToArray();
            walls = segments.Concat(boxes.Append(ring).SelectMany(box => CampusBoundary.Edges(box).Select(e => (V(e.A),V(e.B))))).ToArray();
        }
        private static Vector2 Point(Vector2I c) => new((c.X+.5f)/Scale,(c.Y+.5f)/Scale);
        private static Vector2I Cell(Vector2 p) => new(Mathf.FloorToInt(p.X*Scale),Mathf.FloorToInt(p.Y*Scale));
        private bool Free(Vector2 p)
        {
            if (!Geometry2D.IsPointInPolygon(p,boundary)) return false;
            foreach (var box in solids) if (box.Bounds.HasPoint(p) && Geometry2D.IsPointInPolygon(p,box.Ring)) return false;
            foreach (var (a,b) in walls)
            {
                if (p.X < Math.Min(a.X,b.X)-.2f || p.X > Math.Max(a.X,b.X)+.2f ||
                    p.Y < Math.Min(a.Y,b.Y)-.2f || p.Y > Math.Max(a.Y,b.Y)+.2f) continue;
                var d = b-a;
                var t = Math.Clamp((p-a).Dot(d)/Math.Max(.000001f,d.LengthSquared()),0,1);
                if (p.DistanceSquaredTo(a+d*t)<.04f) return false;
            }
            return true;
        }
        internal Dictionary<Vector2I,Vector2I> Flood(IEnumerable<Vector2> sources,Func<Vector2,bool> allowed)
        {
            var tree = new Dictionary<Vector2I,Vector2I>();
            var queue = new Queue<Vector2I>();
            var seen = new HashSet<Vector2I>();
            void Visit(Vector2I cell,Vector2I parent)
            {
                if (!seen.Add(cell)) return;
                var p = Point(cell);
                if (!allowed(p) || !Free(p)) return;
                tree[cell] = parent; queue.Enqueue(cell);
            }
            foreach (var source in sources)
            for (int x=-2;x<=2;x++) for (int y=-2;y<=2;y++)
            {
                var c = Cell(source)+new Vector2I(x,y);
                if (Point(c).DistanceTo(source)<.39f) Visit(c,c);
            }
            while (queue.TryDequeue(out var current)) foreach (var step in Steps) Visit(current+step,current);
            return tree;
        }
        internal static bool Near(Dictionary<Vector2I,Vector2I> tree,Vector2 point,float radius,out Vector2I best)
        {
            best = default; bool found = false;
            int range = Mathf.CeilToInt(radius*Scale);
            for (int x=-range;x<=range;x++) for (int y=-range;y<=range;y++)
            {
                var c = Cell(point)+new Vector2I(x,y);
                float distance = Point(c).DistanceTo(point);
                if (distance>=radius || !tree.ContainsKey(c)) continue;
                radius=distance; best=c; found=true;
            }
            return found;
        }
        internal static List<Vector2> Trace(Dictionary<Vector2I,Vector2I> tree,Vector2I cell)
        {
            var path = new List<Vector2>();
            while (true)
            {
                path.Add(Point(cell));
                if (tree[cell]==cell) break;
                cell=tree[cell];
            }
            path.Reverse(); return path;
        }
    }
}
