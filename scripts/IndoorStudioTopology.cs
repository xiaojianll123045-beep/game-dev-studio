using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal static class IndoorStudioTopology
{
    internal static StudioFloorSnapshot Build(int floorId, IndoorStudioModule[] modules,
        IndoorStudioCluster[] previous, long revision, Func<Vector2, Vector2, bool> hostWall,
        Func<Rect2, bool> doorClear, Func<string, string, int> occupancy, string movingId = null)
    {
        var placed = modules.Where(m => !m.PendingPlacement && m.FloorId == floorId)
            .OrderBy(m => m.ModuleId, StringComparer.Ordinal).ToArray();
        var byId = placed.ToDictionary(m => m.ModuleId);
        var walls = Boundaries(placed, hostWall);
        var parent = placed.ToDictionary(m => m.ModuleId, m => m.ModuleId);
        string Root(string id)
        {
            while (parent[id] != id) id = parent[id] = parent[parent[id]];
            return id;
        }

        // Only continuous unobstructed contact counts, not the sum across a host wall.
        foreach (var w in walls)
        {
            if (w.Kind != StudioWallKind.Shared || w.From.DistanceTo(w.To) < IndoorStudioSpec.MergeLength ||
                byId[w.ModuleId].Type != byId[w.OtherModuleId].Type) continue;
            parent[Root(w.OtherModuleId)] = Root(w.ModuleId);
        }
        for (int i = 0; i < walls.Count; i++)
        {
            var w = walls[i];
            if (w.Kind == StudioWallKind.Shared && Root(w.ModuleId) == Root(w.OtherModuleId))
                walls[i] = w with { Kind = StudioWallKind.OpenSeam };
        }

        var old = previous.Where(c => c.FloorId == floorId)
            .OrderBy(c => movingId != null && c.ModuleIds.Contains(movingId))
            .ThenBy(c => c.ClusterId, StringComparer.Ordinal).ToArray();
        var owner = new Dictionary<string, string>();
        var groups = new List<IndoorStudioCluster>();
        foreach (var component in placed.GroupBy(m => Root(m.ModuleId)))
        {
            var ids = component.Select(m => m.ModuleId).ToArray();
            string anchor = old.FirstOrDefault(c => ids.Contains(c.ClusterId))?.ClusterId ?? ids[0];
            foreach (string id in ids) owner[id] = anchor;
            groups.Add(new(anchor, component.First().Type, floorId, ids, []));
        }
        var teams = RestoreTeams(old, owner, occupancy);
        for (int i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            if (teams.TryGetValue(group.ClusterId, out var list)) groups[i] = group with { OrderedTeams = list.ToArray() };
            AddDoor(group.ClusterId, owner, walls, placed, doorClear);
        }
        return new(floorId, placed, groups.ToArray(), walls.ToArray(), [], revision);
    }

    private static Dictionary<string, List<StudioTeamAssignment>> RestoreTeams(IndoorStudioCluster[] old,
        Dictionary<string, string> owner, Func<string, string, int> occupancy)
    {
        var result = new Dictionary<string, List<StudioTeamAssignment>>();
        var seen = new HashSet<string>();
        // Surviving primary groups keep priority over fragments joining them.
        foreach (var group in old.OrderByDescending(c => owner.GetValueOrDefault(c.ClusterId) == c.ClusterId))
        {
            var survivors = group.ModuleIds.Where(owner.ContainsKey).Distinct().ToArray();
            if (survivors.Length == 0) continue;
            foreach (var team in group.OrderedTeams)
            {
                if (!seen.Add(team.TeamDesktopId)) continue;
                string anchor = team.AnchorModuleId;
                if (!survivors.Contains(anchor))
                {
                    // A demolished anchor follows the most occupied surviving component,
                    // then its busiest surviving module. Ties favour the former main room.
                    var counts = survivors.ToDictionary(id => id, id => occupancy(team.TeamDesktopId, id));
                    var target = survivors.GroupBy(id => owner[id]).OrderByDescending(g => g.Sum(id => counts[id]))
                        .ThenByDescending(g => g.Contains(group.ClusterId)).ThenBy(g => g.Key, StringComparer.Ordinal).First();
                    anchor = target.OrderByDescending(id => counts[id]).ThenByDescending(id => id == group.ClusterId)
                        .ThenBy(id => id, StringComparer.Ordinal).First();
                }
                string destination = owner[anchor];
                if (!result.TryGetValue(destination, out var list)) result[destination] = list = new();
                list.Add(team with { AnchorModuleId = anchor });
            }
        }
        return result;
    }

    private static List<StudioWallSegment> Boundaries(IndoorStudioModule[] modules, Func<Vector2, Vector2, bool> hostWall)
    {
        // Canonical half-metre edges point towards increasing x or z, on both sides.
        var edges = new Dictionary<(bool Vertical, int Line, int Start), StudioWallSegment>();
        void Side(string id, bool vertical, int line, int start, int length, Vector2 normal)
        {
            for (int i = 0; i < length; i++)
            {
                int at = start + i;
                var key = (vertical, line, at);
                var from = vertical ? new Vector2(line, at) * .5f : new Vector2(at, line) * .5f;
                var to = from + (vertical ? Vector2.Down : Vector2.Right) * .5f;
                bool host = hostWall((from + to) * .5f, normal);
                if (edges.TryGetValue(key, out var first))
                    edges[key] = first with { OtherModuleId = id, Kind = host || first.Kind == StudioWallKind.HostWall
                        ? StudioWallKind.HostWall : StudioWallKind.Shared };
                else edges[key] = new(from, to, normal, host ? StudioWallKind.HostWall : StudioWallKind.Perimeter, id);
            }
        }
        foreach (var m in modules)
        {
            int w = (int)(m.Bounds.Size.X * 2), d = (int)(m.Bounds.Size.Y * 2);
            Side(m.ModuleId, false, m.GridZ, m.GridX, w, Vector2.Up);
            Side(m.ModuleId, false, m.GridZ + d, m.GridX, w, Vector2.Down);
            Side(m.ModuleId, true, m.GridX, m.GridZ, d, Vector2.Left);
            Side(m.ModuleId, true, m.GridX + w, m.GridZ, d, Vector2.Right);
        }
        var runs = new List<StudioWallSegment>();
        foreach (var pair in edges.OrderBy(p => p.Key))
        {
            var edge = pair.Value;
            if (runs.Count > 0 && runs[^1] is var last && last.To == edge.From && last.Outward == edge.Outward &&
                last.Kind == edge.Kind && last.ModuleId == edge.ModuleId && last.OtherModuleId == edge.OtherModuleId)
                runs[^1] = last with { To = edge.To };
            else runs.Add(edge);
        }
        return runs;
    }

    private static void AddDoor(string cluster, Dictionary<string, string> owner, List<StudioWallSegment> walls,
        IndoorStudioModule[] modules, Func<Rect2, bool> doorClear)
    {
        const float width = IndoorStudioModule.DoorWidth, clearance = IndoorStudioModule.DoorClearance;
        // Floor-local Vector2.Y is +Z. A clockwise quarter turn sends +Z to -X.
        Vector2 Front(IndoorStudioModule module) => (module.QuarterTurns & 3) switch
        {
            0 => Vector2.Down, 1 => Vector2.Left, 2 => Vector2.Up, _ => Vector2.Right
        };
        var fronts = modules.Where(m => owner[m.ModuleId] == cluster).ToDictionary(m => m.ModuleId, Front);
        var candidates = walls.Where(w => w.Kind == StudioWallKind.Perimeter && owner[w.ModuleId] == cluster)
            .OrderByDescending(w => w.Outward == fronts[w.ModuleId]).ThenByDescending(w => w.ModuleId == cluster)
            .ThenByDescending(w => w.From.DistanceTo(w.To));
        foreach (var wall in candidates)
        {
            float spare = wall.From.DistanceTo(wall.To) - width;
            if (spare < 0) continue;
            var along = (wall.To - wall.From).Normalized();
            // Try the centre first, then walk outwards, including both extreme positions.
            int steps = (int)Math.Ceiling(spare * 2);
            for (int i = 0; i <= steps * 2; i++)
            {
                float delta = Math.Min(((i + 1) / 2) * .25f, spare * .5f);
                float offset = spare * .5f + (i % 2 == 0 ? delta : -delta);
                var a = wall.From + along * offset;
                var b = a + along * width;
                var reach = wall.Outward * clearance;
                var approach = new Rect2(a + new Vector2(Math.Min(0, reach.X), Math.Min(0, reach.Y)),
                    along * width + reach.Abs());
                if (modules.Any(m => m.ModuleId != wall.ModuleId && m.Bounds.Intersects(approach)) || !doorClear(approach)) continue;
                int index = walls.IndexOf(wall);
                walls[index] = wall with { From = a, To = b, Kind = StudioWallKind.Door };
                if (offset > .0001f) walls.Insert(index++, wall with { To = a });
                if (spare - offset > .0001f) walls.Insert(index + 1, wall with { From = b });
                return;
            }
        }
        // No legal entrance: the caller rejects the candidate snapshot.
    }
}
