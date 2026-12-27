using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private IEnumerable<int> WorkplaceSiteIds() => _workSites.Keys.Order();
    private int DefaultWorkCampus(EmpireDivision d) => WorkplaceFloors.Where(f=>f.Region==d.Hub && f.Division==CampusOwner(d)).Select(WorkplaceCampus).DefaultIfEmpty(0).Min();
    private void NormalizeWorkplaceDivisions() {
        if(!HasIndustryCampaign) return;
        foreach (string old in _workplace.Divisions.Keys.Where(k => LegacyCampusKind(k, out _)).ToArray()) {
            var key = UpgradeCampusOwner(Empire, old);
            if (key != old) _workplace.Divisions.TryAdd(key, _workplace.Divisions[old]);
            _workplace.Divisions.Remove(old);
        }
        var active=Empire.Divisions.Select(CampusOwner).ToHashSet();
        foreach(string owner in _workplace.Divisions.Keys.Where(k=>!active.Contains(k)).ToArray()) _workplace.Divisions.Remove(owner);
        var sites=WorkplaceSiteIds().ToHashSet();
        foreach(var d in Empire.Divisions) {
            string owner=CampusOwner(d);
            if(!_workplace.Divisions.TryGetValue(owner,out var targets)) continue;
            int remaining=d.Staff;
            foreach(int site in targets.Keys.ToArray()) {
                int count=sites.Contains(site)?Math.Min(remaining,targets[site]):0;
                if(count==0) targets.Remove(site); else targets[site]=count;
                remaining-=count;
            }
        }
    }
    private IEnumerable<(int Site,int Count)> WorkplaceDivisionSplit(EmpireDivision d) {
        int remaining=d.Staff;
        if(_workplace?.Divisions.GetValueOrDefault(CampusOwner(d)) is {} allocation) foreach(var (site,wanted) in allocation) {
            int count=Math.Min(remaining,wanted); if(count>0) yield return(site,count); remaining-=count;
        }
        if(remaining>0) yield return(DefaultWorkCampus(d),remaining);
    }
    private int WorkplaceDivisionCount(int site) => HasIndustryCampaign ? Empire.Divisions.Sum(d=>WorkplaceDivisionSplit(d).Where(p=>p.Site==site).Sum(p=>p.Count)) : 0;
    private int WorkplaceRoomStaff(int floor,int room) => _workRoomStaff.GetValueOrDefault((floor,room));
    private int WorkplaceRoomStaffPresent(int floor, int room)
    {
        int assigned = WorkplaceRoomStaff(floor, room);
        if (assigned <= 0 || !HasIndustryCampaign) return assigned;
        int installation = _workSeats.Where(kv => kv.Key.Floor == floor && kv.Key.Room == room)
            .Select(kv => kv.Value.Installation).FirstOrDefault();
        int climateRoom = floor < 0 ? ClimateBuiltId(-floor, installation) : floor == 1 && room == 0 ? 1 :
            Estate.Floors.Find(f => f.Id == floor)?.Rooms.ElementAtOrDefault(installation)?.ClimateRoomId ?? 0;
        return assigned - CurrentGroupSick(climateRoom, assigned, _settledBusinessDays);
    }
    private Dictionary<(int Floor,int Room),int> _workRoomStaff=new();
    private void DistributeWorkplaceStaff() {
        _workRoomStaff.Clear();
        foreach(var campus in _workSeats.Where(p=>!IsStudioSeat(p.Key)).GroupBy(p=>p.Value.Campus)) {
            int staff=WorkplaceDivisionCount(campus.Key);
            if(staff==0) continue;
            var rooms=campus.GroupBy(p=>(p.Key.Floor,p.Key.Room)).Select(g=>(g.Key,Free:g.Count(p=>!_workOccupants.ContainsKey(p.Key)))).ToArray();
            long seats=rooms.Sum(r=>r.Free),before=0;
            foreach(var r in rooms) {
                _workRoomStaff[r.Key]=seats==0 ? (r.Key==rooms[0].Key?staff:0) : (int)((before+r.Free)*staff/seats-before*staff/seats);
                before+=r.Free;
            }
        }
    }
    internal bool WorkplaceAssignDivision(EmpireDivision d,int campus,int count) {
        if(_workplace==null || !HasIndustryCampaign || !Empire.Divisions.Contains(d) || count<0 || count>d.Staff || !_workSites.ContainsKey(campus)) return false;
        var split=WorkplaceDivisionSplit(d).GroupBy(p=>p.Site).ToDictionary(g=>g.Key,g=>g.Sum(p=>p.Count));
        int here=split.GetValueOrDefault(campus);
        if(count>here+WorkplaceVacancies(campus)) return false;
        int other=d.Staff-count;
        var next=new SortedDictionary<int,int>(); if(count>0) next[campus]=count;
        foreach(var (site,people) in split.OrderBy(p=>p.Key)) {
            if(site==campus || site==0 || other==0) continue;
            int n=Math.Min(other,people); next[site]=n; other-=n;
        }
        int primary=DefaultWorkCampus(d);
        if(other>0 && (primary==0 || primary==campus)) return false;
        if(other>0) next[primary]=next.GetValueOrDefault(primary)+other;
        _workplace.Divisions[CampusOwner(d)]=next; WorkplaceInventoryChanged(); return true;
    }
    internal bool WorkplaceMove(IEnumerable<Employee> group, int campus, bool keepSeat, bool carryComputer = false)
    {
        if (_workplace == null || !_workSeats.Values.Any(s => s.Campus == campus)) return false;
        var employees = group.Distinct().OrderBy(e => e.Id).ToArray();
        if (employees.Any(e => OfficePosting(e.Id) != null || !_workplace.People.ContainsKey(e.Id))) return false;
        var members = employees.Select(e => (e.Id, Assignment: _workplace.People[e.Id])).ToArray();
        if (members.Any(m => m.Assignment.Occupied is {} occupied && IsStudioSeat(occupied))) return false;
        int already = members.Count(m => m.Assignment.Campus == campus && m.Assignment.Occupied.HasValue);
        if (members.Count(m => !m.Assignment.Home) > WorkplaceVacancies(campus) + already) return false;
        var free = _workSeats.Where(p => !IsStudioSeat(p.Key) && p.Value.Campus == campus && !_workOccupants.ContainsKey(p.Key)).Select(p => p.Key).ToList();
        if (!keepSeat)
            free.AddRange(members.Where(m => m.Assignment.Campus == campus && m.Assignment.Occupied.HasValue)
                .Select(m => m.Assignment.Occupied.Value));

        var destinations = new Dictionary<int, WorkplaceSeat?>();
        var computerMoves = new List<(string From, string To)>();
        foreach (var (id, assignment) in members.OrderByDescending(m => carryComputer && HasWorkplaceMovingComputer(m.Assignment)))
        {
            var old = assignment.Occupied;
            if (keepSeat && assignment.Campus == campus && old.HasValue) continue;
            if (assignment.Home)
            {
                destinations[id] = null;
                continue;
            }

            string source = carryComputer && HasWorkplaceMovingComputer(assignment) ? WorkplaceSocket(old) : null;
            bool Eligible(WorkplaceSeat seat) => source == null || CanMoveWorkplaceComputer(source, WorkplaceSocket(seat));
            int index = free.FindIndex(k => k != old && Eligible(k));
            if (index < 0) index = free.FindIndex(Eligible);
            if (index < 0) return false;
            var target = free[index];
            destinations[id] = target;
            free.RemoveAt(index);
            if (source != null && target != old) computerMoves.Add((source, WorkplaceSocket(target)));
        }
        foreach (var (from, to) in computerMoves) TransferWorkplaceComputer(from, to);
        foreach (var (id, assignment) in members)
        {
            _workplace.PreviousSeats[id] = assignment.Preferred;
            _workplace.PreviousCampuses[id] = assignment.Campus;
            if (!destinations.TryGetValue(id, out var target)) continue;
            assignment.Campus = campus;
            assignment.EffectiveMonth = GameMonth;
            assignment.Preferred = assignment.Occupied = target;
            if (target.HasValue) assignment.LegacyUnseated = false;
        }
        WorkplaceInventoryChanged();
        return true;
    }
    private bool UndoWorkplaceMove(Employee employee) => UndoWorkplaceMove(employee, false);

    private bool UndoWorkplaceMove(Employee employee, bool carryComputer)
    {
        int id=employee.Id; if(!_workplace.PreviousCampuses.TryGetValue(id,out int site) || !_workplace.PreviousSeats.TryGetValue(id,out var preferred) || !_workSites.ContainsKey(site))return false;
        var a=_workplace.People[id];
        if(a.Occupied is {} current && IsStudioSeat(current)) return false;
        if(!a.Home && preferred is {} key && (IsStudioSeat(key) || !_workSeats.ContainsKey(key) || _workOccupants.TryGetValue(key,out int occupant) && occupant!=id || a.Campus!=site && WorkplaceVacancies(site)==0))return false;
        if (carryComputer && preferred.HasValue && HasWorkplaceMovingComputer(a) &&
            !WorkplaceMoveComputer(a.Occupied.Value, preferred.Value, refresh: false)) return false;
        a.Campus=site;a.Preferred=preferred;a.Occupied=a.Home?null:preferred;a.EffectiveMonth=GameMonth;
        _workplace.PreviousCampuses.Remove(id);_workplace.PreviousSeats.Remove(id);WorkplaceInventoryChanged();return true;
    }
    internal bool WorkplaceMoveTeam(Team team, int campus, bool keepSeat, bool carryComputer = false)
    {
        if(team==null || !_teamMgr.Teams.Contains(team) || !WorkplaceMove(team.Members,campus,keepSeat,carryComputer)) return false;
        _workplace.Teams[team.DesktopId]=campus; return true;
    }
    private int WorkplaceStaff(string owner,string region,int? campus=null) {
        bool Matches(int site,string fallback) => (!campus.HasValue || campus==site) && (region==null || (site==0?fallback:WorkRegion(site))==region);
        int studio=owner is null or "Studio" ? _empMgr.Employees.Count(e=>AtWork(e) && _workplace.People.GetValueOrDefault(e.Id) is {Home:false} a && Matches(a.Campus,"NA")) : 0;
        return studio + Empire.Divisions.Where(d=>owner==null || CampusOwner(d)==owner).Sum(d=>WorkplaceDivisionSplit(d).Where(p=>Matches(p.Site,d.Hub)).Sum(p=>p.Count));
    }
    private double WorkplaceWageIndex(EmpireDivision d)
    {
        double Wages(string id) => CurrentRegionalWageIndex(id);
        return d.Staff == 0 ? Wages(d.Hub) :
            WorkplaceDivisionSplit(d).Sum(p => p.Count * Wages(p.Site == 0 ? d.Hub : WorkRegion(p.Site))) / d.Staff;
    }
    private double WorkplaceLink(int a,int b) {
        if(a==b) return CR.LinkedConnectivity;
        if (OfficeTeamKey(a) || OfficeTeamKey(b)) return OfficeLink(OfficeTeamRegion(a), OfficeTeamRegion(b));
        if(a<0 || b<0) return WorkRegion(a)==WorkRegion(b)?CR.ParkConnectivity:CR.RemoteConnectivity;
        if(WorkRegion(a)!=WorkRegion(b)) return CR.RemoteConnectivity;
        var left=WorkplaceFloors.FirstOrDefault(f=>WorkplaceCampus(f)==a); var right=WorkplaceFloors.FirstOrDefault(f=>WorkplaceCampus(f)==b);
        return left!=null && right!=null ? Estate.WorkplaceLink(CR,left,right) : CR.RemoteConnectivity;
    }
    private double TeamWorkplaceLink(WorkplaceAssignment a) => a.Team is not {} team || !_workTeamSites.TryGetValue(team,out var sites) || sites.Count<=1 ? 1 : sites.Sum(p=>p.Value*WorkplaceLink(a.Campus,p.Key))/sites.Values.Sum();
    private Dictionary<string,Dictionary<int,int>> _workTeamSites=new(StringComparer.Ordinal);
    private double DivisionWorkplaceLink(EmpireDivision d,string peer,double fallback) {
        if(_workplace==null || d.Staff==0) return fallback;
        var partners=peer=="Studio" ? _workplace.People.GroupBy(p=>OfficeTeamSite(p.Key,p.Value)).Select(g=>(Site:g.Key,Count:g.Count())).ToArray() :
            CampusDivision(peer) is {} unit ? WorkplaceDivisionSplit(unit).ToArray() : WorkplaceDivisionSplit(d).ToArray();
        int total=partners.Sum(p=>p.Count); if(total==0) return fallback;
        return WorkplaceDivisionSplit(d).Sum(s=>s.Count*partners.Sum(p=>p.Count*WorkplaceLink(s.Site,p.Site)))/d.Staff/total;
    }
}
