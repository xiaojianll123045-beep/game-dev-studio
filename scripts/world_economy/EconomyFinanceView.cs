using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using WorldEconomy;

public partial class GameManager
{
    private const string FinanceLocale = "economy_finance.";
    private sealed record FinanceMetric(string TitleKey, string Category, string Unit, Func<PublishedFinanceRegion, decimal?> Read, int Digits);

    // Array indices are stable picker IDs. Symbol units are independent of the display language.
    private static readonly FinanceMetric[] FinanceMetrics = [
        new(FinanceLocale + "leading", "macro", "0–1", r => r.PublishedLeadingIndex, 3),
        new("macro.final_spending", "macro", "¥", r => r.RealOutput, 2),
        new("macro.inflation", "macro", "%", r => r.Inflation, 2),
        new(FinanceLocale + "debt", "credit", "¥", r => r.Debt, 2),
        new(FinanceLocale + "games_sold", "products", FinanceLocale + "copies", r => r.GamesSold, 0),
        new(FinanceLocale + "chip_lead", "semiconductors", "ui.month_unit", r => r.ChipLeadMonths, 2),
        new(FinanceLocale + "electricity_price", "factors", "¥/kWh", r => r.ElectricityPrice, 4),
        new(FinanceLocale + "vacancy", "factors", "%", r => r.Vacancy, 2),
        new(FinanceLocale + "chip_imports", "trade", FinanceLocale + "chips", r => r.ImportedChips, 0),
        new(FinanceLocale + "growth", "macro", "%", r => r.Growth, 2),
        new(FinanceLocale + "fab_capacity", "semiconductors", FinanceLocale + "units", r => r.FabCapacity, 0),
        new(FinanceLocale + "fab_utilization", "semiconductors", "%", r => r.FabUtilization, 2),
        new(FinanceLocale + "fab_made", "semiconductors", FinanceLocale + "units", r => r.FabMade, 0)
    ];

    private static string FinanceText(string key) => Loc.Tr(FinanceLocale + key);
    private static string FinanceArea(Area area) => area == Area.EM ? Loc.Tr("opening.area.EM") : EconomicRegionCatalog.Label(area.ToString());
    private static string FinanceDate(int year, int month) =>
        FormattableString.Invariant($"{year + (month - 1) / 12:D4}-{(month - 1) % 12 + 1:D2}");

    private void AddEconomyFinanceEntry(ScrollContainer scroll, Container parent)
    {
        var open = WorkspaceUi.ActionButton(FinanceText("title"), OpenEconomyFinanceDesk);
        open.Name = "OpenEconomyWorldDesk";
        parent.AddChild(open);
        BindFinanceKeys(scroll, open);
    }

    private void BindFinanceKeys(ScrollContainer scroll, Control first)
    {
        var window = scroll.GetParent<DragPanel>();
        window.AddChild(new EconomyFinanceView { First = first, Scroll = scroll,
            Active = () => !window.IsMinimized && IsTopManagementPanel(window) && CanUseDeskWindows && !ReadingPageTutorial });
    }

    private static OptionButton FinancePicker(Container filters, string name, string key)
    {
        var field = WorkspaceUi.Stack(UiTheme.Metric("gap_tight"));
        filters.AddChild(field);
        string caption = FinanceText(key);
        field.AddChild(WorkspaceUi.Text(caption, UiTheme.Size("caption"), WorkspaceUi.Muted));
        var picker = new OptionButton { Name = name, AccessibilityName = caption, FitToLongestItem = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart, FocusMode = Control.FocusModeEnum.All,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        Theme.StyleOptionButton(picker);
        field.AddChild(picker);
        return picker;
    }

    private void OpenEconomyFinanceDesk()
    {
        var body = CampusWindowBody(FinanceText("title"), "EconomyWorldDesk");
        var scroll = body.GetParent<ScrollContainer>();
        body.AddChild(WorkspaceUi.Text(FinanceText("coverage"), UiTheme.Size("body"), WorkspaceUi.Muted));
        var filters = new GridContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        filters.AddThemeConstantOverride("h_separation", UiTheme.Metric("gap"));
        filters.AddThemeConstantOverride("v_separation", UiTheme.Metric("gap_card"));
        body.AddChild(filters);
        void FitFilters() => filters.Columns = filters.Size.X >= 36 * UiTheme.Size("body") ? 3 : 1;
        filters.Resized += FitFilters;
        FitFilters();
        var region = FinancePicker(filters, "EconomyRegion", "region");
        foreach (var area in ActiveEconomyAreas) region.AddItem(FinanceArea(area), (int)area);
        if (EBook.Published?.Next.Regions.Any(r => r.Area == Area.EM) == true || EBook.PreviousReports.Any(p => p.Regions.Any(r => r.Area == Area.EM)))
            region.AddItem(FinanceArea(Area.EM), (int)Area.EM);
        region.Select(region.GetItemIndex((int)EconomyHome));
        var period = FinancePicker(filters, "EconomyPeriod", "period");
        var indicator = FinancePicker(filters, "EconomyIndicator", "indicator");
        for (int i = 0; i < FinanceMetrics.Length; i++) indicator.AddItem(Loc.Tr(FinanceMetrics[i].TitleKey), i);
        indicator.Select(0);

        var pages = new BoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        pages.AddThemeConstantOverride("separation", UiTheme.Metric("pad_card_x"));
        body.AddChild(pages);
        var report = WorkspaceUi.Card(pages, rail: WorkspaceUi.Accent);
        report.GetParent<Control>().SizeFlagsStretchRatio = 2.2f;
        var summary = WorkspaceUi.Stack(UiTheme.Metric("gap_tight"));
        report.AddChild(summary);
        var unit = WorkspaceUi.Text("", UiTheme.Size("body"), WorkspaceUi.Muted);
        unit.Name = "EconomyMetricUnit"; summary.AddChild(unit);
        var reading = WorkspaceUi.Title(""); reading.Name = "EconomyMetricValue"; summary.AddChild(reading);
        var previous = WorkspaceUi.Text("", UiTheme.Size("body"), WorkspaceUi.Muted); summary.AddChild(previous);
        var chart = WorkspaceUi.Stack(UiTheme.Metric("gap_card"));
        report.AddChild(chart);
        chart.AddChild(new HSeparator());
        var chartTitle = WorkspaceUi.Title("", size: "section"); chart.AddChild(chartTitle);
        var trend = new EconomyFinanceTrend { Name = "EconomyMetricTrend" };
        chart.AddChild(trend);
        var peers = WorkspaceUi.Text("", UiTheme.Size("body"), WorkspaceUi.Muted);
        peers.Name = "EconomyRelatedRegions"; report.AddChild(peers);

        var bulletin = WorkspaceUi.Card(pages);
        bulletin.GetParent<Control>().SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
        var newsMonth = WorkspaceUi.Text("", UiTheme.Size("body"), WorkspaceUi.Muted);
        WorkspaceUi.Heading(bulletin, Loc.Tr("desk.wire"));
        bulletin.AddChild(newsMonth);
        var news = WorkspaceUi.Text(""); news.Name = "EconomyNews"; bulletin.AddChild(news);
        bulletin.AddChild(new HSeparator());
        var origins = WorkspaceUi.Text("", UiTheme.Size("body"), WorkspaceUi.Muted);
        origins.Name = "EconomyImportOrigins"; bulletin.AddChild(origins);
        var historical = WorkspaceUi.Text(""); historical.Name = "EconomyHistory"; bulletin.AddChild(historical);

        void FitReport()
        {
            // Base the split on the sheet itself: the desktop window is also freely resizable.
            pages.Vertical = pages.Size.X < 80 * UiTheme.Size("body");
            int caption = UiTheme.Size("caption");
            float height = Mathf.Clamp(pages.Size.X * .18f, 15 * caption, 24 * caption);
            trend.CustomMinimumSize = new(0, height);
        }
        pages.Resized += FitReport;
        FitReport();

        var culture = CultureInfo.GetCultureInfo(TranslationServer.GetLocale().Replace('_', '-'));
        MonthClose latest = null;
        PublishedFinancePeriod[] reports = [];
        void Draw()
        {
            if (!ReferenceEquals(latest, Industry.Economy?.Published)) { RefreshPeriods(); return; }
            var area = (Area)region.GetSelectedId();
            var metric = FinanceMetrics[indicator.GetSelectedId()];
            var selected = reports.FirstOrDefault(r => r.Month == period.GetSelectedId());
            string symbol = metric.Unit.Contains('.') ? Loc.Tr(metric.Unit) : metric.Unit;
            unit.Text = FinanceText(metric.Category) + " · " + symbol;
            unit.SetMeta("category", metric.Category);
            peers.Visible = selected != null;
            period.SetMeta("report_month", selected?.Month ?? 0);
            unit.SetMeta("unit", symbol);
            reading.SetMeta("observed", false);
            previous.Visible = false;
            chart.Visible = false;
            trend.Visible = false;
            reading.AddThemeFontSizeOverride("font_size", UiTheme.Size("heading"));
            bulletin.GetParent<Control>().Visible = selected != null;
            if (selected == null) { reading.Text = FinanceText("pending"); return; }

            var row = selected.Regions.FirstOrDefault(r => r.Area == area);
            if (row == null) {
                reading.Text = FinanceText("unobserved");
                peers.Visible = false;
                bulletin.GetParent<Control>().Visible = false;
                return;
            }
            decimal DisplayValue(decimal value) => metric.Unit == "%" ? value * 100m : value;
            string Number(decimal displayValue) => displayValue.ToString("N" + metric.Digits, culture);
            var observed = metric.Read(row);
            reading.Text = observed.HasValue ? Number(DisplayValue(observed.Value)) : FinanceText("unobserved");
            if (observed.HasValue) reading.AddThemeFontSizeOverride("font_size", 2 * UiTheme.Size("section"));
            reading.SetMeta("observed", observed.HasValue);
            var others = selected.Regions.Where(r => r.Area != area).Select(r =>
                FinanceArea(r.Area) + " " + (metric.Read(r) is decimal value ? Number(DisplayValue(value)) : "—"));
            peers.Text = FinanceText("comparison") + " · " + string.Join(" · ", others);
            int year = latest.Next.OriginYear;
            // Use the same sealed reports and formatting for the plot and the two prior readings.
            var history = reports.Where(r => r.Month <= selected.Month && r.Month > selected.Month - 12)
                .Reverse().Select(r => {
                    var sample = r.Regions.FirstOrDefault(x => x.Area == area);
                    var value = sample == null ? null : metric.Read(sample);
                    decimal? displayValue = value.HasValue ? DisplayValue(value.Value) : null;
                    return new EconomyFinanceTrend.Sample(r.Month, FinanceDate(year, r.Month), displayValue,
                        displayValue.HasValue ? Number(displayValue.Value) : null);
                }).ToArray();
            var earlier = history.SkipLast(1).Reverse().Take(2);
            previous.Text = string.Join("     ·     ", earlier.Select(s => s.Date + "   " + (s.Reading ?? "—")));
            previous.Visible = history.Length > 1;
            chartTitle.Text = FinanceText("monthly_trend") + " · " + symbol;
            trend.SetHistory(history, FinanceArea(area), Loc.Tr(metric.TitleKey), symbol, metric.Unit == "0–1", metric.Digits, culture);
            chart.Visible = trend.Visible;
            newsMonth.Text = period.Text;

            var book = Industry.Economy;
            var lines = new List<string>();
            foreach (var item in book.News.Where(n => n.Month == selected.Month && (n.Area == null || n.Area == area))) {
                if (item.Stage == "historical") lines.Add(HistoricalFinanceLine(item, latest));
                else if (item.Stage is "scenario" or "scenario-warning") lines.Add(EconomicFactName(item.Id));
                else if (item.Area is {} affected && item.Stage is ("enter" or "leave") &&
                    Enum.TryParse<Imbalance>(item.Id, out var kind) && Enum.IsDefined(kind))
                    lines.Add(Loc.TrF(item.Stage == "enter" ? "world_economy.news.episode_begin" : "world_economy.news.episode_end",
                        FinanceArea(affected), EconomicEpisodeName(kind)));
            }
            news.Text = lines.Count > 0 ? string.Join("\n", lines) : FinanceText("no_news");
            news.SetMeta("news_count", lines.Count);
            origins.Text = FinanceText("origins") + " · " + (row.ImportOrigins.Length == 0 ? FinanceText("unobserved") :
                string.Join(" · ", row.ImportOrigins.Select(FinanceArea)));
            var earlierFacts = book.News.Where(n => n.Month < selected.Month && n.Stage == "historical")
                .OrderByDescending(n => n.Month).Select(n => HistoricalFinanceLine(n, latest)).ToArray();
            historical.Visible = earlierFacts.Length > 0;
            historical.Text = historical.Visible ? FinanceText("prior_event") + "\n" + string.Join("\n", earlierFacts) : "";
        }

        void RefreshPeriods()
        {
            int chosen = period.Selected >= 0 ? period.GetSelectedId() : 0;
            bool followLatest = latest == null || chosen == latest.Next.Closed;
            latest = Industry.Economy?.Published;
            reports = latest == null ? [] : Industry.Economy.PreviousReports.Append(PublishedFinancePeriod.From(latest))
                .OrderByDescending(r => r.Month).ToArray();
            period.Clear();
            foreach (var reportMonth in reports) period.AddItem(FinanceDate(latest.Next.OriginYear, reportMonth.Month), reportMonth.Month);
            period.Disabled = reports.Length == 0;
            if (period.Disabled) period.AddItem("—", 0);
            int index = followLatest ? 0 : period.GetItemIndex(chosen);
            period.Select(Math.Max(index, 0));
            Draw();
        }
        region.ItemSelected += _ => Draw();
        period.ItemSelected += _ => Draw();
        indicator.ItemSelected += _ => Draw();
        RefreshPeriods();
        WatchCampusWindow(body, () => !ReferenceEquals(latest, Industry.Economy?.Published) && !period.GetPopup().Visible,
            RefreshPeriods);
        BindFinanceKeys(scroll, region);
        region.GrabFocus();
    }

    private static string HistoricalFinanceLine(EconomyNews item, MonthClose latest)
    {
        // Legacy headlines have only their publication month and ID. The last sealed close can supply the original fact.
        var fact = latest.Next.Closed == item.Month ? latest.Facts.FirstOrDefault(f => f.Id == item.Id) : null;
        var date = item.Effective ?? fact?.Effective;
        var origin = item.Origin ?? fact?.Origin;
        string when = date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? FinanceDate(latest.Next.OriginYear, item.Month);
        return when + " · " + (origin.HasValue ? FinanceArea(origin.Value) + " · " : "") +
            Loc.TrF("world_economy.news.historical", EconomicFactName(item.Id));
    }
}

// The desktop reserves Tab for campus inspection before normal GUI input. Scope navigation
// to the active finance window and leave native option popups in charge of their own keys.
internal sealed partial class EconomyFinanceView : Node
{
    internal Control First;
    internal ScrollContainer Scroll;
    internal Func<bool> Active;

    public override void _Input(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true } key || key.CtrlPressed || key.MetaPressed || key.AltPressed ||
            key.Keycode is not (Key.Tab or Key.Pageup or Key.Pagedown) || !Active()) return;
        var viewport = GetViewport();
        var focus = viewport.GuiGetFocusOwner();
        if (UiKeyboard.IsTextInput(focus) || focus is OptionButton picker && picker.GetPopup().Visible) return;
        if (key.Keycode == Key.Tab) {
            var window = GetParent();
            // A foreground finance window can remain open while the desktop owns focus.
            if (focus == null || !window.IsAncestorOf(focus)) return;
            var next = key.ShiftPressed ? focus.FindPrevValidFocus() : focus.FindNextValidFocus();
            (next != null && window.IsAncestorOf(next) ? next : First).GrabFocus();
        } else {
            int page = Math.Max(1, (int)Scroll.GetVScrollBar().Page);
            Scroll.ScrollVertical += key.Keycode == Key.Pageup ? -page : page;
        }
        viewport.SetInputAsHandled();
    }
}
