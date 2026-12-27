using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class WorldMapData
{
    // The reference series is packaged, independent of the career, and labelled using its source status.
    private static readonly Lazy<IReadOnlyList<WorldMapPeriodSnapshot>> References = new(() => Array.AsReadOnly(
        Enumerable.Range(WorldOpening.Years[0], WorldOpening.Years[^1] - WorldOpening.Years[0] + 1)
            .Select(ReferenceYear).ToArray()));

    internal static MapFrame Read(WorldMapQuery query, WorldMapArchive archive = null, WorldMapPeriodSnapshot current = null,
        WorldMapAccess access = null, DateOnly? asOf = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        var metric = WorldMapMetrics.Get(query.MetricId);
        if (!Enum.IsDefined(query.SourceMode) || !Enum.IsDefined(query.ScaleMode) || query.Period is { IsValid: false } ||
            query.RegionId != null && !EconomicRegionCatalog.IsActive(query.RegionId))
            throw new ArgumentException("Invalid world map query", nameof(query));

        DateOnly date = asOf ?? current?.Period.Date ?? archive?.ClosedYears.LastOrDefault()?.Period.Date ??
            archive?.Opening.Period.Date ?? WorldMapPeriod.Opening(WorldOpening.Years[0]).Date;
        var snapshots = new Dictionary<WorldMapPeriod, WorldMapPeriodSnapshot>();
        bool career = query.SourceMode == WorldMapSourceMode.Career;
        if (career)
        {
            if (archive != null)
            {
                foreach (var snapshot in archive.GeneratedYears) Add(snapshot);
                Add(archive.Opening);
                foreach (var snapshot in archive.ClosedYears) Add(snapshot);
            }
            if (current != null) Add(current);
        }
        else
        {
            bool future = query.SourceMode == WorldMapSourceMode.FutureScenario;
            foreach (var snapshot in References.Value.Where(row => (row.Period.Year == WorldOpening.Years[^1]) == future))
                snapshots.Add(snapshot.Period, snapshot);
        }

        var periods = snapshots.Keys.OrderBy(key => key.Date).ThenBy(key => key.Kind).ToArray();
        var latestCareerPeriod = career ? periods.LastOrDefault(WorldMapPeriod.Opening(date.Year)) : (WorldMapPeriod?)null;
        var period = query.Period ?? (latestCareerPeriod ?? periods.LastOrDefault(row => row.Date <= date, periods[0]));
        bool showLatestRecorded = career && query.Period == null && metric.Id == WorldMapMetricId.ComputerAdoption;
        if (showLatestRecorded)
            period = periods.LastOrDefault(HasVisibleValue, period);
        var rows = EconomicRegionCatalog.ActiveIds.Select(region => ReadRow(period, region)).ToArray();
        var values = rows.Where(row => row.Value.HasValue).Select(row => row.Value.Value).ToArray();
        bool relative = query.ScaleMode == WorldMapScaleMode.Relative;
        double? min = relative && values.Length > 0 ? values.Min() : metric.AbsoluteMaximum.HasValue ? 0 : null;
        double? max = relative && values.Length > 0 ? values.Max() : metric.AbsoluteMaximum;
        bool uniform = relative && values.Length > 0 && min == max;
        var legend = new WorldMapLegend(metric.Unit, query.ScaleMode, values.Length > 0, min, max, values.Length, uniform);
        for (int i = 0; i < rows.Length; i++)
            if (rows[i].Value is double value && min is double lo && max is double hi)
                rows[i] = rows[i] with { ColorPosition = uniform ? .5 : Math.Clamp((value - lo) / (hi - lo), 0, 1) };

        WorldMapRow[] trend = query.RegionId == null ? [] : periods.Select(row => ReadRow(row, query.RegionId)).ToArray();
        long revision = ((long)date.DayNumber << 16) ^ (access?.Revision ?? 0);
        return new(period, metric.Id, query.SourceMode, Array.AsReadOnly(rows), legend, Array.AsReadOnly(trend),
            Array.AsReadOnly(periods), date, revision)
        {
            LatestCareerPeriod = latestCareerPeriod,
            ShowingLatestRecordedPeriod = showLatestRecorded && period != latestCareerPeriod
        };

        bool HasVisibleValue(WorldMapPeriod selected) => EconomicRegionCatalog.ActiveIds.Any(region =>
            snapshots[selected].Find(region, metric.Id) is { Evidence.Value: not null } observation &&
            observation.Evidence.KnownAt <= date && MayRead(observation, selected, region));

        bool MayRead(WorldMapObservation observation, WorldMapPeriod selected, string region) =>
            observation.ReportId == null || access?.Allows?.Invoke(observation.ReportId, region, metric.Id, selected, date) == true;

        void Add(WorldMapPeriodSnapshot snapshot)
        {
            if (snapshot.Period.Date <= date) snapshots.TryAdd(snapshot.Period, snapshot);
        }

        WorldMapRow ReadRow(WorldMapPeriod selected, string region)
        {
            var snapshot = snapshots.GetValueOrDefault(selected);
            if (snapshot?.Find(region, metric.Id) is not { } observation)
                return Empty(WorldMapStatus.Missing, snapshot == null && career ? "save_period_unrecorded" : "metric_unrecorded");
            var evidence = observation.Evidence;
            if (career && evidence.KnownAt > date)
                return Empty(WorldMapStatus.Missing, "metric_unrecorded");
            if (!MayRead(observation, selected, region))
                return Empty(WorldMapStatus.Restricted, "report_required");
            return new(region, selected, query.SourceMode, metric.Id, evidence.Value, metric.Unit, evidence.Status,
                evidence.Coverage, evidence.KnownAt, evidence.Min, evidence.Max, evidence.SourceRefs, evidence.MethodId, evidence.Precision,
                evidence.NoteKey, evidence.Users, evidence.Population, evidence.CoveredPopulation, evidence.SampleValue);

            WorldMapRow Empty(WorldMapStatus status, string note) => new(region, selected, query.SourceMode, metric.Id, null, metric.Unit,
                status, null, null, null, null, [], null, selected.Kind == WorldMapPeriodKind.ThroughMonth
                    ? WorldMapPrecision.Month : WorldMapPrecision.Year, note, null, null, null, null);
        }
    }

    private static WorldMapPeriodSnapshot ReferenceYear(int year)
    {
        var period = WorldMapPeriod.YearEnd(year);
        var observations = new List<WorldMapObservation>();
        foreach (string region in EconomicRegionCatalog.ActiveIds)
        {
            var census = WorldOpening.ReadRegionalUsers(year, region);
            if (census == null) continue;
            var status = census.Population.Status == "scenario" ? WorldMapStatus.Scenario : WorldMapStatus.Estimate;
            const string userSource = "data/economy/source/02_经济体用户规模与三阶层付费能力_1960-2030.csv";
            var sources = Array.AsReadOnly(new[] { userSource, "data/economy/atlas.json" });
            var people = checked((long)census.Population.Value);
            var users = checked((long)census.ComputerUsers.Value);
            string note = status == WorldMapStatus.Scenario ? "reference_scenario" : "reference_model_estimate";
            observations.Add(new(region, WorldMapMetricId.ComputerAdoption, WorldMapMetrics.Adoption(users, people, people,
                status, period.Date, census.ComputerUsers.MethodId, sources) with { NoteKey = note }));
            Add(WorldMapMetricId.Population, census.Population.Value, census.Population.MethodId);
            Add(WorldMapMetricId.ComputerUsers, census.ComputerUsers.Value, census.ComputerUsers.MethodId);
            Add(WorldMapMetricId.InternetUsers, census.InternetUsers.Value, census.InternetUsers.MethodId);
            Add(WorldMapMetricId.PurchasingPower, EmpireRegionalEconomyData.Annual(region, year).IncomePerConsumer, "regional-weighted-income/v1");

            void Add(WorldMapMetricId metric, double value, string method) => observations.Add(new(region, metric,
                new(value, status, 1, period.Date, null, null, sources, method, WorldMapPrecision.Year, note)));
        }
        return new(period, observations);
    }
}
