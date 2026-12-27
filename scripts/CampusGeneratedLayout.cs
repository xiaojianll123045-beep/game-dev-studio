using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// The index in GeneratedRooms matches the installation. Slot survives removal of other rooms.
public sealed class CampusRoomFurniture
{
    public int Slot { get; init; }
    public CampusProp[] Pieces { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ManagedOffice { get; init; }

    // Furniture and sockets use zero-based IDs. Workplace saves use the same ID plus one.
    internal IEnumerable<(int Number, CampusProp Desk)> Workstations() => Pieces
        .Where(CampusPieces.IsWorkstation)
        .Select(desk => (Id: int.Parse(desk.Kind.AsSpan(desk.Kind.LastIndexOf('/') + 1)), Desk: desk))
        .Where(seat => seat.Id < int.MaxValue).OrderBy(seat => seat.Id)
        .Select(seat => (seat.Id + 1, seat.Desk));
}

internal static class CampusGeneratedLayout
{
    internal static CampusProp[] CreatePieces(CampusRoom room, int slot, CampusRules rules)
    {
        if (CampusFacilityCatalog.Find(room.FacilityId) is {} facility)
            return CampusFacilityCatalog.Fixtures(facility, room, slot, rules).ToArray();
        // Original generic layouts, including the cell order in pre-catalog polygon saves.
        int count = Math.Min(room.Capacity(rules), room.Area / 3);
        int cols = Math.Max(1, room.Width / 2), rows = Math.Max(1, (count + cols - 1) / cols);
        var cells = new List<CampusPoint>();
        if (room.Outline != null) {
            for (int z = room.Z; z < room.Z + room.Depth; z++)
                for (int x = room.X; x < room.X + room.Width; x++)
                    if (CampusFootprint.Contains(room.Outline, new(x + .5, z + .5))) cells.Add(new(x + .5, z + .5));
            count = Math.Min(count, cells.Count);
        }
        var pieces = new CampusProp[count];
        for (int i = 0; i < count; i++) {
            var point = room.Outline == null ? new CampusPoint(room.X + (i % cols + .5f) * room.Width / cols,
                room.Z + (i / cols + .5f) * room.Depth / rows) : cells[i * cells.Count / count];
            pieces[i] = new($"{room.Use}/{slot}/{i}", (float)point.X, (float)point.Z, 0) { VisualId = room.Use.ToString() };
        }
        return pieces;
    }

    internal static CampusInterior Materialize(CampusInterior style, IReadOnlyList<CampusRoom> rooms, CampusRules rules)
    {
        style ??= new();
        if (style.GeneratedRooms != null) return style;
        var moved = style.MovedFurniture.Where(p => !GameManager.IsGarageSlot(CampusPieces.Slot(p)))
            .ToDictionary(CampusPieces.Slot, StringComparer.Ordinal);
        var records = new List<CampusRoomFurniture>(rooms.Count);
        for (int i = 0; i < rooms.Count; i++) {
            var pieces = CreatePieces(rooms[i], i, rules);
            for (int j = 0; j < pieces.Length; j++) {
                if (moved.Remove(pieces[j].Kind, out var saved)) pieces[j] = CampusPieces.Restore(pieces[j], saved);
            }
            records.Add(new() { Slot = i, Pieces = pieces });
        }
        if (moved.Count != 0) throw new JsonException("Unknown campus furniture slot");
        return style with { GeneratedRooms = records, NextRoomSlot = rooms.Count,
            MovedFurniture = style.MovedFurniture.Where(p => GameManager.IsGarageSlot(CampusPieces.Slot(p))).ToList() };
    }

    internal static bool Valid(CampusInterior style, IReadOnlyList<CampusRoom> rooms, CampusRules rules)
    {
        if (style.GeneratedRooms == null) return style.NextRoomSlot == 0;
        if (style.GeneratedRooms.Count != rooms.Count || style.NextRoomSlot < 0 || style.NextRoomSlot == int.MaxValue ||
            style.MovedFurniture.Any(p => !GameManager.IsGarageSlot(CampusPieces.Slot(p)))) return false;
        var slots = new HashSet<int>();
        for (int i = 0; i < rooms.Count; i++) {
            var record = style.GeneratedRooms[i];
            if (record?.Pieces == null || record.Slot < 0 || record.Slot >= style.NextRoomSlot || !slots.Add(record.Slot) ||
                record.Pieces.Length > rooms[i].Area || record.ManagedOffice && rooms[i].Use != CampusUse.Office) return false;
            string prefix = $"{rooms[i].Use}/{record.Slot}/";
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in record.Pieces) {
                if (p?.Kind == null || !p.Kind.StartsWith(prefix, StringComparison.Ordinal) || !ids.Add(p.Kind) ||
                    !int.TryParse(p.Kind.AsSpan(prefix.Length), out int id) || id < 0 || p.Kind != prefix + id ||
                    !float.IsFinite(p.X) || !float.IsFinite(p.Z) || !float.IsFinite(p.Angle) ||
                    p.X < 0 || p.X > rules.FloorWidth || p.Z < 0 || p.Z > rules.FloorDepth ||
                    !(p.VisualId == rooms[i].Use.ToString() || p.VisualId == CampusFacilityCatalog.Find(rooms[i].FacilityId)?.ArtId && p.VisualId != null ||
                      CampusPieces.Office.Contains(p.VisualId))) return false;
            }
        }
        return true;
    }

    internal static bool Edit(CampusInterior style, CampusProp original, CampusProp replacement)
    {
        for (int i = 0; i < style.GeneratedRooms.Count; i++) {
            var room = style.GeneratedRooms[i];
            int j = Array.FindIndex(room.Pieces, piece => piece.Kind == original.Kind);
            if (j < 0) continue;
            if (room.ManagedOffice && replacement == null) return false;
            var pieces = room.Pieces.ToList();
            if (replacement == null) pieces.RemoveAt(j);
            else pieces[j] = room.Pieces[j] with { X = replacement.X, Z = replacement.Z,
                Angle = replacement.Angle, VisualId = replacement.VisualId };
            style.GeneratedRooms[i] = new() { Slot = room.Slot, Pieces = pieces.ToArray(), ManagedOffice = room.ManagedOffice };
            return true;
        }
        return false;
    }
}

public partial class GameManager
{
    private static CampusInterior RoomLayout(CampusFloor floor, CampusInterior style, CampusRules rules = null) => style?.GeneratedRooms != null
        ? style : CampusGeneratedLayout.Materialize(style, floor.Rooms.Select(i => i.Room).ToArray(), rules ?? CR);

    // Monthly construction and vacancy replace the dictionary root. The undo journal captures
    // this reference only. No historical room or piece is mutated by a month close.
    private void SetCampusInterior(int id, CampusInterior style)
    {
        var layouts = _closingMonth ? new Dictionary<int, CampusInterior>(Industry.CampusInteriors) : Industry.CampusInteriors;
        if (style == null) layouts.Remove(id); else layouts[id] = style;
        Industry.CampusInteriors = layouts;
    }

    private bool InstallFurnishedRoom(CampusFloor floor, CampusRoom room, double index, bool managed)
    {
        if (InStarterGarage) return false;
        var access = FacilityAccess;
        if (!CampusFacilityCatalog.CanUse(room, access)) return false;
        var rules = FloorRules(floor);
        if (!room.Fits(rules) || StudioRoomBlocked(floor.Id, room) || floor.Rooms.Any(i => i.Room.Intersects(room))) return false;
        var style = RoomLayout(floor, Industry.CampusInteriors.GetValueOrDefault(floor.Id), rules);
        var draft = new CampusFloor { Id = floor.Id, TitleId = floor.TitleId, Corridors = floor.Corridors, Rooms = [..floor.Rooms, new(room, GameMonth, 0, 0)] };
        int slot = style.NextRoomSlot;
        var pieces = CampusGeneratedLayout.CreatePieces(room, slot, rules);
        if (managed) {
            pieces = FitManagedOffice(rules, floor, draft, room, style, pieces);
            if (pieces == null) return false;
        }
        if (room.Use == CampusUse.Office && pieces.Length != room.Capacity(rules)) return false;
        var candidate = style with { NextRoomSlot = checked(slot + 1), GeneratedRooms = [..style.GeneratedRooms,
            new CampusRoomFurniture { Slot = slot, Pieces = pieces, ManagedOffice = managed }] };
        if (!managed && ((room.FacilityId != null && pieces.Length == 0) || !CheckFittedInterior(draft, candidate, rules))) return false;
        if (!Estate.Install(rules, floor, room, GameMonth, index, PayCampus, access)) return false;
        SetCampusInterior(floor.Id, candidate);
        return true;
    }

    private CampusProp[] FitManagedOffice(CampusRules rules, CampusFloor floor, CampusFloor draft, CampusRoom room, CampusInterior style, CampusProp[] standard)
    {
        int seats = room.Capacity(rules);
        if (seats <= 0 || CampusFacilityCatalog.Find(room.FacilityId) is not { Use: CampusUse.Office } facility) return null;
        var spaces = draft.Spaces();
        // Resolve garage overrides against the live 2D grid, just as the desktop does.
        // Entries without a corresponding desk do not occupy a square or create a socket.
        var furniture = GenerateCampusFurniture(floor, style, floor.Id == 1 ? _roomMgr.CampusGaragePlacements() : []);
        var physical = style with { Props = style.Props.Where(p => !CampusPieces.IsDecoration(p)).ToList() };
        var existing = furniture.Select(CampusPieces.WorkstationFootprint).ToArray();
        var obstacles = existing.Concat(physical.Props).ToArray();
        if (!CampusLayoutAccess.ClearsNewRoom(rules, room, spaces, obstacles)) return null;
        // A new partition/door can intersect an old wall even with no desk near that wall.
        var seen = new CampusInterior { Props = physical.Props };
        foreach (var wall in style.Walls) {
            if (!CampusLayoutAccess.CanWall(rules, seen, new(wall.X, wall.Z), new(wall.EndX, wall.EndZ), existing, spaces)) return null;
            seen.Walls.Add(wall);
        }
        CampusLayoutAccess.DeskRoutes previousRoutes = null;
        bool Fits(CampusProp[] desks) {
            if (desks.Length != seats) return false;
            var fitted = existing.Concat(desks).ToArray();
            for (int i = 0; i < desks.Length; i++) {
                var desk = desks[i];
                if (desk.Kind != $"Office/{style.NextRoomSlot}/{i}" ||
                    !CampusLayoutAccess.FitsPiece(rules, physical, desk, fitted, desk, spaces)) return false;
            }
            var occupied = obstacles.Concat(desks).ToArray();
            if (!CampusLayoutAccess.Walkable(rules, spaces, style.Walls, occupied)) return false;
            var routes = new CampusLayoutAccess.DeskRoutes(rules, floor.Id, spaces, style.Walls, occupied);
            if (desks.Any(p => !routes.ChairApproach(p, out _))) return false;
            foreach (var desk in existing.Where(CampusPieces.IsWorkstation)) {
                if (routes.ChairApproach(desk, out _)) continue;
                previousRoutes ??= new CampusLayoutAccess.DeskRoutes(rules, floor.Id, floor.Spaces(), style.Walls, obstacles);
                if (previousRoutes.ChairApproach(desk, out _)) return false;
            }
            return true;
        }
        if (Fits(standard)) return standard;
        // Face the desks into longitudinal aisles. Leave a cross aisle at the corridor end.
        int rows = (int)((room.Depth - .5f) / (facility.Width + .12f));
        if (rows < 1) return null;
        int banks = (seats + rows - 1) / rows;
        if (room.Width / (float)banks < .11f + facility.Back + facility.Front + .08f) return null;
        bool south = room.Z >= rules.FloorDepth - rules.RoomDepth;
        foreach (bool mirror in new[] { false, true }) {
            var desks = new CampusProp[seats];
            for (int i = 0; i < seats; i++) {
                float x = (i / rows) * room.Width / (float)banks + facility.Back + .11f;
                float z = .14f + facility.Width / 2 + (i % rows) * (facility.Width + .12f);
                desks[i] = new($"Office/{style.NextRoomSlot}/{i}", room.X + (mirror ? room.Width - x : x),
                    room.Z + (south ? room.Depth - z : z), mirror ? 270 : 90) { VisualId = facility.ArtId };
            }
            if (Fits(desks)) return desks;
        }
        return null;
    }
}
