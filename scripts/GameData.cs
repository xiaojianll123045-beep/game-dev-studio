using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

// ==================== 引擎特性 ====================
public enum EnginePerk
{
    BlazingFast,        // 开发速度+30%，但技术债务增速翻倍
    Lightweight,        // 适合独立游戏，资源占用低
    GraphicalPowerhouse,// 画面评分上限+15，开发速度-20%
    StylizedMaster,     // 美术风格类游戏评分+10
    RockSolid,          // BUG生成率-40%，新功能开发速度-15%
    BattleTested,       // 技术债务增速减半
    NoobFriendly,       // 新员工上手速度+50%
    ModSupport,         // 社区活跃度+20%，粉丝转化率+10%
    NetworkPro,         // 联机游戏开发速度+40%
    CloudNative,        // 在线服务稳定性+30%
    LegacyCodebase,     // 开局自带大量功能，债务初始+30
    Experimental,       // 新技术集成速度+50%，BUG率翻倍
    IndieChampion,      // 小型项目开发速度+60%
}

// ==================== 引擎定位 ====================
public enum EnginePosition
{
    General,    // 通用型
    Graphical,  // 画面型
    Performance,// 性能型
    Network,    // 网络型
    Stable      // 稳定型
}

/// <summary>
/// 独立游戏引擎
/// </summary>
public partial class GameEngine
{
    public bool IsStarterEngine { get; set; }
    public string Name { get; set; }
    public int Generation { get; set; } = 1;
    public string VersionTag { get; set; } = "1.0";
    internal readonly TechDebtAccount DebtAccount = new();
    public float TechDebt
    {
        get => DebtAccount.Total;
        set
        {
            bool incurred = DebtAccount.Total <= 0 && value > 0;
            DebtAccount.Total = value;
            if (incurred && Godot.GodotObject.IsInstanceValid(Services.GameManager) && Services.GameManager.Engines.Contains(this))
                Services.AchievementManager?.TrackDebtIncurred();
        }
    }
    public List<string> AppliedTechs { get; set; } = new();
    internal List<string> PendingUpgradeTechs { get; } = new();
    public Dictionary<string, int> Capabilities { get; set; } = new(); // { "2d":3, "3d":0, "net":1, "ai":0, "audio":2 }

    // 品质
    public float Stability { get; set; } = 80f;       // 0~100，影响 BUG 生成率
    public float Performance { get; set; } = 70f;     // 0~100，运行效率
    public float DevEfficiency { get; set; } = 50f;   // 0~100，开发速度加成%

    // 特性
    public List<EnginePerk> Perks { get; set; } = new();
    public EnginePosition Position { get; set; } = EnginePosition.General;

    // 商业化
    private EngineBizModel _bizModel;
    public EngineBizModel BizModel
    {
        get => _bizModel;
        set
        {
            _bizModel = value;
            if (HasPublishedVersion && value == EngineBizModel.OpenSource) ReleasedOpenSource = true;
        }
    }
    internal EngineBizModel AvailableLicenseModel => ReleasedOpenSource ? EngineBizModel.OpenSource : BizModel;
    internal bool LicensePerSeat { get; set; }
    internal EnginePublishedVersion OpenVersion => AvailableLicenseModel == EngineBizModel.OpenSource ? CapturePublishedVersion() :
        PriorVersions.FindLast(version => version.OpenSource);
    internal EngineBizModel OfferedLicenseModel => AvailableLicenseModel == EngineBizModel.Closed && OpenVersion != null
        ? EngineBizModel.OpenSource : AvailableLicenseModel;
    internal int OfferedGeneration => OfferedLicenseModel == EngineBizModel.OpenSource ? OpenVersion.Generation : Generation;
    internal float LicenseFee(int seats) => AvailableLicenseModel switch
    {
        EngineBizModel.Subscription => SubscriptionPrice * (LicensePerSeat ? Math.Max(1, seats) : 1),
        EngineBizModel.Buyout => BuyoutPrice,
        _ => 0
    };
    public float BuyoutPrice { get; set; } = 500000f;
    public float SubscriptionPrice { get; set; } = 20000f;
    public float RoyaltyRate { get; set; } = 0.1f;
    public int LicenseCount { get; set; }
    public float MarketShare { get; set; }
    public float Reputation { get; set; } = 10f;
    public float MonthlyRevenue { get; set; }
    public float TotalRevenue { get; set; }
    public bool IsDeprecated { get; set; }
    public bool IsDeveloping { get; set; }
    public int DevMonthsRemaining { get; set; }
    internal double WorkCredit { get; set; }

    // Integration can run in parallel. Reviews and regression checks still need serial work.
    internal static double WorkPerMonth(Team team, int days, bool settled = false)
    {
        if (team == null) return 0;
        var game = Services.GameManager;
        int teamDays = team.VacationDaysThisMonth + (settled ? 0 : team.VacationDaysRemaining);
        int scheduled = Math.Max(1, days - teamDays);
        double Attendance(Employee employee) => Math.Max(0, team.ProductionAttendance(employee, days, settled) -
            (employee.SickWorkdaysThisMonth + (settled ? 0 : employee.SickDays)) / (double)scheduled);
        double capacity = team.Members.Sum(employee =>
            (1 + .085 * employee.GetSkillLevel(SkillType.Program) + .025 * employee.GetSkillLevel(SkillType.Network)
             + .02 * employee.GetSkillLevel(SkillType.AI)) * ProjectLeads.Energy(employee) *
            Attendance(employee) *
            (game?.IndustryEngineDeliveryShare(employee) ?? 1) * (game?.WorkplaceRate(employee, SkillType.Program) ?? 1));
        double leadSpeed = game?.HasIndustryCampaign == true && CreativeProjectLeads.EngineLead(team, monthly: true) is { } lead
            ? 1 + .2 * Attendance(lead) : 1;
        return Math.Max(0, days - teamDays) / (double)Math.Max(1, days) * capacity / (.72 + .28 * capacity) * leadSpeed;
    }

    internal static int EstimateDuration(double work, double rate) => (int)Math.Ceiling(work / (rate > 0 ? rate : 1));
    internal int EstimatedMonths(Team team, int days) => EstimateDuration(DevMonthsRemaining - WorkCredit, WorkPerMonth(team, days));

    internal void AdvanceDevelopment(double work)
    {
        double remaining = Math.Max(0, DevMonthsRemaining - WorkCredit - work);
        // Fractional crew contributions can leave a rounding residue at exact completion.
        if (remaining < 1e-9) remaining = 0;
        DevMonthsRemaining = (int)Math.Ceiling(remaining);
        WorkCredit = DevMonthsRemaining - remaining;
    }

    public Team DevTeam { get; set; }
    public string DevPhaseName { get; set; }

    internal const int NewEngineBaseMonths = 6;

    // The technologies have already been researched. Their integration and testing overlap.
    private static int IntegrationMonths(double serialMonths)
    {
        double initial = Math.Clamp(serialMonths, 0, 3);
        double extra = Math.Max(0, serialMonths - initial);
        return (int)Math.Ceiling(initial + 15 * extra / (15 + extra));
    }

    internal static int DevelopmentMonths(double researchWork, bool upgrade) => upgrade
        ? Math.Max(1, IntegrationMonths(researchWork * .6))
        : NewEngineBaseMonths + IntegrationMonths(researchWork * .5);

    internal void MigrateLegacySchedule()
    {
        if (!IsDeveloping || DevMonthsRemaining <= 1) return;
        if (Generation == 0 && AppliedTechs.All(TechTreeData.AllTech.ContainsKey))
        {
            // New builds recorded every selected technology, so preserve the completed fraction.
            double work = AppliedTechs.Sum(id => (double)Math.Max(0, TechTreeData.AllTech[id].RequiredManMonths));
            double oldTotal = Math.Floor(NewEngineBaseMonths + work * .5);
            if (DevMonthsRemaining <= oldTotal)
            {
                DevMonthsRemaining = Math.Min(DevMonthsRemaining,
                    (int)Math.Ceiling(DevelopmentMonths(work, false) * (DevMonthsRemaining / oldTotal)));
                return;
            }
        }
        // Legacy upgrades stored all installed technologies together, without identifying the current batch.
        int baseMonths = Generation == 0 ? Math.Min(NewEngineBaseMonths, DevMonthsRemaining) : 0;
        DevMonthsRemaining = baseMonths + IntegrationMonths(DevMonthsRemaining - baseMonths);
    }

    public float QualityScore
    {
        get
        {
            float q = AppliedTechs.Count * 3f + Reputation * 0.5f - TechDebt * 0.3f;
            return Mathf.Max(1, q);
        }
    }

    /// <summary>自动推导引擎特性（基于集成的科技组合）</summary>
    public void DerivePerks()
    {
        Perks.Clear();
        int v2d = Capabilities.TryGetValue("2d", out var c) ? c : 0;
        int v3d = Capabilities.TryGetValue("3d", out var c2) ? c2 : 0;
        int net = Capabilities.TryGetValue("net", out var c3) ? c3 : 0;
        int ai = Capabilities.TryGetValue("ai", out var c4) ? c4 : 0;
        int audio = Capabilities.TryGetValue("audio", out var c5) ? c5 : 0;

        if (v2d >= 3 && v3d >= 2) Perks.Add(EnginePerk.GraphicalPowerhouse);
        if (v2d >= 2 && v3d == 0) Perks.Add(EnginePerk.StylizedMaster);
        if (net >= 2) Perks.Add(EnginePerk.NetworkPro);
        if (net >= 1 && ai >= 1) Perks.Add(EnginePerk.CloudNative);
        if (v2d >= 1 && v3d == 0 && net == 0 && ai == 0) Perks.Add(EnginePerk.Lightweight);
        if (ai >= 2) Perks.Add(EnginePerk.Experimental);

        switch (Position)
        {
            case EnginePosition.Performance: Perks.Add(EnginePerk.BlazingFast); break;
            case EnginePosition.Stable: Perks.Add(EnginePerk.RockSolid); break;
            case EnginePosition.General: Perks.Add(EnginePerk.NoobFriendly); break;
        }

        if (Perks.Count == 0) Perks.Add(EnginePerk.NoobFriendly);
    }

    /// <summary>根据集成科技更新 Capabilities</summary>
    public void UpdateCapabilities()
    {
        Capabilities = new() { ["2d"] = 0, ["3d"] = 0, ["net"] = 0, ["ai"] = 0, ["audio"] = 0 };
        foreach (var id in AppliedTechs)
        {
            int separator = id?.IndexOf("_v", StringComparison.Ordinal) ?? -1;
            if (separator <= 0 || !int.TryParse(id.AsSpan(separator + 2), out int level)) continue;
            string capability = id[..separator];
            if (Capabilities.TryGetValue(capability, out int current) && level > current)
                Capabilities[capability] = level;
        }
    }
}

public enum SkillType
{
    Program,    // 程序
    Art,        // 美术
    Audio,      // 音频
    Network,    // 网络
    AI,         // AI
    Planning    // Game design
}

// ==================== 员工特质 ====================
public enum EmployeeTrait
{
    None,
    Workaholic,     // 工作狂
    Social,         // 社交达人
    Sensitive,      // 玻璃心
    Genius,         // 天才
    Mentor,         // 导师
    LoneWolf,       // 独行侠
    Perfectionist,  // 完美主义者
    Chill,          // 佛系
    Ambitious,      // 野心家
    Nostalgic,      // 恋旧
    TechClean,      // 技术洁癖
    Lucky           // 幸运星
}

// ==================== 设计哲学 ====================
public enum DesignPhilosophy
{
    Balanced,       // 平衡（默认）
    Innovative,     // 创新驱动：玩法权重↑、高方差
    Polished,       // 精雕细琢：画面权重↑、低波动
    Niche           // 小众蓝海：低期待值容忍度、高上限
}

// ==================== AI 竞争策略 ====================
public enum AIStrategy
{
    Balanced,       // 均衡
    Aggressive,      // 狙击者：检测玩家立项，提前发售撞档
    Copycat,         // 抄袭者：玩家高分游戏→同类型跟风
    NicheHunter      // 蓝海猎手：专攻冷门题材组合
}

// ==================== 游戏类型 ====================
public enum GameGenre
{
    RPG,        // 角色扮演
    ACT,        // 动作
    AVG,        // 冒险
    SLG,        // 策略
    FPS,        // 射击
    RAC,        // 竞速
    SIM,        // 模拟
    SPO,        // 体育
    MUS,        // 音乐
    FTG,        // 格斗
    MOBA,       // 多人在线竞技
    MMO,        // 大型多人在线
    RTS,        // 即时战略
    HOR,        // 恐怖
    SAN,        // 沙盒
    ROG,        // Roguelike
    VIS,        // 视觉小说
    PZL,        // 解谜
    ETC,        // 派对游戏
    TOW,        // 塔防
    SUR,        // 生存
    MOV         // 互动电影
}

// ==================== 游戏主题 ====================
public enum GameTheme
{
    Fantasy,        // 奇幻
    SciFi,          // 科幻
    Modern,         // 现代
    Historical,     // 历史
    PostApoc,       // 末日
    Cyberpunk,      // 赛博朋克
    Steampunk,      // 蒸汽朋克
    Horror,         // 恐怖
    Comedy,         // 喜剧
    Romance,        // 恋爱
    War,            // 战争
    Mystery,        // 悬疑
    School,         // 校园
    Myth,           // 神话
    Western,        // 西部
    Space,          // 太空
    Ninja,          // 忍者
    Pirate,         // 海盗
    Victorian,      // 维多利亚
    DeepSea,        // 深海
    Dungeon,        // 地牢
    Workplace       // 职场
}

// ==================== 平台 ====================
public enum Platform
{
    PC,         // PC（免费）
    Console,    // 主机（需授权）
    Mobile,     // 手机
    All         // 全平台（需跨平台科技）
}

/// <summary>平台数据</summary>
public static class PlatformData
{
    public static float AuthFee(this Platform p) => p switch
    {
        Platform.PC => 0,
        Platform.Console => 200000,
        Platform.Mobile => 100000,
        Platform.All => 300000,
        _ => 0
    };
    public static float DevDifficulty(this Platform p) => p switch
    {
        Platform.PC => 1.0f,
        Platform.Console => 1.2f,
        Platform.Mobile => 0.8f,
        Platform.All => 1.5f,
        _ => 1.0f
    };
    public static float SalesBase(this Platform p) => p switch
    {
        Platform.PC => 1.0f,
        Platform.Console => 1.5f,
        Platform.Mobile => 1.8f,
        Platform.All => 2.5f,
        _ => 1.0f
    };
}

/// <summary>打磨策略</summary>
public enum PolishStrategy { Standard, Deep, Extreme }

/// <summary>续作策略</summary>
public enum SequelStrategy
{
    Cautious,       // 稳扎稳打(换皮)：时间-30%，品质上限锁定前作-5
    Revolutionary,  // 创新突破(大改)：时间+50%，品质无上限但有±15随机浮动
    Derivative,     // 衍生作品：用同一个世界观做不同类型
    Steady,
    Conservative
}

/// <summary>游戏组件类别</summary>
public enum ComponentCategory { Visual, Audio, Gameplay, Story, Stability, Online }

/// <summary>可装配游戏组件</summary>
public struct GameComponent
{
    public string Id { get; set; }
    private string _rawName, _rawDescription;
    public string Name { get => EnumNames.Translated($"comp.{Id}", _rawName ?? Id); set => _rawName = value; }
    public ComponentCategory Category { get; set; }
    public string RequiredTech { get; set; }     // 需要解锁的科技ID，空=默认可用
    public string[] SynergyTags { get; set; }    // 联动标签，同标签组件装备多个时触发加成
    public string Description { get => EnumNames.Translated($"comp.{Id}_desc", _rawDescription ?? ""); set => _rawDescription = value; }
    /// <summary>对属性的加成（Graphics/Gameplay/Audio/Story/Network/Stability）</summary>
    public (string attr, float bonus)[] Effects { get; set; }
}

/// <summary>全量游戏组件池 — 由科技解锁</summary>
public static class GameComponentDB
{
    public static readonly GameComponent[] All = {
        // ── 视觉效果类 ──
        new() { Id="dynamic_light", Category=ComponentCategory.Visual, RequiredTech="3d_v1", SynergyTags=new[]{"lighting","3d"}, Effects=new[] { ("graphics", 10f) } },
        new() { Id="ray_trace", Category=ComponentCategory.Visual, RequiredTech="3d_v3", SynergyTags=new[]{"lighting","premium"}, Effects=new[] { ("graphics", 25f) } },
        new() { Id="cell_shade", Category=ComponentCategory.Visual, RequiredTech="2d_v2", SynergyTags=new[]{"style","2d"}, Effects=new[] { ("graphics", 8f), ("gameplay", 5f) } },
        new() { Id="pixel_art", Category=ComponentCategory.Visual, RequiredTech="", SynergyTags=new[]{"retro","style","2d"}, Effects=new[] { ("graphics", -5f), ("gameplay", 8f) } },
        new() { Id="destruction", Category=ComponentCategory.Visual, RequiredTech="3d_v2", SynergyTags=new[]{"physics","action"}, Effects=new[] { ("graphics", 12f), ("stability", -5f) } },
        new() { Id="weather", Category=ComponentCategory.Visual, RequiredTech="", SynergyTags=new[]{"dynamic","atmosphere"}, Effects=new[] { ("graphics", 5f), ("story", 5f) } },

        // ── 音频类 ──
        new() { Id="dynamic_music", Category=ComponentCategory.Audio, RequiredTech="dynamic_music", SynergyTags=new[]{"dynamic","atmosphere","premium"}, Effects=new[] { ("audio", 15f) } },
        new() { Id="spatial_sound", Category=ComponentCategory.Audio, RequiredTech="spatial_audio", SynergyTags=new[]{"3d","immersion"}, Effects=new[] { ("audio", 12f) } },
        new() { Id="voice_acting", Category=ComponentCategory.Audio, RequiredTech="", SynergyTags=new[]{"story","premium"}, Effects=new[] { ("audio", 5f), ("story", 10f) } },
        new() { Id="procedural_audio", Category=ComponentCategory.Audio, RequiredTech="ai_v1", SynergyTags=new[]{"procedural","style"}, Effects=new[] { ("audio", 6f), ("gameplay", 5f) } },

        // ── 玩法类 ──
        new() { Id="open_world", Category=ComponentCategory.Gameplay, RequiredTech="", SynergyTags=new[]{"dynamic","action","3d","big"}, Effects=new[] { ("gameplay", 20f), ("stability", -8f) } },
        new() { Id="stealth", Category=ComponentCategory.Gameplay, RequiredTech="", SynergyTags=new[]{"action","atmosphere"}, Effects=new[] { ("gameplay", 10f) } },
        new() { Id="skill_tree", Category=ComponentCategory.Gameplay, RequiredTech="", SynergyTags=new[]{"rpg","progression"}, Effects=new[] { ("gameplay", 12f) } },
        new() { Id="crafting", Category=ComponentCategory.Gameplay, RequiredTech="", SynergyTags=new[]{"rpg","progression"}, Effects=new[] { ("gameplay", 8f) } },
        new() { Id="multiplayer", Category=ComponentCategory.Online, RequiredTech="net_v1", SynergyTags=new[]{"social","big"}, Effects=new[] { ("network", 15f), ("gameplay", 5f), ("stability", -10f) } },
        new() { Id="roguelike_gen", Category=ComponentCategory.Gameplay, RequiredTech="ai_v2", SynergyTags=new[]{"procedural","replay"}, Effects=new[] { ("gameplay", 15f), ("stability", -5f) } },
        new() { Id="physics_play", Category=ComponentCategory.Gameplay, RequiredTech="3d_v1", SynergyTags=new[]{"physics","action"}, Effects=new[] { ("gameplay", 10f) } },

        // ── 剧情类 ──
        new() { Id="branching_narrative", Category=ComponentCategory.Story, RequiredTech="save_system", SynergyTags=new[]{"story","replay"}, Effects=new[] { ("story", 18f) } },
        new() { Id="ai_dialogue", Category=ComponentCategory.Story, RequiredTech="ai_v2", SynergyTags=new[]{"procedural","story"}, Effects=new[] { ("story", 12f), ("gameplay", 8f) } },
        new() { Id="lore_system", Category=ComponentCategory.Story, RequiredTech="", SynergyTags=new[]{"story","rpg","immersion"}, Effects=new[] { ("story", 8f) } },
        new() { Id="moral_system", Category=ComponentCategory.Story, RequiredTech="", SynergyTags=new[]{"story","replay","immersion"}, Effects=new[] { ("story", 10f), ("gameplay", 5f) } },

        // ── 稳定性类 ──
        new() { Id="auto_save", Category=ComponentCategory.Stability, RequiredTech="save_system", SynergyTags=new[]{"qol","big"}, Effects=new[] { ("stability", 10f) } },
        new() { Id="unit_test", Category=ComponentCategory.Stability, RequiredTech="testing_v1", SynergyTags=new[]{"qol"}, Effects=new[] { ("stability", 15f) } },
        new() { Id="cloud_save", Category=ComponentCategory.Stability, RequiredTech="net_v1", SynergyTags=new[]{"social","qol"}, Effects=new[] { ("stability", 5f), ("network", 5f) } },

        // ── 线上类 ──
        new() { Id="leaderboards", Category=ComponentCategory.Online, RequiredTech="net_v1", SynergyTags=new[]{"social","replay"}, Effects=new[] { ("gameplay", 6f) } },
        new() { Id="coop", Category=ComponentCategory.Online, RequiredTech="net_v1", SynergyTags=new[]{"social","action"}, Effects=new[] { ("network", 10f), ("gameplay", 10f) } },
        new() { Id="live_ops", Category=ComponentCategory.Online, RequiredTech="net_v2", SynergyTags=new[]{"social","big"}, Effects=new[] { ("network", 8f) } },
    };

    /// <summary>获取已解锁的组件</summary>
    public static GameComponent[] GetUnlocked(TechManager techMgr)
    {
        var all = GetAllWithMods();
        var list = new List<GameComponent>();
        foreach (var c in all)
        {
            if (GameDevManager.IsAiFeature(c.RequiredTech) ? techMgr.IsResearched(c.RequiredTech) :
                string.IsNullOrEmpty(c.RequiredTech) || techMgr.WorldTechnology.IsAvailable(c.RequiredTech) ||
                c.Id == "physics_play" && techMgr.WorldTechnology.IsAvailable("physics_v1"))
                list.Add(c);
        }
        return list.ToArray();
    }

    /// <summary>检查联动：返回（所有已装备组件的联动加成）</summary>
    public static Dictionary<string, float> ComputeSynergies(GameComponent[] equipped)
    {
        var tagCounts = new Dictionary<string, int>();
        foreach (var c in equipped)
            foreach (var t in c.SynergyTags)
            {
                if (!tagCounts.ContainsKey(t)) tagCounts[t] = 0;
                tagCounts[t]++;
            }

        // 每个标签出现≥2次即触发联动，非线性衰减，上限10分
        var bonuses = new Dictionary<string, float>();
        foreach (var kv in tagCounts)
        {
            if (kv.Value >= 2)
            {
                // 2个=3分, 3个=5分, 4个=7分, 5个=8分, 6个=10→上限
                float b = kv.Value switch { 2 => 3f, 3 => 5f, 4 => 7f, 5 => 8f, _ => 10f };
                bonuses[kv.Key] = b;
            }
        }
        return bonuses;
    }

    private static readonly List<GameComponent> _modComponents = new();

    /// <summary>Mod 数据合并入口（接受 JSON 字符串，按 ID 合并/覆盖组件）</summary>
    public static void MergeFromJson(string json)
    {
        try
        {
            var doc = JsonDocument.Parse(json);
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                var id = el.GetProperty("id").GetString();
                var comp = new GameComponent
                {
                    Id = id,
                    Name = el.GetProperty("name").GetString(),
                    Category = Enum.Parse<ComponentCategory>(el.GetProperty("category").GetString()),
                    RequiredTech = el.TryGetProperty("required_tech", out var rt) ? rt.GetString() ?? "" : "",
                    Description = el.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "",
                    SynergyTags = el.TryGetProperty("synergy_tags", out var st) ? st.EnumerateArray().Select(x => x.GetString()).ToArray() : Array.Empty<string>(),
                    Effects = el.TryGetProperty("effects", out var eff) ? eff.EnumerateArray().Select(x => (x.GetProperty("attr").GetString(), x.GetProperty("bonus").GetSingle())).ToArray() : Array.Empty<(string, float)>(),
                };
                var existing = _modComponents.FindIndex(c => c.Id == id);
                if (existing >= 0) _modComponents[existing] = comp;
                else _modComponents.Add(comp);
            }
            GD.Print($"[Mod][GameComponentDB] Merged {doc.RootElement.GetArrayLength()} components");
        }
        catch (Exception e) { GD.PrintErr($"[Mod] components.json parse error: {e.Message}"); }
    }

    internal static void ClearModComponents() => _modComponents.Clear();

    /// <summary>获取包含 Mod 组件的完整列表</summary>
    public static GameComponent[] GetAllWithMods()
    {
        if (_modComponents.Count == 0) return All;
        var list = All.ToList();
        foreach (var mc in _modComponents)
        {
            var idx = list.FindIndex(c => c.Id == mc.Id);
            if (idx >= 0) list[idx] = mc;
            else list.Add(mc);
        }
        return list.ToArray();
    }
}

/// <summary>宣发策略（带资金字段）</summary>
public static class MarketingData
{
    public static float Cost(this MarketingStrategy m) => m switch
    {
        MarketingStrategy.LowKey => 50000,
        MarketingStrategy.Normal => 200000,
        MarketingStrategy.Hype => 500000,
        _ => 50000
    };
    public static float ExpectationBoost(this MarketingStrategy m) => m switch
    {
        MarketingStrategy.LowKey => 0.1f,
        MarketingStrategy.Normal => 0.3f,
        MarketingStrategy.Hype => 0.6f,
        _ => 0.1f
    };
    public static float RiskThreshold(this MarketingStrategy m) => m switch
    {
        MarketingStrategy.LowKey => 0,
        MarketingStrategy.Normal => 80f,
        MarketingStrategy.Hype => 85f,
        _ => 0
    };
    public static float RiskPenalty(this MarketingStrategy m) => m switch
    {
        MarketingStrategy.LowKey => 0,
        MarketingStrategy.Normal => 0.2f,
        MarketingStrategy.Hype => 0.4f,
        _ => 0
    };
}

// ==================== 游戏开发阶段 ====================
public enum DevPhase
{
    Idle,
    Planning,
    Developing,
    Polishing,
    Testing,         // QA测试阶段（开发完成后的质量检查）
    ReadyToRelease,  // 测试完成，等待发售
    Marketing,
    Released,
    ConceptPlanning
}

// ==================== 引擎商业模式 ====================
public enum EngineBizModel
{
    Closed,
    OpenSource,
    Buyout,
    Subscription,
    Royalty
}

// ==================== 科技分支 ====================
public enum TechBranch
{
    ProgramBase,
    Render2D,
    Render3D,
    Audio,
    Network,
    AI,
    Platform,
    GenreUnlock,    // 类型解锁
    ThemeUnlock     // 主题解锁
}

// ==================== 团队任务类型 ====================
public enum TeamTask
{
    None,
    DevelopGame,
    ResearchTech,
    Refactor,
    Outsource,
    DevelopEngine       // 开发/升级引擎
}

// ==================== 宣发策略 ====================
public enum MarketingStrategy
{
    LowKey,
    Normal,
    Hype
}

internal static class ProductPricing
{
    internal const int Min = 0, Max = 1_000_000;
    internal const double Step = .01;
    internal static double Round(double price) => Math.Round(price, 2, MidpointRounding.AwayFromZero);
    internal static bool Valid(float price) => price is >= Min and <= Max && price == (float)Round(price);
    internal static bool Valid(double price) => price is >= Min and <= Max && price == Round(price);
    internal static string RangeHint => Loc.TrF("development.price.range", Min, Max);

    internal static float GameRecommendation(float scale, IEnumerable<GameComponent> components = null)
    {
        int bonus = components?.Sum(c => c.SynergyTags?.Contains("premium") == true ? 3 : 2) ?? 0;
        return Mathf.Clamp(Mathf.Lerp(5f, 60f, scale) + Math.Min(bonus, 15), 5f, 75f);
    }
}

public enum PriceModel
{
    Free,       // 免费 + 广告/内购
    BuyToPlay   // 买断制
}

// ==================== 外包难度 ====================
public enum OutsourceDifficulty
{
    Easy,
    Medium,
    Hard,
    Epic
}

// ==================== 房子等级 ====================
public enum HouseTier
{
    Garage,         // 车库创业（2人）免费
    SmallOffice,    // 小办公室（5人）
    MediumOffice,   // 中办公室（12人）
    LargeOffice,    // 大办公楼（25人）
    HighRise        // 豪华大楼（50人）
}

// ==================== 额外房间类型 ====================
public enum BonusRoom
{
    MeetingRoom,    // 会议室（团队默契+10%）
    ServerRoom,     // 服务器机房（研发速度+10%）
    ArtStudio,      // 美术工作室（美术效率+15%）
    AudioLab,       // 音频实验室（音频效率+15%）
    Lounge          // 休息区（疲劳恢复+20%）
}

// ==================== 数据结构定义 ====================

public struct SkillLevelInfo
{
    public int Level { get; set; }
    public int Exp { get; set; }
    public int ExpToNext { get; set; }
    public float Efficiency { get; set; }
}

public struct TechInfo
{
    public string Id { get; set; }
    public string Name { get => EnumNames.Translated(NameKey ?? $"tech.{Id}", _rawName ?? Id); set => _rawName = value; }
    internal string NameKey { get; init; }
    private string _rawName;
    public TechBranch Branch { get; set; }
    public int Level { get; set; }
    public int RequiredManMonths { get; set; }
    public SkillType PrimarySkill { get; set; }
    public int PrimarySkillLevel { get; set; }
    public SkillType? SecondarySkill { get; set; }
    public int SecondarySkillLevel { get; set; }
    public string Prerequisite { get; set; }
    // The catalog calls the technical description "effect" and the gameplay effect "tag".
    private string _rawDescription, _rawTag;
    public string Description { get => EnumNames.Translated($"tech.effect.{Id}", _rawDescription ?? ""); set => _rawDescription = value; }
    public string EffectDescription { get => Description; set => Description = value; }
    public string TagDescription { get => EnumNames.Translated($"tech.tag.{Id}", _rawTag ?? ""); set => _rawTag = value; }
    public bool IsResearched { get; set; }

    internal TechInfo(string id, TechBranch branch, int level, int manMonths,
        SkillType priSkill, int priLevel, SkillType? secSkill, int secLevel, string prereq)
        : this(id, null, branch, level, manMonths, priSkill, priLevel, secSkill, secLevel, prereq, null, null) { }

    public TechInfo(string id, string name, TechBranch branch, int level, int manMonths,
        SkillType priSkill, int priLevel, SkillType? secSkill, int secLevel,
        string prereq, string desc, string effect)
    {
        Id = id; _rawName = name; Branch = branch; Level = level;
        RequiredManMonths = manMonths;
        PrimarySkill = priSkill; PrimarySkillLevel = 2 * priLevel;
        SecondarySkill = secSkill; SecondarySkillLevel = 2 * secLevel;
        Prerequisite = prereq; _rawDescription = desc; _rawTag = effect;
        IsResearched = false;
    }
}

public struct HouseInfo
{
    internal HouseTier Tier;
    private string _name;
    public string Name { get => _name ?? Tier.Name(); set => _name = value; }
    public int Capacity { get; set; }
    public float MoveCost { get; set; }         // 搬家费用
    public float MonthlyRent { get; set; }      // 月租
    public Vector3 Size { get; set; }           // 房子3D尺寸
    public Color Color { get; set; }
    public int WindowCount { get; set; }
}

public struct BonusRoomInfo
{
    internal BonusRoom Room;
    private string _name;
    public string Name { get => _name ?? Room.Name(); set => _name = value; }
    public int Capacity { get; set; }
    public float Cost { get; set; }
    public float MonthlyRent { get; set; }
    private string _bonusDesc;
    public string BonusDesc { get => _bonusDesc ?? Room.BonusDesc(); set => _bonusDesc = value; }
}

public struct OutsourceContract
{
    public string Name { get; set; }
    public OutsourceDifficulty Difficulty { get; set; }
    public int RequiredMonths { get; set; }
    public float Payment { get; set; }
    internal float? DepositPaid { get; set; }
    internal static float DepositFor(float price) => MathF.Floor(price * .5f);
    // Old desk contracts paid exactly half up front, including fractional yuan.
    internal float FinalPayment => Payment - (DepositPaid ?? Payment * .5f);
    internal const int LatePercent = 15;
    internal float FinalPaymentAfterDelay(int delayedMonths)
    {
        int percent = Math.Max(0, 100 - LatePercent * Math.Clamp(delayedMonths, 0, 7));
        return percent == 100 ? FinalPayment : (float)Math.Floor((decimal)FinalPayment * percent / 100);
    }
    internal OutsourceTask DeliveryTask { get; set; }
    public float PenaltyRate { get; set; }
    public SkillType PrimarySkill { get; set; }
    public int MinSkillLevel { get; set; }
    public int ExpReward { get; set; }
}

/// <summary>
/// 项目选项的开局排序、科技 ID 和可用性查询。
/// </summary>
public static class GameInitialUnlocks
{
    // Preserve the project pickers' existing order. Availability comes from the ledger.
    public static readonly GameGenre[] StartGenres = {
        GameGenre.RPG, GameGenre.ACT, GameGenre.AVG, GameGenre.SLG,
        GameGenre.FPS, GameGenre.SIM, GameGenre.RAC, GameGenre.SPO,
        GameGenre.MUS, GameGenre.PZL
    };
    public static readonly GameTheme[] StartThemes = {
        GameTheme.Fantasy, GameTheme.SciFi, GameTheme.Modern,
        GameTheme.Historical, GameTheme.PostApoc,
        GameTheme.Comedy, GameTheme.Horror, GameTheme.Mystery, GameTheme.Romance,
        GameTheme.War, GameTheme.School
    };

    private static string GenreTechId(GameGenre genre) => "genre_" + genre.ToString().ToLowerInvariant();

    private static string ThemeTechId(GameTheme theme) => "theme_" + (theme switch
    {
        GameTheme.Cyberpunk => "cyber",
        GameTheme.Steampunk => "steam",
        _ => theme.ToString().ToLowerInvariant()
    });

    private static bool HasResearchBranch(string id, TechBranch branch) =>
        TechTreeData.AllTech.TryGetValue(id, out var tech) && tech.Branch == branch;

    private static string ResearchId(string id, TechBranch branch) =>
        HasResearchBranch(id, branch) && !WorldTechCatalog.IsDefaultStartChoice(id) ? id : null;

    internal static string GenreResearchId(GameGenre genre) => ResearchId(GenreTechId(genre), TechBranch.GenreUnlock);

    internal static string ThemeResearchId(GameTheme theme) => ResearchId(ThemeTechId(theme), TechBranch.ThemeUnlock);

    private static bool IsChoiceUnlocked(string id, TechBranch branch, WorldTechState world) =>
        (WorldTechCatalog.BuiltIn.Find(id)?.Domain == WorldTechCatalog.GameChoicesDomain || HasResearchBranch(id, branch)) &&
        world.IsAvailable(id);

    internal static bool IsGenreUnlocked(GameGenre genre, WorldTechState world) =>
        IsChoiceUnlocked(GenreTechId(genre), TechBranch.GenreUnlock, world);

    internal static bool IsThemeUnlocked(GameTheme theme, WorldTechState world) =>
        IsChoiceUnlocked(ThemeTechId(theme), TechBranch.ThemeUnlock, world);
}

/// <summary>
/// 房子等级数据
/// </summary>
public static class HouseData
{
    public static readonly Dictionary<HouseTier, HouseInfo> Data = new()
    {
        [HouseTier.Garage] = new HouseInfo { Tier = HouseTier.Garage, Capacity = 2, MoveCost = 0, MonthlyRent = 1500, Size = new Vector3(7, 2.2f, 5), Color = new Color(0.55f, 0.45f, 0.35f), WindowCount = 2 },
        [HouseTier.SmallOffice] = new HouseInfo { Tier = HouseTier.SmallOffice, Capacity = 5, MoveCost = 80000, MonthlyRent = 5000, Size = new Vector3(8, 2.4f, 6), Color = new Color(0.6f, 0.65f, 0.7f), WindowCount = 4 },
        [HouseTier.MediumOffice] = new HouseInfo { Tier = HouseTier.MediumOffice, Capacity = 12, MoveCost = 300000, MonthlyRent = 15000, Size = new Vector3(12, 2.8f, 9), Color = new Color(0.65f, 0.7f, 0.75f), WindowCount = 6 },
        [HouseTier.LargeOffice] = new HouseInfo { Tier = HouseTier.LargeOffice, Capacity = 25, MoveCost = 800000, MonthlyRent = 40000, Size = new Vector3(16, 3.2f, 12), Color = new Color(0.7f, 0.75f, 0.8f), WindowCount = 10 },
        [HouseTier.HighRise] = new HouseInfo { Tier = HouseTier.HighRise, Capacity = 50, MoveCost = 2500000, MonthlyRent = 120000, Size = new Vector3(22, 4.0f, 16), Color = new Color(0.75f, 0.8f, 0.85f), WindowCount = 16 },
    };

    public static HouseTier NextTier(HouseTier current)
    {
        return current switch
        {
            HouseTier.Garage => HouseTier.SmallOffice,
            HouseTier.SmallOffice => HouseTier.MediumOffice,
            HouseTier.MediumOffice => HouseTier.LargeOffice,
            HouseTier.LargeOffice => HouseTier.HighRise,
            _ => HouseTier.HighRise
        };
    }

    public static bool CanUpgrade(HouseTier current) => current != HouseTier.HighRise;
}

/// <summary>
/// 额外房间数据
/// </summary>
public static class BonusRoomData
{
    public static readonly Dictionary<BonusRoom, BonusRoomInfo> Data = new()
    {
        [BonusRoom.MeetingRoom] = new BonusRoomInfo { Room = BonusRoom.MeetingRoom, Capacity = 0, Cost = 30000, MonthlyRent = 4000 },
        [BonusRoom.ServerRoom] = new BonusRoomInfo { Room = BonusRoom.ServerRoom, Capacity = 0, Cost = 100000, MonthlyRent = 10000 },
        [BonusRoom.ArtStudio] = new BonusRoomInfo { Room = BonusRoom.ArtStudio, Capacity = 2, Cost = 80000, MonthlyRent = 8000 },
        [BonusRoom.AudioLab] = new BonusRoomInfo { Room = BonusRoom.AudioLab, Capacity = 2, Cost = 60000, MonthlyRent = 6000 },
        [BonusRoom.Lounge] = new BonusRoomInfo { Room = BonusRoom.Lounge, Capacity = 0, Cost = 40000, MonthlyRent = 5000 },
    };
}

// ═══════════════════════ 枚举中文名（支持国际化） ═══════════════════════
public static class EnumNames
{
    internal static string Translated(string key, string fallback)
    {
        string text = Loc.Tr(key);
        return text == key ? fallback : text;
    }
    internal static string SynergyName(string tag) => Translated($"synergy.{tag}", tag);
    public static string Name(this GameGenre g) => Loc.Tr($"genre.{g}");
    public static string Name(this GameTheme t) => Loc.Tr($"theme.{t}");
    public static string Name(this Platform p) => p == Platform.PC && Services.GameManager is { } game
        ? game.IndustryPcPlatformName() : Loc.Tr($"plat.{p}");
    public static string Name(this DevPhase d) => Loc.Tr($"phase.{d}");
    public static string Name(this SkillType s) => Loc.Tr($"skill.{s}");
    public static string Name(this MarketingStrategy m) => Loc.Tr($"mkt.{m}");
    public static string Name(this EngineBizModel e) => Loc.Tr($"eng.{e}");
    public static string Name(this BonusRoom b) => Loc.Tr($"room.{b}");
    public static string Name(this HouseTier h) => Loc.Tr($"house.{h}");
    public static string BonusDesc(this BonusRoom b) => Loc.Tr($"room.{b}_desc");
    public static string Name(this GameComponent c) => c.Name;
    public static string CompDesc(this GameComponent c) => c.Description;
    public static string Name(this ComponentCategory cat) => Loc.Tr($"compcat.{cat}");
}
