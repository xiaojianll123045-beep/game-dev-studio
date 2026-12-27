using System;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    private Dictionary<string,int> _workDeviceUsers=new(StringComparer.Ordinal);
    partial void RefreshWorkplaceDeviceIndex() {
        PersonnelComputerSeat=AssignedWorkSocket;
        _workDeviceUsers=_workOccupants.Select(p=>(Key:WorkplaceSocket(p.Key),Id:p.Value)).Where(p=>p.Key!=null).ToDictionary(p=>p.Key,p=>p.Id,StringComparer.Ordinal);
    }
    private static string PersonalSocket(int id)=>"work-personal/"+id;
    private static string MobileSocket(int id)=>"work-home/"+id;
    private static bool WorkplaceStorage(string key)=>key.StartsWith("work-store/",StringComparison.Ordinal);
    private static bool WorkplaceVirtualSocket(string key)=>WorkplaceStorage(key)||key.StartsWith("work-personal/",StringComparison.Ordinal)||key.StartsWith("work-home/",StringComparison.Ordinal);
    private string WorkplaceSocket(WorkplaceSeat? seat) {
        if(seat is not {} k || !_workSeats.TryGetValue(k,out var loc))return null;
        if(IsStudioSeat(k)) return loc.DeskKind;
        if(k.Floor<0) return $"site/{-k.Floor}/{k.Room}/{k.Number}";
        if(k.Room==0) return _roomMgr.WorkplaceComputerSocket(k.Number);
        return CampusComputerKey(k.Floor, loc.DeskKind);
    }
    private string AssignedWorkSocket(int id) {
        if(_workplace?.People.GetValueOrDefault(id) is not {} a) return null;
        if(a.Approved) return PersonalSocket(id);
        return a.Home ? MobileSocket(id) : WorkplaceSocket(a.Occupied);
    }
    private WorkplaceComputer WorkAssetView(ComputerAsset asset) {
        if(asset==null) return null;
        double Role(string key)=>asset.Work[Array.IndexOf(PC.Roles,key)];
        return new(asset.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),PC.Model(asset.Build.Model)?.Portable==true,asset.Owner.HasValue,
            Role("program"),Role("art"),Role("audio"),Role("planning"),Role("research"),Running(asset));
    }
    partial void ReadDivisionComputerRate(WorkplaceSeat[] seats,ref double rate) {
        if(_computers==null)return;
        rate=seats.Select(k=>CurrentComputer(WorkplaceSocket(k))).Select(a=>Running(a)?a.Work[Array.IndexOf(PC.Roles,"research")]:PC.AbsenceFactor).DefaultIfEmpty(PC.AbsenceFactor).Average();
    }
    partial void ReadWorkComputer(int id,WorkplaceAssignment assignment,ref WorkplaceComputer device) {
        if(_computers==null) return;
        var actual=CurrentComputer(AssignedWorkSocket(id));
        device=WorkAssetView(actual) ?? new WorkplaceComputer("unavailable",false,false,PC.AbsenceFactor,PC.AbsenceFactor,PC.AbsenceFactor,PC.AbsenceFactor,PC.AbsenceFactor);
    }
    partial void ListPersonalWorkComputers(int employee,List<(string Id,string Name)> choices) {
        foreach (var model in PC.Models)
            if (PersonalWorkBuild(model.Id) != null) choices.Add((model.Id, model.Name));
    }
    private OfficeComputerBuild PersonalWorkBuild(string model)
    {
        if (PC.Model(model) is not { } entry || entry.Id is "terminal" or "rack" || !WorldTechnology.IsAvailable(entry.Tech)) return null;
        var build = NewOfficeBuild(model);
        return ValidOfficeAssembly(build) ? build : null;
    }

    partial void ValidatePersonalWorkModel(string model, ref bool valid)
    {
        valid = _computers != null && PersonalWorkBuild(model) != null;
    }

    partial void ActivatePersonalWorkComputer(int id, WorkplaceAssignment assignment, ref WorkplaceComputer device)
    {
        var build = assignment.RequestedModel == null ? null : PersonalWorkBuild(assignment.RequestedModel);
        if (assignment.RequestedModel != null && build == null) return;
        device = InstallPersonalWorkComputer(id, assignment, build);
    }

    private WorkplaceComputer InstallPersonalWorkComputer(int id, WorkplaceAssignment assignment, OfficeComputerBuild build)
    {
        if (_computers == null) return null;
        string physical = WorkplaceSocket(assignment.Occupied);
        var company = physical == null ? null : Computers.Seats.GetValueOrDefault(physical);
        if (company?.SwitchMonth != null) return null;

        string key = PersonalSocket(id);
        var personal = build == null ? CurrentComputer(key) : MakeAsset(Assembly(build) with { Source = "personal" }, 0, id, 0);
        if (personal?.Owner != id) return null;

        StoreWorkLaptop(id);
        if (company?.Active is { Owner: null } asset)
        {
            Computers.Seats.Remove(physical);
            Computers.Seats["work-store/" + asset.Id] = company;
        }
        Computers.Seats[key] = new() { Active = personal };
        return WorkAssetView(personal);
    }

    partial void ClearPersonalWorkComputer(int id) { _computers?.Seats.Remove(PersonalSocket(id)); }

    private void StoreWorkLaptop(int id) {
        if(_computers==null || !Computers.Seats.Remove(MobileSocket(id),out var socket) || socket.Active==null)return;
        var employee=_workplace.People.GetValueOrDefault(id);
        string preferred=WorkplaceSocket(employee?.Occupied ?? employee?.Preferred);
        string target=preferred!=null && !HasInstalledComputer(preferred)?preferred:"work-store/"+socket.Active.Id;
        Computers.Seats[target]=socket;
    }
    partial void MoveWorkLaptop(int id,WorkplaceSeat? seat,bool takeHome,ref bool success) {
        if(_computers==null) {success=false;return;}
        if(!takeHome) {StoreWorkLaptop(id);return;}
        string key=WorkplaceSocket(seat);
        if(key==null || !Computers.Seats.TryGetValue(key,out var socket) || socket.SwitchMonth.HasValue || socket.Active is not {} asset || asset.Owner.HasValue || !Running(asset) || PC.Model(asset.Build.Model)?.Portable!=true || Computers.Seats.ContainsKey(MobileSocket(id))) {success=false;return;}
        Computers.Seats.Remove(key);Computers.Seats.Add(MobileSocket(id),socket);
    }
    partial void IssueWorkplaceStock(int id,ref bool issued) {
        if(_workplace.People.GetValueOrDefault(id) is not {Home:false, Approved:false,Occupied:{} seat})return;
        string target=WorkplaceSocket(seat);if(target==null || Computers.Seats.GetValueOrDefault(target)?.SwitchMonth!=null)return;
        var spare=Computers.Seats.Where(p=>WorkplaceStorage(p.Key) && p.Value.SwitchMonth==null && p.Value.Active is {Broken:false,Owner:null}).OrderByDescending(p=>PC.Model(p.Value.Active.Build.Model)?.Portable==true).ThenBy(p=>p.Value.Active.Id).FirstOrDefault();
        if(spare.Value==null)return;Computers.Seats.Remove(spare.Key);
        if(Computers.Seats.GetValueOrDefault(target)?.Active is {} old)Computers.Seats["work-store/"+old.Id]=Computers.Seats[target];
        Computers.Seats[target]=spare.Value;issued=true;
    }
    partial void RepairPersonalWorkAsset(int id,ref bool success) {success=PersonalComputerRepaired(id);}
    partial void ReturnWorkplaceComputer(int employeeId,string asset) { StoreWorkLaptop(employeeId); }
    partial void WorkplaceEmployeeLeft(int id) { StoreWorkLaptop(id);_computers?.Seats.Remove(PersonalSocket(id)); }
    private bool HasWorkplaceMovingComputer(WorkplaceAssignment assignment)
    {
        string socket = WorkplaceSocket(assignment.Occupied);
        return !assignment.Approved && !assignment.Home && socket != null &&
            _computers?.Seats.GetValueOrDefault(socket) is { Active.Owner: null } or { Next.Owner: null };
    }

    private bool CanMoveWorkplaceComputer(string from, string to)
    {
        if (_computers == null || from == null || to == null || WorkplaceVirtualSocket(from) || WorkplaceVirtualSocket(to))
            return false;
        if (from == to) return true;
        return Computers.Seats.GetValueOrDefault(from) is { Active: { Owner: null }, SwitchMonth: null, Next: null } &&
            Computers.Seats.GetValueOrDefault(to) is null or { Active: null, Next: null, SwitchMonth: null };
    }

    private void TransferWorkplaceComputer(string from, string to)
    {
        var socket = Computers.Seats[from];
        Computers.Seats.Remove(from);
        Computers.Seats[to] = socket;
    }

    internal bool WorkplaceMoveComputer(WorkplaceSeat from, WorkplaceSeat to, bool refresh = true)
    {
        string source = WorkplaceSocket(from), target = WorkplaceSocket(to);
        if (!CanMoveWorkplaceComputer(source, target) || !WorkplaceAutoEquip(new ComputerSeat(target, 0, "office", null)))
            return false;
        if (source == target) return true;
        TransferWorkplaceComputer(source, target);
        if (refresh) WorkplaceInventoryChanged();
        return true;
    }

    internal string[] WorkplaceEmptyComputerSockets(int floor) => ComputerFloorSeats(floor)
        .Where(s => s.Id != null && WorkplaceAutoEquip(s) &&
            _computers?.Seats.GetValueOrDefault(s.Id) is null or { Active: null, Next: null, SwitchMonth: null })
        .Select(s => s.Id).Distinct(StringComparer.Ordinal).ToArray();

    private bool WorkplaceAutoEquip(ComputerSeat seat) {
        if(WorkplaceVirtualSocket(seat.Id))return false;
        int? occupant=seat.Employee;
        if(occupant==null && _workDeviceUsers.TryGetValue(seat.Id,out int id)) occupant=id;
        return occupant==null || WorkplaceCompanyProvision(occupant.Value);
    }
    private IEnumerable<ComputerSeat> SurveyedComputerSeats()=>_workSeats.Keys.Where(k=>k.Floor<0 || IsStudioSeat(k)).Select(k=>new ComputerSeat(WorkplaceSocket(k),k.Floor,"office",_workOccupants.TryGetValue(k,out int id)?id:null));
}
public partial class RoomManager {
    internal string WorkplaceComputerSocket(int id) => _workDeskCells.TryGetValue(id,out var cell)?DeskSocket(cell):null;
}
