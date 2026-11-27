using Godot;
using Steamworks;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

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

    // Called on the Godot main thread by the owner of SteamAPI's lifetime.
    internal static void OnSteamInitialized()
    {
        if (_running || !SteamManager.Initialized) return;
        _running = true;
        _elapsed = 0;
        ModManager.UpdateWorkshop(ReadInstalled());
    }

    internal static void Tick(double delta)
    {
        if (!_running) return;
        _elapsed += delta;
        if (_elapsed < PollIntervalSeconds) return;
        _elapsed = 0;
        ModManager.UpdateWorkshop(ReadInstalled());
    }

    internal static void OnSteamShutdown()
    {
        _running = false;
        _elapsed = 0;
        ModManager.UpdateWorkshop(new());
    }

    internal static List<WorkshopInstall> ReadInstalled()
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
                if (!File.Exists(Path.Combine(folder, "mod.json"))) continue;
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
