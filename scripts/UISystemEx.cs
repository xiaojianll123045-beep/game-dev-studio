using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class UISystemEx : Node
{
    private GameManager _gm => Services.GameManager;
    private DragPanel _encyWindow;

    private Action<string> _selectManualTopic;
    public void ShowEncyclopedia() => OpenReference(null);
    internal void ShowPlayerManual(string topic = "staff") => OpenReference(topic);

    private void OpenReference(string requestedTopic)
    {
        if (IsInstanceValid(_encyWindow) && !_encyWindow.IsQueuedForDeletion())
        {
            _gm.RaiseManagementPanel(_encyWindow);
            if (requestedTopic != null) _selectManualTopic?.Invoke(requestedTopic);
            return;
        }
        var encyclopedia = _gm.GetNodeOrNull<EncyclopediaManager>("EncyclopediaManager");
        if (encyclopedia == null) return;

        var panel = _gm.MakeWorkspaceWindow(Loc.Tr("encyclopedia.title"), new(960, 590), new(480, 385));
        _encyWindow = panel;
        panel.TreeExiting += () => { if (_encyWindow == panel) { _encyWindow = null; _selectManualTopic = null; } };
        var layout = WorkspaceUi.Body(panel);
        _gm.RegisterLesson(panel, "manual", "page.manual");
        var searchBox = new LineEdit { Name = "EncyclopediaSearch", PlaceholderText = Loc.Tr("manual.search"), ClearButtonEnabled = true };
        GameManager.StyleBusinessInput(searchBox);
        layout.AddChild(searchBox);
        var categoryBar = WorkspaceUi.Actions();
        layout.AddChild(categoryBar);
        var compactIndex = new OptionButton { Name = "EncyclopediaCompactIndex", FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        GameManager.StyleBusinessPicker(compactIndex);
        layout.AddChild(compactIndex);

        var columns = new BoxContainer { Name = "EncyclopediaColumns", SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 12);
        layout.AddChild(columns);
        var navigation = WorkspaceUi.Card(columns, WorkspaceUi.Soft);
        var listPanel = (PanelContainer)navigation.GetParent();
        listPanel.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        listPanel.CustomMinimumSize = new(248, 0);
        var indexHeading = WorkspaceUi.Text(Loc.Tr("workui.wiki.directory"), 14, WorkspaceUi.Accent);
        navigation.AddChild(indexHeading);
        var leftList = new ItemList { Name = "EncyclopediaIndex", SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SelectMode = ItemList.SelectModeEnum.Single };
        leftList.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        leftList.AddThemeStyleboxOverride("selected", Theme.Panel(new Color("d1e3d9"), null, 5));
        leftList.AddThemeStyleboxOverride("selected_focus", Theme.Panel(new Color("c0e0d1"), null, 5));
        leftList.AddThemeStyleboxOverride("hovered", Theme.Panel(new Color("dce8de"), null, 5));
        leftList.AddThemeStyleboxOverride("hovered_selected", Theme.Panel(new Color("c0e0d1"), null, 5));
        leftList.AddThemeColorOverride("font_color", WorkspaceUi.Ink);
        leftList.AddThemeColorOverride("font_hovered_color", WorkspaceUi.Ink);
        leftList.AddThemeColorOverride("font_selected_color", WorkspaceUi.Ink);
        leftList.AddThemeFontSizeOverride("font_size", 14);
        leftList.AddThemeConstantOverride("v_separation", 10);
        navigation.AddChild(leftList);

        var article = WorkspaceUi.Card(columns);
        ((Control)article.GetParent()).SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        var breadcrumb = WorkspaceUi.Text("", 13, WorkspaceUi.Accent);
        article.AddChild(breadcrumb);
        var rightTitle = WorkspaceUi.Text("", 23);
        article.AddChild(rightTitle);
        article.AddChild(new HSeparator());
        var font = UiTheme.Body;
        var rightContent = new RichTextLabel { Name = "EncyclopediaArticle", BbcodeEnabled = true, ScrollActive = true,
            SelectionEnabled = true, AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        rightContent.AddThemeFontOverride("normal_font", font);
        rightContent.AddThemeFontOverride("bold_font", UiTheme.Current.GetFont("bold_font", "RichTextLabel"));
        rightContent.AddThemeFontSizeOverride("normal_font_size", 16);
        rightContent.AddThemeFontSizeOverride("bold_font_size", 17);
        rightContent.AddThemeConstantOverride("line_separation", 7);
        rightContent.AddThemeColorOverride("default_color", WorkspaceUi.Ink);
        article.AddChild(rightContent);

        var manual = _gm.PlayerManualTopics().ToDictionary(topic => topic.Id);
        ManualTopic currentTopic = null;
        var openFeature = WorkspaceUi.ActionButton("", () => currentTopic?.Open?.Invoke(), primary: true);
        openFeature.Name = "ManualOpenFeature";
        openFeature.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        article.AddChild(openFeature);

        void Reflow()
        {
            bool narrow = panel.Size.X < 690;
            columns.Vertical = narrow;
            listPanel.Visible = !narrow;
            compactIndex.Visible = narrow;
            breadcrumb.Visible = !narrow;
        }
        panel.Resized += Reflow;
        Reflow();

        var categories = new[] { "manual", "mechanics", "genre", "theme", "tech", "talent_credit" };
        string category = "manual";
        var tabs = new Dictionary<string, Button>();
        var lastRead = new Dictionary<string, string>();
        var entries = new List<(string kind, string id, string title)>();
        string separator = Loc.CurrentLang == 0 ? "、" : ", ";
        foreach (string key in categories)
        {
            var tab = WorkspaceUi.ActionButton(Loc.Tr("workui.wiki.tab_" + key), () =>
            {
                category = key;
                searchBox.Text = "";
                Populate("");
            });
            tabs.Add(key, tab);
            categoryBar.AddChild(tab);
        }

        void OpenEntry(int index)
        {
            if (index < 0 || index >= entries.Count) return;
            var entry = entries[index];
            compactIndex.Select(index);
            leftList.Select(index);
            lastRead[entry.kind] = entry.id;
            breadcrumb.Text = Loc.Tr("encyclopedia." + entry.kind) + (entry.kind == "mechanics" ? "" : $"   ·   {entry.id}");
            currentTopic = entry.kind == "manual" ? manual[entry.id] : null;
            openFeature.Visible = currentTopic != null;
            switch (entry.kind)
            {
                case "manual":
                    var topic = currentTopic;
                    rightTitle.Text = topic.Title;
                    breadcrumb.Text = Loc.Tr("encyclopedia.manual");
                    var steps = string.Join("\n", topic.Steps.Select((step, n) => $"{n + 1}. {step}"));
                    rightContent.Text = $"[color=#176b5e][b]{Loc.Tr("manual.purpose")}[/b][/color]\n{topic.Purpose}\n\n" +
                        $"[color=#176b5e][b]{Loc.Tr("manual.steps")}[/b][/color]\n{steps}\n\n" +
                        $"[color=#176b5e][b]{Loc.Tr("manual.note")}[/b][/color]\n{topic.Note}";
                    openFeature.Text = topic.ActionLabel;
                    openFeature.Disabled = topic.Open == null;
                    break;
                case "genre": ShowGenreDetail(entry.id); break;
                case "theme": ShowThemeDetail(entry.id); break;
                case "tech": ShowTechDetail(entry.id); break;
                case "mechanics": ShowMechanicsDetail(entry.id); break;
                case "talent_credit":
                    var credit = _gm.TalentCareerCredits().FirstOrDefault(c => c.Id == entry.id);
                    if (credit != null) {
                        breadcrumb.Text = Loc.Tr("encyclopedia.talent_credit");
                        rightTitle.Text = encyclopedia.GetTechInfo(credit.Names[0])?.name ?? credit.Names[0];
                        rightContent.Clear();
                        rightContent.AddText(Loc.TrF("talent_hr.leader_credit", credit.Names[1]));
                    }
                    break;
            }
            rightContent.ScrollToLine(0);
        }

        void Populate(string query)
        {
            bool searching = !string.IsNullOrWhiteSpace(query);
            foreach (var (key, button) in tabs) WorkspaceUi.ButtonStyle(button, primary: !searching && key == category);
            entries.Clear();
            leftList.Clear();
            compactIndex.Clear();
            if (searching)
            {
                query = query.Trim();
                var results = encyclopedia.Search(query).Concat(manual.Values.Where(topic => topic.Matches(query))
                    .Select(topic => (type: "manual", id: topic.Id, name: topic.Title))).Concat(CreditEntries(query)).OrderBy(result =>
                    result.id.Equals(query, StringComparison.OrdinalIgnoreCase) || result.name.Equals(query, StringComparison.OrdinalIgnoreCase) ? 0 :
                    result.name.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 1 : 2);
                foreach (var result in results)
                    entries.Add((result.type, result.id, $"{result.name} · {Loc.Tr("encyclopedia." + result.type)}"));
                indexHeading.Text = Loc.TrF("workui.wiki.results", entries.Count);
            }
            else
            {
                switch (category)
                {
                    case "manual": entries.AddRange(manual.Values.Select(topic => (category, topic.Id, topic.Title))); break;
                    case "genre": entries.AddRange(encyclopedia.GetAllGenres().Select(item => (category, item.id, item.name))); break;
                    case "theme": entries.AddRange(encyclopedia.GetAllThemes().Select(item => (category, item.id, item.name))); break;
                    case "tech":
                        entries.AddRange(encyclopedia.GetAllTech().OrderBy(item => encyclopedia.GetBranchName(item.branch)).ThenBy(item => item.level)
                            .Select(item => (category, item.id, $"{item.name} · {encyclopedia.GetBranchName(item.branch)}")));
                        break;
                    case "talent_credit": entries.AddRange(CreditEntries().Select(item => (item.type, item.id, item.name))); break;
                    case "mechanics":
                        if (encyclopedia.GetMechanics()?.Items is { } mechanics)
                            entries.AddRange(mechanics.Select(item => (category, item.Key, item.Value.title)));
                        break;
                }
                indexHeading.Text = Loc.TrF("workui.wiki.entries", entries.Count);
            }
            foreach (var entry in entries)
            {
                leftList.SetItemTooltip(leftList.AddItem(entry.title), entry.title);
                compactIndex.AddItem(entry.title);
            }
            compactIndex.Disabled = entries.Count == 0;
            if (entries.Count == 0)
            {
                currentTopic = null;
                openFeature.Hide();
                compactIndex.AddItem(Loc.Tr("encyclopedia.no_results"));
                compactIndex.Select(0);
                breadcrumb.Text = Loc.Tr("workui.wiki.directory");
                rightTitle.Text = Loc.Tr("encyclopedia.no_results");
                rightContent.Text = Loc.Tr("workui.wiki.empty");
                return;
            }
            int selection = searching ? 0 : entries.FindIndex(entry => entry.id == lastRead.GetValueOrDefault(category));
            selection = Math.Max(0, selection);
            leftList.Select(selection);
            leftList.EnsureCurrentIsVisible();
            OpenEntry(selection);
        }

        IEnumerable<(string type, string id, string name)> CreditEntries(string query = "") => _gm.TalentCareerCredits()
            .Reverse().Select(credit => (credit.Id, Name: (encyclopedia.GetTechInfo(credit.Names[0])?.name ?? credit.Names[0]) + " · " + credit.Names[1]))
            .Where(entry => entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(entry => ("talent_credit", entry.Id, entry.Name));

        searchBox.TextChanged += Populate;
        searchBox.TextSubmitted += _ =>
        {
            if (entries.Count > 0) (compactIndex.Visible ? (Control)compactIndex : leftList).GrabFocus();
        };
        compactIndex.ItemSelected += index => OpenEntry((int)index);
        leftList.ItemSelected += index => OpenEntry((int)index);
        _selectManualTopic = id => {
            category = "manual";
            lastRead[category] = id;
            searchBox.Text = "";
            Populate("");
        };
        if (requestedTopic != null) _selectManualTopic(requestedTopic);
        else Populate("");

        void ShowGenreDetail(string genreId)
        {
            var info = encyclopedia.GetGenreInfo(genreId);
            if (info == null) return;
            rightTitle.Text = info.name;
            string text = "";
            text += "[color=#176b5e][b]" + Loc.Tr("encyclopedia.desc") + "[/b][/color]\n" + info.description + "\n\n";
            if (info.base_score_bonus != 0)
                text += "[color=#176b5e][b]" + Loc.Tr("encyclopedia.score_bonus") + "[/b][/color] +" + info.base_score_bonus + "\n\n";
            if (info.compatible_themes.Count > 0)
            {
                var themes = info.compatible_themes.Select(id => encyclopedia.GetThemeInfo(id)?.name ?? id);
                text += "[color=#176b5e][b]" + Loc.Tr("encyclopedia.compat_themes") + "[/b][/color]\n" + string.Join(separator, themes) + "\n\n";
            }
            text += "[color=#176b5e][b]" + Loc.Tr("encyclopedia.tips") + "[/b][/color]\n" + info.tips;
            rightContent.Text = text;
        }

        void ShowThemeDetail(string themeId)
        {
            var info = encyclopedia.GetThemeInfo(themeId);
            if (info == null) return;
            rightTitle.Text = info.name;
            string text = "";
            text += "[color=#176b5e][b]" + Loc.Tr("encyclopedia.desc") + "[/b][/color]\n" + info.description + "\n\n";
            if (info.compatible_genres.Count > 0)
            {
                var genres = info.compatible_genres.Select(id => encyclopedia.GetGenreInfo(id)?.name ?? id);
                text += "[color=#176b5e][b]" + Loc.Tr("encyclopedia.compat_genres") + "[/b][/color]\n" + string.Join(separator, genres);
            }
            rightContent.Text = text;
        }

        void ShowTechDetail(string techId)
        {
            var info = encyclopedia.GetTechInfo(techId);
            if (info == null) return;
            rightTitle.Text = info.name;
            string text = "";
            text += "[color=#176b5e][b]" + Loc.Tr("encyclopedia.branch") + "[/b][/color] " + encyclopedia.GetBranchName(info.branch) + "\n";
            text += "[color=#176b5e][b]" + Loc.Tr("encyclopedia.tech_tier") + "[/b][/color] " + info.level + "\n";
            if (!string.IsNullOrEmpty(info.prerequisites))
            {
                var names = info.prerequisites.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(id => encyclopedia.GetTechInfo(id)?.name ?? id);
                text += "[color=#176b5e][b]" + Loc.Tr("encyclopedia.prereq") + "[/b][/color] " + string.Join(separator, names) + "\n";
            }
            text += "\n[color=#176b5e][b]" + GameManager.TeamResearchLabel + "[/b][/color]\n" + Loc.Tr("research_portfolio.heading") + "\n";
            text += "\n[color=#176b5e][b]" + Loc.Tr("encyclopedia.desc") + "[/b][/color]\n" + info.description + "\n\n";
            text += "[color=#176b5e][b]" + Loc.Tr("encyclopedia.effect") + "[/b][/color]\n" + info.effect;
            rightContent.Text = text;
            foreach (var credit in _gm.TalentTechnologyCredits(techId))
            {
                rightContent.Newline();
                rightContent.AddText(Loc.TrF("talent_hr.leader_credit", credit.Names[1]));
            }
        }

        void ShowMechanicsDetail(string mechId)
        {
            var mech = encyclopedia.GetMechanics();
            if (mech?.Items == null) return;
            if (!mech.Items.TryGetValue(mechId, out var cat)) return;
            rightTitle.Text = cat.title;
            string text = "";
            foreach (var sec in cat.sections)
            {
                text += "[color=#176b5e][font_size=17]" + sec.heading + "[/font_size][/color]\n" + sec.content + "\n\n";
            }
            rightContent.Text = text;
        }


    }
}

public static class GameSettingsEx
{
    public static bool AmbientEnabled { get; set; } = true;
    public static int NgPlusLevel { get; set; }
}
