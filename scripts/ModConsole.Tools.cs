using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

public partial class ModConsole
{
    private ConsolePipe _pipe;
    private ConsoleDiagnostics _diagnostics;
    [ThreadStatic] private static List<string> _capture;
    [ThreadStatic] private static object _data;
    [ThreadStatic] private static bool _dispatchExternal;
    private sealed class CommandFailure(string code, string message) : Exception(message)
    {
        internal string Code { get; } = code;
    }

    private static void SetData(object value) => _data = value;
    private static bool ReadNumber(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    private ConsoleReply Dispatch(string[] args, bool external)
    {
        var previous = _capture;
        var previousData = _data;
        bool previousExternal = _dispatchExternal;
        _dispatchExternal = external;
        _capture = new();
        _data = null;
        string code = "ok";
        try
        {
            if (!_commands.TryGetValue(args[0], out var command))
                throw new CommandFailure("unknown_command", Loc.TrF("modui.console.unknown", args[0]));
            if (external && (LocalOnly(command.Name, args.Length) ||
                command.Builtin && LegacyExternalWrite(command.Name, args)))
                throw new CommandFailure("local_only", Loc.Tr("modui.console.local_only"));
            if (_gm?.CommandControlledCompanyId != null)
                throw new CommandFailure("legacy_control_active", Loc.HasKey("cheat.error.legacy_control_active") ?
                    Loc.Tr("cheat.error.legacy_control_active") : "Return to your original company before using legacy commands.");
            if (command.RequiresStudio && _gm?.HasStudioClock != true)
                throw new CommandFailure("no_studio", Loc.Tr("modui.console.need_studio"));
            if (command.Builtin && !ValidArgs(command.Name, args))
                throw new CommandFailure("invalid_args", Loc.TrF("modui.console.usage", command.HelpUsage));
            if (command.Builtin && DevelopmentWrite(command.Name, args))
            {
                string block = DevelopmentWriteBlock();
                if (block != null) throw ConsolePolicyFailure(block);
                _gm.RunCommandMutation(() => { command.Handler(args); return true; }, success => success);
            }
            else if (external && command.Builtin && command.Name is "money" or "inspiration" or "set_speed")
            {
                // These arity-checked forms are pure queries. Their original handlers
                // also set the process-wide debug fuse, which must not affect a read.
                Print(command.Name switch
                {
                    "money" => Loc.TrF("modui.console.money_current", ModAPI.GetMoney()),
                    "inspiration" => Loc.TrF("modui.console.inspiration", ModAPI.GetInspiration(), ModAPI.GetMaxInspiration()),
                    _ => Loc.TrF("modui.console.speed", _gm.StudioTimeRate)
                });
            }
            else command.Handler(args);
        }
        catch (CommandFailure ex) { code = ex.Code; Print(ex.Message); }
        catch (Exception ex) { code = "command_error"; Print(Loc.TrF("modui.console.error", ex.Message)); GD.PushError(ex.ToString()); }
        var reply = new ConsoleReply(code == "ok", code, _capture.ToArray(), _data);
        _capture = previous;
        _data = previousData;
        _dispatchExternal = previousExternal;
        return reply;
    }

    private static bool LocalOnly(string name, int length) => name == "bridge" || (name == "sandbox_mode" && length > 1);

    private static bool DevelopmentWrite(string name, string[] args) => name == "test" ||
        name == "modkit" && args.Length > 1 && (args[1] is "set" or "setcell");

    private static string DevelopmentWriteBlock()
    {
#if DEBUG
        if (!OS.IsDebugBuild()) return "development_only";
        if (_gm?.CommandControlledCompanyId != null) return "legacy_control_active";
        if (_gm == null) return "policy_no_career";
        string block = _gm.CommandMutationBlockCode();
        if (block != null) return block;
        // The runner can change several models before an exception. Require an already
        // marked career so a partial change cannot bypass the first-cheat confirmation.
        return _gm.CareerCheatsUsed ? null : "development_requires_cheated_career";
#else
        return "development_only";
#endif
    }

    private static bool ShowDevelopmentWrites => !_dispatchExternal && DevelopmentWriteBlock() == null;

    private static CommandFailure ConsolePolicyFailure(string code)
    {
        string key = "cheat.error." + code;
        string fallback = code switch
        {
            "development_only" => "This debug write is available in development builds only.",
            "development_requires_cheated_career" => "Open a development test career already marked for cheats.",
            "policy_ironman" => "Debug writes are unavailable in Ironman careers.",
            "policy_multiplayer" => "Debug writes are unavailable in multiplayer careers.",
            "policy_no_career" => "Open a career first.",
            _ => "This career is currently unavailable for debug writes."
        };
        return new CommandFailure(code, Loc.HasKey(key) ? Loc.Tr(key) : fallback);
    }

    private static bool LegacyExternalWrite(string name, string[] args) => name switch
    {
        "money" or "inspiration" or "set_speed" => args.Length > 1,
        "unlock_tech" or "add_fans" or "god" or "test" => true,
        "modkit" => args.Length > 1 && (args[1] is "set" or "setcell"),
        _ => false
    };
    private static bool ValidArgs(string name, string[] args) => name switch
    {
        "money" or "inspiration" => args.Length == 1 || (args.Length == 2 && ReadNumber(args[1], out _)),
        "add_fans" => args.Length == 2 && int.TryParse(args[1], out _),
        "set_speed" => args.Length == 1 || (args.Length == 2 && ReadNumber(args[1], out float speed) && GameManager.SupportsStudioRate(speed)),
        "save" or "load" => (name == "save" && args.Length == 1) || (args.Length == 2 && int.TryParse(args[1], out int slot) && slot is >= 1 and <= 5),
        "rival_teardown" => args.Length == 1 || args.Length == 4 && int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out _),
        "unlock_tech" => args.Length == 2 && (args[1] == "all" || TechTreeData.AllTech.ContainsKey(args[1])),
        "errors" => args.Length <= 3 && (args.Length < 2 || args[1] is "all" or "error" or "warning") &&
            (args.Length < 3 || (int.TryParse(args[2], out int count) && count is >= 1 and <= 100)),
        "bridge" => args.Length == 1 || (args.Length == 2 && args[1] is "on" or "off"),
        "find" => args.Length >= 2,
        "help" or "sandbox_perms" => args.Length <= 2,
        "sandbox_mode" => args.Length == 1 || (args.Length == 2 && args[1].ToLowerInvariant() is "open" or "strict" or "absolute"),
        "modkit" => args.Length switch {
            1 => true, 2 => args[1] is "points" or "tables", 3 => args[1] is "schema" or "count",
            5 => args[1] is "get" or "cell", 6 => args[1] is "set" or "setcell", _ => false
        },
        _ => args.Length == 1
    };

    private static void RunModKit(string[] args)
    {
        var bridge = _gm.GetNodeOrNull<ModBridge>("ModBridge");
        if (bridge == null) throw new CommandFailure("unavailable", Loc.Tr("modui.console.unavailable_model"));
        var usage = new CommandFailure("invalid_args", Loc.TrF("modui.console.usage", _commands["modkit"].HelpUsage));
        string action = args.Length > 1 ? args[1] : "models";
        string model = args.Length > 2 ? args[2] : "";
        Variant value;
        if (action == "models") value = bridge.reflect_models();
        else if (action == "points") value = bridge.gameplay_points();
        else if (action == "tables") value = bridge.reflect_tables();
        else if (action == "schema" || action == "count")
        {
            if (!bridge.reflect_models().Contains(model)) throw usage;
            value = action == "schema" ? (Variant)bridge.reflect_schema(model) : (Variant)bridge.reflect_count(model);
        }
        else
        {
            if (!int.TryParse(args[3], out int row) || row < 0) throw usage;
            bool table = action is "cell" or "setcell";
            int col = 0;
            if (table && (!int.TryParse(args[4], out col) || col < 0)) throw usage;
            if (action is "set" or "setcell")
            {
                if (!double.TryParse(args[5], NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number)) throw usage;
                bool changed = table ? bridge.reflect_set_cell(model, row, col, number) : bridge.reflect_set(model, row, args[4], number);
                if (!changed) throw new CommandFailure("write_rejected", Loc.Tr("modui.console.write_rejected"));
            }
            value = table ? bridge.reflect_cell(model, row, col) : bridge.reflect_get(model, row, args[4]);
            if (value.VariantType == Variant.Type.Nil) throw new CommandFailure("not_found", Loc.Tr("modui.console.unavailable_model"));
        }
        string json = Godot.Json.Stringify(value);
        SetData(JsonSerializer.Deserialize<JsonElement>(json));
        Print(json);
    }

    private static void UseSlot(string[] args, bool save)
    {
        int slot = args.Length == 1 ? GlobalSettings.SaveSlot : int.Parse(args[1], CultureInfo.InvariantCulture);
        string path = save ? GlobalSettings.GetSlotPath(slot) : GlobalSettings.GetSlotReadPath(slot);
        if (!_gm.ApplySaveSlot(path, save))
            throw new CommandFailure(save ? "save_failed" : "load_failed", Loc.Tr(save ? "save.write_failed" : "save.load_failed"));
        if (save && GlobalSettings.SaveSlot != slot) { GlobalSettings.SaveSlot = slot; GlobalSettings.Save(); }
        SetData(new { slot });
        Print(Loc.TrF(save ? "modui.console.saved" : "modui.console.loaded", slot));
    }

    public override void _Process(double delta) => _pipe?.Pump(args => Dispatch(args, external: true));
    private void EnablePipe()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        _pipe ??= new ConsolePipe();
        SetProcess(true);
    }
    private void DisablePipe()
    {
        SetProcess(false);
        _pipe?.Dispose();
        _pipe = null;
    }

    private static void RegisterTools()
    {
        RegisterBuiltin("bridge", args => {
            if (args.Length == 2 && args[1] == "on") _instance.EnablePipe();
            if (args.Length == 2 && args[1] == "off") _instance.DisablePipe();
            Print(_instance._pipe != null ? Loc.TrF("modui.console.bridge_on", ConsolePipe.Name) : Loc.Tr("modui.console.bridge_off"));
        });
        RegisterBuiltin("commands", _ => {
            var items = _commands.Values.Where(c => c.ShowInHelp).OrderBy(c => c.Name).Select(c => new { name = c.Name, usage = c.HelpUsage,
                description = c.HelpDescription, requiresStudio = c.RequiresStudio, source = c.Builtin ? "game" : "mod", external = !LocalOnly(c.Name, 1) &&
                    (!c.Builtin || !LegacyExternalWrite(c.Name, new[] { c.Name })) }).ToArray();
            SetData(items);
            foreach (var item in items) Print($"{item.usage}  {item.description}");
        });
        RegisterBuiltin("errors", args => {
            var entries = _instance._diagnostics.Recent(args.Length > 1 ? args[1] : "all", args.Length > 2 ? int.Parse(args[2]) : 20);
            SetData(entries);
            if (entries.Length == 0) Print(Loc.Tr("modui.console.no_errors"));
            foreach (var entry in entries) Print($"#{entry.seq} {entry.utc:HH:mm:ss}Z [{entry.level}] {entry.message}" +
                (entry.file.Length == 0 ? "" : $" ({entry.file}:{entry.line} {entry.function})"));
        });
        foreach (string name in new[] { "pause", "resume" })
            RegisterBuiltin(name, _ => {
                _gm.SetStudioClockPaused(name == "pause");
                SetData(new { paused = _gm.Paused });
                Print(Loc.TrF("modui.console.paused", Loc.Tr(_gm.Paused ? "modui.yes" : "modui.no")));
            }, true);
        RegisterBuiltin("slots", _ => {
            var slots = Enumerable.Range(1, 5).Select(slot => new { slot, name = GlobalSettings.GetSaveSlotName(slot),
                exists = FileAccess.FileExists(GlobalSettings.GetSlotReadPath(slot)) }).ToArray();
            SetData(slots);
            foreach (var s in slots) Print($"{s.slot}. {s.name}  {Loc.Tr(s.exists ? "modui.yes" : "modui.no")}");
        });
        RegisterBuiltin("staff", _ => {
            var staff = ModAPI.GetAllEmployees().Select(e => new { id = e.Id, name = e.Name, displayName = e.DisplayName, matchedPayRank = e.MatchedPayRank, founder = e.IsFounder,
                rank = Employee.TalentRankCode(e.TalentRank), fatigue = e.Fatigue, satisfaction = e.Satisfaction }).ToArray();
            SetData(staff);
            foreach (var e in staff) Print($"#{e.id} {e.name}  {e.rank}");
        }, true);
        RegisterBuiltin("techs", _ => {
            var techs = TechTreeData.AllTech.Keys.OrderBy(k => k).Select(id => new { id, researched = ModAPI.IsTechResearched(id) }).ToArray();
            SetData(techs);
            foreach (var t in techs) Print($"{(t.researched ? "[+]" : "[ ]")} {t.id}");
        }, true);
    }
}
