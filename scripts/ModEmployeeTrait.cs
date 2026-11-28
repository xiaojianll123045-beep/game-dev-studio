using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;

internal sealed record ModEmployeeTrait(string Id, string Name, string NameKey, string Text, string TextKey,
    string Icon, float Efficiency, float Fatigue, float SatisfactionDecay)
{
    internal string DisplayName => NameKey.Length > 0 && Loc.HasKey(NameKey) ? Loc.Tr(NameKey) : Name;
    internal string Description => TextKey.Length > 0 && Loc.HasKey(TextKey) ? Loc.Tr(TextKey) : Text;
}

public static class TraitModDB
{
    // Preserve the original public catalog for managed mods. A repeated ID replaces its slot.
    public static List<Dictionary<string, JsonElement>> CustomTraits { get; } = new();
    private static readonly Dictionary<string, int> Slots = new(StringComparer.Ordinal);
    private static readonly List<ModEmployeeTrait> Definitions = new();
    internal static int Count => Definitions.Count;
    internal static string IdAt(int index) => Definitions[index].Id;
    internal static ModEmployeeTrait Find(string id) => id != null && Slots.TryGetValue(id, out var slot) ? Definitions[slot] : null;
    internal static void Clear() { Slots.Clear(); Definitions.Clear(); CustomTraits.Clear(); }

    public static void MergeFromJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var row in doc.RootElement.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object) continue;
                string Field(string key, string fallback = "") => row.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;
                float Factor(string key) => !row.TryGetProperty(key, out var v) ? 1f
                    : v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var n) && float.IsFinite(n) && n >= 0 && n <= 100 ? n : float.NaN;
                string id = Field("id").Trim();
                var trait = new ModEmployeeTrait(id, Field("name", id), Field("name_key"), Field("description"), Field("description_key"),
                    Field("icon", "◆"), Factor("efficiency"), Factor("fatigue"), Factor("satisfaction_decay"));
                if (id.Length == 0 || !float.IsFinite(trait.Efficiency + trait.Fatigue + trait.SatisfactionDecay))
                { GD.PushWarning($"[Mod] Ignoring invalid employee trait '{id}'."); continue; }
                var fields = new Dictionary<string, JsonElement>();
                foreach (var kv in row.EnumerateObject()) fields[kv.Name] = kv.Value.Clone();
                if (Slots.TryGetValue(id, out int index)) { Definitions[index] = trait; CustomTraits[index] = fields; }
                else { Slots.Add(id, Definitions.Count); Definitions.Add(trait); CustomTraits.Add(fields); }
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { GD.PrintErr($"[Mod] traits.json: {e.Message}"); }
    }
}
