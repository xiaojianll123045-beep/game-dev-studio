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
    public string Type;      // "minigame", "data", "script", "language"
    public string Scene;     // 入口场景路径（用于 minigame 类型）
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
    private static bool TryVersion(string value, out Version version)
    {
        version = null;
        string[] parts = (value ?? "").Trim().TrimStart('v').Split('.');
        if (parts.Length is < 2 or > 4 || !Version.TryParse(string.Join('.', parts), out var parsed)) return false;
        version = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build), Math.Max(0, parsed.Revision));
        return true;
    }

    internal static string Compatibility(string minimum, int api, string current)
    {
        if (!TryVersion(minimum, out var min) || !TryVersion(current, out var installed)) return "dlc.requirements_invalid";
        if (installed < min) return "dlc.version_required";
        return api == ApiVersion ? null : "dlc.api_unsupported";
    }

    private static List<DlcManifest> _loaded = new();
    private static List<DlcManifest> _activeMinigames = new();
    private static HashSet<string> _enabledDlcIds = new();
    private static HashSet<string> _runningDlcIds = new();
    private static List<ModMinigame> _modMinigames = new();
    public static IReadOnlyList<DlcManifest> Loaded => _loaded;
    public static IReadOnlyList<DlcManifest> ActiveMinigames => _activeMinigames;
    public static IReadOnlyList<ModMinigame> ModMinigames => _modMinigames;
    public static bool IsDlcRunning(string id) => _runningDlcIds.Contains(id);
    public static bool IsDlcEnabled(string id) => _enabledDlcIds.Contains(id) && _loaded.Any(d => d.Id == id && d.Rejection == null);
    public static bool HasScanned { get; private set; }
    public static void EnableDlc(string id) { if (!_loaded.Any(d => d.Id == id && d.Rejection == null)) return; _enabledDlcIds.Add(id); SaveEnabled(); if (SupporterCosmetics.IsPack(id)) SupporterCosmetics.Refresh(); }
    public static void DisableDlc(string id) { _enabledDlcIds.Remove(id); _runningDlcIds.Remove(id); SaveEnabled(); if (SupporterCosmetics.IsPack(id)) SupporterCosmetics.Refresh(); }
    public static void MarkRunning(string id, Node trackNode) { _runningDlcIds.Add(id); if (trackNode != null) trackNode.TreeExited += () => _runningDlcIds.Remove(id); }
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
            var json = arr.ToJsonString();
            using var f = FileAccess.Open("user://dlc_enabled.json", FileAccess.ModeFlags.Write);
            if (f != null) { f.StoreString(json); Log("DlcManager", Loc.TrF("modui.log.saved", _enabledDlcIds.Count)); }
        }
        catch (Exception ex) { GD.PrintErr($"[DLC] save failed: {ex.Message}"); }
    }

    public static void LoadEnabled()
    {
        try
        {
            if (!FileAccess.FileExists("user://dlc_enabled.json"))
            {
                _enabledDlcIds.Clear();
                return;
            }
            using var f = FileAccess.Open("user://dlc_enabled.json", FileAccess.ModeFlags.Read);
            if (f == null) return;
            var raw = f.GetAsText();
            using var doc = JsonDocument.Parse(raw);
            var enabled = new HashSet<string>();
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                var id = el.GetString();
                if (!string.IsNullOrEmpty(id) && !StudioArcade.IsBuiltIn(id)) enabled.Add(id);
            }
            _enabledDlcIds = enabled;
            Log("DlcManager", Loc.TrF("modui.log.loaded", _enabledDlcIds.Count));
        }
        catch (Exception ex) { GD.PrintErr($"[DLC] load failed: {ex.Message}"); }
    }

    public static void ScanAll()
    {
        Log("DlcManager", Loc.Tr("modui.log.scan"));
        _loaded.Clear();
        _activeMinigames.Clear();
        // 扫 exe 同目录（安装包根目录），用户放 DLC/ 文件夹在旁边
        string exeDir = System.IO.Path.GetDirectoryName(OS.GetExecutablePath());
        if (DirAccess.DirExistsAbsolute(exeDir + "/DLC"))
            ScanDlcFrom(exeDir + "/DLC/");
        // 扫 res://DLC（开发环境用，导出后 PCK 已排除 DLC）
        ScanDlcFrom("res://DLC/");
        LoadEnabled();
        SupporterCosmetics.Refresh();
        HasScanned = true;
        Log("DlcManager", Loc.TrF("modui.log.scan_done", _loaded.Count, _activeMinigames.Count, _enabledDlcIds.Count));
        // Menu registration is separate from a live session. Session entries run once after its managers are ready.
        var menuBridge = Engine.HasSingleton("ModBridge") ? Engine.GetSingleton("ModBridge") as ModBridge : null;
        if (menuBridge == null || menuBridge.studio_session_ready()) return;
        foreach (var dlc in _loaded.Where(d => d.LoadedScript != null && _enabledDlcIds.Contains(d.Id) && d.Type != "minigame"))
        {
            try
            {
                var n = new Node { Name = "DLC_" + dlc.Id };
                n.SetScript(dlc.LoadedScript);
                n.Set("dlc_folder", dlc.Folder);
                // 暂时不加入场景树，只调用 OnLoad 注册设置
                if (n.HasMethod("OnLoad"))
                    n.Call("OnLoad", new Variant(), menuBridge);
                n.QueueFree();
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
        foreach (var dlc in _loaded.Where(d => d.LoadedScript != null && _enabledDlcIds.Contains(d.Id) && d.Type != "minigame"))
        {
            try
            {
                string name = "DLC_" + dlc.Id;
                if (parent.HasNode(name)) continue;
                var n = new Node { Name = name };
                n.SetScript(dlc.LoadedScript);
                n.Set("dlc_folder", dlc.Folder);
                parent.AddChild(n);
                if (n.HasMethod("OnLoad")) n.Call("OnLoad", parent, bridge);
                if (parent is GameManager game && (dlc.Id == GameManager.FoundrySlot && !game.FoundryAvailable ||
                    dlc.Id == GameManager.FranchiseSlot && !game.FranchiseAvailable))
                {
                    Log("DLC", $"{dlc.Id}: OnLoad did not register the workbench ({dlc.Folder}).");
                    n.Name = "FailedDLC_" + dlc.Id;
                    n.QueueFree();
                    continue;
                }
                MarkRunning(dlc.Id, n);
                Log("DLC", Loc.TrF("modui.log.executed", dlc.Name));
            }
            catch (Exception ex) { GD.PrintErr($"[DLC] script exec error for {dlc.Name}: {ex.Message}"); }
        }
    }

    private static void ScanDlcFrom(string root)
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
                var m = new DlcManifest
                {
                    Id = name,
                    Name = name,   // fallback: 先用文件夹名
                    Version = GetStr(r, "version", "1.0"),
                    Author = GetStr(r, "author", ""),
                    MinGameVersion = GetStr(r, "min_game_version", ""),
                    Catalog = GetStr(r, "catalog", ""),
                    Description = "",
                    Folder = folder,
                    Type = GetStr(r, "type", "data"),
                    Scene = GetStr(r, "scene", ""),
                };

                // 从 dlc_{lang}.json 读取显示名称/描述
                string langCode = Loc.LangNames[Loc.CurrentLang];
                string locPath = folder + "/dlc_" + langCode + ".json";
                if (FileAccess.FileExists(locPath))
                {
                    try
                    {
                        using var fl = FileAccess.Open(locPath, FileAccess.ModeFlags.Read);
                        if (fl != null)
                        {
                            var locDoc = JsonDocument.Parse(fl.GetAsText());
                            var lr = locDoc.RootElement;
                            if (lr.TryGetProperty("name", out var ln)) m.Name = ln.GetString() ?? m.Name;
                            if (lr.TryGetProperty("description", out var ld)) m.Description = ld.GetString() ?? "";
                        }
                    }
                    catch { }
                }
                // 兼容旧版：未找到语言文件时从 dlc.json 读取
                else
                {
                    if (r.TryGetProperty("name", out var on)) m.Name = on.GetString() ?? m.Name;
                    if (r.TryGetProperty("description", out var od)) m.Description = od.GetString() ?? "";
                }

                int api = r.TryGetProperty("api_version", out var apiValue) && apiValue.ValueKind == JsonValueKind.Number && apiValue.TryGetInt32(out var declared) ? declared : 0;
                m.Rejection = Compatibility(m.MinGameVersion, api, ModManager.GameVersion);
                if (m.Rejection == null && r.TryGetProperty("required_interfaces", out var required) &&
                    (required.ValueKind != JsonValueKind.Array || required.EnumerateArray().Any(method =>
                        method.ValueKind != JsonValueKind.String || !ModBridge.DlcInterfaces.Contains(method.GetString()))))
                    m.Rejection = "dlc.api_missing_interfaces";
                if (m.Rejection != null)
                {
                    _loaded.Add(m);
                    Log("DLC", Loc.TrF(m.Rejection, m.MinGameVersion));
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
            _runningDlcIds.Add(dlc.Id);
            n.TreeExited += () => { _runningDlcIds.Remove(dlc.Id); };
            var bridge = gm.GetNodeOrNull<ModBridge>("ModBridge");
            try { if (n.HasMethod("OnLoad")) n.Call("OnLoad", gm, bridge); } catch (Exception ex) { GD.PrintErr($"[DLC] OnLoad error: {ex.Message}"); }
            return n;
        }
        if (dlc.LoadedScene != null)
        {
            var inst = dlc.LoadedScene.Instantiate();
            gm.AddChild(inst);
            return inst;
        }
        Log("DlcManager", Loc.TrF("modui.log.no_scene", dlc.Name));
        return null;
    }

    private static string _logText = "=== Mod Log ===\n";
    private static string _logPath = "user://mod_log.txt";
    public static void Log(string source, string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] [{source}] {message}";
        GD.Print(line);
        _logText += line + "\n";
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

    public static string ReadLog() => _logText;
    public static void ClearLog()
    {
        _logText = "=== Mod Log ===\n";
        FileAccess.Open(_logPath, FileAccess.ModeFlags.Write)?.StoreString(_logText);
        Log("DlcManager", Loc.Tr("modui.log.cleared"));
    }

    internal static string CatalogPath(DlcManifest dlc) => !string.IsNullOrWhiteSpace(dlc.Catalog) &&
        dlc.Catalog == Path.GetFileName(dlc.Catalog) ? dlc.Folder + "/" + dlc.Catalog : "";

    private static string GetStr(JsonElement e, string key, string fallback) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;
}
