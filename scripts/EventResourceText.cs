using Godot;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

internal static class EventResourceText
{
    // Match signed amounts only. Dates, odds and unsigned prices are ordinary text.
    private static readonly Regex Amount = new(@"(?<![\p{Nd}A-Za-z])(?<sign>[+−-])\s*[¥￥$]?\s*\d+(?:[,.\u00A0\u202F\u2019\u066B\u066C]\d+)*(?:[kKmM万亿%％])?", RegexOptions.CultureInvariant);
    internal static bool HasAmounts(string text) => !string.IsNullOrEmpty(text) && Amount.IsMatch(text);

    internal static RichTextLabel Format(string text, int size, Color ink, Font font)
    {
        var label = new RichTextLabel { FitContent = true, ScrollActive = false, BbcodeEnabled = false,
            MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeFontOverride("normal_font", font);
        label.AddThemeFontSizeOverride("normal_font_size", size);
        label.AddThemeColorOverride("default_color", ink);
        int end = 0;
        foreach (Match match in Amount.Matches(text))
        {
            label.AddText(text[end..match.Index]);
            label.PushColor(match.Groups["sign"].Value == "+" ? new Color("136644") : new Color("a63235"));
            label.AddText(match.Value);
            label.Pop();
            end = match.Index + match.Length;
        }
        label.AddText(text[end..]);
        return label;
    }

    internal readonly record struct Balance(double Money, double Fans, double Inspiration, double Trust)
    {
        internal string ChangesSince(Balance before)
        {
            var parts = new List<string>();
            void Add(double value, string prefix, string suffix)
            {
                if (Math.Abs(value) < .005) return;
                parts.Add($"{(value > 0 ? "+" : "−")}{prefix}{Math.Abs(value):#,0.##}{suffix}");
            }
            Add(Money - before.Money, "¥", "");
            Add(Fans - before.Fans, "", " " + Loc.Tr("event.delta.fans"));
            Add(Inspiration - before.Inspiration, "", " " + Loc.Tr("event.delta.inspiration"));
            Add(Trust - before.Trust, "", " " + Loc.Tr("event.delta.trust"));
            return string.Join("   ·   ", parts);
        }
    }
}
