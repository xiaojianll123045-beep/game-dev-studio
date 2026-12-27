using Godot;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// 团队管理器
/// </summary>
public partial class TeamManager : Node
{
    public List<Team> Teams { get; private set; } = new();
    private GameManager _gm;
    private EmployeeManager _empMgr;

    // 外包合同池
    public List<OutsourceContract> AvailableContracts { get; private set; } = new();
    private int _contractRefreshTick;

    public override void _Ready()
    {
        _gm = GetNode<GameManager>("..");
        _empMgr = GetNode<EmployeeManager>("../EmployeeManager");
        RefreshContracts();
    }

    internal void RestorePlanningRosters()
    {
        // Some older slots keep a separate copy of the active project on the team until legacy links rebind.
        foreach (var team in Teams)
            if (team.CurrentProject is { IsReleased: false, StagePlan.Target: PlanTarget.Concept } project)
                ReconcilePlanningRoster(project, team.Members);

        foreach (var project in Services.GameDevManager.Projects)
        {
            if (project.IsReleased || project.StagePlan == null) continue;
            var roster = _empMgr.Employees;
            if (project.StagePlan.Target == PlanTarget.Concept)
            {
                var team = Teams.Find(t => t.CurrentProject == project);
                if (team != null) roster = team.Members;
                // Without a proven team link, we can still rule out people no longer on payroll.
            }
            ReconcilePlanningRoster(project, roster);
        }
    }

    internal void ReconcilePlanningRoster(GameProject project, List<Employee> roster)
    {
        if (project?.StagePlan is not { } plan) return;
        // Temporary absences do not revoke the player's choice. Only membership matters here.
        bool Missing(int id) => id > 0 && roster?.Exists(employee => employee.Id == id) != true;
        if (Missing(plan.CandidateId)) plan.CandidateId = 0;
        if (Missing(plan.PlannerId) && plan.WorkDone < GameDevManager.PlanningWork(project))
        {
            plan.PlannerId = 0;
            _gm.MarkHUDDirty();
        }
    }

    private Team _startingTeam;

    internal void InitStartingTeam()
    {
        if (Teams.Count != 0 || _empMgr.Employees.Find(employee => employee.IsFounder) is not { } founder) return;
        _startingTeam = CreateTeam(Loc.Tr("team.initial"), _empMgr.Employees, founder);
    }

    internal void CompleteStartingTeamRoles()
    {
        var team = _startingTeam;
        _startingTeam = null;
        if (team == null || !Teams.Contains(team) || team.Members.Find(employee => employee.IsFounder) is not { } founder)
            return;
        if (team.Captain == null && founder.CanMentor) SetCaptain(team, founder);
        if (team.Planner == null && founder.PlanningLevel > 0) SetPlanner(team, founder);
    }

    internal static string BusyTeamStatus(Team team) => team.Task switch
    {
        TeamTask.DevelopGame when team.CurrentProject is { } project => Loc.TrF("dev.team_dev", project.Name),
        TeamTask.ResearchTech => Loc.Tr("dev.team_research"),
        TeamTask.Refactor => Loc.Tr("dev.team_refactor"),
        TeamTask.DevelopEngine => Loc.Tr("dev.team_dev_engine"),
        TeamTask.Outsource => Loc.Tr("dev.team_outsource"),
        _ => Loc.Tr("dev.team_busy")
    };

    internal Team PickDefaultTeam(string workKind, AutomationState automation, System.Func<Team, bool> isEligible)
    {
        var ids = automation?.GetDefaultTeamIds(workKind);
        if (ids == null) return null;
        foreach (string id in ids)
        {
            var team = Teams.Find(candidate => candidate.DesktopId == id);
            if (team != null && isEligible(team)) return team;
        }
        return null;
    }

    internal IEnumerable<Team> OrderByDefaultTeams(string workKind, AutomationState automation, IEnumerable<Team> candidates,
        System.Func<Team, bool> isEligible = null)
    {
        var ids = automation?.GetDefaultTeamIds(workKind);
        if (ids == null || ids.Count == 0) return candidates;
        var priorities = new Dictionary<string, int>(System.StringComparer.Ordinal);
        for (int index = 0; index < ids.Count; index++) priorities.Add(ids[index], index);
        var active = Teams.ToHashSet();
        // OrderBy is stable. Ineligible and unconfigured teams keep their relative positions.
        return candidates.OrderBy(team => team?.DesktopId is { } id && priorities.TryGetValue(id, out int index) &&
            active.Contains(team) && (isEligible == null || isEligible(team)) ? index : int.MaxValue);
    }

    internal Team TeamOf(Employee employee) => Teams.Find(team => team.Members.Contains(employee));

    internal bool SetCaptain(Team team, Employee employee)
    {
        if (!Teams.Contains(team) || employee == null || !team.Members.Contains(employee) || !_empMgr.Employees.Contains(employee))
            return false;
        if (team.Captain != null) team.Captain.IsCaptain = false;
        team.Captain = employee;
        employee.IsCaptain = true;
        return true;
    }

    internal bool SetPlanner(Team team, Employee employee)
    {
        if (team == null || !Teams.Contains(team) || employee != null &&
            (employee.PlanningLevel == 0 || !team.Members.Contains(employee) || !_empMgr.Employees.Contains(employee))) return false;
        var previous = team.Planner;
        team.Planner = employee;
        if (previous != employee && team.CurrentProject is { StagePlan: { Target: PlanTarget.Concept } plan } project)
        {
            var dev = Services.GameDevManager;
            if (previous != null && plan.PlannerId == previous.Id) dev.UnassignConceptPlanner(project, plan);
            if (employee != null && plan.PlannerId == 0) dev.AssignStagePlanner(project, plan, employee);
        }
        return true;
    }

    internal bool IsOnTeamVacation(Employee employee) => TeamOf(employee)?.OnTeamVacation == true;

    internal void ScheduleAutoVacations(int fatigueThreshold = 85)
    {
        foreach (var team in Teams) team.ScheduleAutoVacation(fatigueThreshold);
    }

    internal void FinishTeamVacationDay()
    {
        foreach (var team in Teams) team.FinishVacationDay();
    }

    internal bool NameInUse(string name, Team except = null) => Teams.Any(team => team != except &&
        string.Equals(team.Name, name, System.StringComparison.OrdinalIgnoreCase));

    internal string AvailableName(string requested = null)
    {
        string name = requested?.Trim();
        if (!string.IsNullOrEmpty(name) && !NameInUse(name)) return name;
        for (int n = string.IsNullOrEmpty(name) ? 1 : 2; ; n++)
        {
            string candidate = string.IsNullOrEmpty(name) ? Loc.TrF("ui.team_fmt", n) : $"{name} ({n})";
            if (!NameInUse(candidate)) return candidate;
        }
    }

    internal bool RenameTeam(Team team, string requested)
    {
        string name = requested?.Trim();
        if (!Teams.Contains(team) || string.IsNullOrEmpty(name) || NameInUse(name, team)) return false;
        team.Name = name;
        return true;
    }

    internal const int AutoTeamSize = 4;

    internal void AutoOrganize()
    {
        var empty = new Queue<Team>(Teams.Where(team => team.Task == TeamTask.None && team.Members.Count == 0));
        foreach (var members in GetIdleEmployees().Chunk(AutoTeamSize))
        {
            var captain = members.FirstOrDefault(member => member.CanMentor);
            if (empty.TryDequeue(out var team))
            {
                foreach (var member in members) AddToTeam(team, member);
                team.Captain = captain;
                if (captain != null) captain.IsCaptain = true;
                team.UpdateChemistry();
            }
            else CreateTeam(null, members.ToList(), captain);
        }
    }

    /// <summary>
    /// 创建团队
    /// </summary>
    public Team CreateTeam(string name, List<Employee> members, Employee captain = null)
    {
        // The caller may pass an existing team roster. Detaching members mutates that roster.
        members = members.Where(_empMgr.Employees.Contains).Distinct().ToList();
        name = AvailableName(name);
        // 从原团队中移除成员
        foreach (var e in members)
        {
            RemoveFromAllTeams(e);
            e.TeamName = name;
        }
        var team = new Team { Name = name, Members = members,
            Planner = members.Where(e => e.PlanningLevel > 0).MaxBy(e => e.PlanningLevel) };
        if (captain != null && members.Contains(captain) && captain.CanMentor)
        {
            team.Captain = captain;
            captain.IsCaptain = true;
        }
        team.UpdateChemistry();
        Teams.Add(team);
        _gm.RefreshWorkplaceRoster();
        return team;
    }

    /// <summary>
    /// 解散团队
    /// </summary>
    public void DisbandTeam(Team team)
    {
        if (team == null || !Teams.Contains(team)) return;
        SettleContractOnTeamDisband(team);
        if (team.Captain != null)
            team.Captain.IsCaptain = false;
        foreach (var e in team.Members)
        {
            team.CurrentProject?.ModuleLeads.RemoveEmployee(e.Id);
            e.TeamName = null;
        }
        if (team.CurrentProject?.StagePlan?.Target == PlanTarget.Concept)
            ReconcilePlanningRoster(team.CurrentProject, null);
        team.CurrentProject = null;
        if (team.CurrentContract is { DeliveryTask: { } delivery })
        {
            if (team.CurrentContract.Value.DepositPaid is float paid && paid > 0)
                _gm.CancelPrepaidContract(team.CurrentContract.Value.Name, paid, F06Development.Rules.ContractCancellationTrustLoss);
            _gm.F17RefundDelivery(delivery);
            _gm.OutsourceTaskPool.Remove(delivery);
            delivery.AssignedTeam = null;
        }
        team.CurrentContract = null;
        team.OutsourceMonthsRemaining = 0;
        team.Task = TeamTask.None;
        team.Captain = null;
        team.Planner = null;
        team.Members.Clear();
        team.Chemistry.Clear(); // 拆散归零
        Teams.Remove(team);
        _gm.RefreshWorkplaceRoster();
    }

    /// <summary>
    /// 拖拽员工入队
    /// </summary>
    public bool AddToTeam(Team team, Employee emp)
    {
        if (!Teams.Contains(team) || !_empMgr.Employees.Contains(emp) || team.Members.Contains(emp)) return false;
        // 从原队移除
        RemoveFromAllTeams(emp);
        team.Members.Add(emp);
        if (team.Planner == null && emp.PlanningLevel > 0) team.Planner = emp;
        emp.TeamName = team.Name;
        _gm.RefreshWorkplaceRoster();
        RecordAutomationManualAssignment(team, emp);
        return true;
    }

    /// <summary>
    /// 从团队移除员工
    /// </summary>
    public void RemoveFromTeam(Team team, Employee emp)
    {
        if (team.Members.RemoveAll(member => member == emp) == 0) return;
        team.CurrentProject?.ModuleLeads.RemoveEmployee(emp.Id);
        emp.TeamName = null;
        emp.IsCaptain = false;
        if (team.Planner == emp) team.Planner = null;
        if (team.CurrentProject?.StagePlan?.Target == PlanTarget.Concept)
            ReconcilePlanningRoster(team.CurrentProject, team.Members);
        if (team.Captain == emp)
        {
            team.Captain = null;
            if (team.Members.Find(m => m.CanMentor) is { } successor)
                SetCaptain(team, successor);
        }
        if (team.Members.Count == 0)
            DisbandTeam(team);
        else
            team.PreserveRemainingChemistry();
        _gm.RefreshWorkplaceRoster();
    }

    /// <summary>
    /// 设置团队任务
    /// </summary>
    public void SetTeamTask(Team team, TeamTask task)
    {
        team.Task = task;
    }

    /// <summary>
    /// 获取空闲员工
    /// </summary>
    public List<Employee> GetIdleEmployees()
    {
        var busy = new HashSet<Employee>();
        foreach (var t in Teams)
        {
            foreach (var m in t.Members)
                busy.Add(m);
        }
        return _empMgr.Employees.Where(e => !busy.Contains(e)).ToList();
    }

    /// <summary>
    /// 获取在执行任务的团队
    /// </summary>
    public List<Team> GetActiveTeams()
    {
        return Teams.Where(t => t.Task != TeamTask.None).ToList();
    }

    /// <summary>
    /// 刷新外包合同
    /// </summary>
    public void RefreshContracts()
    {
        AvailableContracts.Clear();
        using var rng = IndustryReplay.GodotStream("contracts");
        int count = rng.RandiRange(2, 5);

        for (int i = 0; i < count; i++)
        {
            var contract = new OutsourceContract
            {
                Name = GenerateContractName(),
                Difficulty = (OutsourceDifficulty)rng.RandiRange(0, 3),
                RequiredMonths = rng.RandiRange(2, 8),
                PrimarySkill = (SkillType)rng.RandiRange(0, 4),
                MinSkillLevel = 2 * rng.RandiRange(1, 3),
            };

            // 难度影响回报
            float basePay = contract.Difficulty switch
            {
                OutsourceDifficulty.Easy => 30000,
                OutsourceDifficulty.Medium => 80000,
                OutsourceDifficulty.Hard => 200000,
                OutsourceDifficulty.Epic => 500000,
                _ => 50000
            };
            contract.Payment = basePay * (1 + contract.RequiredMonths * 0.2f);
            contract.PenaltyRate = 0.1f;
            contract.ExpReward = 20 + (int)contract.Difficulty * 15;

            AvailableContracts.Add(contract);
        }
    }

    private string GenerateContractName()
    {
        bool vr = _gm.WorldTechnology.IsAvailable("3d_v3");
        bool metaverse = vr && _gm.EraOnline && _gm.WorldTechnology.IsAvailable("virt");
        if (_gm.HasIndustryCampaign && !_gm.EraPlatform(Platform.Mobile))
        {
            var skills = new[] { SkillType.Program, SkillType.Art, SkillType.Audio, SkillType.AI };
            using var rng = IndustryReplay.GodotStream("contract-names");
            if (!vr)
                return Loc.Tr($"workui.contract.{skills[rng.RandiRange(0, skills.Length - 1)]}.{rng.RandiRange(0, 2)}");
            int genericCount = skills.Length * 3;
            int choice = rng.RandiRange(0, genericCount + (metaverse ? 1 : 0));
            return Loc.Tr(choice < genericCount ? $"workui.contract.{skills[choice / 3]}.{choice % 3}" :
                choice == genericCount ? "outsource.vr_demo" : "outsource.metaverse");
        }
        List<string> names = ["outsource.mobile_ui", "outsource.web_port", "outsource.indie_audio", "outsource.aaa_model",
            "outsource.server_arch", "outsource.ai_path", "outsource.particle_fx", "outsource.ost_license", "outsource.localization", "outsource.anticheat"];
        if (vr) names.Add("outsource.vr_demo");
        if (metaverse) names.Add("outsource.metaverse");
        return Loc.Tr(names[IndustryReplay.For("contract-names").Next(names.Count)]);
    }

    /// <summary>
    /// 接包
    /// </summary>
    public bool AcceptContract(Team team, OutsourceContract contract)
    {
        if (!float.IsFinite(contract.Payment) || contract.Payment <= 0 || contract.RequiredMonths <= 0 ||
            !CanTakeContract(team, contract.PrimarySkill, contract.MinSkillLevel) || !AvailableContracts.Remove(contract)) return false;
        StartPrepaidContract(team, contract);
        return true;
    }

    internal bool CanTakeContract(Team team, SkillType skill, int level) => team != null && Teams.Contains(team) &&
        team.Task == TeamTask.None && team.CurrentContract == null && team.CurrentProject == null &&
        team.Members.Count > 0 && team.GetTotalSkillLevel(skill) >= level;

    // Keep tutorials, automatic reassignment and ordinary contracts idle-only.
    internal bool CanShareContract(Team team, OutsourceTask task) => _gm.ProducerAvailable &&
        team is { Task: TeamTask.DevelopGame, CurrentContract: null, OnTeamVacation: false,
            CurrentProject: { IsReleased: false, Phase: DevPhase.Developing, StagePlan: null } } &&
        Teams.Contains(team) && !_gm.IndustryTeamOnAuditContract(team) && !_gm.IndustryProjectWorkBlocked &&
        team.Members.Count > 0 && team.GetTotalSkillLevel(task.RequiredSkill) >= task.RequiredLevel;

    internal float StartPrepaidContract(Team team, OutsourceContract contract)
    {
        float deposit = OutsourceContract.DepositFor(contract.Payment);
        contract.DepositPaid = deposit;
        team.Task = TeamTask.Outsource;
        team.CurrentContract = contract;
        team.OutsourceMonthsRemaining = contract.RequiredMonths;
        _gm.ResMgr.EarnMoney(deposit, "outsource", contract.Name, "cashbook.tx.contract_deposit");
        return deposit;
    }

    public void RemoveFromAllTeams(Employee emp)
    {
        foreach (var team in Teams.Where(t => t.Members.Contains(emp)).ToArray())
            RemoveFromTeam(team, emp);
    }
}
