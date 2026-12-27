using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record CampusLandZone(string Location, CampusPoint[] Outline, double MaximumHeightM);

internal sealed class CampusLandZoning
{
    private readonly CampusLandZone[] zones;

    internal CampusLandZoning(IEnumerable<CampusLandZone> zones, CampusBuildRules rules)
    {
        this.zones = zones.Select(z => z with { Outline = CampusBoundary.Ring(z.Outline) }).ToArray();
        if (!this.zones.Select(z => z.Location).ToHashSet(StringComparer.Ordinal).SetEquals(rules.Sites.Keys) ||
            this.zones.Any(z => !double.IsFinite(z.MaximumHeightM) || z.MaximumHeightM <= 0) ||
            this.zones.Where((z, i) => this.zones.Take(i).Any(p => CampusBoundary.Overlap(z.Outline, p.Outline))).Any())
            throw new CampusPlanError("boundary");
    }

    internal CampusLandZone Resolve(CampusPoint[] boundary)
    {
        var ring = CampusBoundary.Ring(boundary);
        var matches = zones.Where(z => CampusBoundary.Covers(z.Outline, ring)).ToArray();
        if (matches.Length != 1) throw new CampusPlanError("boundary");
        return matches[0];
    }

    internal static void ValidateHeight(CampusLandZone zone, CampusBuildPlan plan)
    {
        foreach (var building in plan.Levels.Where(l => l.Storey >= 0).GroupBy(l => l.Building))
        {
            double height = building.Sum(l => l.Height);
            if (!double.IsFinite(height) || height > zone.MaximumHeightM)
                throw new CampusPlanError("floor", building.Key.ToString());
        }
    }
}
