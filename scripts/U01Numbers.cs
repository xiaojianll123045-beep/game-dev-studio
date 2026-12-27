using System;
using System.Globalization;

internal static class U01Numbers
{
    internal static CultureInfo Culture => CultureInfo.GetCultureInfo(Loc.CurrentLangCode switch {
        "meow_zh" => "zh-CN", "lzh" => "zh-TW", "meow" => "en", "meow_ja" => "ja", "es_419" => "es-MX",
        var code => code.Replace('_', '-')
    });
    internal static string Format(FormattableString value) => value.ToString(Culture);
}
