using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record OfficePlacement(string Id, int X, int Y, int Facing);

public partial class RoomManager
{
    public const int FurnitureEffectCap = 20;
    private readonly Dictionary<Vector2I, OfficePlacement> _furniture = new();
    private readonly Dictionary<Vector2I, Node3D> _models = new();
    private readonly Dictionary<OfficeEffect, int> _effectPoints = new();
    public int FurnitureCount => _furniture.Count;
    public Vector2I GridSize => StudioRoom.BuildGridSize(CurrentTier);
    public bool OnPlot(Vector2I cell) => cell.X >= 0 && cell.Y >= 0 && cell.X < GridSize.X && cell.Y < GridSize.Y;
    public Vector3 CellCenter(Vector2I cell) => StudioRoom.BuildCellCenter(CurrentTier, cell);
    public OfficePlacement FurnitureAt(Vector2I cell) => _furniture.GetValueOrDefault(cell);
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
        if (item == null || !OnPlot(cell) || _furniture.ContainsKey(cell) || !_res.SpendMoney(item.Price, "office_furniture")) return false;
        RegisterItem(item, cell, facing);
        ShowPlacedItem(cell);
        return true;
    }

    private void RegisterItem(OfficeItem item, Vector2I cell, int facing)
    {
        _furniture[cell] = new(item.Id, cell.X, cell.Y, facing & 3);
        if (item.Effect != OfficeEffect.None) _effectPoints[item.Effect] = _effectPoints.GetValueOrDefault(item.Effect) + item.Points;
    }

    public bool MoveFurniture(Vector2I from, Vector2I to, int facing)
    {
        if (!_furniture.TryGetValue(from, out var item) || !OnPlot(to) || (from != to && _furniture.ContainsKey(to))) return false;
        _furniture.Remove(from);
        _furniture[to] = item with { X = to.X, Y = to.Y, Facing = facing & 3 };
        if (_models.Remove(from, out var model)) { _models[to] = model; Pose(model, to); }
        return true;
    }

    public bool SellFurniture(Vector2I cell)
    {
        if (!_furniture.Remove(cell, out var placement)) return false;
        var item = OfficeFurniture.Find(placement.Id);
        if (item.Effect != OfficeEffect.None) _effectPoints[item.Effect] -= item.Points;
        if (_models.Remove(cell, out var model)) { model.Hide(); model.QueueFree(); }
        _res.EarnMoney(item.Price / 2, "office_resale");
        return true;
    }

    public string SerializeFurniture() => JsonSerializer.Serialize(_furniture.Values.OrderBy(p => p.Y).ThenBy(p => p.X));

    public void RestoreFurniture(JsonElement room)
    {
        foreach (var model in _models.Values)
            if (IsInstanceValid(model)) { model.Hide(); model.QueueFree(); }
        _models.Clear();
        _furniture.Clear();
        _effectPoints.Clear();
        if (room.ValueKind != JsonValueKind.Object || !room.TryGetProperty("Furniture", out var data) || data.ValueKind != JsonValueKind.Array) return;
        foreach (var entry in data.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("Id", out var id) || id.ValueKind != JsonValueKind.String || OfficeFurniture.Find(id.GetString()) is not { } item ||
                !ReadInt(entry, "X", out int x) || !ReadInt(entry, "Y", out int y)) continue;
            var cell = new Vector2I(x, y);
            if (!OnPlot(cell) || _furniture.ContainsKey(cell)) continue;
            ReadInt(entry, "Facing", out int facing);
            RegisterItem(item, cell, facing);
        }
    }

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
    }

    private void ShowPlacedItem(Vector2I cell)
    {
        if (!IsInstanceValid(_house)) return;
        var model = OfficeFurniture.CreateModel(OfficeFurniture.Find(_furniture[cell].Id));
        _house.AddChild(model);
        _models[cell] = model;
        Pose(model, cell);
    }

    private void Pose(Node3D model, Vector2I cell)
    {
        model.Position = CellCenter(cell);
        model.Rotation = new Vector3(0, _furniture[cell].Facing * Mathf.Pi / 2, 0);
    }
}
