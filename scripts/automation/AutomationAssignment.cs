using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    // Call when a staffed project starts. Product-specific planners can supply explicit headcounts.
    internal void SetAutomationCrewDemand(GameProject project, Team team, IReadOnlyDictionary<SkillType, int> roles = null,
        bool? requiresPlanner = null, int maintenanceStaff = 0)
    {
        if (project == null || team == null) return;
        if (Automation.Demands.ContainsKey(project.DesktopId) && roles == null && requiresPlanner == null && maintenanceStaff == 0) return;
        var required = roles == null ? team.Members.Where(e => e.GetSkillLevel(e.Profession) > 0)
            .GroupBy(e => e.Profession).ToDictionary(g => g.Key, g => g.Count()) :
            roles.Where(r => Enum.IsDefined(r.Key) && r.Value > 0).ToDictionary(r => r.Key, r => r.Value);
        Automation.Demands[project.DesktopId] = new(required, requiresPlanner ?? (project.StagePlan?.Target == PlanTarget.Concept && team.Planner != null),
            Math.Max(0, maintenanceStaff));
    }

    internal void PinAutomationProjectAssignment(Team team, Employee employee)
    {
        if (employee == null || !team.Members.Contains(employee)) return;
        Automation.Crew.Remove(employee.Id);
        Automation.ProductPins.Remove(employee.Id);
        Automation.ProductCrew.Remove(employee.Id);
        if (team.CurrentProject is { IsReleased: false } project) Automation.Pins[employee.Id] = project.DesktopId;
        else Automation.Pins.Remove(employee.Id);
    }

    internal void PinAutomationWorkplace(Employee employee, WorkplaceSeat seat) => Automation.FixedSeats[employee.Id] = seat;

    private bool HasAutomationPin(int id) => Automation.Pins.ContainsKey(id) || Automation.FixedSeats.ContainsKey(id) || Automation.ProductPins.ContainsKey(id);

    private bool AvailableForAutomation(Employee employee) => AtWork(employee) && !IsConstructionPaidRest(employee.Id);

    private static bool AutomationMatches(Employee employee, SkillType role) => employee.GetSkillLevel(role) > 0;

    private static Employee BestAutomationMatch(IEnumerable<Employee> candidates, SkillType role) => candidates
        .Where(e => AutomationMatches(e, role)).OrderByDescending(e => e.GetSkillLevel(role))
        .ThenByDescending(e => e.ProjectsCompleted).ThenBy(e => e.Fatigue).ThenBy(e => e.Id).FirstOrDefault();

    private IEnumerable<(Team Team, GameProject Project)> AutomationProjects() => GameDispatchOrder.Sort(_teamMgr.Teams
        .Where(t => t.Task == TeamTask.DevelopGame && t.CurrentProject is { IsReleased: false })
        .Select(t => (Team: t, Project: t.CurrentProject)), GameMonth,
        p => GameDispatchOrder.Due(ReadGameDispatchPlan(p.Project).TargetMonth, GamePreorderDue(p.Project)),
        p => ReadGameDispatchPlan(p.Project).Priority, p => p.Project.DevelopmentCost, p => p.Project.DesktopId);

    private IEnumerable<SkillType> AutomationMissingRoles(Team team, AutomationCrewDemand demand)
    {
        var (slots, matches) = B11GameCrewMatch(team, demand, []);
        var staffed = matches.Values.ToHashSet();
        return slots.Where((_, slot) => !staffed.Contains(slot));
    }

    private (List<SkillType> Slots, Dictionary<int, int> Matches) B11GameCrewMatch(Team team, AutomationCrewDemand demand, IReadOnlyList<Employee> idle)
    {
        var staffing = team.Members.Where(AvailableForAutomation).ToArray();
        var slots = demand.Roles.OrderBy(r => r.Key).SelectMany(p => Enumerable.Repeat(p.Key, p.Value)).ToList();
        bool needsPlanner = demand.RequiresPlanner && team.CurrentProject?.StagePlan?.Target == PlanTarget.Concept;
        if (needsPlanner && !slots.Contains(SkillType.Planning)) slots.Insert(0, SkillType.Planning);
        Employee[] Ranked(IEnumerable<Employee> staff) => staff.OrderByDescending(e => e.ProjectsCompleted)
            .ThenBy(e => e.Fatigue).ThenBy(e => e.Id).ToArray();
        return (slots, B11Staffing.B11GameStaffMatch(slots, Ranked(staffing), Ranked(idle)));
    }

    internal void RecoverAutomationMonth()
    {
        var a = Automation;
        a.BeginMonth(GameMonth);
        RecoverGameDispatchPlans();
        var staff = _empMgr.Employees.ToDictionary(e => e.Id);
        var active = AutomationProjects().ToDictionary(pair => pair.Project.DesktopId, pair => pair.Team, StringComparer.Ordinal);
        foreach (var (id, project) in a.Pins.ToArray())
            if (!staff.TryGetValue(id, out var employee) || !active.TryGetValue(project, out var team) || !team.Members.Contains(employee))
                a.Pins.Remove(id);
        foreach (int id in a.FixedSeats.Keys.Where(id => !staff.ContainsKey(id) || _workplace?.People.GetValueOrDefault(id)?.Preferred != a.FixedSeats[id]).ToArray())
            a.FixedSeats.Remove(id);
        foreach (int id in a.Crew.Keys.Where(id => !staff.ContainsKey(id)).ToArray()) a.Crew.Remove(id);
        foreach (var (team, project) in AutomationProjects()) SetAutomationCrewDemand(project, team);
        RecoverProductAssignments(staff);
        if (!a.AssignEnabled) return;

        foreach (var group in a.Crew.Where(p => !active.ContainsKey(p.Value)).GroupBy(p => p.Value).ToArray())
        {
            var project = _devMgr.Projects.FirstOrDefault(p => p.DesktopId == group.Key) ??
                _devMgr.CompletedProjects.FirstOrDefault(p => p.DesktopId == group.Key);
            int keep = a.Demands.GetValueOrDefault(group.Key)?.MaintenanceStaff ?? 0;
            int returned = 0;
            foreach (var entry in group.OrderByDescending(p => staff[p.Key].ProjectsCompleted).ThenBy(p => p.Key))
            {
                var employee = staff[entry.Key];
                var team = _teamMgr.TeamOf(employee);
                if (team is { Task: TeamTask.None, CurrentProject: null, CurrentContract: null } && !HasAutomationPin(entry.Key))
                {
                    if (keep > 0) { keep--; continue; }
                    _teamMgr.RemoveFromTeam(team, employee);
                    returned++;
                }
                a.Crew.Remove(entry.Key);
            }
            if (returned > 0) AutomationAction("recover", project?.Name ?? "", returned);
        }
        foreach (string id in a.Demands.Keys.Where(id => !active.ContainsKey(id) && !a.Crew.ContainsValue(id)).ToArray())
            a.Demands.Remove(id);
    }

    internal void RunAutomationAssignment()
    {
        var automation = Automation;
        if (automation.AssignMonth >= GameMonth) return;
        automation.AssignMonth = GameMonth;
        if (!automation.AssignEnabled) return;
        var summary = automation.BeginMonth(GameMonth);
        var idle = _teamMgr.GetIdleEmployees().Where(e => AvailableForAutomation(e) && !HasAutomationPin(e.Id)).ToList();
        foreach (var (team, project) in AutomationProjects())
        {
            if (team.OnTeamVacation || team.CurrentContract != null) continue;
            var demand = automation.Demands.GetValueOrDefault(project.DesktopId);
            if (demand == null) continue;
            int assigned = 0;
            var (_, matches) = B11GameCrewMatch(team, demand, idle);
            foreach (var candidate in idle.Where(e => matches.ContainsKey(e.Id)).OrderBy(e => matches[e.Id]).ToArray())
            {
                if (!_teamMgr.AddToTeamForAutomation(team, candidate)) continue;
                automation.Crew[candidate.Id] = project.DesktopId;
                idle.Remove(candidate);
                assigned++;
            }
            if (demand.RequiresPlanner && project.StagePlan?.Target == PlanTarget.Concept &&
                (team.Planner == null || !AvailableForAutomation(team.Planner)))
            {
                var planner = BestAutomationMatch(team.Members.Where(AvailableForAutomation), SkillType.Planning);
                if (planner != null && (team.Planner == null || !automation.Pins.ContainsKey(team.Planner.Id))) _teamMgr.SetPlanner(team, planner);
            }
            project.ModuleLeads.Owners = project.ModuleLeads.Recommend(team.Members.Where(AvailableForAutomation).ToArray(), ProjectLeads.GameMask(project), false);
            if (assigned == 0) continue;
            summary.Assignments += assigned;
            AutomationAction("assign", project.Name, assigned);
        }
        RunProductAssignments();
        summary.Idle = idle.Count(e => !Automation.ProductCrew.ContainsKey(e.Id));
    }
}

public partial class TeamManager
{
    private bool _addingAutomationMember;
    internal bool AddToTeamForAutomation(Team team, Employee employee)
    {
        _addingAutomationMember = true;
        try { return AddToTeam(team, employee); }
        finally { _addingAutomationMember = false; }
    }

    // Call after successful manual AddToTeam, before returning. Other project assignment paths use the same hook.
    internal void RecordAutomationManualAssignment(Team team, Employee employee)
    {
        if (!_addingAutomationMember) _gm.PinAutomationProjectAssignment(team, employee);
    }
}
