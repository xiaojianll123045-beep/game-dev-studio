using System;
using Godot;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// 科技研发管理器
/// </summary>
public partial class TechManager : Node
{
    // 已研发科技及进度
    public Dictionary<string, bool> ResearchedTech { get; private set; } = new();
    public Dictionary<string, float> ResearchProgress { get; private set; } = new(); // techId -> 已用人月

    private GameManager _gm;

    // 引擎商业化 — 委托给主引擎（_gm.Engines[0]），统一数据源
    private GameEngine PrimaryEngine => _gm?.Engines?.Count > 0 ? _gm.Engines[0] : null;
    // AI 签约只使用主引擎。首月授权费已在签约时收取，续费时排除这批授权。
    private int _subscriptionsPaidAtSignup;

    internal void BeginEngineRevenueMonth()
    {
        _subscriptionsPaidAtSignup = 0;
        foreach (var engine in _gm.Engines) engine.MonthlyRevenue = 0;
    }

    internal void CollectAiLicenseFee(ResourceManager res)
    {
        var engine = PrimaryEngine;
        if (engine == null) return;
        if (engine.BizModel == EngineBizModel.Subscription)
        {
            _subscriptionsPaidAtSignup++;
            res.EarnEngineRevenue(engine, engine.SubscriptionPrice * 5);
        }
        else if (engine.BizModel == EngineBizModel.Buyout)
            res.EarnEngineRevenue(engine, engine.BuyoutPrice * 5);
    }

    internal float SubscriptionRevenueDue(GameEngine engine)
    {
        int prepaid = engine == PrimaryEngine ? _subscriptionsPaidAtSignup : 0;
        return Math.Max(0, engine.LicenseCount - prepaid) * engine.SubscriptionPrice;
    }

    public bool EngineOpenForLicense { get; set; } = true;
    public EngineBizModel EngineModel
    {
        get => PrimaryEngine?.BizModel ?? EngineBizModel.Closed;
        set { if (PrimaryEngine != null) PrimaryEngine.BizModel = value; }
    }
    public float RoyaltyRate
    {
        get => PrimaryEngine?.RoyaltyRate ?? 0.1f;
        set { if (PrimaryEngine != null) PrimaryEngine.RoyaltyRate = value; }
    }
    public float BuyoutPrice
    {
        get => PrimaryEngine?.BuyoutPrice ?? 500000f;
        set { if (PrimaryEngine != null) PrimaryEngine.BuyoutPrice = value; }
    }
    public float SubscriptionPrice
    {
        get => PrimaryEngine?.SubscriptionPrice ?? 20000f;
        set { if (PrimaryEngine != null) PrimaryEngine.SubscriptionPrice = value; }
    }
    public int EngineLicenseCount
    {
        get => PrimaryEngine?.LicenseCount ?? 0;
        set { if (PrimaryEngine != null) PrimaryEngine.LicenseCount = value; }
    }
    public float EngineMarketShare
    {
        get => PrimaryEngine?.MarketShare ?? 0;
        set { if (PrimaryEngine != null) PrimaryEngine.MarketShare = value; }
    }
    public float EngineReputation
    {
        get => PrimaryEngine?.Reputation ?? 0;
        set { if (PrimaryEngine != null) PrimaryEngine.Reputation = value; }
    }
    // ↑ 以上7个商业属性统一委托主引擎，不再在 TechManager / ResourceManager 中重复定义
    public List<string> EngineBugReports { get; private set; } = new(); // 待修复BUG
    public float EngineTechDebt { get; set; } // 引擎迭代累积的技术债务
    public int EngineGeneration { get; set; }  // 引擎代际（迭代次数）

    public override void _Ready()
    {
        _gm = GetNode<GameManager>("..");

        if (GlobalSettings.NewGame)
        {
            // 开局自带2D V1
            ResearchedTech["2d_v1"] = true;
        }
    }

    /// <summary>
    /// 是否已研发
    /// </summary>
    public bool IsResearched(string techId) =>
        ResearchedTech.TryGetValue(techId, out var v) && v;

    /// <summary>
    /// 获取某分支已研发的最高等级科技ID
    /// </summary>
    public string GetHighestInBranch(TechBranch branch)
    {
        string best = null;
        int bestLevel = -1;
        foreach (var kv in ResearchedTech)
        {
            if (kv.Value && TechTreeData.AllTech.TryGetValue(kv.Key, out var info))
            {
                if (info.Branch == branch && info.Level > bestLevel)
                {
                    best = kv.Key;
                    bestLevel = info.Level;
                }
            }
        }
        return best;
    }

    // Retain legacy entry points for mods. New team-based research cannot be started.
    public bool CanResearch(string techId, Team team) => false;
    public bool StartResearch(string techId, Team team) => false;

    public void CancelResearch(string techId)
    {
        ResearchProgress.Remove(techId);
    }

    // The original unlock effects only run when the AI discovers a technology for the first time.
    private void UnlockResearch(string techId)
    {
        ResearchedTech[techId] = true;

        // 灵感产出
        var res = _gm.GetNode<ResourceManager>("ResourceManager");
        res.GainInspiration(5 + Random.Shared.Next(10));

        // 自动解锁高等级覆盖低等级功能
        if (TechTreeData.AllTech.TryGetValue(techId, out var info))
        {
            if (info.Level > 1)
            {
                int separator = techId.LastIndexOf("_v", StringComparison.Ordinal);
                string baseId = separator >= 0 ? techId[..separator] : techId;
                for (int i = info.Level - 1; i >= 1; i--)
                {
                    string lowerId = $"{baseId}_v{i}";
                    if (TechTreeData.AllTech.ContainsKey(lowerId))
                        ResearchedTech[lowerId] = true;
                }
            }

            // 如果是引擎类科技，增加代际计数（但不弹窗，玩家手动升级引擎）
            bool isEngineTech = info.Branch == TechBranch.ProgramBase || info.Branch == TechBranch.Render2D || info.Branch == TechBranch.Render3D;
            if (isEngineTech)
                EngineGeneration++;
        }

        Services.AchievementManager?.TrackResearch(this);
        ModAPI.FireHooks(ModAPI.GameHook.AfterResearchComplete);
    }

    /// <summary>增量功能：引擎迭代时加债</summary>
    public void AddEngineFeature()
    {
        if (EngineTechDebt <= 0) Services.AchievementManager?.TrackDebtIncurred();
        EngineTechDebt = Mathf.Min(100, EngineTechDebt + 8 + Random.Shared.Next(7));
    }

    /// <summary>彻底重构：引擎迭代时归零债务</summary>
    public void FullEngineRefactor()
    {
        EngineTechDebt = 0;
        var res = _gm.GetNode<ResourceManager>("ResourceManager");
        res.GainInspiration(10);
    }

    /// <summary>
    /// 设置引擎商业模式
    /// </summary>
    public void SetEngineModel(EngineBizModel model)
    {
        ModAPI.FireHooks(ModAPI.GameHook.BeforeEngineLicense);
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeEngineLicense)) return;
        EngineModel = model; // 通过属性 setter → PrimaryEngine.BizModel
        _gm.GetNodeOrNull<TutorialManager>("TutorialManager")?.NotifyAction("engine_biz_set");

        switch (model)
        {
            case EngineBizModel.OpenSource:
                EngineReputation += 20;
                break;
            case EngineBizModel.Buyout:
                // 后续厂商购买时触发
                break;
            case EngineBizModel.Subscription:
                break;
            case EngineBizModel.Royalty:
                break;
        }
        ModAPI.FireHooks(ModAPI.GameHook.AfterEngineLicense);
    }

    /// <summary>
    /// 获取可用科技列表
    /// </summary>
    public List<TechInfo> GetAvailableTech(TechBranch branch)
    {
        var available = new List<TechInfo>();
        foreach (var info in TechTreeData.GetBranchTech(branch))
        {
            if (!IsResearched(info.Id) &&
                TechTreeData.PrerequisiteMet(info.Prerequisite, ResearchedTech))
                available.Add(info);
        }
        return available;
    }
}
