using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

/// <summary>Mod 清单 — 每个 mod 文件夹根目录必须包含 mod.json</summary>
public class ModManifest
{
    public string Id { get; set; }          // 唯一标识（文件夹名）
    public string Name { get; set; } = Loc.Tr("modui.unnamed");
    public string Version { get; set; } = "1.0";
    public string Author { get; set; } = "";
    public string Description { get; set; } = "";
    public string Type { get; set; } = "data"; // language / script / data
    public List<string> Dependencies { get; set; } = new();
    public List<string> OptionalDependencies { get; set; } = new();
    public List<string> Conflicts { get; set; } = new();
    public string MinGameVersion { get; set; } = "0.1";
    public string IconPath { get; set; } = "";
    public string Folder { get; set; }      // 实际路径

    internal Dictionary<string, string> EmployeePortraits { get; } = new(StringComparer.Ordinal);

    internal string TypeLabel => Type switch
    {
        "script" => Loc.Tr("mod.script"),
        "language" => Loc.Tr("mod.lang"),
        "data" => Loc.Tr("mod.data"),
        _ => Type
    };

    public bool HasScripts => Type == "script";
    internal string MultiplayerEntry => HasScripts ? Folder + "/multiplayer.gd" : null;
    public bool IsLanguage => Type == "language";
    public bool IsData => Type == "data";

    public static ModManifest Load(string folderPath)
    {
        string id = folderPath.Split('/').LastOrDefault()?.Split('\\').LastOrDefault() ?? "unknown";
        string jsonPath = folderPath + "/mod.json";
        if (!Godot.FileAccess.FileExists(jsonPath)) return null;
        using var f = Godot.FileAccess.Open(jsonPath, Godot.FileAccess.ModeFlags.Read);
        if (f == null) return null;
        try
        {
            using var doc = JsonDocument.Parse(f.GetAsText());
            var r = doc.RootElement;
            var m = new ModManifest
            {
                Id = id,
                Folder = folderPath,
                Name = id,   // fallback: 文件夹名
                Version = GetStr(r, "version", "1.0"),
                Author = GetStr(r, "author", ""),
                Description = "",
                Type = GetStr(r, "type", "data"),
                MinGameVersion = GetStr(r, "min_game_version", "0.1"),
                IconPath = GetStr(r, "icon", ""),
                Dependencies = new List<string>(),
                Conflicts = new List<string>()
            };
            if (r.TryGetProperty("dependencies", out var deps))
                foreach (var d in deps.EnumerateArray()) m.Dependencies.Add(d.GetString());
            if (r.TryGetProperty("optional_dependencies", out var optDeps))
                foreach (var d in optDeps.EnumerateArray()) m.OptionalDependencies.Add(d.GetString());
            if (r.TryGetProperty("conflicts", out var confs))
                foreach (var c in confs.EnumerateArray()) m.Conflicts.Add(c.GetString());

            if (r.TryGetProperty("employee_portraits", out var portraits) && portraits.ValueKind == JsonValueKind.Object)
                foreach (var slot in portraits.EnumerateObject())
                    if (slot.Value.ValueKind == JsonValueKind.String) m.EmployeePortraits[slot.Name] = slot.Value.GetString();

            (m.Name, m.Description) = ReadDisplayText(folderPath, "mod", id);
            return m;
        }
        catch { return null; }
    }

    internal static (string Name, string Description) ReadDisplayText(string folder, string kind, string id)
    {
        string name = null, description = null;
        foreach (string suffix in new[] { "_" + Loc.CurrentLangCode, "_en", "" }.Distinct())
        {
            string path = $"{folder}/{kind}{suffix}.json";
            if (!FileAccess.FileExists(path)) continue;
            using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (file == null) continue;
            try
            {
                using var doc = JsonDocument.Parse(file.GetAsText());
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                if (root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) name ??= n.GetString();
                if (root.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String) description ??= d.GetString();
                if (name != null && description != null) break;
            }
            catch (JsonException) { /* Try the next manifest. */ }
        }
        return (name ?? id, description ?? "");
    }

    private static string GetStr(System.Text.Json.JsonElement e, string key, string fallback) =>
        e.TryGetProperty(key, out var v) ? v.GetString() ?? fallback : fallback;
}
