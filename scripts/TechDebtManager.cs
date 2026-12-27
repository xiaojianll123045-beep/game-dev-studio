using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

// Ordinary reductions can touch only the balance outside the post-refactor repair backlog.
internal sealed class TechDebtAccount
{
    private float _total;
    internal float Total { get => _total; set => _total = Math.Max(RepairBalance, value); }
    internal float RepairBalance { get; private set; }
    internal float Eligible => _total - RepairBalance;
    internal void Restore(float total, float repair)
    {
        _total = Math.Max(0, total);
        RepairBalance = Math.Clamp(repair, 0, _total);
    }
    private const float RepairCap = 10;
    internal float CommissionRemainder => RepairBalance + Math.Min(Eligible * .1f, Math.Max(0, RepairCap - RepairBalance));
    internal void Commission() => Restore(CommissionRemainder, CommissionRemainder);
    internal float Repair(float budget)
    {
        float used = Math.Min(budget, RepairBalance);
        RepairBalance -= used;
        _total -= used;
        return budget - used;
    }
}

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
        set => _crunchMode = value;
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
        if (CrashRecoveryMonths > 0)
        {
            ActiveCrunchMonths = 0;
            if (ComputeTotalDebt() < RecoveryRisk) EndCrash();
            else
            {
                HasCrashed = true;
                if (--CrashRecoveryMonths == 0) ResumeCrashTeams();
            }
            return;
        }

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
        if (GM.F19WorkedCrunch)
        {
            ActiveCrunchMonths++;
            Services.AchievementManager?.TrackCrunch(ActiveCrunchMonths);
            // 冲刺加速债务（×1.5，合理杠杆而非自杀）
            foreach (var p in _devMgr.Projects.Where(p => p.Phase == DevPhase.Developing))
                p.ApplyCappedDebtChange((float)(2.5 * GM.StudioCampusDebtFactor * GM.F19ProjectCrunchShare(p)));
            // 员工满意度下降
            foreach (var e in EmpMgr.Employees)
                e.Satisfaction = Mathf.Max(0, e.Satisfaction - 3f * GM.F19EmployeeCrunchShare(e));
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

        if (total < RecoveryRisk) EndCrash();

        // A completed countdown can resume work without rearming the crash at high risk.
        if (total >= 100 && !HasCrashed && CrashRecoveryMonths == 0)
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

    private const float RecoveryRisk = 80;
    internal const int CleanupRate = 1000;
    private const int DeepCleanupRate = 2000;
    internal readonly record struct DebtBreakdown(double Active, double Released, double Engines, double RepairBalance)
    {
        internal double Total => Active + Released + Engines;
        internal float Risk => (float)Math.Min(Total, 100);
        internal double Eligible => Math.Max(0, Total - RepairBalance);
        internal bool CanCommission(bool crashed) => Eligible > 0 || (Total == 0 && crashed);
        internal double Fee => Eligible > 0 ? Math.Max(1, Math.Round(Eligible * CleanupRate, MidpointRounding.AwayFromZero)) : 0;
    }

    internal sealed record CleanupQuote(long Fee, bool Deep, bool CanCommission,
        (TechDebtAccount Account, float Total, float Repair)[] Balances);

    internal CleanupQuote QuoteCleanup()
    {
        var accounts = Accounts().Select(a => (Account: a, Total: a.Total, Repair: a.RepairBalance)).ToArray();
        double eligible = accounts.Sum(row => (double)row.Total - row.Repair);
        double repair = accounts.Sum(row => (double)row.Repair);
        bool deep = repair > 0 && (eligible <= 0 || HasCrashed || CrashRecoveryMonths > 0 ||
            accounts.Sum(row => (double)row.Account.CommissionRemainder) >= RecoveryRisk);
        double amount = eligible * CleanupRate + (deep ? repair * DeepCleanupRate : 0);
        if (!double.IsFinite(amount) || amount >= (double)long.MaxValue) return new(0, deep, false, accounts);
        long fee = amount > 0 ? Math.Max(1L, (long)Math.Round(amount, MidpointRounding.AwayFromZero)) : 0;
        return new(fee, deep, fee > 0 || accounts.All(row => row.Total == 0) && (HasCrashed || CrashRecoveryMonths > 0), accounts);
    }

    internal bool CanAffordCleanup(CleanupQuote quote) => quote.Fee == 0 || Res.AvailableForBank(quote.Fee) >= quote.Fee;

    private readonly HashSet<GameProject> _countedProjects = new(ReferenceEqualityComparer.Instance);
    private TechManager _tech;
    private TechManager Tech => _tech ??= GM.GetNode<TechManager>("TechManager");

    internal DebtBreakdown GetBreakdown()
    {
        var dev = _devMgr ??= GM.GetNode<GameDevManager>("GameDevManager");
        double active = 0, released = 0, engines = Tech.EngineTechDebt;
        double repair = Tech.IterationDebt.RepairBalance;
        foreach (var engine in GM.Engines) { engines += engine.TechDebt; repair += engine.DebtAccount.RepairBalance; }
        // A released game may still appear in both lists. Distinct names are not required.
        foreach (var game in dev.CompletedProjects)
            if (_countedProjects.Add(game)) { released += game.TechDebt; repair += game.DebtAccount.RepairBalance; }
        foreach (var game in dev.Projects)
            if (_countedProjects.Add(game))
            {
                if (game.IsReleased) released += game.TechDebt;
                else active += game.TechDebt;
                repair += game.DebtAccount.RepairBalance;
            }
        _countedProjects.Clear();
        return new(active, released, engines, repair);
    }

    private IEnumerable<TechDebtAccount> Accounts()
    {
        yield return Tech.IterationDebt;
        foreach (var engine in GM.Engines) yield return engine.DebtAccount;
        var dev = _devMgr ??= GM.GetNode<GameDevManager>("GameDevManager");
        foreach (var project in dev.Projects.Concat(dev.CompletedProjects).Distinct<GameProject>(ReferenceEqualityComparer.Instance))
            yield return project.DebtAccount;
    }

    internal void CreditBugFixes(GameProject project, int fixedCount)
    {
        if (fixedCount <= 0 || (!_devMgr.Projects.Contains(project) && !_devMgr.CompletedProjects.Contains(project))) return;
        // Four real fixes retire one point. Prefer the project and its engine before shared maintenance.
        float budget = project.DebtAccount.Repair(fixedCount * .25f);
        if (budget > 0 && GM.Engines.Find(e => e.Name == project.EngineName) is { } engine)
            budget = engine.DebtAccount.Repair(budget);
        if (budget <= 0) return;
        foreach (var account in Accounts())
            if ((budget = account.Repair(budget)) <= 0) break;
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
            Loc.Tr("debt.warn_msg"),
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
        var quote = QuoteCleanup();
        return quotedFee == quote.Fee && TryCommissionCleanup(quote);
    }

    internal bool TryCommissionCleanup(CleanupQuote quoted)
    {
        if (quoted == null) return false;
        var current = QuoteCleanup();
        if (!current.CanCommission || quoted.Fee != current.Fee || quoted.Deep != current.Deep ||
            !quoted.Balances.SequenceEqual(current.Balances)) return false;
        if (current.Fee > 0 && !Res.PostExactCorporateCash(-current.Fee, "debt_cleanup")) return false;
        RefactorStudioDebt(current.Deep);
        return true;
    }

    internal void WorkCrashMaintenance(float engineBudget)
    {
        if (engineBudget <= 0 || CrashRecoveryMonths <= 0) return;
        float remaining = GM.Engines.Count == 0 ? engineBudget : 0;
        foreach (var engine in GM.Engines)
        {
            var account = engine.DebtAccount;
            float applied = Math.Min(engineBudget, account.Eligible);
            account.Total -= applied;
            remaining += engineBudget - applied;
        }
        if (remaining <= 0) return;
        foreach (var engine in GM.Engines)
            if ((remaining = engine.DebtAccount.Repair(remaining)) <= 0) return;
        foreach (var account in Accounts())
            if ((remaining = account.Repair(remaining)) <= 0) break;
    }

    private void EndCrash()
    {
        bool wasRecovering = CrashRecoveryMonths > 0;
        HasCrashed = false;
        CrashRecoveryMonths = 0;
        if (wasRecovering) ResumeCrashTeams();
    }

    private void RefactorStudioDebt(bool deep = false)
    {
        foreach (var account in Accounts())
            if (deep) account.Restore(0, 0); else account.Commission();
        Res.TechDebt = ComputeTotalDebt();
        if (Res.TechDebt < RecoveryRisk) { EndCrash(); _warned80 = false; }
        CrunchMode = LeverageUnlocked = LeverageNotified = false;
        LastCrunchMonth = -1;
        ActiveCrunchMonths = 0;
    }

    internal void ResumeCrashTeams()
    {
        foreach (var team in GM.GetNode<TeamManager>("TeamManager").Teams)
        {
            if (team.Task != TeamTask.Refactor) continue;
            if (team.CurrentContract != null) team.Task = TeamTask.Outsource;
            else if (team.CurrentProject is { IsReleased: false }) team.Task = TeamTask.DevelopGame;
            else if (GM.F07MiddlewareOccupies(team) || GM.TechnicalAssetResearchOccupies(team) ||
                GM.Engines.Any(e => e.IsDeveloping && e.DevTeam == team)) team.Task = TeamTask.DevelopEngine;
            else team.Task = TeamTask.None;
        }
    }

    // Keep the existing team-based API available to mods.
    public void FullRefactor(Team team)
    {
        RefactorStudioDebt();
        GM.ShowToast(Loc.Tr("debt.refactor_done_title"), Loc.TrF("debt.risk_total", ComputeTotalDebt()), new Color(0.3f, 0.8f, 1f));
    }

    /// <summary>复用前作代码（续作时调用）— 减30%开发时间，增加项目债务 15~25</summary>
    public void ApplyCodeReuse(GameProject proj)
    {
        float add = 15 + (float)IndustryReplay.For("tech-debt").NextDouble() * 10;
        proj.TechDebt += add;
        proj.EstimatedMonths *= 0.7f; // 30% 更快
        proj.DevLog.Add(Loc.TrF("debt.code_reuse_log", add));
    }
}
