using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Mod 控制台 — 游戏内命令行终端。
/// F10 全局切换，支持命令检索、历史记录和 Mod 自定义命令。
/// </summary>
public partial class ModConsole : Control
{
    private static ModConsole _instance;
    private static GameManager _gm => IsInstanceValid(_instance) ? _instance.GetTree().CurrentScene as GameManager : null;
    private Window _terminal;
    private RichTextLabel _output;
    private LineEdit _input;
    private Label _shortcuts;
    private Control _previousFocus;
    private string[] _completionMatches = Array.Empty<string>();
    private string _completionInput, _completionStart, _completionTail;
    private int _completionIndex;
    private int _completionCaret;
    private readonly Dictionary<Window, Window.WindowInputEventHandler> _subwindows = new();

    // 命令注册
    private static readonly Dictionary<string, ConsoleCommand> _commands = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, ConsoleCommand> _builtins = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<string> _commandHistory = new();
    private static int _historyIndex = -1;

    public class ConsoleCommand
    {
        public string Name;
        public string Description;
        public string Usage;
        public Action<string[]> Handler;
        internal bool Builtin;
        internal bool RequiresStudio;
        internal bool ShowInHelp => !Builtin || Name != "test" || ShowDevelopmentWrites;
        private bool ModKitReadOnly => Builtin && Name == "modkit" && !ShowDevelopmentWrites;
        internal string HelpDescription => ModKitReadOnly
            ? (Loc.HasKey("modui.command.modkit_read_only") ? Loc.Tr("modui.command.modkit_read_only") : "Inspect Mod SDK models and tables.")
            : Builtin ? Loc.Tr($"modui.command.{Name}") : Description;
        internal string HelpUsage => ModKitReadOnly
            ? Name + " " + (Loc.HasKey("modui.args.modkit_read_only") ? Loc.Tr("modui.args.modkit_read_only") :
                "[points | tables | schema/count <model> | get <model> <row> <member> | cell <table> <row> <column>]")
            : Builtin && Loc.HasKey($"modui.args.{Name}") ? Name + " " + Loc.Tr($"modui.args.{Name}") : Usage;
    }

    /// <summary>注册命令</summary>
    public static void RegisterCommand(string name, string desc, string usage, Action<string[]> handler)
    {
        _commands[name] = new ConsoleCommand
        {
            Name = name, Description = desc, Usage = usage, Handler = handler, RequiresStudio = true
        };
    }

    internal static void RegisterBuiltin(string name, Action<string[]> handler, bool requiresStudio = false)
    {
        _builtins[name] = _commands[name] = new ConsoleCommand { Name = name, Usage = name, Handler = handler, Builtin = true, RequiresStudio = requiresStudio };
    }

    public static bool IsOpen => IsInstanceValid(_instance) && _instance._terminal is { Visible: true };

    public static void Toggle()
    {
        if (!IsInstanceValid(_instance)) return;
        if (IsOpen) _instance.CloseTerminal();
        else _instance.OpenTerminal();
    }

    public static void Print(string msg)
    {
        _capture?.Add(msg ?? "");
        if (IsOpen) _instance._output.AppendText(msg + "\n");
    }

    internal static string DiagnosticLog()
    {
        var entries = _instance?._diagnostics?.Recent("all", 100);
        return entries is { Length: > 0 }
            ? string.Join("\n", entries.Select(e => $"[{e.utc.ToLocalTime():HH:mm:ss}] [{e.level}] {e.message}"))
            : Loc.Tr("menu.mod_log_empty");
    }

    public static void Clear() => _instance?._output?.Clear();

    // Legacy entry points used by compiled mods. The autoload owns construction and scene lifetime.
    public static void Init(GameManager gm) => RegisterBuiltinCommands();
    public static void CreateNow() { if (IsInstanceValid(_instance) && _instance._terminal == null) _instance.BuildTerminal(); }

    // ── 内置命令 ──

    private static void RegisterBuiltinCommands()
    {
        RegisterTools();
        RegisterBuiltin("rival_teardown", RunRivalTeardown, requiresStudio: true);
        RegisterBuiltin("help", (args) => {
            if (args.Length > 1 && _commands.TryGetValue(args[1], out var cmd))
            {
                if (!cmd.ShowInHelp) throw new CommandFailure("unknown_command", Loc.TrF("modui.console.unknown", args[1]));
                Print(Loc.TrF("modui.console.help", cmd.Name, cmd.HelpDescription, cmd.HelpUsage));
            }
            else
                foreach (var kv in _commands.Where(k => k.Value.ShowInHelp).OrderBy(k => k.Key))
                    Print($"  {kv.Key,-20} {kv.Value.HelpDescription}");
        });

        RegisterBuiltin("modkit", RunModKit, requiresStudio: true);
        RegisterBuiltin("version", _ => { SetData(ModManager.GameVersion); Print("v" + ModManager.GameVersion); });
        RegisterBuiltin("where", _ => Print(_instance.GetTree().CurrentScene?.SceneFilePath ?? "—"));
        RegisterBuiltin("find", args => {
            if (args.Length < 2) { Print(Loc.Tr("modui.args.find")); return; }
            string query = string.Join(" ", args.Skip(1));
            var matches = _commands.Values.Where(c => c.ShowInHelp && (c.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                c.HelpDescription?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)).OrderBy(c => c.Name).ToArray();
            if (matches.Length == 0) Print(Loc.Tr("modui.console.no_matches"));
            foreach (var command in matches) Print($"{command.Name}  {command.HelpDescription}");
        });
        RegisterBuiltin("clear", (args) => Clear());
        RegisterBuiltin("cls", (args) => Clear());

        // ── 信息类 ──
        RegisterBuiltin("status", (args) => {
            SetData(new { money = ModAPI.GetMoney(), inspiration = ModAPI.GetInspiration(), maxInspiration = ModAPI.GetMaxInspiration(), month = ModAPI.GetMonth(), year = ModAPI.GetYear(), staff = ModAPI.GetEmployeeCount(), trust = ModAPI.GetPlayerTrust(), fans = ModAPI.GetTotalFans(), office = ModAPI.GetOfficeTier(), paused = ModAPI.IsPaused(), speed = _gm.StudioTimeRate });
            Print(Loc.Tr("modui.console.status"));
            Print(Loc.TrF("modui.console.funds", ModAPI.GetMoney()));
            Print(Loc.TrF("modui.console.inspiration", ModAPI.GetInspiration(), ModAPI.GetMaxInspiration()));
            Print(Loc.TrF("modui.console.month", ModAPI.GetMonth(), ModAPI.GetYear()));
            Print(Loc.TrF("modui.console.staff", ModAPI.GetEmployeeCount()));
            Print(Loc.TrF("modui.console.trust", ModAPI.GetPlayerTrust()));
            Print(Loc.TrF("modui.console.fans", ModAPI.GetTotalFans(), ModAPI.GetDiehardFans()));
            Print(Loc.TrF("modui.console.office", ModAPI.GetOfficeTier()));
            Print(Loc.TrF("modui.console.paused", Loc.Tr(ModAPI.IsPaused() ? "modui.yes" : "modui.no")));
        }, requiresStudio: true);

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
            var active = dev.Projects.Where(p => !p.IsReleased).ToArray();
            SetData(active.Select(p => new { name = p.Name, phase = p.Phase.ToString(), progress = p.DevProgress, bugs = p.BugCount }).ToArray());
            int n = 0;
            foreach (var p in active)
            {
                n++;
                Print(Loc.TrF("modui.console.project", n, p.Phase.Name(), p.Name, p.DevProgress * 100, p.BugCount, p.GameplayScore, p.GraphicsScore, p.AudioScore));
            }
            if (n == 0) Print(Loc.Tr("modui.console.empty_projects"));
        }, requiresStudio: true);

        // ── 作弊类 ──
        RegisterBuiltin("money", (args) => {
            AchievementV231Progress.MarkDebugConsoleUsed();
            if (args.Length > 1 && ReadNumber(args[1], out var v) && float.IsFinite(v)) { ModAPI.SetMoney(v); Print(Loc.TrF("modui.console.money_set", v)); }
            else Print(Loc.TrF("modui.console.money_current", ModAPI.GetMoney()));
        }, requiresStudio: true);

        RegisterBuiltin("inspiration", (args) => {
            AchievementV231Progress.MarkDebugConsoleUsed();
            if (args.Length > 1 && ReadNumber(args[1], out var v) && float.IsFinite(v)) { ModAPI.SetInspiration(v); Print(Loc.TrF("modui.console.inspiration_set", v)); }
            else Print(Loc.TrF("modui.console.inspiration", ModAPI.GetInspiration(), ModAPI.GetMaxInspiration()));
        }, requiresStudio: true);

        RegisterBuiltin("unlock_tech", (args) => {
            AchievementV231Progress.MarkDebugConsoleUsed();
            if (args.Length > 1 && args[1] == "all") {
                var remaining = TechTreeData.AllTech.Keys.ToList();
                while (remaining.RemoveAll(id => ModAPI.IsTechResearched(id) || ModAPI.TryUnlockTech(id)) > 0) { }
                Print(remaining.Count == 0 ? Loc.Tr("modui.console.all_tech") : Loc.Tr("modui.console.tech_usage"));
            }
            else if (args.Length > 1 && (ModAPI.IsTechResearched(args[1]) || ModAPI.TryUnlockTech(args[1])))
                Print(Loc.TrF("modui.console.tech", args[1]));
            else Print(Loc.Tr("modui.console.tech_usage"));
        }, requiresStudio: true);

        RegisterBuiltin("add_fans", (args) => {
            AchievementV231Progress.MarkDebugConsoleUsed();
            if (args.Length > 1 && int.TryParse(args[1], out var v)) { ModAPI.AddCasualFans(v); Print(Loc.TrF("modui.console.fans_added", v)); }
        }, requiresStudio: true);

        RegisterBuiltin("god", (args) => {
            AchievementV231Progress.MarkDebugConsoleUsed();
            ModAPI.SetMoney(99999999);
            ModAPI.SetInspiration(999);
            ModAPI.SetPlayerTrust(100);
            foreach (var e in _gm.GetNodeOrNull<EmployeeManager>("EmployeeManager")?.Employees ?? new())
                e.Fatigue = 0;
            Print(Loc.Tr("modui.console.god"));
        }, requiresStudio: true);

        RegisterBuiltin("set_speed", (args) => {
            AchievementV231Progress.MarkDebugConsoleUsed();
            if (args.Length > 1 && ReadNumber(args[1], out var s)) { ModAPI.SetSpeed(s); Print(Loc.TrF("modui.console.speed_set", _gm.StudioTimeRate)); }
            else Print(Loc.TrF("modui.console.speed", _gm.StudioTimeRate));
        }, requiresStudio: true);

        // ── 系统类 ──
        RegisterBuiltin("save", args => UseSlot(args, true), requiresStudio: true);
        RegisterBuiltin("load", args => UseSlot(args, false), requiresStudio: true);

        RegisterBuiltin("test", (args) => {
            Print(Loc.Tr("modui.console.test_start"));
            try { ModTestRunner.Run(_gm); }
            catch (Exception ex) { Print(ex.Message); throw; }
            finally
            {
                string path = _gm.SaveStudioTestReport(string.Join("\n", _capture));
                if (path != null) Print(Loc.TrF("modui.console.test_done", path));
            }
        }, requiresStudio: true);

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

    // The autoload owns the terminal. Each command resolves the current scene at execution time.
    public override void _Ready()
    {
        _instance = this;
        MouseFilter = MouseFilterEnum.Ignore;
        ProcessMode = ProcessModeEnum.Always;
        RegisterBuiltinCommands();
        _diagnostics = new ConsoleDiagnostics();
        OS.AddLogger(_diagnostics);
        SetProcess(false);
        if (OS.GetCmdlineUserArgs().Contains("--game-console"))
        {
            try { EnablePipe(); }
            catch (Exception ex) { GD.PushError($"[Console] {ex.Message}"); }
        }
        GetTree().SceneChanged += SceneChanged;
        GetTree().NodeAdded += WatchWindow;
        GetTree().NodeRemoved += UnwatchWindow;
    }

    // Embedded dialogs have their own viewport and receive keys before the root viewport.
    private void WatchWindow(Node node)
    {
        if (node is not Window window || window == _terminal || _subwindows.ContainsKey(window)) return;
        void OnInput(InputEvent input)
        {
            if (!IsOpen && window.Visible && input is InputEventKey { Pressed: true, Echo: false } key && ToggleKey(key))
            {
                window.SetInputAsHandled();
                OpenTerminal(window);
            }
        }
        Window.WindowInputEventHandler handler = OnInput;
        _subwindows.Add(window, handler);
        window.WindowInput += handler;
    }

    private void UnwatchWindow(Node node)
    {
        if (node is Window window && _subwindows.Remove(window, out var handler)) window.WindowInput -= handler;
    }

    private void SceneChanged()
    {
        if (IsOpen) CloseTerminal(restoreFocus: false);
        _previousFocus = null;
        // Godot delivers _Input in reverse tree order, including in the arcade and tutorial.
        GetParent().MoveChild(this, -1);
        if (GetTree().CurrentScene is { } scene)
            scene.TreeExiting += ClearSceneCommands;
    }

    private static void ClearSceneCommands()
    {
        foreach (var key in _commands.Where(pair => !pair.Value.Builtin).Select(pair => pair.Key).ToArray())
        {
            if (_builtins.TryGetValue(key, out var original)) _commands[key] = original;
            else _commands.Remove(key);
        }
    }

    public override void _ExitTree()
    {
        DisablePipe();
        OS.RemoveLogger(_diagnostics);
        _diagnostics.Dispose();
        GetTree().SceneChanged -= SceneChanged;
        GetTree().NodeAdded -= WatchWindow;
        GetTree().NodeRemoved -= UnwatchWindow;
        foreach (var window in _subwindows.Keys.ToArray()) UnwatchWindow(window);
        if (_instance == this) _instance = null;
    }

    private void OpenTerminal(Window source = null, bool slash = false)
    {
        if (_terminal == null) BuildTerminal();
        _previousFocus = (source ?? GetWindow()).GuiGetFocusOwner();
        _terminal.Title = Loc.Tr("modui.console.menu");
        _input.PlaceholderText = Loc.Tr("modui.console.prompt");
        _shortcuts.Text = Loc.Tr("modui.console.keys");
        _input.Clear();
        _historyIndex = _commandHistory.Count;
        PrepareCommands(slash);
        _terminal.PopupCenteredClamped(new Vector2I(860, 490), .90f);
        _input.GrabFocus();
    }

    private void CloseTerminal(bool restoreFocus = true)
    {
        CancelPending();
        ResetCompletion();
        _input.ReleaseFocus();
        _terminal.Hide();
        if (restoreFocus && IsInstanceValid(_previousFocus) && _previousFocus.IsVisibleInTree()) _previousFocus.GrabFocus();
        _previousFocus = null;
    }

    private void BuildTerminal()
    {
        _terminal = new Window { Name = "Terminal", Visible = false, Transient = true, TransientToFocused = true, Exclusive = true,
            MinSize = new(280, 160), ProcessMode = ProcessModeEnum.Always, WrapControls = false };
        AddChild(_terminal);
        _terminal.CloseRequested += () => CloseTerminal();
        var background = new PanelContainer();
        background.AddThemeStyleboxOverride("panel", global::Theme.Panel(new Color("172e38"), new Color("507769"), 6, 1, 12));
        _terminal.AddChild(background);
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 8);
        background.AddChild(rows);
        _shortcuts = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _shortcuts.AddThemeColorOverride("font_color", Colors.White);
        rows.AddChild(_shortcuts);
        var selection = new Color("296b94");
        _output = new RichTextLabel { Name = "Output", BbcodeEnabled = false, ScrollFollowing = true,
            SelectionEnabled = true, SizeFlagsVertical = SizeFlags.ExpandFill };
        _output.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        _output.AddThemeColorOverride("default_color", Colors.White);
        _output.AddThemeColorOverride("font_selected_color", Colors.White);
        _output.AddThemeColorOverride("selection_color", selection);
        rows.AddChild(_output);
        _input = new TerminalLineEdit { Name = "Command", MaxLength = 2048 };
        var inputFill = new Color("102530");
        _input.AddThemeStyleboxOverride("normal", global::Theme.Panel(inputFill, new Color("507769"), 4, 1, 6));
        _input.AddThemeStyleboxOverride("focus", global::Theme.Panel(inputFill, new Color("acd7c7"), 4, 1, 6));
        _input.AddThemeColorOverride("font_color", Colors.White);
        _input.AddThemeColorOverride("font_placeholder_color", Colors.White);
        _input.AddThemeColorOverride("font_selected_color", Colors.White);
        _input.AddThemeColorOverride("selection_color", selection);
        _input.AddThemeColorOverride("caret_color", Colors.White);
        BuildCommandRows(rows);
        _input.TextSubmitted += OnInput;
        _input.TextChanged += _ => ResetCompletion();
    }

    private partial class TerminalLineEdit : LineEdit
    {
        // Handle shortcuts inside the window's input phase, before GUI focus navigation.
        public override void _Input(InputEvent input) => _instance.RouteTerminalInput(input, GetViewport());
        public override void _Process(double delta)
        {
            if (IsOpen) _instance.RefreshHints();
        }
    }

    private void OnInput(string text)
    {
        if (_pendingToken != null || _input.HasImeText()) return;
        _draft = "";
        ResetCompletion();
        if (string.IsNullOrWhiteSpace(text)) return;

        if (_commandHistory.Count == 100) _commandHistory.RemoveAt(0);
        _commandHistory.Add(text);
        _historyIndex = _commandHistory.Count;
        _input.Text = "";

        _output.AppendText($">>> {text}\n");
        ExecuteCommand(text);
    }

    private void ExecuteCommand(string text)
    {
        if (IsSlash(text))
        {
            if (_gm is { CommandDeskAvailable: true } game)
                ShowResult(game, text, StudioCommands.Execute(game, text));
            else Print(Loc.Tr("modui.console.unavailable"));
            return;
        }
        if (!ConsoleCommandLine.TryParse(text, out string[] args))
        {
            Print(Loc.Tr("modui.console.quote"));
            return;
        }
        if (args.Length == 0) return;
        if (_commands.TryGetValue(args[0], out var builtin) && builtin.Builtin &&
            builtin.Name is "money" or "inspiration" or "set_speed" or "unlock_tech" or "god" or "add_fans" &&
            _gm is { CommandControlledCompanyId: null })
        {
            string route = "/legacy " + builtin.Name;
            if (builtin.Name is "money" or "inspiration" or "set_speed")
                route += args.Length > 1 ? " set" : " get";
            const string quote = "\"";
            foreach (string arg in args.Skip(1))
                route += " " + quote + arg.Replace(quote, quote + quote) + quote;
            if (_gm is { HasStudioClock: true } studio)
                ShowResult(studio, text, StudioCommands.Execute(studio, route));
            else Print(Loc.Tr("modui.console.unavailable"));
            return;
        }
        Dispatch(args, external: false);
    }

    private static bool ToggleKey(InputEventKey key) => key.Keycode is Key.F10 or Key.F12;

    public override void _Input(InputEvent input)
    {
        if (IsOpen) { RouteTerminalInput(input, GetViewport()); return; }
        if (input is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (TryOpenCommands(key)) return;
        if (!ToggleKey(key) && !(key.Keycode == Key.Quoteleft && !UiKeyboard.IsTextInput(GetViewport().GuiGetFocusOwner()))) return;
        OpenTerminal();
        GetViewport().SetInputAsHandled();
    }

    private void RouteTerminalInput(InputEvent input, Viewport source)
    {
        if (!IsOpen || input is not InputEventKey key) return;
        if (_pendingToken != null && !ToggleKey(key) && key.Keycode != Key.Escape) return;
        if (key.Keycode == Key.Tab)
        {
            if (key.AltPressed || key.CtrlPressed || key.MetaPressed || key.ShiftPressed) return;
            source.SetInputAsHandled();
            if (!key.Pressed || key.Echo || _input.HasImeText()) return;
            _input.GrabFocus();
        }
        else
        {
            if (!key.Pressed || key.Echo) return;
            if (ToggleKey(key) || (key.Keycode == Key.Escape && !_input.HasImeText()))
            {
                source.SetInputAsHandled();
                CloseTerminal();
                return;
            }
            if (key.Keycode is not (Key.Up or Key.Down) || _input.HasImeText()) return;
            source.SetInputAsHandled();
        }
        ModMethodOverride.CallVoid("modconsole_input", ModMethodOverride.Args(("event", input)), () => {
            if (key.Keycode == Key.Tab)
            {
                CompleteCommand();
                return;
            }
            ResetCompletion();
            if (_historyIndex == _commandHistory.Count) _draft = _input.Text;
            _historyIndex = Math.Clamp(_historyIndex + (key.Keycode == Key.Up ? -1 : 1), 0, _commandHistory.Count);
            SetCommandText(_historyIndex == _commandHistory.Count ? _draft : _commandHistory[_historyIndex]);
        });
    }

    private void ResetCompletion() => _completionInput = null;

    private void CompleteCommand()
    {
        string text = _input.Text;
        if (_completionMatches.Length > 1 && text == _completionInput && _input.CaretColumn == _completionCaret)
        {
            _completionIndex = (_completionIndex + 1) % _completionMatches.Length;
            ApplyCompletion(_completionMatches[_completionIndex], fullCommand: true);
            return;
        }

        ResetCompletion();
        if (IsSlash(text))
        {
            if (_gm is { CommandDeskAvailable: true } game)
                ChooseMatch(text, StudioCommands.Complete(game, text, Utf16Caret(text)), 0);
            return;
        }
        int start = 0;
        while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
        int end = start;
        while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
        if (end < text.Length && _input.CaretColumn > end) return;

        string prefix = text[start..end];
        _completionMatches = _commands.Keys.Where(name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (_completionMatches.Length == 0) return;
        _completionStart = text[..start];
        _completionTail = text[end..];
        _completionIndex = 0;
        if (_completionMatches.Length == 1)
        {
            ApplyCompletion(_completionMatches[0], fullCommand: true);
            return;
        }

        Print(string.Join("  ", _completionMatches));
        string common = _completionMatches[0];
        foreach (string match in _completionMatches.Skip(1))
        {
            while (!match.StartsWith(common, StringComparison.OrdinalIgnoreCase)) common = common[..^1];
        }
        if (common.Length > prefix.Length)
        {
            _completionIndex = -1;
            ApplyCompletion(common, fullCommand: false);
        }
        else ApplyCompletion(_completionMatches[0], fullCommand: true);
    }

    private void ApplyCompletion(string word, bool fullCommand)
    {
        string separator = fullCommand && _completionTail.Length == 0 ? " " : "";
        _input.Text = _completionStart + word + separator + _completionTail;
        _input.CaretColumn = Column(_input.Text, _completionStart.Length + word.Length + separator.Length);
        _completionInput = _input.Text;
        _completionCaret = _input.CaretColumn;
    }
}
