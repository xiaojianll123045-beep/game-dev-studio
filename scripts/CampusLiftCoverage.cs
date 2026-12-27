using System;
using System.Collections.Generic;
using System.Linq;

internal static class CampusLiftCoverage
{
    internal static bool CanServe(CampusLift model, int stops, double travel) =>
        stops >= 2 && stops <= model.MaxStops && double.IsFinite(travel) && travel >= 0 &&
        (model.MaxTravelM <= 0 || travel <= model.MaxTravelM);

    internal static bool IsPassengerCar(CampusLift model) =>
        !model.OneWay && model.Persons > 0 && model.SpeedMps > 0;

    internal static int[] ServiceStops(CampusLiftCar car, IReadOnlyDictionary<int, double> elevations)
    {
        var requested = car.Stops.Where(elevations.ContainsKey).Order().ToArray();
        if (requested.Length < 2) return [];
        // Keep the entrance first when interpreting an oversized shaft from an older plan.
        // A through shaft can span intermediate floors without opening at them (express service).
        int anchor = Array.IndexOf(requested, 0);
        if (anchor < 0) anchor = 0;
        int low = anchor, high = anchor;
        foreach (int i in Enumerable.Range(0, requested.Length).Where(i => i != anchor)
                     .OrderBy(i => Math.Abs(elevations[requested[i]] - elevations[requested[anchor]])))
        {
            if (i != low - 1 && i != high + 1) continue;
            int nextLow = Math.Min(low, i), nextHigh = Math.Max(high, i);
            int bottom = requested[nextLow], top = requested[nextHigh];
            double travel = elevations[top] - elevations[bottom];
            if (!CanServe(car.Model, nextHigh - nextLow + 1, travel) ||
                elevations.Keys.Count(f => f >= bottom && f <= top) != (long)top - bottom + 1) continue;
            low = nextLow;
            high = nextHigh;
        }
        return high > low ? requested[low..(high + 1)] : [];
    }
}
