using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal enum TechMetric { Compute, Memory, Storage, Complexity, Bom, Heat, Sdk, Yield, Bandwidth, Port, Speed, Bugs, Retention }
internal sealed record TechEffect(TechMetric Metric, int Percent);
internal sealed record TechRoute(string Id, int Cost, int Months, params TechEffect[] Effects);
internal sealed record TechProposal(string Id, int Stage, double Threshold, int Benchmark, params TechRoute[] Routes);

internal sealed record TechBalance(double ProposalThreshold, int[] FundingLevels, double BudgetUnit, double BudgetExponent,
    double WallDamping, double InitialCeiling, double CeilingGrowth, double BreakthroughFloor, double BaselineRate,
    int ArchitectureGrowthMonths, int WallIntervalReferenceMonths, double WallIntervalDifficultyWeight, double WallIntervalMaxAdjustment,
    double CompilerInitialLoss, double CompilerLossFloor, double CompilerSpeedThreshold, int AdvancedShipmentLot,
    int ReverseEngineeringMonths, double HdDisplayTransitionMonths,
    double StandardDisplayPerformance, double DisplaySensitiveFraction, double RiscBackendCostShare, TechProposal[] Walls, TechProposal[] Reviews);

internal static class TechRoadmap
{
    internal static TechBalance Read(string json) => JsonSerializer.Deserialize<TechBalance>(json,
        new JsonSerializerOptions { Converters = { new JsonStringEnumConverter<TechMetric>() } })
        ?? throw new JsonException("Missing engineering balance configuration");
    static TechRoadmap() => SetScenario(Read(Godot.FileAccess.GetFileAsString("res://scripts/industry_technology/balance_config.json")));
    internal static TechBalance Balance { get; private set; }
    internal static double ProposalThreshold => Balance.ProposalThreshold;
    internal static int[] FundingLevels => Balance.FundingLevels;
    internal static readonly string[] Focuses = ["architecture", "process", "compiler"];
    internal static TechProposal[] Walls => Balance.Walls;
    internal static bool IsOsWall(string id) => id is "graphics_api" or "address64";
    internal static IEnumerable<TechProposal> EngineeringWalls => Walls.Concat(Reviews.Where(r => IsOsWall(r.Id))).OrderBy(w => w.Benchmark);
    internal static TechProposal[] Reviews { get; private set; }
    internal static HashSet<string> WallIds { get; private set; }
    internal static IReadOnlyDictionary<string, TechProposal> ByRoute { get; private set; }
    private static IReadOnlyDictionary<string, TechRoute> Routes;
    internal static void SetScenario(TechBalance balance)
    {
        if (balance.ArchitectureGrowthMonths <= 0 || balance.WallIntervalReferenceMonths <= 0 ||
            !double.IsFinite(balance.WallIntervalDifficultyWeight) || balance.WallIntervalDifficultyWeight is < 0 or > 1 ||
            !double.IsFinite(balance.WallIntervalMaxAdjustment) || balance.WallIntervalMaxAdjustment is < 0 or >= 1)
            throw new JsonException("Invalid architecture growth or wall interval balance");
        var address = balance.Walls.First(p => p.Id == "address");
        var wide = address.Routes.First(r => r.Id == "wide");
        // The direct and post-mapper paths qualify the same core at the same cost.
        Reviews = [.. balance.Reviews, new("wide_core", address.Stage + 1, 0, address.Benchmark, wide with { Id = "wide_after_bank" })];
        var proposals = balance.Walls.Concat(Reviews).ToArray();
        var parents = proposals.SelectMany(p => p.Routes.Select(r => (r.Id, Proposal: p))).ToDictionary(x => x.Id, x => x.Proposal);
        var routes = proposals.SelectMany(p => p.Routes).ToDictionary(r => r.Id);
        Balance = balance;
        WallIds = balance.Walls.Select(w => w.Id).ToHashSet(StringComparer.Ordinal);
        ByRoute = parents;
        Routes = routes;
    }
    internal static string DisplayRoute(string id) => id == "wide_after_bank" ? "wide" : id;
    internal static TechRoute Route(string id) => id != null && Routes.TryGetValue(id, out var route) ? route : null;
}
