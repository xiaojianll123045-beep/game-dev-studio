using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

/// <summary>
/// 内置科技按 ID 查找名称、描述与效果
/// </summary>
public static class TechTreeData
{
    public static readonly Dictionary<string, TechInfo> AllTech = new()
    {
        // ============ 分支一：程序基础 ============
        ["save_system"] = new TechInfo("save_system", TechBranch.ProgramBase, 0, 5,
            SkillType.Program, 1, null, 0, ""),

        ["memory_v1"] = new TechInfo("memory_v1", TechBranch.ProgramBase, 1, 8,
            SkillType.Program, 1, null, 0, ""),
        ["memory_v2"] = new TechInfo("memory_v2", TechBranch.ProgramBase, 2, 20,
            SkillType.Program, 2, null, 0, "memory_v1"),

        ["physics_v1"] = new TechInfo("physics_v1", TechBranch.ProgramBase, 1, 15,
            SkillType.Program, 2, null, 0, ""),
        ["physics_v2"] = new TechInfo("physics_v2", TechBranch.ProgramBase, 2, 40,
            SkillType.Program, 3, null, 0, "physics_v1"),

        ["multithread"] = new TechInfo("multithread", TechBranch.ProgramBase, 1, 25,
            SkillType.Program, 3, null, 0, "memory_v2"),

        // ============ 分支二：2D渲染 ============
        ["2d_v1"] = new TechInfo("2d_v1", TechBranch.Render2D, 1, 0,
            SkillType.Art, 1, null, 0, ""),
        ["2d_v2"] = new TechInfo("2d_v2", TechBranch.Render2D, 2, 8,
            SkillType.Art, 2, SkillType.Program, 1, "2d_v1"),
        ["2d_v3"] = new TechInfo("2d_v3", TechBranch.Render2D, 3, 20,
            SkillType.Art, 3, SkillType.Program, 2, "2d_v2"),
        ["2d_v4"] = new TechInfo("2d_v4", TechBranch.Render2D, 4, 45,
            SkillType.Art, 4, SkillType.Program, 3, "2d_v3"),
        ["2d_v5"] = new TechInfo("2d_v5", TechBranch.Render2D, 5, 100,
            SkillType.Art, 5, SkillType.Program, 3, "2d_v4"),

        // ============ 分支三：3D渲染 ============
        ["3d_v1"] = new TechInfo("3d_v1", TechBranch.Render3D, 1, 20,
            SkillType.Program, 2, SkillType.Art, 2, "2d_v2"),
        ["3d_v2"] = new TechInfo("3d_v2", TechBranch.Render3D, 2, 50,
            SkillType.Program, 3, SkillType.Art, 3, "3d_v1"),
        ["3d_v3"] = new TechInfo("3d_v3", TechBranch.Render3D, 3, 120,
            SkillType.Program, 4, SkillType.Art, 4, "3d_v2"),
        ["3d_v4"] = new TechInfo("3d_v4", TechBranch.Render3D, 4, 240,
            SkillType.Program, 5, SkillType.Art, 5, "3d_v3"),

        ["daynight"] = new TechInfo("daynight", TechBranch.Render3D, 1, 15,
            SkillType.Program, 2, SkillType.Art, 1, "3d_v1"),
        ["volumetric"] = new TechInfo("volumetric", TechBranch.Render3D, 1, 25,
            SkillType.Art, 3, null, 0, "3d_v2"),

        // ============ 分支四：音频 ============
        ["audio_v1"] = new TechInfo("audio_v1", TechBranch.Audio, 1, 4,
            SkillType.Audio, 1, null, 0, ""),
        ["audio_v2"] = new TechInfo("audio_v2", TechBranch.Audio, 2, 12,
            SkillType.Audio, 2, null, 0, "audio_v1"),
        ["dynamic_music"] = new TechInfo("dynamic_music", TechBranch.Audio, 1, 18,
            SkillType.Audio, 3, SkillType.Program, 1, "audio_v2"),
        ["spatial_audio"] = new TechInfo("spatial_audio", TechBranch.Audio, 1, 22,
            SkillType.Audio, 3, SkillType.Program, 2, "3d_v1"),

        // ============ 分支五：网络 ============
        ["net_v1"] = new TechInfo("net_v1", TechBranch.Network, 1, 25,
            SkillType.Network, 2, SkillType.Program, 1, "save_system"),
        ["net_v2"] = new TechInfo("net_v2", TechBranch.Network, 2, 60,
            SkillType.Network, 3, SkillType.Program, 2, "net_v1"),
        ["net_v3"] = new TechInfo("net_v3", TechBranch.Network, 3, 150,
            SkillType.Network, 4, SkillType.Program, 4, "net_v2"),
        ["frame_sync"] = new TechInfo("frame_sync", TechBranch.Network, 1, 30,
            SkillType.Network, 3, null, 0, "net_v2"),
        ["cloud_save"] = new TechInfo("cloud_save", TechBranch.Network, 1, 15,
            SkillType.Network, 2, SkillType.Program, 1, "net_v1"),

        // ============ 分支六：AI ============
        ["ai_v1"] = new TechInfo("ai_v1", TechBranch.AI, 1, 30,
            SkillType.AI, 2, SkillType.Program, 2, ""),
        ["ai_v2"] = new TechInfo("ai_v2", TechBranch.AI, 2, 70,
            SkillType.AI, 3, SkillType.Program, 3, "ai_v1"),
        ["pathfinding"] = new TechInfo("pathfinding", TechBranch.AI, 1, 15,
            SkillType.AI, 1, SkillType.Program, 1, ""),
        ["ml_ai"] = new TechInfo("ml_ai", TechBranch.AI, 1, 200,
            SkillType.AI, 5, SkillType.Network, 3, "ai_v2|multithread"),
        ["gen_story"] = new TechInfo("gen_story", TechBranch.AI, 1, 120,
            SkillType.AI, 4, SkillType.Program, 3, "save_system"),

        // ============ 分支七：平台与硬件 ============
        ["cross_v1"] = new TechInfo("cross_v1", TechBranch.Platform, 1, 30,
            SkillType.Program, 3, null, 0, ""),
        ["cross_v2"] = new TechInfo("cross_v2", TechBranch.Platform, 2, 80,
            SkillType.Program, 4, SkillType.Network, 2, "cross_v1"),
        ["hardware_design"] = new TechInfo("hardware_design", TechBranch.Platform, 1, 200,
            SkillType.Program, 5, SkillType.Art, 3, ""),
        ["console_os"] = new TechInfo("console_os", TechBranch.Platform, 1, 100,
            SkillType.Program, 4, SkillType.Network, 3, "hardware_design"),
        ["sdk"] = new TechInfo("sdk", TechBranch.Platform, 1, 80,
            SkillType.Program, 4, null, 0, "console_os"),

        // ============ 分支八：游戏类型解锁 ============
        ["genre_rac"] = new TechInfo("genre_rac", TechBranch.GenreUnlock, 1, 8,
            SkillType.Program, 1, SkillType.Art, 1, ""),
        ["genre_sim"] = new TechInfo("genre_sim", TechBranch.GenreUnlock, 1, 12,
            SkillType.Program, 2, SkillType.AI, 1, ""),
        ["genre_spo"] = new TechInfo("genre_spo", TechBranch.GenreUnlock, 1, 10,
            SkillType.Program, 2, SkillType.Art, 1, ""),
        ["genre_mus"] = new TechInfo("genre_mus", TechBranch.GenreUnlock, 1, 8,
            SkillType.Audio, 2, SkillType.Program, 1, ""),
        ["genre_ftg"] = new TechInfo("genre_ftg", TechBranch.GenreUnlock, 1, 12,
            SkillType.Program, 2, null, 0, ""),
        ["genre_moba"] = new TechInfo("genre_moba", TechBranch.GenreUnlock, 1, 25,
            SkillType.Network, 2, SkillType.Program, 2, "net_v1"),
        ["genre_mmo"] = new TechInfo("genre_mmo", TechBranch.GenreUnlock, 1, 30,
            SkillType.Network, 2, SkillType.Program, 2, "net_v2"),
        ["genre_rts"] = new TechInfo("genre_rts", TechBranch.GenreUnlock, 1, 15,
            SkillType.AI, 2, SkillType.Program, 1, "ai_v1"),
        ["genre_hor"] = new TechInfo("genre_hor", TechBranch.GenreUnlock, 1, 10,
            SkillType.Audio, 2, SkillType.Art, 1, ""),
        ["genre_san"] = new TechInfo("genre_san", TechBranch.GenreUnlock, 1, 20,
            SkillType.Program, 3, SkillType.AI, 2, "memory_v2"),
        ["genre_rog"] = new TechInfo("genre_rog", TechBranch.GenreUnlock, 1, 15,
            SkillType.Program, 2, SkillType.AI, 1, "pathfinding"),
        ["genre_vis"] = new TechInfo("genre_vis", TechBranch.GenreUnlock, 1, 5,
            SkillType.Art, 1, null, 0, ""),
        ["genre_etc"] = new TechInfo("genre_etc", TechBranch.GenreUnlock, 1, 8,
            SkillType.Art, 1, SkillType.Program, 1, "") { NameKey = "genre.ETC" },
        ["genre_tow"] = new TechInfo("genre_tow", TechBranch.GenreUnlock, 1, 15,
            SkillType.AI, 2, SkillType.Program, 1, "pathfinding") { NameKey = "genre.TOW" },
        ["genre_sur"] = new TechInfo("genre_sur", TechBranch.GenreUnlock, 1, 20,
            SkillType.Program, 3, SkillType.AI, 2, "memory_v2") { NameKey = "genre.SUR" },
        ["genre_mov"] = new TechInfo("genre_mov", TechBranch.GenreUnlock, 1, 12,
            SkillType.Art, 2, SkillType.Audio, 1, "save_system") { NameKey = "genre.MOV" },
        ["genre_pzl"] = new TechInfo("genre_pzl", TechBranch.GenreUnlock, 1, 8,
            SkillType.Program, 1, SkillType.Art, 1, ""),

        // ============ 分支九：游戏主题解锁 ============
        ["theme_cyber"] = new TechInfo("theme_cyber", TechBranch.ThemeUnlock, 1, 10,
            SkillType.Art, 2, SkillType.Program, 1, ""),
        ["theme_steam"] = new TechInfo("theme_steam", TechBranch.ThemeUnlock, 1, 10,
            SkillType.Art, 2, SkillType.Program, 1, ""),
        ["theme_horror"] = new TechInfo("theme_horror", TechBranch.ThemeUnlock, 1, 12,
            SkillType.Audio, 2, SkillType.Art, 1, ""),
        ["theme_comedy"] = new TechInfo("theme_comedy", TechBranch.ThemeUnlock, 1, 8,
            SkillType.Art, 1, null, 0, ""),
        ["theme_romance"] = new TechInfo("theme_romance", TechBranch.ThemeUnlock, 1, 8,
            SkillType.Art, 1, null, 0, ""),
        ["theme_war"] = new TechInfo("theme_war", TechBranch.ThemeUnlock, 1, 15,
            SkillType.Program, 2, SkillType.AI, 2, ""),
        ["theme_mystery"] = new TechInfo("theme_mystery", TechBranch.ThemeUnlock, 1, 12,
            SkillType.Art, 2, SkillType.Audio, 1, ""),
        ["theme_school"] = new TechInfo("theme_school", TechBranch.ThemeUnlock, 1, 8,
            SkillType.Art, 1, null, 0, ""),
        ["theme_myth"] = new TechInfo("theme_myth", TechBranch.ThemeUnlock, 1, 12,
            SkillType.Art, 2, null, 0, ""),
        ["theme_western"] = new TechInfo("theme_western", TechBranch.ThemeUnlock, 1, 10,
            SkillType.Art, 2, SkillType.Audio, 1, ""),
        ["theme_ninja"] = new TechInfo("theme_ninja", TechBranch.ThemeUnlock, 1, 10,
            SkillType.Art, 2, null, 0, "theme_historical") { NameKey = "theme.Ninja" },
        ["theme_pirate"] = new TechInfo("theme_pirate", TechBranch.ThemeUnlock, 1, 10,
            SkillType.Art, 2, null, 0, "theme_historical") { NameKey = "theme.Pirate" },
        ["theme_victorian"] = new TechInfo("theme_victorian", TechBranch.ThemeUnlock, 1, 10,
            SkillType.Art, 2, null, 0, "theme_historical") { NameKey = "theme.Victorian" },
        ["theme_deepsea"] = new TechInfo("theme_deepsea", TechBranch.ThemeUnlock, 1, 12,
            SkillType.Art, 2, SkillType.Audio, 1, "") { NameKey = "theme.DeepSea" },
        ["theme_dungeon"] = new TechInfo("theme_dungeon", TechBranch.ThemeUnlock, 1, 10,
            SkillType.Art, 2, null, 0, "theme_fantasy") { NameKey = "theme.Dungeon" },
        ["theme_workplace"] = new TechInfo("theme_workplace", TechBranch.ThemeUnlock, 1, 8,
            SkillType.Art, 1, null, 0, "theme_modern") { NameKey = "theme.Workplace" },
        ["theme_space"] = new TechInfo("theme_space", TechBranch.ThemeUnlock, 1, 15,
            SkillType.Art, 2, SkillType.Program, 2, "3d_v1"),
    };

    /// <summary>
    /// 获取某分支所有科技（按等级排序）
    /// </summary>
    public static List<TechInfo> GetBranchTech(TechBranch branch)
    {
        var list = new List<TechInfo>();
        foreach (var kv in AllTech)
            if (kv.Value.Branch == branch)
                list.Add(kv.Value);
        list.Sort((a, b) => a.Level.CompareTo(b.Level));
        return list;
    }

    static TechTreeData()
    {
        foreach (var node in AppliedResearchCatalog.Definitions) AllTech.Add(node.Id, node.Info);
        foreach(var e in OfficeComputerCatalog.Data.Entries) AllTech.Add(e.Tech,new TechInfo(e.Tech,TechBranch.Platform,1,
            OfficeComputerCatalog.Data.ResearchWork,SkillType.Program,1,null,0,string.Join("|",e.Requires.Select(id=>"computer."+id))));
    }

    internal static IReadOnlyList<string> ModPrerequisites(string id) =>
        BeforeMods.TryGetValue(id, out var previous) && previous == null && AllTech.TryGetValue(id, out var tech)
            ? (tech.Prerequisite ?? "").Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : null;

    private static readonly Dictionary<string, TechInfo?> BeforeMods = new(StringComparer.Ordinal);
    internal static void RestoreAfterMods()
    {
        foreach (var (id, prior) in BeforeMods)
        {
            if (prior.HasValue) AllTech[id] = prior.Value;
            else AllTech.Remove(id);
        }
        BeforeMods.Clear();
    }

    /// <summary>Mod 数据合并入口（接受 JSON 字符串，按 ID 合并/覆盖科技）</summary>
    public static void MergeFromJson(string json)
    {
        try
        {
            var doc = JsonDocument.Parse(json);
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                var id = el.GetProperty("id").GetString();
                var tech = new TechInfo(
                    id,
                    el.GetProperty("name").GetString(),
                    Enum.Parse<TechBranch>(el.GetProperty("branch").GetString()),
                    el.GetProperty("level").GetInt32(),
                    el.GetProperty("man_months").GetInt32(),
                    Enum.Parse<SkillType>(el.GetProperty("primary_skill").GetString()),
                    el.GetProperty("primary_skill_level").GetInt32(),
                    el.TryGetProperty("secondary_skill", out var ss) ? Enum.Parse<SkillType>(ss.GetString()) : (SkillType?)null,
                    el.TryGetProperty("secondary_skill_level", out var sl) ? sl.GetInt32() : 0,
                    el.TryGetProperty("prerequisite", out var prereq) ? prereq.GetString() ?? "" : "",
                    el.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "",
                    el.TryGetProperty("effect", out var eff) ? eff.GetString() ?? "" : ""
                );
                BeforeMods.TryAdd(id, AllTech.TryGetValue(id, out var old) ? old : null);
                AllTech[id] = tech;
            }
            GD.Print($"[Mod][TechTreeData] Merged {doc.RootElement.GetArrayLength()} technologies");
        }
        catch (Exception e) { GD.PrintErr($"[Mod] techs.json parse error: {e.Message}"); }
    }
}
