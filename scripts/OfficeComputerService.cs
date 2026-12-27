using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private double RepairPrice(ComputerAsset a) => a==null || !a.Broken || a.Source=="lease" || GameMonth<a.WarrantyUntil ? 0 : Math.Ceiling(a.Retail*PC.RepairRate*WorkplaceCompanyRepairShare(a.Owner.HasValue));
    private ComputerAsset[] RepairTargets(string seat)
    {
        var s=Computers.Seats.GetValueOrDefault(seat);
        if(s?.SwitchMonth!=null || s?.Active is not {} a || a.Owner!=null) return [];
        return new[]{a,Computers.Hosts.GetValueOrDefault(a.Host)}.Where(x=>x?.Broken==true && !x.Disposed).ToArray();
    }
    private ComputerAsset[] BatchRepairTargets(IEnumerable<string> seats) => seats
        .SelectMany(RepairTargets).DistinctBy(asset => asset.Id).OrderBy(asset => asset.Id).ToArray();

    private bool RepairComputer(string seat) => RepairComputerAssets(BatchRepairTargets([seat]));

    private bool RepairComputerAssets(ComputerAsset[] damaged)
    {
        double charge = damaged.Sum(RepairPrice);
        if (damaged.Length == 0 || !_res.CanSpendExactMoney(charge) ||
            !_res.SpendMoney((float)charge, "maintenance", null, "computer.repair")) return false;
        RecordComputerRepairInvoices(damaged, charge);
        foreach(var a in damaged) { a.Broken=false; a.DueFailure=false; a.InsuranceFailure=null; }
        if (_studioSeatModules.Count > 0) RefreshWorkplaceRoster();
        return true;
    }
    // Personnel owns consent and employee IDs. The loan of a personal device carries no corporate basis or repair bill.
    internal bool SetApprovedPersonalComputer(int employee,OfficeComputerBuild build)
    {
        if(_workplace?.People.GetValueOrDefault(employee) is {} assignment) {
            var person=_empMgr.Employees.Find(e=>e.Id==employee);if(person==null)return false;
            if(build==null)return RefusePersonalComputer(person);
            if(assignment.Approved || !PC.Valid(build,WorldTechnology.IsAvailable) || build.Model is "terminal" or "rack")return false;
            var device = InstallPersonalWorkComputer(employee, assignment, build);
            if (device == null) return false;
            CompletePersonalApproval(assignment, device);
            return true;
        }
        string key=ComputerSeatFor(employee);
        if(key==null) return false;
        if(!Computers.Seats.TryGetValue(key,out var socket)) Computers.Seats[key]=socket=new();
        if(socket.SwitchMonth.HasValue) return false;
        if(build==null) {
            if(socket.Active?.Owner!=employee) return false;
            socket.SwitchMonth=GameMonth+1; return true;
        }
        if(!PC.Valid(build,WorldTechnology.IsAvailable) || build.Model=="terminal" || socket.Active?.Owner is int other && other!=employee) return false;
        if(socket.Active!=null && socket.Active.Owner==null && !CommitComputers(PlanComputers([key],null,0))) return false;
        var o=Assembly(build) with {Source="personal"};
        socket.Next=MakeAsset(o,0,employee,0); socket.SwitchMonth=GameMonth+1; return true;
    }
    internal bool PersonalComputerRepaired(int employee)
    {
        var a = InstalledComputer(ComputerSeatFor(employee));
        if(a?.Owner!=employee || !a.Broken) return false;
        a.Broken=false; a.DueFailure=false; a.PersonalRepairDue=null;
        ReturnPersonalRepairSpare(employee);
        return true;
    }
    internal bool EmployeeHasPortableComputer(int employee) => CurrentComputer(ComputerSeatFor(employee)) is {} a &&
        (!a.Owner.HasValue || a.Owner==employee) && Running(a) && PC.Model(a.Build.Model)?.Portable==true;
    internal double OfficeComputerPower()
    {
        var onsiteLoans = Computers.BorrowedForPersonalRepair.Where(id =>
            _workplace?.People.GetValueOrDefault(id) is { Approved: true, Home: false, Occupied: not null })
            .Select(id => CurrentComputer(MobileSocket(id)));
        return Computers.Seats.Where(p => !WorkplaceVirtualSocket(p.Key) ||
            p.Value.Active?.Owner is int owner && _workplace?.People.GetValueOrDefault(owner) is { Approved: true, Home: false, Occupied: not null })
            .Select(p => p.Value.Active).Concat(onsiteLoans).Concat(Computers.Hosts.Values).Where(Running).Sum(a => a.Watts);
    }
    private string SeatRole(string id)
    {
        var e=_empMgr.Employees.FirstOrDefault(e=>ComputerSeatFor(e.Id)==id);
        if(e==null) return "program";
        if(_teamMgr.TeamOf(e)?.Planner==e) return "planning";
        if(_teamMgr.TeamOf(e)?.Task==TeamTask.ResearchTech) return "research";
        return ComputerRole(Enum.GetValues<SkillType>().OrderByDescending(e.GetSkillLevel).First());
    }
    private double ResearchComputerFactor()
    {
        var leads=_empMgr.Employees.Where(LeadershipPresent).Select(e=>(Weight:LeadershipResearchShare(e),Efficiency:OfficeComputerFactor(e,"research"))).Where(x=>x.Weight>0).ToArray();
        return leads.Length==0 ? 1 : leads.Sum(x=>x.Weight*x.Efficiency)/leads.Sum(x=>(double)x.Weight);
    }
    private void RetireRemovedComputer(ComputerAsset a)
    {
        if(a==null || a.Disposed) return;
        if(a.CapitalId!=0) SellCapitalEquipment(a.CapitalId,(float)Residual(a),"office_resale",null,null);
        else if(Residual(a)>0) _res.EarnMoney((float)Residual(a),"office_resale");
        a.Disposed=true;
    }
    private void CloseOfficeComputers()
    {
        if(_computers==null || Computers.LastClose>=GameMonth) return;
        var seats=OfficeSeats().ToArray(); IndexComputerSeats(seats);
        var live=seats.Select(s=>s.Id).ToHashSet(StringComparer.Ordinal);
        foreach(var (id,s) in Computers.Seats.ToArray()) {
            if(!live.Contains(id) && !WorkplaceVirtualSocket(id)) { RetireRemovedComputer(s.Active); RetireRemovedComputer(s.Next); Computers.Seats.Remove(id); continue; }
            if(s.SwitchMonth<=GameMonth) { s.Active=s.Next; s.Next=null; s.SwitchMonth=null; }
            var a=s.Active;
            if(a?.Owner is int owner && ComputerSeatFor(owner)!=id && id!=PersonalSocket(owner) && !WorkplaceStorage(id)) { s.Active=null; continue; }
            if(a?.Source!="lease" || GameMonth<=a.Month+1) continue;
            if(!_res.SpendMoney((float)a.Rent,"rent")) { s.Active=null; continue; }
            if(GameMonth>=a.LeaseUntil) {
                var quote=Assembly(a.Build) with {Source="lease", Price=a.Rent};
                s.Active=MakeAsset(quote,0,null,0) with {Month=GameMonth-1,LeaseUntil=GameMonth+PC.LeaseTerm};
            }
        }
        var hosts=Computers.Seats.Values.Where(s=>s.Active!=null).Select(s=>s.Active.Host).ToHashSet();
        foreach(var (id,h) in Computers.Hosts.ToArray()) if(!hosts.Contains(id)) { RetireRemovedComputer(h); Computers.Hosts.Remove(id); }
        var stream=Computers.FaultStream.Get("office-computer-failures");
        var temperatures = ComputerRoomTemperatures();
        var autoRepairs = Computers.AutoRepair ? BatchRepairTargets(seats.Select(seat => seat.Id)
            .Concat(Computers.Seats.Keys.Where(key => key.StartsWith("work-home/", StringComparison.Ordinal)))) : [];
        // A previously approved device can be in use at a desk or at home. Pending equipment and spares stay out of service.
        var inService = Computers.Seats.Where(pair => !WorkplaceStorage(pair.Key) && pair.Value.Active is { Disposed: false } asset &&
            (asset.Owner is not int owner || pair.Key != PersonalSocket(owner) || !WorkplaceCompanyProvision(owner)));
        foreach (var asset in inService.Select(pair => pair.Value.Active).Concat(Computers.Hosts.Values).OrderBy(asset => asset.Id)) {
            if (!asset.Broken) asset.ServiceMonths = Math.Max(0, asset.ServiceMonths.HasValue ? asset.ServiceMonths.Value + 1 : GameMonth - asset.Month);
            if (asset.DueFailure) { ConfirmComputerInsuredLoss(asset); asset.Broken = true; }
            asset.DueFailure = !asset.Broken && stream.NextDouble() < ComputerFailureRisk(asset, temperatures);
            if (asset.DueFailure) LockComputerInsurance(asset);
        }
        SettlePersonalComputerRepairs();
        if (autoRepairs.Length > 0) RepairComputerAssets(autoRepairs);
        RequestEmployeeComputers();
        Computers.LastClose=GameMonth;
        if (_studioSeatModules.Count > 0) RefreshWorkplaceRoster();
        var policy = Computers.Policy;
        if (!policy.Enabled || OwnsAutomationComputerPolicy) return;
        var managed = HasIndustryCampaign
            ? Estate.Sites().Where(site => site.Tier == (int)CampusTier.AUTO_ARCHITECT).ToDictionary(site => -site.Id)
            : new Dictionary<int, CampusTitle>();
        foreach (var seat in seats.OrderBy(seat => seat.Id, StringComparer.Ordinal)) {
            if (!WorkplaceAutoEquip(seat)) continue;
            var site = managed.GetValueOrDefault(seat.Floor);
            if (site != null && (!site.Available || !site.Management.Computers)) continue;
            var asset = CurrentComputer(seat.Id);
            if (asset?.Owner != null || asset == null && Automation.BuildEnabled &&
                _workSeats.Keys.Any(key => WorkplaceSocket(key) == seat.Id)) continue;
            string role = SeatRole(seat.Id);
            string model = policy.RoleModels.GetValueOrDefault(role);
            bool due = asset == null || GameMonth - asset.Month >= policy.Interval;
            int roleIndex = Array.IndexOf(PC.Roles, role);
            double? minimum = site == null ? null : OfficeComputerStandard(model, roleIndex);
            bool belowStandard = asset != null && minimum.HasValue && asset.Work[roleIndex] < minimum.Value;
            double? performance = asset == null ? null : asset.RelativePerformance ?? PC.LegacyRelativePerformance(asset.Performance);
            bool belowThreshold = performance < policy.MinimumPerformance;
            if (!due && !belowThreshold && (site == null || Running(asset) && !belowStandard)) continue;
            var order = BestComputerOrder([seat.Id], role, policy.Ceiling, model, policy,
                offer => (!belowThreshold || PC.RelativePerformance(offer.Build, offer.Quote.Performance) > performance) &&
                    (!minimum.HasValue || PC.Work(offer.Build, offer.Quote.Performance)[roleIndex] >= minimum.Value),
                cashCeiling: site == null ? double.MaxValue : RemainingManagedComputerBudget(site));
            if (order != null && CommitComputers(order, out double paid) && site != null)
                RecordCampusManagementPayment(site.Id, CampusManagedRule.Computers, paid);
        }
    }

    private double? OfficeComputerStandard(string targetModel, int roleIndex)
    {
        if (targetModel == null || PC.Model(targetModel) is not { } model || !WorldTechnology.IsAvailable(model.Tech)) return null;
        var build = NewOfficeBuild(targetModel);
        if (!PC.Valid(build, WorldTechnology.IsAvailable)) return null;
        return PC.Work(build, Assembly(build).Quote.Performance)[roleIndex];
    }
}
