using System;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    partial void ReadClimateAttendance(int day, Dictionary<int,ClimateSeat> named, Dictionary<(ClimateSeat Seat,string Owner),int> groups, ref bool authoritative)
    {
        if (_workplace == null || _loadingWorkplace) return;
        SyncWorkplaceDay();
        authoritative = true;
        foreach (var employee in _empMgr.Employees)
            if (WorkplaceAttendance(employee) is {} seat && _workSeats.TryGetValue(seat,out var location))
                named[employee.Id] = new(seat.Floor,location.Installation);
        // Split each division over the site's remaining seats in the same order as §11's room census.
        var quotas = Empire.Divisions.SelectMany(d => WorkplaceDivisionSplit(d).Select(a => (a.Site,Owner:CampusOwner(d),a.Count))).ToLookup(x=>x.Site);
        foreach (var campus in _workSeats.GroupBy(kv=>kv.Value.Campus))
        {
            var buckets = campus.GroupBy(kv=>(kv.Key.Floor,kv.Key.Room)).Select(g=> (Seat:new ClimateSeat(g.Key.Floor,g.First().Value.Installation),Count:WorkplaceRoomStaff(g.Key.Floor,g.Key.Room))).Where(x=>x.Count>0).ToArray();
            int i=0, reserved=0;
            foreach (var cohort in quotas[campus.Key].OrderBy(x=>x.Owner,StringComparer.Ordinal))
            {
                int remaining=cohort.Count;
                while (remaining>0 && i<buckets.Length)
                {
                    int placed=Math.Min(remaining,buckets[i].Count-reserved);
                    groups[(buckets[i].Seat,cohort.Owner)] = placed;
                    reserved+=placed; remaining-=placed;
                    if (reserved==buckets[i].Count) { i++; reserved=0; }
                }
            }
        }
    }
}
