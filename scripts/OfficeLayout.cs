using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record OfficePlacement(string Id, int X, int Y, int Facing, int? EmployeeId = null);

public partial class RoomManager
{
    public const int FurnitureEffectCap = 20;
    private readonly Dictionary<Vector2I, OfficePlacement> _furniture = new();
    private readonly Dictionary<Vector2I, Node3D> _models = new();
    private readonly Dictionary<OfficeEffect, int> _effectPoints = new();
    public int TotalCapacity { get; private set; }
    internal int FreeWorkstations => Math.Max(0, TotalCapacity - _empMgr.Employees.Count);
    internal const int CrowdedDeskNeighbors = 3;
    internal const int CrowdedDeskMonthlyLoss = 3;
    internal event Action LayoutChanged;
    internal IReadOnlyDictionary<Vector2I, Node3D> FurnitureModels => _models;
    private bool _legacyDesks;
    public int FurnitureCount => _furniture.Count;
    public Vector2I GridSize => StudioRoom.BuildGridSize(CurrentTier);
    public bool OnPlot(Vector2I cell) => cell.X >= 0 && cell.Y >= 0 && cell.X < GridSize.X && cell.Y < GridSize.Y;
    public Vector3 CellCenter(Vector2I cell) => StudioRoom.BuildCellCenter(CurrentTier, cell);
    public OfficePlacement FurnitureAt(Vector2I cell) => _furniture.GetValueOrDefault(cell);
    internal IEnumerable<KeyValuePair<Vector2I, OfficePlacement>> CrowdedDesks()
    {
        foreach (var entry in _furniture)
        {
            if (entry.Value.Id != OfficeFurniture.WorkstationId) continue;
            int neighbors = 0;
            for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                    if ((x != 0 || y != 0) && FurnitureAt(entry.Key + new Vector2I(x, y))?.Id == OfficeFurniture.WorkstationId)
                        neighbors++;
            if (neighbors >= CrowdedDeskNeighbors) yield return entry;
        }
    }

    public int FurniturePoints(OfficeEffect effect)
    {
        if (!GameplayInterceptors.Listening("office.effect")) return BaseFurniturePoints(effect);
        return (int)GameplayInterceptors.Number("office.effect", new() { ["effect"] = effect.ToString() },
            () => BaseFurniturePoints(effect), 0, 10000);
    }

    private int BaseFurniturePoints(OfficeEffect effect) => Math.Min(FurnitureEffectCap, _effectPoints.GetValueOrDefault(effect));
    public void ShowBuildFloor(bool active) { if (IsInstanceValid(_house)) _house.BuildingMode = active; }

    public bool PlaceFurniture(string id, Vector2I cell, int facing)
    {
        var item = OfficeFurniture.Find(id);
        if (item == null || !OnPlot(cell) || _furniture.ContainsKey(cell) || (item.Price > 0 && !_res.SpendMoney(item.Price, "office_furniture"))) return false;
        RegisterItem(item, cell, facing);
        ShowPlacedItem(cell);
        if (id == OfficeFurniture.WorkstationId && _characters.Count < _empMgr.Employees.Count) SpawnEmployees();
        LayoutChanged?.Invoke();
        return true;
    }

    private void RegisterItem(OfficeItem item, Vector2I cell, int facing, int? occupant = null)
    {
        bool workstation = item.Id == OfficeFurniture.WorkstationId;
        _furniture[cell] = new(item.Id, cell.X, cell.Y, facing & 3, workstation ? occupant : null);
        if (workstation) TotalCapacity++;
        if (item.Effect != OfficeEffect.None) _effectPoints[item.Effect] = _effectPoints.GetValueOrDefault(item.Effect) + item.Points;
    }

    public bool MoveFurniture(Vector2I from, Vector2I to, int facing)
    {
        if (!_furniture.TryGetValue(from, out var item) || !OnPlot(to) || (from != to && _furniture.ContainsKey(to))) return false;
        _furniture.Remove(from);
        _furniture[to] = item with { X = to.X, Y = to.Y, Facing = facing & 3 };
        if (_models.Remove(from, out var model)) { _models[to] = model; Pose(model, to); }
        if (item.EmployeeId is int id && _characters.Find(c => c.Employee.Id == id) is { } employee)
            PoseEmployee(employee, _furniture[to]);
        LayoutChanged?.Invoke();
        return true;
    }

    public bool SellFurniture(Vector2I cell)
    {
        if (!_furniture.TryGetValue(cell, out var placement) || !CanRemoveFurniture(placement)) return false;
        bool reassign = DeskOccupied(placement);
        _furniture.Remove(cell);
        if (placement.Id == OfficeFurniture.WorkstationId) TotalCapacity--;
        var item = PlacedItem(placement.Id);
        if (item.Effect != OfficeEffect.None) _effectPoints[item.Effect] -= item.Points;
        if (_models.Remove(cell, out var model)) { model.Hide(); model.QueueFree(); }
        if (reassign) SpawnEmployees();
        LayoutChanged?.Invoke();
        if (item.Price > 0) _res.EarnMoney(item.Price / 2, "office_resale");
        return true;
    }

    internal bool CanRemoveFurniture(OfficePlacement p) => p != null && (!DeskOccupied(p) || FreeWorkstations > 0);

    internal bool DeskOccupied(OfficePlacement p) => p?.EmployeeId is int id && _empMgr.Employees.Any(e => e.Id == id);

    // Old saves reserved the back half for automatic desks. Fill free cells there first.
    private void SupplyDesks(int target)
    {
        var grid = GridSize;
        var columns = Enumerable.Range(0, grid.X).OrderBy(x => Math.Abs(2 * x + 1 - grid.X)).ToArray();
        for (int y = grid.Y - 1; y >= 0 && TotalCapacity < target; y--)
            foreach (int x in columns)
            {
                var cell = new Vector2I(x, y);
                if (!_furniture.ContainsKey(cell)) RegisterItem(OfficeFurniture.Find(OfficeFurniture.WorkstationId), cell, 0);
                if (TotalCapacity == target) break;
            }
    }

    private Dictionary<int, OfficePlacement> AssignDesks()
    {
        var roster = _empMgr.Employees;
        var ids = roster.Select(e => e.Id).ToHashSet();
        var assigned = new Dictionary<int, OfficePlacement>();
        var available = new Queue<Vector2I>();
        foreach (var (cell, desk) in _furniture.Where(p => p.Value.Id == OfficeFurniture.WorkstationId)
            .OrderByDescending(p => p.Key.Y).ThenBy(p => p.Key.X))
        {
            if (desk.EmployeeId is int id && ids.Contains(id) && assigned.TryAdd(id, desk)) continue;
            if (desk.EmployeeId.HasValue) _furniture[cell] = desk with { EmployeeId = null };
            available.Enqueue(cell);
        }
        foreach (var employee in roster)
            if (!assigned.ContainsKey(employee.Id) && available.TryDequeue(out var cell))
                assigned[employee.Id] = _furniture[cell] = _furniture[cell] with { EmployeeId = employee.Id };
        return assigned;
    }

    public string SerializeFurniture() => JsonSerializer.Serialize(_furniture.Values.OrderBy(p => p.Y).ThenBy(p => p.X));

    public void RestoreFurniture(JsonElement room)
    {
        foreach (var model in _models.Values)
            if (IsInstanceValid(model)) { model.Hide(); model.QueueFree(); }
        _models.Clear();
        _furniture.Clear();
        _effectPoints.Clear();
        TotalCapacity = 0;
        _legacyDesks = room.ValueKind != JsonValueKind.Object || !ReadInt(room, "WorkstationLayout", out int version) || version < 1;
        if (room.ValueKind != JsonValueKind.Object || !room.TryGetProperty("Furniture", out var data) || data.ValueKind != JsonValueKind.Array) return;
        foreach (var entry in data.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("Id", out var id) || id.ValueKind != JsonValueKind.String || PlacedItem(id.GetString()) is not { } item ||
                !ReadInt(entry, "X", out int x) || !ReadInt(entry, "Y", out int y)) continue;
            var cell = new Vector2I(x, y);
            if (!OnPlot(cell) || _furniture.ContainsKey(cell)) continue;
            ReadInt(entry, "Facing", out int facing);
            RegisterItem(item, cell, facing, ReadInt(entry, "EmployeeId", out int employee) ? employee : null);
        }
    }

    internal static OfficeItem PlacedItem(string id) => OfficeFurniture.Find(id) ??
        (SupporterCosmetics.IsDecoration(id) ? SupporterCosmetics.Unavailable(id) : null);

    private static bool ReadInt(JsonElement entry, string key, out int value)
    {
        value = 0;
        return entry.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out value);
    }

    private void RebuildFurniture()
    {
        // Models are children of the previous shell and are freed with it.
        _models.Clear();
        foreach (var cell in _furniture.Keys) ShowPlacedItem(cell);
        LayoutChanged?.Invoke();
    }

    private void ShowPlacedItem(Vector2I cell)
    {
        if (!IsInstanceValid(_house)) return;
        var model = OfficeFurniture.CreateModel(PlacedItem(_furniture[cell].Id));
        _house.AddChild(model);
        _models[cell] = model;
        Pose(model, cell);
        if (SupporterCosmetics.IsDecoration(_furniture[cell].Id)) _gm.SetUpExhibit(_furniture[cell].Id, model);
    }

    private void Pose(Node3D model, Vector2I cell)
    {
        model.Position = CellCenter(cell);
        model.Rotation = new Vector3(0, _furniture[cell].Facing * Mathf.Pi / 2, 0);
    }
}
