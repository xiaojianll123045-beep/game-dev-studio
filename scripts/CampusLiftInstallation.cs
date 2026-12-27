using System;
using System.Collections.Generic;
using System.Linq;

// A model may be introduced without a prerequisite. Models with a prerequisite
// depend on documented world availability, independent of the owner's holdings.
internal sealed record CampusLiftInstallationRule(string Technology, double PitDepthM, double TopClearanceM);

internal static class CampusLiftInstallation
{
    internal static bool IsUnlocked(CampusLiftInstallationRule rule, Func<string, bool> worldHasTechnology) =>
        rule != null && (string.IsNullOrEmpty(rule.Technology) || worldHasTechnology(rule.Technology));

    internal static void Validate(CampusBuildPlan plan, CampusLift model, CampusLiftInstallationRule rule,
        IReadOnlyList<CampusOpening> shaft, double pitDepthM, Func<string, bool> worldHasTechnology,
        bool previouslyInstalled = false)
    {
        if (model == null || rule == null || shaft.Count == 0 || !ValidDepth(rule.PitDepthM) ||
            !ValidDepth(rule.TopClearanceM) || !ValidDepth(pitDepthM) ||
            model.ShaftM is not { Length: 2 } || model.ShaftM.Any(d => !double.IsFinite(d) || d <= 0))
            throw new CampusPlanError("lift", model?.Id ?? "");
        if (!previouslyInstalled && !IsUnlocked(rule, worldHasTechnology))
            throw new CampusPlanError("technology", model.Id);
        if (!previouslyInstalled && pitDepthM < rule.PitDepthM)
            throw new CampusPlanError("lift_pit", model.Id);

        var first = shaft[0];
        if (shaft.Any(e => e.Kind != model.Id || e.ShaftId != first.ShaftId || e.At != first.At) ||
            (first.ShaftId == 0 && shaft.Count != 1))
            throw new CampusPlanError("alignment", model.Id);
        var stops = shaft.SelectMany(e => new[] { e.From, e.To }).Distinct().Select(id =>
            plan.Spaces.Find(r => r.Id == id) ?? throw new CampusPlanError("alignment", model.Id)).ToArray();
        var levels = stops.Select(r => plan.Levels.Find(l => l.Id == r.Level) ??
            throw new CampusPlanError("alignment", model.Id)).Distinct().OrderBy(l => l.Storey).ToArray();
        if (levels.Length < 2 || levels.Any(l => l.Building != levels[0].Building) ||
            levels.GroupBy(l => l.Storey).Any(group => group.Count() != 1))
            throw new CampusPlanError("alignment", model.Id);

        var top = levels[^1];
        var bottom = levels[0];
        var flight = plan.Levels.Where(l => l.Building == bottom.Building && l.Storey >= bottom.Storey && l.Storey <= top.Storey)
            .OrderBy(l => l.Storey).ToArray();
        if (flight.LongLength != (long)top.Storey - bottom.Storey + 1 ||
            flight.Where((l, i) => l.Storey != bottom.Storey + i).Any())
            throw new CampusPlanError("alignment", model.Id);
        double travel = flight.SkipLast(1).Sum(l => l.Height);
        if (!CampusLiftCoverage.CanServe(model, levels.Length, travel))
            throw new CampusPlanError("lift", model.Id);
        if (!ValidDepth(top.Height) || (!previouslyInstalled && top.Height < rule.TopClearanceM))
            throw new CampusPlanError("lift_clearance", model.Id);

        var at = first.At;
        var footprint = CampusBoundary.Box(at.X - model.ShaftM[0] / 2, at.Z - model.ShaftM[1] / 2,
            model.ShaftM[0], model.ShaftM[1]);
        if (flight.Any(l => !CampusBoundary.Covers(l.Outline, footprint) || l.Voids.Any(v => CampusBoundary.Overlap(v, footprint))) ||
            stops.Any(r => !CampusBoundary.Covers(r.Outline, footprint) || r.Cutouts.Any(v => CampusBoundary.Overlap(v, footprint))))
            throw new CampusPlanError("alignment", model.Id);
    }

    internal static void ValidatePlan(CampusBuildPlan plan, CampusBuildRules models, Func<string, bool> worldHasTechnology,
        CampusBuildPlan installedPlan = null)
    {
        var rules = CampusPackageERules.Current.Lifts;
        var lifts = models.Lifts.ToDictionary(l => l.Id);
        var legacyGroups = installedPlan == null ? null : LiftGroups(installedPlan, rules).ToDictionary(g => g.Key);
        var oldRooms = installedPlan?.Spaces.ToDictionary(room => room.Id);
        var oldLevels = installedPlan?.Levels.ToDictionary(level => level.Id);
        var rooms = plan.Spaces.ToDictionary(room => room.Id);
        var levels = plan.Levels.ToDictionary(level => level.Id);
        foreach (var group in LiftGroups(plan, rules))
        {
            var edges = group.OrderBy(e => e.Id).ToArray();
            var model = lifts[edges[0].Kind];
            var rule = rules[model.Id];
            // Null denotes an older save or a preset. Explicit pit depths on one shaft must agree.
            var depths = edges.Select(e => e.PitDepthM).OfType<double>().Distinct().ToArray();
            if (depths.Length > 1) throw new CampusPlanError("lift_pit", model.Id);
            var servedLevels = edges.SelectMany(e => new[] { levels[rooms[e.From].Level], levels[rooms[e.To].Level] }).ToArray();
            int bottom = servedLevels.Min(l => l.Storey), top = servedLevels.Max(l => l.Storey);
            int building = servedLevels[0].Building;
            bool retained = legacyGroups != null && legacyGroups.TryGetValue(group.Key, out var old) &&
                edges.SequenceEqual(old.OrderBy(e => e.Id)) && servedLevels.All(l => oldLevels.TryGetValue(l.Id, out var prior) &&
                    l.Building == prior.Building && l.Storey == prior.Storey) &&
                edges.SelectMany(e => new[] { e.From, e.To }).All(id => oldRooms[id].Level == rooms[id].Level) &&
                plan.Levels.Where(l => l.Building == building && l.Storey >= bottom && l.Storey <= top)
                    .All(l => oldLevels.TryGetValue(l.Id, out var prior) && l.Height == prior.Height &&
                        l.Building == prior.Building && l.Storey == prior.Storey);
            Validate(plan, model, rule, edges, depths.Length == 0 ? rule.PitDepthM : depths[0], worldHasTechnology, retained);
        }
    }

    private static IEnumerable<IGrouping<int, CampusOpening>> LiftGroups(CampusBuildPlan plan,
        IReadOnlyDictionary<string, CampusLiftInstallationRule> rules) => plan.Openings
        .Where(o => rules.ContainsKey(o.Kind)).GroupBy(o => o.ShaftId > 0 ? o.ShaftId : -o.Id);

    private static bool ValidDepth(double depth) => double.IsFinite(depth) && depth >= 0;
}

public partial class IndustryCampaignData
{
    [System.Text.Json.Serialization.JsonPropertyName("campus_lift_pits")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int, Dictionary<int, double>> CampusLiftPits { get; set; }

    internal void MigrateCampusLiftPits()
    {
        if (CampusLiftPits == null) return;
        foreach (var site in Campus.Construction?.Titles ?? [])
        {
            if (!CampusLiftPits.TryGetValue(site.Id, out var depths)) continue;
            void Migrate(CampusBuildPlan plan)
            {
                for (int i = 0; i < plan.Openings.Count; i++)
                {
                    var edge = plan.Openings[i];
                    if (edge.PitDepthM == null && depths.TryGetValue(edge.Id, out double depth) && ValidLegacyDepth(depth))
                        plan.Openings[i] = edge with { PitDepthM = depth };
                }
            }
            Migrate(site.Layout);
            if (site.Job != null) Migrate(site.Job.PreviousLayout);
        }
        CampusLiftPits = null;
    }

    private static bool ValidLegacyDepth(double depth) => double.IsFinite(depth) && depth >= 0;
}

public partial class GameManager
{
    private bool CanInstallCampusLift(string kind) =>
        !CampusPackageERules.Current.Lifts.TryGetValue(kind, out var rule) ||
        CampusLiftInstallation.IsUnlocked(rule, WorldTechnology.IsAvailable);
}
