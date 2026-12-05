using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using Map = Godot.Collections.Dictionary;

internal static class DlcText
{
    internal static IEnumerable<string> Languages(string language)
    {
        yield return language;
        if (language == "lzh") yield return "zh_TW";
        if (language is "lzh" or "zh_TW") yield return "zh";
        if (language != "en") yield return "en";
        if (language is not ("zh" or "zh_TW" or "lzh")) yield return "zh";
    }

    // In records with a stable id, Indonesian uses its regional tag to avoid the id field.
    internal static string RowLanguage(string code) => code == "id" ? "id_ID" : code;

    internal static string Field(JsonElement row, string key)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(key, out var item) || item.ValueKind != JsonValueKind.String) return null;
        string text = item.GetString();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static JsonDocument Read(string path)
    {
        if (!FileAccess.FileExists(path)) return null;
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null) return null;
        try { return JsonDocument.Parse(file.GetAsText()); }
        catch (JsonException error) { GD.PushWarning($"[DLC] {path}: {error.Message}"); return null; }
    }

    internal static (string Name, string Description) Manifest(string folder, string id)
    {
        string name = null, description = null;
        foreach (string file in Languages(Loc.CurrentLangCode).Select(code => $"dlc_{code}.json").Append("dlc.json"))
        {
            using var doc = Read(folder.PathJoin(file));
            if (doc == null) continue;
            name ??= Field(doc.RootElement, "name");
            description ??= Field(doc.RootElement, "description");
            if (name != null && description != null) break;
        }
        return (name ?? id, description ?? "");
    }

    internal static Dictionary<string, JsonElement> ReadAchievements(string folder)
    {
        var entries = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        using var doc = Read(folder.PathJoin("achievements.json"));
        if (doc?.RootElement.ValueKind == JsonValueKind.Array)
            foreach (var row in doc.RootElement.EnumerateArray())
                if (Field(row, "id") is string id) entries.TryAdd(id, row.Clone());
        return entries;
    }

    internal static string AchievementField(DlcManifest dlc, string id, string field)
    {
        if (dlc == null || dlc.Rejection != null) return null;
        dlc.Achievements ??= ReadAchievements(dlc.Folder);
        if (!dlc.Achievements.TryGetValue(id, out var row)) return null;
        foreach (string code in Languages(Loc.CurrentLangCode))
            if (row.TryGetProperty(RowLanguage(code), out var translation) && Field(translation, field) is string text) return text;
        return null;
    }

    internal static string SavedTitle(Map game)
    {
        foreach (string code in Languages(Loc.CurrentLangCode))
            if (game.TryGetValue("title_" + code, out var value) && value.VariantType == Variant.Type.String &&
                !string.IsNullOrWhiteSpace(value.AsString())) return value.AsString();
        return null;
    }
}
