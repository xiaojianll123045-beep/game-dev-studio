using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record CampusLiftTrafficRules(double PeakSeconds, double PeakArrivalShare, double PassengerMassKg,
    double LoadingShare, double StopSeconds, double TransferSecondsPerPassenger, double LongWaitSeconds,
    double MonthlyLossAtDoubleThreshold);
internal sealed record CampusLiftCar(CampusLift Model, IReadOnlySet<int> Stops);
internal sealed record CampusLiftWait(double Seconds, int Staff);

internal static class CampusLiftTraffic
{
    internal static Dictionary<int, CampusLiftWait> Calculate(CampusLiftTrafficRules rules,
        IReadOnlyDictionary<int, int> population, IReadOnlyDictionary<int, double> elevations, IEnumerable<CampusLiftCar> cars)
    {
        var flows = new Dictionary<int, (double Dispatches, double Seats)>();
        const int entry = 0;
        var covered = new HashSet<int>();
        foreach (var car in cars)
        {
            if (!CampusLiftCoverage.IsPassengerCar(car.Model) || car.Model.RatedKg < rules.PassengerMassKg) continue;
            var stops = CampusLiftCoverage.ServiceStops(car, elevations);
            covered.UnionWith(stops);
            if (stops.Length < 2) continue;
            // A zoned car's wait is measured from its landing nearest the entrance.
            int landing = stops.MinBy(stop => Math.Abs(elevations[stop]));
            var destinations = stops.Where(stop => stop != landing && stop != entry && population.GetValueOrDefault(stop) > 0).ToArray();
            if (destinations.Length == 0) continue;
            double buildingStaff = destinations.Sum(stop => (double)population[stop]);
            int capacity = Math.Max(1, (int)Math.Floor(rules.LoadingShare * Math.Min(car.Model.Persons,
                Math.Floor(car.Model.RatedKg / rules.PassengerMassKg))));
            double expectedStops = 0;
            foreach (int stop in destinations)
                expectedStops += 1 - Math.Pow(1 - population[stop] / buildingStaff, capacity);
            double expectedHighest = 0, cumulative = 0, prior = 0;
            foreach (var group in destinations.GroupBy(stop => Math.Abs(elevations[stop] - elevations[landing])).OrderBy(group => group.Key))
            {
                expectedHighest += (group.Key - prior) * (1 - Math.Pow(cumulative, capacity));
                cumulative = Math.Min(1, cumulative + group.Sum(stop => population[stop]) / buildingStaff);
                prior = group.Key;
            }
            double roundTrip = 2 * expectedHighest / car.Model.SpeedMps + (expectedStops + 1) * rules.StopSeconds +
                2 * capacity * rules.TransferSecondsPerPassenger;
            foreach (int stop in destinations)
            {
                var previous = flows.GetValueOrDefault(stop);
                double share = population[stop] / buildingStaff;
                flows[stop] = (previous.Dispatches + 1 / roundTrip, previous.Seats + capacity * share / roundTrip);
            }
        }
        var result = new Dictionary<int, CampusLiftWait>();
        foreach (var (stop, flow) in flows)
        {
            double demand = population[stop] * rules.PeakArrivalShare / rules.PeakSeconds;
            double overflow = Math.Max(0, demand / flow.Seats - 1) * rules.PeakSeconds / 2;
            result[stop] = new(0.5 / flow.Dispatches + overflow, population[stop]);
        }
        foreach (var (stop, staff) in population)
            if (stop != entry && staff > 0 && elevations.ContainsKey(stop) && !covered.Contains(stop))
                result[stop] = new(double.PositiveInfinity, staff);
        return result;
    }

    internal static double DailyLoss(CampusLiftTrafficRules rules, double wait, int days) =>
        Math.Clamp(wait / rules.LongWaitSeconds - 1, 0, 1) * rules.MonthlyLossAtDoubleThreshold / days;
}

public partial class GameManager
{
    private Dictionary<(int Floor, int Room), int> CampusLiftAttendance() => _empMgr.Employees
        .Select(e => WorkplaceAttendance(e)).OfType<WorkplaceSeat>().Where(s => s.Floor < 0)
        .GroupBy(s => (s.Floor, s.Room)).ToDictionary(group => group.Key, group => group.Count());

    private Dictionary<int, CampusLiftWait> EstimateBuildingLiftWaits(CampusTitle site, CampusBuildPlan plan, int building,
        IReadOnlyDictionary<(int Floor, int Room), int> present)
    {
        // The building owner supplies the vertical transport for a leased fit-out.
        if (plan.HostLease != null) return [];
        var floors = plan.Levels.Where(f => f.Building == building).ToDictionary(f => f.Id);
        var rooms = plan.Spaces.Where(r => floors.ContainsKey(r.Level)).ToDictionary(r => r.Id);
        var heights = floors.Values.GroupBy(l => l.Storey).Where(group => group.Count() == 1).ToDictionary(g => g.Key,
            g => floors.Values
            .Where(f => f.Storey >= Math.Min(0, g.Key) && f.Storey < Math.Max(0, g.Key))
            .OrderBy(f => f.Storey).Sum(f => f.Height) * Math.Sign(g.Key));
        var occupancy = rooms.Values.GroupBy(r => floors[r.Level].Storey).ToDictionary(g => g.Key,
            g => g.Sum(r => present.GetValueOrDefault((-site.Id, r.Id)) + WorkplaceRoomStaff(-site.Id, r.Id)));
        var models = BuildRules.Lifts.Where(CampusLiftCoverage.IsPassengerCar).ToDictionary(l => l.Id);
        var cars = plan.Openings.Where(e => rooms.ContainsKey(e.From) && rooms.ContainsKey(e.To) && models.ContainsKey(e.Kind))
            .GroupBy(e => e.ShaftId > 0 ? e.ShaftId : -e.Id).Select(group => new CampusLiftCar(
                models[group.First().Kind], group.SelectMany(e => new[] {
                    floors[rooms[e.From].Level].Storey, floors[rooms[e.To].Level].Storey }).ToHashSet()));
        return CampusLiftTraffic.Calculate(CampusPackageERules.Current.Traffic, occupancy, heights, cars);
    }

    private static string CampusLiftWaitText(CampusLiftTrafficRules rules, double seconds) =>
        double.IsPositiveInfinity(seconds) ? Loc.Tr("campus_edit.lift_missing_service") :
        Loc.TrF(seconds > rules.LongWaitSeconds ? "campus_edit.lift_wait_warning" : "campus_edit.lift_wait", seconds);

    private Dictionary<WorkplaceSeat, CampusLiftWait> EstimateWorkplaceLiftWaits()
    {
        var waits = new Dictionary<WorkplaceSeat, CampusLiftWait>();
        if (!HasIndustryCampaign) return waits;
        var present = CampusLiftAttendance();
        if (present.Count == 0) return waits;
        foreach (var site in Estate.Sites().Where(s => s.Available))
        {
            var usable = site.Facts.Rooms.Where(site.Usable).Select(r => r.Id).ToHashSet();
            var plan = site.Layout;
            var floors = plan.Levels.ToDictionary(l => l.Id);
            foreach (var building in plan.Spaces.Where(r => usable.Contains(r.Id)).GroupBy(r => floors[r.Level].Building))
            {
                var estimate = EstimateBuildingLiftWaits(site, plan, building.Key, present);
                foreach (var room in building)
                    if (estimate.TryGetValue(floors[room.Level].Storey, out var wait)) waits[new(-site.Id, room.Id, 0)] = wait;
            }
        }
        return waits;
    }
}
