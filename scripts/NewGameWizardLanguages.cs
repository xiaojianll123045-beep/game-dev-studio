using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

internal sealed partial class NewGameWizard
{
    private bool detailedLanguages, descending = true;
    private int filterIndex, sortIndex = 10, listPosition, factPosition;
    private string languageQuery = "";
    private Dictionary<string, NewGameLanguageCoverageRow> coverageRows;
    private static WizardChoiceText Words => WizardChoiceText.Current;
    private VBoxContainer languagePanel, languageRows, languageFacts;
    private ScrollContainer languageScroll, factScroll;
    private Label languageSelection;
    private LineEdit languageSearch;
    private OptionButton languageSort, languageFilter;
    private string inspectedLanguage;
    private LanguageOverviewUi[] languageEntries;
    private static string L(string zh, string en) => Loc.UiText(zh, en);
    private string LanguageSelectionText()
    {
        string LabelOf(string id) => LanguageName(id);
        return L("首选：", "Primary: ") + LabelOf(draft.LanguageId) + "    ·    " + L("预备：", "Reserves: ") +
            (draft.ReserveLanguageIds.Count == 0 ? "—" : string.Join(", ", draft.ReserveLanguageIds.Select(LabelOf)));
    }

    private void ShowLanguagePage()
    {
        var game = (host as NewGameWorkflow)?.Game;
        languageEntries = languages.Select(o => LanguageOverviewUi.Read(game, o)).ToArray();
        inspectedLanguage ??= draft.LanguageId;
        var coverage = host.LanguageCoverage(draft);
        coverageRows = coverage.Languages.ToDictionary(x => x.Option.Id);
        {
            languagePanel = WorkspaceUi.Stack(6);
            languagePanel.Name = "LanguageSelectionPage";
            languagePanel.SizeFlagsVertical = SizeFlags.ExpandFill;
            form.AddChild(languagePanel);
            AddCoverage(coverage);
            languagePanel.AddChild(LanguageOverviewUi.Summary(game));
            var tools = WorkspaceUi.Actions();
            languagePanel.AddChild(tools);
            languageSearch = new LineEdit { Name = "LanguageSearch", PlaceholderText = L("搜索语言或用途", "Search languages or uses"), CustomMinimumSize = new(150, 0) };
            languageSearch.Text = languageQuery; tools.AddChild(languageSearch);
            languageFilter = new OptionButton { Name = "LanguageFilter" };
            languageSort = new OptionButton { Name = "LanguageSort" };
            tools.AddChild(languageFilter); tools.AddChild(languageSort);
            foreach (var s in new[] { L("全部语言", "All languages"), L("可直接使用", "Ready"), L("已选", "Selected"), L("暂不可用", "Unavailable") }) languageFilter.AddItem(s);
            foreach (var s in new[] { L("采用企业", "Adopters"), L("名称", "Name"), L("参考年份", "Reference year"), L("运行指数", "Runtime index"), L("编译器", "Compiler"), L("开发工具", "Tools"), L("第三方库", "Libraries"), L("社区", "Community"), L("文档", "Documentation"), L("标准库", "Standard library") }) languageSort.AddItem(s);
            foreach (string label in new[] { Words.Full, Words.Partial, Words.Unsupported, Words.Complete }) languageFilter.AddItem(label);
            languageSort.AddItem(Words.Potential);
            languageFilter.Select(filterIndex); languageSort.Select(sortIndex);
            foreach (var picker in new[] { languageFilter, languageSort })
            { picker.FitToLongestItem = false; picker.ClipText = true; picker.CustomMinimumSize = new(156, 0); }
            var order = new Button { Text = descending ? "↓" : "↑", Name = "LanguageOrder", CustomMinimumSize = new(40, 0) };
            tools.AddChild(order);
            order.Pressed += () => { descending = !descending; order.Text = descending ? "↓" : "↑"; DrawLanguages(); };
            var mode = new CheckButton { Text = L("详细模式", "Detailed list"), Name = "LanguageDetailMode" };
            mode.ButtonPressed = detailedLanguages; tools.AddChild(mode);
            mode.Toggled += on => { detailedLanguages = on; DrawLanguages(); };
            languageSearch.TextChanged += value => { languageQuery = value; DrawLanguages(); };
            languageFilter.ItemSelected += i => { filterIndex = (int)i; DrawLanguages(); };
            languageSort.ItemSelected += i => { sortIndex = (int)i; DrawLanguages(); };
            var split = new BoxContainer();
            split.Resized += () => split.Vertical = split.Size.X < 580;
            languagePanel.AddChild(split);
            ScrollContainer Pane(float ratio)
            {
                var pane = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = ratio, FollowFocus = true };
                split.AddChild(pane); return pane;
            }
            languageScroll = Pane(1.25f); factScroll = Pane(1);
            languageScroll.CustomMinimumSize = factScroll.CustomMinimumSize = new(0, 350);
            languageScroll.GetVScrollBar().ValueChanged += v => listPosition = (int)v;
            factScroll.GetVScrollBar().ValueChanged += v => factPosition = (int)v;
            languageRows = WorkspaceUi.Stack(5); languageScroll.AddChild(languageRows);
            languageFacts = WorkspaceUi.Card(factScroll, WorkspaceUi.Soft);
            languagePanel.AddChild(languageSelection = WorkspaceUi.Text("", 14, WorkspaceUi.Ink));
        }
        fields["language"] = languageSearch;
        DrawLanguages();
        languageScroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, listPosition);
        factScroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, factPosition);
    }

    private void DrawLanguages()
    {
        WorkspaceUi.Clear(languageRows);
        languageSelection.TooltipText = languageSelection.Text = LanguageSelectionText();
        languageSelection.MouseFilter = MouseFilterEnum.Pass;
        string query = languageSearch.Text.Trim();
        bool Selected(string id) => draft.LanguageId == id || draft.ReserveLanguageIds.Contains(id);
        decimal? Score(LanguageOverviewUi e) => languageSort.Selected switch {
            2 => e.Year, 3 => e.Runtime, 4 => e.Eco?.Compiler, 5 => e.Eco?.DeveloperTools,
            6 => e.Eco?.ThirdPartyLibraries, 7 => e.Eco?.Community, 8 => e.Eco?.Documentation,
            9 => e.Eco?.StandardLibrary, 10 => (decimal?)coverageRows.GetValueOrDefault(e.Option.Id)?.CoveredUnits,
            _ => e.Eco?.AdoptingCompanies };
        bool Match(LanguageOverviewUi e)
        {
            var c = coverageRows.GetValueOrDefault(e.Option.Id);
            bool ready = e.Option.Reason == null && string.IsNullOrEmpty(c?.LockReason) &&
                c?.Status is null or NewGameSupport.NoTargets or NewGameSupport.Full;
            return filterIndex switch { 1 => ready, 2 => Selected(e.Option.Id), 3 => !ready,
                4 => c?.Status == NewGameSupport.Full, 5 => c?.Status == NewGameSupport.Partial,
                6 => c?.Status == NewGameSupport.Unsupported, 7 => c?.CanCompleteWithReserves == true, _ => true };
        }
        var rows = languageEntries.Where(e => ($"{e.Option.Label} {e.Publisher} {e.Kind}").Contains(query, StringComparison.OrdinalIgnoreCase) &&
            Match(e));
        rows = languageSort.Selected == 1 ? (descending ? rows.OrderByDescending(e => e.Option.Label) : rows.OrderBy(e => e.Option.Label))
            : rows.OrderBy(e => Score(e) == null).ThenBy(e => (descending ? -1 : 1) * Score(e)).ThenBy(e => e.Option.Id, StringComparer.Ordinal);
        var visible = rows.ToArray();
        if (!visible.Any(e => e.Option.Id == inspectedLanguage))
        {
            inspectedLanguage = visible.FirstOrDefault()?.Option.Id;
            factScroll.ScrollVertical = languageScroll.ScrollVertical = 0;
        }
        foreach (var e in visible)
        {
            var o = e.Option;
            var row = new HBoxContainer(); languageRows.AddChild(row);
            var reserve = new CheckBox { Name = "Reserve_" + o.Id, ButtonPressed = draft.ReserveLanguageIds.Contains(o.Id),
                Disabled = o.Id == draft.LanguageId || o.Reason != null && !draft.ReserveLanguageIds.Contains(o.Id),
                TooltipText = L("预备语言", "Reserve language") };
            row.AddChild(reserve);
            reserve.Toggled += on => SetReserve(o.Id, on);
            string label = (o.Id == draft.LanguageId ? "★ " : "") + o.Label;
            if (coverageRows.TryGetValue(o.Id, out var c)) label += "\n" + CoverageLine(c);
            if (languageSort.Selected is not (1 or 10) && Score(e) is decimal score) label += $"   ·   {score:0.#}";
            if (detailedLanguages) label += "\n" + e.Brief + (e.Publisher == null ? "" : "\n" + e.Publisher);
            if (o.Reason != null) label += "\n" + o.Reason;
            var button = WorkspaceUi.ActionButton(label, () => { inspectedLanguage = o.Id; factScroll.ScrollVertical = 0; DrawFacts(); });
            button.Name = "Inspect_" + o.Id; button.Alignment = HorizontalAlignment.Left;
            button.TooltipText = label + (detailedLanguages || e.Publisher == null ? "" : "\n" + e.Publisher);
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart; button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            button.CustomMinimumSize = new(0, detailedLanguages ? 92 : 42); row.AddChild(button);
        }
        if (languageRows.GetChildCount() == 0) languageRows.AddChild(WorkspaceUi.Text(L("没有匹配的语言", "No matching languages")));
        DrawFacts();
    }

    private void DrawFacts()
    {
        WorkspaceUi.Clear(languageFacts);
        var e = languageEntries.FirstOrDefault(x => x.Option.Id == inspectedLanguage);
        if (e == null) return;
        var o = e.Option;
        void Line(string s) => languageFacts.AddChild(WorkspaceUi.Text(s, 14));
        languageFacts.AddChild(WorkspaceUi.Text(o.Label, 21, WorkspaceUi.Ink));
        if (o.Reason != null) languageFacts.AddChild(WorkspaceUi.Text(o.Reason, 14, WorkspaceUi.Warn));
        if (coverageRows.TryGetValue(o.Id, out var row))
        {
            Line(CoverageLine(row));
            if (!string.IsNullOrWhiteSpace(row.Reason)) Line(PublicText(row.Reason));
            if (row.Status != NewGameSupport.Full || !string.IsNullOrEmpty(row.LockReason))
                languageFacts.AddChild(WorkspaceUi.ActionButton(Words.Edit + " →", OpenTargets));
        }
        var select = PrimaryButton(o);
        select.Name = "SetPrimaryLanguage"; select.Disabled = o.Id == draft.LanguageId || o.Reason != null;
        languageFacts.AddChild(select);
        Line(L("勾选左侧方框添加预备语言；首选优先，其余目标自动分配。", "Check reserves on the left. The primary takes priority; remaining targets are assigned automatically."));
        e.Draw(languageFacts);
        if (e.Eco is { } s && s.Publisher == TechAvailabilityState.PlayerCompanyId)
            Line($"{L("每月维护", "Monthly upkeep")} ¥{s.MonthlyMaintenance:N0}");
    }
}
