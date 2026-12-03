using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>黑天鹅事件 — 行业突变，玩家必须做选择应对</summary>
public class BlackSwanEvent
{
    public string Id { get; set; }
    public string Title { get; set; }
    public string Description { get; set; }
    public int DurationMonths { get; set; } = 6;
    public int RemainingMonths { get; set; }

    /// <summary>当前生效的全局 modifiers</summary>
    public Dictionary<string, float> ActiveModifiers { get; set; } = new();

    /// <summary>玩家是否已做出应对</summary>
    public bool PlayerResponded { get; set; }

    /// <summary>玩家选择（0=选项A，1=选项B）</summary>
    public int PlayerChoice { get; set; }

    public string ChoiceATitle { get; set; }
    public string ChoiceADesc { get; set; }
    public string ChoiceBTitle { get; set; }
    public string ChoiceBDesc { get; set; }

    /// <summary>选择的效果（延迟一帧执行）</summary>
    public Action<int> OnChoose { get; set; }
    internal bool OffersLayoffs { get; init; }

    /// <summary>每月勾选效果</summary>
    public Action<GameManager> MonthlyEffect { get; set; }

    /// <summary>该事件是否为正面</summary>
    public bool IsPositive => ActiveModifiers.Values.Any(v => v > 1f);
}

/// <summary>全局黑天鹅事件管理器</summary>
public static class BlackSwanManager
{
    public static List<BlackSwanEvent> ActiveEvents { get; } = new();
    public static List<BlackSwanEvent> EventHistory { get; } = new();

    private static readonly Random _rng = new();

    /// <summary>Mod 注册自定义事件模板</summary>
    public static void RegisterTemplate(Func<BlackSwanEvent> template)
    {
        if (template != null) _templates.Add(template);
    }

    /// <summary>所有可用事件模板</summary>
    private static readonly List<Func<BlackSwanEvent>> _templates = new()
    {
        CreateOpenWorldFatigue,
        CreatePlatformBoom,
        CreateEconomicCrisis,
        CreateGenreRevival,
        CreateTechLeap,
        CreatePiracyWave,
        CreateIndieSpring,
    };

    private static readonly int BuiltInTemplateCount = _templates.Count;
    internal static void ClearModTemplates() => _templates.RemoveRange(BuiltInTemplateCount, _templates.Count - BuiltInTemplateCount);

    /// <summary>每月调用，极低概率触发新事件</summary>
    public static void MonthlyTick(GameManager gm)
    {
        // 已有事件到期
        for (int i = ActiveEvents.Count - 1; i >= 0; i--)
        {
            ActiveEvents[i].RemainingMonths--;
            if (ActiveEvents[i].RemainingMonths <= 0)
            {
                EventHistory.Add(ActiveEvents[i]);
                ActiveEvents.RemoveAt(i);
            }
        }

        // 触发新事件（~3% 每月概率）
        if (ActiveEvents.Count == 0 && _rng.NextDouble() < 0.03 && gm.GameMonth > 3)
        {
            ModAPI.FireHooks(ModAPI.GameHook.BeforeBlackSwan);
            var evt = _templates[_rng.Next(_templates.Count)]();
            StartEvent(gm, evt);
        }
    }

    internal static void StartEvent(GameManager gm, BlackSwanEvent evt)
    {
        evt.RemainingMonths = evt.DurationMonths;
        ActiveEvents.Add(evt);
        var staff = gm.GetNode<EmployeeManager>("EmployeeManager");
        bool Pending() => ActiveEvents.Contains(evt) && !evt.PlayerResponded;
        bool Respond(int choice, string label)
        {
            if (!Pending()) return false;
            if (evt.OffersLayoffs && choice == 0)
            {
                if (!staff.TryMakeCrisisLayoffs()) return false;
                var devMgr = gm.GetNodeOrNull<GameDevManager>("GameDevManager");
                if (devMgr != null) devMgr.PublisherReputation = Mathf.Max(0, devMgr.PublisherReputation - 0.15f);
            }
            evt.PlayerResponded = true;
            evt.PlayerChoice = choice;
            evt.OnChoose?.Invoke(choice);
            gm.ShowToast(evt.Title, Loc.TrF("interface.swan.chosen", label), choice == 0 ? Theme.Success : Theme.Warning);
            ModAPI.FireHooks(ModAPI.GameHook.AfterBlackSwanResponse);
            return true;
        }
        var options = new List<GameManager.StudioEventOption>();
        if (evt.OffersLayoffs)
        {
            if (staff.CanMakeCrisisLayoffs)
                options.Add(new(evt.ChoiceATitle + " · " + evt.ChoiceADesc, () => Respond(0, evt.ChoiceATitle), () => staff.CanMakeCrisisLayoffs));
        }
        else options.Add(new(evt.ChoiceATitle, () => Respond(0, evt.ChoiceATitle)));
        options.Add(new(evt.ChoiceBTitle, () => Respond(1, evt.ChoiceBTitle)));
        gm.AddStudioEvent($"black_swan:{evt.Id}", Pending, evt.Title, evt.Description, Theme.Danger, options.ToArray(), true);
    }

    /// <summary>获取当前对所有游戏的销量 modifier</summary>
    public static float GetSalesModifier(GameProject proj)
    {
        float mod = 1f;
        foreach (var evt in ActiveEvents)
            foreach (var kv in evt.ActiveModifiers)
            {
                if (kv.Key == "all_sales") mod *= kv.Value;
                if (kv.Key == "genre_sales" && proj != null && proj.Genre.ToString() == evt.Id.Split('_')[1]) mod *= kv.Value;
            }
        return mod;
    }

    // ═══════════════════ 事件模板 ═══════════════════

    private static BlackSwanEvent CreateOpenWorldFatigue() => new()
    {
        Id = "openworld_fatigue",
        Title = Loc.Tr("interface.swan.openworld_fatigue.title"),
        Description = Loc.Tr("interface.swan.openworld_fatigue.description"),
        DurationMonths = 6,
        ActiveModifiers = new() { ["genre_sales_openworld"] = 0.6f },
        ChoiceATitle = Loc.Tr("interface.swan.openworld_fatigue.option_a"),
        ChoiceADesc = Loc.Tr("interface.swan.openworld_fatigue.detail_a"),
        ChoiceBTitle = Loc.Tr("interface.swan.openworld_fatigue.option_b"),
        ChoiceBDesc = Loc.Tr("interface.swan.openworld_fatigue.detail_b"),
        OnChoose = (c) => { if (c == 0) GD.Print("[黑天鹅] 选择转型"); },
    };

    private static BlackSwanEvent CreatePlatformBoom() => new()
    {
        Id = "platform_boom",
        Title = Loc.Tr("interface.swan.platform_boom.title"),
        Description = Loc.Tr("interface.swan.platform_boom.description"),
        DurationMonths = 3,
        ActiveModifiers = new(),
        ChoiceATitle = Loc.Tr("interface.swan.platform_boom.option_a"),
        ChoiceADesc = Loc.Tr("interface.swan.platform_boom.detail_a"),
        ChoiceBTitle = Loc.Tr("interface.swan.platform_boom.option_b"),
        ChoiceBDesc = Loc.Tr("interface.swan.platform_boom.detail_b"),
        OnChoose = (c) =>
        {
            if (c == 0) GD.Print("[黑天鹅] 选择跟进新平台");
        },
    };

    internal static BlackSwanEvent CreateEconomicCrisis() => new()
    {
        Id = "economic_crisis",
        Title = Loc.Tr("interface.swan.economic_crisis.title"),
        Description = Loc.Tr("interface.swan.economic_crisis.description"),
        DurationMonths = 6,
        ActiveModifiers = new() { ["all_sales"] = 0.8f },
        ChoiceATitle = Loc.Tr("interface.swan.economic_crisis.option_a"),
        ChoiceADesc = Loc.Tr("interface.swan.economic_crisis.detail_a"),
        ChoiceBTitle = Loc.Tr("interface.swan.economic_crisis.option_b"),
        ChoiceBDesc = Loc.Tr("interface.swan.economic_crisis.detail_b"),
        OffersLayoffs = true,
    };

    private static BlackSwanEvent CreateGenreRevival() => new()
    {
        Id = "genre_revival",
        Title = Loc.Tr("interface.swan.genre_revival.title"),
        Description = Loc.Tr("interface.swan.genre_revival.description"),
        DurationMonths = 8,
        ActiveModifiers = new() { ["genre_bonus_retro"] = 1.5f },
        ChoiceATitle = Loc.Tr("interface.swan.genre_revival.option_a"),
        ChoiceADesc = Loc.Tr("interface.swan.genre_revival.detail_a"),
        ChoiceBTitle = Loc.Tr("interface.swan.genre_revival.option_b"),
        ChoiceBDesc = Loc.Tr("interface.swan.genre_revival.detail_b"),
        OnChoose = (c) => GD.Print("[黑天鹅] 选择", c == 0 ? "跟风" : "精雕"),
    };

    private static BlackSwanEvent CreateTechLeap() => new()
    {
        Id = "tech_leap",
        Title = Loc.Tr("interface.swan.tech_leap.title"),
        Description = Loc.Tr("interface.swan.tech_leap.description"),
        DurationMonths = 6,
        ActiveModifiers = new(),
        ChoiceATitle = Loc.Tr("interface.swan.tech_leap.option_a"),
        ChoiceADesc = Loc.Tr("interface.swan.tech_leap.detail_a"),
        ChoiceBTitle = Loc.Tr("interface.swan.tech_leap.option_b"),
        ChoiceBDesc = Loc.Tr("interface.swan.tech_leap.detail_b"),
        OnChoose = (c) => GD.Print("[黑天鹅] 选择", c == 0 ? "全面AI" : "谨慎"),
    };

    private static BlackSwanEvent CreatePiracyWave() => new()
    {
        Id = "piracy_wave",
        Title = Loc.Tr("interface.swan.piracy_wave.title"),
        Description = Loc.Tr("interface.swan.piracy_wave.description"),
        DurationMonths = 6,
        ActiveModifiers = new() { ["all_sales"] = 0.7f },
        ChoiceATitle = Loc.Tr("interface.swan.piracy_wave.option_a"),
        ChoiceADesc = Loc.Tr("interface.swan.piracy_wave.detail_a"),
        ChoiceBTitle = Loc.Tr("interface.swan.piracy_wave.option_b"),
        ChoiceBDesc = Loc.Tr("interface.swan.piracy_wave.detail_b"),
        OnChoose = (c) => GD.Print("[黑天鹅] 选择", c == 0 ? "加密" : "社群"),
    };

    private static BlackSwanEvent CreateIndieSpring() => new()
    {
        Id = "indie_spring",
        Title = Loc.Tr("interface.swan.indie_spring.title"),
        Description = Loc.Tr("interface.swan.indie_spring.description"),
        DurationMonths = 9,
        ActiveModifiers = new() { ["indie_bonus"] = 1.6f },
        ChoiceATitle = Loc.Tr("interface.swan.indie_spring.option_a"),
        ChoiceADesc = Loc.Tr("interface.swan.indie_spring.detail_a"),
        ChoiceBTitle = Loc.Tr("interface.swan.indie_spring.option_b"),
        ChoiceBDesc = Loc.Tr("interface.swan.indie_spring.detail_b"),
        OnChoose = (c) => GD.Print("[黑天鹅] 选择", c == 0 ? "独立" : "规模"),
    };
}
