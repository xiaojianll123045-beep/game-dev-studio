using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record TechChoiceRow(string Id, string Label, double Units, bool Compatible, bool Selected,
    string Detail = "", string Family = "", bool NoRewrite = false, bool Licensed = false,
    string Region = "", string Vendor = "", string Category = "", string Badge = "");

// Retain only navigation state between host redraws. Search never rebuilds the surrounding form.
internal sealed class TechChoiceList
{
    private const int PageSize = 20;
    private int offset, filter;
    private string query = "";
    private bool collapse;
    private int order, position;
    private string inspected;
    internal Action RevealBlocked { get; private set; }

    private static HBoxContainer SystemColumns(string[] values, bool heading, bool compatible = true)
    {
        string[] names = ["System", "Language", "Devices", "Share"];
        float[] ratios = [1.55f, 1.35f, 1.12f, 1f];
        var box = new HBoxContainer { Name = heading ? "WizardSystemHeader" : "WizardSystemCells",
            MouseFilter = Control.MouseFilterEnum.Ignore };
        for (int i = 0; i < values.Length; i++)
        {
            var color = heading ? WorkspaceUi.Muted : i != 1 ? WorkspaceUi.Ink : compatible ? WorkspaceUi.Accent : WorkspaceUi.Warn;
            var cell = WorkspaceUi.Text(values[i], 13, color);
            cell.Name = names[i]; cell.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            cell.SizeFlagsStretchRatio = ratios[i]; cell.VerticalAlignment = VerticalAlignment.Center;
            cell.MouseFilter = Control.MouseFilterEnum.Ignore;
            if (i >= 2) cell.HorizontalAlignment = HorizontalAlignment.Right;
            if (!heading)
            {
                cell.AutowrapMode = TextServer.AutowrapMode.Off; cell.ClipText = true;
                cell.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            }
            box.AddChild(cell);
        }
        return box;
    }

    internal LineEdit AddSystems(Container parent, IEnumerable<TechChoiceRow> rows, Action<string, bool> toggle,
        Action<string[]> replace, Func<TechChoiceRow, TechChoiceRow> describe, Func<TechChoiceRow, TechChoiceRow> metadata,
        Func<TechChoiceRow, bool> licensed, Func<IDisposable> beginPreview, Action<VBoxContainer, TechChoiceRow> draw,
        Func<float> height, Func<TechChoiceRow[], TechChoiceRow[]> resolve, double globalDevices)
    {
        const string name = "WizardSystemSearch";
        const Control.SizeFlags expand = Control.SizeFlags.ExpandFill;
        var sorted = rows.OrderByDescending(x => x.Units).ThenBy(x => x.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Id, StringComparer.Ordinal).ToArray();
        TechChoiceRow[] compatible = null;
        TechChoiceRow[] Compatible() => compatible ??= resolve(sorted).Where(x => x.Compatible).ToArray();
        var blocked = sorted.Where(x => x.Selected && !x.Compatible).ToArray();
        var tools = WorkspaceUi.Stack(4);
        parent.AddChild(tools);
        var tabs = new HBoxContainer();
        tools.AddChild(tabs);
        var group = new ButtonGroup();
        Action reset = null;
        var labels = new[] { Loc.UiText("全部", "All"), Loc.UiText("兼容", "Compatible"), Loc.UiText("已选", "Selected") };
        int[] counts = { sorted.Length, 0, sorted.Count(x => x.Selected) };
        Button selected = null;
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            var tab = WorkspaceUi.ActionButton(i == 1 ? labels[i] : $"{labels[i]} {counts[i]:N0}", () => { filter = index; reset(); });
            tab.ToggleMode = true; tab.ButtonGroup = group; tab.ButtonPressed = filter == i;
            tab.ClipText = true; tab.TooltipText = tab.Text; tab.SizeFlagsHorizontal = expand;
            tab.SizeFlagsStretchRatio = i == 0 ? .8f : 1;
            tabs.AddChild(tab); selected = tab;
        }
        var fold = new CheckBox { Text = Loc.UiText("折叠版本", "Group versions"), ButtonPressed = collapse,
            Visible = sorted.Where(x => !string.IsNullOrEmpty(x.Family)).GroupBy(x => x.Family).Any(g => g.Count() > 1) };
        global::Theme.StyleToggle(fold);
        fold.ClipText = true; fold.TooltipText = fold.Text; fold.SizeFlagsHorizontal = expand;
        tabs.AddChild(fold);
        fold.Toggled += on => { collapse = on; reset(); };
        var batch = AddBatch(tabs, sorted, ids => { position = 0; replace(ids); }, name, metadata, licensed, beginPreview, Compatible);
        batch.SizeFlagsHorizontal = expand; batch.SizeFlagsStretchRatio = 1.8f; batch.TooltipText = batch.GetItemText(0);
        var bar = new HFlowContainer(); tools.AddChild(bar);
        var filters = new HBoxContainer { SizeFlagsHorizontal = expand }; bar.AddChild(filters);
        var search = new LineEdit { Name = name, ClearButtonEnabled = true, Text = query, SizeFlagsHorizontal = expand,
            PlaceholderText = Loc.Tr("industry.tab.os") + " · " + Loc.Tr("encyclopedia.search") };
        filters.AddChild(search);
        var sort = new OptionButton { Name = "WizardSystemSort", ClipText = true, FitToLongestItem = false,
            SizeFlagsHorizontal = expand, SizeFlagsStretchRatio = .72f };
        GameManager.StyleBusinessPicker(sort);
        string units = Loc.Tr("world_dir.unit.active_devices");
        sort.AddItem(units + " ↓"); sort.AddItem(units + " ↑"); sort.AddItem(Loc.UiText("名称", "Name") + " A–Z");
        sort.AddItem(labels[2] + " · " + units + " ↓"); sort.Select(order); sort.TooltipText = sort.GetItemText(order);
        sort.ItemSelected += i => { order = (int)i; sort.TooltipText = sort.GetItemText(order); reset(); };
        filters.AddChild(sort);
        var pager = new HBoxContainer(); bar.AddChild(pager);
        var prev = new Button { Text = "‹" }; var next = new Button { Text = "›" };
        WorkspaceUi.ButtonStyle(prev); WorkspaceUi.ButtonStyle(next);
        var range = WorkspaceUi.Text("", 13); range.AutowrapMode = TextServer.AutowrapMode.Off;
        range.VerticalAlignment = VerticalAlignment.Center;
        pager.AddChild(prev); pager.AddChild(range); pager.AddChild(next);
        var alert = WorkspaceUi.ActionButton("", () => RevealBlocked?.Invoke(), caution: true);
        alert.ClipText = true; alert.Alignment = HorizontalAlignment.Left;
        tools.AddChild(alert);
        if (blocked.Length > 0)
        {
            alert.TooltipText = alert.Text = $"!  {labels[2]} × {blocked.Length}   ·   {describe(blocked[0]).Label}  →";
        }
        var split = new BoxContainer(); tools.AddChild(split);
        var directory = WorkspaceUi.Stack(2); directory.SizeFlagsStretchRatio = 1.42f; split.AddChild(directory);
        string[] headings = [Loc.Tr("industry.tab.os"), Loc.Tr("newgame.ui.language"), units,
            Loc.Tr("dm.ui.global") + " · " + Loc.Tr("ui.market_share")];
        var strip = new Control { MouseFilter = Control.MouseFilterEnum.Ignore }; directory.AddChild(strip);
        var header = SystemColumns(headings, true); strip.AddChild(header);
        var list = new ScrollContainer { Name = "WizardSystemScroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true, SizeFlagsVertical = expand }; directory.AddChild(list);
        var facts = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true, SizeFlagsHorizontal = expand }; split.AddChild(facts);
        list.GetVScrollBar().ValueChanged += value => position = (int)value;
        var body = WorkspaceUi.Stack(3); list.AddChild(body);
        var card = WorkspaceUi.Card(facts, WorkspaceUi.Soft, WorkspaceUi.Accent);
        void Fit()
        {
            split.Vertical = tools.Size.X < 630;
            float h = Math.Max(260, height() - tabs.Size.Y - bar.Size.Y - (alert.Visible ? alert.Size.Y : 0) - 12);
            directory.CustomMinimumSize = new(0, h); facts.CustomMinimumSize = new(0, split.Vertical ? 300 : h);
        }
        var displayed = new List<(Button Button, HBoxContainer Cells, string Caption)>();
        void FitSystemColumns()
        {
            bool wide = list.Size.X >= 420 && displayed.Count > 0;
            strip.Visible = wide;
            foreach (var entry in displayed)
            {
                entry.Cells.Visible = wide;
                entry.Button.Text = wide ? "" : entry.Caption;
            }
            if (!wide) return;
            // Use actual cell geometry, including checkbox, button padding, RTL and the live scrollbar.
            var first = displayed[0].Cells;
            header.Position = new(first.GlobalPosition.X - strip.GlobalPosition.X, 0);
            header.Size = new(first.Size.X, 0);
            strip.CustomMinimumSize = new(0, header.GetCombinedMinimumSize().Y);
        }
        list.Resized += FitSystemColumns; body.Resized += FitSystemColumns;
        header.MinimumSizeChanged += FitSystemColumns;
        tools.Resized += Fit; tools.Ready += Fit;
        tabs.Resized += Fit; bar.Resized += Fit; alert.VisibilityChanged += Fit;
        var delay = new Godot.Timer { OneShot = true, WaitTime = .16 }; search.AddChild(delay);
        delay.Timeout += () => reset(); search.TextSubmitted += _ => { if (!delay.IsStopped()) reset(); };
        search.TextChanged += text => { bool typing = search.HasFocus() && text.Length > 0 && Math.Abs(query.Length - text.Length) <= 1;
            query = text; if (typing) delay.Start(); else reset(); };
        var indexText = new Dictionary<string, string>(StringComparer.Ordinal);
        bool Matches(TechChoiceRow x, string term)
        {
            if (!indexText.TryGetValue(x.Id, out var text))
            {
                var r = metadata(describe(x));
                indexText[x.Id] = text = string.Join(" ", r.Label, r.Id, r.Family, r.Region, r.Vendor, r.Category, r.Detail);
            }
            return text.Contains(term, StringComparison.OrdinalIgnoreCase);
        }
        prev.Pressed += () => { offset -= PageSize; Refresh(); };
        next.Pressed += () => { offset += PageSize; Refresh(); };
        reset = () => { offset = 0; Refresh(); };
        RevealBlocked = blocked.Length == 0 ? null : () =>
        {
            filter = 2; selected.ButtonPressed = true; collapse = false; fold.SetPressedNoSignal(false);
            search.Text = query = ""; inspected = blocked[0].Id; Refresh(locate: true);
        };
        Refresh(restore: true);
        return search;

        void Refresh(bool restore = false, bool locate = false)
        {
            delay.Stop();
            using var scope = beginPreview();
            displayed.Clear();
            WorkspaceUi.Clear(body);
            string term = query.Trim();
            IEnumerable<TechChoiceRow> result = filter == 1 ? Compatible() : filter == 2 ? sorted.Where(x => x.Selected) : sorted;
            if (term.Length > 0) result = result.Where(x => Matches(x, term));
            // The input is ordered by installed base, so each family head is its largest matching version.
            var families = collapse ? result.Where(x => !string.IsNullOrEmpty(x.Family)).ToLookup(x => x.Family) : null;
            if (collapse) result = result.Where(x => string.IsNullOrEmpty(x.Family) || families[x.Family].First() == x);
            bool Selected(TechChoiceRow x) => x.Selected || collapse && families[x.Family].Any(y => y.Selected);
            var matched = (order switch {
                1 => result.OrderBy(x => x.Units),
                2 => result.OrderBy(x => x.Label, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id, StringComparer.Ordinal),
                3 => result.OrderByDescending(Selected),
                _ => result }).ToArray();
            if (locate) offset = Array.FindIndex(matched, x => x.Id == inspected) / PageSize * PageSize;
            offset = Math.Clamp(offset, 0, Math.Max(0, matched.Length - 1) / PageSize * PageSize);
            var page = resolve(matched.Skip(offset).Take(PageSize).ToArray());
            prev.Disabled = offset == 0; next.Disabled = offset + page.Length >= matched.Length;
            range.Text = $"{(page.Length == 0 ? 0 : offset + 1)}–{offset + page.Length} / {matched.Length}";
            alert.Visible = blocked.Length > 0 && (filter != 2 || term.Length > 0 || collapse || !page.Any(x => !x.Compatible));
            var focus = page.FirstOrDefault(x => x.Id == inspected) ?? page.FirstOrDefault();
            var buttons = new ButtonGroup();
            var highlight = UiTheme.Box("card", "Fieldnotes");
            highlight.BgColor = WorkspaceUi.Soft; highlight.BorderColor = WorkspaceUi.Accent;
            highlight.SetBorderWidthAll(2);
            foreach (var item in page)
            {
                var row = new HBoxContainer(); body.AddChild(row);
                var info = describe(item);
                string tip = info.Label + "\n" + info.Detail;
                var check = new CheckBox { Name = name + "Row", ButtonPressed = item.Selected, TooltipText = tip,
                    AccessibilityName = info.Label };
                check.SetMeta("target_id", item.Id); row.AddChild(check);
                check.Toggled += on => { inspected = item.Id; position = list.ScrollVertical; toggle(item.Id, on); };
                var inspect = new Button { ToggleMode = true, ButtonGroup = buttons, ButtonPressed = item == focus,
                    SizeFlagsHorizontal = expand, CustomMinimumSize = new(0, 30), TooltipText = tip, AccessibilityName = info.Label };
                inspect.SetMeta("target_id", item.Id); row.AddChild(inspect);
                WorkspaceUi.ButtonStyle(inspect); inspect.CustomMinimumSize = new(0, 30);
                inspect.AddThemeStyleboxOverride("pressed", highlight);
                inspect.AddThemeStyleboxOverride("hover_pressed", highlight);
                string versions = collapse && families[item.Family].Count() > 1
                    ? $"{Loc.Tr("world_dir.fact.version")} · {labels[2]} {families[item.Family].Count(x => x.Selected)}/{families[item.Family].Count()} · " : "";
                double fraction = globalDevices > 0 ? item.Units / globalDevices : 0;
                string share = globalDevices > 0 ? fraction.ToString(fraction < .01 ? "P2" : "P1", U01Numbers.Culture) : "—";
                string[] values = [versions + item.Label, info.Badge, item.Units.ToString("N0", U01Numbers.Culture), share];
                string caption = string.Join("\n", headings.Select((heading, i) => heading + "  " + values[i]));
                inspect.TooltipText = inspect.AccessibilityName = caption + "\n" + tip;
                inspect.AutowrapMode = TextServer.AutowrapMode.WordSmart; inspect.Alignment = HorizontalAlignment.Left;
                var cells = SystemColumns(values, false, item.Compatible); inspect.AddChild(cells);
                cells.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); cells.OffsetLeft = 6; cells.OffsetRight = -6;
                if (displayed.Count == 0) cells.Resized += FitSystemColumns;
                displayed.Add((inspect, cells, caption));
                inspect.Pressed += () => { inspect.ButtonPressed = true; Show(item); };
                if (locate && item == focus) inspect.CallDeferred(Control.MethodName.GrabFocus);
            }
            if (focus == null) body.AddChild(WorkspaceUi.Text(Loc.UiText("没有匹配项", "No matches")));
            FitSystemColumns();
            list.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, restore ? position : 0);
            Show(focus);
        }

        void Show(TechChoiceRow item)
        {
            WorkspaceUi.Clear(card); facts.ScrollVertical = 0;
            if (item == null) return;
            inspected = item.Id;
            using var scope = beginPreview();
            draw(card, describe(item));
        }
    }


    internal LineEdit Add(Container parent, IEnumerable<TechChoiceRow> rows, Action<string, bool> toggle,
        Action<string[]> replace = null, string searchName = "TechSearch",
        Action<VBoxContainer, TechChoiceRow, CheckBox> decorate = null,
        Action<VBoxContainer, TechChoiceRow[]> footer = null, bool showUnits = true,
        Func<TechChoiceRow, TechChoiceRow> describe = null, Func<TechChoiceRow, TechChoiceRow> metadata = null,
        Func<TechChoiceRow, bool> licensed = null, Func<IDisposable> beginPreview = null)
    {
        var sorted = rows.DistinctBy(r => r.Id).OrderByDescending(r => r.Units).ThenBy(r => r.Id, StringComparer.Ordinal).ToArray();
        var searchIndex = new Dictionary<string, string>(StringComparer.Ordinal);
        string SearchText(TechChoiceRow item)
        {
            if (searchIndex.TryGetValue(item.Id, out string text)) return text;
            var row = describe?.Invoke(item) ?? item;
            row = metadata?.Invoke(row) ?? row;
            return searchIndex[item.Id] = string.Join(" ", row.Label, row.Id, row.Family, row.Region, row.Vendor, row.Category, row.Detail);
        }
        var range = WorkspaceUi.Text("");
        range.AutowrapMode = TextServer.AutowrapMode.Off;
        range.VerticalAlignment = VerticalAlignment.Center;
        range.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        var body = WorkspaceUi.Stack();
        Button previous = null, next = null;
        var delay = new Godot.Timer { OneShot = true, WaitTime = .16 };
        var tabs = WorkspaceUi.Actions();
        parent.AddChild(tabs);
        var group = new ButtonGroup();
        string[] labels = { Loc.UiText("全部", "All"), Loc.UiText("兼容", "Compatible"), Loc.UiText("已选", "Selected") };
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            var tab = WorkspaceUi.ActionButton(labels[i], () => { filter = index; offset = 0; Refresh(); });
            tab.ToggleMode = true;
            tab.ButtonGroup = group;
            tab.ButtonPressed = filter == i;
            tabs.AddChild(tab);
        }
        if (sorted.Where(r => !string.IsNullOrEmpty(r.Family)).GroupBy(r => r.Family).Any(g => g.Count() > 1))
        {
            var fold = new CheckBox { Text = Loc.UiText("折叠版本", "Group versions"), ButtonPressed = collapse };
            global::Theme.StyleToggle(fold);
            tabs.AddChild(fold);
            fold.Toggled += on => { collapse = on; offset = 0; Refresh(); };
        }
        var search = new LineEdit { Name = searchName, ClearButtonEnabled = true, PlaceholderText = Loc.Tr("encyclopedia.search"), Text = query };
        parent.AddChild(search);
        if (replace != null) AddBatch(parent, sorted.Where(r => r.Compatible).ToArray(), replace, searchName, metadata, licensed, beginPreview);
        var pager = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        pager.AddThemeConstantOverride("separation", 10);
        previous = WorkspaceUi.ActionButton("‹", () => { offset -= PageSize; Refresh(); });
        next = WorkspaceUi.ActionButton("›", () => { offset += PageSize; Refresh(); });
        pager.AddChild(previous); pager.AddChild(range); pager.AddChild(next);
        parent.AddChild(pager); parent.AddChild(body);
        search.AddChild(delay);
        delay.Timeout += Refresh;
        search.TextSubmitted += _ => { if (!delay.IsStopped()) Refresh(); };
        search.TextChanged += text =>
        {
            bool typing = describe != null && search.HasFocus() && text.Length > 0 && Math.Abs(query.Length - text.Length) <= 1;
            query = text; offset = 0;
            if (typing) delay.Start(); else Refresh();
        };
        Refresh();
        return search;

        void Refresh()
        {
            delay.Stop();
            using var scope = beginPreview?.Invoke();
            WorkspaceUi.Clear(body);
            string term = query.Trim();
            var matched = filter == 0 && term.Length == 0 ? sorted : sorted.Where(r =>
                (filter == 0 || (filter == 1 ? r.Compatible : r.Selected)) &&
                (term.Length == 0 || SearchText(r).Contains(term, StringComparison.OrdinalIgnoreCase))).ToArray();
            var families = collapse ? matched.Where(r => !string.IsNullOrEmpty(r.Family)).ToLookup(r => r.Family) : null;
            if (collapse)
            {
                var heads = families.Select(g => g.OrderByDescending(r => r.Selected).ThenByDescending(r => r.Compatible).First().Id).ToHashSet();
                matched = matched.Where(r => string.IsNullOrEmpty(r.Family) || heads.Contains(r.Id)).ToArray();
            }
            offset = Math.Clamp(offset, 0, Math.Max(0, matched.Length - 1) / PageSize * PageSize);
            var page = matched.Skip(offset).Take(PageSize).Select(r => describe?.Invoke(r) ?? r).ToArray();
            previous.Disabled = offset == 0; next.Disabled = offset + page.Length >= matched.Length;
            range.Text = $"{(page.Length == 0 ? 0 : offset + 1)}–{offset + page.Length} / {matched.Length}";
            if (page.Length == 0) body.AddChild(WorkspaceUi.Text(Loc.UiText("没有匹配项", "No matches"), 13, WorkspaceUi.Muted));
            foreach (var item in page)
            {
                var row = WorkspaceUi.Stack(2);
                body.AddChild(row);
                string text = item.Label;
                if (showUnits) text += " · " + item.Units.ToString("N0", U01Numbers.Culture);
                if (collapse && families[item.Family].Count() > 1)
                    text += $" · {Loc.UiText("版本", "Versions")} {families[item.Family].Count(r => r.Selected)}/{families[item.Family].Count()}";
                var check = new CheckBox { Name = searchName + "Row", Text = text, ButtonPressed = item.Selected,
                    Disabled = !item.Compatible && !item.Selected, AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    TooltipText = item.Detail ?? "", AccessibilityDescription = item.Detail ?? "" };
                check.SetMeta("target_id", item.Id);
                global::Theme.StyleToggle(check);
                row.AddChild(check);
                if (!string.IsNullOrWhiteSpace(item.Detail)) row.AddChild(WorkspaceUi.Text(item.Detail, 13,
                    item.Selected && !item.Compatible ? WorkspaceUi.Warn : WorkspaceUi.Muted));
                check.Toggled += on => toggle(item.Id, on);
                decorate?.Invoke(row, item, check);
            }
            footer?.Invoke(body, page);
        }
    }

    private static OptionButton AddBatch(Container parent, TechChoiceRow[] available, Action<string[]> replace, string name,
        Func<TechChoiceRow, TechChoiceRow> metadata, Func<TechChoiceRow, bool> licensed, Func<IDisposable> beginPreview,
        Func<TechChoiceRow[]> resolveAvailable = null)
    {
        var picker = new OptionButton { Name = name + "Batch", FitToLongestItem = false, ClipText = true };
        GameManager.StyleBusinessPicker(picker);
        parent.AddChild(picker);
        picker.AddItem(Loc.UiText("替换选择 · 全部兼容项", "Replace selection · all compatible items"));
        var actions = new List<Func<IEnumerable<TechChoiceRow>>>();
        void Add(string label, Func<IEnumerable<TechChoiceRow>> action, bool enabled = true)
        {
            picker.AddItem(label);
            actions.Add(action);
            picker.SetItemDisabled(actions.Count, !enabled);
        }
        foreach (int n in new[] { 10, 50 }) Add(Loc.UiText("前", "Top") + " " + n, () => available.Take(n), available.Length > 0);
        double total = available.Sum(r => r.Units);
        foreach (int percent in new[] { 50, 80, 95 })
            Add(Loc.UiText("兼容存量覆盖", "Compatible installed base") + $" {percent}%", () => Prefix(available, total * percent / 100), total > 0);
        Add(Loc.UiText("免重写", "No rewrite"), () => available.Where(r => r.NoRewrite), available.Any(r => r.NoRewrite));
        // Only opening the batch picker needs the complete license and device group index.
        void CompleteMenu()
        {
            if (resolveAvailable != null)
            {
                available = resolveAvailable();
                total = available.Sum(r => r.Units);
                for (int i = 1; i <= 5; i++) picker.SetItemDisabled(i, i <= 2 ? available.Length == 0 : total <= 0);
                picker.SetItemDisabled(6, !available.Any(r => r.NoRewrite));
            }
            using var scope = beginPreview?.Invoke();
            if (metadata != null) available = available.Select(metadata).ToArray();
            bool Licensed(TechChoiceRow row) => licensed?.Invoke(row) ?? row.Licensed;
            Add(Loc.UiText("已授权", "Licensed"), () => available.Where(Licensed), available.Any(Licensed));
            void Groups(string title, Func<TechChoiceRow, string> key)
            {
                foreach (string value in available.SelectMany(r => (key(r) ?? "").Split('\n')).Where(s => s.Length > 0).Distinct().OrderBy(s => s))
                    Add(title + " · " + value, () => available.Where(r => (key(r) ?? "").Split('\n').Contains(value)));
            }
            Groups(Loc.UiText("地区", "Region"), r => r.Region);
            Groups(Loc.UiText("厂商", "Manufacturer"), r => r.Vendor);
            Groups(Loc.UiText("类别", "Category"), r => r.Category);
            Add(Loc.UiText("选中全部兼容项", "Select all compatible"), () => available, available.Length > 0);
            Add(Loc.UiText("清空选择", "Clear selection"), () => Array.Empty<TechChoiceRow>());
        }
        if (metadata == null && licensed == null) CompleteMenu();
        else
        {
            var popup = picker.GetPopup();
            void Populate()
            {
                popup.AboutToPopup -= Populate;
                CompleteMenu();
            }
            popup.AboutToPopup += Populate;
        }
        picker.ItemSelected += index =>
        {
            if (index <= 0 || picker.IsItemDisabled((int)index)) return;
            picker.Select(0);
            replace(actions[(int)index - 1]().Select(r => r.Id).ToArray());
        };
        return picker;
    }

    private static IEnumerable<TechChoiceRow> Prefix(IEnumerable<TechChoiceRow> rows, double threshold)
    {
        double sum = 0;
        foreach (var row in rows)
        {
            if (sum >= threshold) yield break;
            yield return row;
            sum += row.Units;
        }
    }
}
