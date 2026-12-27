using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private enum ConstructionPlacement { SameSite, OtherSite, Home, PaidRest }
    private sealed record ConstructionWorker(Employee Employee, WorkplaceAssignment Assignment,
        ConstructionPlacement Placement, WorkplaceSeat? Destination = null);

    private Func<WorkplaceSeat,bool> ConstructionSeatRemains(CampusTitle site, CampusBuildFacts proposal,
        IReadOnlySet<int> buildings, IReadOnlySet<int> rooms)
    {
        var levels=proposal.Floors.Where(f=>buildings.Contains(f.Building)).Select(f=>f.Id).ToHashSet();
        var closed=proposal.Rooms.Where(r=>rooms.Contains(r.Id) || levels.Contains(r.Level))
            .Select(r=>r.Id).Concat(site.SealedRooms()).ToHashSet();
        var reachable=CampusEgress.Reachable(proposal,site.PrivateLevels(),closed);
        var usable=proposal.Rooms.Where(r=>r.Use=="Office" && !site.PrivateRoom(r) && reachable.Contains(r.Id))
            .ToDictionary(r=>r.Id,r=>r.Capacity);
        return seat=>seat.Floor!=-site.Id || usable.GetValueOrDefault(seat.Room)>=seat.Number;
    }

    private List<ConstructionWorker> PlanConstructionStaffing(CampusTitle site, Func<WorkplaceSeat,bool> remains)
    {
        var result=new List<ConstructionWorker>();
        if(_workplace==null || _loadingWorkplace || _empMgr==null) return result;
        int campus=-site.Id;
        var spare=_workSeats.Where(p=>p.Value.Owner==site.Division && remains(p.Key) && !_workOccupants.ContainsKey(p.Key))
            .OrderBy(p=>p.Key.Floor).ThenBy(p=>p.Key.Room).ThenBy(p=>p.Key.Number)
            .GroupBy(p=>p.Value.Campus).ToDictionary(g=>g.Key,g=>new Queue<WorkplaceSeat>(g.Select(p=>p.Key)));
        foreach(var (id,queue) in spare)
        {
            int count=Math.Max(0,queue.Count-WorkplaceDivisionCount(id));
            spare[id]=new Queue<WorkplaceSeat>(queue.Take(count));
        }
        var alternatives=spare.Keys.Where(id=>id!=campus).OrderByDescending(id=>WorkRegion(id)==site.Region).ThenBy(id=>id).ToArray();
        foreach(var employee in _empMgr.Employees.OrderBy(e=>e.Id))
        {
            if(!_workplace.People.TryGetValue(employee.Id,out var a) || a.Home || a.Campus!=campus ||
                a.Occupied is not {} seat || remains(seat)) continue;
            if(spare.TryGetValue(campus,out var here) && here.TryDequeue(out var same))
                result.Add(new(employee,a,ConstructionPlacement.SameSite,same));
            else if(alternatives.FirstOrDefault(id=>spare[id].Count>0) is int other && other!=0)
                result.Add(new(employee,a,ConstructionPlacement.OtherSite,spare[other].Dequeue()));
            else
                result.Add(new(employee,a,CanConstructionWorkFromHome(employee,a) ? ConstructionPlacement.Home : ConstructionPlacement.PaidRest));
        }
        return result;
    }

    private string ConstructionStaffingPreview(CampusTitle site, CampusBuildPlan expected, CampusBuildPlan draft)
    {
        var facts=CampusConstructionProjection.Compile(draft,site.Boundary,BuildRules,CR,WorldTechnology.IsAvailable,out _,expected);
        var (buildings,rooms)=CampusConstructionJob.Scope(expected,draft);
        var plan=PlanConstructionStaffing(site,ConstructionSeatRemains(site,facts,buildings,rooms));
        return Loc.TrF("campus_build.staffing_preview",plan.Count,
            plan.Count(p=>p.Placement==ConstructionPlacement.SameSite),plan.Count(p=>p.Placement==ConstructionPlacement.OtherSite),
            plan.Count(p=>p.Placement==ConstructionPlacement.Home),plan.Count(p=>p.Placement==ConstructionPlacement.PaidRest));
    }

    internal bool IsConstructionPaidRest(int employee) => HasIndustryCampaign &&
        Estate.Construction?.Titles.Any(s=>s.Work>0 && s.Job?.PaidRestWorkers?.Contains(employee)==true)==true;
}
