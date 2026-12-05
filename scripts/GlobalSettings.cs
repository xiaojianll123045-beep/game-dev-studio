using Godot;
using System.Collections.Generic;
using System.Text.Json;

public static class GlobalSettings
{
    public static float UIScale = 1.0f;
    public static bool NewGame;
    public static bool LoadGame;
    internal static bool MultiplayerCareerSaves { get; set; }
    internal static string CareerSlotPath(int slot) => slot == 0 ? "user://office_online_autosave.json" : $"user://office_online_slot{slot}.json";
    public static int DisplayMode = DefaultDisplayMode;
    public static int Resolution = DefaultResolution;
    private const int DefaultDisplayMode = 2;
    private const int DefaultResolution = 4;
    public static bool IsFullscreen => DisplayMode == 2;
    public static bool UsesDesktopResolution => IsFullscreen;
    public static string DisplayHint => Loc.Tr(UsesDesktopResolution ? "set.fullscreen_resolution_hint" : "set.windowed_resolution_hint");
    public static int FpsCap = 0;
    public static bool VSync = true;

    public enum Difficulty { Easy, Normal, Hard }
    public static Difficulty GameDifficulty = Difficulty.Normal;

    public static float StartingMoney = 500000f;
    public static float StartingInspiration = 30f;
    public static float MaxInspiration = 100f;

    // ── 存档设置 ──
    public static int SaveSlot { get; set; } = 1;           // 1~5 存档位
    // 0 = autosave, 1..5 = manual slots. Store a portable slot rather than a machine-specific path.
    internal static int LastPlayedSlot { get; private set; } = -1;

    internal static void RememberPlayedSave(string path, bool loaded = false)
    {
        if (MultiplayerCareerSaves) return;
        for (int slot = 0; slot <= 5; slot++)
        {
            if (path != (slot == 0 ? GetAutoSavePath() : GetSlotReadPath(slot))) continue;
            bool setManualSlot = loaded && slot > 0 && SaveSlot != slot;
            if (LastPlayedSlot == slot && !setManualSlot) return;
            LastPlayedSlot = slot;
            if (setManualSlot) SaveSlot = slot;
            Save();
            return;
        }
    }

    public static bool AutoSaveEnabled { get; set; } = true;
    public static int AutoSaveIntervalMonths { get; set; } = 3; // 0=关, 1/3/6/12 月
    public static string CustomSavePath { get; set; } = "";     // 空=默认user://
    public static int Language { get; set; } = -1;               // -1=未设置(自动检测)
    public static bool ArabicNameAbbr { get; set; } = false;     // 阿拉伯语名字缩写

    // ── 音效 ──
    public static bool SoundEnabled { get; set; } = true;
    public static bool MusicEnabled { get; set; } = true;
    public static float SoundVolume { get; set; } = 80f;   // 0~100
    public static float MusicVolume { get; set; } = 80f;   // 0~100

    // ── 教程进度 ──
    public static bool TutorialCompleted { get; set; } = false;
    public static int TutorialCurrentStep { get; set; } = -1;
    internal static bool WindowGuidesEnabled { get; set; } = true;
    internal static bool ReportPopupsEnabled { get; set; } = true;
    internal static HashSet<string> SeenWindowGuides { get; } = new();
    internal static ModSandbox.SandboxMode ModSandboxMode { get; set; } = ModSandbox.SandboxMode.Strict;

    // ── 存档命名 ──
    public static string[] SaveSlotNames { get; set; } = new string[6]; // [1]~[5] 自定义名称，null=默认
    public static string GetSaveSlotName(int slot)
    {
        if (slot >= 1 && slot <= 5 && !string.IsNullOrWhiteSpace(SaveSlotNames[slot]))
            return SaveSlotNames[slot];
        return Loc.TrF("set.save_slot_fmt", slot);
    }
    public static void SetSaveSlotName(int slot, string name)
    {
        if (slot >= 1 && slot <= 5)
            SaveSlotNames[slot] = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
    }

    public static string GetSavePath() => MultiplayerCareerSaves ? CareerSlotPath(SaveSlot) :
        string.IsNullOrEmpty(CustomSavePath)
            ? $"user://savegame_slot{SaveSlot}.json"
            : CustomSavePath;

    public static string GetAutoSavePath() => MultiplayerCareerSaves ? CareerSlotPath(0) :
        string.IsNullOrEmpty(CustomSavePath)
            ? "user://savegame_autosave.json"
            : CustomSlotPath("_autosave");

    /// <summary>获取特定存档位的路径</summary>
    public static string GetSlotPath(int slot) => MultiplayerCareerSaves ? CareerSlotPath(slot) :
        string.IsNullOrEmpty(CustomSavePath)
            ? $"user://savegame_slot{slot}.json"
            : CustomSlotPath($"_slot{slot}");

    private static string CustomSlotPath(string suffix)
    {
        string path = CustomSavePath;
        return path.EndsWith(".json", System.StringComparison.OrdinalIgnoreCase)
            ? path.Insert(path.Length - 5, suffix) : path + suffix + ".json";
    }

    // Older manual saves shared the unsuffixed custom path. Offer it in slot 1 until replaced.
    internal static string GetSlotReadPath(int slot)
    {
        string path = GetSlotPath(slot);
        return !MultiplayerCareerSaves && slot == 1 && !string.IsNullOrEmpty(CustomSavePath) && !FileAccess.FileExists(path)
            && FileAccess.FileExists(CustomSavePath) ? CustomSavePath : path;
    }

    public static string SaveSlotLabel(int slot) => Loc.TrF("set.save_slot_fmt", slot);
    public static readonly string[] AutoSaveNames = { "set.autosave_off", "set.autosave_monthly", "set.autosave_3month", "set.autosave_6month", "set.autosave_yearly" };
    public static string AutoSaveDisplayName(string key) => Loc.Tr(key);
    public static readonly int[] AutoSaveValues = { 0, 1, 3, 6, 12 };

    public static readonly Vector2I[] Resolutions = {
        new(800, 600), new(1024, 576), new(1024, 768), new(1176, 664),
        new(1280, 720), new(1280, 800), new(1360, 768), new(1366, 768),
        new(1440, 900), new(1600, 900), new(1680, 1050), new(1920, 1080),
        new(1920, 1200), new(2048, 1080), new(2560, 1080),
        new(2560, 1440), new(2560, 1600), new(2880, 1800),
        new(3200, 1800), new(3440, 1440), new(3840, 2160),
        new(4096, 2160), new(5120, 1440), new(5120, 2880),
        new(7680, 4320),
    };
    public static readonly string[] ResNames = {
        "800x600 (SVGA)", "1024x576 (WSVGA)", "1024x768 (XGA)", "1176x664 (Deck)",
        "1280x720 (HD)", "1280x800 (WXGA)", "1360x768 (WXGA+)", "1366x768",
        "1440x900 (WXGA+)", "1600x900 (HD+)", "1680x1050 (WSXGA+)", "1920x1080 (FHD)",
        "1920x1200 (WUXGA)", "2048x1080 (2K)", "2560x1080 (Ultrawide)",
        "2560x1440 (2K)", "2560x1600 (WQXGA)", "2880x1800",
        "3200x1800 (QHD+)", "3440x1440 (UWQHD)", "3840x2160 (4K)",
        "4096x2160 (DCI 4K)", "5120x1440 (32:9)", "5120x2880 (5K)",
        "7680x4320 (8K)",
    };
    // Keep fullscreen at value 2 so settings written by earlier builds still load.
    internal static readonly (int Value, string Label)[] DisplayModes =
        { (0, "set.window"), (DefaultDisplayMode, "set.fullscreen") };
    public static string ModeDisplayName(string key) => Loc.Tr(key);
    public static readonly int[] FpsOptions = { 0, 30, 60, 90, 120, 144, 240 };

    private const string CfgPath = "user://settings_dev.json";

    public static void Save()
    {
        var data = new { DisplayMode, Resolution, FpsCap, VSync, UIScale, SaveSlot, LastPlayedSlot, AutoSaveEnabled, AutoSaveIntervalMonths, CustomSavePath, Language, ArabicNameAbbr, SoundEnabled, MusicEnabled, SoundVolume, MusicVolume, SaveSlotNames, TutorialCompleted, TutorialCurrentStep, WindowGuidesEnabled, ReportPopupsEnabled, SeenWindowGuides, ModSandboxMode };
        using var f = FileAccess.Open(CfgPath, FileAccess.ModeFlags.Write);
        if (f != null) f.StoreString(JsonSerializer.Serialize(data));
    }

    private static bool _loaded;
    public static void EnsureLoaded()
    {
        if (!_loaded) Load();
    }

    public static void Load()
    {
        _loaded = true;
        if (!FileAccess.FileExists(CfgPath)) return;
        using var f = FileAccess.Open(CfgPath, FileAccess.ModeFlags.Read);
        if (f == null) return;
        try
        {
            using var doc = JsonDocument.Parse(f.GetAsText());
            var r = doc.RootElement;
            if (r.TryGetProperty("DisplayMode", out var dm)) DisplayMode = dm.GetInt32();
            if (r.TryGetProperty("Resolution", out var res)) Resolution = res.GetInt32();
            if (r.TryGetProperty("FpsCap", out var fps)) FpsCap = fps.GetInt32();
            if (r.TryGetProperty("VSync", out var vs)) VSync = vs.GetBoolean();
            if (r.TryGetProperty("UIScale", out var us)) UIScale = us.GetSingle();
            LastPlayedSlot = r.TryGetProperty("LastPlayedSlot", out var last) && last.TryGetInt32(out int slot) && slot is >= 0 and <= 5 ? slot : -1;
            if (r.TryGetProperty("SaveSlot", out var ss)) SaveSlot = ss.GetInt32();
            if (r.TryGetProperty("AutoSaveEnabled", out var ae)) AutoSaveEnabled = ae.GetBoolean();
            if (r.TryGetProperty("AutoSaveIntervalMonths", out var ai)) AutoSaveIntervalMonths = ai.GetInt32();
            if (r.TryGetProperty("CustomSavePath", out var cp)) CustomSavePath = cp.GetString();
            Language = r.TryGetProperty("Language", out var lang) && lang.ValueKind == JsonValueKind.Number && lang.TryGetInt32(out var index) && Loc.IsSupported(index) ? index : -1;
            if (r.TryGetProperty("ArabicNameAbbr", out var ana)) ArabicNameAbbr = ana.GetBoolean();
            if (r.TryGetProperty("SoundEnabled", out var se)) SoundEnabled = se.GetBoolean();
            if (r.TryGetProperty("MusicEnabled", out var me)) MusicEnabled = me.GetBoolean();
            if (r.TryGetProperty("SoundVolume", out var sv)) SoundVolume = sv.GetSingle();
            if (r.TryGetProperty("MusicVolume", out var mv)) MusicVolume = mv.GetSingle();
            if (r.TryGetProperty("TutorialCompleted", out var tc)) TutorialCompleted = tc.GetBoolean();
            if (r.TryGetProperty("TutorialCurrentStep", out var ts)) TutorialCurrentStep = ts.GetInt32();
            WindowGuidesEnabled = !r.TryGetProperty("WindowGuidesEnabled", out var guides) || guides.ValueKind != JsonValueKind.False;
            ReportPopupsEnabled = !r.TryGetProperty("ReportPopupsEnabled", out var reports) || reports.ValueKind != JsonValueKind.False;
            SeenWindowGuides.Clear();
            if (r.TryGetProperty("SeenWindowGuides", out var seen) && seen.ValueKind == JsonValueKind.Array)
                foreach (var topic in seen.EnumerateArray())
                    if (topic.ValueKind == JsonValueKind.String) SeenWindowGuides.Add(topic.GetString());
            ModSandboxMode = r.TryGetProperty("ModSandboxMode", out var sandbox) && sandbox.ValueKind == JsonValueKind.Number &&
                sandbox.TryGetInt32(out int mode) && System.Enum.IsDefined((ModSandbox.SandboxMode)mode)
                ? (ModSandbox.SandboxMode)mode : ModSandbox.SandboxMode.Strict;
            if (r.TryGetProperty("SaveSlotNames", out var snames))
            {
                SaveSlotNames = new string[6];
                int i = 0;
                foreach (var item in snames.EnumerateArray())
                {
                    if (i >= 6) break;
                    SaveSlotNames[i++] = item.GetString();
                }
            }
        }
        catch { }
        ValidateDisplaySettings();
    }

    private static void ValidateDisplaySettings()
    {
        if (DisplayMode != 0) DisplayMode = DefaultDisplayMode;
        if (Resolution < 0 || Resolution >= Resolutions.Length) Resolution = DefaultResolution;
    }

    private static int _displayRequest;

    public static void ApplyDisplay(Window window)
    {
        ValidateDisplaySettings();
        if (DisplayServer.GetName() == "headless") return;
        var root = window.GetTree().Root;
        _ = ApplyDisplayAfterPopup(root, ++_displayRequest, DisplayMode, Resolution, root.CurrentScreen);
    }

    private static async System.Threading.Tasks.Task ApplyDisplayAfterPopup(Window window, int request, int mode, int resolution, int screen)
    {
        var tree = window.GetTree();
        // Leave the popup's input dispatch and present a frame with the popup hidden before resizing its host.
        await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        bool Current() => request == _displayRequest && GodotObject.IsInstanceValid(window) && window.IsInsideTree();
        if (!Current()) return;
        screen = Mathf.Clamp(screen, 0, DisplayServer.GetScreenCount() - 1);
        if (mode != 0)
        {
            // Keep desktop composition available for capture overlays and IME candidate windows.
            if (window.Mode != Window.ModeEnum.Fullscreen) window.Mode = Window.ModeEnum.Fullscreen;
            return;
        }

        if (window.Mode != Window.ModeEnum.Windowed) window.Mode = Window.ModeEnum.Windowed;
        if (window.Borderless) window.Borderless = false;
        window.Unresizable = false;
        window.MinimizeDisabled = false;
        window.MaximizeDisabled = false;
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (!Current()) return;
        var workArea = DisplayServer.ScreenGetUsableRect(screen);
        var frame = (window.GetSizeWithDecorations() - window.Size).Max(Vector2I.Zero);
        var available = (workArea.Size - frame).Max(Vector2I.One);
        var requested = Resolutions[resolution];
        float fit = Mathf.Min(1f, Mathf.Min((float)available.X / requested.X, (float)available.Y / requested.Y));
        window.Size = (Vector2I)((Vector2)requested * fit).Floor().Max(Vector2.One);
        var clientOffset = window.Position - window.GetPositionWithDecorations();
        window.Position = workArea.Position + (workArea.Size - window.GetSizeWithDecorations()) / 2 + clientOffset;
    }

    public static void ApplyAll(Window window)
    {
        ApplyDisplay(window);
        Engine.MaxFps = FpsCap;
        // VSync
        DisplayServer.WindowSetVsyncMode(VSync ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
    }
}
