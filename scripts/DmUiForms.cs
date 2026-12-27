using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed partial class DmUi
    {
        private static string Money(decimal cents) => (cents / 100m).ToString("N2");
        private static long Cents(double value) => checked((long)Math.Round(value * 100));
        private static string Clean(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        private static string[] Parts(string text) => text.Split([',', '，', ';'],
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();

        private static VBoxContainer Box(Container host, string key)
        {
            var box = WorkspaceUi.Stack(2);
            box.SizeFlagsHorizontal = Control.SizeFlags.Fill;
            host.AddChild(box);
            Text(box, T(key), WorkspaceUi.Muted);
            return box;
        }

        private static LineEdit Input(Container host, string key, string value = null)
        {
            var field = new LineEdit { Name = "Dm_" + key, Text = value ?? "", AccessibilityName = T(key),
                CustomMinimumSize = new Vector2(180, 32), MaxLength = 2048 };
            Box(host, key).AddChild(field);
            return field;
        }

        private static SpinBox Number(Container host, string key, double value, double min = 0, double max = 1000000, double step = 1)
        {
            var input = new SpinBox { Name = "Dm_" + key, AccessibilityName = T(key), MinValue = min, MaxValue = max,
                Step = step, Value = value, CustomMinimumSize = new Vector2(158, 32) };
            Box(host, key).AddChild(input);
            return input;
        }

        private static SpinBox Amount(Container host, string key, long cents) => Number(host, key, cents / 100d, 0, 9000000000000d, 0.01);

        private static CheckBox Check(Container host, string key, bool value)
        {
            var check = new CheckBox { Name = "Dm_" + key, Text = T(key), ButtonPressed = value };
            host.AddChild(check);
            return check;
        }

        private void Preview(Container body, Action<VBoxContainer> draw)
        {
            var target = WorkspaceUi.Stack();
            Button(Row(body), "preview", () => { WorkspaceUi.Clear(target); draw(WorkspaceUi.Card(target)); }, true);
            body.AddChild(target);
        }
    }
}
