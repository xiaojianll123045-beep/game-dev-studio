using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public static partial class DmCountryUnits
{
    private const string OpeningPopulation = "opening-census-complete";
    private const string SimulatedPopulation = "opening-potential-population";

    // Only called from new-world initialization, after installed stock has been allocated.
    internal static void ExpandOpeningPopulation(DmCohortState state, int year)
    {
        if (state.LastOpenedMonth >= 0 || state.OpeningHouseholdsVersion == 0 ||
            state.Groups.Any(group => group.HardConstraintId is OpeningPopulation or SimulatedPopulation)) return;

        var additions = new List<DmCohortGroup>();
        var opening = state.Groups.Where(group => group.HardConstraintId == "opening-census")
            .ToLookup(group => EconomicRegionCatalog.CanonicalEconomy(group.EconomyId), StringComparer.Ordinal);
        foreach (var economy in EconomyData.All.OrderBy(row => row.Code, StringComparer.Ordinal))
        {
            var census = EconomyData.Get(economy.Code, year);
            var existing = opening[economy.Code].ToArray();
            long remaining = Math.Max(0, census.Population - existing.Sum(group => group.Count));
            var byClass = AllocateOpeningPopulation(remaining, census);
            for (int band = 0; band < byClass.Length; band++)
            {
                if (byClass[band] == 0) continue;
                string classId = band.ToString(CultureInfo.InvariantCulture);
                string id = $"dm.cohort.potential:{economy.Code}:{classId}";
                additions.Add(new()
                {
                    Id = id, EconomyId = economy.Code, ClassId = classId, PurposeId = "household",
                    CurrencyId = "legacy-market-cent", HardConstraintId = SimulatedPopulation,
                    Layers = [new() { Id = id, Count = byClass[band], DevicesComplete = true }]
                });
            }
        }
        foreach (var group in opening.SelectMany(rows => rows)) group.HardConstraintId = OpeningPopulation;
        state.Groups.AddRange(additions);
    }

    private static long[] AllocateOpeningPopulation(long count, EconomyYear census)
    {
        decimal[] weights = [(decimal)census.LowShare, (decimal)census.MiddleShare, (decimal)census.HighShare];
        decimal total = weights.Sum();
        var exact = weights.Select(weight => count * weight / total).ToArray();
        var split = exact.Select(value => (long)decimal.Floor(value)).ToArray();
        int remainder = checked((int)(count - split.Sum()));
        foreach (int index in Enumerable.Range(0, split.Length).OrderByDescending(i => exact[i] - split[i]).Take(remainder)) split[index]++;
        return split;
    }

    internal static bool IsOpeningPotentialPopulation(DmCohortGroup group) => group.HardConstraintId == SimulatedPopulation;

    private static string CohortEconomy(DmCohortGroup group)
    {
        if (group.HardConstraintId == "legacy-region") return null;
        // A bare market key such as NA can also be a valid ISO2 key (Namibia).
        if (EconomicRegionCatalog.LegacyId(group.EconomyId) != null &&
            group.HardConstraintId is not ("opening-census" or OpeningPopulation or SimulatedPopulation)) return null;
        return EconomicRegionCatalog.CanonicalEconomy(group.EconomyId);
    }

    private static DmCountryComputerAccess ComputerAccess(DmCohortLayer layer) =>
        layer.Devices.Values.Any(device => device.PlatformId == nameof(Platform.PC))
            ? DmCountryComputerAccess.User : layer.DevicesComplete ? DmCountryComputerAccess.WithoutComputer : DmCountryComputerAccess.Unknown;
}
