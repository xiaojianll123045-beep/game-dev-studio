using Godot;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Environment = System.Environment;
using Thread = System.Threading.Thread;

public partial class AnnualWorker : Node
{
    private const string WorkerFlag = "--annual-worker";
    private const string JobsDirectory = "user://annual-jobs";

    internal static bool IsWorkerLaunch() => DisplayServer.GetName() == "headless" &&
        OS.GetCmdlineUserArgs().FirstOrDefault() == WorkerFlag;

    // Scenario patches may depend on the parent's resolved Mod order, approval, and Workshop catalog.
    internal static bool RequiresInProcessMods() => ModManager.LoadedMods.Any(mod =>
        ModManager.IsEnabled(mod) && (mod.IsData || mod.HasScripts) &&
        Godot.FileAccess.FileExists(mod.Folder + "/" + IndustryScenarioMods.FileName));

    public override void _Ready()
    {
        int exit = 1;
        try
        {
            Run(OS.GetCmdlineUserArgs());
            exit = 0;
        }
        catch (Exception error)
        {
            GD.PrintErr($"[AnnualWorker] {error}");
        }
        GetTree().Quit(exit);
    }

    private static void Run(string[] args)
    {
        if (!IsWorkerLaunch() || args.Length != 8 || args[1].Length != 32 ||
            !Guid.TryParseExact(args[1], "N", out var nonce) || nonce == Guid.Empty ||
            !int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out int year) ||
            !ulong.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out ulong seed) ||
            (args[4] != "none" && !IsFingerprint(args[4])) || !IsFingerprint(args[5]) ||
            !int.TryParse(args[6], NumberStyles.None, CultureInfo.InvariantCulture, out int parentPid) ||
            parentPid <= 0 || parentPid == Environment.ProcessId)
            throw new ArgumentException("Invalid annual worker launch arguments.");

        using var parent = Process.GetProcessById(parentPid);
        using var parentLost = new CancellationTokenSource();
        using var finished = new ManualResetEventSlim();
        if (parent.HasExited || parent.StartTime > ProcessStartTime())
            throw new OperationCanceledException("Annual worker parent has already exited.");

        // Independent of scene frames and progress callbacks, including during startup and serialization.
        var watchdog = new Thread(() => WatchParent(parent, parentLost, finished)) { IsBackground = true };
        watchdog.Start();
        try
        {
            var cancel = parentLost.Token;
            ModManager.Init();
            cancel.ThrowIfCancellationRequested();
            var modFingerprint = GameManager.AnnualOpeningModFingerprint();
            if (!string.Equals(modFingerprint, args[4], StringComparison.Ordinal))
                throw new InvalidDataException("Annual worker Mod fingerprint mismatch.");
            if (modFingerprint != "none" || RequiresInProcessMods())
                throw new InvalidOperationException("Annual scenario Mods require in-process generation.");
            var request = WorldAnnualEngine.Prepare(year, seed, modFingerprint, rulesVersion: args[7]);
            if (!string.Equals(request.DataFingerprint, args[5], StringComparison.Ordinal))
                throw new InvalidDataException("Annual worker data fingerprint mismatch.");

            var candidate = WorldAnnualEngine.GenerateOpening(request, PrintProgress, cancel, useCache: true);
            Publish(nonce, candidate, cancel);
            // Also seeds the exact-opening cache when generation resumed an older same-year checkpoint.
            WorldAnnualEngine.SaveWorkerOpening(request, candidate, cancel);
        }
        finally
        {
            finished.Set();
            watchdog.Join();
        }
        parentLost.Token.ThrowIfCancellationRequested();
        if (parent.HasExited) throw new OperationCanceledException("Annual worker parent has exited.");
    }

    private static DateTime ProcessStartTime()
    {
        using var self = Process.GetCurrentProcess();
        return self.StartTime;
    }

    private static void WatchParent(Process parent, CancellationTokenSource parentLost, ManualResetEventSlim finished)
    {
        try
        {
            while (!finished.IsSet && !parent.WaitForExit(250)) { }
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            // If we can no longer verify the parent handle, stop processing the job.
        }
        if (finished.IsSet) return;
        parentLost.Cancel();
        if (finished.Wait(TimeSpan.FromSeconds(2))) return;

        // Godot owns the CLR. Force-stop only this orphan if cooperative cancellation is blocked.
        using var self = Process.GetCurrentProcess();
        self.Kill();
    }

    private static bool IsFingerprint(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);

    private static void PrintProgress(WorldAnnualProgress report)
    {
        string line = "ANNUAL_PROGRESS " + JsonSerializer.Serialize(report);
        // Windows release exports have no console. Write directly to the inherited stdout pipe.
        if (Console.IsOutputRedirected)
        {
            Console.Out.WriteLine(line);
            Console.Out.Flush();
        }
        else GD.Print(line);
    }

    private static void Publish(Guid nonce, WorldAnnualCandidate candidate, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var directory = Directory.CreateDirectory(ProjectSettings.GlobalizePath(JobsDirectory));
        if (directory.LinkTarget != null || (directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The annual jobs directory cannot be a filesystem link.");
        string output = Path.Combine(directory.FullName, nonce.ToString("N") + ".json");
        string temporary = output + ".tmp";
        bool ownsTemporary = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.None))
            {
                ownsTemporary = true;
                JsonSerializer.Serialize(stream, candidate);
                stream.Flush(flushToDisk: true);
            }
            cancel.ThrowIfCancellationRequested();
            File.Move(temporary, output);
            ownsTemporary = false;
        }
        finally
        {
            if (ownsTemporary)
            {
                try { File.Delete(temporary); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
