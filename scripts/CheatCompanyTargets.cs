using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

internal static partial class StudioCommands
{
    private const StringComparison TargetComparison = StringComparison.OrdinalIgnoreCase;
    private static readonly string[] TargetFilterKeys = ["region", "status", "type", "name"];
    private static readonly string[] TargetStatuses = ["active", "restructuring"];
    private static readonly string[] TargetTypes = ["original", "rival"];

    internal static Param TargetParameter(string name, bool allowMany = false) =>
        Param.Target(name, (game, prefix) => TargetComplete(game, prefix, allowMany));

    private static CommandResult TargetFailure(string reason, int offset) =>
        CommandResult.Fail("target." + reason, Loc.Tr("cheat.target." + reason), offset);

    private static CommandResult ResolveSingleTarget(CommandContext context, int argIndex, out int id)
    {
        id = -1;
        string raw = context.ArgRaw(argIndex);
        int offset = context.ArgOffset(argIndex);
        if (IsTargetSet(raw))
            return TargetFailure(TryTargetSet(raw, out _) ? "single" : "syntax", offset);
        var result = TargetResolve(context.Game, raw, out var ids, out _, offset, context.TargetId);
        if (result.Success) id = ids[0];
        return result;
    }

    private static CommandResult TargetResolve(GameManager game, string raw, out int[] ids, out bool isMany,
        int offset = -1, int? executionTarget = null)
    {
        var result = ResolveTargetRows(game, raw, null, out var rows, out isMany, offset, executionTarget);
        ids = result.Success ? rows.Select(row => row.Id).ToArray() : Array.Empty<int>();
        return result;
    }

    private static CommandResult ResolveTargetRows(GameManager game, string raw, IReadOnlyList<CheatCompanyRow> snapshot,
        out CheatCompanyRow[] rows, out bool isMany, int offset, int? executionTarget)
    {
        rows = Array.Empty<CheatCompanyRow>();
        isMany = IsTargetSet(raw);
        if (isMany)
        {
            if (!TryTargetSet(raw, out var filters)) return TargetFailure("syntax", offset);
            var roster = snapshot ?? game?.CheatCompanyRows() ?? Array.Empty<CheatCompanyRow>();
            rows = roster.Where(row => TargetMatches(row, filters)).ToArray();
            return CommandResult.Ok();
        }

        if (string.IsNullOrWhiteSpace(raw)) return TargetFailure("syntax", offset);
        int id;
        if (raw.Equals("@p", TargetComparison)) id = 0;
        else if (raw.Equals("@s", TargetComparison)) id = executionTarget ?? game?.CommandControlledCompanyId ?? 0;
        else if (raw[0] == '#')
        {
            if (!int.TryParse(raw.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out id))
                return TargetFailure("syntax", offset);
        }
        else
        {
            if (raw[0] == '@' || !TryTargetValue(raw, out string name)) return TargetFailure("syntax", offset);
            var roster = snapshot ?? game?.CheatCompanyRows() ?? Array.Empty<CheatCompanyRow>();
            rows = roster.Where(row => string.Equals(row.Name, name, TargetComparison)).Take(2).ToArray();
            if (rows.Length == 0) return TargetFailure("unavailable", offset);
            if (rows.Length == 1) return CommandResult.Ok();
            rows = Array.Empty<CheatCompanyRow>();
            return TargetFailure("ambiguous", offset);
        }

        var match = snapshot == null ? game?.ReadCheatCompanyRow(id) : snapshot.FirstOrDefault(row => row.Id == id);
        if (match == null) return TargetFailure("unavailable", offset);
        rows = [match];
        return CommandResult.Ok();
    }

    private static bool IsTargetSet(string raw) => raw != null &&
        (raw.Equals("@a", TargetComparison) || raw.StartsWith("@a[", TargetComparison));

    private static bool TryTargetSet(string raw, out Dictionary<string, string> filters)
    {
        filters = new(StringComparer.OrdinalIgnoreCase);
        if (raw.Equals("@a", TargetComparison)) return true;
        if (!raw.EndsWith(']')) return false;
        string body = raw[3..^1];
        if (string.IsNullOrWhiteSpace(body)) return true;
        var parts = TargetFilterParts(body, out bool inQuote);
        if (inQuote) return false;
        foreach (string part in parts)
            if (!TryAddTargetFilter(part, filters)) return false;
        return true;
    }

    private static List<string> TargetFilterParts(string body, out bool inQuote)
    {
        var parts = new List<string>();
        int start = 0;
        inQuote = false;
        for (int i = 0; i < body.Length; i++)
        {
            if (body[i] == '"')
            {
                if (inQuote && i + 1 < body.Length && body[i + 1] == '"') i++;
                else inQuote = !inQuote;
            }
            else if (body[i] == ',' && !inQuote)
            {
                parts.Add(body[start..i]);
                start = i + 1;
            }
        }
        parts.Add(body[start..]);
        return parts;
    }

    private static bool TryAddTargetFilter(string part, Dictionary<string, string> filters)
    {
        int equals = part.IndexOf('=');
        if (equals < 0 || !TryTargetValue(part[(equals + 1)..].Trim(), out string value)) return false;
        string key = part[..equals].Trim().ToLowerInvariant();
        bool known = key switch
        {
            "region" => EconomicRegionCatalog.IsActive(value.ToUpperInvariant()),
            "status" => TargetStatuses.Contains(value, StringComparer.OrdinalIgnoreCase),
            "type" => TargetTypes.Contains(value, StringComparer.OrdinalIgnoreCase),
            "name" => true,
            _ => false
        };
        return known && filters.TryAdd(key, value);
    }

    private static bool TryTargetValue(string raw, out string value)
    {
        value = null;
        if (raw.Length == 0) return false;
        if (raw[0] != '"')
        {
            if (raw.Any(c => char.IsWhiteSpace(c) || c is '"' or ',' or '[' or ']' or '=')) return false;
            value = raw;
            return true;
        }
        if (raw.Length < 2 || raw[^1] != '"') return false;
        var text = new StringBuilder(raw.Length - 2);
        for (int i = 1; i < raw.Length - 1; i++)
        {
            char c = raw[i];
            if (c == '"' && (++i >= raw.Length - 1 || raw[i] != '"')) return false;
            text.Append(c);
        }
        value = text.ToString();
        return !string.IsNullOrWhiteSpace(value);
    }

    private static bool TargetMatches(CheatCompanyRow row, Dictionary<string, string> filters) => filters.All(filter =>
        string.Equals(filter.Value, filter.Key switch
        {
            "region" => row.Region,
            "status" => row.Status,
            "type" => row.Id == 0 ? "original" : "rival",
            "name" => row.Name,
            _ => null
        }, TargetComparison));

    private const string TargetQuote = "\"";
    private static string QuoteTargetName(string name) => TargetQuote + name.Replace(TargetQuote, TargetQuote + TargetQuote) + TargetQuote;

    private static IEnumerable<string> TargetComplete(GameManager game, string rawPrefix, bool allowMany)
    {
        string prefix = rawPrefix ?? "";
        if (allowMany && prefix.StartsWith("@a[", TargetComparison)) return CompleteTargetSet(game, prefix);
        string[] shortcuts = allowMany ? ["@s", "@p", "@a", "@a["] : ["@s", "@p"];
        if (prefix.StartsWith('@')) return shortcuts.Where(candidate => candidate.StartsWith(prefix, TargetComparison));

        var roster = game?.CheatCompanyRows() ?? Array.Empty<CheatCompanyRow>();
        if (prefix.StartsWith('#'))
            return roster.Select(row => CheatIdText(row.Id)).Where(candidate => candidate.StartsWith(prefix, TargetComparison));

        if (prefix.Length == 0) return shortcuts.Concat(roster.Select(row => CheatIdText(row.Id)));
        var uniqueNames = roster.Where(row => !string.IsNullOrWhiteSpace(row.Name))
            .GroupBy(row => row.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() == 1)
            .Select(group => group.Key);
        return uniqueNames.Select(QuoteTargetName).Where(candidate => candidate.StartsWith(
            prefix.StartsWith('"') ? prefix : TargetQuote + prefix, TargetComparison));
    }

    private static IEnumerable<string> CompleteTargetSet(GameManager game, string prefix)
    {
        if (TryTargetSet(prefix, out _) && prefix.EndsWith(']')) yield break;
        string body = prefix[3..];
        var parts = TargetFilterParts(body, out _);
        var filters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in parts.Take(parts.Count - 1))
            if (!TryAddTargetFilter(part, filters)) yield break;

        string tail = parts[^1].Trim();
        string start = prefix[..(prefix.Length - parts[^1].Length)];
        int equals = tail.IndexOf('=');
        if (equals < 0)
        {
            foreach (string filter in TargetFilterKeys)
                if (!filters.ContainsKey(filter) && filter.StartsWith(tail, TargetComparison)) yield return start + filter + "=";
            yield break;
        }

        string key = tail[..equals].Trim().ToLowerInvariant();
        if (filters.ContainsKey(key)) yield break;
        string valuePrefix = tail[(equals + 1)..].TrimStart();
        IEnumerable<string> values = key switch
        {
            "region" => EconomicRegionCatalog.ActiveIds.OrderBy(region => region, StringComparer.Ordinal),
            "status" => TargetStatuses,
            "type" => TargetTypes,
            "name" => (game?.CheatCompanyRows() ?? Array.Empty<CheatCompanyRow>()).Where(row => TargetMatches(row, filters) &&
                !string.IsNullOrWhiteSpace(row.Name)).Select(row => QuoteTargetName(row.Name)).Distinct(StringComparer.OrdinalIgnoreCase),
            _ => Array.Empty<string>()
        };
        if (key == "name" && valuePrefix.Length != 0 && !valuePrefix.StartsWith('"')) valuePrefix = TargetQuote + valuePrefix;
        foreach (string value in values)
        {
            if (!value.StartsWith(valuePrefix, TargetComparison)) continue;
            yield return start + key + "=" + value + "]";
        }
    }
}
