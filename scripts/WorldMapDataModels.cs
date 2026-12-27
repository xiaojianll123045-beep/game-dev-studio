using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public enum WorldMapPeriodKind { Opening, ThroughMonth, YearEnd }

public readonly record struct WorldMapPeriod(int Year, int Month, WorldMapPeriodKind Kind)
{
    internal static WorldMapPeriod Opening(int year) => new(year, 1, WorldMapPeriodKind.Opening);
    internal static WorldMapPeriod ThroughMonth(int year, int month) => new(year, month, WorldMapPeriodKind.ThroughMonth);
    internal static WorldMapPeriod YearEnd(int year) => new(year, 12, WorldMapPeriodKind.YearEnd);
    internal bool IsValid => Year is >= 1960 and <= 9999 && Month is >= 1 and <= 12 && (Kind switch
    {
        WorldMapPeriodKind.Opening => Month == 1,
        WorldMapPeriodKind.YearEnd => Month == 12,
        WorldMapPeriodKind.ThroughMonth => true,
        _ => false
    });
    internal DateOnly Date => new(Year, Month, Kind == WorldMapPeriodKind.Opening ? 1 : DateTime.DaysInMonth(Year, Month));
}

internal sealed record WorldMapQuery(WorldMapPeriod? Period = null, WorldMapMetricId MetricId = WorldMapMetricId.ComputerAdoption,
    WorldMapSourceMode SourceMode = WorldMapSourceMode.Career, WorldMapScaleMode ScaleMode = WorldMapScaleMode.Absolute,
    string RegionId = null);

public sealed record WorldMapEvidence(double? Value, WorldMapStatus Status, double? Coverage, DateOnly? KnownAt,
    double? Min, double? Max, IReadOnlyList<string> SourceRefs, string MethodId, WorldMapPrecision Precision, string NoteKey = null,
    long? Users = null, long? Population = null, long? CoveredPopulation = null, double? SampleValue = null)
{
    public IReadOnlyList<string> SourceRefs { get; } = Array.AsReadOnly(SourceRefs?.ToArray() ?? []);
}

// The snapshot has one observation per region and metric. A protected observation is tied to a specific report.
public sealed record WorldMapObservation(string RegionId, WorldMapMetricId MetricId, WorldMapEvidence Evidence, string ReportId = null);

public sealed class WorldMapPeriodSnapshot
{
    private readonly Dictionary<(string Region, WorldMapMetricId Metric), WorldMapObservation> index = new();
    public WorldMapPeriod Period { get; }
    public IReadOnlyList<WorldMapObservation> Observations { get; }

    public WorldMapPeriodSnapshot(WorldMapPeriod period, IReadOnlyList<WorldMapObservation> observations)
    {
        if (!period.IsValid || observations == null) throw new JsonException("Invalid world map period");
        Period = period;
        Observations = Array.AsReadOnly(observations.ToArray());
        foreach (var row in Observations)
        {
            if (row == null || !EconomicRegionCatalog.IsActive(row.RegionId) || row.ReportId != null && string.IsNullOrWhiteSpace(row.ReportId) ||
                !index.TryAdd((row.RegionId, row.MetricId), row))
                throw new JsonException($"Invalid or duplicate world map observation for {period}");
            WorldMapMetrics.Validate(row.MetricId, row.Evidence);
        }
    }

    internal WorldMapObservation Find(string region, WorldMapMetricId metric) => index.GetValueOrDefault((region, metric));
}

// Rows exposed to UI, export and Mod callers carry only the result of the authority-side visibility check.
internal sealed record WorldMapRow(string RegionId, WorldMapPeriod Period, WorldMapSourceMode Basis, WorldMapMetricId MetricId,
    double? Value, string Unit, WorldMapStatus Status, double? Coverage, DateOnly? KnownAt, double? Min, double? Max,
    IReadOnlyList<string> SourceRefs, string MethodId, WorldMapPrecision Precision, string NoteKey,
    long? Users, long? Population, long? CoveredPopulation, double? SampleValue, double? ColorPosition = null);

internal sealed record WorldMapLegend(string Unit, WorldMapScaleMode ScaleMode, bool RelativeAvailable,
    double? Min, double? Max, int VisibleCount, bool Uniform);

internal sealed record MapFrame(WorldMapPeriod Period, WorldMapMetricId MetricId, WorldMapSourceMode SourceMode,
    IReadOnlyList<WorldMapRow> Rows, WorldMapLegend Legend, IReadOnlyList<WorldMapRow> VisibleTrend,
    IReadOnlyList<WorldMapPeriod> AvailablePeriods, DateOnly AsOf, long Revision)
{
    internal WorldMapPeriod? LatestCareerPeriod { get; init; }
    internal bool ShowingLatestRecordedPeriod { get; init; }
}

// Constructed by an authoritative reader from owned reports. The query and UI carry no grants.
internal sealed record WorldMapAccess(long Revision, Func<string, string, WorldMapMetricId, WorldMapPeriod, DateOnly, bool> Allows);
