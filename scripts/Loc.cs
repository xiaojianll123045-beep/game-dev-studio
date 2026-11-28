using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// 国际化管理器 — 从 JSON 加载多语言文本
/// 用法: Loc.Tr("ui.company_list") 或 Loc.TrF("ui.money_fmt", 12345)
/// </summary>
public static class Loc
{
    private static int _currentLang;
    public static int CurrentLang
    {
        get => _currentLang;
        set
        {
            _currentLang = ResolveLanguage(value, SteamManager.GameLanguage, OS.GetLocale());
            TranslationServer.SetLocale(_currentLang == 0 ? "zh_CN" : "en");
        }
    }
    /// <summary>所有支持的语言代码</summary>
    public static readonly string[] LangNames = { "zh", "en" };
    /// <summary>各语言显示名称</summary>
    public static readonly string[] LangLabels = { "简体中文", "English" };
    /// <summary>当前语言是否为 RTL</summary>
    public static bool IsRTL => false;

    private static Dictionary<string, string>[] _dicts = new Dictionary<string, string>[LangNames.Length];
    public static void Init()
    {
        for (int i = 0; i < LangNames.Length; i++)
        {
            _dicts[i] = new Dictionary<string, string>();
            string path = $"res://locales/{LangNames[i]}.json";
            if (!Godot.FileAccess.FileExists(path)) continue;
            using var f = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
            string raw = f.GetAsText();
            ParseSimpleJson(_dicts[i], raw);

            // 加载教程子文件
            string tutPath = $"res://locales/tutorial/{LangNames[i]}.json";
            if (Godot.FileAccess.FileExists(tutPath))
            {
                using var f2 = Godot.FileAccess.Open(tutPath, Godot.FileAccess.ModeFlags.Read);
                ParseSimpleJson(_dicts[i], f2.GetAsText());
            }
        }

        CurrentLang = GlobalSettings.Language;
    }

    internal static int ResolveLanguage(int preference, string steamLanguage, string systemLocale)
    {
        if (preference is 0 or 1) return preference;
        return steamLanguage?.Trim().ToLowerInvariant() switch
        {
            "schinese" => 0,
            "english" => 1,
            _ => systemLocale?.StartsWith("zh", StringComparison.OrdinalIgnoreCase) == true ? 0 : 1
        };
    }

    public static string[] PreferenceLabels => new[] { LangLabels[0], LangLabels[1],
        CurrentLang == 0 ? "跟随 Steam / 系统" : "Automatic (Steam / System)" };
    public static int PreferenceIndex => GlobalSettings.Language is 0 or 1 ? GlobalSettings.Language : 2;

    public static void SelectPreference(int index)
    {
        GlobalSettings.Language = index is 0 or 1 ? index : -1;
        CurrentLang = GlobalSettings.Language;
    }

    public static string Tr(string key)
    {
        var dict = GetDict(CurrentLang);
        if (dict != null && dict.TryGetValue(key, out string val))
            return val;
        // fallback to English (index 1) for non-English languages
        if (CurrentLang != 1)
        {
            var enDict = GetDict(1);
            if (enDict != null && enDict.TryGetValue(key, out string en))
                return en;
        }
        // fallback to Chinese
        if (CurrentLang != 0)
        {
            var zhDict = GetDict(0);
            if (zhDict != null && zhDict.TryGetValue(key, out string zh))
                return zh;
        }
        return key;
    }

    private static Dictionary<string, string> GetDict(int idx)
    {
        if (idx >= 0 && idx < _dicts.Length && _dicts[idx] != null) return _dicts[idx];
        return null;
    }

    public static string TrF(string key, params object[] args)
    {
        string fmt = Tr(key);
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
        raw = raw.Replace('،', ',');
        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries)
                  .Select(s => s.Trim()).ToArray();
    }

    public static string[] ParseModNames()
    {
        string raw = Tr("dev.mod_names");
        if (!string.IsNullOrWhiteSpace(raw) && raw.TrimStart().StartsWith("["))
        {
            try
            {
                var names = System.Text.Json.JsonSerializer.Deserialize<string[]>(raw);
                if (names is { Length: >= 6 } && names.All(name => !string.IsNullOrWhiteSpace(name))) return names;
            }
            catch (System.Text.Json.JsonException) { /* A mod may supply the legacy comma-separated form. */ }
            var legacy = SplitLocaleList(raw.Trim().Trim('[', ']')).Select(name => name.Trim('"')).ToArray();
            if (legacy.Length >= 6) return legacy;
        }
        return CurrentLang == 0 ? new[] { "玩法", "视觉", "音频", "文案", "稳定", "线上" }
            : new[] { "Gameplay", "Visuals", "Audio", "Story", "Stability", "Online" };
    }

    private static string DecodeUnicodeEscapes(string s)
    {
        if (string.IsNullOrEmpty(s) || !s.Contains("\\u")) return s;
        return System.Text.RegularExpressions.Regex.Replace(s, @"\\u([0-9a-fA-F]{4})",
            m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
    }

    private static void ParseSimpleJson(Dictionary<string, string> dict, string raw)
    {
        int i = 0;
        while (i < raw.Length)
        {
            // skip to "
            while (i < raw.Length && raw[i] != '"') i++;
            if (i >= raw.Length) break;
            i++; // skip "
            int keyStart = i;
            while (i < raw.Length && raw[i] != '"') i++;
            string key = raw.Substring(keyStart, i - keyStart);
            i++; // skip "
            // skip to :
            while (i < raw.Length && raw[i] != ':') i++;
            i++; // skip :
            // skip whitespace
            while (i < raw.Length && (raw[i] == ' ' || raw[i] == '\r' || raw[i] == '\n' || raw[i] == '\t')) i++;
            if (i >= raw.Length) break;
            if (raw[i] == '"')
            {
                i++; // skip "
                int valStart = i;
                while (i < raw.Length)
                {
                    if (raw[i] == '\\')
                    {
                        i++; // skip backslash
                        if (i < raw.Length && raw[i] == 'u') { i += 5; continue; } // skip \uXXXX
                        i++; // skip escaped char like \", \n, \\
                        continue;
                    }
                    if (raw[i] == '"') break;
                    i++;
                }
                string val = raw.Substring(valStart, i - valStart)
                    .Replace("\\n", "\n").Replace("\\\"", "\"").Replace("\\t", "\t").Replace("\\r", "\r").Replace("\\\\", "\\");
                val = DecodeUnicodeEscapes(val);
                dict[key] = val;
                i++; // skip "
            }
            else if (raw[i] == '[')
            {
                // JSON array value: read until ]
                int arrStart = i;
                i++; // skip [
                int depth = 1;
                while (i < raw.Length && depth > 0)
                {
                    if (raw[i] == '[') depth++;
                    else if (raw[i] == ']') depth--;
                    if (raw[i] == '"') { i++; while (i < raw.Length && raw[i] != '"') { if (raw[i] == '\\') i++; i++; } }
                    i++;
                }
                string arrVal = raw.Substring(arrStart, i - arrStart);
                dict[key] = arrVal;
            }
            // skip to next
            while (i < raw.Length && raw[i] != ',' && raw[i] != '}') i++;
            if (i < raw.Length && raw[i] == ',') i++;
        }
    }

    /// <summary>当前语言代码</summary>
    public static string CurrentLangCode => CurrentLang >= 0 && CurrentLang < LangNames.Length ? LangNames[CurrentLang] : "en";

    /// <summary>当前语言显示名称</summary>
    public static string CurrentLangLabel => CurrentLang >= 0 && CurrentLang < LangLabels.Length ? LangLabels[CurrentLang] : "English";

    /// <summary>检查指定键是否存在</summary>
    public static bool HasKey(string key)
    {
        var dict = GetDict(CurrentLang);
        if (dict != null && dict.ContainsKey(key)) return true;
        if (CurrentLang != 1) { var enDict = GetDict(1); if (enDict != null && enDict.ContainsKey(key)) return true; }
        if (CurrentLang != 0) { var zhDict = GetDict(0); if (zhDict != null && zhDict.ContainsKey(key)) return true; }
        return false;
    }

    // ═══════════════════════ Mod 支持 ═══════════════════════

    /// <summary>外部 Mod 合并语言数据（覆盖或新增键）</summary>
    public static void MergeDictionary(string langCode, Dictionary<string, string> entries)
    {
        int idx = System.Array.IndexOf(LangNames, langCode);
        if (idx < 0) return;
        _dicts[idx] ??= new Dictionary<string, string>();
        foreach (var kv in entries) _dicts[idx][kv.Key] = kv.Value;
    }
}
