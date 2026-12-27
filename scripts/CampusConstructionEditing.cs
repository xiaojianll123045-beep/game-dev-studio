using System;
using System.Collections.Generic;
using System.Linq;

internal static class CampusConstructionEditing
{
    internal static CampusBuildPlan ConnectShaft(CampusBuildPlan plan, CampusBuildRules rules,
        int fromLevel, int toLevel, string kind, CampusPoint point)
    {
        var from = plan.Levels.Find(l => l.Id == fromLevel);
        var to = plan.Levels.Find(l => l.Id == toLevel);
        var lift = rules.Lifts.FirstOrDefault(l => l.Id == kind);
        if (from == null || to == null || from.Building != to.Building || from.Storey == to.Storey ||
            (lift == null && !CampusConstructionProjection.In(kind, CampusConstructionProjection.Stairs)))
            throw new CampusPlanError("alignment");

        int lowest = Math.Min(from.Storey, to.Storey), highest = Math.Max(from.Storey, to.Storey);
        var levels = plan.Levels.Where(l => l.Building == from.Building && l.Storey >= lowest && l.Storey <= highest)
            .OrderBy(l => l.Storey).ToArray();
        if (levels.LongLength != (long)highest - lowest + 1 || levels.Where((l, i) => l.Storey != lowest + i).Any())
            throw new CampusPlanError("alignment");
        if (lift != null && (levels.Length > lift.MaxStops ||
            (lift.MaxTravelM > 0 && levels.SkipLast(1).Sum(l => l.Height) > lift.MaxTravelM) ||
            levels.SkipLast(1).Any(l => l.Height < lift.MinRiseM || (lift.MaxRiseM > 0 && l.Height > lift.MaxRiseM))))
            throw new CampusPlanError("lift", kind);

        double width = lift?.ShaftM[0] ?? 1, depth = lift?.ShaftM[1] ?? 1;
        var shaft = CampusBoundary.Box(point.X - width / 2, point.Z - depth / 2, width, depth);
        var rooms = new List<CampusSpacePlan>();
        foreach (var level in levels)
        {
            var room = plan.Spaces.Find(s => s.Level == level.Id && CampusBoundary.Covers(s.Outline, shaft) &&
                !s.Cutouts.Any(c => CampusBoundary.Overlap(c, shaft)));
            if (room == null || !CampusBoundary.Covers(level.Outline, shaft) ||
                level.Voids.Any(c => CampusBoundary.Overlap(c, shaft)))
                throw new CampusPlanError("alignment", level.Id.ToString());
            rooms.Add(room);
        }
        if (plan.Openings.Any(e => e.At == point && (rules.Lifts.Any(l => l.Id == e.Kind) ||
            CampusConstructionProjection.In(e.Kind, CampusConstructionProjection.Stairs)) &&
            (rooms.Any(r => r.Id == e.From) || rooms.Any(r => r.Id == e.To))))
            throw new CampusPlanError("alignment");

        if (from.Storey > to.Storey) rooms.Reverse();
        var result = plan.Copy();
        int shaftId = checked(plan.Openings.Select(e => e.ShaftId).DefaultIfEmpty().Max() + 1);
        for (int i = 1; i < rooms.Count; i++)
            result.Openings.Add(new(result.NextOpening, rooms[i - 1].Id, rooms[i].Id, kind, point) { ShaftId = shaftId });
        return result;
    }

    internal static CampusBuildPlan CopyLevel(CampusBuildPlan plan, int sourceId, IEnumerable<int> targetIds)
    {
        var source = plan.Levels.Find(l => l.Id == sourceId) ?? throw new CampusPlanError("floor");
        var sourceRooms = plan.Spaces.Where(s => s.Level == source.Id).ToArray();
        var result = plan.Copy();
        foreach (int targetId in targetIds.Distinct())
        {
            var target = plan.Levels.Find(l => l.Id == targetId);
            if (target == null || target.Id == source.Id || result.Spaces.Any(s => s.Level == target.Id))
                throw new CampusPlanError("floor", targetId.ToString());
            var ids = new Dictionary<int, int>();
            foreach (var room in sourceRooms)
            {
                if (!CampusBoundary.Covers(target.Outline, room.Outline) ||
                    target.Voids.Any(hole => CampusBoundary.Overlap(hole, room.Outline)))
                    throw new CampusPlanError("boundary", targetId.ToString());
                int id = result.NextSpace;
                ids.Add(room.Id, id);
                result.Spaces.Add(room with { Id = id, Level = target.Id });
            }
            foreach (var terminal in plan.Terminals.Where(t => ids.ContainsKey(t.Space)))
                result.Terminals.Add(terminal with { Space = ids[terminal.Space] });
            foreach (var door in plan.Openings.Where(e => ids.ContainsKey(e.From) && CampusConstructionProjection.In(e.Kind, CampusConstructionProjection.Doors)))
            {
                if (ids.TryGetValue(door.To, out int peer))
                    result.Openings.Add(door with { Id = result.NextOpening, From = ids[door.From], To = peer });
                else if (door.To == 0 && target.Storey == 0 && CampusBoundary.Doorway(sourceRooms.First(r => r.Id == door.From).Outline, target.Outline, door.At))
                    result.Openings.Add(door with { Id = result.NextOpening, From = ids[door.From] });
            }
        }
        return result;
    }

    internal static CampusOpening DefaultDoor(CampusBuildPlan plan, CampusLevelPlan level, CampusSpacePlan room)
    {
        var destinations = plan.Spaces.Where(s => s.Level == level.Id && s.Id != room.Id)
            .OrderBy(s => s.Kind == "corridor" ? 0 : 1).ThenBy(s => s.Id)
            .Select(s => (s.Id, s.Outline)).ToList();
        if (level.Storey == 0) destinations.Add((0, level.Outline));
        foreach (var (id, outline) in destinations)
        foreach (var (a, b) in CampusBoundary.Edges(room.Outline))
        foreach (var span in CampusFootprint.Shared(a, b, outline))
        {
            double length = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));
            double ratio = (span.From + span.To) / (2 * length);
            var point = new CampusPoint(a.X + ratio * (b.X - a.X), a.Z + ratio * (b.Z - a.Z));
            if (CampusBoundary.Doorway(room.Outline, outline, point))
                return new(plan.NextOpening, room.Id, id, "single_door", point);
        }
        return null;
    }

    internal static CampusSpacePlan RoomAt(CampusBuildPlan plan, int level, CampusPoint point, bool onWall = false) =>
        plan.Spaces.FirstOrDefault(s => s.Level == level &&
            (onWall ? CampusBoundary.Rim(s.Outline, point) : CampusBoundary.Inside(s.Outline, point)) &&
            !s.Cutouts.Any(c => CampusBoundary.Inside(c, point) || CampusBoundary.Rim(c, point)));
}

// Keep the originating landing across floor changes and destination picks.
internal sealed record CampusOpeningSelection(int From, CampusPoint At, int To = 0, CampusPoint? Destination = null)
{
    internal CampusOpeningSelection Pick(CampusBuildPlan plan, int level, CampusPoint point, bool onWall = false)
    {
        var room = CampusConstructionEditing.RoomAt(plan, level, point, onWall);
        return room == null || room.Id == From ? this : this with { To = room.Id, Destination = point };
    }

    internal CampusOpening Create(int id, string kind, double bridgeWidth, int shaftId, double? pitDepth) =>
        new(id, From, To, kind, At, kind == "skybridge" ? Destination : null) {
            Width = kind == "skybridge" ? bridgeWidth : 1,
            ShaftId = shaftId,
            PitDepthM = pitDepth
        };
}
