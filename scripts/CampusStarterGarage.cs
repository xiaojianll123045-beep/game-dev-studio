using System;
using System.Linq;

public partial class GameManager
{
    private CampusTitle StarterGarageTitle => Estate.Sites(HomeRegion).FirstOrDefault(s => s.StarterGarage);
    private const double GarageMapZ = -20;
    private static CampusPoint[] GarageBoundary => CampusBoundary.Box(0, GarageMapZ, CR.StarterWidth, CR.StarterDepth);
    private static CampusPoint[][] StarterVacantLots =>
        Enumerable.Range(0, 3).Select(i => CampusBoundary.Box(32 + 28 * i, -28, 20, 16)).ToArray();
    private void RequireConstructionLandAccess(string region, CampusPoint[] ring)
    {
        if (InStarterGarage && (region != HomeRegion || !StarterVacantLots.Any(lot => CampusBoundary.Ring(lot).SequenceEqual(ring))))
            throw new CampusPlanError("starter_lots");
    }

    private CampusTitle EnsureStarterGarageTitle()
    {
        if (StarterGarageTitle is {} owned) return owned;
        if (!InStarterGarage) return null;
        // Keep ID 1 as the real workplace; the property title owns only the shell and fitted equipment.
        var boundary = GarageBoundary;
        // A historical starter save or a custom scenario may already occupy the reserved coordinate.
        for (int i = 1; Estate.Sites(HomeRegion).Any(s => CampusBoundary.Overlap(s.Boundary, boundary)); i++)
            boundary = CampusBoundary.Box(-8 * i, GarageMapZ, CR.StarterWidth, CR.StarterDepth);
        var book = Estate.Construction ?? new CampusLandRegister();
        var plan = new CampusBuildPlan { LastLevel = 1, LastSpace = 1, LastOpening = 1 };
        plan.Levels.Add(new(1, 1, 0, 2.66, boundary, Roof: "pitched"));
        plan.Spaces.Add(new(1, 1, "open_studio", boundary, 0));
        plan.Openings.Add(new(1, 1, 0, "sliding", new(boundary.Min(p => p.X) + CR.StarterWidth * .7, boundary.Min(p => p.Z))) { Width = 2.6 });
        var site = new CampusTitle { Id = book.NextId, StarterGarage = true, Region = HomeRegion, Location = "urban", Division = "Studio",
            Boundary = boundary, Layout = plan, Start = GameMonth, LastClose = GameMonth,
            Facts = CampusConstructionProjection.Compile(plan, boundary, BuildRules, CR, _ => true, out _) };
        foreach(var part in site.Facts.Parts.Where(p=>p.BasePrice>0 && p.Quantity>0))
            site.Assets.Add(Batch(part.Key)+GameMonth,new(part.Spec,part.Quantity,0,GameMonth,Life(CR,part.Life)){Commissioned=GameMonth});
        RegisterConstructionSite(book, site, checked(book.NextId + 1));
        SyncConstructionFloors(site);
        return site;
    }

    private static void CheckStarterGaragePlan(CampusTitle site, CampusBuildPlan plan)
    {
        var level = plan.Levels.Count == 1 ? plan.Levels[0] : null;
        if (level is not { Id: 1, Building: 1, Storey: 0, Structure: "slab", Height: 2.66 } ||
            level.Voids.Length != 0 || !CampusBoundary.Ring(level.Outline).SequenceEqual(CampusBoundary.Ring(site.Boundary)) ||
            plan.HostLease != null || plan.Awnings.Count != 0 || plan.Spaces.Count != 1 ||
            plan.Spaces[0] is not { Id: 1, Level: 1, Kind: "open_studio", Units: 0 } room || room.Cutouts.Length != 0 ||
            !CampusBoundary.Ring(room.Outline).SequenceEqual(CampusBoundary.Ring(site.Boundary)))
            throw new CampusPlanError("boundary");
        if (plan.Openings.Count != 1 || plan.Openings[0] is not { From: 1, To: 0 } door ||
            !CampusConstructionProjection.In(door.Kind, CampusConstructionProjection.Doors) ||
            !CampusBoundary.Doorway(site.Boundary, site.Boundary, door.At, door.Width))
            throw new CampusPlanError("door");
        if (plan.Terminals.Any(t => !GarageFixtures.Contains(t.Kind, StringComparer.Ordinal) || t.Count > 6))
            throw new CampusPlanError("equipment");
    }

    // Wall/ceiling fittings only: they do not occupy or resize the furniture grid.
    private static readonly string[] GarageFixtures = ["extinguisher", "detector", "sprinkler", "incandescent", "fluorescent", "cfl", "led"];
    private static CampusBuildPlan GarageInService(CampusTitle site) => site.Job?.PreviousLayout ?? site.Layout;
    private static CampusBuildFacts GarageFactsInService(CampusTitle site) => site.Job?.PreviousFacts ?? site.Facts;
    private static CampusSurveyView GarageSurvey(CampusTitle site, bool activeOffice)
    {
        if (site == null) return null;
        var plan = GarageInService(site);
        if (activeOffice && (plan.Levels[0].Partitions?.Length??0)==0 && (plan.Levels[0].FittedWindows?.Length??0)==0 && plan.Levels[0].InsulationMm == 0 && plan.Terminals.Count == 0 && plan.LastOpening == 1 &&
            plan.Levels[0] is { Glass: "single", Window: "casement", Wall: "brick", Roof: "pitched" } &&
            plan.Openings[0] is { Kind: "sliding", Width: 2.6 } door && door.At == new CampusPoint(site.Boundary.Min(p => p.X) + CR.StarterWidth * .7, site.Boundary.Min(p => p.Z)))
            return null;
        return new(plan.Levels[0], [.. plan.Spaces], [.. plan.Openings], [.. plan.Terminals], [], 0) { Garage = true };
    }
}
