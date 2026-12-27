using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Dict = Godot.Collections.Dictionary;

// Expose authored game tables, retaining dimensions, element types and original values for unloading.
[AttributeUsage(AttributeTargets.Field)]
internal sealed class GameplayTableAttribute(double min, double max) : Attribute
{
    internal double Min { get; } = min;
    internal double Max { get; } = max;
}

public partial class ModBridge
{
    private sealed record Table(Array Cells, GameplayTableAttribute Bounds);
    private static readonly Dictionary<string, Table> Tables = typeof(SoftwareMarket)
        .GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
        .Where(f => f.IsDefined(typeof(GameplayTableAttribute)))
        .ToDictionary(f => "software." + f.Name, f => new Table((Array)f.GetValue(null), f.GetCustomAttribute<GameplayTableAttribute>()));
    private readonly Dictionary<(string table, int row, int col), object> _originalCells = new();
    public Dict reflect_tables()
    {
        var result = new Dict();
        foreach (var (name, t) in Tables) result[name] = new Dict {
            ["rows"] = t.Cells.GetLength(0), ["columns"] = t.Cells.Rank == 1 ? 1 : t.Cells.GetLength(1),
            ["type"] = t.Cells.GetType().GetElementType().Name, ["min"] = t.Bounds.Min, ["max"] = t.Bounds.Max };
        return result;
    }
    private static int[] Indices(Table t, int row, int col)
    {
        if ((uint)row >= (uint)t.Cells.GetLength(0)) return null;
        if (t.Cells.Rank == 1) return col == 0 ? new[] {row} : null;
        return (uint)col < (uint)t.Cells.GetLength(1) ? new[] {row, col} : null;
    }
    public Variant reflect_cell(string table, int row, int col = 0)
    {
        if (!Tables.TryGetValue(table, out var t) || Indices(t,row,col) is not {} at) return default;
        return t.Cells.GetValue(at) switch { int i => (Variant)i, double d => (Variant)d, _ => default };
    }
    public bool reflect_set_cell(string table, int row, int col, Variant value)
    {
        if (DecisionReadOnly) return false;
        if (GameplayInterceptors.Active != _gameplayHooks || !Tables.TryGetValue(table, out var t) || Indices(t,row,col) is not {} at ||
            !GameplayInterceptors.Numeric(value, out double n) || n < t.Bounds.Min || n > t.Bounds.Max) return false;
        var type = t.Cells.GetType().GetElementType();
        if (type == typeof(int) && Math.Truncate(n) != n) return false;
        _originalCells.TryAdd((table,row,col), t.Cells.GetValue(at));
        t.Cells.SetValue(Convert.ChangeType(n, type, System.Globalization.CultureInfo.InvariantCulture), at);
        return true;
    }
    private void RestoreCells()
    {
        foreach (var ((name,row,col), value) in _originalCells) {
            var t = Tables[name]; t.Cells.SetValue(value, Indices(t,row,col));
        }
        _originalCells.Clear();
    }
}
