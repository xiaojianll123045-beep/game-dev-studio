using System;
using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

/// <summary>
/// 科技研发管理器
/// </summary>
public partial class TechManager : Node
{
    public Dictionary<string, float> ResearchProgress { get; private set; } = new(); // techId -> 已用人月

    private GameManager _gm;

    // 引擎商业化 — 委托给主引擎（_gm.Engines[0]），统一数据源
    private GameEngine PrimaryEngine => _gm?.Engines?.Count > 0 ? _gm.Engines[0] : null;
    internal void BeginEngineRevenueMonth()
    {
        foreach (var engine in _gm.Engines) engine.MonthlyRevenue = 0;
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
    internal readonly TechDebtAccount IterationDebt = new();
    public float EngineTechDebt { get => IterationDebt.Total; set => IterationDebt.Total = value; } // 引擎迭代累积的技术债务
    public int EngineGeneration { get; set; }  // 引擎代际（迭代次数）

    public override void _Ready() => _gm = GetNode<GameManager>("..");

    internal WorldTechState WorldTechnology => _gm.WorldTechnology;

    public bool IsResearched(string techId) => WorldTechnology.IsAvailable(techId) &&
        WorldTechnology.CanUse(GameManager.PlayerTechCompany, techId);

    internal IEnumerable<string> AcquiredStudioTechIds() => WorldTechnology.UsableTechIds(GameManager.PlayerTechCompany)
        .Where(id => TechTreeData.AllTech.ContainsKey(id) && WorldTechnology.IsAvailable(id));

    internal bool ResearchPrerequisitesAvailable(string techId) =>
        !WorldTechCatalog.IsDefaultStartChoice(techId) &&
        WorldTechCatalog.PrerequisitesFor(techId) is { } required &&
        required.All(WorldTechnology.IsAvailable) && (AppliedResearchCatalog.Find(techId) == null ||
            required.All(id => WorldTechnology.CanUse(GameManager.PlayerTechCompany, id)));

    internal bool UnlockModTechnology(string id)
    {
        if (IsResearched(id) || !ResearchPrerequisitesAvailable(id)) return false;
        WorldTechnology.Record(new(id, GameManager.PlayerTechCompany, WorldTechEvidenceKind.Actual,
            "mod", _gm.GameMonth, "mod/player/" + id));
        Services.AchievementManager?.TrackResearch(this);
        return true;
    }

    /// <summary>
    /// 获取某分支已研发的最高等级科技ID
    /// </summary>
    public string GetHighestInBranch(TechBranch branch)
    {
        string best = null;
        int bestLevel = -1;
        foreach (string id in AcquiredStudioTechIds())
        {
            var info = TechTreeData.AllTech[id];
            if (info.Branch == branch && info.Level > bestLevel)
            {
                best = id;
                bestLevel = info.Level;
            }
        }
        return best;
    }

    // A separately versioned order distinguishes staffed work from legacy team tasks.
    internal sealed record TeamResearchOrder(string TeamId, string TechId, long Budget, int CloseMonth, double PersonMonths);
    private readonly Dictionary<string, TeamResearchOrder> _researchOrders = new(StringComparer.Ordinal);
    private bool _completingResearch;
    internal IEnumerable<TeamResearchOrder> TeamResearchOrders => _researchOrders.Values.OrderBy(order => order.TeamId, StringComparer.Ordinal);
    internal static double TeamResearchUnitCost => TechRoadmap.Balance.BudgetUnit;
    internal static long DefaultTeamResearchBudget(Team team) =>
        (long)Math.Ceiling(Math.Max(1, team?.Members.Count ?? 0) * TeamResearchUnitCost);

    public bool CanResearch(string techId, Team team) => _gm != null && _gm.CanOrderTeamResearch &&
        team != null && _gm.OwnsResearchTeam(team) && !string.IsNullOrEmpty(team.DesktopId) &&
        team.Task == TeamTask.None && team.CurrentProject == null && team.CurrentContract == null && team.Members.Count > 0 &&
        !_researchOrders.ContainsKey(team.DesktopId) && CanTargetResearch(techId) &&
        !_researchOrders.Values.Any(order => order.TechId == techId) &&
        MeetsResearchSkills(team, TechTreeData.AllTech[techId]);

    private bool CanTargetResearch(string techId) => techId != null && TechTreeData.AllTech.TryGetValue(techId, out var tech) &&
        tech.RequiredManMonths > 0 && !IsResearched(techId) && ResearchPrerequisitesAvailable(techId);

    private static bool MeetsResearchSkills(Team team, TechInfo tech) =>
        team.Members.Any(e => e.GetSkillLevel(tech.PrimarySkill) >= tech.PrimarySkillLevel) &&
        (tech.SecondarySkill is not SkillType secondary || team.Members.Any(e => e.GetSkillLevel(secondary) >= tech.SecondarySkillLevel));

    public bool StartResearch(string techId, Team team) => StartResearch(techId, team, DefaultTeamResearchBudget(team));

    internal bool StartResearch(string techId, Team team, long budget)
    {
        if (budget <= 0 || !CanResearch(techId, team)) return false;
        _researchOrders.Add(team.DesktopId, new(team.DesktopId, techId, budget, _gm.GameMonth + 1, 0));
        team.TargetTech = TechTreeData.AllTech[techId];
        team.Task = TeamTask.ResearchTech;
        return true;
    }

    public void CancelResearch(string techId)
    {
        if (_gm?.CanOrderTeamResearch != true) return;
        foreach (var order in TeamResearchOrders.Where(order => order.TechId == techId).ToArray())
        {
            _researchOrders.Remove(order.TeamId);
            if (_gm.FindResearchTeam(order.TeamId) is { } team && team.Task == TeamTask.ResearchTech)
                ReleaseResearchTeam(team);
        }
    }

    private static void ReleaseResearchTeam(Team team)
    {
        team.Task = TeamTask.None;
        team.TargetTech = null;
    }

    internal void RecordTeamResearchDay(int workMonth, int monthLength)
    {
        foreach (var order in TeamResearchOrders.ToArray())
        {
            if (_gm.FindResearchTeam(order.TeamId) is not { } team || team.Task != TeamTask.ResearchTech)
            {
                _researchOrders.Remove(order.TeamId);
                continue;
            }
            if (order.CloseMonth != workMonth + 1 || team.TargetTech?.Id != order.TechId || team.OnTeamVacation ||
                !CanTargetResearch(order.TechId)) continue;
            var target = team.TargetTech.Value;
            if (!MeetsResearchSkills(team, target) || ResearchProgress.GetValueOrDefault(target.Id) >= target.RequiredManMonths) continue;
            double work = 0, studioWork = 0;
            foreach (var employee in team.Members.OrderBy(e => e.Id))
            {
                if (!GameDevManager.WorkingToday(employee) || employee.SickDays > 0 ||
                    _gm.IsActiveTalentSupervisor(employee)) continue;
                // A second specialty is a distinct contribution, not a second employee-hour.
                double primary = employee.GetEfficiency(target.PrimarySkill);
                double effort = target.SecondarySkill is SkillType secondary && secondary != target.PrimarySkill
                    ? Math.Max(primary * .75, employee.GetEfficiency(secondary) * .75) : primary;
                effort *= employee.GetTraitEfficiencyMod() * _gm.WorkplaceResearchRate(employee);
                if (double.IsFinite(effort) && effort > 0)
                {
                    work += effort;
                    studioWork += effort * _gm.StudioBenefit(team, employee, BonusRoom.ServerRoom, StudioPeriod.Today);
                }
            }
            var rooms = _gm.GetNode<RoomManager>("RoomManager");
            double founder = 1 + (_gm.Founder?.GetResearchSpeedBonus() ?? 0);
            work *= founder;
            work *= 1 + rooms.GetResearchSpeedBonus() + rooms.FurniturePoints(OfficeEffect.Research) * .01;
            work += studioWork * founder;
            work *= _gm.SuccessionResearchSpeed;
            if (double.IsFinite(work) && work > 0 && _researchOrders.GetValueOrDefault(order.TeamId) == order)
                _researchOrders[order.TeamId] = order with { PersonMonths = order.PersonMonths + work / Math.Max(1, monthLength) };
        }
    }

    internal void AdvanceTeamResearch(Team team)
    {
        if (_gm.HasIndustryCampaign || !_researchOrders.TryGetValue(team.DesktopId, out var order) ||
            team.TargetTech?.Id != order.TechId || !CanTargetResearch(order.TechId))
        {
            _researchOrders.Remove(team.DesktopId);
            ReleaseResearchTeam(team);
            return;
        }
        int month = _gm.GameMonth;
        if (order.CloseMonth > month) return;
        // Advance the cursor even if payroll left no cash, and before any hook can re-enter.
        _researchOrders[team.DesktopId] = order with { CloseMonth = month + 1, PersonMonths = 0 };
        var target = TechTreeData.AllTech[order.TechId];
        double remaining = Math.Max(0, target.RequiredManMonths - ResearchProgress.GetValueOrDefault(order.TechId));
        if (remaining > 0 && order.CloseMonth == month && order.PersonMonths > 0)
        {
            double work = Math.Min(remaining, order.PersonMonths);
            var res = _gm.GetNode<ResourceManager>("ResourceManager");
            long cash = Math.Min(order.Budget, res.ResearchSpendableCash(_gm.StudioDue));
            long payable = (long)Math.Min(cash, Math.Ceiling(work * TeamResearchUnitCost));
            if (payable > 0 && res.SpendResearchPortfolio(payable, target.Id))
                ResearchProgress[target.Id] = (float)Math.Min(target.RequiredManMonths,
                    ResearchProgress.GetValueOrDefault(target.Id) + Math.Min(work, payable / TeamResearchUnitCost));
        }
        if (ResearchProgress.GetValueOrDefault(target.Id) < target.RequiredManMonths ||
            !TryCompleteResearch(target.Id, null)) return;
        _researchOrders.Remove(team.DesktopId);
        if (team.Task == TeamTask.ResearchTech && team.TargetTech?.Id == target.Id) ReleaseResearchTeam(team);
    }

    internal static TeamResearchOrder[] ReadTeamResearchOrders(JsonElement root, int month)
    {
        if (!root.TryGetProperty("teamResearchV1", out var rows)) return [];
        var orders = rows.Deserialize<TeamResearchOrder[]>();
        if (orders == null || orders.Any(order => order == null || string.IsNullOrWhiteSpace(order.TeamId) ||
            string.IsNullOrWhiteSpace(order.TechId) || order.Budget <= 0 || order.CloseMonth < month ||
            (long)order.CloseMonth > (long)month + 1 || !double.IsFinite(order.PersonMonths) || order.PersonMonths < 0) ||
            orders.Select(order => order.TeamId).Distinct(StringComparer.Ordinal).Count() != orders.Length ||
            orders.Select(order => order.TechId).Distinct(StringComparer.Ordinal).Count() != orders.Length)
            throw new JsonException("Invalid team research orders");
        return orders;
    }

    internal void RestoreTeamResearchOrders(IEnumerable<TeamResearchOrder> orders, IEnumerable<Team> teams)
    {
        _researchOrders.Clear();
        var byTeam = orders.ToDictionary(order => order.TeamId, StringComparer.Ordinal);
        foreach (var team in teams.Where(team => team.Task == TeamTask.ResearchTech))
        {
            if (!_gm.HasIndustryCampaign && byTeam.TryGetValue(team.DesktopId, out var order) &&
                team.TargetTech?.Id == order.TechId && CanTargetResearch(order.TechId))
                _researchOrders.TryAdd(team.DesktopId, order);
            else ReleaseResearchTeam(team);
        }
    }

    private bool TryCompleteResearch(string techId, IndependentResearchProject project)
    {
        if (_completingResearch || !CanTargetResearch(techId)) return false;
        _completingResearch = true;
        try
        {
            ModAPI.FireHooks(ModAPI.GameHook.BeforeResearchComplete);
            if (!ModAPI.IsCancelled(ModAPI.GameHook.BeforeResearchComplete) && CanTargetResearch(techId))
                UnlockResearch(techId, project);
            if (!IsResearched(techId)) return false;
            ResearchProgress.Remove(techId);
            return true;
        }
        finally { _completingResearch = false; }
    }

    // Shared effects for a player's first discovery, irrespective of staffing model.
    private void UnlockResearch(string techId, IndependentResearchProject project)
    {
        string receipt = "player/research/" + techId;
        WorldTechnology.Record(new(techId, GameManager.PlayerTechCompany, WorldTechEvidenceKind.Actual,
            "player_research", _gm.GameMonth, receipt));
        project?.Complete(_gm.GameMonth, receipt);
        _gm.PublishTalentResearchCredits(techId);
        _gm.Endings?.NoteTeamResearch(techId);

        // 灵感产出
        var res = _gm.GetNode<ResourceManager>("ResourceManager");
        res.GainInspiration(5 + IndustryReplay.For("tech").Next(10));

        // 自动解锁高等级覆盖低等级功能
        if (AppliedResearchCatalog.Find(techId) == null && TechTreeData.AllTech.TryGetValue(techId, out var info))
        {
            if (info.Level > 1)
            {
                int separator = techId.LastIndexOf("_v", StringComparison.Ordinal);
                string baseId = separator >= 0 ? techId[..separator] : techId;
                for (int i = info.Level - 1; i >= 1; i--)
                {
                    string lowerId = $"{baseId}_v{i}";
                    if (TechTreeData.AllTech.ContainsKey(lowerId) && WorldTechnology.IsAvailable(lowerId) && !IsResearched(lowerId))
                        WorldTechnology.Record(new(lowerId, GameManager.PlayerTechCompany, WorldTechEvidenceKind.Acquisition,
                            "research_prerequisite", _gm.GameMonth, "player/research-prerequisite/" + techId));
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
        EngineTechDebt = Mathf.Min(100, EngineTechDebt + 8 + IndustryReplay.For("tech").Next(7));
    }

    /// <summary>彻底重构：引擎迭代时保留待修复债务</summary>
    public void FullEngineRefactor()
    {
        IterationDebt.Commission();
        var res = _gm.GetNode<ResourceManager>("ResourceManager");
        res.GainInspiration(10);
    }

    /// <summary>
    /// 设置引擎商业模式
    /// </summary>
    public void SetEngineModel(EngineBizModel model)
    {
        if (model != EngineBizModel.Closed && _gm.AcquisitionBusinessBlockReason(EmpireKind.Engine) != null) return;
        ModAPI.FireHooks(ModAPI.GameHook.BeforeEngineLicense);
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeEngineLicense)) return;
        EngineModel = model; // 通过属性 setter → PrimaryEngine.BizModel
        if (model == EngineBizModel.OpenSource) _gm.PublishOpenEngineTechnology(PrimaryEngine, researchEnding: false);
        _gm.GetNodeOrNull<TutorialManager>("TutorialManager")?.NotifyAction("engine_biz_set");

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
                ResearchPrerequisitesAvailable(info.Id))
                available.Add(info);
        }
        return available;
    }
}
