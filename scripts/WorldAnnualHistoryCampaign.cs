using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorldAnnualHistoryState AnnualHistory { get; set; }
}

public sealed class WorldAnnualHistoryState
{
    private const int CurrentVersion = 1;

    [JsonRequired] public int Version { get; init; } = CurrentVersion;
    [JsonRequired] public int StartYear { get; init; }
    [JsonRequired] public ulong WorldSeed { get; init; }
    [JsonRequired] public string RulesVersion { get; init; }
    [JsonRequired] public string DataFingerprint { get; init; }
    [JsonRequired] public string ModFingerprint { get; init; }
    [JsonRequired] public string GenerationId { get; init; }
    [JsonRequired] public string SnapshotHash { get; init; }
    [JsonInclude, JsonRequired] internal WorldAnnualYear[] Years { get; init; }
    [JsonInclude, JsonRequired] internal WorldAnnualSnapshot Snapshot { get; init; }
    internal WorldAnnualRegion[] OpeningRegions => Snapshot?.Regions;
    [JsonInclude] internal WorldMapArchive MapArchive { get; set; }

    internal static WorldAnnualHistoryState From(WorldAnnualCandidate candidate) => new()
    {
        StartYear = candidate.Cutoff.Year,
        WorldSeed = candidate.WorldSeed,
        RulesVersion = candidate.RulesVersion,
        DataFingerprint = candidate.DataFingerprint,
        ModFingerprint = candidate.ModFingerprint,
        GenerationId = candidate.GenerationId,
        SnapshotHash = candidate.SnapshotHash,
        Years = candidate.Years,
        Snapshot = candidate.Snapshot,
        MapArchive = WorldMapData.FromOpening(candidate)
    };

    [JsonIgnore] internal string WriteValidationDigest { get; set; }
    [ThreadStatic] private static string lastCheckedHistory;

    internal void Validate(int openingYear, int lastSettledMonth)
    {
        if (Version != CurrentVersion || !WorldOpening.Years.Contains(openingYear) || StartYear != openingYear ||
            MapArchive != null && (MapArchive.OpeningYear != openingYear ||
                MapArchive.ClosedYears.Any(row => row.Period.Year - openingYear >= lastSettledMonth / 12)))
            throw new JsonException("Invalid annual world history header or closed-year watermark");
        string digest = WriteValidationDigest;
        WriteValidationDigest = null;
        if (digest != null && digest == lastCheckedHistory) return;
        try
        {
            // Revalidate frozen inputs and identity using the save, without re-simulating or reading current data files.
            WorldAnnualEngine.Validate(new(new DateOnly(openingYear, 1, 1), Snapshot, Years, RulesVersion,
                DataFingerprint, ModFingerprint, WorldSeed, GenerationId, SnapshotHash));
            if (digest != null) lastCheckedHistory = digest;
        }
        catch (Exception error) when (error is System.IO.InvalidDataException or ArgumentException or InvalidOperationException or OverflowException)
        {
            throw new JsonException($"Invalid frozen annual world history: {error.Message}", error);
        }
    }
}

public partial class GameManager
{
    internal WorldAnnualHistoryState AnnualHistory => Industry.AnnualHistory;
}
