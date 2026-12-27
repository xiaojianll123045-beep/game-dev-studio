using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;

internal sealed record AnnualWorkerClient(ProcessStartInfo Info, string Output)
{
    internal static AnnualWorkerClient Create(WorldAnnualRequest request)
    {
        if (request.ModFingerprint != "none" || AnnualWorker.RequiresInProcessMods()) return null;
        string nonce = Guid.NewGuid().ToString("N");
        string output = Godot.ProjectSettings.GlobalizePath("user://annual-jobs/" + nonce + ".json");
        var info = new ProcessStartInfo(Godot.OS.GetExecutablePath()) { UseShellExecute = false,
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        var args = info.ArgumentList;
        args.Add("--headless");
        if (Godot.OS.HasFeature("editor")) { args.Add("--path"); args.Add(Godot.ProjectSettings.GlobalizePath("res://")); }
        args.Add("--log-file"); args.Add(Godot.ProjectSettings.GlobalizePath("user://annual-worker.log"));
        // Release templates reject scene overrides. The default menu routes worker launches.
        args.Add("--"); args.Add("--annual-worker"); args.Add(nonce);
        args.Add(request.StartYear.ToString(CultureInfo.InvariantCulture));
        args.Add(request.WorldSeed.ToString(CultureInfo.InvariantCulture));
        args.Add(request.ModFingerprint); args.Add(request.DataFingerprint);
        args.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        args.Add(request.RulesVersion);
        return new(info, output);
    }

    internal WorldAnnualCandidate Generate(WorldAnnualRequest request, ConcurrentQueue<WorldAnnualProgress> queue, CancellationToken token)
    {
        const string prefix = "ANNUAL_PROGRESS ";
        int total = request.StartYear - WorldAnnualEngine.FirstYear;
        // Campaign boot calls Generate on its background task. A hit avoids starting Godot and
        // restoring a simulation checkpoint just to rebuild the same opening.
        if (WorldAnnualEngine.TryLoadWorkerOpening(request, token) is { } cached)
        {
            queue.Enqueue(new(WorldAnnualStage.ReadingResult, request.StartYear, total, total));
            return cached;
        }
        token.ThrowIfCancellationRequested();
        queue.Enqueue(new(WorldAnnualStage.StartingWorker,request.StartYear,0,total));
        using var child = new Process { StartInfo = Info };
        string error = null;
        child.ErrorDataReceived += (_, e) => { if (e.Data != null) error ??= e.Data; };
        child.OutputDataReceived += (_, e) => {
            if (e.Data?.StartsWith(prefix, StringComparison.Ordinal) != true) return;
            try { if (JsonSerializer.Deserialize<WorldAnnualProgress>(e.Data.AsSpan(prefix.Length)) is { } p) queue.Enqueue(p); }
            catch (JsonException) { }
        };
        token.ThrowIfCancellationRequested();
        if (!child.Start()) throw new IOException("Cannot start annual worker");
        try
        {
            child.BeginOutputReadLine(); child.BeginErrorReadLine();
            using var parent = Process.GetCurrentProcess();
            long peak = 0;
            while (!child.WaitForExit(150))
            {
                token.ThrowIfCancellationRequested();
                try { child.Refresh(); parent.Refresh(); peak = Math.Max(peak, child.WorkingSet64 + parent.WorkingSet64); }
                catch (InvalidOperationException) { }
            }
            child.WaitForExit();
            token.ThrowIfCancellationRequested();
            Godot.GD.Print($"ANNUAL_WORKER pid={child.Id} exit={child.ExitCode} combinedPeakMiB={peak / 1048576}");
            if (child.ExitCode != 0) throw new InvalidDataException($"Annual worker {child.ExitCode}: {error}");
            queue.Enqueue(new(WorldAnnualStage.ReadingResult,request.StartYear,total,total));
            using var stream = File.OpenRead(Output);
            var result = JsonSerializer.Deserialize<WorldAnnualCandidate>(stream);
            token.ThrowIfCancellationRequested();
            WorldAnnualEngine.ValidateWorkerOpening(request, result);
            token.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            if (!child.HasExited) { try { child.Kill(); } catch (InvalidOperationException) { } child.WaitForExit(); }
            foreach (var path in new[]{ Output, Output + ".tmp" })
                try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Godot.GD.PushWarning(e.Message); }
        }
    }
}
