using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class RoomManager
{
    private readonly Dictionary<int,Vector2I> _workDeskCells=new();
    internal IEnumerable<OfficePlacement> WorkplaceDesks() =>
        _furniture.Values.Where(p => p.Id == OfficeFurniture.WorkstationId).OrderByDescending(p => p.Y).ThenBy(p => p.X);
    internal void ProjectWorkplaceDesks(IEnumerable<OfficePlacement> desks, IReadOnlyDictionary<WorkplaceSeat,int> occupants)
    {
        _workDeskCells.Clear();
        foreach(var desk in desks) {
            _workDeskCells[desk.Seat]=new(desk.X,desk.Y);
            int? employee = occupants.TryGetValue(new(1,0,desk.Seat),out int id) ? id : null;
            if (desk.EmployeeId != employee) _furniture[new(desk.X,desk.Y)] = desk with { EmployeeId = employee };
        }
    }
}

public partial class GameManager
{
    private WorkplaceState _workplace;
    private bool _loadingWorkplace;
    private int _workplaceGeometry = -1;
    private Dictionary<int,(int Staff,string Hub)> _workDivisionRoster=new();
    private void SyncWorkplaceDay(){if(_workplace!=null && HasIndustryCampaign && (_workplaceGeometry!=Estate.WorkplaceGeometryRevision || _workDivisionRoster.Count!=Empire.Divisions.Count || Empire.Divisions.Any(d=>!_workDivisionRoster.TryGetValue(d.Id,out var old) || old!=(d.Staff,d.Hub))))RefreshWorkplaceRoster(); RecordStudioDay(); }
    private Dictionary<WorkplaceSeat,WorkplaceLocation> _workSeats = new();
    private Dictionary<WorkplaceSeat,int> _workOccupants = new();
    private Dictionary<int,int> _lastWorkFloors = new(); // Presentation only, for departure animations.
    private sealed record WorkplaceLocation(int Campus, string Region, string Owner, int Area, int Installation, string DeskKind);
    private static readonly Lazy<WorkplaceRules> WorkRules = new(()=>JsonSerializer.Deserialize<WorkplaceRules>(FileAccess.GetFileAsString("res://scripts/workplace_rules.json")) ?? throw new JsonException("Missing workplace rules"));
    private sealed record WorkplaceRules(Dictionary<string,double> Network,double HomeCommunication,double NeutralDevice,double PersonalRepairCompanyShare,double CompanyRepairCompanyShare);
    private void BeginNewWorkplace() { _workplace = new(); _loadingWorkplace = false; _lastWorkFloors.Clear(); }
    private static WorkplaceState ReadWorkplace(JsonElement root, int month) {
        if (!root.TryGetProperty("workplace", out var node) || node.ValueKind == JsonValueKind.Null) return null;
        var workplace = node.Deserialize<WorkplaceState>() ?? throw new JsonException("Missing workplace state");
        workplace.Validate(month);
        return workplace;
    }
    private void LoadWorkplace(JsonElement root) {
        _loadingWorkplace = true;
        _workplace = ReadWorkplace(root, GameMonth);
        _studioSeatModules.Clear(); _workOccupants.Clear(); _workSeats.Clear(); _lastWorkFloors.Clear(); _workplaceGeometry = -1;
    }
    private void FinishWorkplaceLoad() {
        bool migrate = _workplace == null;
        _workplace ??= new() { AreaCrowdingFromMonth = GameMonth + 1 };
        _loadingWorkplace = false;
        RebuildWorkplace(migrate);
    }
    internal bool RefreshWorkplaceRoster() {
        if (_loadingWorkplace) return true;
        if (_workplace == null || _roomMgr == null || _empMgr == null) return false;
        RebuildWorkplace(false); return true;
    }
    private int WorkplaceCampus(CampusFloor floor) {
        int campus = floor.Building;
        ResolveWorkplaceCampus(floor, ref campus);
        return campus;
    }
    partial void ResolveWorkplaceCampus(CampusFloor floor, ref int campus);
    private bool WorkplaceOpen(CampusFloor floor, int room) {
        bool available = floor.Division != CampusEstate.Vacant;
        ResolveWorkplaceAccess(floor, room, ref available); return available;
    }
    partial void ResolveWorkplaceAccess(CampusFloor floor, int installation, ref bool available);
    internal void WorkplaceInventoryChanged() { RefreshWorkplaceRoster(); _campusRevision++; MarkHUDDirty(); }
    private IEnumerable<CampusFloor> WorkplaceFloors => HasIndustryCampaign ? Estate.Floors : Enumerable.Empty<CampusFloor>();
    private Dictionary<int,string> _workSites=new();
    private string WorkRegion(int campus) => _workSites.GetValueOrDefault(campus,"NA");
    partial void AddConstructionWorkplaces(Dictionary<WorkplaceSeat,WorkplaceLocation> seats,Dictionary<int,string> sites);
    private void RebuildWorkplace(bool migrate) {
        var ws = _workplace;
        var returning = _studioSeatModules.Count == 0 ? new HashSet<int>() :
            ws.People.Where(p => p.Value.Occupied is {} key && IsStudioSeat(key)).Select(p => p.Key).ToHashSet();
        foreach (var module in StudioModules)
            if (module.WorkplaceRoomId >= ws.NextRoom) ws.NextRoom = checked(module.WorkplaceRoomId + 1);
        var garage = _roomMgr.WorkplaceDesks().ToArray();
        var seats = new Dictionary<WorkplaceSeat,WorkplaceLocation>();
        var home = WorkplaceFloors.FirstOrDefault(f=>f.Id==1);
        int garageCampus = home==null ? 1 : WorkplaceCampus(home);
        int area = _roomMgr.GridSize.X * _roomMgr.GridSize.Y;
        if (home==null || WorkplaceOpen(home,-1)) foreach (var d in garage) seats.Add(new(1,0,d.Seat),new(garageCampus,home?.Region??"NA","Studio",area,-1,$"Office/garage/{d.X}/{d.Y}"));
        var floors = WorkplaceFloors.OrderBy(f=>f.Id).ToArray();
        bool capacityChanged = false;
        foreach (var floor in floors) {
            if (floor.Rooms.Count == 0) continue;
            var layout = RoomLayout(floor, Industry.CampusInteriors.GetValueOrDefault(floor.Id));
            for (int index = 0; index < floor.Rooms.Count; index++) {
                var installation = floor.Rooms[index];
                var room = installation.Room;
                if (room.Use != CampusUse.Office) continue;
                if (installation.WorkplaceRoomId == 0) installation.WorkplaceRoomId = ws.NextRoom++;
                var desks = layout.GeneratedRooms[index].Workstations().ToArray();
                capacityChanged |= (installation.FittedOfficeSeats ?? room.Capacity(CR)) != desks.Length;
                installation.FittedOfficeSeats = desks.Length;
                if (!WorkplaceOpen(floor, index) || !CampusFacilityCatalog.CanUse(room, FacilityAccess)) continue;
                foreach (var (number, desk) in desks)
                    seats.Add(new(floor.Id, installation.WorkplaceRoomId, number),
                        new(WorkplaceCampus(floor), floor.Region, floor.Division, room.Area, index, desk.Kind));
            }
        }
        if (capacityChanged) Estate.GeometryChanged();
        _workSites=floors.Where(f=>f.Division!=CampusEstate.Vacant).GroupBy(WorkplaceCampus).ToDictionary(g=>g.Key,g=>g.First().Region);
        _workSites.TryAdd(garageCampus,"NA");
        AddConstructionWorkplaces(seats,_workSites);
        RegisterIndoorSeats(seats, floors, garageCampus);
        _workSeats=seats;
        var roster=_empMgr.Employees.OrderBy(e=>e.Id).ToArray();
        var ids=roster.Select(e=>e.Id).ToHashSet();
        if (HasIndustryCampaign && Industry.OfficeNetwork is {} offices)
            foreach (int old in offices.Staff.Keys.Where(id => !ids.Contains(id)).ToArray()) offices.Staff.Remove(old);
        foreach(int id in ws.People.Keys.Where(id=>!ids.Contains(id)).ToArray()) {
            if(ws.People[id].Company is {} computer) ReturnWorkplaceComputer(id,computer.Asset);
            ws.PreviousCampuses.Remove(id); ws.PreviousSeats.Remove(id); WorkplaceEmployeeLeft(id);
            ws.People.Remove(id);
        }
        var teams=(_teamMgr?.Teams ?? new List<Team>()).ToArray();
        var memberships=teams.SelectMany(t=>t.Members.Select(e=>(e.Id,t.DesktopId))).ToLookup(p=>p.Id);
        foreach(var id in ws.Teams.Keys.Except(teams.Select(t=>t.DesktopId)).ToArray()) ws.Teams.Remove(id);
        foreach(var e in roster) {
            if(!ws.People.TryGetValue(e.Id,out var a)) ws.People[e.Id]=a=new(){Campus=garageCampus,EffectiveMonth=GameMonth};
            string team=memberships[e.Id].FirstOrDefault().DesktopId;
            if(a.Team!=team && a.Occupied==null && team!=null && ws.Teams.TryGetValue(team,out int site)) a.Campus=site;
            a.Team=team;
            if(migrate && HasIndustryCampaign && Empire.Divisions.FirstOrDefault(d=>d.NamedDirection && d.NamedLeadId==e.Id) is {} lead && DefaultWorkCampus(lead) is int leadSite && leadSite!=0)a.Campus=leadSite;
        }
        if(migrate) foreach(var d in garage) if(d.EmployeeId is int id && ws.People.TryGetValue(id,out var a) && a.Occupied==null) { a.Occupied=a.Preferred=new(1,0,d.Seat); a.Campus=garageCampus; }
        PruneStudioTeams();
        AssignIndoorSeats(teams, returning);
        var used=new Dictionary<WorkplaceSeat,int>();
        foreach(var (id,a) in ws.People) {
            if (OfficePosting(id) != null) { a.Home = a.LegacyUnseated = false; a.Occupied = a.Preferred = null; continue; }
            if(a.Home && (!ws.AllowHome || !TryHomeNetworkRate(a.Network, out _))) { bool returned=true; if(!a.Approved) MoveWorkLaptop(id,null,false,ref returned); a.Company=null; a.Home=false; a.EffectiveMonth=GameMonth; }
            if(a.Home || IsConstructionPaidRest(id) || a.Occupied is not {} key || !seats.TryGetValue(key,out var loc) || loc.Campus!=a.Campus || !used.TryAdd(key,id)) a.Occupied=null;
        }
        _workOccupants=used;
        if(migrate && HasIndustryCampaign) foreach(var d in Empire.Divisions.Where(d=>d.Staff>0)) {
            var sites=seats.Values.Where(s=>s.Owner==CampusOwner(d) && s.Region==d.Hub).GroupBy(s=>s.Campus).OrderBy(g=>g.Key).ToArray();
            long total=sites.Sum(g=>g.Count()),before=0;var targets=new SortedDictionary<int,int>();
            foreach(var site in sites){int n=(int)((before+site.Count())*d.Staff/total-before*d.Staff/total);before+=site.Count();if(n>0)targets[site.Key]=n;}
            if(targets.Count>0)ws.Divisions[CampusOwner(d)]=targets;
        }
        NormalizeWorkplaceDivisions();
        var available = seats.Where(p => !IsStudioSeat(p.Key) && !used.ContainsKey(p.Key)).ToLookup(p => p.Value.Campus, p => p.Key);
        var free = available.ToDictionary(g => g.Key, g => Math.Max(0, g.Count() - WorkplaceDivisionCount(g.Key)));
        var needsComputer = new List<int>();
        var queue = returning.Count == 0 ? ws.People.AsEnumerable() : ws.People.OrderByDescending(p => returning.Contains(p.Key));
        foreach(var (id,a) in queue) {
            if (OfficePosting(id) != null) continue;
            if(a.Home || IsConstructionPaidRest(id) || a.Occupied.HasValue) continue;
            bool Claim(WorkplaceSeat key) {
                if(IsStudioSeat(key) || !seats.TryGetValue(key,out var location) || free.GetValueOrDefault(location.Campus)<=0 || !used.TryAdd(key,id)) return false;
                free[location.Campus]--; a.Occupied=a.Preferred=key; a.Campus=location.Campus; a.LegacyUnseated=false; return true;
            }
            if(a.Preferred is {} prior && seats.TryGetValue(prior,out var pref) && pref.Campus==a.Campus && Claim(prior)) continue;
            if(ws.AutoAssign || migrate || returning.Contains(id)) {
                var sites=new List<int>{a.Campus};
                if (returning.Contains(id)) sites.AddRange(available.Select(g => g.Key).Where(c => c != a.Campus).OrderByDescending(c => WorkRegion(c) == WorkRegion(a.Campus)));
                else if (migrate) sites.AddRange(available.Select(g => g.Key).Where(c => WorkRegion(c) == WorkRegion(a.Campus) && c != a.Campus));
                else if (a.Preferred == null && (a.Team == null || !ws.Teams.ContainsKey(a.Team)))
                    sites.AddRange(available.Select(g => g.Key).Where(c => c != a.Campus));
                var candidates = sites.Where(site => free.GetValueOrDefault(site) > 0)
                    .SelectMany(site => available[site]).Where(seat => !used.ContainsKey(seat));
                if (PreferredAutomaticDesk(candidates, DeskHasComputer) is { } selected && Claim(selected) &&
                    !a.Approved && !DeskHasComputer(selected)) needsComputer.Add(id);
            }
            if(migrate && !a.Occupied.HasValue) a.LegacyUnseated=true;
        }
        DistributeWorkplaceStaff();
        _workTeamSites=ws.People.Where(p=>p.Value.Team!=null).GroupBy(p=>p.Value.Team,StringComparer.Ordinal)
            .ToDictionary(g=>g.Key,g=>g.GroupBy(p=>OfficeTeamSite(p.Key,p.Value)).ToDictionary(s=>s.Key,s=>s.Count()),StringComparer.Ordinal);
        _roomMgr.ProjectWorkplaceDesks(garage,used);
        foreach(var (seat,id) in used) _lastWorkFloors[id]=seat.Floor;
        RefreshWorkplaceDeviceIndex();
        if (!_loadingWorkplace && needsComputer.Count > 0)
        {
            string names = string.Join(Loc.Tr("career.name_separator"), roster.Where(e => needsComputer.Contains(e.Id)).Select(e => e.DisplayName));
            PublishAfterMonth(() => ShowToast(Loc.Tr("workplace.policy.auto_assign"), Loc.TrF("workplace.seat.needs_computer", names), DeskGold));
        }
        _workplaceGeometry=Estate.WorkplaceGeometryRevision;
        _workDivisionRoster=HasIndustryCampaign?Empire.Divisions.ToDictionary(d=>d.Id,d=>(d.Staff,d.Hub)):new();
        NotifyStudioRosterChanged();
    }
    partial void RefreshWorkplaceDeviceIndex();
    partial void WorkplaceEmployeeLeft(int id);
    partial void ReturnWorkplaceComputer(int employeeId,string asset);
    internal int? WorkplaceFreeSeats => _workplace==null || _loadingWorkplace ? null : _workSeats.Values.Select(s=>s.Campus).Distinct().Sum(WorkplaceVacancies);
    private int WorkplaceVacancies(int site)=>Math.Max(0,_workSeats.Count(p=>!IsStudioSeat(p.Key) && p.Value.Campus==site)-_workOccupants.Keys.Count(k=>!IsStudioSeat(k) && _workSeats[k].Campus==site)-WorkplaceDivisionCount(site));
    private bool AtWork(Employee e) => GameDevManager.WorkingToday(e) && e.SickDays<=0 && !(_teamMgr?.IsOnTeamVacation(e)??false);
    internal WorkplaceSeat? WorkplaceAttendance(Employee e) => AtWork(e) && _workplace?.People.GetValueOrDefault(e.Id) is {Home:false} a ? a.Occupied : null;
    private sealed class CrowdingBuffers
    {
        internal readonly List<(int Id, int Next)> People = new();
        internal readonly Dictionary<(int Floor, int Room), int> Rooms = new();
        internal readonly List<(WorkplaceSeat First, int Count, int Head, int Tail)> Groups = new();
        internal readonly HashSet<int> Result = new();

        internal void Clear()
        {
            People.Clear();
            Rooms.Clear();
            Groups.Clear();
            Result.Clear();
        }
    }

    internal HashSet<int> WorkplaceCrowdingToday() => WorkplaceCrowdingToday(new CrowdingBuffers());

    private HashSet<int> WorkplaceCrowdingToday(CrowdingBuffers buffers)
    {
        if (_workplace == null || GameMonth < _workplace.AreaCrowdingFromMonth)
            return _roomMgr.LegacyCrowdedDeskEmployees();

        // Preserve the first occupied seat and room encounter order from GroupBy.
        foreach (var employee in _empMgr.Employees)
        {
            if (WorkplaceAttendance(employee) is not { } seat) continue;
            var key = (seat.Floor, seat.Room);
            int person = buffers.People.Count;
            buffers.People.Add((employee.Id, -1));
            if (!buffers.Rooms.TryGetValue(key, out int index))
            {
                buffers.Rooms.Add(key, buffers.Groups.Count);
                buffers.Groups.Add((seat, 1, person, person));
                continue;
            }
            var group = buffers.Groups[index];
            buffers.People[group.Tail] = (buffers.People[group.Tail].Id, person);
            buffers.Groups[index] = (group.First, group.Count + 1, group.Head, person);
        }
        foreach (var group in buffers.Groups)
        {
            var first = group.First;
            if ((group.Count + WorkplaceRoomStaffPresent(first.Floor, first.Room)) * CR.SeatArea > _workSeats[first].Area)
                for (int i = group.Head; i >= 0; i = buffers.People[i].Next)
                    buffers.Result.Add(buffers.People[i].Id);
        }
        return buffers.Result;
    }
}
