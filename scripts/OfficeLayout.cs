using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record OfficePlacement(string Id, int X, int Y, int Facing, int? EmployeeId = null, int Seat = 0, bool LegacyDesk = false)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool StarterWallDesk { get; init; }
    public int Width { get; init; } = 1;
    public int Height { get; init; } = 1;
    internal Vector2I Cell => new(X, Y);
    internal bool OnFloor => OfficeFurniture.IsFloorCovering(Id);
    internal Rect2I Footprint => new(Cell, (Facing & 1) == 0 ? new(Width, Height) : new(Height, Width));
}

public partial class GameManager
{
    internal CampusSurveyView ActiveGarageSurvey() => GarageSurvey(StarterGarageTitle, true);
}

public partial class RoomManager
{
    public const int FurnitureEffectCap = 20;
    private readonly Dictionary<Vector2I, OfficePlacement> _furniture = new();
    private readonly Dictionary<Vector2I, OfficePlacement> _floorCoverings = new();
    private OfficeEdit _lastOfficeEdit;
    private sealed record OfficeEdit(OfficePlacement[] Before, OfficePlacement[] After, int Month, float CashDelta);
    private readonly Dictionary<OfficeEffect, int> _effectPoints = new();
    internal int PhysicalDeskCount { get; private set; }
    private int GeneralCapacity => PhysicalDeskCount + (_gm?.CampusStudioSeats ?? 0);
    public int TotalCapacity => GeneralCapacity + (_gm?.StudioModules.Count(m => !m.PendingPlacement) ?? 0) * IndoorStudioModule.Capacity;
    internal int FreeWorkstations => _gm?.WorkplaceFreeSeats ?? Math.Max(0, GeneralCapacity - _empMgr.Employees.Count);
    internal const int CrowdedDeskNeighbors = 3;
    internal const int CrowdedDeskMonthlyLoss = 3;
    internal event Action LayoutChanged;
    private bool _legacyDesks;
    private bool _inheritingComputerDesks;
    public int FurnitureCount => _furniture.Count + _floorCoverings.Count;
    public Vector2I GridSize => InStarterGarage ? new(Rules.StarterGridColumns, Rules.StarterGridRows) : StudioRoom.BuildGridSize(CurrentTier);
    public bool CanPlaceWorkstationAt(Vector2I cell) => OnPlot(cell) && SolidFurnitureAt(cell) == null &&
        !StudioBlocked(new Rect2I(cell, Vector2I.One)) && (!InStarterGarage || PhysicalDeskCount < StarterGarageCapacity);
    internal bool StudioBlocked(Rect2I area) => _gm?.CheckStudioBuildBlock(1,
        new Rect2(area.Position.X, area.Position.Y, area.Size.X, area.Size.Y)) == true;
    public bool OnPlot(Vector2I cell) => cell.X >= 0 && cell.Y >= 0 && cell.X < GridSize.X && cell.Y < GridSize.Y;
    public OfficePlacement FurnitureAt(Vector2I cell) => SolidFurnitureAt(cell) ?? FloorCoveringAt(cell);
    internal OfficePlacement SolidFurnitureAt(Vector2I cell) => _furniture.GetValueOrDefault(cell) ??
        _furniture.Values.FirstOrDefault(p => p.Footprint.HasPoint(cell));
    internal OfficePlacement FloorCoveringAt(Vector2I cell) => _floorCoverings.GetValueOrDefault(cell) ??
        _floorCoverings.Values.FirstOrDefault(p => p.Footprint.HasPoint(cell));
    internal OfficePlacement[] FurnitureIn(Rect2I area) => _furniture.Values.Concat(_floorCoverings.Values)
        .Where(p => p.Footprint.Intersects(area)).ToArray();
    internal bool HasOfficeFurniture(string id) => _furniture.Values.Any(p => p.Id == id);
    internal IEnumerable<KeyValuePair<Vector2I, OfficePlacement>> CrowdedDesks()
    {
        var crowded=_gm?.WorkplaceCrowdingToday();
        if(crowded==null) yield break;
        foreach(var entry in _furniture) if(entry.Value.EmployeeId is int id && crowded.Contains(id)) yield return entry;
    }

    internal HashSet<int> LegacyCrowdedDeskEmployees()
    {
        var crowded = new HashSet<int>();
        foreach (var (cell, placement) in _furniture) {
            if (placement.Id != OfficeFurniture.WorkstationId || placement.EmployeeId is not int id) continue;
            int neighbors = 0;
            for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                    if ((x != 0 || y != 0) && FurnitureAt(cell + new Vector2I(x, y))?.Id == OfficeFurniture.WorkstationId)
                        neighbors++;
            if (neighbors >= CrowdedDeskNeighbors) crowded.Add(id);
        }
        return crowded;
    }

    public int FurniturePoints(OfficeEffect effect)
    {
        if (!GameplayInterceptors.Listening("office.effect")) return BaseFurniturePoints(effect);
        return (int)GameplayInterceptors.Number("office.effect", new() { ["effect"] = effect.ToString() },
            () => BaseFurniturePoints(effect), 0, 10000);
    }

    private int BaseFurniturePoints(OfficeEffect effect) => Math.Min(FurnitureEffectCap, _effectPoints.GetValueOrDefault(effect));

    public bool PlaceFurniture(string id, Vector2I cell, int facing)
    {
        var item = OfficeFurniture.Find(id);
        if (item == null || OfficeFurniture.ExtraRoom(id).HasValue) return false;
        var size = OfficeFurniture.Size(id);
        bool workstation = id == OfficeFurniture.WorkstationId;
        if (workstation && !CanPlaceWorkstationAt(cell)) return false;
        var placement = new OfficePlacement(id, cell.X, cell.Y, facing & 3, Seat: workstation ? checked(_nextDesk + 1) : 0)
            { Width = size.X, Height = size.Y };
        if (!Fits(placement, []) || !GarageEditFits([], [placement])) return false;
        float price = item.Price;
        if (price > 0 && !_res.SpendMoney(price, "office_furniture")) return false;
        ApplyEdit([], [placement], -price);
        return true;
    }

    internal bool PreviewOfficeEdit(OfficePlacement[] before, OfficePlacement[] after) =>
        after.All(p => Fits(p, before)) && GarageEditFits(before, after);

    private Dictionary<Vector2I, OfficePlacement> Layer(OfficePlacement placement) => placement.OnFloor ? _floorCoverings : _furniture;
    private bool Fits(OfficePlacement placement, IReadOnlyCollection<OfficePlacement> ignored, bool restoring = false) =>
        OnPlot(placement.Footprint.Position) && OnPlot(placement.Footprint.End - Vector2I.One) &&
        (restoring || !StudioBlocked(placement.Footprint) && !OfficeFurniture.ExtraRoom(placement.Id).HasValue) &&
        !Layer(placement).Values.Any(p => !ignored.Contains(p) && p.Footprint.Intersects(placement.Footprint));

    // Match CampusGaragePlacements before committing a purchase or a group move.
    internal CampusProp GarageCandidate(OfficePlacement p)
    {
        var grid = GridSize;
        float x = p.StarterWallDesk && p.X == 0 && p.Facing == 1 ? Rules.StarterDeskWallDistance :
            .10f + 5.80f * (p.X + .5f) / grid.X;
        float z = .14f + 5.08f * (p.Y + .5f) / grid.Y;
        string kind = p.Id == OfficeFurniture.WorkstationId ? "Office" : "plant";
        return new($"{kind}/garage/{p.X}/{p.Y}", x, z, p.Facing * 90)
            { VisualId = p.Id, Spacing = Math.Min(5.80f / grid.X, 5.08f / grid.Y) };
    }

    private bool GarageEditFits(OfficePlacement[] before, OfficePlacement[] after)
    {
        if (!InStarterGarage || after.All(p => p.OnFloor)) return true;
        var layout = new CampusLayoutAccess.GarageLayout(Rules, _gm.ActiveGarageSurvey());
        var others = _furniture.Values.Except(before).Select(GarageCandidate).ToList();
        foreach (var piece in after.Where(p => !p.OnFloor).Select(GarageCandidate)) {
            if (!layout.Fits(piece, others, _gm.CheckStudioBuildBlock)) return false;
            others.Add(piece);
        }
        return true;
    }

    private void RegisterItem(OfficeItem item, Vector2I cell, int facing, int? occupant = null, int seat = 0, bool legacy = false,
        int width = 1, int height = 1, bool starterWallDesk = false)
    {
        bool workstation = item.Id == OfficeFurniture.WorkstationId;
        var placement = new OfficePlacement(item.Id, cell.X, cell.Y, facing & 3, workstation ? occupant : null,
            workstation ? (seat > 0 ? seat : checked(_nextDesk + 1)) : 0, workstation && (_inheritingComputerDesks || legacy))
            { Width = width, Height = height, StarterWallDesk = starterWallDesk };
        AddPlacement(placement);
    }

    private void AddPlacement(OfficePlacement placement)
    {
        Layer(placement).Add(placement.Cell, placement);
        _nextDesk = Math.Max(_nextDesk, placement.Seat);
        if (placement.Seat > 0) PhysicalDeskCount++;
        AdjustFurniturePoints(placement, 1);
    }

    private void AdjustFurniturePoints(OfficePlacement placement, int sign)
    {
        var item = PlacedItem(placement.Id);
        if (item.Effect != OfficeEffect.None)
            _effectPoints[item.Effect] = _effectPoints.GetValueOrDefault(item.Effect) + sign * item.Points;
    }

    public bool MoveFurniture(Vector2I from, Vector2I to, int facing) => FurnitureAt(from) is { } item &&
        MoveFurniture([item], to - item.Cell, facing);

    internal bool MoveFurniture(OfficePlacement[] selected, Vector2I shift, int? facing = null)
    {
        if (!CurrentSelection(selected) || facing.HasValue && selected.Length != 1) return false;
        var moved = selected.Select(p => p with { X = p.X + shift.X, Y = p.Y + shift.Y, Facing = (facing ?? p.Facing) & 3 }).ToArray();
        if (moved.Any(p => !Fits(p, selected)) || !GarageEditFits(selected, moved)) return false;
        if (!selected.SequenceEqual(moved)) ApplyEdit(selected, moved, 0);
        return true;
    }

    public bool SellFurniture(Vector2I cell) => FurnitureAt(cell) is { } item && SellFurniture([item]);

    internal bool SellFurniture(OfficePlacement[] selected)
    {
        if (!CanSellFurniture(selected)) return false;
        int value = selected.Sum(FurnitureResale);
        if (value > 0) _res.EarnMoney(value, "office_resale");
        ApplyEdit(selected, [], value);
        return true;
    }

    private bool CurrentSelection(OfficePlacement[] selected) => selected.Length > 0 &&
        selected.Distinct().Count() == selected.Length && selected.All(p => Layer(p).GetValueOrDefault(p.Cell) == p);

    internal bool CanSellFurniture(OfficePlacement[] selected) => CurrentSelection(selected) &&
        selected.All(CanRemoveFurniture) && (selected.All(p => !DeskOccupied(p)) || selected.Count(p => p.Seat > 0) <= FreeWorkstations);

    internal bool HasOfficeUndo => _lastOfficeEdit?.Month == _gm.GameMonth;

    internal bool UndoOfficeEdit()
    {
        var edit = _lastOfficeEdit;
        if (!HasOfficeUndo) return false;
        var current = edit.After.Select(p => Layer(p).GetValueOrDefault(p.Cell)).ToArray();
        if (current.Where((p, i) => p == null || (p with { EmployeeId = edit.After[i].EmployeeId }) != edit.After[i]).Any() ||
            edit.Before.Any(p => !Fits(p, current)) || !GarageEditFits(current, edit.Before) || current.Where(p => p.Seat > 0 && !edit.Before.Any(b => b.Seat == p.Seat)).Any(p => !CanRemoveFurniture(p))) return false;
        if (edit.CashDelta > 0 && !_res.SpendMoney(edit.CashDelta, "office_furniture")) return false;
        if (edit.CashDelta < 0) _res.EarnMoney(-edit.CashDelta, "office_resale");

        var restored = edit.Before.Select(p => p.Seat > 0 && current.FirstOrDefault(c => c.Seat == p.Seat) is { } existing
            ? p with { EmployeeId = existing.EmployeeId } : p).ToArray();
        ApplyEdit(current, restored, 0);
        _lastOfficeEdit = null;
        return true;
    }

    private void ApplyEdit(OfficePlacement[] before, OfficePlacement[] after, float cashDelta)
    {
        foreach (var p in before)
        {
            Layer(p).Remove(p.Cell);
            if (p.Seat > 0) PhysicalDeskCount--;
            AdjustFurniturePoints(p, -1);
        }
        foreach (var p in after) AddPlacement(p);
        if (before.Concat(after).Any(p => p.Seat > 0)) AssignDesks();
        _lastOfficeEdit = new(before, after, _gm.GameMonth, cashDelta);
        RefreshGarageSafety();
        LayoutChanged?.Invoke();
    }

    internal static int FurnitureResale(OfficePlacement p) => OfficeFurniture.ExtraRoom(p.Id).HasValue ? 0 :
        (p.LegacyDesk ? OfficeComputerCatalog.Data.LegacyDeskPrice : PlacedItem(p.Id).Price) / 2;

    internal bool CanRemoveFurniture(OfficePlacement p) => p != null && (p.Seat == 0 || !_gm.HasInstalledComputer("desk/" + p.Seat)) &&
        (!DeskOccupied(p) || FreeWorkstations > 0);

    internal bool DeskOccupied(OfficePlacement p) => p?.EmployeeId is int id && _empMgr.Employees.Any(e => e.Id == id);

    // Old saves reserved the back half for automatic desks. Fill free cells there first.
    private void SupplyDesks(int target)
    {
        var grid = GridSize;
        var columns = Enumerable.Range(0, grid.X).OrderBy(x => Math.Abs(2 * x + 1 - grid.X)).ToArray();
        for (int y = grid.Y - 1; y >= 0 && PhysicalDeskCount < target; y--)
            foreach (int x in columns)
            {
                var cell = new Vector2I(x, y);
                if (SolidFurnitureAt(cell) == null && !StudioBlocked(new Rect2I(cell, Vector2I.One))) RegisterItem(OfficeFurniture.Find(OfficeFurniture.WorkstationId), cell, 0);
                if (PhysicalDeskCount == target) break;
            }
    }

    private void AssignDesks()
    {
        if (_gm?.RefreshWorkplaceRoster() == true) return;
        var roster = _empMgr.Employees;
        var ids = roster.Select(e => e.Id).ToHashSet();
        var assigned = new HashSet<int>();
        var available = new Queue<Vector2I>();
        foreach (var (cell, desk) in _furniture.Where(p => p.Value.Id == OfficeFurniture.WorkstationId)
            .OrderByDescending(p => p.Key.Y).ThenBy(p => p.Key.X))
        {
            if (desk.EmployeeId is int id && ids.Contains(id) && assigned.Add(id)) continue;
            if (desk.EmployeeId.HasValue) _furniture[cell] = desk with { EmployeeId = null };
            available.Enqueue(cell);
        }
        foreach (var employee in roster)
            if (assigned.Add(employee.Id) && available.TryDequeue(out var cell))
                _furniture[cell] = _furniture[cell] with { EmployeeId = employee.Id };
        _gm?.RefreshComputerAssignments();
    }

    internal int NextDesk => _nextDesk;

    public string SerializeFurniture() => JsonSerializer.Serialize(_furniture.Values.Concat(_floorCoverings.Values).OrderBy(p => p.Y).ThenBy(p => p.X).ThenBy(p => p.OnFloor));

    public void RestoreFurniture(JsonElement room)
    {
        _furniture.Clear();
        _floorCoverings.Clear();
        _lastOfficeEdit = null;
        _effectPoints.Clear();
        PhysicalDeskCount = 0;
        _nextDesk=room.ValueKind==JsonValueKind.Object && ReadInt(room,"NextDesk",out int last)?last:0;
        _inheritingComputerDesks=room.ValueKind!=JsonValueKind.Object || !ReadInt(room,"WorkstationLayout",out int layout) || layout<2;
        _legacyDesks = room.ValueKind != JsonValueKind.Object || !ReadInt(room, "WorkstationLayout", out int version) || version < 1;
        if (room.ValueKind != JsonValueKind.Object || !room.TryGetProperty("Furniture", out var data) || data.ValueKind != JsonValueKind.Array) return;
        foreach (var entry in data.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("Id", out var id) || id.ValueKind != JsonValueKind.String || PlacedItem(id.GetString()) is not { } item ||
                !ReadInt(entry, "X", out int x) || !ReadInt(entry, "Y", out int y)) continue;
            var cell = new Vector2I(x, y);
            ReadInt(entry, "Facing", out int facing);
            var size = OfficeFurniture.Size(item.Id);
            int width = ReadInt(entry, "Width", out int savedWidth) && savedWidth == size.X ? savedWidth : 1;
            int height = ReadInt(entry, "Height", out int savedHeight) && savedHeight == size.Y ? savedHeight : 1;
            var placement = new OfficePlacement(item.Id, x, y, facing & 3) { Width = width, Height = height };
            if (!Fits(placement, [], restoring: true)) continue;
            if (!ReadInt(entry, "Seat", out int seat)) ReadInt(entry, "SeatId", out seat);
            RegisterItem(item, cell, facing, ReadInt(entry, "EmployeeId", out int employee) ? employee : null,seat,entry.TryGetProperty("LegacyDesk",out var old) && old.ValueKind==JsonValueKind.True, width, height,
                entry.TryGetProperty(nameof(OfficePlacement.StarterWallDesk), out var wallDesk) && wallDesk.ValueKind == JsonValueKind.True);
        }
    }

    internal static OfficeItem PlacedItem(string id) => OfficeFurniture.Find(id) ??
        (SupporterCosmetics.IsDecoration(id) ? SupporterCosmetics.Unavailable(id) : null);

    private static bool ReadInt(JsonElement entry, string key, out int value)
    {
        value = 0;
        return entry.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out value);
    }
}
