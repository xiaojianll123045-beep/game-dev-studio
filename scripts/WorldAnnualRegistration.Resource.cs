using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;

internal sealed partial class WorldAnnualRegistration
{
    private const string ResourcePath = "res://data/annual_registry/annual_registration.json";
    private const int SchemaVersion = 1;
    private sealed record Roster(int SchemaVersion, RosterRow[] Entries);
    private sealed record RosterRow(string EconomyId, DateOnly EffectiveFrom, DateOnly? EffectiveUntil, string SourceId);

    private static WorldAnnualRegistration Read()
    {
        // Absent coverage leaves the registration unknown. An invalid supplied roster fails preparation.
        if (!Godot.FileAccess.FileExists(ResourcePath)) return null;
        try
        {
            return Parse(Godot.FileAccess.GetFileAsString(ResourcePath));
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"{ResourcePath}{error.Path}: invalid registration data", error);
        }
    }

    private static WorldAnnualRegistration Parse(string json)
    {
        var roster = JsonSerializer.Deserialize<Roster>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (roster?.SchemaVersion != SchemaVersion || roster.Entries == null)
            throw new InvalidDataException($"{ResourcePath}: missing entries or unknown schema");
        var parsed = new List<Entry>(roster.Entries.Length);
        for (int i = 0; i < roster.Entries.Length; i++)
        {
            var row = roster.Entries[i];
            string region = EconomicRegionCatalog.ForEconomy(row?.EconomyId);
            if (row == null || !IsEconomyId(row.EconomyId) || !EconomicRegionCatalog.IsActive(region) ||
                row.EffectiveFrom == default || row.EffectiveUntil is DateOnly until && until <= row.EffectiveFrom ||
                string.IsNullOrWhiteSpace(row.SourceId))
                throw new InvalidDataException($"{ResourcePath}/entries/{i}: invalid economy, region, dates or source");
            parsed.Add(new(row.EconomyId, region, row.EffectiveFrom, row.EffectiveUntil, row.SourceId));
        }

        var entries = parsed.OrderBy(row => row.EconomyId, StringComparer.Ordinal).ThenBy(row => row.From).ToImmutableArray();
        for (int i = 1; i < entries.Length; i++)
            if (entries[i].EconomyId == entries[i - 1].EconomyId &&
                (entries[i - 1].Until == null || entries[i].From < entries[i - 1].Until.Value))
                throw new InvalidDataException($"{ResourcePath}/entries/{entries[i].EconomyId}: overlapping registration evidence");
        return new(entries);
    }
}
