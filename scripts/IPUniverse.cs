using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// IP 宇宙 — 可养成的系列品牌。
/// 由同系列多款游戏共同塑造世界观、积累粉丝、提升热度。
/// </summary>
public partial class IPUniverse
{
    public string Id { get; set; }                // 唯一标识
    public string Name { get; set; }               // 系列名
    private string _customWorldDescription;
    public string WorldDescription
    {
        get => _customWorldDescription ?? GenerateWorldDesc(Genres, Themes);
        set => _customWorldDescription = value;
    }
    public int FanCount { get; set; } = 100;       // IP 独立粉丝
    public int HeatLevel { get; set; } = 1;        // 热度等级 1~10
    public float HeatProgress { get; set; }        // 热度进度 0~1 升级

    /// <summary>该 IP 下的所有游戏名（按发售顺序）</summary>
    public List<string> GameTitles { get; set; } = new();
    /// <summary>该 IP 使用的类型/主题组合</summary>
    public HashSet<string> Genres { get; set; } = new();
    public HashSet<string> Themes { get; set; } = new();
    /// <summary>最高分</summary>
    public float BestScore { get; set; }
    /// <summary>平均分</summary>
    public float AverageScore { get; set; }
    /// <summary>已解锁的衍生权利</summary>
    public HashSet<string> UnlockedRights { get; set; } = new();

    /// <summary>最近一款游戏的评分（用于热度变化）</summary>
    public float LastGameScore { get; set; }

    /// <summary>饥饿年数（多久没出新作）</summary>
    public int HungerYears { get; set; }

    public IPUniverse() { }

    public IPUniverse(string id, string name)
    {
        Id = id;
        Name = name;
    }

    // ═══════════════════ 世界观融合 ═══════════════════

    private static readonly Dictionary<string, string[]> WorldTemplates = new()
    {
        ["Fantasy"] = new[] { "sim.world.Fantasy.1", "sim.world.Fantasy.2", "sim.world.Fantasy.3" },
        ["SciFi"] = new[] { "sim.world.SciFi.1", "sim.world.SciFi.2", "sim.world.SciFi.3" },
        ["Modern"] = new[] { "sim.world.Modern.1", "sim.world.Modern.2", "sim.world.Modern.3" },
        ["Historical"] = new[] { "sim.world.Historical.1", "sim.world.Historical.2", "sim.world.Historical.3" },
        ["PostApoc"] = new[] { "sim.world.PostApoc.1", "sim.world.PostApoc.2", "sim.world.PostApoc.3" },
        ["Horror"] = new[] { "sim.world.Horror.1", "sim.world.Horror.2", "sim.world.Horror.3" },
        ["Comedy"] = new[] { "sim.world.Comedy.1", "sim.world.Comedy.2", "sim.world.Comedy.3" },
        ["Romance"] = new[] { "sim.world.Romance.1", "sim.world.Romance.2", "sim.world.Romance.3" },
        ["War"] = new[] { "sim.world.War.1", "sim.world.War.2", "sim.world.War.3" },
        ["Mystery"] = new[] { "sim.world.Mystery.1", "sim.world.Mystery.2", "sim.world.Mystery.3" },
    };

    private static string DisplayTag(string group, string id)
    {
        string key = $"{group}.{id}";
        return Loc.HasKey(key) ? Loc.Tr(key) : id;
    }

    public string GenerateWorldDesc(HashSet<string> genres, HashSet<string> themes)
    {
        if (themes.Count == 0) return Loc.Tr("sim.world.unknown");
        var primary = themes.First();

        string description;
        if (WorldTemplates.TryGetValue(primary, out var templates))
        {
            var rng = new Random(GameTitles.Count + 1);
            description = Loc.Tr(templates[rng.Next(templates.Length)]);
        }
        else description = Loc.TrF("sim.world.themed", DisplayTag("theme", primary));

        if (genres.Count == 0) return description;
        return $"{description} ([{string.Join("/", genres.Select(genre => DisplayTag("genre", genre)))}])";
    }

    // ═══════════════════ 核心逻辑 ═══════════════════

    /// <summary>添加一款新游戏到 IP，更新世界观、粉丝、热度</summary>
    public void AddGame(string title, float score, string genre, string theme, bool isSequel)
    {
        GameTitles.Add(title);
        Genres.Add(genre);
        Themes.Add(theme);
        LastGameScore = score;

        // 更新最佳/平均分
        float total = AverageScore * (GameTitles.Count - 1) + score;
        AverageScore = GameTitles.Count > 0 ? total / GameTitles.Count : score;
        if (score > BestScore) BestScore = score;

        // 世界观融合
        _customWorldDescription = null;

        // 饥饿清零
        HungerYears = 0;

        // 粉丝变化
        float fanDelta = (score - 50) * 10 + (isSequel ? 20 : 50);
        FanCount = Mathf.Max(50, FanCount + (int)fanDelta);

        // 热度变化
        UpdateHeat(score);
    }

    /// <summary>每月衰减 / 饥饿增加</summary>
    public void MonthlyTick()
    {
        // 长期不出新作 → 热度缓慢下降
        if (GameTitles.Count > 0)
        {
            HeatProgress -= 0.005f;
            if (HeatProgress < 0 && HeatLevel > 1)
            {
                HeatLevel--;
                HeatProgress = 0.9f;
            }
        }
    }

    /// <summary>每年末饥饿增加</summary>
    public void YearlyTick()
    {
        if (GameTitles.Count > 0)
            HungerYears++;
    }

    private void UpdateHeat(float score)
    {
        float heatGain = (score - 50) / 50f * 0.3f;
        if (HeatProgress + heatGain >= 1f && HeatLevel < 10)
        {
            HeatLevel++;
            HeatProgress = 0;
            // 解锁新权利
            UnlockRights();
        }
        else
        {
            HeatProgress = Mathf.Clamp(HeatProgress + heatGain, 0, 1f);
        }
    }

    private void UnlockRights()
    {
        if (HeatLevel >= 3 && !UnlockedRights.Contains("derivative"))
        {
            UnlockedRights.Add("derivative");
            GD.Print($"[IP] {Name} 解锁衍生作品权");
        }
        if (HeatLevel >= 5 && !UnlockedRights.Contains("adaptation"))
        {
            UnlockedRights.Add("adaptation");
            GD.Print($"[IP] {Name} 解锁改编授权权");
        }
        if (HeatLevel >= 8 && !UnlockedRights.Contains("movie"))
        {
            UnlockedRights.Add("movie");
            GD.Print($"[IP] {Name} 解锁影视化权");
        }
    }

    /// <summary>热度等级名称</summary>
    public string HeatLabel => HeatLevel switch
    {
        1 => Loc.Tr("sim.heat.cold"), 2 => Loc.Tr("sim.heat.lukewarm"), 3 => Loc.Tr("sim.heat.warm"), 4 => Loc.Tr("sim.heat.popular"),
        5 => Loc.Tr("sim.heat.red_hot"), 6 => Loc.Tr("sim.heat.blazing"), 7 => Loc.Tr("sim.heat.legendary"), 8 => Loc.Tr("sim.heat.mythic"),
        9 => Loc.Tr("sim.heat.immortal"), 10 => Loc.Tr("sim.heat.eternal"),
        _ => Loc.Tr("mod_risk.unknown")
    };

    /// <summary>首月销量加成系数</summary>
    public float SalesBonus => 1f + (HeatLevel - 1) * 0.05f + FanCount / 10000f * 0.02f;
}

/// <summary>全局 IP 宇宙管理器</summary>
public static class IPManager
{
    public static Dictionary<string, IPUniverse> AllIPs { get; } = new();

    public static IPUniverse GetOrCreate(string ipId, string name)
    {
        if (!AllIPs.TryGetValue(ipId, out var ip))
        {
            ip = new IPUniverse(ipId, name);
            AllIPs[ipId] = ip;
        }
        return ip;
    }

    public static void MonthlyTick()
    {
        foreach (var ip in AllIPs.Values)
            ip.MonthlyTick();
    }

    public static void YearlyTick()
    {
        foreach (var ip in AllIPs.Values)
            ip.YearlyTick();
    }

    public static void Clear() => AllIPs.Clear();
}
