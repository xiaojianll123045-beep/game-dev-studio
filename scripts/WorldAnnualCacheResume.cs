using System;
using System.Linq;
using System.Threading;

internal static partial class WorldAnnualEngine
{
    private sealed record CachedHistory(Checkpoint State, WorldAnnualYear[] Years, string OpeningHash);
    internal static string CacheNumericFingerprint(string rules = RulesVersion) =>
        NumericKey(Prepare(FirstYear, 0, rulesVersion: rules).DataFingerprint, rules);
    private static string NumericKey(string data, string rules) => Fingerprint(new { data, RulesVersion = rules, ClassificationVersion,
        GameChoices.Value.Genres, GameChoices.Value.Themes, algorithm = UsesPooledOpening(rules) ? 6 : UsesIndependentOs(rules) ? 5 : 4 });
    private static WorldAnnualCacheStore.Identity HistoryIdentity(WorldAnnualRequest request) =>
        WorldAnnualCacheStore.CreateIdentity(request.WorldSeed, NumericKey(request.DataFingerprint, request.RulesVersion), request.ModFingerprint);
    private static string HistoryKey(int year) => FormattableString.Invariant($"annual-{year}");
    // Separate payload from the resumable checkpoint, but keep the same store and pruning identity.
    private static string OpeningKey(int year) => FormattableString.Invariant($"opening-v1-{year}");

    internal static void ClearOpeningForRetry(WorldAnnualRequest request)
    {
        var identity = HistoryIdentity(request);
        WorldAnnualCacheStore.RemoveEntry(OpeningKey(request.StartYear), identity);
        if (UsesPooledOpening(request.RulesVersion)) return;
        foreach (int year in WorldOpening.Years.Where(y => y > FirstYear && y <= request.StartYear))
            WorldAnnualCacheStore.RemoveEntry(HistoryKey(year), identity);
    }

    // The worker protocol only handles built-in scenario inputs. Do not reuse this entry for
    // in-process scenario Mods or calibration requests with substituted inputs.
    private static bool CanCacheWorkerOpening(WorldAnnualRequest request) =>
        request.StartYear > FirstYear && UsesIndependentOs(request.RulesVersion) && request.ModFingerprint == "none" &&
        ReferenceEquals(request.Inputs, Prepared.Value.Inputs) && request.Registration is { HasEvidence: true } registry &&
        request.DataFingerprint == InputFingerprint(Prepared.Value.Fingerprint, request.RulesVersion, registry);

    internal static WorldAnnualCandidate TryLoadWorkerOpening(WorldAnnualRequest request, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (!CanCacheWorkerOpening(request)) return null;
        try
        {
            if (!WorldAnnualCacheStore.TryLoad<WorldAnnualCandidate>(OpeningKey(request.StartYear), HistoryIdentity(request), out var saved))
                return null;
            cancel.ThrowIfCancellationRequested();
            ValidateWorkerOpening(request, saved);
            cancel.ThrowIfCancellationRequested();
            Godot.GD.Print($"[AnnualCache] opening hit {request.StartYear}");
            return saved;
        }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
        {
            Godot.GD.PushWarning($"[AnnualCache] opening {request.StartYear}: {e.Message}");
            return null;
        }
    }

    internal static void SaveWorkerOpening(WorldAnnualRequest request, WorldAnnualCandidate candidate, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (!CanCacheWorkerOpening(request)) return;
        try
        {
            if (WorldAnnualCacheStore.TrySave(OpeningKey(request.StartYear), HistoryIdentity(request), candidate))
                Godot.GD.Print($"[AnnualCache] opening saved {request.StartYear}");
        }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
        {
            // The worker already published the requested result. Cache failures do not fail the job.
            Godot.GD.PushWarning($"[AnnualCache] opening save {request.StartYear}: {e.Message}");
        }
    }

    private static Simulation TryResumeHistory(WorldAnnualRequest request, WorldAnnualYear[] years,
        CancellationToken cancel, out int completed)
    {
        completed = 0;
        var identity = HistoryIdentity(request);
        foreach (int from in WorldOpening.Years.Where(y => y > FirstYear && y <= request.StartYear).OrderDescending())
        {
            cancel.ThrowIfCancellationRequested();
            if (!WorldAnnualCacheStore.TryLoad<CachedHistory>(HistoryKey(from), identity, out var saved)) continue;
            try
            {
                if (saved?.State?.ClosedYear != from - 1 || saved.Years?.Length != from - FirstYear) continue;
                var resumed = new Simulation(request, initializeBaseline: false);
                resumed.RestoreCheckpoint(saved.State);
                if (Fingerprint(resumed.Opening(new DateOnly(from, 1, 1))) != saved.OpeningHash) continue;
                for (int i = 0; i < saved.Years.Length; i++)
                {
                    var row = saved.Years[i];
                    if (row.Year != FirstYear + i || row.ObservationHash != ObservationHash(row) ||
                        !ValidQuarters(row, row.Year >= from - 5)) throw Invalid("cache", "bad annual observation");
                    if (row.Year < request.StartYear - 5 && row.Quarters != null)
                    {
                        row = row with { Quarters = null };
                        row = row with { ObservationHash = ObservationHash(row) };
                    }
                    years[i] = row;
                }
                completed = saved.Years.Length;
                Godot.GD.Print($"[AnnualCache] resume {from} -> {request.StartYear}");
                return resumed;
            }
            catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
            {
                Godot.GD.PushWarning($"[AnnualCache] {from}: {e.Message}");
            }
        }
        return null;
    }

    private static void SaveHistory(WorldAnnualRequest request, Simulation simulation, WorldAnnualYear[] years,
        string hash, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        SaveCheckpoint(request, simulation.CaptureCheckpoint(), years, hash, cancel);
    }

    private static WorldAnnualYear[] HistoryFor(WorldAnnualYear[] all, int cutoff)
    {
        var copy = all[..(cutoff - FirstYear)];
        for (int i = 0; i < copy.Length - 5; i++)
        {
            if (copy[i].Quarters == null) continue;
            var row = copy[i] with { Quarters = null };
            copy[i] = row with { ObservationHash = ObservationHash(row) };
        }
        return copy;
    }

    private static void SaveCheckpoint(WorldAnnualRequest request, Checkpoint state, WorldAnnualYear[] years,
        string hash, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        int year = state.ClosedYear + 1;
        var data = new CachedHistory(state, years, hash);
        if (WorldAnnualCacheStore.TrySave(HistoryKey(year), HistoryIdentity(request), data))
            Godot.GD.Print($"[AnnualCache] saved {year}");
    }
}
