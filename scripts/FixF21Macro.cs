using System;
using System.Collections.Generic;
using System.Linq;
using WorldEconomy;

public partial class GameManager
{
    private Dictionary<Area, int> F21RegionalJobseekers()
    {
        var areas = ActiveEconomyAreas;
        var result = areas.ToDictionary(area => area, _ => 0);
        int unassigned = 0;
        foreach (var person in Recruitment.ActiveJobseekers(GameMonth)) {
            var origin = person.Origin == TalentMarket.Player ? EconomyHome : PopulationCompany(person.Origin ?? "") is { } company
                ? FirmArea(company) : (Area?)null;
            // New applicants carry their own labor market. Legacy saves retain the former employer fallback.
            var region = EconomicRegionCatalog.IsActive(person.Region)
                ? EconomyArea(person.Region) : origin;
            if (region.HasValue) result[region.Value]++;
            else unassigned++;
        }
        if (unassigned == 0) return result;
        var opening = OpeningRegionalRules.Regions.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var weights = areas.Select(area => opening[area.ToString()].OpeningMarketUnits ?? 1).ToArray();
        double totalWeight = weights.Sum();
        var shares = weights.Select(w => unassigned * w / totalWeight).ToArray();
        var whole = shares.Select(share => (int)Math.Floor(share)).ToArray();
        foreach (int index in Enumerable.Range(0, areas.Length).OrderByDescending(i => shares[i] - whole[i]).Take(unassigned - whole.Sum()))
            whole[index]++;
        for (int i = 0; i < areas.Length; i++) result[areas[i]] += whole[i];
        return result;
    }
}
