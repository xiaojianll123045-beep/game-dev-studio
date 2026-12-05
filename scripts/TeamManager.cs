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

    internal void InitStartingTeam()
    {
        var all = new List<Employee>(_empMgr.Employees);
        var captain = all.FirstOrDefault(e => e.Id == 1) ?? all.FirstOrDefault(e => e.CanMentor);
        CreateTeam(Loc.Tr("team.initial"), all, captain);
    }

    internal Team TeamOf(Employee employee) => Teams.Find(team => team.Members.Contains(employee));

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

    internal void ScheduleAutoVacations()
    {
        foreach (var team in Teams) team.ScheduleAutoVacation();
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
        return team;
    }

    /// <summary>
    /// 解散团队
    /// </summary>
    public void DisbandTeam(Team team)
    {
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
        team.Task = TeamTask.None;
        team.Captain = null;
        team.Planner = null;
        team.Members.Clear();
        team.Chemistry.Clear(); // 拆散归零
        Teams.Remove(team);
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
        team.Chemistry.Clear(); // 新成员加入，默契清零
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
            team.Captain = team.Members.FirstOrDefault(m => m.CanMentor);
            if (team.Captain != null) team.Captain.IsCaptain = true;
        }
        if (team.Members.Count == 0)
            DisbandTeam(team);
        else
            team.Chemistry.Clear();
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
        var rng = new RandomNumberGenerator();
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
        string[] names = {
            Loc.Tr("outsource.mobile_ui"), Loc.Tr("outsource.web_port"), Loc.Tr("outsource.indie_audio"), Loc.Tr("outsource.aaa_model"),
            Loc.Tr("outsource.server_arch"), Loc.Tr("outsource.ai_path"), Loc.Tr("outsource.particle_fx"), Loc.Tr("outsource.ost_license"),
            Loc.Tr("outsource.localization"), Loc.Tr("outsource.anticheat"), Loc.Tr("outsource.vr_demo"), Loc.Tr("outsource.metaverse")
        };
        return names[new RandomNumberGenerator().RandiRange(0, names.Length - 1)];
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
