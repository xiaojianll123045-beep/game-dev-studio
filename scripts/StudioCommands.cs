using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;

internal static partial class StudioCommands
{
    internal sealed record CommandResult(bool Success, string Code, string[] Lines, int Offset, string ConfirmationToken = null)
    {
        internal static CommandResult Ok(params string[] lines) => new(true, "ok", lines, -1);
        internal static CommandResult Fail(string code, string message, int offset = -1) =>
            new(false, code, new[] { message }, offset);
    }

    internal sealed record Completion(int Start, int Length, string[] Matches, string Usage = "");

    internal sealed class CommandContext
    {
        private readonly Token[] _arguments;
        private readonly object[] _values;
        private readonly int _end;
        internal GameManager Game { get; }
        internal int? TargetId { get; }
        internal int Count => _arguments.Length;
        internal string Arg(int index) => index >= 0 && index < Count ? _arguments[index].Value : null;
        internal string ArgRaw(int index) => index >= 0 && index < Count ? _arguments[index].Raw : null;
        internal int ArgOffset(int index) => index >= 0 && index < Count ? _arguments[index].Start : _end;
        internal T Value<T>(int index) => index >= 0 && index < _values.Length && _values[index] is T value ? value : default;

        internal CommandContext(GameManager game, int? id, Token[] arguments, object[] values, int end)
        {
            Game = game;
            TargetId = id;
            _arguments = arguments;
            _values = values;
            _end = end;
        }

        internal static CommandContext Empty(GameManager game) => new(game, game?.CommandControlledCompanyId,
            Array.Empty<Token>(), Array.Empty<object>(), 0);

        internal CommandContext WithText(string line, int offset) => new(Game, TargetId,
            new[] { new Token(line, line, offset, offset + line.Length) }, Array.Empty<object>(), offset + line.Length);
    }

    internal sealed record Param(string Name, Func<string, object> Parse,
        Func<CommandContext, IEnumerable<string>> CandidateValues = null,
        Func<GameManager, string, IEnumerable<string>> CandidateTokens = null, bool IsOptional = false)
    {
        internal static Param Text(string name, Func<CommandContext, IEnumerable<string>> complete = null) =>
            new(name, value => string.IsNullOrWhiteSpace(value) ? null : value, complete);
        internal static Param Choice(string name, params string[] choices) =>
            new(name, value => choices.FirstOrDefault(choice => Same(choice, value)), _ => choices);
        internal static Param Integer(string name, long min, long max) => new(name, value =>
            long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number) &&
            number >= min && number <= max ? number : null);
        internal static Param Target(string name, Func<GameManager, string, IEnumerable<string>> complete) =>
            new(name, value => string.IsNullOrWhiteSpace(value) ? null : value, CandidateTokens: complete);
        internal Param Optional() => this with { IsOptional = true };
    }

    internal sealed record Command(string[] Route, string Usage, Func<CommandContext, CommandResult> Run,
        Param[] Parameters, bool CanExecuteAs, bool Mutates, Func<CommandContext, CommandResult> Validate,
        Func<CommandContext, IEnumerable<int>> AffectedTargets, string DescriptionFallback, bool Hidden)
    {
        internal string Name => string.Join(" ", Route);
        internal string Description => Text("cheat.command." + string.Join(".", Route), DescriptionFallback ?? Usage);
    }

    internal sealed class Registry
    {
        internal IReadOnlyList<Command> Entries => _commands;
        private readonly List<Command> _commands = new();

        internal void Add(string route, string usageSuffix, Func<CommandContext, CommandResult> run,
            Param[] parameters = null, bool canExecuteAs = false, bool mutates = false,
            Func<CommandContext, CommandResult> validate = null,
            Func<CommandContext, IEnumerable<int>> affectedTargets = null, string description = null, bool hidden = false)
        {
            string[] words = route.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || _commands.Any(command => Same(command.Name, string.Join(" ", words))))
                throw new InvalidOperationException($"Invalid or duplicate command route: {route}");
            _commands.Add(new Command(words, "/" + string.Join(" ", words) +
                (string.IsNullOrEmpty(usageSuffix) ? "" : " " + usageSuffix), run,
                parameters ?? Array.Empty<Param>(), canExecuteAs, mutates, validate, affectedTargets, description, hidden));
        }
    }

    private sealed record Plan(Command Command, CommandContext Context, int[] Targets, int Offset, int[] Selected,
        string[] Preview);
    private sealed record Pending(string Token, string Line, int Generation, int? Controlled, int ControlGeneration, int? TargetId,
        int[] Targets, int[] Selected, AIStudio[] Studios, long ExpiresAt);
    private const long ConfirmationLifetimeMs = 120_000;
    private static readonly ConditionalWeakTable<GameManager, Pending> Confirmations = new();
    private static readonly Registry Commands = BuildRegistry();

    static partial void RegisterTarget(Registry registry);
    static partial void RegisterControl(Registry registry);
    static partial void RegisterActions(Registry registry);
    static partial void RegisterProjects(Registry registry);
    static partial void RegisterLegacyCheats(Registry registry);

    private static Registry BuildRegistry()
    {
        var registry = new Registry();
        registry.Add("help", "[command]", RunHelp, new[] { Param.Text("command").Optional() },
            description: "Show the registered game commands and their usage.");
        registry.Add("execute as", "<company> run <command>", null,
            new[] { TargetParameter("company"), Param.Choice("keyword", "run") }, canExecuteAs: true,
            description: "Run one supported command for a single company without changing control.");
        RegisterTarget(registry);
        RegisterControl(registry);
        RegisterActions(registry);
        RegisterProjects(registry);
        RegisterLegacyCheats(registry);
        return registry;
    }

    internal static CommandResult Execute(GameManager game, string line)
    {
        if (game != null) Confirmations.Remove(game);
        var failure = PlanLine(game, line, out Plan plan);
        if (failure != null) return failure;
        if (!plan.Command.Mutates) return RunPlan(game, plan);
        if (game.CareerCheatsUsed) return RunPlan(game, plan);

        if (!TrySnapshotCompanies(game, plan, out var studios)) return StaleConfirmation();
        string token = Guid.NewGuid().ToString("N");
        Confirmations.Add(game, new Pending(token, line, game.CommandLoadGeneration,
            game.CommandControlledCompanyId, game.CommandControlGeneration, plan.Context.TargetId, plan.Targets, plan.Selected,
            studios, Environment.TickCount64 + ConfirmationLifetimeMs));
        string companies = string.Join(", ", plan.Targets.Select(id => $"{TargetDisplayName(game, id)} (#{id})"));
        var prompt = Format("cheat.policy.confirm",
            "Companies: {0}\nCommand: {1}\nConfirming a successful cheat permanently disables achievements for this career.",
            companies, line);
        return new(false, "confirmation_required", plan.Preview.Append(prompt).ToArray(), plan.Offset, token);
    }

    internal static CommandResult Confirm(GameManager game, string token)
    {
        if (game == null || !Confirmations.TryGetValue(game, out var pending) || pending.Token != token)
            return StaleConfirmation();
        Confirmations.Remove(game);
        if (Environment.TickCount64 >= pending.ExpiresAt || pending.Generation != game.CommandLoadGeneration ||
            pending.Controlled != game.CommandControlledCompanyId ||
            pending.ControlGeneration != game.CommandControlGeneration)
            return StaleConfirmation();

        var failure = PlanLine(game, pending.Line, out Plan plan);
        if (failure != null) return failure.Code.StartsWith("policy_", StringComparison.Ordinal) ? failure : StaleConfirmation();
        if (!plan.Command.Mutates || plan.Context.TargetId != pending.TargetId ||
            !plan.Targets.SequenceEqual(pending.Targets) || !plan.Selected.SequenceEqual(pending.Selected) ||
            !TrySnapshotCompanies(game, plan, out var studios) ||
            !studios.SequenceEqual(pending.Studios, ReferenceEqualityComparer.Instance))
            return StaleConfirmation();
        return RunPlan(game, plan);
    }

    private static bool TrySnapshotCompanies(GameManager game, Plan plan, out AIStudio[] studios)
    {
        var ids = plan.Targets.Concat(plan.Selected).Distinct().ToArray();
        studios = new AIStudio[ids.Length];
        for (int i = 0; i < ids.Length; i++)
            if (!game.TryGetCheatTarget(ids[i], out studios[i])) return false;
        return true;
    }

    internal static void CancelConfirmation(GameManager game, string token)
    {
        if (game != null && Confirmations.TryGetValue(game, out var pending) && pending.Token == token)
            Confirmations.Remove(game);
    }

    private static CommandResult StaleConfirmation() => Error("confirmation_stale",
        "The career, company control or selection changed. Select the companies again and resubmit the command.");

    private static CommandResult PlanLine(GameManager game, string line, out Plan plan)
    {
        plan = null;
        if (line is null) return Error("expected_slash", "Start the command with a slash.", 0);
        if (line.Length > MaxInputLength) return Error("input_too_long", "The command is too long.", MaxInputLength);
        int slash = SlashPosition(line);
        if (slash < 0) return Error("expected_slash", "Start the command with a slash.", 0);
        var tokens = Tokenize(line, slash + 1, line.Length, false, out var error);
        if (error != null) return error;
        try
        {
            return PlanCommand(game, tokens, 0, line.Length, game?.CommandControlledCompanyId, new List<int>(), out plan);
        }
        catch (Exception ex)
        {
            Godot.GD.PushError(ex.ToString());
            return Error("command_failed", "The command could not be completed.", slash + 1);
        }
    }

    private static CommandResult PlanCommand(GameManager game, List<Token> tokens, int start, int end,
        int? target, List<int> selected, out Plan plan)
    {
        plan = null;
        int depth = selected.Count;
        if (start == tokens.Count)
            return depth == 0 ? BuildHelpPlan(game, end, out plan)
                : Error("missing_command", "Enter a command after run.", end);

        var command = Commands.Entries
            .Where(item => item.Route.Length <= tokens.Count - start && RouteMatches(item, tokens, start, item.Route.Length))
            .OrderByDescending(item => item.Route.Length).FirstOrDefault();
        if (command == null) return RouteError(tokens, start, end);
        if (depth > 0 && !command.CanExecuteAs)
            return Error("cannot_execute_as", "This command does not support execution as another company.", tokens[start].Start);

        int argumentStart = start + command.Route.Length;
        if (command.Name == "help")
        {
            var helpContext = CommandContext.Empty(game);
            if (argumentStart < tokens.Count)
                helpContext = helpContext.WithText(string.Join(" ", tokens.Skip(argumentStart).Select(token => token.Value)),
                    tokens[argumentStart].Start);
            plan = new Plan(command, helpContext, Array.Empty<int>(), tokens[start].Start, Array.Empty<int>(), Array.Empty<string>());
            return null;
        }

        bool execute = command.Name == "execute as";
        int argumentCount = tokens.Count - argumentStart;
        if (execute) argumentCount = Math.Min(argumentCount, command.Parameters.Length);
        if (argumentCount > command.Parameters.Length)
            return FormatError("extra_argument", "Unexpected argument. Usage: {0}",
                tokens[argumentStart + command.Parameters.Length].Start, command.Usage);

        var arguments = new Token[argumentCount];
        var values = new object[argumentCount];
        var context = new CommandContext(game, target, arguments, values, end);
        for (int i = 0; i < command.Parameters.Length; i++)
        {
            var parameter = command.Parameters[i];
            if (i >= argumentCount)
            {
                if (parameter.IsOptional) continue;
                return FormatError("missing_argument", "Missing argument {0}. Usage: {1}", end, parameter.Name, command.Usage);
            }
            arguments[i] = tokens[argumentStart + i];
            values[i] = parameter.Parse(arguments[i].Value);
            if (values[i] == null) return FormatError("invalid_argument", "Invalid argument {0}. Usage: {1}",
                arguments[i].Start, parameter.Name, command.Usage);
        }

        if (execute)
        {
            if (depth >= MaxExecuteDepth)
                return Error("execute_depth", "Too many nested execute commands.", tokens[start].Start);
            var result = ResolveSingleTarget(context, 0, out int id);
            if (!result.Success) return result;
            selected.Add(id);
            return PlanCommand(game, tokens, argumentStart + argumentCount, end, id, selected, out plan);
        }

        if (command.Mutates)
        {
            string blockCode = game == null ? "policy_no_career" : game.CommandMutationBlockCode();
            if (blockCode != null) return Error(blockCode, PolicyFallback(blockCode), tokens[start].Start);
        }
        var validation = command.Validate?.Invoke(context);
        if (validation is { Success: false }) return validation;

        int[] targets = command.Mutates
            ? (command.AffectedTargets?.Invoke(context) ?? new[] { context.TargetId ?? 0 }).Distinct().Order().ToArray()
            : Array.Empty<int>();
        plan = new Plan(command, context, targets, tokens[start].Start, selected.ToArray(),
            validation?.Lines ?? Array.Empty<string>());
        return null;
    }

    private static CommandResult RouteError(List<Token> tokens, int start, int end)
    {
        var candidates = Commands.Entries.Where(command => !command.Hidden);
        for (int i = start; i < tokens.Count; i++)
        {
            int part = i - start;
            var matches = candidates.Where(command => command.Route.Length > part &&
                Same(command.Route[part], RouteWord(tokens[i], part))).ToArray();
            if (matches.Length == 0) return FormatError("unknown_command", "Unknown command or subcommand: {0}",
                tokens[i].Start, tokens[i].Raw);
            candidates = matches;
        }
        return FormatError("missing_subcommand", "Expected a subcommand. Usage: {0}", end,
            string.Join(" | ", candidates.Select(command => command.Usage)));
    }

    private static CommandResult RunPlan(GameManager game, Plan plan)
    {
        try
        {
            return plan.Command.Mutates
                ? game.RunCommandMutation(() => plan.Command.Run(plan.Context), result => result.Success)
                : plan.Command.Run(plan.Context);
        }
        catch (Exception ex)
        {
            Godot.GD.PushError(ex.ToString());
            return Error("command_failed", "The command could not be completed.", plan.Offset);
        }
    }

    private static CommandResult BuildHelpPlan(GameManager game, int offset, out Plan plan)
    {
        plan = new Plan(Commands.Entries.First(item => item.Name == "help"), CommandContext.Empty(game),
            Array.Empty<int>(), offset, Array.Empty<int>(), Array.Empty<string>());
        return null;
    }

    private static CommandResult RunHelp(CommandContext context)
    {
        string query = context.Arg(0)?.TrimStart('/') ?? "";
        var matches = Commands.Entries.Where(command => !command.Hidden && (query.Length == 0 || Same(command.Name, query) ||
            command.Name.StartsWith(query + " ", StringComparison.OrdinalIgnoreCase))).ToArray();
        if (matches.Length == 0) return FormatError("unknown_command", "Unknown command or subcommand: {0}",
            context.ArgOffset(0), query);
        var lines = HelpLines(matches).ToList();
        if (query.Length == 0) AddHelpExample(context.Game, lines);
        return CommandResult.Ok(lines.ToArray());
    }

    private static IEnumerable<string> HelpLines(IEnumerable<Command> commands) => commands
        .OrderBy(command => command.Name, StringComparer.OrdinalIgnoreCase)
        .Select(command => $"{command.Usage}  {command.Description}");

    private static void AddHelpExample(GameManager game, List<string> lines)
    {
        if (game == null || !Commands.Entries.Any(command => command.Name == "control" && !command.Hidden) ||
            !Commands.Entries.Any(command => command.Name == "return" && !command.Hidden) ||
            !Commands.Entries.Any(command => command.Name == "company list" && !command.Hidden)) return;
        var proxy = Commands.Entries.FirstOrDefault(command => command.Name == "money" && !command.Hidden &&
            command.CanExecuteAs && !command.Mutates && command.Parameters.All(parameter => parameter.IsOptional));
        if (proxy == null) return;
        int id = SampleControlTarget(game);
        if (id <= 0) return;
        lines.Add(Format("cheat.help.example", "Example sequence: {0} → {1} → {2} → {3}",
            "/company list", $"/control #{id}", $"/execute as #0 run {proxy.Name}", "/return"));
    }

    private static string RouteWord(Token token, int part) =>
        part == 0 && token.Raw.StartsWith('/') ? token.Value[1..] : token.Value;

    private static bool RouteMatches(Command command, List<Token> tokens, int start, int count)
    {
        for (int i = 0; i < count; i++)
            if (!Same(command.Route[i], RouteWord(tokens[start + i], i))) return false;
        return true;
    }

    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    private static string Text(string key, string fallback) => Loc.HasKey(key) ? Loc.Tr(key) : fallback;
    private static string Format(string key, string fallback, params object[] args) =>
        Loc.HasKey(key) ? Loc.TrF(key, args) : string.Format(CultureInfo.InvariantCulture, fallback, args);
    private static CommandResult Error(string code, string fallback, int offset = -1) =>
        CommandResult.Fail(code, Text("cheat.error." + code, fallback), offset);
    private static CommandResult FormatError(string code, string fallback, int offset, params object[] args) =>
        CommandResult.Fail(code, Format("cheat.error." + code, fallback, args), offset);

    private static string PolicyFallback(string code) => code switch
    {
        "policy_no_career" => "Open a career before using this command.",
        "policy_busy" => "The career is busy. Try again after the current operation finishes.",
        "policy_ironman" => "This command is unavailable in Ironman mode.",
        "policy_multiplayer" => "This command is unavailable in multiplayer.",
        "policy_challenge" => "This command is unavailable in this challenge.",
        _ => "Career rules prevent this command.",
    };
}
