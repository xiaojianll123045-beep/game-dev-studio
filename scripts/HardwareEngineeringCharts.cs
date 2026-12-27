using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal readonly record struct HardwareEngineeringCell(int X, int Y, int Bin);
internal static class HardwareEngineeringMap
{
    // Keep the N centermost cells, then rank by a stable spatial hash. As yield improves, the
    // same wafer recovers cells. The image conserves both the die count and integer bin totals.
    internal static HardwareEngineeringCell[] Cells(HardwareEngineeringWafer wafer)
    {
        int cols = wafer.Cols;
        uint Mix(int cell) {
            uint x = (uint)cell + 0x9e3779b9u;
            x ^= x >> 16; x *= 0x85ebca6bu; x ^= x >> 13; x *= 0xc2b2ae35u; return x ^ (x >> 16);
        }
        var ordered = Enumerable.Range(0, cols * cols).OrderBy(i => {
            double x = 2 * (i % cols) + 1 - cols, y = 2 * (i / cols) + 1 - cols;
            return x * x + y * y;
        }).ThenBy(Mix).Take(wafer.Dies).OrderBy(Mix);
        int green = (int)Math.Round(wafer.Dies * wafer.Flagship), good = (int)Math.Round(wafer.Dies * (wafer.Flagship + wafer.Cut));
        return ordered.Select((i, n) => new HardwareEngineeringCell(i % cols, i / cols, n < green ? 0 : n < good ? 1 : 2)).ToArray();
    }
}

// One draw surface per diagram. The map never creates a Godot node per die.
internal static class HardwareEngineeringCharts
{
    private static readonly Color[] Bins = [new("#36ab81"), new("#e7b052"), new("#c45860")];
    private static readonly Color[] Modules = [new("#395679"), new("#456983"), new("#695787"), new("#696f77"), new("#288572"), new("#37758d"), new("#bf8b42")];
    private static Control Surface(Container parent, string name, int height) {
        var plot = new Control { Name = name, CustomMinimumSize = new(0, height), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        parent.AddChild(plot);
        plot.Resized += plot.QueueRedraw;
        return plot;
    }
    internal static void Wafer(Container parent, HardwareEngineeringWafer wafer)
    {
        var plot = Surface(parent, "WaferMap", 190);
        var cells = HardwareEngineeringMap.Cells(wafer);
        plot.Draw += () => {
            float diameter = Math.Min(plot.Size.X, plot.Size.Y) - 6;
            if (diameter <= 0) return;
            var origin = (plot.Size - Vector2.One * diameter) / 2;
            plot.DrawCircle(plot.Size / 2, diameter / 2, new Color("#172833"));
            float pitch = diameter / Math.Max(1, wafer.Cols);
            foreach (var cell in cells) plot.DrawRect(new Rect2(origin + new Vector2(cell.X, cell.Y) * pitch, Vector2.One * (pitch - Math.Min(.8f, pitch * .12f))), Bins[cell.Bin]);
        };
    }
    internal static void Die(Container parent, HardwareEngineeringDie die, int height = 176)
    {
        var plot = Surface(parent, "DieShot", height);
        var modules = die.Modules.Where(m => m.Area > 0).ToArray();
        plot.Draw += () => {
            // Bounded increasing footprint keeps area changes visible even for large floorplans.
            float edge = (float)Math.Sqrt(die.Total / (die.Total + 80));
            var size = new Vector2(Math.Min(plot.Size.X, plot.Size.Y * 2), plot.Size.Y) * edge;
            void Split(int start, int end, double sum, Rect2 rect) {
                if (end - start == 1) {
                    var module = modules[start]; int color = Array.FindIndex(die.Modules, m => m.Id == module.Id);
                    plot.DrawRect(rect, Modules[color]); plot.DrawRect(rect, new Color("#152733"), false, 1);
                    string label = IndustryArchiveThumbnail.ModuleName(module.Id);
                    if (rect.Size.X > label.Length * 9 && rect.Size.Y >= 18) plot.DrawString(ThemeDB.FallbackFont, rect.Position + new Vector2(3, 14), label, HorizontalAlignment.Left, -1, 11, Colors.White);
                    return;
                }
                int mid = start + 1; double left = modules[start].Area;
                while (mid + 1 < end && Math.Abs(left + modules[mid].Area - sum / 2) < Math.Abs(left - sum / 2)) left += modules[mid++].Area;
                bool horizontal = rect.Size.X >= rect.Size.Y;
                var delta = horizontal ? new Vector2(rect.Size.X * (float)(left / sum), 0) : new Vector2(0, rect.Size.Y * (float)(left / sum));
                Split(start, mid, left, new(rect.Position, horizontal ? new(delta.X, rect.Size.Y) : new(rect.Size.X, delta.Y)));
                Split(mid, end, sum - left, new(rect.Position + delta, rect.Size - delta));
            }
            if (size.X > 0) Split(0, modules.Length, die.Total, new((plot.Size - size) / 2, size));
        };
    }
    internal static void Bar(Container parent, string name, HardwareEngineeringBar bar, HardwareEngineeringBar? ghost, bool pressure = false)
    {
        var plot = Surface(parent, name, 14);
        plot.Draw += () => {
            float w = plot.Size.X, os = (float)Math.Clamp(bar.Os, 0, 1) * w, used = (float)Math.Clamp(bar.Os + bar.App, 0, 1) * w;
            plot.DrawRect(new Rect2(0, 0, w, 11), Bins[0]);
            plot.DrawRect(new Rect2(0, 0, os, 11), new Color("#467bc0"));
            plot.DrawRect(new Rect2(os, 0, used - os, 11), bar.Margin < 0 || pressure ? Bins[2] : Bins[1]);
            if (ghost is {} old) {
                float x = Math.Clamp((float)(old.Os + old.App), 0, 1) * Math.Max(0, w - 2);
                plot.DrawDashedLine(new(x, 0), new(x, 14), Colors.White, 2, 3);
            }
        };
    }
}
