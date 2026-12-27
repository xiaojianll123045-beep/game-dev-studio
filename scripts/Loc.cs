using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

/// <summary>
/// 国际化管理器 — 从 JSON 加载多语言文本
/// 用法: Loc.Tr("ui.company_list") 或 Loc.TrF("ui.money_fmt", 12345)
/// </summary>
public static class Loc
{
    // Indices are stored in settings and exposed to mods. Append new languages at the end.
    private sealed record Language(string Code, string Label, string Steam, string GodotLocale = null);
    private static readonly Language[] Languages = {
        new("zh", "简体中文", "schinese", "zh_CN"),
        new("en", "English", "english"),
        new("ru", "Русский", "russian"),
        new("zh_TW", "繁體中文", "tchinese"),
        new("es_ES", "Español (España)", "spanish"),
        // Godot 4.7 strips numeric regions. Keep es_419 for files/mods and use a Latin American engine locale.
        new("es_419", "Español (Latinoamérica)", "latam", "es_MX"),
        new("pt_PT", "Português (Portugal)", "portuguese"),
        new("pt_BR", "Português (Brasil)", "brazilian"),
        new("ko", "한국어", "koreana"),
        new("tr", "Türkçe", "turkish"),
        new("ja", "日本語", "japanese"),
        new("de", "Deutsch", "german"),
        new("fr", "Français", "french"),
        new("pl", "Polski", "polish"),
        new("it", "Italiano", "italian"),
        new("uk", "Українська", "ukrainian"),
        new("nl", "Nederlands", "dutch"),
        new("cs", "Čeština", "czech"),
        new("el", "Ελληνικά", "greek"),
        new("hu", "Magyar", "hungarian"),
        new("ro", "Română", "romanian"),
        new("ar", "العربية", "arabic"),
        new("lzh", "繁體中文（文言文）", null, "zh_TW"),
        new("meow", "Meow (English)", null, "en"),
        new("da", "Dansk", "danish"),
        new("bg", "Български", "bulgarian"),
        new("id", "Bahasa Indonesia", "indonesian"),
        new("nb", "Norsk bokmål", "norwegian"),
        new("th", "ไทย", "thai"),
        new("sv", "Svenska", "swedish"),
        new("fi", "Suomi", "finnish"),
        new("vi", "Tiếng Việt", "vietnamese"),
        new("ms", "Bahasa Melayu", "malay"),
        new("meow_zh", "猫语（中文简体）", null, "zh_CN"),
        new("meow_ja", "猫語（日本語）", null, "ja")
    };
    public static readonly string[] LangNames = Languages.Select(language => language.Code).ToArray();
    public static readonly string[] LangLabels = Languages.Select(language => language.Label).ToArray();

    private static int _currentLang;
    public static int CurrentLang
    {
        get => _currentLang;
        set
        {
            _currentLang = ResolveLanguage(value, SteamManager.GameLanguage, OS.GetLocale());
            var language = Languages[_currentLang];
            TranslationServer.SetLocale(language.GodotLocale ?? language.Code);
            if (Engine.GetMainLoop() is SceneTree tree && tree.Root is Window window)
            {
                window.SetLayoutDirection(Window.LayoutDirection.ApplicationLocale);
                UiTheme.RefreshLanguage(window);
                if (HasKey("menu.title")) window.Title = Tr("menu.title");
            }
        }
    }
    /// <summary>当前语言是否为 RTL</summary>
    public static bool IsRTL => CurrentLangCode == "ar";
    /// <summary>Source-string languages keep the authored Chinese trigger/lore text.</summary>
    internal static bool IsChineseVariant => CurrentLangCode is "zh" or "zh_TW" or "lzh" or "meow_zh";

    // Explicit resource paths work in both the editor and an exported PCK.
    private static readonly string[] LocaleSections = { "", "tutorial/", "tutorial/earnings_map/", "tutorial/manual/", "development/", "story_release/", "simulation/", "interface/", "interface/facilities/", "climate/", "climate/equipment/", "office_computers/", "opening/", "campus_construction/", "campus_presets/", "workplace/", "company_insurance/", "server_operations/", "research_portfolio/", "world_economy/", "world_map/", "world_technology/", "economy_finance/", "dm_units/", "modui/", "industry/", "achievements/", "tech_history/", "newgame_ui/", "recruitment/", "talent_levels/", "talent_hr/", "automation/", "software_line/", "monthly_inbox/", "newgame_workflow/", "research_network/", "industry_model/", "global_industry/", "market_research/", "brand_names/", "ui_dynamic/" };
    private static readonly Dictionary<string, string>[] _dicts = new Dictionary<string, string>[LangNames.Length];
    private static readonly Dictionary<string, string>[] InlineTexts = new Dictionary<string, string>[Languages.Length];

    private static readonly Dictionary<string, string> ChineseModFallback = new();

    // Only load boot strings here. Full Init resolves automatic language again after Steam connects.
    internal static void InitBoot()
    {
        int language = ResolveLanguage(GlobalSettings.Language, null, OS.GetLocale());
        void LoadInterface(int index) => LoadDictionary($"res://locales/interface/{Languages[index].Code}.json", _dicts[index] ??= new());
        LoadInterface(1);
        if (language != 1) LoadInterface(language);
        CurrentLang = language;
    }

    public static void Init()
    {
        PrepareLegacyLayouts();
        ChineseModFallback.Clear();
        System.Array.Clear(_dicts);
        System.Array.Clear(InlineTexts);
        System.Array.Clear(LocaleReady);
        _catalogActive = true;
        EnsureLocale(1);
        EnsureLocale(ResolveLanguage(GlobalSettings.Language, SteamManager.GameLanguage, OS.GetLocale()));
        GameManager.RegisterCompetitorBoardChronicle();
        CurrentLang = GlobalSettings.Language;
    }

    private static readonly bool[] LocaleReady = new bool[Languages.Length];
    private static bool _catalogActive;
    internal static bool CatalogReady => _catalogActive;

    // Resolve short interface labels once per language, not on each hover.
    internal static IEnumerable<(string English, string Local)> InterfaceLabels()
    {
        if (CurrentLang < 2 || GetDict(1) is not { } source || GetDict(CurrentLang) is not { } local) yield break;
        foreach (var (key, label) in source)
            if (label.Length is >= 2 and <= 64 && !label.Contains('{') && local.TryGetValue(key, out var value)
                && value.Length is >= 2 and <= 80 && value != label)
                yield return (label, value);
    }

    private static bool EnsureLocale(int i)
    {
        if (!_catalogActive || System.Threading.Volatile.Read(ref LocaleReady[i])) return true;
        lock (LocaleReady)
        {
            if (LocaleReady[i]) return true;
            string code = Languages[i].Code;
            var entries = new Dictionary<string, string>();
            foreach (string section in LocaleSections)
                LoadDictionary($"res://locales/{section}{code}.json", entries);
            // Preserve menu, DLC and mod overrides registered before this language was requested.
            if (_dicts[i] is { } overrides)
                foreach (var pair in overrides) entries[pair.Key] = pair.Value;
            _dicts[i] = entries;
            if (i >= 2)
            {
                InlineTexts[i] = new();
                LoadDictionary($"res://locales/inline_{code}.json", InlineTexts[i]);
            }
            System.Threading.Volatile.Write(ref LocaleReady[i], true);
        }
        return true;
    }

    private static void LoadDictionary(string path, Dictionary<string, string> target)
    {
        if (!FileAccess.FileExists(path)) return;
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null) { GD.PushError($"Cannot open {path}: {FileAccess.GetOpenError()}"); return; }
        try
        {
            using var document = JsonDocument.Parse(file.GetAsText());
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                GD.PushError($"Expected a translation dictionary in {path}");
                return;
            }
            foreach (var entry in document.RootElement.EnumerateObject())
                target[entry.Name] = entry.Value.ValueKind == JsonValueKind.String
                    ? entry.Value.GetString() : entry.Value.GetRawText();
        }
        catch (JsonException error) { GD.PushError($"Invalid translations in {path}: {error.Message}"); }
    }

    internal static int ResolveLanguage(int preference, string steamLanguage, string systemLocale)
    {
        if (IsSupported(preference)) return preference;
        int steam = Array.FindIndex(Languages, language => language.Steam != null && language.Steam.Equals(steamLanguage?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (steam >= 0) return steam;

        string tag = (systemLocale ?? "").Trim().Split('.', '@')[0].Replace('-', '_').ToLowerInvariant();
        string[] parts = tag.Split('_');
        string qualifier = parts.ElementAtOrDefault(1);
        string region = qualifier?.Length == 4 ? parts.ElementAtOrDefault(2) : qualifier;
        string code = parts[0] switch
        {
            "zh" when qualifier is "hant" or "cht" => "zh_TW",
            "zh" when qualifier is "hans" or "chs" => "zh",
            "zh" when region is "tw" or "hk" or "mo" => "zh_TW",
            "es" when region is "419" or "ar" or "bo" or "br" or "bz" or "cl" or "co" or "cr" or "cu" or "do" or "ec" or "gt" or "hn" or "mx" or "ni" or "pa" or "pe" or "pr" or "py" or "sv" or "us" or "uy" or "ve" => "es_419",
            "no" => "nb",
            "in" => "id",
            "es" => "es_ES",
            "pt" => region == "br" ? "pt_BR" : "pt_PT",
            _ => parts[0]
        };
        int index = Array.IndexOf(LangNames, code);
        return index >= 0 ? index : 1;
    }

    internal static bool IsSupported(int language) => language >= 0 && language < Languages.Length;
    internal static bool ChineseNamePools => CurrentLangCode is "zh" or "zh_TW" or "lzh" or "meow_zh";

    internal static string FormatPersonName(string given, string family) => CurrentLangCode switch
    {
        "zh" or "zh_TW" or "lzh" or "meow_zh" or "meow_ja" or "ja" or "ko" => family + given,
        "vi" or "hu" => family + " " + given,
        _ => given + " " + family
    };
    internal static bool Russian => CurrentLang == 2;
    public static string[] PreferenceLabels => LangLabels.Append(UiText("跟随 Steam / 系统", "Automatic (Steam / System)")).ToArray();
    internal static string LanguageSearchNames(int index) => Languages[index].Steam ?? Languages[index].Code;
    public static int PreferenceIndex => IsSupported(GlobalSettings.Language) ? GlobalSettings.Language : LangNames.Length;

    public static void SelectPreference(int index)
    {
        GlobalSettings.Language = IsSupported(index) ? index : -1;
        CurrentLang = GlobalSettings.Language;
    }

    // Source literals are keyed separately from mod-overridable game IDs. Never translate player input.
    internal static string Inline(string english) => Inline(CurrentLang, english);
    internal static string Inline(int language, string english) => english != null && IsSupported(language) &&
        EnsureLocale(language) && InlineTexts[language] is { } texts && texts.TryGetValue(english, out var value) ? value : english;
    // Inline source pairs have no shared localization key. Remember literal pairs for old title-keyed layouts only.
    private static readonly Dictionary<string, (string Zh, string En)> LegacyInlineTitles = new();
    internal static string UiText(string chinese, string english)
    {
        string text = CurrentLang == 0 ? chinese : Inline(english);
        if (_legacyLayoutsPending && text != null) LegacyInlineTitles[text] = (chinese, english);
        return text;
    }
    private static bool _legacyLayoutsPending;
    internal static void PrepareLegacyLayouts()
    {
        LegacyInlineTitles.Clear();
        _legacyLayoutsPending = DragPanel.WindowLayouts.Keys.Any(key => key.StartsWith("page/"));
    }
    internal static IEnumerable<string> LegacyPageTitles(string title)
    {
        yield return title;
        if (LegacyInlineTitles.TryGetValue(title, out var pair))
        {
            yield return pair.Zh;
            for (int i = 1; i < Languages.Length; i++) yield return Inline(i, pair.En);
        }
        string prefix = title.StartsWith("👤 ") ? "👤 " : "";
        string value = title.Substring(prefix.Length);
        if (GetDict(CurrentLang) is not { } dict) yield break;
        foreach (var item in dict.Where(entry => entry.Value == value))
            for (int i = 0; i < Languages.Length; i++) yield return prefix + TrForLanguage(i, item.Key);
    }
    internal static string InlineFormat(FormattableString text) => string.Format(Inline(text.Format), text.GetArguments());

    public static string Tr(string key) => TrForLanguage(CurrentLang, key);

    internal static string TrForLanguage(int language, string key)
    {
        if (GetDict(language) is { } local && local.TryGetValue(key, out var value)) return value;
        if (GetDict(1) is { } english && english.TryGetValue(key, out var source)) return Inline(language, source);
        return ChineseModFallback.GetValueOrDefault(key, key);
    }

    private static Dictionary<string, string> GetDict(int idx)
    {
        if (idx >= 0 && idx < _dicts.Length && EnsureLocale(idx) && _dicts[idx] != null) return _dicts[idx];
        return null;
    }

    public static string TrF(string key, params object[] args) => FormatForLanguage(CurrentLang, key, args);

    internal static string FormatForLanguage(int language, string key, params object[] args)
    {
        string fmt = TrForLanguage(language, key);
        try { return string.Format(fmt, args); } catch { return fmt; }
    }

    public static void SetLang(int idx)
    {
        if (idx >= 0 && idx < LangNames.Length)
            CurrentLang = idx;
    }

    /// <summary>阿拉伯语名字缩写（仅中文保留）</summary>
    public static string AbbreviateArabicName(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return fullName;
        return fullName;
    }

    /// <summary>获取显示用的名字（自动缩写阿拉伯语名字）</summary>
    public static string DisplayName(string name) => AbbreviateArabicName(name);

    /// <summary>分割多语言列表，兼容阿拉伯语逗号（، U+060C）和 ASCII 逗号</summary>
    public static string[] SplitLocaleList(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return Array.Empty<string>();
        // 将阿拉伯语逗号替换为 ASCII 逗号
        return raw.Split(new[] { ',', '،', '，', '、' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }

    public static string[] ParseModNames()
    {
        string raw = Tr("dev.mod_names");
        if (!string.IsNullOrWhiteSpace(raw))
        {
            if (raw.TrimStart().StartsWith("["))
            {
                try
                {
                    var names = JsonSerializer.Deserialize<string[]>(raw);
                    if (names is { Length: >= 6 } && names.All(name => !string.IsNullOrWhiteSpace(name))) return names;
                }
                catch (JsonException) { /* A mod may supply the legacy comma-separated form. */ }
            }
            var legacy = SplitLocaleList(raw.Trim().Trim('[', ']')).Select(name => name.Trim('"')).ToArray();
            if (legacy.Length >= 6) return legacy;
        }
        return CurrentLang == 0 ? new[] { "玩法", "视觉", "音频", "文案", "稳定", "线上" }
            : Russian ? new[] { "Игровой процесс", "Графика", "Звук", "Сюжет", "Стабильность", "Сетевые функции" }
            : new[] { "Gameplay", "Visuals", "Audio", "Story", "Stability", "Online" }.Select(Inline).ToArray();
    }

    /// <summary>当前语言代码</summary>
    public static string CurrentLangCode => Languages[CurrentLang].Code;

    /// <summary>当前语言显示名称</summary>
    public static string CurrentLangLabel => Languages[CurrentLang].Label;

    /// <summary>检查指定键是否存在</summary>
    public static bool HasKey(string key)
    {
        var dict = GetDict(CurrentLang);
        if (dict != null && dict.ContainsKey(key)) return true;
        if (CurrentLang != 1) { var enDict = GetDict(1); if (enDict != null && enDict.ContainsKey(key)) return true; }
        return ChineseModFallback.ContainsKey(key);
    }

    // ═══════════════════════ Mod 支持 ═══════════════════════

    /// <summary>外部 Mod 合并语言数据（覆盖或新增键）</summary>
    public static void MergeDictionary(string langCode, Dictionary<string, string> entries)
    {
        MergeBuiltInDictionary(langCode, entries);
        if (langCode == "zh")
            foreach (var entry in entries) ChineseModFallback[entry.Key] = entry.Value;
    }

    internal static void MergeBuiltInDictionary(string langCode, Dictionary<string, string> entries)
    {
        int idx = System.Array.IndexOf(LangNames, langCode);
        if (idx < 0) return;
        _dicts[idx] ??= new Dictionary<string, string>();
        foreach (var kv in entries) _dicts[idx][kv.Key] = kv.Value;
    }
}
