using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

public partial class GameManager
{
    private WorldAnnualHistoryState _preparedAnnualOpening;
    private bool _preparingAnnualOpening;
    private ulong? _annualOpeningSeed;

    private static bool AnnualOpeningGuest => GlobalSettings.MultiplayerCareerSaves &&
        StudioMultiplayer.Instance is not { IsHost: true };

    private WorldAnnualRequest PrepareAnnualOpeningRequest(int year)
    {
        ulong seed = _annualOpeningSeed ??= Industry.Replay?.Seed ??
            BinaryPrimitives.ReadUInt64LittleEndian(RandomNumberGenerator.GetBytes(sizeof(ulong)));
        return WorldAnnualEngine.PrepareCareerOpening(year, seed, AnnualOpeningModFingerprint(),
            hasScenarioMods: AnnualWorker.RequiresInProcessMods());
    }

    internal static string AnnualOpeningModFingerprint()
    {
        var inputs = ModManager.LoadedMods.Where(mod => ModManager.IsEnabled(mod) && mod.IsData)
            .OrderBy(mod => mod.Id, StringComparer.Ordinal).Select(mod => {
                string path = mod.Folder + "/" + IndustryScenarioMods.FileName;
                return Godot.FileAccess.FileExists(path) ? new { mod.Id, mod.Version, Content = Godot.FileAccess.GetFileAsString(path) } : null;
            }).Where(input => input != null).ToArray();
        return inputs.Length == 0 ? "none" : Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(inputs)));
    }

    internal async Task PrepareAnnualCareerOpeningAsync(int year, Action<WorldAnnualProgress> progress, CancellationToken cancel, bool retry = false)
    {
        if (_careerInitialized || GlobalSettings.LoadGame || AnnualOpeningGuest || _preparingAnnualOpening)
            throw new InvalidOperationException("Annual history preparation requires an uncommitted host career");
        _preparingAnnualOpening = true;
        _preparedAnnualOpening = null;
        try
        {
            cancel.ThrowIfCancellationRequested();
            if (year != WorldAnnualEngine.FirstYear)
                progress?.Invoke(new(WorldAnnualStage.Environment, WorldAnnualEngine.FirstYear, 0, year - WorldAnnualEngine.FirstYear));
            // Prepare reads packaged data on the scene thread. Only the immutable request crosses to the worker.
            await ToSignal(GetTree(), Godot.SceneTree.SignalName.ProcessFrame);
            cancel.ThrowIfCancellationRequested();
            var request = PrepareAnnualOpeningRequest(year);
            if (retry) WorldAnnualEngine.ClearOpeningForRetry(request);
            var pending = new ConcurrentQueue<WorldAnnualProgress>();
            var launch = AnnualWorkerClient.Create(request);
            var work = Task.Run(() => {
                var result = launch == null ? WorldAnnualEngine.GenerateOpening(request, pending.Enqueue, cancel, useCache: true)
                    : launch.Generate(request, pending, cancel);
                cancel.ThrowIfCancellationRequested();
                return BuildAnnualOpening(result);
            }, cancel);
            try
            {
                while (!work.IsCompleted)
                {
                    await ToSignal(GetTree(), Godot.SceneTree.SignalName.ProcessFrame);
                    while (pending.TryDequeue(out var report))
                        if (!cancel.IsCancellationRequested) progress?.Invoke(report);
                }
                var history = await work;
                cancel.ThrowIfCancellationRequested();
                while (pending.TryDequeue(out var finalReport)) progress?.Invoke(finalReport);
                cancel.ThrowIfCancellationRequested();
                _preparedAnnualOpening = history;
            }
            finally
            {
                // Observe worker errors if a cancellation or progress handler ended the scene-side loop.
                if (!work.IsCompletedSuccessfully)
                    _ = work.ContinueWith(fault => { _ = fault.Exception; }, CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        finally { _preparingAnnualOpening = false; }
    }

    private static WorldAnnualHistoryState BuildAnnualOpening(WorldAnnualCandidate candidate)
    {
        var history = WorldAnnualHistoryState.From(candidate);
        ValidateAnnualIndustryHandoff(history);
        return history;
    }

    private WorldAnnualHistoryState TakeAnnualCareerOpening(int year)
    {
        if (_preparedAnnualOpening?.StartYear != year)
            _preparedAnnualOpening = BuildAnnualOpening(WorldAnnualEngine.GenerateOpening(PrepareAnnualOpeningRequest(year), useCache: true));
        var history = _preparedAnnualOpening;
        _preparedAnnualOpening = null;
        return history;
    }

    private void CaptureAnnualCareerClose()
    {
        if (GameMonth <= 0 || GameMonth % 12 != 0 || Kernel.Month != GameMonth ||
            Kernel.InFlight.HasValue || Industry.LastMonth != GameMonth || AnnualHistory?.MapArchive is not { } archive) return;
        int year = CalendarYearAt(GameMonth - 1);
        AnnualHistory.MapArchive = archive.WithClosedYear(CaptureWorldMapPeriod(WorldMapPeriod.YearEnd(year)));
    }
}
