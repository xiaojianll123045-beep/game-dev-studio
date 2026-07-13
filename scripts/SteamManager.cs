using Godot;
using Steamworks;

public partial class SteamManager : Node
{
    public static bool Initialized { get; private set; }

    public override void _Ready()
    {
        if (Initialized) { QueueFree(); return; }
        try
        {
            Initialized = SteamAPI.Init();
            if (Initialized)
                GD.Print("[Steam] SteamAPI initialized successfully");
            else
                GD.Print("[Steam] SteamAPI.Init() returned false (Steam not running?)");
        }
        catch (System.Exception e)
        {
            GD.PrintErr($"[Steam] Failed to init: {e.Message}");
        }
    }

    public override void _Process(double delta)
    {
        if (Initialized)
            SteamAPI.RunCallbacks();
    }

    protected override void Dispose(bool disposing)
    {
        if (Initialized)
        {
            SteamAPI.Shutdown();
            Initialized = false;
        }
        base.Dispose(disposing);
    }
}
