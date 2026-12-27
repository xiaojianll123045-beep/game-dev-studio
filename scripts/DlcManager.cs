using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Linq;

public class DlcManifest
{
    public string Id;
    public string Name;
    public string Version;
    public string Author;
    public string MinGameVersion;
    public string Rejection;
    public string Catalog;
    public string Description;
    public string Folder;
    public bool VisualOnly;
    public string CosmeticSku;
    internal string VisualEntry;
    public string Type;      // "minigame", "data", "script", "language"
    public string Scene;     // 入口场景路径（用于 minigame 类型）
    internal Dictionary<string, JsonElement> Achievements;
    public PackedScene LoadedScene;
    public Script LoadedScript;
}

public class ModMinigame
{
    public string Name;
    public Callable LaunchFunc;
}

public static class DlcManager
{
    public const int ApiVersion = 1;
    private static bool TryVersion(string value, out (Version Core, long ReleaseOrder) version)
    {
        version = default;
        string text = (value ?? "").Trim().TrimStart('v');
        int marker = text.IndexOf("beta", StringComparison.OrdinalIgnoreCase);
        long releaseOrder = long.MaxValue; // A final release follows every beta of the same version.
        if (marker >= 0)
        {
            if (!int.TryParse(text.AsSpan(marker + 4), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out int beta)) return false;
            releaseOrder = beta;
            text = text[..marker];
        }
        if (!Version.TryParse(text, out var parsed)) return false;
        var core = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build), Math.Max(0, parsed.Revision));
        version = (core, releaseOrder);
        return true;
    }

    internal static int? CompareGameVersions(string left, string right)
    {
        if (!TryVersion(left, out var a) || !TryVersion(right, out var b)) return null;
        return a.CompareTo(b);
    }

    internal static string Compatibility(string minimum, int api, string current)
    {
        int? comparison = CompareGameVersions(current, minimum);
        if (comparison == null) return "dlc.requirements_invalid";
        if (comparison < 0) return "dlc.version_required";
        return api == ApiVersion ? null : "dlc.api_unsupported";
    }

    private static List<DlcManifest> _loaded = new();
    private static List<DlcManifest> _activeMinigames = new();
    private static HashSet<string> _enabledDlcIds = new();
    private static readonly HashSet<string> DisabledVisualDlcIds = new(StringComparer.Ordinal);
    private const string VisualOptOut = "!visual:";
    private static readonly Dictionary<Node, string> RunningDlcNodes = new();
    private static List<ModMinigame> _modMinigames = new();
    public static IReadOnlyList<DlcManifest> Loaded => _loaded;
    public static IReadOnlyList<DlcManifest> ActiveMinigames => _activeMinigames;
    public static IReadOnlyList<ModMinigame> ModMinigames => _modMinigames;
    private static readonly Dictionary<string, (Node Entry, ModVisualBridge Bridge, ModVisualRegistry.Owner Owner, DlcManifest Manifest)> VisualEntries = new(StringComparer.Ordinal);
    private static readonly HashSet<DlcManifest> FailedVisualEntries = new();
    public static bool IsDlcRunning(string id) => IsDlcEnabled(id) && (VisualEntries.ContainsKey(id) || RunningDlcNodes.ContainsValue(id));
    public static bool IsDlcEnabled(string id) => _loaded.Any(d => d.Id == id && d.Rejection == null &&
        (d.VisualOnly ? DlcEntitlements.Allowed(d.CosmeticSku) && !DisabledVisualDlcIds.Contains(id) : _enabledDlcIds.Contains(id)));
    public static bool HasScanned { get; private set; }
    public static void EnableDlc(string id)
    {
        var dlc = _loaded.Find(d => d.Id == id && d.Rejection == null);
        if (dlc == null || dlc.VisualOnly && (!DlcEntitlements.Allowed(dlc.CosmeticSku) || !VisualFilesReady(dlc))) return;
        if (dlc.VisualOnly) DisabledVisualDlcIds.Remove(id);
        else _enabledDlcIds.Add(id);
        SaveEnabled();
        if (dlc.VisualOnly) { FailedVisualEntries.Remove(dlc); SyncVisualEntries(); }
        if (SupporterCosmetics.IsPack(id)) SupporterCosmetics.Refresh();
    }
    public static void DisableDlc(string id)
    {
        _enabledDlcIds.Remove(id);
        if (DlcEntitlements.Known(id)) DisabledVisualDlcIds.Add(id);
        SyncVisualEntries();
        SuspendUnlicensedScripts();
        SaveEnabled();
        if (SupporterCosmetics.IsPack(id)) SupporterCosmetics.Refresh();
    }

    private static void MarkRunning(string id, Node node)
    {
        RunningDlcNodes.Add(node, id);
        node.TreeExited += () => RunningDlcNodes.Remove(node);
    }

    private static void SuspendUnlicensedScripts()
    {
        foreach (var (node, _) in RunningDlcNodes.Where(entry => !IsDlcEnabled(entry.Value)).ToArray())
            SuspendScript(node);
    }

    private static void SuspendScript(Node node)
    {
        RunningDlcNodes.Remove(node);
        if (!GodotObject.IsInstanceValid(node)) return;
        ModVisualRegistry.Withdraw(node);
        GameplayInterceptors.Active?.RemoveOwnedBy(node);
        node.ProcessMode = Node.ProcessModeEnum.Disabled;
        node.QueueFree();
    }
    public static void RegisterModMinigame(string name, Callable launchFunc)
    {
        _modMinigames.RemoveAll(m => m.Name == name);
        _modMinigames.Add(new ModMinigame { Name = name, LaunchFunc = launchFunc });
    }
    public static void UnregisterModMinigame(string name) => _modMinigames.RemoveAll(m => m.Name == name);

    private static string SavePath => ProjectSettings.GlobalizePath("user://dlc_enabled.json");

    public static void SaveEnabled()
    {
        try
        {
            var arr = new System.Text.Json.Nodes.JsonArray();
            foreach (var id in _enabledDlcIds) arr.Add(id);
            foreach (var id in DisabledVisualDlcIds.OrderBy(id => id, StringComparer.Ordinal)) arr.Add(VisualOptOut + id);
            var json = arr.ToJsonString();
            using var f = FileAccess.Open("user://dlc_enabled.json", FileAccess.ModeFlags.Write);
            if (f != null) { f.StoreString(json); Log("DlcManager", Loc.TrF("modui.log.saved", _enabledDlcIds.Count)); }
        }
        catch (Exception ex) { GD.PrintErr($"[DLC] save failed: {ex.Message}"); }
    }

    public static void LoadEnabled()
    {
        // Legacy gameplay packages opt in; licensed visual products instead opt out.
        _enabledDlcIds.Clear();
        DisabledVisualDlcIds.Clear();
        try
        {
            if (!FileAccess.FileExists("user://dlc_enabled.json")) return;
            using var f = FileAccess.Open("user://dlc_enabled.json", FileAccess.ModeFlags.Read);
            if (f == null) return;
            var raw = f.GetAsText();
            using var doc = JsonDocument.Parse(raw);
            var enabled = new HashSet<string>();
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.String) continue;
                var id = el.GetString();
                if (string.IsNullOrEmpty(id)) continue;
                if (id.StartsWith(VisualOptOut, StringComparison.Ordinal))
                {
                    string sku = id[VisualOptOut.Length..];
                    if (DlcEntitlements.Known(sku)) DisabledVisualDlcIds.Add(sku);
                }
                else if (!DlcEntitlements.Known(id) && !StudioArcade.IsBuiltIn(id)) enabled.Add(id);
            }
            _enabledDlcIds = enabled;
            Log("DlcManager", Loc.TrF("modui.log.loaded", _enabledDlcIds.Count));
        }
        catch (Exception ex) { GD.PrintErr($"[DLC] load failed: {ex.Message}"); }
    }

    public static void ScanAll()
    {
        Log("DlcManager", Loc.Tr("modui.log.scan"));
        DlcEntitlements.Recheck();
        DlcText.ForgetPackageLocales();
        _loaded.Clear();
        FailedVisualEntries.Clear();
        _activeMinigames.Clear();
        // 扫 exe 同目录（安装包根目录），用户放 DLC/ 文件夹在旁边
        string exeDir = LooseData.InstallRoot;
        if (DirAccess.DirExistsAbsolute(exeDir + "/DLC"))
            ScanDlcFrom(exeDir + "/DLC/");
        // 扫 res://DLC（开发环境用，导出后 PCK 已排除 DLC）
        ScanDlcFrom("res://DLC/");
        LoadEnabled();
        SuspendUnlicensedScripts();
        SupporterCosmetics.Refresh();
        HasScanned = true;
        SyncVisualEntries();
        Log("DlcManager", Loc.TrF("modui.log.scan_done", _loaded.Count, _activeMinigames.Count, _enabledDlcIds.Count));
    }

    internal static void RegisterMenuScripts(ModBridge menuBridge)
    {
        RefreshVisualEntitlements();
        foreach (var dlc in _loaded.Where(d => !d.VisualOnly && d.LoadedScript != null && IsDlcEnabled(d.Id) && d.Type != "minigame"))
        {
            try
            {
                var n = new Node { Name = "DLC_" + dlc.Id };
                n.SetScript(dlc.LoadedScript);
                n.Set("dlc_folder", dlc.Folder);
                // A setting may use a method on this entry node as its renderer.
                menuBridge.AddChild(n);
                var owner = ModVisualRegistry.Track(n, dlc.Folder, true);
                if (n.HasMethod("OnLoad")) ModVisualRegistry.Invoke(owner, new Callable(n, "OnLoad"), default(Variant), menuBridge);
                Log("DLC", Loc.TrF("modui.log.registered", dlc.Name));
            }
            catch (Exception ex) { GD.PrintErr($"[DLC] script reg error for {dlc.Name}: {ex.Message}"); }
        }
    }

    /// <summary>游戏启动时执行 DLC 脚本（带 GameManager）</summary>
    public static void ExecuteDlcScripts(Node parent)
    {
        var bridge = parent?.GetNodeOrNull<ModBridge>("ModBridge");
        if (parent == null || bridge == null) return;
        SyncVisualEntries();
        foreach (var dlc in _loaded.Where(d => !d.VisualOnly && d.LoadedScript != null && IsDlcEnabled(d.Id) && d.Type != "minigame"))
        {
            string name = "DLC_" + dlc.Id;
            if (parent.HasNode(name)) continue;
            var n = new Node { Name = name };
            try
            {
                n.SetScript(dlc.LoadedScript);
                n.Set("dlc_folder", dlc.Folder);
                parent.AddChild(n);
                var owner = ModVisualRegistry.Track(n, dlc.Folder, true);
                if (n.HasMethod("OnLoad")) ModVisualRegistry.Invoke(owner, new Callable(n, "OnLoad"), parent, bridge);
                if (parent is GameManager game && (dlc.Id == GameManager.FoundrySlot && !game.FoundryAvailable ||
                    dlc.Id == GameManager.FranchiseSlot && !game.FranchiseAvailable ||
                    dlc.Id == GameManager.CorporateDlcId && !game.HasCorporateDlc))
                {
                    Log("DLC", $"{dlc.Id}: OnLoad did not register the workbench ({dlc.Folder}).");
                    n.Name = "FailedDLC_" + dlc.Id;
                    SuspendScript(n);
                    continue;
                }
                MarkRunning(dlc.Id, n);
                Log("DLC", Loc.TrF("modui.log.executed", dlc.Name));
            }
            catch (Exception ex)
            {
                SuspendScript(n);
                GD.PrintErr($"[DLC] script exec error for {dlc.Name}: {ex.Message}");
            }
        }
    }

    internal static bool VisualFilesReady(DlcManifest dlc) => dlc is { VisualOnly: true, Rejection: null } &&
        !string.IsNullOrEmpty(dlc.VisualEntry) && FileAccess.FileExists(dlc.Folder + "/" + dlc.VisualEntry);

    internal static bool VisualEntryFailed(DlcManifest dlc) => FailedVisualEntries.Contains(dlc);
    internal static bool VisualContentReady(string sku) => _loaded.Any(d => d.CosmeticSku == sku && VisualFilesReady(d) && !FailedVisualEntries.Contains(d));

    internal static void RefreshVisualEntitlements()
    {
        if (!HasScanned) return;
        if (DlcEntitlements.Recheck())
        {
            // Recover packages installed while the game was running. Scan only the loose manifests;
            // normal/non-visual DLC keeps the existing scene-based lifecycle.
            string exe = LooseData.InstallRoot;
            ScanDlcFrom(exe + "/DLC/", visualOnly: true);
            ScanDlcFrom("res://DLC/", visualOnly: true);
            FailedVisualEntries.Clear();
            ModVisualRegistry.Refresh();
        }
        SyncVisualEntries();
    }

    private static void SyncVisualEntries()
    {
        foreach (var pair in VisualEntries.ToArray())
        {
            var run = pair.Value;
            if (_loaded.Contains(run.Manifest) && IsDlcEnabled(pair.Key) && VisualFilesReady(run.Manifest)) continue;
            VisualEntries.Remove(pair.Key);
            ModVisualRegistry.Remove(run.Owner);
            if (GodotObject.IsInstanceValid(run.Entry)) run.Entry.QueueFree();
        }
        foreach (var dlc in _loaded.Where(d => d.VisualOnly).ToArray())
        {
            if (!IsDlcEnabled(dlc.Id) || !VisualFilesReady(dlc) || VisualEntries.ContainsKey(dlc.Id) || FailedVisualEntries.Contains(dlc)) continue;
            Node entry = null;
            ModVisualRegistry.Owner owner = null;
            try
            {
                var path = dlc.Folder + "/" + dlc.VisualEntry;
                var script = ResourceLoader.Load<Script>(path, cacheMode: ResourceLoader.CacheMode.IgnoreDeep);
                if (script == null || !script.CanInstantiate()) throw new InvalidOperationException("Invalid visual entry script.");
                // The entry receives no scene tree node or gameplay bridge. Keep it alive
                // off-tree across menu/career transitions for registered script callables.
                entry = new Node { Name = "DLC_" + dlc.Id };
                entry.SetScript(script);
                if (!entry.HasMethod("OnLoad")) throw new InvalidOperationException("Missing visual OnLoad.");
                if (entry.GetPropertyList().Any(p => p.TryGetValue("name", out var name) && name.AsString() == "dlc_folder"))
                    entry.Set("dlc_folder", dlc.Folder);
                owner = new(entry, dlc.Folder, true);
                var bridge = new ModVisualBridge();
                bridge.Bind(owner);
                VisualEntries.Add(dlc.Id, (entry, bridge, owner, dlc));
                ModVisualRegistry.Invoke(owner, new Callable(entry, "OnLoad"), default(Variant), bridge);
                Log("DLC", Loc.TrF("modui.log.registered", dlc.Name));
            }
            catch (Exception ex)
            {
                FailedVisualEntries.Add(dlc);
                VisualEntries.Remove(dlc.Id);
                ModVisualRegistry.Remove(owner);
                if (GodotObject.IsInstanceValid(entry)) entry.QueueFree();
                LogModError($"[DLC] Visual load failed for {dlc.Id} ({dlc.Folder}/{dlc.VisualEntry}): {ex}");
                ModVisualRegistry.Refresh();
            }
        }
    }

    internal const string VisualContract = "visual_cosmetics_v1";
    private static bool ValidVisualEntry(string path) => path.StartsWith("scripts/", StringComparison.Ordinal) &&
        path.EndsWith(".gd", StringComparison.Ordinal) && path.Split('/').All(segment =>
            segment.Length > 0 && segment is not ("." or "..") && segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'));

    private static void ScanDlcFrom(string root, bool visualOnly = false)
    {
        var dir = DirAccess.Open(root);
        if (dir == null) return;

        dir.ListDirBegin();
        while (true)
        {
            var name = dir.GetNext();
            if (string.IsNullOrEmpty(name)) break;
            if (name.StartsWith(".") || StudioArcade.IsBuiltIn(name)) continue;
            if (!dir.CurrentIsDir()) continue;

            string folder = root + name;
            string jsonPath = folder + "/dlc.json";
            if (!FileAccess.FileExists(jsonPath)) continue;

            try
            {
                using var f = FileAccess.Open(jsonPath, FileAccess.ModeFlags.Read);
                if (f == null) continue;
                using var doc = JsonDocument.Parse(f.GetAsText());
                var r = doc.RootElement;
                if (_loaded.Any(dlc => dlc.Id == name)) continue;
                bool isVisual = r.TryGetProperty("visual_only", out var screen) && screen.ValueKind == JsonValueKind.True;
                if (visualOnly && !isVisual) continue;
                var m = new DlcManifest
                {
                    Id = name,
                    Name = name,   // fallback: 先用文件夹名
                    Version = GetStr(r, "version", "1.0"),
                    Author = GetStr(r, "author", ""),
                    MinGameVersion = GetStr(r, "min_game_version", ""),
                    Catalog = isVisual ? "" : GetStr(r, "catalog", ""),
                    VisualOnly = isVisual,
                    CosmeticSku = GetStr(r, "cosmetic_sku", ""),
                    VisualEntry = GetStr(r, "entry_script", ""),
                    Description = "",
                    Folder = folder,
                    Type = isVisual ? "visual" : GetStr(r, "type", "data"),
                    Scene = isVisual ? "" : GetStr(r, "scene", ""),
                };

                (m.Name, m.Description) = DlcText.Manifest(folder, name);

                int api = r.TryGetProperty("api_version", out var apiValue) && apiValue.ValueKind == JsonValueKind.Number && apiValue.TryGetInt32(out var declared) ? declared : 0;
                m.Rejection = Compatibility(m.MinGameVersion, api, ModManager.GameVersion);
                if (m.Rejection == null && r.TryGetProperty("required_interfaces", out var required) &&
                    (required.ValueKind != JsonValueKind.Array || required.EnumerateArray().Any(method =>
                        method.ValueKind != JsonValueKind.String || (m.VisualOnly ? method.GetString() != VisualContract :
                            method.GetString() != VisualContract && !ModBridge.DlcInterfaces.Contains(method.GetString())))))
                    m.Rejection = "dlc.api_missing_interfaces";
                // Neither a copied manifest nor legacy loader fields can opt an official product
                // out of the license check. Visual-only packages never pass through the legacy loader.
                if (m.Rejection == null && (isVisual || DlcEntitlements.Known(name) || !string.IsNullOrEmpty(m.CosmeticSku)) &&
                    (!isVisual || name != m.CosmeticSku || name != GetStr(r, "id", "") || !DlcEntitlements.Known(m.CosmeticSku) || !ValidVisualEntry(m.VisualEntry)))
                    m.Rejection = "dlc.requirements_invalid";
                if (m.Rejection != null)
                {
                    _loaded.Add(m);
                    Log("DLC", Loc.TrF(m.Rejection, m.MinGameVersion));
                    continue;
                }

                if (m.VisualOnly)
                {
                    _loaded.Add(m); // Manifest only: script bytes are not loaded until authorized.
                    continue;
                }

                // 预加载入口场景/脚本
                if (!string.IsNullOrEmpty(m.Scene) && FileAccess.FileExists(m.Scene))
                {
                    m.LoadedScene = ResourceLoader.Load<PackedScene>(m.Scene);
                    Log("DLC", Loc.TrF("modui.log.scene", m.Name, m.Scene));
                }
                string entry = GetStr(r, "entry", "");
                if (!string.IsNullOrEmpty(entry))
                {
                    // The declared entry is relative to this DLC, including in Steam installations.
                    if (entry != System.IO.Path.GetFileName(entry) || !entry.EndsWith(".gd", StringComparison.Ordinal)) continue;
                    string path = folder + "/scripts/" + entry;
                    if (FileAccess.FileExists(path)) m.LoadedScript = ResourceLoader.Load<Script>(path);
                    if (m.LoadedScript == null || !m.LoadedScript.CanInstantiate())
                    {
                        m.LoadedScript = null;
                        Log("DLC", $"{m.Id}: could not load entry script {path}.");
                    }
                }
                // Packages published before an explicit entry was supported still use scripts/.
                var scriptPath = folder + "/scripts";
                if (string.IsNullOrEmpty(entry) && DirAccess.DirExistsAbsolute(scriptPath))
                {
                    var sd = DirAccess.Open(scriptPath);
                    if (sd != null)
                    {
                        sd.ListDirBegin();
                        while (true)
                        {
                            var sf = sd.GetNext();
                            if (string.IsNullOrEmpty(sf)) break;
                            if (sf.EndsWith(".gd"))
                            {
                                var gdPath = scriptPath + "/" + sf;
                                m.LoadedScript = ResourceLoader.Load<Script>(gdPath);
                                Log("DLC", Loc.TrF("modui.log.script", m.Name, sf));
                                break;
                            }
                        }
                        sd.ListDirEnd();
                    }
                }

                if (!_loaded.Any(dlc => dlc.Id == m.Id)) _loaded.Add(m);
                if (m.Type == "minigame" && (m.LoadedScene != null || m.LoadedScript != null))
                    _activeMinigames.Add(m);

                GD.Print($"[DLC] loaded: {m.Name} v{m.Version} (type={m.Type})");
                Log("DLC", Loc.TrF("modui.log.entry", m.Name, m.Version, m.Type));
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[DLC] failed to load {name}: {ex.Message}");
                Log("DLC", Loc.TrF("modui.log.failed", name, ex.Message));
            }
        }
        dir.ListDirEnd();
    }

    /// <summary>启动一个小游戏 DLC（挂载到 GameManager 下）</summary>
    public static Node LaunchMinigame(GameManager gm, DlcManifest dlc)
    {
        if (gm == null || dlc == null) return null;
        if (dlc.Type != "minigame" || dlc.Rejection != null || !IsDlcEnabled(dlc.Id)) return null;

        // 启动时从源码创建 GDScript，彻底绕过编辑器资源缓存
        Script script = null;
        if (!string.IsNullOrEmpty(dlc.Folder))
        {
            var sd = DirAccess.Open(dlc.Folder + "/scripts");
            if (sd != null)
            {
                sd.ListDirBegin();
                while (true)
                {
                    var sf = sd.GetNext();
                    if (string.IsNullOrEmpty(sf)) break;
                    if (sf.EndsWith(".gd"))
                    {
                        string gdPath = dlc.Folder + "/scripts/" + sf;
                        string source = FileAccess.GetFileAsString(gdPath);
                        if (!string.IsNullOrEmpty(source))
                        {
                            if (source.TrimStart().StartsWith("extends"))
                            {
                                var gd = new GDScript();
                                gd.SourceCode = source;
                                var err = gd.Reload();
                                if (err == Error.Ok)
                                {
                                    script = gd;
                                    Log("DLC", Loc.TrF("modui.log.source", dlc.Name, sf));
                                }
                                else
                                {
                                    GD.PrintErr($"[DLC] GDScript source has errors (code={err}), fallback to ResourceLoader");
                                    script = ResourceLoader.Load<Script>(gdPath);
                                }
                            }
                            else
                            {
                                Log("DLC", Loc.TrF("modui.log.fallback", dlc.Name, sf));
                                script = ResourceLoader.Load<Script>(gdPath);
                            }
                        }
                        else
                        {
                            Log("DLC", Loc.TrF("modui.log.empty", dlc.Name));
                            script = ResourceLoader.Load<Script>(gdPath);
                        }
                        break;
                    }
                }
                sd.ListDirEnd();
            }
        }

        if (script == null && dlc.LoadedScript != null)
            script = dlc.LoadedScript;

        if (script != null)
        {
            var n = new Node { Name = "DLC_" + dlc.Id };
            n.SetScript(script);
            gm.AddChild(n);
            MarkRunning(dlc.Id, n);
            var bridge = gm.GetNodeOrNull<ModBridge>("ModBridge");
            var owner = ModVisualRegistry.Track(n, dlc.Folder, true);
            try { if (n.HasMethod("OnLoad")) ModVisualRegistry.Invoke(owner, new Callable(n, "OnLoad"), gm, bridge); } catch (Exception ex) { GD.PrintErr($"[DLC] OnLoad error: {ex.Message}"); }
            return n;
        }
        if (dlc.LoadedScene != null)
        {
            var inst = dlc.LoadedScene.Instantiate();
            gm.AddChild(inst);
            MarkRunning(dlc.Id, inst);
            return inst;
        }
        Log("DlcManager", Loc.TrF("modui.log.no_scene", dlc.Name));
        return null;
    }

    private static string _logText = "=== Mod Log ===\n";
    private static string _logPath = "user://mod_log.txt";
    public static void Log(string source, string message) => WriteLog(source, message, false);
    internal static void LogModError(string message) => WriteLog("Mod", message, true);

    private static readonly object LogLock = new();
    private static void WriteLog(string source, string message, bool error)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] [{source}] {message}";
        if (error) GD.PrintErr(line); else GD.Print(line);
        lock (LogLock)
        {
            _logText += line + "\n";
            if (_logText.Length > 131072) _logText = _logText[^65536..];
            // 持久化到文件，打包后 Mod 作者可通过用户分享此文件调试
            try
            {
                using var f = FileAccess.Open(_logPath, FileAccess.ModeFlags.ReadWrite);
                if (f != null)
                {
                    f.Seek(f.GetLength());
                    f.StoreString(line + "\n");
                }
                else
                {
                    using var f2 = FileAccess.Open(_logPath, FileAccess.ModeFlags.Write);
                    f2?.StoreString(line + "\n");
                }
            }
            catch { /* 不阻塞游戏 */ }
        }
    }

    public static string ReadLog() { lock (LogLock) return _logText; }
    public static void ClearLog()
    {
        lock (LogLock)
        {
            _logText = "=== Mod Log ===\n";
            using var file = FileAccess.Open(_logPath, FileAccess.ModeFlags.Write);
            file?.StoreString(_logText);
        }
        Log("DlcManager", Loc.Tr("modui.log.cleared"));
    }

    internal static string CatalogPath(DlcManifest dlc) => !string.IsNullOrWhiteSpace(dlc.Catalog) &&
        dlc.Catalog == Path.GetFileName(dlc.Catalog) ? dlc.Folder + "/" + dlc.Catalog : "";

    private static string GetStr(JsonElement e, string key, string fallback) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;
}
