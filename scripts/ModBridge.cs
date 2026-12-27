using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Arr = Godot.Collections.Array;
using Map = Godot.Collections.Dictionary;

[GlobalClass]
public partial class ModBridge : Node
{
    private GameManager _gm;
    private ResourceManager _res;
    private GameDevManager _dev;
    private EmployeeManager _emp;
    private TechManager _tech;
    private FanManager _fan;
    private StoryEvents _storyEvt;
    private RoomManager _room;

    // 注册的自定义按键 → Callable 回调
    private Godot.Collections.Dictionary<Key, Callable> _registeredKeys = new();

    public void Init(GameManager gm)
    {
        if (DecisionReadOnly || gm?.ModDecisionReadOnly == true) return;
        _gm = gm;
        _gameplayHooks.Start();
        _res = gm.GetNodeOrNull<ResourceManager>("ResourceManager");
        _dev = gm.GetNodeOrNull<GameDevManager>("GameDevManager");
        _emp = gm.GetNodeOrNull<EmployeeManager>("EmployeeManager");
        _tech = gm.GetNodeOrNull<TechManager>("TechManager");
        _fan = gm.GetNodeOrNull<FanManager>("FanManager");
        _storyEvt = gm.GetNodeOrNull<StoryEvents>("StoryEvents");
        _room = gm.GetNodeOrNull<RoomManager>("RoomManager");
    }

    /// <summary>在 ProcessGameInput 之前检查注册的按键</summary>
    public bool HandleRegisteredKey(InputEventKey ek)
    {
        if (!ek.Pressed || ek.Echo) return false;
        if (_registeredKeys.TryGetValue(ek.Keycode, out var cb))
        {
            cb.Call();
            return true;
        }
        return false;
    }

    // Standard Mod bridge shares the same registry and capability signatures.
    private ModVisualRegistry.Owner VisualOwner => DecisionReadOnly ? null : ModVisualRegistry.CallingOwner;
    public Map dlc_entitlement_state(string sku) => DlcEntitlements.State(sku);
    public string visual_text(string key) => ModVisualRegistry.Text(VisualOwner, key);
    public bool visual_register_preference(string id, Map schema) => ModVisualRegistry.RegisterPreference(VisualOwner, id, schema);
    public Variant visual_preference(string id) => ModVisualRegistry.GetPreference(id);
    public bool visual_register_static(string id, Arr anchor_tags, Vector3 bounds, Variant factory) => !DecisionReadOnly && ModVisualRegistry.RegisterProp(ModVisualRegistry.OwnerFor(factory), id, anchor_tags, bounds, factory, default, false);
    public bool visual_register_actor(string id, Arr anchor_tags, Vector3 bounds, Variant factory, Variant tick) => !DecisionReadOnly && ModVisualRegistry.RegisterProp(ModVisualRegistry.OwnerFor(factory), id, anchor_tags, bounds, factory, tick, true);
    public Map visual_walk_region(string anchor_tag, float clearance) => CampusVisualHost.WalkRegion(anchor_tag, clearance);
    public bool visual_register_avatar_skin(string id, string target, string label_key, Map descriptor) => ModVisualRegistry.RegisterAvatar(VisualOwner, id, target, label_key, descriptor);
    public bool visual_register_presentation(string id, Arr surfaces, Map descriptor) => ModVisualRegistry.RegisterPresentation(VisualOwner, id, surfaces, descriptor);
    public void visual_refresh() => ModVisualBridge.RefreshOwned(VisualOwner);

    // ═══════════════ 语言 ═══════════════
    public string get_lang() => Loc.CurrentLangCode;
    public string mod_text(string key) => Loc.Tr(key);

    // ═══════════════ 资金 ═══════════════
    public float get_money() => _res?.Money ?? 0;
    public void set_money(float v) { if (!DeferDecisionWrite(Step6ModWriteKind.SetMoney, v)) _res?.SetCashDuringPlay(v); }
    public void add_money(float v) { if (!DeferDecisionWrite(Step6ModWriteKind.AddMoney, v) && _res != null) _res.AddCashDuringPlay(v); }
    public bool spend_money(float v, string cat = "") => !DecisionReadOnly && _res?.SpendMoney(v, cat) == true;

    // ═══════════════ 灵感 ═══════════════
    public float get_inspiration() => _res?.Inspiration ?? 0;
    public float get_max_inspiration() => _res?.MaxInspiration ?? 100;
    public void add_inspiration(float v) { if (!DeferDecisionWrite(Step6ModWriteKind.AddInspiration, v)) _res?.GainInspiration(v); }
    public bool spend_inspiration(float v) => !DecisionReadOnly && _res?.SpendInspiration(v) == true;

    // ═══════════════ 科技 ═══════════════
    public Godot.Collections.Array all_tech_ids()
    {
        var a = new Godot.Collections.Array();
        foreach (var k in TechTreeData.AllTech.Keys) a.Add(k);
        return a;
    }
    public bool is_tech_researched(string id) => _tech?.IsResearched(id) ?? false;
    public string[] world_tech_ids() => ModAPI.GetWorldTechIds();
    public string[] world_tech_prerequisites(string id) => ModAPI.GetWorldTechPrerequisites(id);
    public bool is_world_tech_available(string id) => ModAPI.IsWorldTechAvailable(id);
    public Godot.Collections.Dictionary world_tech_origin(string id)
    {
        if (ModAPI.GetWorldTechOrigin(id) is not { } evidence) return new();
        var origin = new Godot.Collections.Dictionary { ["kind"] = evidence.Kind.ToString(), ["source"] = evidence.Source };
        if (evidence.CompanyId is { } company) origin["company_id"] = company;
        if (evidence.Month is int month) origin["month"] = month;
        return origin;
    }
    public void unlock_tech(string id) => ModAPI.UnlockTech(id);

    // ═══════════════ 项目 ═══════════════
    public int project_count() => _dev?.Projects.Count ?? 0;
    public void clear_bugs() { if (!DecisionReadOnly && _dev != null) foreach (var p in _dev.Projects) p.BugCount = 0; }
    public void max_scores()
    {
        if (DecisionReadOnly || _dev == null) return;
        foreach (var p in _dev.Projects)
        {
            p.GameplayScore = 100; p.GraphicsScore = 100; p.AudioScore = 100;
            p.StoryScore = 100; p.NetworkScore = 100; p.StabilityScore = 100;
            p.BugCount = 0;
        }
    }

    // ═══════════════ 员工 ═══════════════
    public int employee_count() => _emp?.Employees.Count ?? 0;
    public void zero_fatigue() { if (!DecisionReadOnly && _emp != null) foreach (var e in _emp.Employees) e.Fatigue = 0; }
    public void max_skills()
    {
        if (DecisionReadOnly || _emp == null) return;
        foreach (var e in _emp.Employees)
            foreach (var key in Employee.CareerSkills) e.SetSkill(key, 10);
    }

    // ═══════════════ 粉丝 ═══════════════
    public void add_fans(int v) { if (!DeferDecisionWrite(Step6ModWriteKind.AddCasualFans, v)) _fan?.ChangeFans(casual: v); }
    public void add_diehard_fans(int v) { if (!DeferDecisionWrite(Step6ModWriteKind.AddDiehardFans, v)) _fan?.ChangeFans(diehard: v); }

    // ═══════════════ 信任/声誉 ═══════════════
    public float get_trust() => _dev?.PlayerTrust ?? 0;
    public void set_trust(float v) { if (!DeferDecisionWrite(Step6ModWriteKind.SetTrust, v) && _dev != null) _dev.PlayerTrust = Mathf.Clamp(v, 0, 100); }

    // ═══════════════ 时间 ═══════════════
    public int get_month() => _gm?.GameMonth ?? 0;
    public int calendar_year_at(int month) => _gm?.CalendarYearAt(month) ?? 0;
    public int get_year() => _gm?.GameYear ?? 0;
    public void set_speed(float multiplier) { if (!DecisionReadOnly) _gm?.SetStudioMultiplier(multiplier); }
    public void set_speed(int s) { if (!DecisionReadOnly && _gm != null) _gm.SetGameSpeed(Mathf.Clamp(s, 1, 8)); }
    public bool is_paused() => _gm?.Paused ?? false;
    public void set_paused(bool v) { if (!DecisionReadOnly && _gm != null) _gm.Paused = v; }

    // ═══════════════ 弹窗 ═══════════════
    public void toast(string title, string msg, Color? c = null)
    {
        if (_gm != null) _gm.ShowToast(title ?? "", msg, c ?? new Color(0.3f, 0.8f, 1f));
    }
    public void popup(string title, string msg, Color? c = null)
    {
        if (!DecisionReadOnly && _gm != null) _gm.ShowPopup(title ?? "", msg, c ?? new Color(0.3f, 0.8f, 1f));
    }

    // ═══════════════ 游戏对象访问 ═══════════════
    public GameManager get_game_manager() => DecisionReadOnly ? null : _gm;
    public ResourceManager get_resource_manager() => DecisionReadOnly ? null : _res;
    public GameDevManager get_dev_manager() => DecisionReadOnly ? null : _dev;
    public EmployeeManager get_employee_manager() => DecisionReadOnly ? null : _emp;
    public TechManager get_tech_manager() => DecisionReadOnly ? null : _tech;

    // ═══════════════ Mod 设置 ═══════════════
    public string get_setting(string mod_id, string key, string fallback = "")
        => ModManager.GetModSetting(mod_id, key, fallback);
    public void set_setting(string mod_id, string key, string value)
        => ModManager.SetModSetting(mod_id, key, value);

    // ═══════════════ Mod 通信 API ═══════════════
    /// <summary>注册通信端点 (GDScript)</summary>
    public void register_endpoint(string mod_id, string endpoint, Callable handler)
        => ModCommAPI.RegisterGDEndpoint(mod_id, endpoint, handler);

    /// <summary>向指定 Mod 发送消息</summary>
    public Variant send_message(string target_mod_id, string endpoint, Godot.Collections.Array args)
    {
        var result = ModCommAPI.SendMessage(target_mod_id, endpoint, args);
        if (result == null) return new Variant();
        if (result is Variant v) return v;
        return Variant.From(result.ToString());
    }

    /// <summary>向所有 Mod 广播消息</summary>
    public Godot.Collections.Dictionary broadcast_message(string endpoint, Godot.Collections.Array args)
    {
        var results = ModCommAPI.BroadcastMessage(endpoint, args);
        var dict = new Godot.Collections.Dictionary();
        foreach (var kv in results)
            dict[kv.Key] = kv.Value is Variant v ? v : Variant.From(kv.Value.ToString());
        return dict;
    }

    /// <summary>查询端点是否存在</summary>
    public bool has_endpoint(string mod_id, string endpoint)
        => ModCommAPI.HasEndpoint(mod_id, endpoint);

    /// <summary>列出注册了端点的 Mod</summary>
    public Godot.Collections.Array get_mods_with_endpoint(string endpoint)
    {
        var list = ModCommAPI.GetModsWithEndpoint(endpoint);
        var arr = new Godot.Collections.Array();
        foreach (var s in list) arr.Add(s);
        return arr;
    }

    /// <summary>清除 Mod 注册</summary>
    public void unregister_mod(string mod_id)
        => ModCommAPI.UnregisterMod(mod_id);

    // ═══════════════ 自定义设置 ═══════════════
    private readonly List<(string id, string label, Callable render)> _customSettings = new();
    private static ModBridge CurrentSettingsHost => Engine.HasSingleton("ModBridge") ? Engine.GetSingleton("ModBridge") as ModBridge : null;
    /// <summary>静态注册（GDScript 可直接调用，无需实例）</summary>
    public static void StaticRegisterSetting(string id, string label, Callable render_fn) =>
        CurrentSettingsHost?.register_setting(id, label, render_fn);
    /// <summary>注册自定义设置项（显示在音乐设置下方）</summary>
    public void register_setting(string id, string label, Callable render_fn)
    {
        _customSettings.RemoveAll(s => s.id == id);
        _customSettings.Add((id, label, render_fn));
    }
    public void unregister_setting(string id) => _customSettings.RemoveAll(s => s.id == id);
    /// <summary>供设置面板读取</summary>
    public static IReadOnlyList<(string id, string label, Callable render)> GetCustomSettings()
    {
        var host = CurrentSettingsHost;
        if (host == null) return Array.Empty<(string, string, Callable)>();
        host._customSettings.RemoveAll(s => !SettingRendererAlive(s.render));
        return host._customSettings.ToArray();
    }

    internal static bool SettingRendererAlive(Callable render) => render.Target is { } target
        ? IsInstanceValid(target) && !target.IsQueuedForDeletion()
        : render.Delegate != null;

    // ═══════════════ 音源加载 ═══════════════
    /// <summary>从文件加载 MP3 流（绕过 Godot 导入系统）</summary>
    public AudioStreamMP3 load_mp3(string path)
    {
        if (!FileAccess.FileExists(path)) { GD.PrintErr($"[ModBridge] file not found: {path}"); return null; }
        using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (f == null) return null;
        var s = new AudioStreamMP3();
        s.Data = f.GetBuffer((long)f.GetLength());
        return s;
    }

    // ═══════════════ 节点命名空间 ═══════════════
    /// <summary>生成带 Mod 前缀的唯一节点名，避免命名冲突</summary>
    public string node_name(string mod_id, string suffix = "")
    {
        string name = "Mod_" + mod_id;
        if (!string.IsNullOrEmpty(suffix)) name += "_" + suffix;
        return name;
    }

    // ═══════════════ 成就 ═══════════════
    /// <summary>解锁成就（需先在 AchievementManager 注册 ID）</summary>
    public void unlock_achievement(string id) { if (!DecisionReadOnly) ModAPI.UnlockAchievement(id); }

    // ═══════════════ 日志 ═══════════════
    public void log(string msg) => DlcManager.Log("Mod", msg);
    public void log_err(string msg) => DlcManager.LogModError(msg);

    // ═══════════════ 小游戏 ═══════════════
    /// <summary>注册自定义小游戏（出现在小游戏菜单中）</summary>
    public void register_minigame(string name, Callable launch_func)
        => DlcManager.RegisterModMinigame(name, launch_func);
    public void unregister_minigame(string name)
        => DlcManager.UnregisterModMinigame(name);

    // ═══════════════ 按键注册 ═══════════════
    /// <summary>注册自定义按键回调（按键名参考 Godot Key enum，如 KEY_F1）</summary>
    public void register_key(int key, Callable handler)
    {
        _registeredKeys[(Key)key] = handler;
    }
    public void unregister_key(int key)
    {
        _registeredKeys.Remove((Key)key);
    }

    // ═══════════════ 沙箱安全 API ═══════════════
    /// <summary>通过沙箱安全读取文件</summary>
    public string sandbox_read(string mod_id, string path)
    {
        string redirect = ModSandbox.RedirectPath(mod_id, path);
        if (redirect == null) return "";
        if (!FileAccess.FileExists(redirect)) return "";
        using var f = FileAccess.Open(redirect, FileAccess.ModeFlags.Read);
        return f?.GetAsText() ?? "";
    }

    /// <summary>通过沙箱安全写入文件</summary>
    public bool sandbox_write(string mod_id, string path, string data)
    {
        string redirect = ModSandbox.RedirectPath(mod_id, path);
        if (redirect == null) return false;
        string dir = System.IO.Path.GetDirectoryName(redirect);
        if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
            System.IO.Directory.CreateDirectory(dir);
        using var f = FileAccess.Open(redirect, FileAccess.ModeFlags.Write);
        if (f == null) return false;
        f.StoreString(data);
        return true;
    }

    /// <summary>通过沙箱检查文件是否存在</summary>
    public bool sandbox_file_exists(string mod_id, string path)
    {
        string redirect = ModSandbox.RedirectPath(mod_id, path);
        return redirect != null && FileAccess.FileExists(redirect);
    }

    /// <summary>通过沙箱删除文件</summary>
    public bool sandbox_delete(string mod_id, string path)
    {
        string redirect = ModSandbox.RedirectPath(mod_id, path);
        if (redirect == null || !FileAccess.FileExists(redirect)) return false;
        DirAccess.RemoveAbsolute(redirect);
        return true;
    }

    /// <summary>列出沙箱目录内容</summary>
    public Godot.Collections.Array sandbox_list_dir(string mod_id, string path)
    {
        var result = new Godot.Collections.Array();
        string redirect = ModSandbox.RedirectPath(mod_id, path);
        if (redirect == null) return result;
        var dir = DirAccess.Open(redirect);
        if (dir == null) return result;
        dir.ListDirBegin();
        while (true)
        {
            string f = dir.GetNext();
            if (string.IsNullOrEmpty(f)) break;
            result.Add(f);
        }
        dir.ListDirEnd();
        return result;
    }

    /// <summary>获取 Mod 的专属沙箱目录</summary>
    public string sandbox_get_dir(string mod_id) => ModSandbox.GetModSandboxDir(mod_id) ?? "";

    /// <summary>请求文件系统权限</summary>
    public bool request_permission(string mod_id, string path, int permission_type)
    {
        return ModSandbox.RequestFilePermission(mod_id, path, (ModSandbox.PermissionType)permission_type);
    }

    /// <summary>检查路径是否已授权</summary>
    public bool is_path_allowed(string mod_id, string path) => ModSandbox.IsPathWhitelisted(mod_id, path);
}
