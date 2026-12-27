using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal static class LanguageBrowser
{
    // Also searchable in Chinese and English when a player opens settings in an unfamiliar language.
    private static readonly Dictionary<string, (string Chinese, string English)> Names = new()
    {
        ["zh"] = ("简体中文 簡體中文 简中 簡中 zh-CN zh-Hans", "Simplified Chinese"), ["zh_TW"] = ("繁體中文 繁体中文 繁中 台灣 臺灣 台湾 zh-Hant", "Traditional Chinese"),
        ["en"] = ("英语 英語", "English"), ["ru"] = ("俄语 俄語", "Russian"), ["uk"] = ("乌克兰语 烏克蘭語", "Ukrainian"),
        ["es_ES"] = ("西班牙语 西班牙語 歐洲西語 欧洲西语", "Spanish (Spain)"), ["es_419"] = ("西班牙语 西班牙語 拉美西班牙语 拉丁美洲 拉丁美洲西班牙語 拉美西语", "Spanish (Latin America)"),
        ["pt_PT"] = ("葡萄牙语 葡萄牙語 歐洲葡萄牙語 欧洲葡萄牙语", "Portuguese (Portugal)"), ["pt_BR"] = ("葡萄牙语 葡萄牙語 巴西葡萄牙語 巴西葡萄牙语", "Portuguese (Brazil)"),
        ["ko"] = ("韩语 韓語 韩国语 韓文", "Korean"), ["tr"] = ("土耳其语 土耳其語", "Turkish"), ["ja"] = ("日语 日語 日本語 日文 日本语", "Japanese"),
        ["de"] = ("德语 德語 德文", "German"), ["fr"] = ("法语 法語 法文", "French"), ["pl"] = ("波兰语 波蘭語", "Polish"), ["it"] = ("意大利语 義大利語", "Italian"),
        ["nl"] = ("荷兰语 荷蘭語", "Dutch"), ["cs"] = ("捷克语 捷克語", "Czech"), ["el"] = ("希腊语 希臘語", "Greek"), ["hu"] = ("匈牙利语 匈牙利語", "Hungarian"),
        ["ro"] = ("罗马尼亚语 羅馬尼亞語", "Romanian"), ["ar"] = ("阿拉伯语 阿拉伯語", "Arabic"), ["lzh"] = ("文言文 古文", "Classical Chinese"),
        ["meow"] = ("猫语 貓語 喵语 猫语（英语） 貓語（英語）", "Meow (English) Cat Language (English)"),
        ["meow_zh"] = ("猫语 貓語 猫语（中文简体） 貓語（簡體中文） 猫语中文 喵语", "Meow (Simplified Chinese) Cat Language (Simplified Chinese)"),
        ["meow_ja"] = ("猫语 貓語 猫語（日本語） 猫语（日语） 貓語（日語）", "Meow (Japanese) Cat Language (Japanese)"),
        ["da"] = ("丹麦语 丹麥語", "Danish"), ["bg"] = ("保加利亚语 保加利亞語", "Bulgarian"), ["id"] = ("印度尼西亚语 印尼语 印尼語 印度尼西亞語 in-ID", "Indonesian"),
        ["nb"] = ("挪威语 挪威語 书面挪威语 書面挪威語 no-NO", "Norwegian Bokmål"), ["th"] = ("泰语 泰語 泰文", "Thai"), ["sv"] = ("瑞典语 瑞典語", "Swedish"),
        ["fi"] = ("芬兰语 芬蘭語", "Finnish"), ["vi"] = ("越南语 越南語 越南文", "Vietnamese"), ["ms"] = ("马来语 馬來語 馬來文", "Malay")
    };

    private static (string Chinese, string English) SearchNames(string code) =>
        Names.TryGetValue(code, out var names) ? names : ("", code);

    internal static bool BackIfOpen(Panel panel)
    {
        if (panel.GetNodeOrNull<Control>("LanguagePage") is not { Visible: true } page) return false;
        UiEscape.Dismiss(page);
        return true;
    }

    internal static void Attach(DragPanel panel, ScrollContainer settings, Button close, Button entry, Action<int> apply)
    {
        int automatic = Loc.LangNames.Length;
        string[] labels = Loc.PreferenceLabels;
        void RefreshEntry() => entry.Text = Loc.PreferenceIndex == automatic ? $"{labels[automatic]} · {Loc.CurrentLangLabel}" : labels[Loc.PreferenceIndex];
        RefreshEntry();

        var page = WorkspaceUi.Stack(9);
        page.Name = "LanguagePage";
        page.Hide();
        panel.AddChild(page);
        page.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        page.OffsetLeft = 16;
        page.OffsetRight = -16;
        page.OffsetTop = 56;
        page.OffsetBottom = -16;

        void Back()
        {
            page.Hide();
            settings.Show();
            close.Show();
            if (entry.IsVisibleInTree()) entry.GrabFocus();
        }
        UiEscape.Bind(page, Back);
        var toolbar = new HBoxContainer();
        toolbar.AddThemeConstantOverride("separation", 10);
        page.AddChild(toolbar);
        var back = WorkspaceUi.ActionButton(Loc.Tr("ui.back"), Back);
        back.Name = "LanguageBack";
        back.CustomMinimumSize = new(0, 40);
        toolbar.AddChild(back);
        var heading = WorkspaceUi.Text(Loc.Tr("set.lang"), 20);
        heading.Name = "LanguageHeading";
        heading.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        heading.AutowrapMode = TextServer.AutowrapMode.Off;
        heading.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        heading.VerticalAlignment = VerticalAlignment.Center;
        toolbar.AddChild(heading);
        var search = new LineEdit { Name = "LanguageSearch", PlaceholderText = Loc.Tr("encyclopedia.search"),
            ClearButtonEnabled = true, CustomMinimumSize = new(0, 40) };
        var field = Theme.Panel(WorkspaceUi.Paper, new Color("b7c6c0"), 6, 1);
        field.ContentMarginLeft = field.ContentMarginRight = 12;
        search.AddThemeStyleboxOverride("normal", field);
        var focus = Theme.Panel(Colors.Transparent, WorkspaceUi.Accent, 6, 2);
        focus.DrawCenter = false;
        search.AddThemeStyleboxOverride("focus", focus);
        search.AddThemeColorOverride("font_color", WorkspaceUi.Ink);
        search.AddThemeColorOverride("caret_color", WorkspaceUi.Ink);
        search.AddThemeColorOverride("font_placeholder_color", WorkspaceUi.Muted);
        search.AddThemeColorOverride("clear_button_color", WorkspaceUi.Muted);
        search.AddThemeColorOverride("clear_button_color_pressed", WorkspaceUi.Ink);
        page.AddChild(search);
        var scroll = new ScrollContainer { Name = "LanguageScroll", FollowFocus = true,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        page.AddChild(scroll);
        var grid = new GridContainer { Name = "LanguageChoices", Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 8);
        grid.AddThemeConstantOverride("v_separation", 6);
        scroll.AddChild(grid);
        scroll.Resized += () => grid.Columns = scroll.Size.X >= 465 ? 2 : 1;
        var empty = WorkspaceUi.Text(Loc.Tr("encyclopedia.no_results"), 15, WorkspaceUi.Muted);
        empty.Name = "LanguageNoResults";
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        page.AddChild(empty);
        var choices = new List<(int Index, Button Button, string Terms)>();
        void Choose(int index)
        {
            if (!page.IsVisibleInTree()) return;
            Back();
            // The release event must finish before a language change destroys its settings host.
            Callable.From(() => {
                if (!GodotObject.IsInstanceValid(panel) || !panel.IsVisibleInTree() || panel.IsQueuedForDeletion()) return;
                apply(index);
                if (GodotObject.IsInstanceValid(entry) && entry.IsVisibleInTree()) RefreshEntry();
            }).CallDeferred();
        }
        var order = Enumerable.Range(0, automatic).OrderBy(i => SearchNames(Loc.LangNames[i]).English, StringComparer.OrdinalIgnoreCase).Prepend(automatic);
        foreach (int index in order)
        {
            string code = index == automatic ? "auto" : Loc.LangNames[index];
            var names = index == automatic ? (Chinese: "自动 自動 跟随 跟隨 系统 系統", English: "Automatic Steam System") : SearchNames(code);
            string aliases = index == automatic ? "" : Loc.LanguageSearchNames(index);
            string terms = $"{labels[index]} {names.English} {names.Chinese} {code} {code.Replace('_','-')} {aliases}";
            string caption = index == automatic ? Loc.CurrentLangLabel : code.Replace('_','-');
            var choice = WorkspaceUi.ActionButton(labels[index], () => Choose(index));
            choice.Name = "Language_" + code;
            choice.AddThemeFontSizeOverride("font_size", 15);
            choice.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
            choice.Alignment = HorizontalAlignment.Left;
            choice.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            choice.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            choice.CustomMinimumSize = new(0, 46);
            choice.TooltipText = $"{labels[index]} · {caption}";
            grid.AddChild(choice);
            choices.Add((index, choice, terms));
        }
        void Filter(string query)
        {
            string[] words = query.Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            foreach (var item in choices)
                item.Button.Visible = words.All(word => CultureInfo.InvariantCulture.CompareInfo.IndexOf(item.Terms, word,
                    CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);
            empty.Visible = choices.All(item => !item.Button.Visible);
            scroll.Visible = !empty.Visible;
            scroll.ScrollVertical = 0;
        }
        search.AccessibilityName = Loc.Tr("encyclopedia.search");
        search.TextChanged += Filter;
        search.TextSubmitted += query => {
            string exact = query.Trim().Replace('-', '_');
            var matches = choices.Where(item => item.Button.Visible).ToArray();
            foreach (var match in matches)
            {
                string code = match.Index == automatic ? "auto" : Loc.LangNames[match.Index];
                if (string.Equals(exact, code, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(query.Trim(), labels[match.Index], StringComparison.OrdinalIgnoreCase))
                {
                    Choose(match.Index);
                    return;
                }
            }
            if (matches.Length == 1) Choose(matches[0].Index);
            else if (matches.Length > 0) matches[0].Button.GrabFocus();
        };
        entry.Pressed += () => {
            int selected = Loc.PreferenceIndex;
            foreach (var item in choices)
            {
                WorkspaceUi.ButtonStyle(item.Button, primary: item.Index == selected);
                item.Button.Text = item.Index == selected ? "✓  " + labels[item.Index] : labels[item.Index];
            }
            // Keep both the automatic option and the saved choice visible when the page opens.
            int position = 0;
            foreach (var item in choices.OrderBy(item => item.Index == automatic ? 0 : item.Index == selected ? 1 : 2))
                grid.MoveChild(item.Button, position++);
            search.Clear();
            Filter("");
            settings.Hide();
            close.Hide();
            page.Show();
            search.GrabFocus();
        };
        panel.VisibilityChanged += () => { if (!panel.Visible && page.Visible && !panel.IsMinimized) Back(); };
    }
}
