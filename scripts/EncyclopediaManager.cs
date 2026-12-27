using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class EncyclopediaManager : Node
{
    // Shared with hover hints, which can appear before a game scene is open.
    private static string _language;
    private static bool _fullCatalog;
    private static EncyclopediaData _current;
    internal static int Revision { get; private set; }

    private static readonly string[] Branches = {
        "ProgramBase", "Render2D", "Render3D", "Audio", "Network", "AI",
        "Platform", "GenreUnlock", "ThemeUnlock"
    };

    private static readonly string[] BranchNameKeys = {
        "tech.branch_prog", "tech.branch_2d", "tech.branch_3d", "tech.branch_audio", "tech.branch_network", "tech.branch_ai",
        "tech.branch_platform", "tech.branch_genre", "tech.branch_theme"
    };

    public override void _Ready()
    {
        GetData();
    }

    public void Reload()
    {
        _current = null;
        GetData();
    }

    private static EncyclopediaData LoadData(string lang)
    {
        string path = $"res://encyclopedia/{lang}.json";
        if (!Godot.FileAccess.FileExists(path))
        {
            path = "res://encyclopedia/en.json";
            if (!Godot.FileAccess.FileExists(path)) return new();
        }
        using var f = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
        if (f == null) return new();
        try
        {
            var data = JsonSerializer.Deserialize<EncyclopediaData>(f.GetAsText()) ?? new();
            data.mechanics.DeserializeItems();
            return data;
        }
        catch (JsonException error)
        {
            GD.PushError($"{path}: {error.Message}");
            return lang != "en" ? LoadData("en") : new();
        }
    }

    internal static EncyclopediaData GetData()
    {
        string code = Loc.CurrentLangCode;
        if (_current != null && _language == code && _fullCatalog == Loc.CatalogReady) return _current;
        var data = LoadData(code);
        TermEntries.Append(data.mechanics.Items);
        _current = data;
        _fullCatalog = Loc.CatalogReady;
        _language = code;
        Revision++;
        return data;
    }

    // The guide predates the current project wizard IDs. Resolve by ID, not list position.
    internal static string GenreLabel(string id) => Loc.Tr("genre." + (id switch
    {
        "VNA" => "VIS", "PTY" => "ETC", "CIN" => "MOV", _ => id
    }));

    internal static string ThemeLabel(string id) => Loc.Tr("theme." + (id switch
    {
        "FAN" => "Fantasy", "SCI" => "SciFi", "MOD" => "Modern", "HIS" => "Historical",
        "APO" => "PostApoc", "CYP" => "Cyberpunk", "STE" => "Steampunk", "HOR" => "Horror",
        "COM" => "Comedy", "LOV" => "Romance", "WAR" => "War", "MYS" => "Mystery",
        "SCH" => "School", "MYT" => "Myth", "WES" => "Western", "SPA" => "Space",
        "NIN" => "Ninja", "PIR" => "Pirate", "VIC" => "Victorian", "DEE" => "DeepSea",
        "DUN" => "Dungeon", "WOR" => "Workplace", _ => id
    }));

    public GenreInfo GetGenreInfo(string id)
    {
        var data = GetData();
        return data?.genre_guide?.FirstOrDefault(g => g.id == id);
    }

    public ThemeInfo GetThemeInfo(string id)
    {
        var data = GetData();
        return data?.theme_guide?.FirstOrDefault(t => t.id == id);
    }

    public TechInfoEntry GetTechInfo(string id)
    {
        var data = GetData();
        return data?.tech_tree?.FirstOrDefault(t => t.id == id);
    }

    public List<GenreInfo> GetAllGenres()
    {
        return GetData()?.genre_guide ?? new();
    }

    public List<ThemeInfo> GetAllThemes()
    {
        return GetData()?.theme_guide ?? new();
    }

    public List<TechInfoEntry> GetAllTech()
    {
        return GetData()?.tech_tree ?? new();
    }

    public MechanicsData GetMechanics()
    {
        return GetData()?.mechanics;
    }

    public List<TechInfoEntry> GetTechByBranch(string branch)
    {
        return GetAllTech().Where(t => t.branch == branch).OrderBy(t => t.level).ToList();
    }

    public List<string> GetBranchNames()
    {
        return BranchNameKeys.Select(Loc.Tr).ToList();
    }

    public string GetBranchKey(int index)
    {
        if (index >= 0 && index < Branches.Length) return Branches[index];
        return "";
    }

    public string GetBranchName(string branchKey)
    {
        int idx = System.Array.IndexOf(Branches, branchKey);
        return idx >= 0 ? Loc.Tr(BranchNameKeys[idx]) : branchKey;
    }

    internal List<(string type, string id, string name)> Search(string query)
    {
        var results = new List<(string type, string id, string name)>();
        if (string.IsNullOrWhiteSpace(query)) return results;
        var data = GetData();
        if (data == null) return results;
        query = query.Trim();
        bool Matches(string text) => text?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;

        foreach (var g in data.genre_guide)
        {
            if (Matches(g.id) || Matches(g.name) || Matches(g.description) || Matches(g.tips) ||
                (g.id != "FPS" && Matches(GenreLabel(g.id))))
                results.Add(("genre", g.id, g.name));
        }
        foreach (var t in data.theme_guide)
        {
            if (Matches(t.id) || Matches(t.name) || Matches(t.description) || Matches(ThemeLabel(t.id)))
                results.Add(("theme", t.id, t.name));
        }
        foreach (var t in data.tech_tree)
        {
            if (Matches(t.id) || Matches(t.name) || Matches(t.description) || Matches(t.effect))
                results.Add(("tech", t.id, t.name));
        }
        // Search mechanics sections
        data.mechanics.DeserializeItems();
        foreach (var kv in data.mechanics.Items)
        {
            string catId = kv.Key;
            var cat = kv.Value;
            if (cat.Aliases != null)
            {
                // Exact aliases rank like exact titles in the reference window.
                var exact = cat.Aliases.FirstOrDefault(a => a.Equals(query, StringComparison.OrdinalIgnoreCase));
                if (exact != null || Matches(cat.title) || cat.Aliases.Any(Matches) || cat.sections.Any(s => Matches(s.content)))
                    results.Add(("mechanics", catId, exact ?? cat.title));
                continue;
            }
            // Match category title
            if (Matches(catId) || Matches(cat.title))
            {
                results.Add(("mechanics", catId, cat.title));
                continue;
            }
            // Match section headings/content
            foreach (var sec in cat.sections)
            {
                if (Matches(sec.heading) || Matches(sec.content))
                {
                    results.Add(("mechanics", catId, $"{cat.title} > {sec.heading}"));
                    break;
                }
            }
        }
        return results;
    }
}

public class EncyclopediaData
{
    public List<GenreInfo> genre_guide { get; set; } = new();
    public List<ThemeInfo> theme_guide { get; set; } = new();
    public List<TechInfoEntry> tech_tree { get; set; } = new();
    public MechanicsData mechanics { get; set; } = new();
}

public class GenreInfo
{
    public string id { get; set; }
    public string name { get; set; }
    public string description { get; set; }
    public List<string> compatible_themes { get; set; } = new();
    public int base_score_bonus { get; set; }
    public string tips { get; set; }
}

public class ThemeInfo
{
    public string id { get; set; }
    public string name { get; set; }
    public string description { get; set; }
    public List<string> compatible_genres { get; set; } = new();
}

public class TechInfoEntry
{
    public string id { get; set; }
    public string name { get; set; }
    public string branch { get; set; }
    public int level { get; set; }
    public int required_months { get; set; }
    public string prerequisites { get; set; }
    public string primary_skill { get; set; }
    public int primary_skill_level { get; set; }
    public string secondary_skill { get; set; }
    public int secondary_skill_level { get; set; }
    public string description { get; set; }
    public string effect { get; set; }
}

public class MechanicsData
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement> _Raw { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore]
    public Dictionary<string, MechanicsCategory> Items { get; set; } = new();

    public void DeserializeItems()
    {
        if (_Raw == null || Items.Count > 0) return;
        foreach (var kv in _Raw)
        {
            var cat = JsonSerializer.Deserialize<MechanicsCategory>(kv.Value.GetRawText());
            if (cat != null) Items[kv.Key] = cat;
        }
    }
}

public class MechanicsCategory
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal string[] Aliases { get; init; }
    public string title { get; set; }
    public List<MechanicsSection> sections { get; set; } = new();
}

public class MechanicsSection
{
    public string heading { get; set; }
    public string content { get; set; }
}
