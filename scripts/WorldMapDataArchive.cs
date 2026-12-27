using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed class WorldMapArchive
{
    public const int CurrentSchema = 1;
    public int Schema { get; }
    public int OpeningYear { get; }
    public IReadOnlyList<WorldMapPeriodSnapshot> GeneratedYears { get; }
    public WorldMapPeriodSnapshot Opening { get; }
    public IReadOnlyList<WorldMapPeriodSnapshot> ClosedYears { get; }

    // System.Text.Json reads the same immutable rows that the year-end writer froze.
    public WorldMapArchive(int schema, int openingYear, IReadOnlyList<WorldMapPeriodSnapshot> generatedYears,
        WorldMapPeriodSnapshot opening, IReadOnlyList<WorldMapPeriodSnapshot> closedYears)
    {
        if (schema != CurrentSchema || !WorldOpening.Years.Contains(openingYear) || generatedYears == null ||
            generatedYears.Count != openingYear - WorldOpening.Years[0] || opening?.Period != WorldMapPeriod.Opening(openingYear) ||
            closedYears == null)
            throw new JsonException("Invalid world map archive header");
        Schema = schema;
        OpeningYear = openingYear;
        GeneratedYears = Array.AsReadOnly(generatedYears.ToArray());
        Opening = opening;
        ClosedYears = Array.AsReadOnly(closedYears.ToArray());
        for (int i = 0; i < GeneratedYears.Count; i++)
            if (GeneratedYears[i]?.Period != WorldMapPeriod.YearEnd(WorldOpening.Years[0] + i))
                throw new JsonException("Invalid generated world map year sequence");
        int previous = openingYear - 1;
        foreach (var snapshot in ClosedYears)
        {
            if (snapshot == null || snapshot.Period.Kind != WorldMapPeriodKind.YearEnd || snapshot.Period.Year <= previous)
                throw new JsonException("Invalid career world map year sequence");
            previous = snapshot.Period.Year;
        }
    }

    internal static WorldMapArchive Create(int openingYear, IEnumerable<WorldMapPeriodSnapshot> generatedYears,
        WorldMapPeriodSnapshot opening, IEnumerable<WorldMapPeriodSnapshot> closedYears = null) =>
        new(CurrentSchema, openingYear, generatedYears.ToArray(), opening, closedYears?.ToArray() ?? []);

    internal WorldMapArchive WithClosedYear(WorldMapPeriodSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Period.Kind != WorldMapPeriodKind.YearEnd || snapshot.Period.Year < OpeningYear)
            throw new ArgumentException("Expected a closed career year", nameof(snapshot));
        int last = ClosedYears.LastOrDefault()?.Period.Year ?? OpeningYear - 1;
        if (last >= snapshot.Period.Year)
        {
            if (ClosedYears.Any(row => row.Period == snapshot.Period)) return this;
            throw new InvalidOperationException("World map annual closes must be appended in date order");
        }
        return new(Schema, OpeningYear, GeneratedYears, Opening, ClosedYears.Append(snapshot).ToArray());
    }
}
