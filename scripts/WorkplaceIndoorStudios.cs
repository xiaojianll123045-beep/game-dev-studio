using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    // Module identity, not cluster or geometry, owns the persistent device socket.
    private readonly Dictionary<WorkplaceSeat, IndoorStudioModule> _studioSeatModules = new();
    private static string StudioSocketKey(IndoorStudioModule module, int number) =>
        FormattableString.Invariant($"indoor-studio/{module.ModuleId}/{number}");

    internal bool IsStudioSeat(WorkplaceSeat seat) => _studioSeatModules.ContainsKey(seat);

    private void RegisterIndoorSeats(Dictionary<WorkplaceSeat, WorkplaceLocation> seats,
        CampusFloor[] floors, int garageCampus)
    {
        _studioSeatModules.Clear();
        foreach (var module in StudioModules.Where(m => !m.PendingPlacement))
        {
            var floor = Array.Find(floors, f => f.Id == module.FloorId);
            if (floor == null && module.FloorId != 1) continue;
            int campus = floor == null ? garageCampus : WorkplaceCampus(floor);
            for (int i = 1; i <= IndoorStudioModule.Capacity; i++)
            {
                var seat = module.Seat(i);
                if (seats.TryAdd(seat, new(campus, floor?.Region ?? "NA", "IndoorStudio", 30, -1,
                    StudioSocketKey(module, i)))) _studioSeatModules.Add(seat, module);
            }
        }
    }

    private void AssignIndoorSeats(Team[] teams, HashSet<int> returning)
    {
        if (_studioSeatModules.Count == 0 && returning.Count == 0) return;
        var people = _workplace.People;
        var original = new Dictionary<int, WorkplaceSeat>();
        foreach (var (id, a) in people)
        {
            if (a.Occupied is not {} seat || (!IsStudioSeat(seat) && !returning.Contains(id))) continue;
            original[id] = seat;
            returning.Add(id);
            a.Occupied = null;
            if (a.Preferred is {} prior && _workSeats.TryGetValue(prior, out var loc) && !IsStudioSeat(prior))
                a.Campus = loc.Campus;
        }
        if (_studioSeatModules.Count == 0) return;
        var byModule = _studioSeatModules.ToLookup(p => p.Value.ModuleId, p => p.Key);
        var assigned = new HashSet<int>();
        foreach (var cluster in StudioClusters)
        {
            var pool = cluster.ModuleIds.SelectMany(id => byModule[id]).Distinct()
                .OrderBy(s => s.Room).ThenBy(s => s.Number).ToArray();
            var equipped = pool.Where(DeskHasComputer).ToHashSet();
            var plain = pool.Where(s => !equipped.Contains(s)).ToHashSet();
            foreach (var link in cluster.OrderedTeams)
            {
                var team = Array.Find(teams, t => t.DesktopId == link.TeamDesktopId);
                if (team == null) continue;
                foreach (var employee in team.Members.OrderByDescending(e => original.TryGetValue(e.Id, out var old) && pool.Contains(old))
                    .ThenByDescending(e => e == team.Captain).ThenBy(e => e.Id))
                {
                    if (equipped.Count + plain.Count == 0) break;
                    int id = employee.Id;
                    if (!people.TryGetValue(id, out var a) || a.Team != team.DesktopId || a.Home ||
                        IsConstructionPaidRest(id) || !assigned.Add(id)) continue;
                    var tier = equipped.Count > 0 ? equipped : plain;
                    var target = original.TryGetValue(id, out var prior) && tier.Contains(prior) ? prior : pool.First(tier.Contains);
                    tier.Remove(target);
                    // Preferred stays the employee's normal desk, including across save/load.
                    if (a.Occupied is {} normal) a.Preferred = normal;
                    a.Occupied = target;
                    a.Campus = _workSeats[target].Campus;
                    a.LegacyUnseated = false;
                    returning.Remove(id);
                }
            }
        }
    }

    internal StudioSeatSnapshot[] StudioSeats(int floorId)
    {
        var result = new List<StudioSeatSnapshot>();
        foreach (var (seat, module) in _studioSeatModules)
        {
            if (seat.Floor != floorId) continue;
            var employee = _workOccupants.TryGetValue(seat, out int id) ? _empMgr.Employees.Find(e => e.Id == id) : null;
            var pose = IndoorStudioSpec.SeatPose(module, seat.Number);
            result.Add(new(module.ModuleId, seat.Number, seat, employee?.Id, DeskHasComputer(seat),
                employee != null && WorkplaceAttendance(employee) == seat) { LocalPos = pose.Position, Yaw = pose.Yaw });
        }
        return result.ToArray();
    }

    internal bool StudioParticipant(Employee employee, BonusRoom type)
    {
        if (employee == null || _loadingWorkplace || _workplace?.People.GetValueOrDefault(employee.Id) is not
            { Home: false, Occupied: {} seat, Team: {} teamId } || !_studioSeatModules.TryGetValue(seat, out var module) ||
            module.Type != type || !_workOccupants.TryGetValue(seat, out var id) || id != employee.Id ||
            _teamMgr.TeamOf(employee)?.DesktopId != teamId) return false;
        return StudioClusters.Any(c => c.Type == type && c.ModuleIds.Contains(module.ModuleId) &&
            c.OrderedTeams.Any(t => t.TeamDesktopId == teamId));
    }

    // Simulate before mutating either room: a newly seated colleague releases their regular desk.
    internal int StudioRelocationShortage(IEnumerable<IndoorStudioCluster> proposed)
    {
        if (_workplace == null || _studioSeatModules.Count == 0) return 0;
        var selected = new HashSet<int>();
        foreach (var group in proposed)
        {
            int free = group.Capacity;
            foreach (var binding in group.OrderedTeams)
            {
                var team = _teamMgr.Teams.Find(t => t.DesktopId == binding.TeamDesktopId);
                if (team == null || free == 0) continue;
                bool Retained(Employee e) => _workplace.People.GetValueOrDefault(e.Id)?.Occupied is {} prior &&
                    _studioSeatModules.TryGetValue(prior, out var module) && group.ModuleIds.Contains(module.ModuleId);
                foreach (var employee in team.Members.OrderByDescending(Retained).ThenByDescending(e => e == team.Captain).ThenBy(e => e.Id))
                {
                    if (!_workplace.People.TryGetValue(employee.Id, out var assignment) || assignment.Home ||
                        assignment.Team != binding.TeamDesktopId || IsConstructionPaidRest(employee.Id) || !selected.Add(employee.Id)) continue;
                    if (--free == 0) break;
                }
            }
        }
        int needed = _workOccupants.Count(p => IsStudioSeat(p.Key) && !selected.Contains(p.Value));
        int released = _workOccupants.Count(p => !IsStudioSeat(p.Key) && selected.Contains(p.Value));
        return Math.Max(0, needed - released - (WorkplaceFreeSeats ?? 0));
    }

    internal int TeamStudioVacancies(Team team)
    {
        if (team == null || !_teamMgr.Teams.Contains(team) || ModDecisionReadOnly || _loadingWorkplace) return 0;
        var cluster = StudioClusters.Find(c => c.OrderedTeams.Any(t => t.TeamDesktopId == team.DesktopId));
        if (cluster == null) return 0;
        return _studioSeatModules.Count(p => cluster.ModuleIds.Contains(p.Value.ModuleId) && !_workOccupants.ContainsKey(p.Key));
    }

    internal bool RemoveStudioDevices(IndoorStudioModule module)
    {
        if (_computers == null) return true;
        var moves = new Dictionary<string, string>();
        for (int i = 1; i <= IndoorStudioModule.Capacity; i++)
        {
            string source = StudioSocketKey(module, i);
            if (!Computers.Seats.TryGetValue(source, out var socket)) continue;
            if (socket.SwitchMonth.HasValue || socket.Next != null || socket.Active?.Owner != null) return false;
            string storage = socket.Active == null ? null : "work-store/" + socket.Active.Id;
            if (storage != null && (Computers.Seats.ContainsKey(storage) || moves.ContainsValue(storage))) return false;
            moves.Add(source, storage);
        }
        // Validate the whole module first: a blocked fifth socket must leave the first four untouched.
        foreach (var (source, storage) in moves)
        {
            var socket = Computers.Seats[source];
            Computers.Seats.Remove(source);
            if (storage != null) Computers.Seats.Add(storage, socket);
        }
        return true;
    }
}
