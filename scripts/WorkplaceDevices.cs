using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private WorkplaceComputer ActiveWorkComputer(int id,WorkplaceAssignment a) {
        var device=a.Device;
        ReadWorkComputer(id,a,ref device); return device;
    }
    partial void ReadDivisionComputerRate(WorkplaceSeat[] seats,ref double rate);
    partial void ReadWorkComputer(int id,WorkplaceAssignment assignment,ref WorkplaceComputer device);
    partial void ListPersonalWorkComputers(int employee,List<(string Id,string Name)> choices);
    partial void ValidatePersonalWorkModel(string model, ref bool valid);
    partial void ActivatePersonalWorkComputer(int id, WorkplaceAssignment assignment, ref WorkplaceComputer device);
    partial void ClearPersonalWorkComputer(int id);
    private bool IssueStoredWorkComputer(int id){bool issued=false;IssueWorkplaceStock(id,ref issued);if(issued)WorkplaceInventoryChanged();return issued;}
    partial void IssueWorkplaceStock(int id,ref bool issued);
    private bool RepairOwnWorkComputer(int id) {bool ok=false;RepairPersonalWorkAsset(id,ref ok);if(ok)WorkplaceInventoryChanged();return ok;}
    partial void RepairPersonalWorkAsset(int id,ref bool success);
    partial void MoveWorkLaptop(int id,WorkplaceSeat? seat,bool takeHome,ref bool success);
    private static bool TryHomeNetworkRate(string network, out double rate)
    {
        rate = 0;
        return network != null && WorkRules.Value.Network.TryGetValue(network, out rate) && double.IsFinite(rate) && rate > 0;
    }
    private string HomeBlock(WorkplaceAssignment a,WorkplaceComputer device=null) {
        if(!_workplace.AllowHome) return Loc.Tr("workplace.block.home_disabled");
        if(device is not {Portable:true,Working:true}) return Loc.Tr("workplace.block.laptop_required");
        if(!TryHomeNetworkRate(a.Network, out _)) return Loc.Tr("workplace.block.network_required");
        return null;
    }
    private bool CanConstructionWorkFromHome(Employee employee,WorkplaceAssignment assignment) {
        if(HomeBlock(assignment,ActiveWorkComputer(employee.Id,assignment))!=null) return false;
        if(assignment.Approved) return true;
        string socket=WorkplaceSocket(assignment.Occupied);
        return socket!=null && _computers!=null && Computers.Seats.GetValueOrDefault(socket) is
            {SwitchMonth:null, Active:{Owner:null}} && !Computers.Seats.ContainsKey(MobileSocket(employee.Id));
    }
    internal bool WorkplaceToggleHome(Employee e,bool home,bool refresh=true) {
        if(_workplace?.People.GetValueOrDefault(e.Id) is not {} a || a.Home==home || IsConstructionPaidRest(e.Id)) return false;
        var computer=ActiveWorkComputer(e.Id,a);
        if(home && HomeBlock(a,computer)!=null) return false;
        if(!home && WorkplaceVacancies(a.Campus)==0) return false;
        if(!home) AssignReturnSeat(a);
        bool ok=true;
        if(!a.Approved) MoveWorkLaptop(e.Id,a.Occupied,home,ref ok);
        if(!ok) { if(!home) a.Occupied=null; return false; }
        a.Company=a.Approved || !home?null:computer; a.Home=home; a.EffectiveMonth=GameMonth;
        if(home) a.Occupied=null;
        else a.LegacyUnseated=false;
        if(refresh) WorkplaceInventoryChanged();
        return true;
    }
    private void AssignReturnSeat(WorkplaceAssignment a) {
        var free=_workSeats.Where(p=>!IsStudioSeat(p.Key) && p.Value.Campus==a.Campus && !_workOccupants.ContainsKey(p.Key)).Select(p=>p.Key).ToArray();
        if(free.Length==0 || WorkplaceVacancies(a.Campus)==0) return;
        a.Occupied=a.Preferred=a.Preferred is {} seat && free.Contains(seat)?seat:free[0];
    }
    internal bool WorkplaceAllowsHome => _workplace?.AllowHome??true;
    internal void WorkplaceSetHomePolicy(bool allow) {
        if(_workplace==null || _workplace.AllowHome==allow) return;
        _workplace.AllowHome=allow;
        if(!allow) foreach(var (id,a) in _workplace.People.Where(p=>p.Value.Home)) {
            bool ok=true; if(!a.Approved) MoveWorkLaptop(id,null,false,ref ok);
            a.Home=false; a.Company=null; a.EffectiveMonth=GameMonth;
        }
        WorkplaceInventoryChanged();
    }
    internal bool WorkplaceHomeNetwork(Employee e,string network) {
        if(_workplace?.People.GetValueOrDefault(e.Id) is not {} a || network!=null && !AvailableHomeNetworks().Contains(network)) return false;
        a.Network=network; WorkplaceInventoryChanged(); return true;
    }
    private IEnumerable<string> AvailableHomeNetworks() {
        bool broadband = !HasIndustryCampaign || WorldTechnology.IsAvailable("network.fixed_broadband");
        if (broadband && TryHomeNetworkRate("broadband", out _)) yield return "broadband";
        if ((broadband || WorldTechnology.IsAvailable("computer.modem")) && TryHomeNetworkRate("basic", out _)) yield return "basic";
    }
    internal bool WorkplaceRequestPersonal(Employee e, string model)
    {
        if (_workplace?.People.GetValueOrDefault(e.Id) is not { Approved: false, Requested: false } assignment) return false;
        bool valid = false;
        ValidatePersonalWorkModel(model, ref valid);
        if (!valid) return false;

        assignment.Personal = null;
        assignment.RequestedModel = model;
        assignment.Requested = true;
        return true;
    }

    internal bool WorkplaceApprovePersonal(Employee e, bool approve)
    {
        if (_workplace?.People.GetValueOrDefault(e.Id) is not { } assignment) return false;
        if (approve)
        {
            if (!assignment.Requested || assignment.Approved) return false;
            WorkplaceComputer device = null;
            ActivatePersonalWorkComputer(e.Id, assignment, ref device);
            if (device == null) return false;
            CompletePersonalApproval(assignment, device);
            return true;
        }

        if (!assignment.Approved && !assignment.Requested) return false;
        ClearPersonalWorkComputer(e.Id);
        assignment.Requested = false;
        assignment.RequestedModel = null;
        assignment.Personal = null;
        if (!assignment.Approved) return true;

        assignment.Approved = false;
        assignment.EffectiveMonth = GameMonth;
        if (assignment.Home)
        {
            assignment.Home = false;
            AssignReturnSeat(assignment);
        }
        WorkplaceInventoryChanged();
        return true;
    }

    private void CompletePersonalApproval(WorkplaceAssignment assignment, WorkplaceComputer device)
    {
        assignment.Personal = device;
        assignment.Company = null;
        assignment.Approved = true;
        assignment.Requested = false;
        assignment.RequestedModel = null;
        assignment.EffectiveMonth = GameMonth;
        if (assignment.Home && HomeBlock(assignment, device) != null)
        {
            assignment.Home = false;
            AssignReturnSeat(assignment);
        }
        WorkplaceInventoryChanged();
    }

    internal bool WorkplaceCompanyProvision(int id) => _workplace?.People.GetValueOrDefault(id)?.Approved!=true;
    internal double WorkplaceCompanyRepairShare(bool personallyOwned) => personallyOwned?WorkRules.Value.PersonalRepairCompanyShare:WorkRules.Value.CompanyRepairCompanyShare;
    private enum WorkRole { Program,Art,Audio,Planning,Research }
    private static WorkRole WorkRoleFor(SkillType skill) => skill switch {SkillType.Art=>WorkRole.Art,SkillType.Audio=>WorkRole.Audio,SkillType.Planning=>WorkRole.Planning,_=>WorkRole.Program};
    internal double WorkplaceRate(Employee e,SkillType skill) => WorkplaceForecast(e,WorkRoleFor(skill));
    internal double WorkplacePlanningRate(Employee e) => WorkplaceCurrent(e,WorkRole.Planning) * StaffWorkHoursToday(e, BusinessDay);
    internal double WorkplaceResearchRate(Employee e) => WorkplaceForecast(e,WorkRole.Research);
    private double WorkCommunication(WorkplaceAssignment a,WorkplaceComputer device) {
        if(!a.Home && !a.Occupied.HasValue) return a.LegacyUnseated?1:0;
        double link=TeamWorkplaceLink(a);
        if(!a.Home)return link;
        if (!_workplace.AllowHome || device is not { Portable: true, Working: true } || !TryHomeNetworkRate(a.Network, out double network)) return 0;
        return link*network*(a.Team==null || !_workTeamSites.TryGetValue(a.Team,out var group) || group.Values.Sum()<=1?1:WorkRules.Value.HomeCommunication);
    }
    private static double WorkDeviceRate(WorkplaceComputer d,WorkRole role) => d==null ? WorkRules.Value.NeutralDevice : !d.Working ? 0 : role switch {
        WorkRole.Art=>d.Art,WorkRole.Audio=>d.Audio,WorkRole.Planning=>d.Planning,WorkRole.Research=>d.Research,_=>d.Program };
    private double WorkplaceCurrent(Employee e,WorkRole role) {
        if(e==null || _workplace?.People.GetValueOrDefault(e.Id) is not {} a || _loadingWorkplace)return 1;
        if(IsConstructionPaidRest(e.Id))return 0;
        if (OfficePosting(e.Id) is {} posting) return OfficeWorkRate(e.Id, a, posting);
        if(a.LegacyUnseated && !a.Home && a.Occupied==null)return 1;
        var d=ActiveWorkComputer(e.Id,a);return WorkCommunication(a,d)*WorkDeviceRate(d,role);
    }
    private double WorkplaceForecast(Employee e,WorkRole role) {
        if (e == null) return 1;
        double current = WorkplaceCurrent(e, role);
        if (_workplace?.People.GetValueOrDefault(e.Id)?.Service is not { } s || s.Days <= 0)
            return current * StaffWorkHoursShare(e);
        if (_closingMonth && s.Month == GameMonth - 1) return s.Totals[(int)role] / s.Days;
        if (s.Month != GameMonth) return current * StaffWorkHoursShare(e);
        int future = Math.Max(0, _calendar.Start(GameMonth + 1) - s.Through);
        float hours = StaffWorkHoursShare(e.NoOvertimeThroughDay, s.Through + 1, future, StaffOnCrunch(e));
        return (s.Totals[(int)role] + current * future * hours) / (s.Days + future);
    }

    private sealed record ConstructionRestRules(double ConstructionRestMonthlySatisfactionLoss = 1);
    private static readonly Lazy<ConstructionRestRules> ConstructionRestPolicy = new(() =>
        System.Text.Json.JsonSerializer.Deserialize<ConstructionRestRules>(FileAccess.GetFileAsString("res://scripts/workplace_rules.json")) ?? new());

    private void RecordWorkplaceServiceDay(int day) {
        if(_workplace==null || _loadingWorkplace || day<=0)return;
        int month=_calendar.MonthOf(day);
        var liftWaits = EstimateWorkplaceLiftWaits();
        var traffic = CampusPackageERules.Current?.Traffic;
        int monthDays = _calendar.Start(month + 1) - _calendar.Start(month);
        foreach(var e in _empMgr.Employees) {
            if(!_workplace.People.TryGetValue(e.Id,out var a))continue;
            bool paidRest=IsConstructionPaidRest(e.Id);
            if(!paidRest && !AtWork(e))continue;
            var s=a.Service;if(s==null || s.Month!=month)a.Service=s=new(){Month=month};
            if(s.Through>=day)continue;
            if(paidRest) {
                var loss=ConstructionRestPolicy.Value.ConstructionRestMonthlySatisfactionLoss;
                e.Satisfaction=Math.Max(0,e.Satisfaction-(float)(Math.Max(0,loss)/Math.Max(1,monthDays)));
                // Count the unavailable day as zero output in the month's workplace rate.
                s.Days++;s.Through=day;
                continue;
            }
            if (!e.IsFounder && !a.Home && a.Occupied is { Floor: < 0 } seat && traffic != null &&
                liftWaits.TryGetValue(new(seat.Floor, seat.Room, 0), out var wait))
                e.Satisfaction = Math.Max(0, e.Satisfaction - (float)CampusLiftTraffic.DailyLoss(traffic, wait.Seconds, monthDays));
            var posting = OfficePosting(e.Id);
            var device=posting == null ? ActiveWorkComputer(e.Id,a) : null;
            double link=posting == null ? WorkCommunication(a,device) : OfficeWorkRate(e.Id,a,posting);
            bool legacy=a.LegacyUnseated && a.Occupied==null && !a.Home;
            float hours = StaffWorkHoursToday(e, day);
            for(int role=0;role<s.Totals.Length;role++)s.Totals[role]+=hours*(posting != null ? link : legacy?1:link*WorkDeviceRate(device,(WorkRole)role));
            s.Days++;s.Through=day;
        }
    }
    private double WorkplaceResearchFactor() {
        var lead=_empMgr.Employees.Where(LeadershipPresent).Select(e=>(Rate:WorkplaceResearchRate(e),Weight:LeadershipResearchShare(e))).Where(x=>x.Weight>0).ToArray();
        return lead.Length==0?1:lead.Sum(x=>x.Rate*x.Weight)/lead.Sum(x=>(double)x.Weight);
    }
}
