using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private bool _workplaceTeamPane;
    private string _workplaceTeamSelection;
    private int? _workplaceTeamFloor;
    private enum TeamWorkAction { Assign, Home, Restore }
    private sealed record TeamWorkChange(Employee Employee, int Campus, WorkplaceSeat? Seat, bool ReturnHomeLaptop = false, bool UndoMove = false, bool CarryComputer = false);
    private sealed record TeamWorkPlan(List<TeamWorkChange> Changes, Dictionary<string, int> Blocked);

    private int WorkplaceDisplayFloor(WorkplaceSeat seat)
    {
        if (seat.Floor > 0) return seat.Floor;
        var site = Estate.Sites().FirstOrDefault(title => title.Id == -seat.Floor);
        return site?.Layout.Spaces.FirstOrDefault(room => room.Id == seat.Room)?.Level ?? seat.Floor;
    }

    private bool CanTakeTeamLaptop(int employee, WorkplaceAssignment assignment)
    {
        if (assignment.Approved) return true;
        string socket = WorkplaceSocket(assignment.Occupied);
        return socket != null && Computers.Seats.GetValueOrDefault(socket) is { SwitchMonth: null, Active: { Owner: null } } &&
            !Computers.Seats.ContainsKey(MobileSocket(employee));
    }

    private TeamWorkPlan PlanTeamWork(Team team, TeamWorkAction action, int campus, int? floor, bool carryComputer = false)
    {
        var plan = new TeamWorkPlan([], new(StringComparer.Ordinal));
        void Block(string reason) => plan.Blocked[reason] = plan.Blocked.GetValueOrDefault(reason) + 1;
        var candidates = action == TeamWorkAction.Assign
            ? _workSeats.Where(pair => !IsStudioSeat(pair.Key) && pair.Value.Campus == campus && (!floor.HasValue || WorkplaceDisplayFloor(pair.Key) == floor))
                .Select(pair => pair.Key).ToHashSet()
            : new HashSet<WorkplaceSeat>();
        var occupied = new Dictionary<WorkplaceSeat, int>(_workOccupants);
        var vacancies = _workSites.Keys.ToDictionary(site => site, WorkplaceVacancies);
        foreach (var employee in team.Members.DistinctBy(e => e.Id).OrderByDescending(e => action != TeamWorkAction.Home && carryComputer &&
                     _workplace.People.TryGetValue(e.Id, out var work) && HasWorkplaceMovingComputer(work)).ThenBy(e => e.Id))
        {
            if (!_workplace.People.TryGetValue(employee.Id, out var assignment))
            {
                Block(Loc.Tr("workplace.status.unassigned"));
                continue;
            }
            var previous = assignment.Occupied;
            if (action == TeamWorkAction.Home)
            {
                if (assignment.Home) continue;
                string reason = HomeBlock(assignment, ActiveWorkComputer(employee.Id, assignment));
                if (reason == null && !CanTakeTeamLaptop(employee.Id, assignment)) reason = Loc.Tr("workplace.block.laptop_required");
                if (reason != null) Block(reason);
                else plan.Changes.Add(new(employee, assignment.Campus, null));
                continue;
            }
            if (previous is {} reserved && IsStudioSeat(reserved)) { Block(Loc.Tr("workplace.block.no_team_seat")); continue; }
            bool undo = action == TeamWorkAction.Restore && !assignment.Home && _workplace.PreviousCampuses.ContainsKey(employee.Id);
            int targetCampus = action == TeamWorkAction.Assign ? campus : undo ? _workplace.PreviousCampuses[employee.Id] : assignment.Campus;
            bool carry = carryComputer && targetCampus != assignment.Campus && HasWorkplaceMovingComputer(assignment);
            bool CanCarryTo(WorkplaceSeat seat) => !carry || CanMoveWorkplaceComputer(WorkplaceSocket(previous), WorkplaceSocket(seat));
            WorkplaceSeat? target;
            if (action == TeamWorkAction.Assign)
            {
                if (assignment.Campus == campus && (assignment.Home || previous is {} current && candidates.Contains(current))) continue;
                target = assignment.Home ? null : candidates.Where(seat => !occupied.ContainsKey(seat) && CanCarryTo(seat))
                    .OrderBy(seat => seat.Floor).ThenBy(seat => seat.Room).ThenBy(seat => seat.Number)
                    .Select(seat => (WorkplaceSeat?)seat).FirstOrDefault();
            }
            else
            {
                if (!assignment.Home && !undo) continue;
                target = undo ? _workplace.PreviousSeats.GetValueOrDefault(employee.Id) : assignment.Preferred;
            }
            if (action != TeamWorkAction.Assign || !assignment.Home)
            {
                if (target is not {} seat || IsStudioSeat(seat) || !_workSeats.TryGetValue(seat, out var location) || location.Campus != targetCampus || !CanCarryTo(seat) ||
                    occupied.TryGetValue(seat, out int occupant) && occupant != employee.Id ||
                    (previous == null || assignment.Campus != targetCampus) && vacancies.GetValueOrDefault(targetCampus) == 0)
                {
                    Block(Loc.Tr("workplace.block.no_team_seat"));
                    continue;
                }
                if (previous is {} old)
                {
                    occupied.Remove(old);
                    vacancies[assignment.Campus]++;
                }
                occupied[seat] = employee.Id;
                vacancies[targetCampus]--;
            }
            plan.Changes.Add(new(employee, targetCampus, target, UndoMove: undo, CarryComputer: carry,
                ReturnHomeLaptop: action == TeamWorkAction.Restore && assignment.Home));
        }
        return plan;
    }

    private bool ApplyTeamWork(Team team, TeamWorkAction action, int campus, int? floor, bool carryComputer = false)
    {
        var plan = PlanTeamWork(team, action, campus, floor, carryComputer);
        if (action == TeamWorkAction.Home)
        {
            bool changed = false;
            foreach (var move in plan.Changes) changed |= WorkplaceToggleHome(move.Employee, true);
            return changed;
        }
        foreach (var move in plan.Changes)
        {
            int id = move.Employee.Id;
            var assignment = _workplace.People[id];
            if (action == TeamWorkAction.Assign)
            {
                _workplace.PreviousSeats[id] = assignment.Preferred;
                _workplace.PreviousCampuses[id] = assignment.Campus;
            }
            if (move.UndoMove)
            {
                _workplace.PreviousSeats.Remove(id);
                _workplace.PreviousCampuses.Remove(id);
            }
            if (move.CarryComputer) TransferWorkplaceComputer(WorkplaceSocket(assignment.Occupied), WorkplaceSocket(move.Seat));
            assignment.Campus = move.Campus;
            assignment.Preferred = move.Seat;
            assignment.Occupied = assignment.Home && !move.ReturnHomeLaptop ? null : move.Seat;
            if (move.ReturnHomeLaptop)
            {
                bool returned = true;
                if (!assignment.Approved) MoveWorkLaptop(id, move.Seat, false, ref returned);
                assignment.Home = false;
                assignment.Company = null;
            }
            assignment.LegacyUnseated = false;
            assignment.EffectiveMonth = GameMonth;
        }
        bool teamTargetChanged = action == TeamWorkAction.Assign && _workplace.Teams.GetValueOrDefault(team.DesktopId) != campus;
        if (teamTargetChanged) _workplace.Teams[team.DesktopId] = campus;
        if (plan.Changes.Count > 0 || teamTargetChanged) WorkplaceInventoryChanged();
        return plan.Changes.Count > 0 || teamTargetChanged;
    }

    private void DrawTeamWorkplaceDesk(Container body, int[] sites)
    {
        var teams = _teamMgr.Teams.ToArray();
        if (teams.Length == 0) return;
        int teamIndex = Array.FindIndex(teams, team => team.DesktopId == _workplaceTeamSelection);
        var chosen = teams[Math.Max(0, teamIndex)];
        _workplaceTeamSelection = chosen.DesktopId;
        CampusChoice(body, teams.Select(team => team.Name).ToArray(), Math.Max(0, teamIndex), index => {
            _workplaceTeamSelection = teams[index].DesktopId;
            DrawCampusTools();
        }, "CampusWorkTeam");
        CampusChoice(body, sites.Select(c => Loc.TrF(c < 0 ? "workplace.campus.surveyed" : "workplace.campus.building",
            WorkRegion(c), Math.Abs(c), WorkplaceVacancies(c))).ToArray(), Array.IndexOf(sites, _workSite), index => {
            _workSite = sites[index];
            _workplaceTeamFloor = null;
            DrawCampusTools();
        }, "CampusTeamWorkSite");
        var floors = _workSeats.Where(p => !IsStudioSeat(p.Key) && p.Value.Campus == _workSite).Select(p => WorkplaceDisplayFloor(p.Key)).Distinct().Order().ToArray();
        if (_workplaceTeamFloor is int selected && !floors.Contains(selected)) _workplaceTeamFloor = null;
        string[] labels = [Loc.Tr("workplace.team.any_floor"), ..floors.Select(floor => Loc.TrF("workplace.team.floor", floor))];
        CampusChoice(body, labels, _workplaceTeamFloor is int floor ? Array.IndexOf(floors, floor) + 1 : 0, index => {
            _workplaceTeamFloor = index == 0 ? null : floors[index - 1];
            DrawCampusTools();
        }, "CampusTeamWorkFloor");
        AddWorkplaceMoveOption(body).Toggled += _ => DrawCampusTools();
        foreach (var (action, label) in new[] { (TeamWorkAction.Assign, "assign"), (TeamWorkAction.Home, "home"), (TeamWorkAction.Restore, "restore") })
        {
            int site = _workSite;
            int? targetFloor = _workplaceTeamFloor;
            var preview = PlanTeamWork(chosen, action, site, targetFloor, _workCarryComputer);
            body.AddChild(WorkspaceUi.Text(Loc.TrF("workplace.team.preview", preview.Changes.Count, preview.Blocked.Values.Sum())));
            foreach (var (reason, count) in preview.Blocked) body.AddChild(WorkspaceUi.Text($"{count} · {reason}"));
            bool canSetAutoTarget = action == TeamWorkAction.Assign && _workplace.Teams.GetValueOrDefault(chosen.DesktopId) != site;
            CampusAction(body, Loc.Tr(label == "restore" ? "workplace.action.restore_seat" : "workplace.team." + label), () => {
                Feedback(ApplyTeamWork(chosen, action, site, targetFloor, _workCarryComputer));
                DrawCampusTools();
            }, preview.Changes.Count > 0 || canSetAutoTarget);
        }
    }
}
