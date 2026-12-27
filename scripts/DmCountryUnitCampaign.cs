using System;
using System.Collections.Generic;
using System.Linq;

public static partial class DmCountryUnits
{
    internal static DmCountryUnitState FreezeCohorts(DmCountryUnitState previous, DmCohortState cohorts, int month, int year)
    {
        if (previous?.Month == month) return previous;

        var groupsByEconomy = cohorts.Groups.ToLookup(CohortEconomy, StringComparer.Ordinal);
        var layers = groupsByEconomy.SelectMany(groups => groups.SelectMany(group =>
            group.Layers.Select(layer => (Economy: groups.Key, Layer: layer)))).ToArray();
        var frames = EconomyData.All.Select(economy =>
        {
            var groups = groupsByEconomy[economy.Code];
            long represented = groups.Sum(group => group.Count);
            if (groups.Any() && groups.All(group => group.HardConstraintId is OpeningPopulation or SimulatedPopulation))
                return new DmCountryPopulationFrame(economy.Code, represented, "opening-simulated-cohorts");
            long population = EconomyData.Get(economy.Code, year).Population;
            return population < represented
                ? new DmCountryPopulationFrame(economy.Code, null, "country-census-unmatched")
                : new DmCountryPopulationFrame(economy.Code, population, economy.Estimated ? "atlas-census-estimate" : "country-census");
        });

        var evidence = layers.SelectMany(row => Households(row.Layer).Select(span =>
            new DmCountryPopulationEvidence(row.Economy, span, ComputerAccess(row.Layer))));
        var next = Freeze(previous, month, frames, evidence);
        foreach (var (_, layer) in layers)
            if (layer.HouseholdSpans.Count == 0) layer.HouseholdSpans.Add(new(layer.Id, 0, layer.Count));
        return next;
    }

    internal static void AppendCohortRuns(DmCountryUnitState state, DmCohortGroup group, DmCohortLayer layer, List<DmCountryCohortRun> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        string economy = CohortEconomy(group);
        if (economy == null || state == null) return;
        foreach (var span in Households(layer))
        {
            if (!state.CohortsBySource.TryGetValue(span.SourceId, out var intervals)) continue;
            int low = 0;
            int high = intervals.Count;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (intervals[middle].Households.End <= span.Start) low = middle + 1;
                else high = middle;
            }
            for (int i = low; i < intervals.Count && intervals[i].Households.Start < span.End; i++)
            {
                var run = intervals[i];
                if (run.EconomyId != economy) continue;
                long start = Math.Max(span.Start, run.Households.Start);
                long end = Math.Min(span.End, run.Households.End);
                output.Add(run with
                {
                    Households = new(span.SourceId, start, end - start),
                    RankStart = checked(run.RankStart + (start - run.Households.Start)),
                    UnitSize = state.Economies[run.EconomyId].PhysicalSize(run.Access)
                });
            }
        }
    }

    internal static IEnumerable<DmCountryCohortRun> CohortRuns(DmCountryUnitState state, DmCohortGroup group, DmCohortLayer layer)
    {
        var output = new List<DmCountryCohortRun>();
        AppendCohortRuns(state, group, layer, output);
        return output;
    }
}

public partial class GameManager
{
    private void OpenDmCountryUnits()
    {
        if (DynamicMarketMonth is not { } active) return;
        DynamicMarket.CountryUnits = DmCountryUnits.FreezeCohorts(DynamicMarket.CountryUnits, DynamicMarket.Cohorts,
            active.Month, CalendarYearAt(active.Month));
    }
}
