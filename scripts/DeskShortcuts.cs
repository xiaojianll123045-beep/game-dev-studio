using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

internal static class DeskShortcuts
{
    internal const string Month = "month", AlternateMonth = "alternateMonth", Cards = "cards", QuickSave = "quickSave";
    // Offer keys without built-in desktop, camera, text editing or navigation actions.
    internal static readonly Key[] Choices = [Key.None, Key.N, Key.Enter, Key.C, Key.F3, Key.F4, Key.F5, Key.F7, Key.F8];
    private static readonly Dictionary<string, Key> Defaults = new() {
        [Month] = Key.Enter, [AlternateMonth] = Key.N, [Cards] = Key.C, [QuickSave] = Key.F5
    };
    internal static Dictionary<string, Key> Bindings { get; } = new(Defaults);
    internal static void Load(JsonElement root)
    {
        Bindings.Clear();
        foreach (var (id, fallback) in Defaults)
        {
            var key = root.TryGetProperty(nameof(DeskShortcuts), out var map) && map.ValueKind == JsonValueKind.Object &&
                map.TryGetProperty(id, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long code) &&
                Choices.Contains((Key)code) ? (Key)code : fallback;
            Bindings[id] = Bindings.ContainsValue(key) ? Key.None : key;
        }
    }
    internal static bool Matches(string id, InputEventKey key) => Bindings[id] != Key.None &&
        !key.CtrlPressed && !key.MetaPressed && !key.AltPressed && !key.ShiftPressed &&
        (key.Keycode == Key.KpEnter ? Key.Enter : key.Keycode) == Bindings[id];
    internal static bool AcceptsEnter(Control focus) => focus is BaseButton or Tree or ItemList or LineEdit or TextEdit;
}
