using System;
using System.Collections.Generic;
using System.Text.Json;

internal static class BrandLexicon
{
    private const string DataDirectory = "res://data/brand_names/";
    private const int PrefixCount = 100;
    private const int ThemeWordCount = 320;
    private const int OrderedThemePairs = ThemeWordCount * (ThemeWordCount - 1);
    internal const int CombinationCount = PrefixCount * OrderedThemePairs;

    // The encoded V1 locale IDs are independent of settings and Steam locale ordering.
    private static readonly string[] Languages =
    {
        "en", "zh", "ru", "zh_TW", "es_ES", "es_419", "pt_PT", "pt_BR", "ko", "tr", "ja", "de",
        "fr", "pl", "it", "uk", "nl", "cs", "el", "hu", "ro", "ar", "lzh", "meow", "da", "bg",
        "id", "nb", "th", "sv", "fi", "vi", "ms", "meow_zh", "meow_ja"
    };
    private static readonly string[] ThemeOrder =
    {
        "nature", "space", "technology", "animal", "architecture", "art", "music", "transport"
    };
    private static readonly Lazy<Words> English = new(LoadEnglish);
    private static readonly Lazy<Words>[] Localized = CreateLocalizedLexicons();

    private sealed record Words(string[] Prefixes, string[] Themes, int[] ThemeSizes);

    internal static int LanguageCount => Languages.Length;

    internal static int LanguageIndex(string locale)
    {
        if (string.IsNullOrWhiteSpace(locale)) return 0;
        locale = locale.Trim().Replace('-', '_');
        int index = Array.FindIndex(Languages, language => language.Equals(locale, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) return index;

        string normalized = locale.ToLowerInvariant();
        string alias = normalized switch
        {
            "zh_hant" or "zh_hant_tw" or "zh_hant_hk" or "zh_hant_mo" or "zh_hk" or "zh_mo" => "zh_TW",
            "es" => "es_ES",
            "es_ar" or "es_bo" or "es_cl" or "es_co" or "es_cr" or "es_cu" or "es_do" or "es_ec" or
                "es_gt" or "es_hn" or "es_mx" or "es_ni" or "es_pa" or "es_pe" or "es_pr" or
                "es_py" or "es_sv" or "es_us" or "es_uy" or "es_ve" => "es_419",
            "pt" => "pt_PT",
            "no" or "no_no" => "nb",
            _ => normalized.Split('_', 2)[0]
        };
        index = Array.IndexOf(Languages, alias);
        return index >= 0 ? index : 0;
    }

    internal static string Render(int language, int combination)
    {
        var words = Localized[language].Value;
        if (words == null) return string.Empty;

        int prefix = combination / OrderedThemePairs;
        int pair = combination % OrderedThemePairs;
        int firstTheme = pair / (ThemeWordCount - 1);
        int secondTheme = pair % (ThemeWordCount - 1);
        if (secondTheme >= firstTheme) secondTheme++;

        string separator = Languages[language] switch
        {
            "zh" or "zh_TW" or "lzh" or "meow_zh" => string.Empty,
            "ja" or "meow_ja" => "・",
            _ => " "
        };
        // An untranslated locale uses the whole English name and its natural word spacing.
        if (ReferenceEquals(words, English.Value)) separator = " ";
        return string.Concat(words.Prefixes[prefix], separator, words.Themes[firstTheme], separator,
            words.Themes[secondTheme]);
    }

    private static Lazy<Words>[] CreateLocalizedLexicons()
    {
        var result = new Lazy<Words>[Languages.Length];
        result[0] = English;
        for (int index = 1; index < result.Length; index++)
        {
            string locale = Languages[index];
            result[index] = new Lazy<Words>(() => LoadLocalized(locale));
        }
        return result;
    }

    private static Words LoadEnglish() => Read(DataDirectory + "words.json", null);

    private static Words LoadLocalized(string locale)
    {
        var english = English.Value;
        if (english == null) return null;

        string fallbackLocale = locale switch
        {
            "lzh" => "zh_TW",
            "meow" => "en",
            "meow_zh" => "zh",
            "meow_ja" => "ja",
            _ => null
        };
        var fallback = fallbackLocale == null ? english : Localized[LanguageIndex(fallbackLocale)].Value;
        string path = $"{DataDirectory}roots_{locale}.json";
        return Godot.FileAccess.FileExists(path) ? Read(path, fallback) : fallback;
    }

    private static Words Read(string path, Words fallback)
    {
        try
        {
            using var document = JsonDocument.Parse(Godot.FileAccess.GetFileAsString(path));
            var root = document.RootElement;
            var prefixes = ReadWords(root.GetProperty("prefixes"), PrefixCount, fallback?.Prefixes, 0);
            var themes = root.GetProperty("themes");
            var themeWords = new string[ThemeWordCount];
            var themeSizes = new int[ThemeOrder.Length];
            int offset = 0;
            for (int index = 0; index < ThemeOrder.Length; index++)
            {
                var elements = themes.GetProperty(ThemeOrder[index]);
                int expected = fallback?.ThemeSizes[index] ?? elements.GetArrayLength();
                if (expected <= 0 || expected > ThemeWordCount - offset)
                    throw new JsonException("Invalid brand theme size.");
                var group = ReadWords(elements, expected, fallback?.Themes, offset);
                Array.Copy(group, 0, themeWords, offset, expected);
                themeSizes[index] = expected;
                offset += expected;
            }

            if (offset != ThemeWordCount) throw new JsonException("Invalid brand theme word count.");
            if (fallback == null && (!AreUnique(prefixes) || !AreUnique(themeWords)))
                throw new JsonException("Duplicate V1 English brand roots.");
            return new Words(prefixes, themeWords, themeSizes);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            Godot.GD.PushWarning($"Could not load brand roots at {path}. {exception.Message}");
            return fallback;
        }
    }

    private static string[] ReadWords(JsonElement elements, int expected, string[] fallback, int offset)
    {
        if (elements.GetArrayLength() != expected) throw new JsonException("Invalid brand root count.");
        var words = new string[expected];
        int index = 0;
        foreach (var element in elements.EnumerateArray())
        {
            string value = element.GetString()?.Trim();
            if (string.IsNullOrEmpty(value)) value = fallback?[offset + index];
            if (string.IsNullOrEmpty(value)) throw new JsonException("Missing V1 English brand root.");
            if (fallback == null && HasWhitespace(value))
                throw new JsonException("An English brand root contains spaces.");
            words[index++] = value;
        }
        return words;
    }

    private static bool AreUnique(string[] words) =>
        new HashSet<string>(words, StringComparer.OrdinalIgnoreCase).Count == words.Length;

    private static bool HasWhitespace(string word)
    {
        foreach (char character in word)
            if (char.IsWhiteSpace(character)) return true;
        return false;
    }
}
