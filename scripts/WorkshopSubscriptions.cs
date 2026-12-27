using Godot;
using Steamworks;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

internal sealed record WorkshopInstall(ulong PublishedId, string Folder, uint UpdatedAt)
{
    // Local discovery skips dot-prefixed folders. A local numeric folder can never
    // donate its enabled flag, sandbox permissions or risk confirmation to this item.
    internal const string IdPrefix = ".workshop-";
    public string ModId => IdPrefix + PublishedId;
}

internal static class WorkshopSubscriptions
{
    private const EItemState Ready = EItemState.k_EItemStateSubscribed | EItemState.k_EItemStateInstalled;
    private const EItemState Unavailable = EItemState.k_EItemStateNeedsUpdate | EItemState.k_EItemStateDownloading
        | EItemState.k_EItemStateDownloadPending | EItemState.k_EItemStateDisabledLocally | EItemState.k_EItemStateLegacyItem;

    private const double PollIntervalSeconds = 5;
    private static bool _running;
    private static double _elapsed;
    private static long _generation, _probeGeneration;
    private static Task<List<WorkshopInstall>> _probe;

    // Called on the Godot main thread by the owner of SteamAPI's lifetime.
    internal static void OnSteamInitialized()
    {
        if (_running || !SteamManager.Initialized) return;
        _running = true;
        _generation++;
        _elapsed = 0;
        ModManager.UpdateWorkshop(ReadInstalled());
    }

    internal static void Tick(double delta)
    {
        if (!_running) return;
        _elapsed = Math.Min(PollIntervalSeconds, _elapsed + delta);
        if (_probe is { IsCompleted: true } completed)
        {
            _probe = null;
            try
            {
                var installed = completed.GetAwaiter().GetResult(); // Already complete; never wait on disk here.
                if (_probeGeneration == _generation) ModManager.UpdateWorkshop(installed);
            }
            catch (Exception ex) { GD.PushWarning($"[Workshop] Cannot check manifests: {ex.Message}"); }
        }
        if (!_running || _probe != null || _elapsed < PollIntervalSeconds) return;
        _elapsed = 0;
        var candidates = ReadCandidates();
        if (candidates.Count == 0) { ModManager.UpdateWorkshop(candidates); return; }
        _probeGeneration = _generation;
        _probe = Task.Run(() => FilterManifests(candidates));
    }

    internal static void OnSteamShutdown()
    {
        _running = false;
        _generation++; // Leave an in-flight task owned until it finishes; never publish its old result.
        _elapsed = 0;
        ModManager.UpdateWorkshop(new());
    }

    // Boot discovery must be ready before enabled mods are applied. Periodic polling never calls this.
    internal static List<WorkshopInstall> ReadInstalled() => FilterManifests(ReadCandidates());

    private static List<WorkshopInstall> FilterManifests(List<WorkshopInstall> candidates)
    {
        candidates.RemoveAll(static item => !File.Exists(Path.Combine(item.Folder, "mod.json")));
        return candidates;
    }

    private static List<WorkshopInstall> ReadCandidates()
    {
        var installed = new List<WorkshopInstall>();
        if (!_running || !SteamManager.Initialized) return installed;
        try
        {
            uint capacity = SteamUGC.GetNumSubscribedItems(bIncludeLocallyDisabled: false);
            if (capacity == 0) return installed;
            var ids = new PublishedFileId_t[capacity];
            uint count = SteamUGC.GetSubscribedItems(ids, capacity, bIncludeLocallyDisabled: false);
            foreach (var id in ids.Take((int)Math.Min(count, capacity)).Distinct().OrderBy(id => id.m_PublishedFileId))
            {
                if (id.m_PublishedFileId == 0) continue;
                var state = (EItemState)SteamUGC.GetItemState(id);
                if ((state & Ready) != Ready || (state & Unavailable) != 0) continue;
                if (!SteamUGC.GetItemInstallInfo(id, out _, out string folder, 32768, out uint updatedAt)) continue;
                if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder)) continue;
                folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).Replace('\\', '/');
                installed.Add(new WorkshopInstall(id.m_PublishedFileId, folder, updatedAt));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        {
            GD.PushWarning($"[Workshop] Cannot read subscriptions: {ex.Message}");
            installed.Clear();
        }
        return installed;
    }
}
