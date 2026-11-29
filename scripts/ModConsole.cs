using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

/// <summary>
/// Mod 控制台 — 游戏内命令行终端。
/// 按 ~ 或 F12 打开，支持自动补全和 Mod 注册自定义命令。
/// </summary>
public partial class ModConsole : Control
{
    private static ModConsole _instance;
    private static GameManager _gm;
    private static bool _isOpen = false;

    // 控制台 UI 元素
    private Panel _bg;
    private RichTextLabel _output;
    private LineEdit _input;
    private VBoxContainer _historyBox;

    // 命令注册
    private static Dictionary<string, ConsoleCommand> _commands = new();
    private static List<string> _commandHistory = new();
    private static int _historyIndex = -1;

    public class ConsoleCommand
    {
        public string Name;
        public string Description;
        public string Usage;
        public Action<string[]> Handler;
        internal bool Builtin;
        internal string HelpDescription => Builtin ? Loc.Tr($"modui.command.{Name}") : Description;
        internal string HelpUsage => Builtin && Loc.HasKey($"modui.args.{Name}")
            ? Name + " " + Loc.Tr($"modui.args.{Name}") : Usage;
    }

    /// <summary>初始化控制台（由 GameManager 调用）</summary>
    public static void Init(GameManager gm)
    {
        _gm = gm;
        RegisterBuiltinCommands();
    }

    /// <summary>注册命令</summary>
    public static void RegisterCommand(string name, string desc, string usage, Action<string[]> handler)
    {
        _commands[name.ToLower()] = new ConsoleCommand
        {
            Name = name, Description = desc, Usage = usage, Handler = handler
        };
    }

    internal static void RegisterBuiltin(string name, Action<string[]> handler)
    {
        _commands[name] = new ConsoleCommand { Name = name, Usage = name, Handler = handler, Builtin = true };
    }

    /// <summary>预创建控制台节点（让 _Input 能接收事件）</summary>
    public static void CreateNow()
    {
        if (_instance == null)
        {
            CreateConsole();
            if (_instance != null) { _instance.Visible = false; _isOpen = false; }
        }
    }

    public static void Toggle()
    {
        if (_instance == null)
            CreateConsole();
        _isOpen = !_isOpen;
        _instance.Visible = _isOpen;
        if (_isOpen)
        {
            _instance._input.PlaceholderText = Loc.Tr("modui.console.prompt");
            _instance._input.GrabFocus();
            _instance._input.Text = "";
        }
    }

    public static bool IsOpen => _isOpen;

    /// <summary>输出文本到控制台</summary>
    public static void Print(string msg)
    {
        if (_instance != null && _isOpen)
            _instance._output.AppendText(msg + "\n");
    }

    /// <summary>清除控制台</summary>
    public static void Clear()
    {
        if (_instance != null)
            _instance._output.Clear();
    }

    // ── 内置命令 ──

    private static void RegisterBuiltinCommands()
    {
        RegisterBuiltin("help", (args) => {
            if (args.Length > 1 && _commands.TryGetValue(args[1].ToLower(), out var cmd))
                Print(Loc.TrF("modui.console.help", cmd.Name, cmd.HelpDescription, cmd.HelpUsage));
            else
                foreach (var kv in _commands.OrderBy(k => k.Key))
                    Print($"  {kv.Key,-20} {kv.Value.HelpDescription}");
        });

        RegisterBuiltin("modkit", args => {
            var bridge = _gm?.GetNodeOrNull<ModBridge>("ModBridge");
            if (bridge == null) return;
            if (args.Length == 2 && args[1] == "points") Print(string.Join("\n", bridge.gameplay_points()));
            else if (args.Length == 2 && args[1] == "tables") Print(Godot.Json.Stringify(bridge.reflect_tables(), "  "));
            else if (args.Length == 3 && args[1] == "schema") Print(Godot.Json.Stringify(bridge.reflect_schema(args[2]), "  "));
            else Print(Loc.Tr("modui.console.modkit") + "\n" + string.Join(", ", bridge.reflect_models()));
        });
        RegisterBuiltin("clear", (args) => Clear());
        RegisterBuiltin("cls", (args) => Clear());

        // ── 信息类 ──
        RegisterBuiltin("status", (args) => {
            Print(Loc.Tr("modui.console.status"));
            Print(Loc.TrF("modui.console.funds", ModAPI.GetMoney()));
            Print(Loc.TrF("modui.console.inspiration", ModAPI.GetInspiration(), ModAPI.GetMaxInspiration()));
            Print(Loc.TrF("modui.console.month", ModAPI.GetMonth(), ModAPI.GetYear()));
            Print(Loc.TrF("modui.console.staff", ModAPI.GetEmployeeCount()));
            Print(Loc.TrF("modui.console.trust", ModAPI.GetPlayerTrust()));
            Print(Loc.TrF("modui.console.fans", ModAPI.GetTotalFans(), ModAPI.GetDiehardFans()));
            Print(Loc.TrF("modui.console.office", ModAPI.GetOfficeTier()));
            Print(Loc.TrF("modui.console.paused", Loc.Tr(ModAPI.IsPaused() ? "modui.yes" : "modui.no")));
        });

        RegisterBuiltin("list_mods", (args) => {
            Print(Loc.TrF("modui.console.mods", ModManager.LoadedMods.Count));
            foreach (var m in ModManager.LoadedMods)
                Print($"    [{ModManager.DisplayStatus(m.Id)}] [{m.TypeLabel}] {m.Name} v{m.Version}");
            Print(Loc.TrF("modui.console.assemblies", ModAssemblyLoader.LoadedAssemblies.Count));
            foreach (var a in ModAssemblyLoader.LoadedAssemblies)
                Print($"    {a.Name} v{a.Version}");
        });

        RegisterBuiltin("projects", (args) => {
            var dev = _gm.GetNodeOrNull<GameDevManager>("GameDevManager");
            if (dev == null) { Print(Loc.Tr("modui.console.unavailable")); return; }
            int n = 0;
            foreach (var p in dev.Projects)
            {
                n++;
                Print(Loc.TrF("modui.console.project", n, p.Phase.Name(), p.Name, p.DevProgress * 100, p.BugCount, p.GameplayScore, p.GraphicsScore, p.AudioScore));
            }
            if (n == 0) Print(Loc.Tr("modui.console.empty_projects"));
        });

        // ── 作弊类 ──
        RegisterBuiltin("money", (args) => {
            if (args.Length > 1 && float.TryParse(args[1], out var v)) { ModAPI.SetMoney(v); Print(Loc.TrF("modui.console.money_set", v)); }
            else Print(Loc.TrF("modui.console.money_current", ModAPI.GetMoney()));
        });

        RegisterBuiltin("inspiration", (args) => {
            if (args.Length > 1 && float.TryParse(args[1], out var v)) { ModAPI.SetInspiration(v); Print(Loc.TrF("modui.console.inspiration_set", v)); }
            else Print(Loc.TrF("modui.console.inspiration", ModAPI.GetInspiration(), ModAPI.GetMaxInspiration()));
        });

        RegisterBuiltin("unlock_tech", (args) => {
            if (args.Length > 1 && args[1] == "all") {
                foreach (var tid in ModAPI.GetAllTechIds()) ModAPI.UnlockTech(tid);
                Print(Loc.Tr("modui.console.all_tech"));
            }
            else if (args.Length > 1) { ModAPI.UnlockTech(args[1]); Print(Loc.TrF("modui.console.tech", args[1])); }
            else Print(Loc.Tr("modui.console.tech_usage"));
        });

        RegisterBuiltin("add_fans", (args) => {
            if (args.Length > 1 && int.TryParse(args[1], out var v)) { ModAPI.AddCasualFans(v); Print(Loc.TrF("modui.console.fans_added", v)); }
        });

        RegisterBuiltin("god", (args) => {
            ModAPI.SetMoney(99999999);
            ModAPI.SetInspiration(999);
            ModAPI.SetPlayerTrust(100);
            foreach (var e in _gm.GetNodeOrNull<EmployeeManager>("EmployeeManager")?.Employees ?? new())
                e.Fatigue = 0;
            Print(Loc.Tr("modui.console.god"));
        });

        RegisterBuiltin("set_speed", (args) => {
            if (args.Length > 1 && int.TryParse(args[1], out var s)) { ModAPI.SetSpeed(Mathf.Clamp(s, 1, 8)); Print(Loc.TrF("modui.console.speed_set", _gm.GameSpeed)); }
            else Print(Loc.TrF("modui.console.speed", _gm.GameSpeed));
        });

        // ── 系统类 ──
        RegisterBuiltin("save", (args) => {
            int slot = args.Length > 1 && int.TryParse(args[1], out var sv) ? sv : GlobalSettings.SaveSlot;
            GlobalSettings.SaveSlot = Mathf.Clamp(slot, 1, 5);
            string path = GlobalSettings.GetSlotPath(GlobalSettings.SaveSlot);
            var gm = _gm;
            gm.CallDeferred("SaveGame", path);
            Print(Loc.TrF("modui.console.saving", GlobalSettings.SaveSlot));
        });

        RegisterBuiltin("load", (args) => {
            if (args.Length > 1 && int.TryParse(args[1], out var sv))
            {
                GlobalSettings.SaveSlot = Mathf.Clamp(sv, 1, 5);
                string path = GlobalSettings.GetSlotPath(GlobalSettings.SaveSlot);
                var gm = _gm;
                gm.CallDeferred("LoadGame", path);
                Print(Loc.TrF("modui.console.loading", GlobalSettings.SaveSlot));
            }
        });

        RegisterBuiltin("test", (args) => {
            Print(Loc.Tr("modui.console.test_start"));
            ModTestRunner.Run(_gm);
            Print(Loc.Tr("modui.console.test_done"));
        });

        RegisterBuiltin("reset_mods", (args) => {
            ModManager.ModStatus.Clear();
            ModManager.LoadErrors.Clear();
            DlcManager.ClearLog();
            Print(Loc.Tr("modui.console.reset"));
        });

        // ── 日志类 ──
        RegisterBuiltin("mod_log", (args) => {
            var log = DlcManager.ReadLog();
            if (log.Length > 3000) log = log[^3000..];
            Print(Loc.Tr("modui.console.log"));
            foreach (var line in log.Split('\n'))
                if (!string.IsNullOrEmpty(line))
                    Print($"  {line}");
        });
        RegisterBuiltin("save_log", (args) => {
            Print(Loc.Tr("modui.console.log_file"));
            Print(Loc.Tr("modui.console.log_share"));
        });
    }

    // ── 控制台 UI 构建 ──

    private static CanvasLayer _consoleLayer;
    private static void CreateConsole()
    {
        if (_gm?.UiLayer == null) return;

        _consoleLayer = new CanvasLayer { Layer = 128 };
        _gm.AddChild(_consoleLayer);

        _instance = new ModConsole();
        UiEscape.Bind(_instance, Toggle);
        _instance.Visible = false;
        _instance.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _consoleLayer.AddChild(_instance);
    }

    public override void _Ready()
    {
        Name = "ModConsole";
        MouseFilter = MouseFilterEnum.Ignore;

        _bg = new Panel();
        _bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var bgStyle = new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.85f) };
        _bg.AddThemeStyleboxOverride("panel", bgStyle);
        _bg.MouseFilter = MouseFilterEnum.Pass;
        AddChild(_bg);

        // 输出区域
        _output = new RichTextLayout();
        _output.Size = new Vector2(GetViewportRect().Size.X - 20, GetViewportRect().Size.Y - 80);
        _output.Position = new Vector2(10, 10);
        _output.ScrollActive = true;
        _output.BbcodeEnabled = true;
        _output.AddThemeColorOverride("default_color", new Color(0.2f, 0.9f, 0.2f));
        _output.AddThemeFontSizeOverride("font_size", 14);
        _output.MouseFilter = MouseFilterEnum.Stop;
        _bg.AddChild(_output);

        // 输入区域
        _input = new LineEdit();
        _input.Position = new Vector2(10, GetViewportRect().Size.Y - 60);
        _input.Size = new Vector2(GetViewportRect().Size.X - 20, 40);
        _input.PlaceholderText = Loc.Tr("modui.console.prompt");
        _input.AddThemeFontSizeOverride("font_size", 16);
        _input.AddThemeColorOverride("font_color", new Color(0.9f, 0.9f, 0.9f));
        _input.AddThemeColorOverride("placeholder_color", new Color(0.5f, 0.5f, 0.5f));
        _input.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color(0.1f, 0.1f, 0.1f, 0.8f) });
        _input.TextSubmitted += OnInput;
        _input.MouseFilter = MouseFilterEnum.Stop;
        _bg.AddChild(_input);
    }

    private void OnInput(string text)
    {
        if (string.IsNullOrEmpty(text)) return;

        _commandHistory.Add(text);
        _historyIndex = _commandHistory.Count;
        _input.Text = "";

        _output.AppendText($">>> {text}\n");
        ExecuteCommand(text);
    }

    private void ExecuteCommand(string text)
    {
        var parts = ParseCommand(text);
        if (parts.Count == 0) return;

        string cmdName = parts[0].ToLower();
        var args = parts.ToArray();

        if (_commands.TryGetValue(cmdName, out var cmd))
        {
            try { cmd.Handler(args); }
            catch (Exception e) { Print(Loc.TrF("modui.console.error", e.Message)); }
        }
        else
        {
            Print(Loc.TrF("modui.console.unknown", cmdName));
        }
    }

    private static List<string> ParseCommand(string text)
    {
        var parts = new List<string>();
        bool inQuote = false;
        string current = "";

        foreach (char c in text)
        {
            if (c == '"') { inQuote = !inQuote; continue; }
            if (c == ' ' && !inQuote)
            {
                if (!string.IsNullOrEmpty(current)) { parts.Add(current); current = ""; }
            }
            else current += c;
        }
        if (!string.IsNullOrEmpty(current)) parts.Add(current);
        return parts;
    }

    public override void _Input(InputEvent @event)
    {
        if (_gm?.OfficeBuilding == true) return;
        var viewport = GetViewport();
        if (@event is InputEventKey ke && UiKeyboard.IsTextInput(viewport.GuiGetFocusOwner()))
        {
            // Let the editor/IME own its keys, including punctuation used to open the console.
            if (!_isOpen || viewport.GuiGetFocusOwner() != _input || _input.HasImeText()) return;
            if (ke.Keycode is not (Key.F12 or Key.Tab or Key.Up or Key.Down)) return;
        }
        var args = ModMethodOverride.Args(("event", @event));
        ModMethodOverride.CallVoid("modconsole_input", args, () =>
        {
            if (@event.IsActionPressed("toggle_console") ||
                (@event is InputEventKey key && key.Keycode == Key.F12 && key.Pressed) ||
                (@event is InputEventKey key2 && key2.Keycode == Key.Quoteleft && key2.Pressed))
            {
                Toggle();
                AcceptEvent();
            }

            if (_isOpen && @event is InputEventKey ev && ev.Pressed && ev.Keycode == Key.Up)
            {
                if (_commandHistory.Count > 0)
                {
                    _historyIndex = Mathf.Max(0, _historyIndex - 1);
                    _input.Text = _commandHistory[_historyIndex];
                    _input.SetCaretColumn(_input.Text.Length);
                }
                AcceptEvent();
            }
            if (_isOpen && @event is InputEventKey ev2 && ev2.Pressed && ev2.Keycode == Key.Down)
            {
                if (_commandHistory.Count > 0)
                {
                    _historyIndex = Mathf.Min(_commandHistory.Count - 1, _historyIndex + 1);
                    _input.Text = _commandHistory[_historyIndex];
                    _input.SetCaretColumn(_input.Text.Length);
                }
                AcceptEvent();
            }
            // Tab 自动补全
            if (_isOpen && @event is InputEventKey tab && tab.Pressed && tab.Keycode == Key.Tab)
            {
                string partial = _input.Text.Trim().ToLower();
                var matches = _commands.Keys.Where(k => k.StartsWith(partial)).OrderBy(k => k).ToList();
                if (matches.Count == 1)
                    _input.Text = matches[0] + " ";
                else if (matches.Count > 1)
                    Print($"  {string.Join(" ", matches)}");
                _input.SetCaretColumn(_input.Text.Length);
                AcceptEvent();
            }
        });
    }
}

/// <summary>带滚动支持的 RichTextLabel</summary>
public partial class RichTextLayout : RichTextLabel
{
    public new bool ScrollActive { get; set; } = true;
    public override void _Process(double delta)
    {
        var args = ModMethodOverride.Args(("delta", delta));
        ModMethodOverride.CallVoid("richtextlayout_process", args, () =>
        {
            if (ScrollActive)
                ScrollToLine(GetLineCount() - 1);
        });
    }
}
