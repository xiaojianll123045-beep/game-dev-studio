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

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        if (Initialized) return;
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

    public override void _Process(double delta)
    {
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
