using Godot;
using System.Collections.Generic;

internal partial class CampusView
{
    // Topology normals are floor-local. Undo the module's clockwise rotation for art/preview bits.
    internal static int StudioLocalEdgeBit(Vector2 outward, int quarterTurns)
    {
        int edge = outward.X > 0 ? 1 : outward.X < 0 ? 3 : outward.Y > 0 ? 2 : 0;
        return 1 << ((edge - quarterTurns) & 3);
    }

    private sealed class StudioRoomVisual
    {
        internal readonly IndoorStudioModule Module;
        internal int Open, Doors, Equipped, Present;
        internal StudioRoomVisual(IndoorStudioModule module) => Module = module;
    }

    // Present only: append to the existing form batches, without retaining a second scene graph.
    private void DrawStudioRooms(StudioFloorSnapshot floor, Transform3D floorFrame)
    {
        if (floor == null || floor.Modules.Length == 0) return;
        var rooms = new Dictionary<string, StudioRoomVisual>(floor.Modules.Length);
        foreach (var module in floor.Modules)
            if (!module.PendingPlacement && module.FloorId == floor.FloorId)
                rooms.Add(module.ModuleId, new StudioRoomVisual(module));
        foreach (var seat in floor.Seats)
        {
            if (!rooms.TryGetValue(seat.ModuleId, out var room) || seat.Number < 1 || seat.Number > IndoorStudioSpec.Capacity) continue;
            int bit = 1 << (seat.Number - 1);
            if (seat.Equipped) room.Equipped |= bit;
            if (seat.Present) room.Present |= bit;
        }

        // Each segment has one owner even on a shared edge. Never infer a merge from room type.
        foreach (var wall in floor.WallSegments)
        {
            if (wall.Kind == StudioWallKind.HostWall || !rooms.TryGetValue(wall.ModuleId, out var owner)) continue;
            StudioRoomVisual other = null;
            if (wall.OtherModuleId != null) rooms.TryGetValue(wall.OtherModuleId, out other);
            int edge = StudioLocalEdgeBit(wall.Outward, owner.Module.QuarterTurns);
            if (wall.Kind == StudioWallKind.OpenSeam)
            {
                owner.Open |= edge;
                if (other != null) other.Open |= StudioLocalEdgeBit(-wall.Outward, other.Module.QuarterTurns);
                continue;
            }
            bool door = wall.Kind == StudioWallKind.Door;
            if (door) owner.Doors |= edge;
            var neighbour = wall.Kind == StudioWallKind.SharedPartition ? other : null;
            StudioWallArt(floorFrame, wall.From, wall.To, wall.Outward, owner.Module.Type,
                neighbour?.Module.Type, door, owner.Present != 0, neighbour != null && neighbour.Present != 0);
        }

        var saved = _frame;
        try
        {
            // Keep the backing above survey room decks (+.025), with edges on the exact half-metre grid.
            _frame = floorFrame * At(0, .045f, 0);
            foreach (var room in rooms.Values)
            {
                var m = room.Module;
                var bounds = m.Bounds;
                var centre = bounds.GetCenter();
                DrawStudioFloor(m.Type, centre.X, centre.Y, bounds.Size.X, bounds.Size.Y);
                var pose = floorFrame * StudioModulePose(new Vector3(centre.X, 0, centre.Y), m.QuarterTurns);
                BuildStudioTheme(pose, m.Type, room.Open, room.Doors, room.Equipped, room.Present);
            }
        }
        finally { _frame = saved; }
    }
}
