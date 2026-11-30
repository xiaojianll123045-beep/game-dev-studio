using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

/// <summary>
/// 技术债务系统管理器
/// 模拟"为了赶进度写烂代码，未来必须偿还"的现实困境
/// </summary>
public partial class TechDebtManager : Node
{
    // ── 债务阶段 ──
    public enum DebtTier { Healthy, Warning, Dangerous, Critical }

    // ── 状态 ──
    public bool HasCrashed { get; set; }       // 是否触发过屎山崩溃
    public int CrashRecoveryMonths { get; set; } // 崩溃后强制重构剩余月数

    // ── 996 冲刺 ──
    private bool _crunchMode;
    public bool CrunchMode
    {
        get => _crunchMode;
        set { _crunchMode = value; if (!value) ActiveCrunchMonths = 0; }
    }
    internal int LastCrunchMonth { get; set; } = -1;
    public int ActiveCrunchMonths { get; set; }
    public bool LeverageUnlocked { get; set; }      // 债务>50时开放杠杆
    public bool LeverageNotified { get; set; }      // 已弹出杠杆通知

    // ── 引用 ──
    private ResourceManager _res;
    private EmployeeManager _empMgr;
    private GameDevManager _devMgr;
    private GameManager _gm;
    private bool _warned80;

    // ── 静态辅助 ──
    public static DebtTier GetTier(float debt)
    {
        if (debt <= 30) return DebtTier.Healthy;
        if (debt <= 60) return DebtTier.Warning;
        if (debt <= 80) return DebtTier.Dangerous;
        return DebtTier.Critical;
    }

    public override void _Ready()
    {
        _res = GetNode<ResourceManager>("../ResourceManager");
        _empMgr = GetNode<EmployeeManager>("../EmployeeManager");
        _devMgr = GetNode<GameDevManager>("../GameDevManager");
        _gm = GetNode<GameManager>("..");
    }

    // Lazy fallback in case other managers are accessed before _Ready
    private ResourceManager Res => _res ??= GetNode<ResourceManager>("../ResourceManager");
    private EmployeeManager EmpMgr => _empMgr ??= GetNode<EmployeeManager>("../EmployeeManager");
    private GameManager GM => _gm ??= GetNode<GameManager>("..");

    // ═══════════════════════════════════════════
    // 每月固定债务累积
    // ═══════════════════════════════════════════

    /// <summary>每月检查（杠杆开放 + 冲刺效果）</summary>
    public void MonthlyTick()
    {
        int month = GM.GameMonth;
        if (LastCrunchMonth == month) return;
        if (LastCrunchMonth != month - 1) ActiveCrunchMonths = 0;
        LastCrunchMonth = month;
        if (CrashRecoveryMonths > 0) { ActiveCrunchMonths = 0; CrashRecoveryMonths--; return; }

        float total = ComputeTotalDebt();

        // ── 杠杆开放通知 ──
        if (total > 50 && !LeverageNotified)
        {
            LeverageUnlocked = true;
            LeverageNotified = true;
            GM.ShowPopup(
                Loc.Tr("debt.leverage_title"),
                Loc.Tr("debt.leverage_msg"),
                new Color(1f, 0.5f, 0.15f)
            );
        }
        if (total <= 50) { LeverageUnlocked = false; LeverageNotified = false; }

        // ── 996冲刺每月效果 ──
        if (CrunchMode && LeverageUnlocked)
        {
            ActiveCrunchMonths++;
            Services.AchievementManager?.TrackCrunch(ActiveCrunchMonths);
            // 冲刺加速债务（×1.5，合理杠杆而非自杀）
            foreach (var p in _devMgr.Projects.Where(p => p.Phase == DevPhase.Developing))
                p.TechDebt = Mathf.Min(100, p.TechDebt + 2.5f);
            // 员工满意度下降
            foreach (var e in EmpMgr.Employees)
                e.Satisfaction = Mathf.Max(0, e.Satisfaction - 3f);
        }
        else
        {
            ActiveCrunchMonths = 0;
        }

        CheckThresholds();
    }

    public void CheckThresholds()
    {
        float total = ComputeTotalDebt();

        // ── 满 100 崩溃事件 ──
        if (total >= 100 && !HasCrashed)
            TriggerDebtCrash();

        // ── 阈值 80 警告 ──
        if (total >= 80 && !_warned80)
        {
            _warned80 = true;
            GM.ShowPopup(
                Loc.TrF("debt.warn_title", total),
                Loc.Tr("debt.warn_msg"),
                new Color(1f, 0.5f, 0.15f)
            );
        }
        if (total < 80) _warned80 = false;
    }

    internal const int CleanupRate = 1000;
    internal readonly record struct DebtBreakdown(double Active, double Released, double Engines)
    {
        internal double Total => Active + Released + Engines;
        internal float Risk => (float)Math.Min(Total, 100);
        internal double Fee => Total > 0 ? Math.Max(1, Math.Round(Total * CleanupRate, MidpointRounding.AwayFromZero)) : 0;
    }

    private readonly HashSet<GameProject> _countedProjects = new(ReferenceEqualityComparer.Instance);
    private TechManager _tech;
    private TechManager Tech => _tech ??= GM.GetNode<TechManager>("TechManager");

    internal DebtBreakdown GetBreakdown()
    {
        var dev = _devMgr ??= GM.GetNode<GameDevManager>("GameDevManager");
        double active = 0, released = 0, engines = Tech.EngineTechDebt;
        foreach (var engine in GM.Engines) engines += engine.TechDebt;
        // A released game can also remain in the project list. Separate games may share a title.
        foreach (var game in dev.CompletedProjects)
            if (_countedProjects.Add(game)) released += game.TechDebt;
        foreach (var game in dev.Projects)
            if (_countedProjects.Add(game))
            {
                if (game.IsReleased) released += game.TechDebt;
                else active += game.TechDebt;
            }
        _countedProjects.Clear();
        return new(active, released, engines);
    }

    public float ComputeTotalDebt() => GetBreakdown().Risk;

    /// <summary>计算单个引擎的债务</summary>
    public float ComputeEngineDebt(string engineName)
    {
        var eng = GM.Engines.Find(e => e.Name == engineName);
        return eng?.TechDebt ?? 0;
    }

    // ═══════════════════════════════════════════
    // 触发事件
    // ═══════════════════════════════════════════

    private void TriggerDebtCrash()
    {
        HasCrashed = true;
        CrashRecoveryMonths = 3;

        GM.ShowImportantEvent(
            Loc.Tr("debt.collapse_title"),
            Loc.Tr("debt.collapse_msg"),
            new Color(1f, 0.2f, 0.2f)
        );
    }

    // ═══════════════════════════════════════════
    // 后果查询（供其他系统调用）
    // ═══════════════════════════════════════════

    /// <summary>BUG 生成速率倍率</summary>
    public float BugRateMultiplier
    {
        get
        {
            float total = ComputeTotalDebt();
            float baseMult = 1f;
            var tier = GetTier(total);
            switch (tier)
            {
                case DebtTier.Warning: baseMult = 1.2f; break;
                case DebtTier.Dangerous: baseMult = 1.5f; break;
                case DebtTier.Critical: baseMult = 2.0f; break;
            }
            if (HasCrashed) baseMult += 0.3f;
            return baseMult;
        }
    }

    public float DevSpeedPenalty
    {
        get
        {
            var tier = GetTier(ComputeTotalDebt());
            switch (tier)
            {
                case DebtTier.Warning: return -0.05f;
                case DebtTier.Dangerous: return -0.15f;
                case DebtTier.Critical: return -0.30f;
                default: return 0;
            }
        }
    }

    public float InspirationMultiplier
    {
        get
        {
            float mult = 1f;
            float total = ComputeTotalDebt();
            if (total > 80) mult -= 0.5f;
            return mult;
        }
    }

    public float TrainingTimeMultiplier
    {
        get
        {
            var tier = GetTier(ComputeTotalDebt());
            return tier switch
            {
                DebtTier.Dangerous => 1.5f,
                DebtTier.Critical => 1.5f,
                _ => 1f
            };
        }
    }

    public float FatiguePerMonth
    {
        get
        {
            var tier = GetTier(ComputeTotalDebt());
            return tier == DebtTier.Critical ? 5f : 0;
        }
    }

    internal bool TryCommissionCleanup(double quotedFee)
    {
        var debt = GetBreakdown();
        if (quotedFee != debt.Fee || (debt.Total <= 0 && !HasCrashed)) return false;
        if (quotedFee > 0 && !Res.SpendMoney((float)quotedFee, "debt_cleanup")) return false;
        ClearStudioDebt();
        return true;
    }

    private void ClearStudioDebt()
    {
        Tech.EngineTechDebt = 0;
        foreach (var engine in GM.Engines) engine.TechDebt = 0;
        var dev = _devMgr ??= GM.GetNode<GameDevManager>("GameDevManager");
        foreach (var game in dev.Projects) game.TechDebt = 0;
        foreach (var game in dev.CompletedProjects) game.TechDebt = 0;
        Res.TechDebt = 0;
        if (HasCrashed) ResumeCrashTeams();
        HasCrashed = false;
        CrashRecoveryMonths = 0;
        CrunchMode = LeverageUnlocked = LeverageNotified = _warned80 = false;
    }

    internal void ResumeCrashTeams()
    {
        foreach (var team in GM.GetNode<TeamManager>("TeamManager").Teams)
        {
            if (team.Task != TeamTask.Refactor) continue;
            if (team.CurrentContract != null) team.Task = TeamTask.Outsource;
            else if (team.CurrentProject is { IsReleased: false }) team.Task = TeamTask.DevelopGame;
            else if (GM.Engines.Any(e => e.IsDeveloping && e.DevTeam == team)) team.Task = TeamTask.DevelopEngine;
            else team.Task = TeamTask.None;
        }
    }

    // Keep the existing team-based API available to mods.
    public void FullRefactor(Team team)
    {
        ClearStudioDebt();
        GM.ShowPopup(Loc.Tr("debt.refactor_done_title"), Loc.Tr("debt.refactor_done_msg"), new Color(0.3f, 0.8f, 1f));
    }

    /// <summary>复用前作代码（续作时调用）— 减30%开发时间，增加项目债务 15~25</summary>
    public void ApplyCodeReuse(GameProject proj)
    {
        float add = 15 + (float)new Random().NextDouble() * 10;
        proj.TechDebt += add;
        proj.EstimatedMonths *= 0.7f; // 30% 更快
        proj.DevLog.Add(Loc.TrF("debt.code_reuse_log", add));
    }
}
