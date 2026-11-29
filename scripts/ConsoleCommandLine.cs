using System;
using System.Collections.Generic;
using System.Text;

internal static class ConsoleCommandLine
{
    // Doubled quotes inside a quoted argument represent a literal quote. Backslashes are path characters.
    internal static bool TryParse(string text, out string[] args)
    {
        var tokens = new List<string>();
        var token = new StringBuilder();
        bool quoted = false, started = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                if (quoted && i + 1 < text.Length && text[i + 1] == '"') { token.Append('"'); i++; }
                else quoted = !quoted;
                started = true;
            }
            else if (!quoted && char.IsWhiteSpace(c))
            {
                if (started) { tokens.Add(token.ToString()); token.Clear(); started = false; }
            }
            else { started = true; token.Append(c); }
        }
        if (quoted) { args = Array.Empty<string>(); return false; }
        if (started) tokens.Add(token.ToString());
        args = tokens.ToArray();
        return true;
    }
}
