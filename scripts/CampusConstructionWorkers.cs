using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private void MoveConstructionWorkers(CampusTitle site,CampusBuildFacts proposal,CampusConstructionJob job)
    {
        if(_workplace==null || _loadingWorkplace)return;
        var remains=ConstructionSeatRemains(site,proposal,job.Buildings,job.Rooms);
        var availableWorkSeats=_workSeats.Keys.Where(k=>!remains(k)).ToArray();
        foreach(var move in PlanConstructionStaffing(site,remains)) {
            var employee=move.Employee;
            var assignment=move.Assignment;
            if(move.Destination is {} seat) {
                assignment.Campus=_workSeats[seat].Campus;
                assignment.Occupied=assignment.Preferred=seat;
            } else if(move.Placement==ConstructionPlacement.Home && WorkplaceToggleHome(employee,true,refresh:false)) {
                job.HomeWorkers.Add(employee.Id);
            } else {
                assignment.Occupied=null;
                job.PaidRestWorkers.Add(employee.Id);
            }
            assignment.LegacyUnseated=false;
            assignment.EffectiveMonth=GameMonth;
        }
        if(_computers==null)return;
        foreach(var seat in availableWorkSeats) {
            string socket=WorkplaceSocket(seat);
            if(socket==null || !Computers.Seats.TryGetValue(socket,out var installed) || (installed.Active??installed.Next) is not {} asset)continue;
            string storage="work-store/"+asset.Id;
            if(Computers.Seats.ContainsKey(storage))continue;
            Computers.Seats.Remove(socket);
            Computers.Seats.Add(storage,installed);
            job.StoredComputers.Add(socket,storage);
        }
    }

    private void RestoreConstructionOccupants(CampusTitle site,CampusConstructionJob job)
    {
        if(job==null || job.StoredComputers.Count==0 && job.HomeWorkers.Count==0 && (job.PaidRestWorkers?.Count??0)==0)return;
        SyncConstructionFloors(site);
        RefreshWorkplaceRoster();
        if(_computers!=null) {
            var actual=site.Facts.Rooms.Where(r=>r.Use=="Office").ToDictionary(r=>r.Id,r=>r.Capacity);
            var available=_workSeats.Keys.Where(k=>k.Floor==-site.Id).Select(k=>WorkplaceSocket(k)).ToHashSet();
            foreach(var (socket,storage) in job.StoredComputers) {
                if(!Computers.Seats.TryGetValue(storage,out var device))continue;
                var parts=socket.Split('/');
                if(available.Contains(socket) && !HasInstalledComputer(socket)) {
                    Computers.Seats.Remove(storage);
                    Computers.Seats[socket]=device;
                } else if(!actual.TryGetValue(int.Parse(parts[2]),out int capacity) || int.Parse(parts[3])>capacity) {
                    RetireRemovedComputer(device.Active);
                    RetireRemovedComputer(device.Next);
                    Computers.Seats.Remove(storage);
                }
            }
        }
        if(_workplace==null || _loadingWorkplace)return;
        foreach(var employee in _empMgr.Employees.Where(e=>job.HomeWorkers.Contains(e.Id)))
            if(_workplace.People.TryGetValue(employee.Id,out var assignment) && assignment.Campus==-site.Id && assignment.Home)
                WorkplaceToggleHome(employee,false);
    }

    private void RemapConstructionOccupants(int from,int to,IReadOnlySet<int> rooms,int offset)
    {
        if(_computers!=null) {
            string oldPrefix=$"site/{from}/";
            foreach(var (key,socket) in Computers.Seats.Where(p=>p.Key.StartsWith(oldPrefix,StringComparison.Ordinal)).ToArray()) {
                var fields=key.Split('/');
                if(fields.Length!=4 || !int.TryParse(fields[2],out int room) || !rooms.Contains(room))continue;
                Computers.Seats.Remove(key);
                Computers.Seats.Add($"site/{to}/{room+offset}/{fields[3]}",socket);
            }
        }
        if(_workplace==null)return;
        WorkplaceSeat? Translate(WorkplaceSeat? seat) => seat is {} key && key.Floor==-from && rooms.Contains(key.Room)
            ? new WorkplaceSeat(-to,key.Room+offset,key.Number) : seat;
        foreach(var assignment in _workplace.People.Values) {
            var next=Translate(assignment.Occupied);
            var preferred=Translate(assignment.Preferred);
            if(next!=assignment.Occupied || preferred!=assignment.Preferred)assignment.Campus=-to;
            assignment.Occupied=next;
            assignment.Preferred=preferred;
        }
    }
}
