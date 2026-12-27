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
        if (language == "meow_ja") yield return "ja";
        if (language == "lzh") yield return "zh_TW";
        if (language is "lzh" or "zh_TW" or "meow_zh") yield return "zh";
        if (language != "en") yield return "en";
        if (language is not ("zh" or "zh_TW" or "lzh" or "meow_zh")) yield return "zh";
    }

    private static readonly Dictionary<(string Folder, string Language), Dictionary<string, string>> PackageLocales = new();
    internal static void ForgetPackageLocales() => PackageLocales.Clear();
    internal static string PackageText(string folder, string key)
    {
        if (string.IsNullOrEmpty(key)) return key ?? "";
        if (!string.IsNullOrEmpty(folder))
            foreach (string language in new[] { Loc.CurrentLangCode, "en", "zh" }.Distinct(StringComparer.Ordinal))
            {
                if (string.IsNullOrEmpty(language) || language.Length > 32 ||
                    !language.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) continue;
                var cacheKey = (folder, language);
                if (!PackageLocales.TryGetValue(cacheKey, out var map))
                {
                    using var file = FileAccess.Open(folder.PathJoin($"locales/{language}.json"), FileAccess.ModeFlags.Read);
                    map = new(StringComparer.Ordinal);
                    if (file != null && file.GetLength() <= 2 * 1024 * 1024)
                        try
                        {
                            using var doc = JsonDocument.Parse(file.GetAsText());
                            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                                foreach (var item in doc.RootElement.EnumerateObject().Take(4096))
                                    if (item.Value.ValueKind == JsonValueKind.String)
                                        map[item.Name] = item.Value.GetString();
                        }
                        catch (JsonException ex) { GD.PushWarning($"[DLC] Invalid package locale {language}: {ex.Message}"); }
                    if (PackageLocales.Count >= 256) PackageLocales.Clear();
                    PackageLocales[cacheKey] = map;
                }
                if (map.TryGetValue(key, out string text) && !string.IsNullOrEmpty(text)) return text;
            }
        return Loc.Tr(key) ?? key;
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
