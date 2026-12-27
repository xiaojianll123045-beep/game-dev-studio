using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public enum WorldMapMetricId
{
    ComputerAdoption, ComputerUsers, InternetUsers, Population, PurchasingPower,
    InstalledComputers, HardwareSales, GameReleases, GameSales, ActiveCompanies
}

internal enum WorldMapLayer { ComputerAdoption, Economy, Hardware, Games, Companies }
internal enum WorldMapSourceMode { Career, HistoricalReference, FutureScenario }
internal enum WorldMapScaleMode { Absolute, Relative }
public enum WorldMapStatus { Observed, Derived, Estimate, Scenario, Missing, Restricted }
public enum WorldMapPrecision { Day, Month, Quarter, Year }

internal sealed record WorldMapMetric(WorldMapMetricId Id, WorldMapLayer Layer, string Unit, double? AbsoluteMaximum = null);

internal static class WorldMapMetrics
{
    internal static IReadOnlyList<WorldMapMetric> All { get; } = Array.AsReadOnly(new WorldMapMetric[]
    {
        new(WorldMapMetricId.ComputerAdoption, WorldMapLayer.ComputerAdoption, "%", 1),
        new(WorldMapMetricId.ComputerUsers, WorldMapLayer.ComputerAdoption, "people"),
        new(WorldMapMetricId.InternetUsers, WorldMapLayer.ComputerAdoption, "people"),
        new(WorldMapMetricId.Population, WorldMapLayer.Economy, "people"),
        new(WorldMapMetricId.PurchasingPower, WorldMapLayer.Economy, "model-income-per-consumer"),
        new(WorldMapMetricId.InstalledComputers, WorldMapLayer.Hardware, "devices"),
        new(WorldMapMetricId.HardwareSales, WorldMapLayer.Hardware, "devices"),
        new(WorldMapMetricId.GameReleases, WorldMapLayer.Games, "releases"),
        new(WorldMapMetricId.GameSales, WorldMapLayer.Games, "copies"),
        new(WorldMapMetricId.ActiveCompanies, WorldMapLayer.Companies, "companies")
    });

    internal static WorldMapMetric Get(WorldMapMetricId id) => All.FirstOrDefault(metric => metric.Id == id)
        ?? throw new ArgumentOutOfRangeException(nameof(id));

    internal static WorldMapEvidence Adoption(long? users, long? population, long? coveredPopulation,
        WorldMapStatus status, DateOnly knownAt, string methodId, IReadOnlyList<string> sourceRefs,
        WorldMapPrecision precision = WorldMapPrecision.Year, double? min = null, double? max = null)
    {
        if (users < 0 || population < 0 || coveredPopulation < 0 || coveredPopulation > population ||
            users > coveredPopulation || users.HasValue && !coveredPopulation.HasValue)
            throw new ArgumentOutOfRangeException(nameof(users), "Invalid resident population or coverage");
        double? coverage = population > 0 && coveredPopulation.HasValue ? (double)coveredPopulation.Value / population.Value : null;
        double? sample = users.HasValue && coveredPopulation > 0 ? (double)users.Value / coveredPopulation.Value : null;
        bool complete = coverage == 1 && sample.HasValue;
        return new(complete ? sample : null, complete ? status : WorldMapStatus.Missing, coverage, knownAt,
            complete ? min : null, complete ? max : null, sourceRefs, methodId, precision,
            complete ? null : sample.HasValue ? "partial_coverage" : "no_resident_evidence",
            users, population, coveredPopulation, complete ? null : sample);
    }

    internal static void Validate(WorldMapMetricId metric, WorldMapEvidence evidence)
    {
        if (evidence == null || !Enum.IsDefined(metric) || !Enum.IsDefined(evidence.Status) ||
            !Enum.IsDefined(evidence.Precision) || evidence.Status == WorldMapStatus.Restricted ||
            (evidence.Value == null) != (evidence.Status == WorldMapStatus.Missing) ||
            !Valid(evidence.Value) || !Valid(evidence.Min) || !Valid(evidence.Max) ||
            !Valid(evidence.Coverage, 1) || !Valid(evidence.SampleValue, 1) ||
            (evidence.Min == null) != (evidence.Max == null) || evidence.Min > evidence.Max ||
            (evidence.Min.HasValue && (evidence.Value == null || evidence.Value < evidence.Min || evidence.Value > evidence.Max)) ||
            evidence.Users < 0 || evidence.Population < 0 || evidence.CoveredPopulation < 0 ||
            evidence.Users > evidence.CoveredPopulation || evidence.CoveredPopulation > evidence.Population ||
            evidence.SourceRefs.Any(string.IsNullOrWhiteSpace) ||
            (evidence.Value.HasValue && (evidence.KnownAt == null || string.IsNullOrWhiteSpace(evidence.MethodId))))
            throw new JsonException($"Invalid world map evidence for {metric}");
        if (metric == WorldMapMetricId.ComputerAdoption &&
            (!Valid(evidence.Value, 1) || !Valid(evidence.Min, 1) || !Valid(evidence.Max, 1) ||
             evidence.Users.HasValue && !evidence.CoveredPopulation.HasValue ||
             evidence.Coverage != (evidence.Population > 0 && evidence.CoveredPopulation.HasValue
                ? (double)evidence.CoveredPopulation.Value / evidence.Population.Value : (double?)null) ||
             (evidence.SampleValue.HasValue && (evidence.Status != WorldMapStatus.Missing ||
                evidence.Users == null || evidence.CoveredPopulation is not > 0 ||
                evidence.SampleValue.Value != (double)evidence.Users.Value / evidence.CoveredPopulation.Value)) ||
             (evidence.Value.HasValue && (evidence.Coverage != 1 || evidence.Population is not > 0 ||
                evidence.CoveredPopulation != evidence.Population || evidence.Users == null ||
                evidence.Value.Value != (double)evidence.Users.Value / evidence.Population.Value))))
            throw new JsonException("Invalid computer adoption denominator");
    }

    private static bool Valid(double? value, double max = double.MaxValue) =>
        value is not double n || (double.IsFinite(n) && n >= 0 && n <= max);
}
