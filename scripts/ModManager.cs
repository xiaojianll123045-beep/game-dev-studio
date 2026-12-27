using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

/// <summary>
/// Mod 管理系统。支持语言 / 数据 / 脚本三类 Mod。
/// </summary>
public static class ModManager
{
    /// <summary>已加载的所有 Mod 清单</summary>
    public static List<ModManifest> LoadedMods { get; } = new();

    /// <summary>启用状态（持久化）</summary>
    public static HashSet<string> EnabledMods { get; } = new();

    /// <summary>加载错误信息集合，供 UI 显示</summary>
    public static List<string> LoadErrors { get; } = new();
    /// <summary>Mod 加载状态：modId → "OK" / "SKIP:..." / "FAIL:..."</summary>
    public static Dictionary<string, string> ModStatus { get; } = new();

    // ModStatus is public. Keep its diagnostic tokens stable for mod callers.
    private const string NeedsVersion = "SKIP:需要 v";
    private const string MissingDependency = "SKIP:缺依赖 ";
    private const string Conflict = "FAIL:冲突";
    private const string Unconfirmed = "SKIP:未确认风险";

    internal static string DisplayStatus(string id)
    {
        if (!ModStatus.TryGetValue(id, out var status)) return "?";
        return status switch
        {
            "OK" => Loc.Tr("modui.load.ok"),
            Conflict => Loc.Tr("modui.load.conflict"),
            Unconfirmed => Loc.Tr("modui.load.unconfirmed"),
            _ when status.StartsWith(NeedsVersion, StringComparison.Ordinal) => Loc.TrF("modui.load.version", status[NeedsVersion.Length..]),
            _ when status.StartsWith(MissingDependency, StringComparison.Ordinal) => Loc.TrF("modui.load.dependency", status[MissingDependency.Length..]),
            _ when status.StartsWith("FAIL:", StringComparison.Ordinal) => Loc.TrF("modui.load.failed", status[5..]),
            _ => status
        };
    }

    /// <summary>当前游戏版本</summary>
    public static string GameVersion => ProjectSettings.GetSetting("application/config/version").AsString();

    private const string ModsRoot = "res://mods/";
    private const string ConfigPath = "user://mods_enabled.json";
    private const string LoadOrderPath = "user://mods_load_order.json";

    /// <summary>是否启用自定义加载顺序</summary>
    public static bool UseCustomLoadOrder { get; set; }

    /// <summary>自定义加载顺序（modId → 优先级数字，数字越小越先加载）</summary>
    public static Dictionary<string, int> LoadOrderConfig { get; } = new();

    // ── 初始化 ──

    /// <summary>扫描并加载所有 Mod（由 GameManager 在启动时调用）</summary>
    public static void Init()
    {
        LoadEnabledConfig();
        LoadLoadOrderConfig();
        ScanMods(WorkshopSubscriptions.ReadInstalled());
    }

    private static List<WorkshopInstall> _installed = new();

    internal static event Action CatalogChanged;

    internal static void UpdateWorkshop(List<WorkshopInstall> installed)
    {
        if (!_installed.SequenceEqual(installed)) ScanMods(installed);
    }

    private static void ScanMods(List<WorkshopInstall> installed)
    {
        foreach (var obsolete in _installed.Except(installed))
        {
            ConfirmedRiskyMods.Remove(obsolete.ModId);
            ModStatus.Remove(obsolete.ModId);
        }
        _installed = installed;
        DlcText.ForgetPackageLocales();
        LoadedMods.Clear();
        var paths = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);

        void Add(string folder, string workshopId = null)
        {
            string path = System.IO.Path.GetFullPath(ProjectSettings.GlobalizePath(folder)).Replace('\\', '/');
            if (paths.Contains(path)) return;
            var manifest = ModManifest.Load(folder);
            // The old local Foundry package uses the same save slot as the official DLC.
            if (manifest == null || manifest.Id == GameManager.FoundrySlot) return;
            if (workshopId != null) manifest.Id = workshopId;
            if (!ids.Add(manifest.Id)) return;
            paths.Add(path);
            LoadedMods.Add(manifest);
        }

        void ScanLocal(string root)
        {
            using var dir = DirAccess.Open(root);
            if (dir == null) return;
            foreach (string name in dir.GetDirectories())
                if (!name.StartsWith(".", StringComparison.Ordinal)) Add(root + name);
        }

        string exeDir = LooseData.InstallRoot.Replace('\\', '/');
        ScanLocal(exeDir + "/mods/");
        ScanLocal(ModsRoot);
        foreach (var item in installed) Add(item.Folder, item.ModId);
        CatalogChanged?.Invoke();
    }

    // ── 启用 / 禁用 ──

    public static bool IsEnabled(ModManifest m) => EnabledMods.Contains(m.Id);

    public static void SetEnabled(ModManifest m, bool enabled)
    {
        if (enabled) EnabledMods.Add(m.Id);
        else
        {
            EnabledMods.Remove(m.Id);
            ModVisualRegistry.WithdrawCommunityFolder(m.Folder);
        }
        SaveEnabledConfig();
    }

    /// <summary>应用所有已启用的 Mod（在游戏启动时调用）</summary>
    public static void ApplyAll(GameManager gm)
    {
        IndustryScenarioMods.Reset();
        LoadErrors.Clear();
        ModStatus.Clear();
        EmployeePortraitMods.Clear();

        var enabled = LoadedMods.Where(m => IsEnabled(m)).ToList();

        // 版本检查
        var enabledIds = new HashSet<string>(enabled.Select(m => m.Id));
        var skipIds = new HashSet<string>();
        foreach (var mod in enabled)
        {
            if (!string.IsNullOrEmpty(mod.MinGameVersion) && CompareVersion(mod.MinGameVersion, GameVersion) > 0)
            {
                ModStatus[mod.Id] = NeedsVersion + mod.MinGameVersion;
                string msg = Loc.TrF("modui.load.version_log", mod.Name, mod.MinGameVersion, GameVersion);
                LoadErrors.Add(msg); DlcManager.Log("Mod", msg);
                skipIds.Add(mod.Id);
            }
            foreach (var conflict in mod.Conflicts)
            {
                if (enabledIds.Contains(conflict))
                {
                    ModStatus[mod.Id] = Conflict;
                    skipIds.Add(mod.Id);
                    string msg = Loc.TrF("modui.load.conflict_log", mod.Name, conflict);
                    LoadErrors.Add(msg); DlcManager.Log("Mod", msg);
                }
            }
            foreach (var dep in mod.Dependencies)
            {
                if (!enabledIds.Contains(dep))
                {
                    ModStatus[mod.Id] = MissingDependency + dep;
                    string msg = Loc.TrF("modui.load.dependency_log", mod.Name, dep);
                    LoadErrors.Add(msg); DlcManager.Log("Mod", msg);
                    skipIds.Add(mod.Id);
                }
            }
        }

        // 拓扑排序：被依赖的 Mod 先加载
        var valid = enabled.Where(m => !skipIds.Contains(m.Id)).ToList();
        foreach (var mod in LoadSequence(valid))
        {
            string missing = mod.Dependencies.FirstOrDefault(id => ModStatus.GetValueOrDefault(id) != "OK");
            if (missing != null)
            {
                ModStatus[mod.Id] = MissingDependency + missing;
                string message = Loc.TrF("modui.load.dependency_log", mod.Name, missing);
                LoadErrors.Add(message);
                DlcManager.Log("Mod", message);
                continue;
            }
            var scan = ModSecurityScanner.ScanMod(mod.Folder, mod.Id);
            if (RequiresApproval(mod, scan) && !HasContentApproval(mod))
            {
                ModStatus[mod.Id] = Unconfirmed;
                DlcManager.Log("Mod", Loc.TrF("modui.load.unconfirmed_log", mod.Name));
                continue;
            }

            ApplyMod(mod, gm);
            if (ModStatus.TryGetValue(mod.Id, out string status) && status.StartsWith("FAIL:", StringComparison.Ordinal)) continue;
            if (mod.IsData || mod.HasScripts) EmployeePortraitMods.Apply(mod);
            ModStatus[mod.Id] = "OK";
            DlcManager.Log("Mod", Loc.TrF("modui.load.loaded_log", mod.Name, mod.TypeLabel));
            foreach (var err in LoadErrors.FindAll(e => e.Contains($"[{mod.Name}]")))
                DlcManager.Log("Mod", err);
        }
        foreach (var template in BlackSwanModDB.ConvertToTemplates())
            BlackSwanManager.RegisterTemplate(template);

        GD.Print($"[Mod] 所有 Mod 加载完成，共 {enabled.Count} 个");
    }

    internal static IEnumerable<ModManifest> MultiplayerMods()
    {
        Init();
        var enabled = LoadedMods.Where(IsEnabled).ToArray();
        var ids = enabled.Select(mod => mod.Id).ToHashSet(StringComparer.Ordinal);
        var available = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<ModManifest>();
        foreach (var mod in LoadSequence(enabled, reportCycles: false))
        {
            if (!mod.Dependencies.All(available.Contains) || mod.Conflicts.Any(ids.Contains)
                || CompareVersion(mod.MinGameVersion, GameVersion) > 0 || NeedsRiskConfirm(mod)) continue;
            available.Add(mod.Id);
            if (mod.MultiplayerEntry is string entry && FileAccess.FileExists(entry)) entries.Add(mod);
        }
        return entries;
    }

    private static int CompareVersion(string a, string b)
    {
        if (DlcManager.CompareGameVersions(a, b) is int comparison) return comparison;
        var partsA = a.Split('.');
        var partsB = b.Split('.');
        int maxLen = Math.Max(partsA.Length, partsB.Length);
        for (int i = 0; i < maxLen; i++)
        {
            int va = i < partsA.Length && int.TryParse(partsA[i], out var x) ? x : 0;
            int vb = i < partsB.Length && int.TryParse(partsB[i], out var y) ? y : 0;
            if (va != vb) return va.CompareTo(vb);
        }
        return 0;
    }

    // User priority breaks ties between ready mods. A hard dependency always loads first.
    internal static List<ModManifest> LoadSequence(IEnumerable<ModManifest> mods, bool reportCycles = true)
    {
        var pending = mods.OrderBy(m => UseCustomLoadOrder ? GetLoadOrder(m.Id) : 0).ToList();
        var waiting = pending.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var result = new List<ModManifest>();
        while (pending.Count > 0)
        {
            var ready = pending.Where(m => !m.Dependencies.Any(waiting.Contains));
            // An optional dependency cycle can be broken without dropping either mod.
            var next = ready.FirstOrDefault(m => !m.OptionalDependencies.Any(waiting.Contains)) ?? ready.FirstOrDefault();
            if (next == null)
            {
                if (!reportCycles) break;
                foreach (var mod in pending)
                {
                    string message = Loc.TrF("modui.load.cycle", mod.Name);
                    LoadErrors.Add(message);
                    ModStatus[mod.Id] = MissingDependency + mod.Dependencies.First(waiting.Contains);
                }
                break;
            }
            result.Add(next);
            waiting.Remove(next.Id);
            pending.Remove(next);
        }
        return result;
    }

    internal static void EndGameplaySession()
    {
        IndustryScenarioMods.Reset();
        foreach (var entry in ActiveScriptMods.OfType<Node>()) ModVisualRegistry.Withdraw(entry);
        ActiveScriptMods.Clear();
        ModAPI.EndSession();
        ModMethodOverride.Clear();
        ModAssetOverride.Clear();
        EmployeePortraitMods.Clear();
        TraitModDB.Clear();
        GameComponentDB.ClearModComponents();
        TechTreeData.RestoreAfterMods();
        NameDB.Clear();
        BalanceModDB.Overrides.Clear();
        EventModDB.CustomEvents.Clear();
        AchievementModDB.CustomAchievements.Clear();
        CrisisModDB.CustomCrisisNodes.Clear();
        BlackSwanModDB.CustomBlackSwans.Clear();
        BlackSwanManager.ClearModTemplates();
    }

    /// <summary>应用单个 Mod</summary>
    public static void ApplyMod(ModManifest mod, GameManager gm)
    {
        if ((mod.IsData || mod.HasScripts) && !IndustryScenarioMods.Apply(mod)) return;
        if (mod.IsLanguage || mod.IsData || mod.HasScripts)
        {
            ModSandbox.RegisterMod(mod.Id, mod.Name);
            ModAssetOverride.Apply(mod);
            LoadModLocales(mod);
            if (mod.IsData || mod.HasScripts) ApplyDataMod(mod, gm);
            if (mod.HasScripts) ApplyScriptMod(mod, gm);
        }

        // 从 Mod 文件夹加载程序集
        string asmDir = mod.Folder + "/assemblies";
        if (DirAccess.DirExistsAbsolute(asmDir))
            ModAssemblyLoader.LoadAllFrom(asmDir, gm);
    }

    /// <summary>扫描 Mod 并显示风险确认弹窗</summary>
    public static void ScanAndConfirmMods(GameManager gm)
    {
        var risky = new List<(ModManifest mod, ScanResult scan)>();
        var safe = new List<ModManifest>();

        foreach (var mod in LoadedMods)
        {
            if (!EnabledMods.Contains(mod.Id)) continue;
            var scan = ModSecurityScanner.ScanMod(mod.Folder, mod.Id);
            if (!RequiresApproval(mod, scan) || HasContentApproval(mod)) continue;
            if (scan.RiskLevel >= ModRiskLevel.Medium)
                risky.Add((mod, scan));
            else if (mod.HasScripts)
                safe.Add(mod);
        }

        if (risky.Count == 0 && safe.Count == 0) return;

        if (risky.Count > 0)
        {
            ShowNextScanWarning(gm, risky, 0, () => ShowSafeConfirmAll(gm, safe));
        }
        else
        {
            ShowSafeConfirmAll(gm, safe);
        }
    }

    private static void ShowSafeConfirmAll(GameManager gm, List<ModManifest> safeMods)
    {
        if (safeMods.Count == 0) return;
        int idx = 0;
        ShowNextSafeConfirm(gm, safeMods, idx);
    }

    private static void ShowNextSafeConfirm(GameManager gm, List<ModManifest> safeMods, int idx)
    {
        if (idx >= safeMods.Count) return;
        var mod = safeMods[idx];
        var revision = ContentRevision(mod);
        gm.ShowChoicePopup(
            $"📋 {Loc.Tr("mod_risk.final_title_safe")}: {mod.Name}",
            Loc.Tr("mod_risk.final_msg_safe"),
            Loc.Tr("mod_risk.continue"),
            Loc.Tr("mod_risk.cancel"),
            () => { ConfirmContent(mod, revision); ShowNextSafeConfirm(gm, safeMods, idx + 1); },
            () => { SetEnabled(mod, false); ShowNextSafeConfirm(gm, safeMods, idx + 1); },
            new Color(0.8f, 0.9f, 0.8f)
        );
    }

    private static void OpenModFolder(string folder)
    {
        string abs = ProjectSettings.GlobalizePath(folder);
        OS.ShellShowInFileManager(abs);
    }

    private static void ShowFinalConfirm(GameManager gm, ModManifest mod, ScanResult scan, Action onConfirm)
    {
        int riskTypes = (scan.Patterns.Count > 0 ? 1 : 0) + (scan.DllFiles.Count > 0 ? 1 : 0) + (scan.ScriptFiles.Count > 0 ? 1 : 0);
        bool hasRisk = riskTypes > 0;

        string title = hasRisk
            ? Loc.TrF("mod_risk.final_title", riskTypes)
            : Loc.Tr("mod_risk.final_title_safe");
        string msg = hasRisk
            ? Loc.TrF("mod_risk.final_msg_fmt", riskTypes)
            : Loc.Tr("mod_risk.final_msg_safe");

        // 第一层最终确认
        gm.ShowChoicePopup(title, msg,
            hasRisk ? Loc.Tr("mod_risk.final_accept") : Loc.Tr("mod_risk.continue"),
            Loc.Tr("mod_risk.cancel"),
            () =>
            {
                if (hasRisk && riskTypes >= 3)
                {
                    // 3+ 风险加一层嘲讽确认
                    gm.ShowChoicePopup(
                        Loc.Tr("mod_risk.troll_title"),
                        Loc.Tr("mod_risk.troll_msg"),
                        Loc.Tr("mod_risk.troll_confirm"),
                        Loc.Tr("mod_risk.cancel"),
                        () => ShowTimedConfirm(gm, mod, onConfirm),
                        () => { },
                        new Color(1f, 0.3f, 0.2f)
                    );
                }
                else
                {
                    ShowTimedConfirm(gm, mod, onConfirm);
                }
            },
            () => { },
            hasRisk ? new Color(1f, 0.85f, 0.7f) : new Color(0.8f, 0.9f, 0.8f)
        );
    }

    private static void ShowTimedConfirm(GameManager gm, ModManifest mod, Action onConfirm)
    {
        // 先显示等待提示
        gm.ShowPopup(
            Loc.Tr("mod_risk.timed_title"),
            Loc.TrF("mod_risk.timed_wait", 5),
            new Color(1f, 0.4f, 0.3f)
        );

        // 5秒后显示真正的确认按钮
        var timer = new Timer { WaitTime = 5, OneShot = true };
        gm.AddChild(timer);
        timer.Timeout += () =>
        {
            timer.QueueFree();
            gm.ShowChoicePopup(
                Loc.Tr("mod_risk.timed_title"),
                Loc.Tr("mod_risk.timed_msg"),
                Loc.Tr("mod_risk.timed_ready"),
                Loc.Tr("mod_risk.cancel"),
                onConfirm,
                () => { },
                new Color(1f, 0.4f, 0.3f)
            );
        };
        timer.Start();
    }

    private static void ShowNextScanWarning(GameManager gm, List<(ModManifest mod, ScanResult scan)> queue, int idx, Action onAllDone = null)
    {
        if (idx >= queue.Count) { onAllDone?.Invoke(); return; }
        var (mod, scan) = queue[idx];
        var revision = ContentRevision(mod);

        int riskTypes = (scan.Patterns.Count > 0 ? 1 : 0) + (scan.DllFiles.Count > 0 ? 1 : 0) + (scan.ScriptFiles.Count > 0 ? 1 : 0);
        string summary;

        if (riskTypes >= 3) summary = Loc.Tr("mod_risk.summary_3");
        else if (riskTypes == 2) summary = Loc.Tr("mod_risk.summary_2");
        else if (riskTypes == 1) summary = Loc.Tr("mod_risk.summary_1");
        else summary = "";

        var parts = new List<string>();
        if (!string.IsNullOrEmpty(summary)) parts.Add(summary);

        if (scan.Patterns.Count > 0)
        {
            parts.Add($"\n⚠️ {Loc.Tr("mod_risk.danger_patterns")}:");
            foreach (var p in scan.Patterns.Take(10))
                parts.Add($"   {p.File}:{p.Line}: {p.Code} ← {p.Reason}");
        }

        if (scan.DllFiles.Count > 0)
        {
            parts.Add($"\n⚠️ {Loc.Tr("mod_risk.dll_found")}:");
            foreach (var dll in scan.DllFiles)
                parts.Add($"   - {dll}");
            parts.Add(Loc.Tr("mod_risk.dll_warn"));
        }

        if (scan.ScriptFiles.Count > 0)
        {
            parts.Add($"\n⚠️ {Loc.Tr("mod_risk.script_files")}:");
            foreach (var sf in scan.ScriptFiles)
                parts.Add($"   - {sf}");
            parts.Add(Loc.Tr("mod_risk.script_warn"));
        }

        // GDScript 沙箱提示
        if (scan.HasGDScript && scan.GDScriptCount > 0)
            parts.Add($"\nℹ️ {Loc.Tr("mod_risk.gdscript_warn")}");

        parts.Add($"\n{Loc.Tr("mod_risk.disclaimer")}");

        string fullMsg = string.Join("\n", parts);

        gm.ShowTriChoicePopup(
            $"⚠️ {Loc.Tr("mod_risk.title")}: {mod.Name}",
            fullMsg,
            Loc.Tr("mod_risk.confirm_risk"),
            Loc.Tr("mod_risk.reject"),
            Loc.Tr("mod_risk.open_folder"),
            () => ShowFinalConfirm(gm, mod, scan, () => {
                ConfirmContent(mod, revision);
                ShowNextScanWarning(gm, queue, idx + 1, onAllDone);
            }),
            () => { SetEnabled(mod, false); ShowNextScanWarning(gm, queue, idx + 1, onAllDone); },
            () => OpenModFolder(mod.Folder),
            scan.RiskLevel switch
            {
                ModRiskLevel.Medium => new Color(1f, 0.6f, 0.2f),
                ModRiskLevel.High => new Color(1f, 0.4f, 0.2f),
                ModRiskLevel.Critical => new Color(1f, 0.2f, 0.2f),
                ModRiskLevel.Dangerous => new Color(0.8f, 0.1f, 0.1f),
                _ => new Color(1f, 0.6f, 0.2f)
            }
        );
    }

    // ── 语言 Mod ──

    private static void LoadModLocales(ModManifest mod)
    {
        // 扫描 mod 目录下的 locale/*.json 文件
        var localeDir = mod.Folder + "/locale";
        using var dir = DirAccess.Open(localeDir);
        if (dir == null) return;

        dir.ListDirBegin();
        while (true)
        {
            var file = dir.GetNext();
            if (string.IsNullOrEmpty(file)) break;
            if (file.EndsWith(".json"))
            {
                string langCode = file.Replace(".json", "");
                string path = localeDir + "/" + file;
                using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
                if (f != null)
                {
                    string raw = f.GetAsText();
                    var dict = new Dictionary<string, string>();
                    ParseSimpleJson(dict, raw);
                    Loc.MergeDictionary(langCode, dict);
                }
            }
        }
        dir.ListDirEnd();
    }

    // ── 数据 Mod ──

    private static void ApplyDataMod(ModManifest mod, GameManager gm)
    {
        string dataDir = mod.Folder + "/data";

            TryLoadAndMerge(dataDir + "/components.json", GameComponentDB.MergeFromJson);
            TryLoadAndMerge(dataDir + "/techs.json", TechTreeData.MergeFromJson);
            TryLoadAndMerge(dataDir + "/names.json", NameDB.MergeFromJson);
            TryLoadAndMerge(dataDir + "/balance.json", BalanceModDB.MergeFromJson);
            TryLoadAndMerge(dataDir + "/traits.json", TraitModDB.MergeFromJson);
            TryLoadAndMerge(dataDir + "/events.json", EventModDB.MergeFromJson);
            TryLoadAndMerge(dataDir + "/achievements.json", AchievementModDB.MergeFromJson);
            TryLoadAndMerge(dataDir + "/crisis.json", CrisisModDB.MergeFromJson);
            TryLoadAndMerge(dataDir + "/blackswan.json", BlackSwanModDB.MergeFromJson);

        GD.Print($"[Mod] 数据 Mod 已加载: {mod.Name}");
    }

    private static void TryLoadAndMerge(string path, Action<string> mergeAction)
    {
        if (!FileAccess.FileExists(path)) return;
        using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (f != null) mergeAction(f.GetAsText());
    }

    // ── 脚本 Mod ──

    /// <summary>IDs whose reviewed content matched during this session (for diagnostics).</summary>
    public static HashSet<string> ConfirmedRiskyMods { get; } = new();

    private static string ApprovalStore => ProjectSettings.GlobalizePath("user://mod_approvals");
    private static bool RequiresApproval(ModManifest mod, ScanResult scan) => mod.HasScripts || scan.RiskLevel >= ModRiskLevel.Medium;
    internal static string ContentRevision(ModManifest mod) => ModContentApproval.Revision(ProjectSettings.GlobalizePath(mod.Folder));

    internal static bool ConfirmContent(ModManifest mod, string expectedRevision)
    {
        if (!LoadedMods.Contains(mod) || !ModContentApproval.Remember(ApprovalStore, mod.Id,
                ProjectSettings.GlobalizePath(mod.Folder), expectedRevision)) return false;
        ConfirmedRiskyMods.Add(mod.Id);
        return true;
    }

    private static bool HasContentApproval(ModManifest mod)
    {
        bool approved = ModContentApproval.Matches(ApprovalStore, mod.Id, ContentRevision(mod));
        if (approved) ConfirmedRiskyMods.Add(mod.Id);
        else ConfirmedRiskyMods.Remove(mod.Id);
        return approved;
    }

    public static bool NeedsRiskConfirm(ModManifest mod) =>
        (mod.HasScripts || ModSecurityScanner.ScanMod(mod.Folder, mod.Id).RiskLevel >= ModRiskLevel.Medium) && !HasContentApproval(mod);

    /// <summary>活跃的脚本 Mod 对象（持久化引用，避免 GC）</summary>
    public static List<GodotObject> ActiveScriptMods { get; } = new();

    private static void ApplyScriptMod(ModManifest mod, GameManager gm)
    {
        // 脚本 Mod 通过 GDScript 执行
        string scriptDir = mod.Folder + "/scripts";
        var dir = DirAccess.Open(scriptDir);
        if (dir == null) return;

        dir.ListDirBegin();
        while (true)
        {
            var file = dir.GetNext();
            if (string.IsNullOrEmpty(file)) break;
            if (file.EndsWith(".gd"))
            {
                string path = scriptDir + "/" + file;
                if (FileAccess.FileExists(path))
                {
                    try
                    {
                        GD.Print($"[Mod] loading script: {path}");
                        // Local edits and Workshop updates can replace a script at the same path.
                        // Read the installed revision for this scene.
                        var script = ResourceLoader.Load<GDScript>(path, cacheMode: ResourceLoader.CacheMode.IgnoreDeep);
                        if (script != null)
                        {
                            GD.Print($"[Mod] script loaded OK");
                            var obj = new Node();
                            obj.Name = "Mod_" + mod.Id + "_" + file.Replace(".gd", "");
                            obj.SetScript(script);
                            gm.AddChild(obj);
                            var bridge = gm.GetNodeOrNull<ModBridge>("ModBridge");
                            var owner = ModVisualRegistry.Track(obj, mod.Folder);
                            try { if (obj.HasMethod("OnLoad")) ModVisualRegistry.Invoke(owner, new Callable(obj, "OnLoad"), gm, bridge); }
                            catch (Exception ex)
                            {
                                ModVisualRegistry.Withdraw(obj);
                                GD.PushWarning($"[Mod] {mod.Id} OnLoad failed: {ex.Message}");
                            }
                            ActiveScriptMods.Add(obj);
                            GD.Print($"[Mod] script mod active: {mod.Name}/{file}");
                        }
                        else
                        {
                            GD.PrintErr($"[Mod] GD.Load returned null for {path}");
                        }
                    }
                    catch (Exception ex)
                    {
                        ModStatus[mod.Id] = $"FAIL:{ex.Message}";
                        string msg = Loc.TrF("modui.load.script_error", mod.Name, file, ex.Message);
                        GD.PrintErr(msg);
                        DlcManager.Log("Mod", msg);
                    }
                }
            }
        }
        dir.ListDirEnd();
        GD.Print($"[Mod] 脚本 Mod 已加载: {mod.Name}");
    }

    // ── 持久化 ──

    private static void LoadEnabledConfig()
    {
        EnabledMods.Clear();
        if (!FileAccess.FileExists(ConfigPath)) return;
        using var f = FileAccess.Open(ConfigPath, FileAccess.ModeFlags.Read);
        if (f == null) return;
        try
        {
            var doc = JsonDocument.Parse(f.GetAsText());
            foreach (var item in doc.RootElement.EnumerateArray())
                EnabledMods.Add(item.GetString());
        }
        catch { }
    }

    private static void SaveEnabledConfig()
    {
        using var f = FileAccess.Open(ConfigPath, FileAccess.ModeFlags.Write);
        if (f == null) return;
        var list = EnabledMods.ToList();
        f.StoreString(JsonSerializer.Serialize(list));
    }

    // ── 加载顺序持久化 ──

    private static void LoadLoadOrderConfig()
    {
        LoadOrderConfig.Clear();
        UseCustomLoadOrder = false;
        if (!FileAccess.FileExists(LoadOrderPath)) return;
        using var f = FileAccess.Open(LoadOrderPath, FileAccess.ModeFlags.Read);
        if (f == null) return;
        try
        {
            var doc = JsonDocument.Parse(f.GetAsText());
            var root = doc.RootElement;
            if (root.TryGetProperty("enabled", out var enabled))
                UseCustomLoadOrder = enabled.GetBoolean();
            if (root.TryGetProperty("order", out var order))
            {
                foreach (var prop in order.EnumerateObject())
                    LoadOrderConfig[prop.Name] = prop.Value.GetInt32();
            }
        }
        catch { }
    }

    public static void SaveLoadOrderConfig()
    {
        using var f = FileAccess.Open(LoadOrderPath, FileAccess.ModeFlags.Write);
        if (f == null) return;
        var sb = new System.Text.StringBuilder();
        sb.Append("{\n");
        sb.Append($"  \"enabled\": {(UseCustomLoadOrder ? "true" : "false")},\n");
        sb.Append("  \"order\": {\n");
        bool first = true;
        foreach (var kv in LoadOrderConfig)
        {
            if (!first) sb.Append(",\n");
            first = false;
            sb.Append($"    \"{kv.Key}\": {kv.Value}");
        }
        sb.Append("\n  }\n}");
        f.StoreString(sb.ToString());
    }

    /// <summary>设置单个 Mod 的加载优先级</summary>
    public static void SetLoadOrder(string modId, int priority)
    {
        LoadOrderConfig[modId] = priority;
        SaveLoadOrderConfig();
    }

    /// <summary>获取 Mod 的加载优先级（未设置返回 int.MaxValue）</summary>
    public static int GetLoadOrder(string modId)
    {
        return LoadOrderConfig.TryGetValue(modId, out var p) ? p : int.MaxValue;
    }

    /// <summary>重置所有加载顺序为默认</summary>
    public static void ResetLoadOrder()
    {
        LoadOrderConfig.Clear();
        UseCustomLoadOrder = false;
        SaveLoadOrderConfig();
    }

    private static void ParseSimpleJson(Dictionary<string, string> entries, string raw)
    {
        try
        {
            using var document = JsonDocument.Parse(raw);
            foreach (var item in document.RootElement.EnumerateObject())
                entries[item.Name] = item.Value.ValueKind == JsonValueKind.String ? item.Value.GetString() : item.Value.GetRawText();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { GD.PushWarning($"[Mod] Invalid JSON dictionary: {e.Message}"); }
    }

    // ── Mod 设置系统（每个 Mod 可读取自己的 settings.json） ──

    private static Dictionary<string, Dictionary<string, string>> _modSettings = new();

    /// <summary>加载 Mod 设置（由 UI 调用）</summary>
    public static void LoadModSettings(ModManifest mod)
    {
        string path = mod.Folder + "/settings.json";
        if (!FileAccess.FileExists(path)) return;
        using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (f == null) return;
        var dict = new Dictionary<string, string>();
        ParseSimpleJson(dict, f.GetAsText());
        _modSettings[mod.Id] = dict;
    }

    /// <summary>获取 Mod 设置值（带自动加载）</summary>
    public static string GetModSetting(string modId, string key, string fallback = "")
    {
        if (!_modSettings.TryGetValue(modId, out var settings))
        {
            // 自动尝试加载文件（菜单时 ModManager.Init 不会调用各 Mod 的 LoadModSettings）
            string path = $"user://mods/{modId}/settings.json";
            if (FileAccess.FileExists(path))
            {
                using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
                if (f != null)
                {
                    var dict = new Dictionary<string, string>();
                    ParseSimpleJson(dict, f.GetAsText());
                    _modSettings[modId] = dict;
                    settings = dict;
                }
            }
        }
        return settings != null && settings.TryGetValue(key, out var val) ? val : fallback;
    }

    /// <summary>获取布尔型设置</summary>
    public static bool GetModSettingBool(string modId, string key, bool fallback = false)
    {
        var v = GetModSetting(modId, key, null);
        if (v == null) return fallback;
        return v == "true" || v == "1" || v == "yes";
    }

    /// <summary>保存 Mod 设置到 settings.json</summary>
    public static void SetModSetting(string modId, string key, string value)
    {
        if (!_modSettings.ContainsKey(modId))
            _modSettings[modId] = new Dictionary<string, string>();
        _modSettings[modId][key] = value;
        string dir = $"user://mods/{modId}";
        string path = $"{dir}/settings.json";
        if (!DirAccess.DirExistsAbsolute(ProjectSettings.GlobalizePath(dir)))
            DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(dir));
        using var f = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        if (f != null)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\n");
            bool first = true;
            foreach (var kv in _modSettings[modId])
            {
                if (!first) sb.Append(",\n");
                first = false;
                sb.Append($"  \"{kv.Key}\": \"{kv.Value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"");
            }
            sb.Append("\n}");
            f.StoreString(sb.ToString());
        }
    }
}
