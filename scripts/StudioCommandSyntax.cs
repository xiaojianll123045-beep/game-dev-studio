using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

internal static partial class StudioCommands
{
    internal const int MaxInputLength = 2048;
    private const int MaxTokens = 64;
    private const int MaxExecuteDepth = 4;

    internal sealed record Token(string Value, string Raw, int Start, int End);

    // The original console uses doubled quotes. Inside a selector, retain all
    // characters for the company selector parser, including embedded quotes.
    private static List<Token> Tokenize(string text, int start, int end, bool allowPartial,
        out CommandResult error)
    {
        error = null;
        var tokens = new List<Token>();
        int cursor = start;
        while (cursor < end)
        {
            if ((char.IsWhiteSpace(text[cursor]) && !char.IsControl(text[cursor])) || text[cursor] == '\t')
            {
                cursor++;
                continue;
            }
            if (tokens.Count == MaxTokens)
            {
                error = Error("too_many_arguments", "The command has too many arguments.", cursor);
                break;
            }

            int tokenStart = cursor;
            int quoteStart = -1;
            int bracketStart = -1;
            bool selector = text[tokenStart] == '@';
            var value = new StringBuilder();
            while (cursor < end)
            {
                char c = text[cursor];
                if (char.IsControl(c) && c != '\t')
                {
                    error = Error("invalid_character", "The command contains an invalid character.", cursor);
                    return tokens;
                }
                if (quoteStart < 0 && bracketStart < 0 && char.IsWhiteSpace(c)) break;
                if (c == '"')
                {
                    if (quoteStart >= 0 && cursor + 1 < end && text[cursor + 1] == '"')
                    {
                        value.Append(c);
                        cursor += 2;
                        continue;
                    }
                    quoteStart = quoteStart < 0 ? cursor : -1;
                }
                else
                {
                    if (selector && quoteStart < 0)
                    {
                        if (c == '[' && bracketStart < 0) bracketStart = cursor;
                        else if (c == ']') bracketStart = -1;
                    }
                    value.Append(c);
                }
                cursor++;
            }

            string raw = text[tokenStart..cursor];
            tokens.Add(new Token(selector ? raw : value.ToString(), raw, tokenStart, cursor));
            if (!allowPartial && quoteStart >= 0)
                error = Error("unclosed_quote", "Close the quoted argument with a double quote.", quoteStart);
            else if (!allowPartial && bracketStart >= 0)
                error = Error("unclosed_selector", "Close the company selector with a right bracket.", bracketStart);
            if (error != null) return tokens;
        }
        return tokens;
    }

    private static int SlashPosition(string text)
    {
        int start = 0;
        while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
        return start < text.Length && text[start] == '/' ? start : -1;
    }

    private static string QuoteArgument(string value) =>
        value.Length == 0 || value.IndexOf('"') >= 0 || ContainsWhitespace(value)
            ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;

    private static bool ContainsWhitespace(string value)
    {
        foreach (char c in value)
            if (char.IsWhiteSpace(c)) return true;
        return false;
    }

    internal static Completion Complete(GameManager game, string line, int caret)
    {
        var state = FindCompletion(game, line, caret);
        if (state == null) return new(caret, 0, Array.Empty<string>());
        var routeMatches = state.Routes.Select(command => command.Route[state.RoutePart]);
        var matches = routeMatches.Concat(state.Arguments ?? Array.Empty<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .Take(MaxTokens).ToArray();
        return new Completion(state.Start, state.Length, matches,
            string.Join(" | ", state.Relevant.Select(command => command.Usage).Distinct()));
    }

    internal static string[] Describe(GameManager game, string line, int caret)
    {
        var state = FindCompletion(game, line, caret);
        return state == null ? Array.Empty<string>() : HelpLines(state.Relevant).ToArray();
    }

    private sealed record CompletionState(int Start, int Length, int RoutePart, Command[] Routes,
        Command[] Relevant, IEnumerable<string> Arguments);

    private static CompletionState FindCompletion(GameManager game, string line, int caret)
    {
        if (line == null || line.Length > MaxInputLength || caret < 0 || caret > line.Length) return null;
        int slash = SlashPosition(line);
        if (slash < 0 || caret <= slash) return null;
        var before = Tokenize(line, slash + 1, caret, true, out var error);
        if (error != null || before.Count >= MaxTokens) return null;

        Token prefix = new("", "", caret, caret);
        int end = caret;
        if (before.Count > 0 && before[^1].End == caret)
        {
            prefix = before[^1];
            before.RemoveAt(before.Count - 1);
        }
        if (caret < line.Length)
        {
            var all = Tokenize(line, slash + 1, line.Length, true, out _);
            end = all.FirstOrDefault(token => token.Start == prefix.Start)?.End ?? caret;
        }
        return CompleteBranch(game, game?.CommandControlledCompanyId, before, 0, prefix, end, 0);
    }

    private static CompletionState CompleteBranch(GameManager game, int? target, List<Token> before,
        int start, Token prefix, int end, int depth)
    {
        int part = before.Count - start;
        int prefixStart = prefix.Start;
        string routePrefix = RouteWord(prefix, part);
        if (part == 0 && prefix.Raw.StartsWith('/')) prefixStart++;
        var available = Commands.Entries.Where(command => !command.Hidden && (depth == 0 || command.CanExecuteAs) &&
            (depth < MaxExecuteDepth || command.Name != "execute as"));
        var routes = available.Where(command => command.Route.Length > part && RouteMatches(command, before, start, part) &&
            command.Route[part].StartsWith(routePrefix, StringComparison.OrdinalIgnoreCase)).ToArray();
        var leaf = available.Where(command => command.Route.Length <= part && RouteMatches(command, before, start, command.Route.Length))
            .OrderByDescending(command => command.Route.Length).FirstOrDefault();
        if (leaf == null) return new(prefixStart, end - prefixStart, part, routes, routes, null);

        int argumentStart = start + leaf.Route.Length;
        int argumentIndex = before.Count - argumentStart;
        var previous = before.Skip(argumentStart).Take(leaf.Parameters.Length).ToArray();
        var values = previous.Select((token, i) => leaf.Parameters[i].Parse(token.Value)).ToArray();
        var context = new CommandContext(game, target, previous, values, prefix.Start);
        if (leaf.Name == "execute as" && argumentIndex >= leaf.Parameters.Length)
        {
            if (values.Any(value => value == null) || !ResolveSingleTarget(context, 0, out int id).Success) return null;
            return CompleteBranch(game, id, before, argumentStart + leaf.Parameters.Length, prefix, end, depth + 1);
        }

        var relevant = routes.Append(leaf).ToArray();
        IEnumerable<string> arguments = null;
        if (leaf.Name == "help")
        {
            if (argumentIndex == 0 && prefix.Raw.StartsWith('/')) prefixStart++;
            string typed = string.Join(" ", before.Skip(argumentStart).Select(token => token.Value).Append(prefix.Value))
                .TrimStart('/');
            arguments = Commands.Entries.Where(command => !command.Hidden &&
                command.Name.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
                .Select(command => command.Name.Split(' ')).Where(words => words.Length > argumentIndex)
                .Select(words => words[argumentIndex]);
        }
        else if (argumentIndex < leaf.Parameters.Length && values.All(value => value != null))
        {
            var parameter = leaf.Parameters[argumentIndex];
            arguments = parameter.CandidateTokens != null ? parameter.CandidateTokens(game, prefix.Raw)
                : parameter.CandidateValues?.Invoke(context)?.Where(value => value != null &&
                    value.StartsWith(prefix.Value, StringComparison.OrdinalIgnoreCase)).Select(QuoteArgument);
        }
        return new(prefixStart, end - prefixStart, part, routes, relevant, arguments);
    }
}
