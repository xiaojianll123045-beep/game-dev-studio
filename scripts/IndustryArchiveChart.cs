using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

// Rectangles partition the inset in proportion to captured module areas. Zero-area modules take no pixels.
internal partial class IndustryArchiveThumbnail : Control
{
    internal IReadOnlyDictionary<string, double> Areas;
    internal int Month;
    internal int? Score;
    internal bool IsGame;
    private static readonly Color[] Inks = [new("40897d"), new("b4c6a0"), new("d59a58"), new("718f9e"), new("63938c"), new("d3bb78"), new("809276")];
    internal static string ModuleName(string id) => id switch {
        "core" => Loc.Tr("campus.window.module.core"), "io" => "I/O", "mmu" => "MMU", "rom" => "ROM",
        "cache" => Loc.Tr("campus.window.module.cache"), "array" => Loc.Tr("campus.window.module.array"), "spare" => Loc.Tr("campus.window.module.spare"), _ => id };

    public override void _Draw()
    {
        if (Size.X < 10 || Size.Y < 10) return;
        var frame = new Rect2(Vector2.Zero, Size);
        var inner = frame.Grow(-5);
        DrawRect(frame, Areas == null ? new Color("e8dfc8") : new Color("244642"));
        if (Areas != null) {
            var parts = Areas.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).ToArray();
            void Tile(Rect2 box, int first, int end, double weight) {
                if (end - first == 1) {
                    DrawRect(box, Inks[first % Inks.Length]); DrawRect(box, new Color("284740"), false, 1);
                    return;
                }
                int split = first + 1;
                double left = parts[first].Value;
                while (split < end - 1 && left + parts[split].Value * .5 < weight * .5) left += parts[split++].Value;
                float ratio = (float)(left / weight);
                Vector2 firstSize = box.Size; bool wide = firstSize.X >= firstSize.Y;
                if (wide) firstSize.X *= ratio; else firstSize.Y *= ratio;
                Vector2 shift = wide ? new Vector2(firstSize.X, 0) : new Vector2(0, firstSize.Y);
                Tile(new(box.Position, firstSize), first, split, left);
                Tile(new(box.Position + shift, box.Size - shift), split, end, weight - left);
            }
            if (parts.Length > 0) Tile(inner, 0, parts.Length, parts.Sum(kv => kv.Value));
        } else {
            DrawRect(inner, new Color("f6f0df"));
            float width = inner.Size.X - 12;
            DrawLine(new(10, 14), new(10 + width, 14), WorkspaceUi.Ink, 2);
            DrawString(ThemeDB.FallbackFont, new(10, 32), IsGame && Score is int score ? $"{score}/100" : $"{Month % 12 + 1:00}", fontSize: 13, modulate: WorkspaceUi.Ink);
            if (Score.HasValue) {
                DrawRect(new(10, Size.Y - 18, width, 6), new Color("c8ccb9"));
                DrawRect(new(10, Size.Y - 18, width * Score.Value / 100f, 6), WorkspaceUi.Accent);
            } else {
                for (int i = 0; i < 12; i++) {
                    float x = 10 + width * i / 12;
                    DrawLine(new(x, Size.Y-18), new(x, Size.Y-10), i == Month % 12 ? WorkspaceUi.Accent : WorkspaceUi.Muted, i == Month % 12 ? 3 : 1);
                }
            }
        }
        DrawRect(frame.Grow(-1), WorkspaceUi.Muted, false, 1);
    }
}

public partial class GameManager
{
    private static bool ArchiveHasAttribution(IndustryArchiveDevice d) =>
        (long)d.NeutralOrders + d.PriceEffect + d.SdkEffect + d.FatigueEffect == d.Orders;

    private static void DrawArchiveOrders(VBoxContainer report, IndustryArchiveDevice device)
    {
        WorkspaceUi.Clear(report);
        var rows = new List<IndustryWaterfallRow>();
        double previous = 0;
        void To(string label, double after, bool total = false) {
            rows.Add(new(label, previous, after, Total: total)); previous = after;
        }
        if (ArchiveHasAttribution(device)) {
            To(ArchiveText("基准订单", "Neutral orders"), device.NeutralOrders, true);
            To(ArchiveText("定价影响", "Pricing"), previous + device.PriceEffect);
            To(ArchiveText("SDK 影响", "SDK"), previous + device.SdkEffect);
            To(ArchiveText("世代疲劳", "Generation fatigue"), previous + device.FatigueEffect);
        } else report.AddChild(WorkspaceUi.Text(ArchiveText("该批次仅留存订单与出货总数。", "Only booked orders and shipments were retained for this batch.")));
        To(ArchiveText("实际订单", "Orders placed"), device.Orders, true);
        To(ArchiveText("未交付订单", "Unfilled orders"), device.Units);
        To(ArchiveText("已出货", "Units shipped"), device.Units, true);
        var plot = new IndustryPostMortemOverview { Name = "WaterfallPlot", Rows = rows, Low = 0,
            High = rows.Max(r => Math.Max(r.Before, r.After)), CustomMinimumSize = new(0, 90) };
        report.AddChild(plot);
        for (int i = 0; i < rows.Count; i++) {
            var row = rows[i];
            string text = row.Total ? $"{row.After:N0}" : $"{row.After - row.Before:+#,##0;-#,##0;0}   ({row.Before:N0} → {row.After:N0})";
            var stop = WorkspaceUi.Text(row.Label + "  " + text, 13, row.After < row.Before ? WorkspaceUi.Warn : WorkspaceUi.Ink);
            stop.FocusMode = Control.FocusModeEnum.All;
            stop.SetMeta("report_row", i);
            stop.AccessibilityName = stop.Text;
            report.AddChild(stop);
        }
        EnableIndustryArchiveWaterfall(report);
    }

    // Shared renderer already provides arrows on the detailed rows. Add a compact inspection surface to its overview.
    internal static void EnableIndustryArchiveWaterfall(VBoxContainer parent)
    {
        if (parent.GetNodeOrNull<IndustryPostMortemOverview>("WaterfallPlot") is not { Rows.Count: > 0 } plot || plot.HasMeta("archive_interactive")) return;
        var stops = parent.GetChildren().OfType<Control>().Where(c => c.HasMeta("report_row")).ToArray();
        if (stops.Length != plot.Rows.Count) return;
        plot.SetMeta("archive_interactive", true);
        string hint = ArchiveText("点选图柱查看前后数值，方向键可切换。", "Select a bar to inspect its values. Use the arrow keys to move.");
        var readout = WorkspaceUi.Text(hint, 13, WorkspaceUi.Ink);
        readout.Name = "ArchiveStepDetail";
        parent.AddChild(readout);
        parent.MoveChild(readout, plot.GetIndex() + 1);
        plot.FocusMode = Control.FocusModeEnum.All;
        plot.MouseFilter = Control.MouseFilterEnum.Pass;
        plot.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        plot.AccessibilityName = hint;
        int pinned = -1;
        void Inspect(int index) {
            plot.Selected = index;
            plot.QueueRedraw();
            readout.Text = index < 0 ? hint : stops[index].AccessibilityName;
            plot.AccessibilityDescription = readout.Text;
        }
        int Hit(float x) {
            int i = Math.Clamp((int)Math.Floor((x - 2) / Math.Max(1, plot.Size.X - 4) * stops.Length), 0, stops.Length - 1);
            return plot.IsLayoutRtl() ? stops.Length - i - 1 : i;
        }
        void Pin(int index) { pinned = index; plot.GrabFocus(); Inspect(index); plot.AcceptEvent(); }
        plot.MouseExited += () => Inspect(pinned);
        plot.FocusEntered += () => Inspect(pinned < 0 ? 0 : pinned);
        plot.FocusExited += () => Inspect(pinned);
        plot.GuiInput += input => {
            switch (input) {
                case InputEventMouseMotion motion: Inspect(Hit(motion.Position.X)); break;
                case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click: Pin(Hit(click.Position.X)); break;
                case InputEventScreenTouch { Pressed: true } touch: Pin(Hit(touch.Position.X)); break;
                case InputEventKey { Pressed: true } key:
                    int current = Math.Max(0, plot.Selected);
                    int next = key.Keycode switch {
                        Key.Home => 0, Key.End => stops.Length - 1, Key.Up => current - 1, Key.Down => current + 1,
                        Key.Left => current + (plot.IsLayoutRtl() ? 1 : -1), Key.Right => current + (plot.IsLayoutRtl() ? -1 : 1),
                        Key.Enter or Key.Space => current, _ => int.MinValue };
                    if (next != int.MinValue) Pin(Math.Clamp(next, 0, stops.Length - 1));
                    break;
            }
        };
        for (int i = 0; i < stops.Length; i++) {
            int index = i; var stop = stops[i];
            stop.FocusEntered += () => { pinned = index; Inspect(index); };
            stop.GuiInput += input => {
                if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) { stop.GrabFocus(); Inspect(index); stop.AcceptEvent(); }
            };
        }
    }
}
