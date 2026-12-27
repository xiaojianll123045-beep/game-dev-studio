using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public static class GlobalSettings
{
    public static float UIScale = 1.0f;
    private static int[] _uiScalePercents;
    internal static int[] UiScalePercents => _uiScalePercents ??= ReadUiScalePercents();

    private static int[] ReadUiScalePercents()
    {
        var data = GD.Load<Json>("res://assets/ui/scale_options.json");
        if (data?.Data.VariantType == Variant.Type.Array)
        {
            var values = data.Data.AsGodotArray().Select(value => value.AsInt32()).ToArray();
            if (values.Contains(100) && values.All(percent => percent > 0))
                return values.Distinct().Order().ToArray();
        }
        GD.PushWarning("Invalid UI scale options. Using 100%.");
        return [100];
    }

    internal static int SelectedUiScalePercent() => float.IsFinite(UIScale) && UIScale > 0
        ? UiScalePercents.MinBy(percent => System.Math.Abs(percent / 100.0 - UIScale)) : 100;
    public static bool NewGame;
    public static bool LoadGame;
    internal static bool MultiplayerCareerSaves { get; set; }
    internal static string CareerSlotPath(int slot) => slot == 0 ? "user://office_online_autosave.json" : $"user://office_online_slot{slot}.json";
    public static int DisplayMode = DefaultDisplayMode;
    public static int Resolution = DefaultResolution;
    private const int DefaultDisplayMode = 2;
    // Nonnegative values remain the legacy window presets, including an explicit 720p.
    internal const int AutomaticResolution = -1;
    private const int DefaultResolution = AutomaticResolution;
    public static bool IsFullscreen => DisplayMode == 2;
    public static bool UsesDesktopResolution => IsFullscreen;
    public static string DisplayHint => Loc.Tr(UsesDesktopResolution ? "set.fullscreen_resolution_hint" : "set.windowed_resolution_hint");
    public static int FpsCap = 0;
    public static bool VSync = true;
    public static bool CrtScanlines;
    public static int CampusQuality = 1;
    public static bool CampusQualityMigrated;

    public enum Difficulty { Easy = 1, Relaxed = 2, Normal = 3, Challenging = 4, Hard = 5 }
    internal static CareerAiDifficulty CareerDifficultyState { get; } = new();
    public static Difficulty GameDifficulty
    {
        get => CareerDifficultyState.Selected;
        set => CareerDifficultyState.Selected = AiDifficultyRules.Normalize(value);
    }
    public static Difficulty AiDecisionDifficulty => CareerDifficultyState.Active;

    internal static void InitializeCareerDifficulty(Difficulty level) => CareerDifficultyState.Initialize(level);

    public static float StartingMoney = 500000f;
    public static float StartingInspiration = 30f;
    public static float MaxInspiration = 100f;

    // ── 存档设置 ──
    public static int SaveSlot { get; set; } = 1;           // 1~5 存档位
    // 0 = autosave, 1..5 = manual slots. Store a portable slot rather than a machine-specific path.
    internal static int LastPlayedSlot { get; private set; } = -1;
    internal static string LastNamedSave { get; private set; } = "";

    internal static void RememberPlayedSave(string path, bool loaded = false)
    {
        if (StudioSaveLibrary.IsRecovery(path))
        {
            if (loaded) StudioSaveLibrary.ActivePath = null;
            if (!MultiplayerCareerSaves)
            {
                bool changed = LastNamedSave.Length != 0 || LastPlayedSlot != 0;
                LastNamedSave = "";
                LastPlayedSlot = 0;
                if (loaded) StudioSaveLibrary.RecordOpen(path);
                else if (changed) Save();
            }
            return;
        }
        StudioSaveLibrary.ActivePath = StudioSaveLibrary.B10IsAcquisitionCheckpoint(path) ? null : path;
        if (MultiplayerCareerSaves) return;
        if (loaded) {
            StudioSaveLibrary.RecordOpen(path);
        }
        if (path.StartsWith(StudioSaveLibrary.Folder, System.StringComparison.Ordinal))
        {
            if (LastNamedSave != path) { LastNamedSave = path; Save(); }
            return;
        }
        for (int slot = 0; slot <= 5; slot++)
        {
            if (path != (slot == 0 ? LegacyAutoPath() : GetSlotReadPath(slot))) continue;
            bool setManualSlot = loaded && slot > 0 && SaveSlot != slot;
            if (LastNamedSave.Length == 0 && LastPlayedSlot == slot && !setManualSlot) return;
            LastNamedSave = "";
            LastPlayedSlot = slot;
            if (setManualSlot) SaveSlot = slot;
            Save();
            return;
        }
    }

    internal static void ForgetPlayedSave(string path, int slot)
    {
        if (LastNamedSave == path) LastNamedSave = "";
        if (slot >= 0 && LastPlayedSlot == slot) LastPlayedSlot = -1;
    }

    internal static void RenamePlayedSave(string oldPath, string newPath)
    {
        if (LastNamedSave == oldPath) LastNamedSave = newPath;
    }

    public static bool AutoSaveEnabled { get; set; } = true;
    public static int AutoSaveIntervalMonths { get; set; } = 5;
    internal static bool AutoSaveDue(int month) => AutoSaveEnabled && AutoSaveIntervalMonths > 0 && month % AutoSaveIntervalMonths == 0;
    public static string CustomSavePath { get; set; } = "";     // 空=默认user://
    public static int Language { get; set; } = -1;               // -1=未设置(自动检测)
    public static bool ArabicNameAbbr { get; set; } = false;     // 阿拉伯语名字缩写

    // ── 音效 ──
    public static bool SoundEnabled { get; set; } = true;
    public static bool MusicEnabled { get; set; } = true;
    public static float SoundVolume { get; set; } = 80f;   // 0~100
    public static float MusicVolume { get; set; } = 80f;   // 0~100

    // ── 教程进度 ──
    internal static bool FirstLaunchEaNoticeSeen { get; set; }
    internal static bool IndustryCareerStarted { get; set; }
    public static bool TutorialCompleted { get; set; } = false;
    public static int TutorialCurrentStep { get; set; } = -1;
    internal static bool WindowGuidesEnabled { get; set; } = true;
    internal static bool ReportPopupsEnabled { get; set; } = true;
    internal static HashSet<string> SeenWindowGuides { get; } = new();
    internal static ModSandbox.SandboxMode ModSandboxMode { get; set; } = ModSandbox.SandboxMode.Strict;
    // Monthly briefing categories the player muted. Persisted so preferences survive a reload.
    internal static HashSet<string> MutedMonthEventCategories { get; } = new(System.StringComparer.Ordinal);

    // ── 存档命名 ──
    public static string[] SaveSlotNames { get; set; } = new string[6]; // [1]~[5] 自定义名称，null=默认
    private static string[] CareerSaveSlotNames { get; set; } = new string[6];
    private static string[] CurrentSaveSlotNames => MultiplayerCareerSaves ? CareerSaveSlotNames : SaveSlotNames;

    internal static string GetCustomSaveSlotName(int slot) => slot is >= 1 and <= 5 ? CurrentSaveSlotNames[slot] : null;

    public static string GetSaveSlotName(int slot)
    {
        string name = GetCustomSaveSlotName(slot);
        return string.IsNullOrWhiteSpace(name) ? Loc.TrF("set.save_slot_fmt", slot) : name;
    }

    public static void SetSaveSlotName(int slot, string name)
    {
        if (slot is >= 1 and <= 5)
            CurrentSaveSlotNames[slot] = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
    }

    public static string GetSavePath() => MultiplayerCareerSaves ? CareerSlotPath(SaveSlot) : StudioSaveLibrary.ActivePath ?? (
        string.IsNullOrEmpty(CustomSavePath)
            ? $"user://savegame_slot{SaveSlot}.json"
            : CustomSavePath);

    public static string GetAutoSavePath() => MultiplayerCareerSaves ? CareerSlotPath(0) : LegacyAutoPath();
    internal static string LegacyAutoPath() =>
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
    private const int MaxVisualPreferences = 512;
    private static readonly Dictionary<string, object> _visualPreferences = new(System.StringComparer.Ordinal);
    internal static IReadOnlyDictionary<string, object> VisualPreferences => _visualPreferences;

    private static bool VisualPreferenceValue(object value) => value is bool || value is string text && ModVisualRegistry.ValidId(text);
    internal static bool StoreVisualPreference(string id, object value)
    {
        EnsureLoaded();
        if (!ModVisualRegistry.ValidId(id) || !VisualPreferenceValue(value)) return false;
        if (_visualPreferences.TryGetValue(id, out var old))
        {
            if (Equals(old, value)) return false;
        }
        else if (_visualPreferences.Count >= MaxVisualPreferences) return false;
        _visualPreferences[id] = value;
        Save();
        return true;
    }

    private static void ReadVisualPreferences(JsonElement root)
    {
        _visualPreferences.Clear();
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(nameof(VisualPreferences), out var source) ||
            source.ValueKind != JsonValueKind.Object) return;
        int scanned = 0;
        foreach (var item in source.EnumerateObject())
        {
            if (++scanned > MaxVisualPreferences) break;
            object value = item.Value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String => item.Value.GetString(),
                _ => null
            };
            if (ModVisualRegistry.ValidId(item.Name) && VisualPreferenceValue(value)) _visualPreferences[item.Name] = value;
        }
    }

    public static void Save()
    {
        var data = new { DragPanel.WindowLayouts, DeskShortcuts = global::DeskShortcuts.Bindings, LastNamedSave, saveLastOpened = StudioSaveLibrary.LastOpened, autoSaveFileName = StudioSaveLibrary.AutoName, DisplayMode, Resolution, FpsCap, VSync, CrtScanlines, CampusQuality, UIScale, SaveSlot, LastPlayedSlot, AutoSaveEnabled, AutoSaveIntervalMonths, CustomSavePath, Language, ArabicNameAbbr, SoundEnabled, MusicEnabled, SoundVolume, MusicVolume, SaveSlotNames, CareerSaveSlotNames, FirstLaunchEaNoticeSeen, IndustryCareerStarted, TutorialCompleted, TutorialCurrentStep, WindowGuidesEnabled, ReportPopupsEnabled, SeenWindowGuides, ModSandboxMode, VisualPreferences, MutedMonthEventCategories = MutedMonthEventCategories.OrderBy(k => k, System.StringComparer.Ordinal).ToArray() };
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
            ReadVisualPreferences(r);
            FirstLaunchEaNoticeSeen = r.TryGetProperty(nameof(FirstLaunchEaNoticeSeen), out var notice) && notice.ValueKind == JsonValueKind.True;
            DeskShortcuts.Load(r);
            DragPanel.LoadLayouts(r);
            LastNamedSave = r.TryGetProperty("LastNamedSave", out var named) && named.ValueKind == JsonValueKind.String ? named.GetString() : "";
            StudioSaveLibrary.LastOpened.Clear();
            if (r.TryGetProperty("saveLastOpened", out var dates) && dates.ValueKind == JsonValueKind.Object)
                foreach (var item in dates.EnumerateObject())
                    if (item.Value.TryGetInt64(out long ticks) && ticks >= 0 && ticks <= System.DateTime.MaxValue.Ticks) StudioSaveLibrary.LastOpened[item.Name] = ticks;
            StudioSaveLibrary.AutoName = r.TryGetProperty("autoSaveFileName", out var fileName) && fileName.ValueKind == JsonValueKind.String ? fileName.GetString() : "";
            DisplayMode = r.TryGetProperty("DisplayMode", out var dm) && dm.ValueKind == JsonValueKind.Number &&
                dm.TryGetInt32(out int display) ? display : DefaultDisplayMode;
            Resolution = r.TryGetProperty("Resolution", out var res) && res.ValueKind == JsonValueKind.Number &&
                res.TryGetInt32(out int preset) ? preset : AutomaticResolution;
            if (r.TryGetProperty("FpsCap", out var fps)) FpsCap = fps.GetInt32();
            CampusQuality = r.TryGetProperty(nameof(CampusQuality),out var campusQuality) && campusQuality.TryGetInt32(out int quality) ? System.Math.Clamp(quality,1,2) : 1;
            CampusQualityMigrated |= campusQuality.ValueKind==JsonValueKind.Number && campusQuality.GetInt32()==0;
            CrtScanlines = r.TryGetProperty(nameof(CrtScanlines), out var crt) && crt.ValueKind == JsonValueKind.True;
            if (r.TryGetProperty("VSync", out var vs)) VSync = vs.GetBoolean();
            UIScale = r.TryGetProperty(nameof(UIScale), out var us) && us.ValueKind == JsonValueKind.Number &&
                us.TryGetSingle(out float scale) && float.IsFinite(scale) && scale > 0 ? scale : 1f;
            LastPlayedSlot = r.TryGetProperty("LastPlayedSlot", out var last) && last.TryGetInt32(out int slot) && slot is >= 0 and <= 5 ? slot : -1;
            if (r.TryGetProperty("SaveSlot", out var ss)) SaveSlot = ss.GetInt32();
            if (r.TryGetProperty("AutoSaveEnabled", out var ae)) AutoSaveEnabled = ae.GetBoolean();
            if (r.TryGetProperty("AutoSaveIntervalMonths", out var ai)) AutoSaveIntervalMonths = System.Math.Clamp(ai.GetInt32(), 1, 24);
            if (r.TryGetProperty("CustomSavePath", out var cp)) CustomSavePath = cp.GetString();
            Language = r.TryGetProperty("Language", out var lang) && lang.ValueKind == JsonValueKind.Number && lang.TryGetInt32(out var index) && Loc.IsSupported(index) ? index : -1;
            if (r.TryGetProperty("ArabicNameAbbr", out var ana)) ArabicNameAbbr = ana.GetBoolean();
            if (r.TryGetProperty("SoundEnabled", out var se)) SoundEnabled = se.GetBoolean();
            if (r.TryGetProperty("MusicEnabled", out var me)) MusicEnabled = me.GetBoolean();
            if (r.TryGetProperty("SoundVolume", out var sv)) SoundVolume = sv.GetSingle();
            if (r.TryGetProperty("MusicVolume", out var mv)) MusicVolume = mv.GetSingle();
            IndustryCareerStarted = r.TryGetProperty("IndustryCareerStarted", out var career) && career.GetBoolean();
            if (r.TryGetProperty("TutorialCompleted", out var tc)) TutorialCompleted = tc.GetBoolean();
            if (r.TryGetProperty("TutorialCurrentStep", out var ts)) TutorialCurrentStep = ts.GetInt32();
            WindowGuidesEnabled = !r.TryGetProperty("WindowGuidesEnabled", out var guides) || guides.ValueKind != JsonValueKind.False;
            ReportPopupsEnabled = !r.TryGetProperty("ReportPopupsEnabled", out var reports) || reports.ValueKind != JsonValueKind.False;
            SeenWindowGuides.Clear();
            if (r.TryGetProperty("SeenWindowGuides", out var seen) && seen.ValueKind == JsonValueKind.Array)
                foreach (var topic in seen.EnumerateArray())
                    if (topic.ValueKind == JsonValueKind.String) SeenWindowGuides.Add(topic.GetString());
            MutedMonthEventCategories.Clear();
            if (r.TryGetProperty("MutedMonthEventCategories", out var muted) && muted.ValueKind == JsonValueKind.Array)
                foreach (var row in muted.EnumerateArray())
                    if (row.ValueKind == JsonValueKind.String) MutedMonthEventCategories.Add(row.GetString());
            ModSandboxMode = r.TryGetProperty("ModSandboxMode", out var sandbox) && sandbox.ValueKind == JsonValueKind.Number &&
                sandbox.TryGetInt32(out int mode) && System.Enum.IsDefined((ModSandbox.SandboxMode)mode)
                ? (ModSandbox.SandboxMode)mode : ModSandbox.SandboxMode.Strict;
            CareerSaveSlotNames = new string[6];
            if (r.TryGetProperty("CareerSaveSlotNames", out var careerNames) && careerNames.ValueKind == JsonValueKind.Array)
                for (int i = 1; i < System.Math.Min(6, careerNames.GetArrayLength()); i++)
                    if (careerNames[i].ValueKind == JsonValueKind.String) CareerSaveSlotNames[i] = careerNames[i].GetString();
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
        if (Resolution < AutomaticResolution || Resolution >= Resolutions.Length) Resolution = AutomaticResolution;
    }

    internal static Vector2I DesktopSize(int screen)
    {
        var size = DisplayServer.ScreenGetSize(screen);
        if (size.X > 0 && size.Y > 0) return size;
        return DisplayServer.WindowGetSize().Max(Vector2I.One);
    }

    internal static Vector2I FitWindow(Vector2I requested, Vector2I available)
    {
        available = available.Max(Vector2I.One);
        float fit = Mathf.Min(1f, Mathf.Min((float)available.X / requested.X, (float)available.Y / requested.Y));
        return (Vector2I)((Vector2)requested * fit).Floor().Max(Vector2.One);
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
            // Keep the desktop compositor active when a capture overlay takes focus.
            var target = Window.ModeEnum.Fullscreen;
            if (window.Mode != target) window.Mode = target;
        }
        else
        {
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
            var requested = resolution == AutomaticResolution ? DesktopSize(screen) : Resolutions[resolution];
            window.Size = FitWindow(requested, available);
            var clientOffset = window.Position - window.GetPositionWithDecorations();
            window.Position = workArea.Position + (workArea.Size - window.GetSizeWithDecorations()) / 2 + clientOffset;
        }

        // Recheck the latest preference once after rendering at the new window geometry.
        await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (!Current()) return;
        ApplyVSync();
    }

    public static void ApplyAll(Window window)
    {
        ApplyDisplay(window);
        Engine.MaxFps = FpsCap;
        ApplyVSync();
    }

    private static void ApplyVSync()
    {
        var desired = VSync ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled;
        if (DisplayServer.WindowGetVsyncMode() != desired)
            DisplayServer.WindowSetVsyncMode(desired);
    }
}
