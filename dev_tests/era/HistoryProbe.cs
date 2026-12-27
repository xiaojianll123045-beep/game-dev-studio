#if DEBUG
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class HistoryProbe : Node
{
    private const ulong ReplaySeed = 701;
    private const int OpeningYear = 2010;
    private const int CheckpointYear = 2000;

    public override void _Ready()
    {
        try
        {
            if (!SteamManager.QaIsolationActive) throw new InvalidOperationException("QA isolation required");
            var defaultSeed = WorldAnnualCacheStore.GetOrCreateDefaultWorldSeed();
            var staleIdentity = WorldAnnualCacheStore.CreateIdentity(defaultSeed, "stale", "none");
            if (!WorldAnnualCacheStore.TrySave("obsolete", staleIdentity, "probe"))
                throw new InvalidOperationException("Could not seed stale cache entry");
            WorldAnnualCacheStore.PruneIncompatible(WorldAnnualEngine.CacheNumericFingerprint(), "none");
            if (WorldAnnualCacheStore.TryLoad<string>("obsolete", staleIdentity, out _))
                throw new InvalidOperationException("Stale cache entry survived pruning");
            if (!WorldAnnualCacheStore.ClearHistory()) throw new InvalidOperationException("Could not clear history cache");

            int firstYear = WorldAnnualEngine.FirstYear;
            var cold = Generate("COLD", OpeningYear, useCache: false, firstYear);
            CheckServicePools(cold.Snapshot, OpeningYear);
            var coldWorld = Replay("COLD", OpeningYear, cold.Years, cold.Snapshot.ServicePools);
            string coldJson = JsonSerializer.Serialize(coldWorld);

            // Seed checkpoints only through 2000, so 2010 must resume and calculate additional years.
            Generate("SEED CACHE", CheckpointYear, useCache: true, firstYear);
            var resumed = Generate("RESUME CACHE", OpeningYear, useCache: true, CheckpointYear);
            var resumedWorld = Replay("RESUME CACHE", OpeningYear, resumed.Years, resumed.Snapshot.ServicePools);
            CheckAnnual(cold, resumed, "resumed checkpoint");
            CheckJson(coldJson, resumedWorld, "2010 resumed checkpoint");

            var sameYear = Generate("SAME-YEAR CACHE", OpeningYear, useCache: true, OpeningYear);
            var sameYearWorld = Replay("SAME-YEAR CACHE", OpeningYear, sameYear.Years, sameYear.Snapshot.ServicePools);
            CheckAnnual(cold, sameYear, "same-year cache");
            CheckJson(coldJson, sameYearWorld, "2010 same-year cache");

            foreach (int year in new[] { 1980, 1990, CheckpointYear })
            {
                int length = year - firstYear;
                var cached = Generate("PREFIX CACHE", year, useCache: true, year);
                if (!cached.YearHashes.SequenceEqual(cold.YearHashes.Take(length)))
                    throw new InvalidOperationException($"Annual history prefix differs for {year}");
                CheckServicePools(cached.Snapshot, year);
                // Quarter observations depend on the opening year. Both replays cut off in the same year.
                var prefixWorld = Replay("COLD PREFIX", year, cold.Years[..length]);
                var cachedWorld = Replay("CACHED PREFIX", year, cached.Years);
                CheckJson(JsonSerializer.Serialize(prefixWorld), cachedWorld, $"{year} history prefix");
            }

            CheckAnnualSave(cold);
            CheckSaveAndContinue(coldWorld, coldJson);
            GD.Print($"HISTORY CACHE PASS {cold.SnapshotHash}");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.Print($"HISTORY CACHE FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private static WorldAnnualCandidate Generate(string path, int year, bool useCache, int expectedFirstYear)
    {
        var request = WorldAnnualEngine.Prepare(year, ReplaySeed);
        int closedYears = 0, firstProgressYear = 0;
        var timer = Stopwatch.StartNew();
        var candidate = WorldAnnualEngine.GenerateOpening(request, progress =>
        {
            if (firstProgressYear == 0) firstProgressYear = progress.Year;
            if (progress.Stage == WorldAnnualStage.Closed) closedYears++;
        }, useCache: useCache);
        GD.Print($"ANNUAL {path} year={year} first={firstProgressYear} closed={closedYears} annualMs={timer.ElapsedMilliseconds}");
        if (firstProgressYear != expectedFirstYear || closedYears != year - expectedFirstYear)
            throw new InvalidOperationException($"Unexpected annual cache path for {path}/{year}");
        return candidate;
    }

    private static L3World Replay(string path, int year, WorldAnnualYear[] years, WorldAnnualServicePool[] pools = null)
    {
        var timer = Stopwatch.StartNew();
        var world = L3World.ReplayHistory(ReplaySeed, years);
        world.ImportAnnualServicePools(pools, year);
        timer.Stop();
        if (world.Month != 0) throw new InvalidOperationException($"{path}/{year} opened at month {world.Month}");
        world.ValidateLedger(0);
        var segments = world.Regions.SelectMany(region => region.Buckets).SelectMany(bucket => bucket.Segments).ToArray();
        if (segments.Any(segment => segment.Month > 0))
            throw new InvalidOperationException($"{path}/{year} contains a segment dated after the opening month");
        GD.Print($"L3 {path} year={year} firms={world.ActiveCount} ranges={segments.Length} replayMs={timer.ElapsedMilliseconds}");
        return world;
    }

    private static void CheckAnnual(WorldAnnualCandidate expected, WorldAnnualCandidate actual, string path)
    {
        if (expected.SnapshotHash != actual.SnapshotHash || !expected.YearHashes.SequenceEqual(actual.YearHashes))
            throw new InvalidOperationException($"Annual history differs for {path}");
        CheckServicePoolEquality(expected.Snapshot, actual.Snapshot, path);
    }

    private static void CheckServicePools(WorldAnnualSnapshot snapshot, int year)
    {
        var pools = snapshot.ServicePools ?? Array.Empty<WorldAnnualServicePool>();
        if (year == OpeningYear && pools.Length == 0)
            throw new InvalidOperationException($"Missing annual service pools for {year}");
        var regionIds = snapshot.Regions.Select(region => region.RegionId).ToHashSet(StringComparer.Ordinal);
        string previousEconomy = null;
        foreach (var pool in pools)
        {
            if (pool == null || !regionIds.Contains(pool.RegionId) || string.IsNullOrWhiteSpace(pool.EconomyId) ||
                EconomicRegionCatalog.ForEconomy(pool.EconomyId) != pool.RegionId ||
                StringComparer.Ordinal.Compare(previousEconomy, pool.EconomyId) >= 0 ||
                pool.Count <= 0 || pool.Staff < 0 || pool.Cash < 0m || pool.Revenue < 0m ||
                pool.FirstYear < WorldAnnualEngine.FirstYear || pool.FirstYear >= year)
                throw new InvalidOperationException($"Invalid annual service pools for {year}");
            previousEconomy = pool.EconomyId;
        }

        var firms = snapshot.Firms.ToLookup(firm => firm.RegionId, StringComparer.Ordinal);
        var pooledStaff = pools.ToLookup(pool => pool.RegionId, StringComparer.Ordinal);
        foreach (var region in snapshot.Regions)
        {
            var named = firms[region.RegionId];
            if (region.ActiveFirms != named.Count(firm => firm.Active) ||
                region.Employed != named.Sum(firm => (long)firm.Staff) + pooledStaff[region.RegionId].Sum(pool => pool.Staff))
                throw new InvalidOperationException($"Service employment differs for {region.RegionId}/{year}");
        }
        GD.Print($"ANNUAL SERVICES year={year} rows={pools.Length} count={pools.Sum(pool => pool.Count)} staff={pools.Sum(pool => pool.Staff)}");
    }

    private static void CheckServicePoolEquality(WorldAnnualSnapshot expected, WorldAnnualSnapshot actual, string path)
    {
        var left = expected.ServicePools;
        var right = actual.ServicePools;
        if (left == null ? right != null : right == null || !left.SequenceEqual(right))
            throw new InvalidOperationException($"Annual service pool fields differ for {path}");
    }

    private static void CheckAnnualSave(WorldAnnualCandidate candidate)
    {
        var history = WorldAnnualHistoryState.From(candidate);
        using var payload = new MemoryStream();
        SavePayload.Write(payload, stream => JsonSerializer.Serialize(stream, history));
        payload.Position = 0;
        using var stream = SavePayload.OpenPayload(payload);
        var loaded = JsonSerializer.Deserialize<WorldAnnualHistoryState>(stream)
            ?? throw new JsonException("Missing saved annual history");
        loaded.Validate(OpeningYear, 0);
        if (loaded.SnapshotHash != candidate.SnapshotHash || !loaded.Years.Select(year => year.Hash).SequenceEqual(candidate.YearHashes))
            throw new InvalidOperationException("Saved annual history hashes differ");
        CheckServicePoolEquality(candidate.Snapshot, loaded.Snapshot, "annual history save/load");
        GD.Print($"ANNUAL SAVE/LOAD PASS bytes={payload.Length}");
    }

    private static void CheckJson(string expected, L3World actual, string path)
    {
        if (expected != JsonSerializer.Serialize(actual))
            throw new InvalidOperationException($"L3 JSON differs for {path}");
    }

    private static void CheckSaveAndContinue(L3World original, string openingJson)
    {
        const int months = 12;
        using var payload = new MemoryStream();
        SavePayload.Write(payload, openingJson);
        payload.Position = 0;
        using var document = SavePayload.ReadDocument(payload);
        var loaded = document.RootElement.Deserialize<L3World>() ?? throw new JsonException("Missing saved L3 world");
        loaded.ValidateLedger(0);
        CheckJson(openingJson, loaded, "opening save/load");

        var timer = Stopwatch.StartNew();
        for (int month = 1; month <= months; month++)
        {
            original.Advance(month);
            loaded.Advance(month);
            if (original.Month != month || loaded.Month != month)
                throw new InvalidOperationException($"L3 world did not settle month {month}");
            original.ValidateLedger(month);
            loaded.ValidateLedger(month);
            CheckJson(JsonSerializer.Serialize(original), loaded, $"save/load continuation month {month}");
        }
        GD.Print($"L3 SAVE/LOAD PASS months={months} bytes={payload.Length} continuationMs={timer.ElapsedMilliseconds}");
    }
}
#endif
