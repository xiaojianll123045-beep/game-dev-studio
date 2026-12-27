using System;
using Godot;
using Steamworks;

// Application autoload: Steam callbacks must keep running across menu changes and pauses.
public partial class SteamManager : Node
{
    private const uint AppId = 4960250;
    public static bool Initialized { get; private set; }
    public static string GameLanguage { get; private set; }
    private bool _ownsApi;
    private LooseMediaLoader _looseMedia;
    // Autoload instances exist before Godot reads the main scene and its external resources.
    public SteamManager()
    {
        if (OS.HasFeature("editor") || !Godot.FileAccess.FileExists("res://project.binary") ||
            !System.IO.File.Exists(ProjectSettings.GlobalizePath("res://project.binary"))) return;
        _looseMedia = new LooseMediaLoader();
        ResourceLoader.AddResourceFormatLoader(_looseMedia, true);
        TreeExiting += () => ResourceLoader.RemoveResourceFormatLoader(_looseMedia);
    }

    public override void _Ready()
    {
        if (AnnualWorker.IsWorkerLaunch())
        {
            ProcessMode = ProcessModeEnum.Disabled;
            return;
        }
        ProcessMode = ProcessModeEnum.Always;
        if (Initialized) return;
#if DEBUG
        if (OS.GetEnvironment("GDT_QA_NO_STEAM") == "1")
        {
            if (!HasIsolatedQaProfile())
            {
                GD.PrintErr("[Steam] QA isolation rejected: require a plain .godot child profile, matching APPDATA/LOCALAPPDATA and isolated user://.");
                // Godot owns the embedded CLR. Managed Environment.Exit tears it down while
                // native startup is still on the stack. Stop before later autoloads can touch user://.
                StopRejectedQaProcess();
                return;
            }
            QaIsolationActive = true;
            GD.Print($"[Steam] QA isolation active; Steam API skipped; userDir={OS.GetUserDataDir()}");
        }
#endif
        if (DisplayServer.GetName() != "headless")
        {
            GlobalSettings.EnsureLoaded();
            Loc.InitBoot();
#if DEBUG
            if (QaIsolationActive && OS.GetEnvironment("GDT_MENU_TRACE") == "1") GlobalSettings.FirstLaunchEaNoticeSeen = true;
#endif
            if (!GlobalSettings.FirstLaunchEaNoticeSeen)
            {
                _waitingForNotice = true;
                return;
            }
        }
        InitializeSteam();
    }

#if DEBUG
    internal static bool QaIsolationActive { get; private set; }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", ExactSpelling = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    private static void StopRejectedQaProcess()
    {
        // -1 is Win32's current-process pseudohandle. Self-termination never returns on success.
        if (OperatingSystem.IsWindows()) TerminateProcess(new IntPtr(-1), 78);
        // An unsupported debug host must also fail closed; it does not promise the Windows exit code.
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        process.Kill();
    }

    private static bool HasIsolatedQaProfile()
    {
        // Not a license override: only the original Windows editor project may opt out of Steam.
        if (!OperatingSystem.IsWindows() || !OS.HasFeature("editor")) return false;
        try
        {
            string app = OS.GetEnvironment("APPDATA"), local = OS.GetEnvironment("LOCALAPPDATA");
            if (!System.IO.Path.IsPathFullyQualified(app) || !System.IO.Path.IsPathFullyQualified(local)) return false;
            static string Full(string path) => System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
            string profile = Full(app), cache = Full(ProjectSettings.GlobalizePath("res://.godot"));
            string actual = Full(OS.GetUserDataDir());
            static bool ChildOf(string child, string parent) => child.StartsWith(parent + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            if (!string.Equals(profile, Full(local), StringComparison.OrdinalIgnoreCase) ||
                !ChildOf(profile, cache) || !ChildOf(actual, profile) || !System.IO.Directory.Exists(profile)) return false;
            // An existing junction/symlink must not redirect the nominally isolated profile to a live one.
            for (var dir = new System.IO.DirectoryInfo(actual); dir != null; dir = dir.Parent)
                if (dir.Exists && (dir.Attributes & System.IO.FileAttributes.ReparsePoint) != 0) return false;
            return true;
        }
        catch (Exception) { return false; }
    }
#endif

    private bool _waitingForNotice;

    internal void StartMenu(Node menu, Action resume)
    {
        if (!_waitingForNotice) { resume(); return; }
        FirstLaunchNotice.Show(menu, () =>
        {
            _waitingForNotice = false;
            InitializeSteam();
            resume();
        });
    }

    private void InitializeSteam()
    {
#if DEBUG
        // Covers both immediate autoload startup and the graphical first-launch notice callback.
        if (QaIsolationActive) return;
#endif
        try
        {
            // The editor loads game assemblies from memory. Its executable directory is
            // outside the project, so the default Windows DLL search misses the SDK.
            if (OS.HasFeature("editor") && OperatingSystem.IsWindows())
            {
                string native = ProjectSettings.GlobalizePath("res://SteamLibs/steam_api64.dll");
                if (System.IO.File.Exists(native))
                    System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(typeof(SteamAPI).Assembly,
                        (name, _, _) => name == "steam_api64" ? System.Runtime.InteropServices.NativeLibrary.Load(native) : IntPtr.Zero);
            }
            var result = SteamAPI.InitEx(out string error);
            if (result != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
            {
                GD.Print($"[Steam] Offline ({result}): {error}");
                return;
            }
            _ownsApi = true;
            uint app = SteamUtils.GetAppID().m_AppId;
            if (app != AppId)
            {
                GD.PushWarning($"[Steam] Unexpected AppID {app}; Steam features disabled.");
                ShutDown();
                return;
            }
            if (!SteamApps.BIsSubscribed() && !SteamApps.BIsSubscribedFromFamilySharing())
            {
                GD.Print($"[Steam] No license for AppID {app}.");
                ShutDown();
                return;
            }
            GameLanguage = SteamApps.GetCurrentGameLanguage();
            Initialized = true;
            StartAchievementSync();
            WorkshopSubscriptions.OnSteamInitialized();
            GD.Print($"[Steam] Connected to AppID {app}, game language={GameLanguage}, available={SteamApps.GetAvailableGameLanguages()}");
        }
        catch (Exception e)
        {
            GD.Print($"[Steam] Offline: {e.Message}");
            ShutDown();
        }
        if (Initialized && DlcManager.HasScanned) DlcManager.RefreshVisualEntitlements();
    }

    internal static bool RequireGameLicense(Node scene)
    {
#if TOOLS
        if (OS.HasFeature("editor")) return true;
#endif
        if (Initialized) return true;

        scene.ProcessMode = ProcessModeEnum.Disabled;
        scene.GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://scenes/steam_ownership.tscn");
        return false;
    }

    private double _dlcCheckTime;

    public static bool IsDlcInstalled(uint appId)
    {
        if (!Initialized || appId == 0 || appId == AppId) return false;
        try { return SteamApps.BIsDlcInstalled(new AppId_t(appId)); }
        catch (Exception ex) { GD.PushWarning($"[Steam] DLC license check failed: {ex.Message}"); return false; }
    }

    public override void _Process(double delta)
    {
        if (DlcManager.HasScanned && (_dlcCheckTime += delta) >= 15.0)
        {
            _dlcCheckTime = 0;
            DlcManager.RefreshVisualEntitlements();
        }
        if (!_ownsApi || !Initialized) return;
        SteamAPI.RunCallbacks();
        TickAchievementSync(delta);
        WorkshopSubscriptions.Tick(delta);
    }

    public override void _ExitTree() => ShutDown();

    private void ShutDown()
    {
        if (!_ownsApi) return;
        try
        {
            if (Initialized)
            {
                StopAchievementSync();
                WorkshopSubscriptions.OnSteamShutdown();
            }
        }
        finally
        {
            Initialized = false;
            GameLanguage = null;
            _ownsApi = false;
            SteamAPI.Shutdown();
        }
    }
}
