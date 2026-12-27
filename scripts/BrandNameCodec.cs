using System;
using System.Globalization;

internal enum BrandNameMode
{
    Original,
    Translated,
    OriginalFirst,
    TranslationFirst
}

internal readonly record struct BrandLogoParameters(int Shape, int Mark, int Pattern,
    uint BackgroundRgb, uint ForegroundRgb, uint AccentRgb);

internal static class BrandNameCodec
{
    // Saved identity: two version bits, six source language bits and a 24-bit combination.
    // V1 language codes, combination order and word lists are part of the save format.
    private const int Version = 1;
    private const int VersionShift = 30;
    private const int LocaleShift = 24;
    private const int CombinationMask = (1 << LocaleShift) - 1;
    private const int LocaleMask = (1 << (VersionShift - LocaleShift)) - 1;
    private const CompareOptions SearchOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace |
        CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreSymbols;

    private static readonly (uint Background, uint Foreground, uint Accent)[] LogoPalettes =
    {
        (0x25445E, 0xFFFFFF, 0x83D0E0),
        (0x214E3F, 0xFFFFFF, 0xA9D883),
        (0x61313D, 0xFFFFFF, 0xF4B799),
        (0x463862, 0xFFFFFF, 0xCDB7F7),
        (0x713F23, 0xFFFFFF, 0xF9D177),
        (0x394259, 0xFFFFFF, 0xCED4E2),
        (0x245555, 0xFFFFFF, 0xA4E5CC),
        (0x424B28, 0xFFFFFF, 0xDCE694)
    };

    internal static int Generate(string stableCompanyKey, string originalLocale, int worldSeed = 0)
        => Generate(stableCompanyKey, originalLocale, worldSeed, null);

    internal static int Generate(string stableCompanyKey, string originalLocale, int worldSeed,
        Func<int, bool> isCombinationUsed)
    {
        if (string.IsNullOrWhiteSpace(stableCompanyKey)) return 0;
        int language = BrandLexicon.LanguageIndex(originalLocale);
        int combination = (int)(StableHash(stableCompanyKey, worldSeed) % BrandLexicon.CombinationCount);
        int header = (Version << VersionShift) | (language << LocaleShift);
        for (int attempt = 0; attempt < BrandLexicon.CombinationCount; attempt++)
        {
            if (isCombinationUsed == null || !isCombinationUsed(combination)) return header | combination;
            if (++combination == BrandLexicon.CombinationCount) combination = 0;
        }
        return 0;
    }

    internal static int CombinationIndex(int code) => TryDecode(code, out _, out int combination) ? combination : -1;

    internal static string Original(int code) => TryDecode(code, out int language, out int combination)
        ? BrandLexicon.Render(language, combination) : string.Empty;

    internal static string Translated(int code, string locale) => TryDecode(code, out _, out int combination)
        ? BrandLexicon.Render(BrandLexicon.LanguageIndex(locale), combination) : string.Empty;

    internal static string Display(int code, string locale, BrandNameMode mode, string fallback = "")
    {
        if (!TryDecode(code, out int language, out int combination)) return fallback ?? string.Empty;
        if (mode == BrandNameMode.Original)
        {
            string name = BrandLexicon.Render(language, combination);
            return name.Length == 0 ? fallback ?? string.Empty : name;
        }

        int translatedLanguage = BrandLexicon.LanguageIndex(locale);
        string translated = BrandLexicon.Render(translatedLanguage, combination);
        if (translated.Length == 0) return fallback ?? string.Empty;
        if (mode == BrandNameMode.Translated || translatedLanguage == language) return translated;

        string original = BrandLexicon.Render(language, combination);
        if (string.Equals(original, translated, StringComparison.Ordinal)) return original;
        return mode switch
        {
            BrandNameMode.OriginalFirst => $"{original} ({translated})",
            BrandNameMode.TranslationFirst => $"{translated} ({original})",
            _ => original
        };
    }

    internal static bool Matches(int code, string locale, string query, string fallback = "")
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        query = query.Trim();
        var comparer = CultureInfo.InvariantCulture.CompareInfo;
        var options = comparer.Compare(query, string.Empty, SearchOptions) == 0
            ? CompareOptions.OrdinalIgnoreCase : SearchOptions;
        if (Contains(fallback, query, comparer, options)) return true;
        if (!TryDecode(code, out int language, out int combination)) return false;

        int translatedLanguage = BrandLexicon.LanguageIndex(locale);
        return Contains(BrandLexicon.Render(language, combination), query, comparer, options) ||
            (translatedLanguage != language &&
                Contains(BrandLexicon.Render(translatedLanguage, combination), query, comparer, options));
    }

    internal static BrandLogoParameters Logo(int code) => Logo(code, null);

    internal static BrandLogoParameters Logo(int code, string fallbackKey)
    {
        if (TryDecode(code, out _, out _)) return LogoFromHash(Mix((uint)code));
        if (!string.IsNullOrWhiteSpace(fallbackKey)) return LogoFromHash(StableHash(fallbackKey, 0));
        var palette = LogoPalettes[5];
        return new BrandLogoParameters(0, 0, 0, palette.Background, palette.Foreground, palette.Accent);
    }

    private static BrandLogoParameters LogoFromHash(ulong hash)
    {
        var palette = LogoPalettes[(int)((hash >> 16) % (uint)LogoPalettes.Length)];
        return new BrandLogoParameters((int)((hash & 0xff) % 6), (int)((hash >> 8) & 7),
            (int)((hash >> 12) & 3), palette.Background, palette.Foreground, palette.Accent);
    }

    private static bool TryDecode(int code, out int language, out int combination)
    {
        language = (code >> LocaleShift) & LocaleMask;
        combination = code & CombinationMask;
        return ((uint)code >> VersionShift) == Version && language < BrandLexicon.LanguageCount &&
            combination < BrandLexicon.CombinationCount;
    }

    private static bool Contains(string name, string query, CompareInfo comparer, CompareOptions options) =>
        !string.IsNullOrWhiteSpace(name) && comparer.IndexOf(name, query, options) >= 0;

    private static ulong StableHash(string key, int worldSeed)
    {
        // Hash UTF-16 code units directly so normal rendering never needs a temporary byte buffer.
        const ulong offset = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        ulong hash = offset;
        unchecked
        {
            foreach (char codeUnit in key) hash = (hash ^ codeUnit) * prime;
            return Mix((hash ^ (uint)worldSeed) * prime);
        }
    }

    private static ulong Mix(ulong bits)
    {
        unchecked
        {
            bits = (bits ^ (bits >> 30)) * 0xbf58476d1ce4e5b9UL;
            bits = (bits ^ (bits >> 27)) * 0x94d049bb133111ebUL;
            return bits ^ (bits >> 31);
        }
    }
}
