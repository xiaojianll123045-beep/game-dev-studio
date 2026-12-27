using System;
using System.Collections.Generic;
using System.Linq;

// The encyclopedia and the hover layer use the same localized articles.
internal static partial class TermEntries
{
    private delegate void Define(string zh, string en, string zhBody, string enBody,
        string zhAliases = "", string enAliases = "");

    static partial void AddTech(Define add);
    static partial void AddDevelopment(Define add);
    static partial void AddFinance(Define add);
    static partial void AddManagement(Define add);
    static partial void AddPublishing(Define add);

    internal static void Append(Dictionary<string, MechanicsCategory> articles)
    {
        string heading = Loc.Tr("encyclopedia.desc");
        bool chinese = Loc.IsChineseVariant;
        var labels = Loc.InterfaceLabels().ToLookup(pair => pair.English, pair => pair.Local, StringComparer.OrdinalIgnoreCase);
        void Add(string zh, string en, string zhBody, string enBody, string zhAliases, string enAliases)
        {
            string title = Loc.CurrentLang == 0 ? zh : Loc.Inline(en);
            if (title == en) title = labels[en].FirstOrDefault() ?? en;
            if (chinese && title == en) title = zh;
            string body = chinese ? zhBody : Loc.Inline(enBody);
            var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { en };
            aliases.UnionWith(labels[en]);
            const StringSplitOptions split = StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries;
            if (chinese)
            {
                aliases.Add(zh);
                aliases.UnionWith(zhAliases.Split('|', split));
            }
            foreach (string alias in enAliases.Split('|', split))
            {
                aliases.Add(alias);
                aliases.Add(Loc.Inline(alias));
                aliases.UnionWith(labels[alias]);
            }
            aliases.Remove(title);
            articles.TryAdd("term/" + zh, new MechanicsCategory
            {
                title = title, Aliases = aliases.ToArray(),
                sections = new() { new MechanicsSection { heading = heading, content = body } }
            });
        }

        // The wizard offers shooters in general. The existing guide covers first-person shooters.
        Add("射击", "Shooter",
            "以瞄准、射击和躲避攻击为核心的游戏类型。立项时可搭配战争、现代或科幻等题材，视角可以是第一人称或第三人称。",
            "A genre built around aiming, firing and avoiding attacks. Shooters can use first- or third-person views and settings such as war, modern life or science fiction.",
            "射击游戏", EncyclopediaManager.GenreLabel("FPS"));
        AddTech(Add);
        AddDevelopment(Add);
        AddFinance(Add);
        AddManagement(Add);
        AddPublishing(Add);
    }
}

internal static class TermLexicon
{
    internal readonly record struct Match(int Start, int Length, string Title, string Description);
    private sealed record Article(string Title, string Description);

    private sealed class Prefix
    {
        internal Dictionary<char, Prefix> Next;
        internal Article Article;
        internal bool ExactCase;
    }

    private static Prefix _root;
    private static int _version;
    private static int _entries, _aliases, _conflicts;
    internal static int Version { get { EnsureIndex(); return _version; } }
    internal static int EntryCount { get { EnsureIndex(); return _entries; } }
    internal static int AliasCount { get { EnsureIndex(); return _aliases; } }
    internal static int ConflictCount { get { EnsureIndex(); return _conflicts; } }
    internal static int Count => EntryCount + AliasCount;

    private static void EnsureIndex()
    {
        var data = EncyclopediaManager.GetData();
        if (_root != null && _version == EncyclopediaManager.Revision) return;
        _root = new();
        _entries = _aliases = _conflicts = 0;
        var aliases = new List<(string spelling, Article article)>();

        void Add(string title, string body, params string[] spellings)
        {
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(body)) return;
            var article = new Article(title, body);
            Insert(title, article, false);
            foreach (var spelling in spellings) aliases.Add((spelling, article));
        }

        foreach (var g in data.genre_guide)
        {
            // Internal IDs such as ACT and SIM are also everyday words.
            string label = EncyclopediaManager.GenreLabel(g.id);
            if (g.id == "FPS") Add(g.name, g.description);
            else if (g.id is "RPG" or "MOBA" or "MMO" or "RTS" or "SLG")
                Add(g.name, g.description, g.id, label);
            else Add(g.name, g.description, label);
        }
        foreach (var t in data.theme_guide) Add(t.name, t.description, EncyclopediaManager.ThemeLabel(t.id));
        foreach (var t in data.tech_tree)
        {
            string body = t.description;
            if (!string.IsNullOrWhiteSpace(t.effect) && t.effect != body) body += "\n" + t.effect;
            Add(t.name, body);
        }
        foreach (var category in data.mechanics.Items.Values)
        {
            if (category.sections.Count == 0) continue;
            if (category.Aliases != null)
            {
                Add(category.title, category.sections[0].content, category.Aliases);
                continue;
            }
            Add(category.title, category.sections[0].content);
            foreach (var section in category.sections) Add(section.heading, section.content);
        }
        // Never let an alias hide an actual article title.
        foreach (var (spelling, article) in aliases) Insert(spelling, article, true);
        _version = EncyclopediaManager.Revision;
    }

    private static void Insert(string spelling, Article article, bool alias)
    {
        spelling = spelling.Trim();
        if (spelling.Length < 2 && !(spelling == "팀" && Loc.CurrentLangCode == "ko" && article.Title == "팀")) return;
        var node = _root;
        foreach (char c in spelling)
        {
            char key = char.ToUpperInvariant(c);
            node.Next ??= new();
            if (!node.Next.TryGetValue(key, out var child)) node.Next[key] = child = new();
            node = child;
        }
        if (node.Article != null)
        {
            if (node.Article != article) _conflicts++;
            return;
        }
        node.Article = article;
        node.ExactCase = spelling == "Wide";
        if (alias) _aliases++; else _entries++;
    }

    // English abbreviations can touch CJK text (e.g. OS版本), but not identifiers.
    private static bool Word(char c) =>
        c == '_' || (char.IsLetterOrDigit(c) && c is not (>= '\u3040' and <= '\u30ff'
            or >= '\u3400' and <= '\u9fff' or >= '\u0e00' and <= '\u0e7f' or >= '\uac00' and <= '\ud7af'));

    // Only the Korean label 팀 (team) can match a single character, never part of a compound.
    private static bool TeamBoundary(char c) => char.IsWhiteSpace(c) || (char.IsPunctuation(c) && c != '_');

    // Leftmost longest, non-overlapping matches. Offsets refer to the original UTF-16 string.
    internal static IReadOnlyList<Match> Find(string text)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<Match>();
        EnsureIndex();
        List<Match> matches = null;
        for (int start = 0; start < text.Length; start++)
        {
            if (start > 0 && Word(text[start - 1]) && Word(text[start])) continue;
            var node = _root;
            Article best = null;
            int end = start;
            for (int i = start; i < text.Length && node.Next != null; i++)
            {
                if (!node.Next.TryGetValue(char.ToUpperInvariant(text[i]), out node)) break;
                if (node.Article == null) continue;
                if (i == start && ((start > 0 && !TeamBoundary(text[start - 1])) ||
                    (i + 1 < text.Length && !TeamBoundary(text[i + 1])))) continue;
                if (i + 1 < text.Length && Word(text[i]) && Word(text[i + 1])) continue;
                if (node.ExactCase && !text.AsSpan(start, i + 1 - start).SequenceEqual("Wide")) continue;
                best = node.Article;
                end = i + 1;
            }
            if (best == null) continue;
            matches ??= new();
            matches.Add(new Match(start, end - start, best.Title, best.Description));
            start = end - 1;
        }
        return matches is null ? Array.Empty<Match>() : matches;
    }
}
