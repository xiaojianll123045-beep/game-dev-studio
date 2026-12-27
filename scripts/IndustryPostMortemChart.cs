using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal void AddIndustryGameReport(VBoxContainer parent, GameProject project)
    {
        if (!GameDevManager.IsMarketEdition(project)) return;
        var report = WorkspaceUi.Stack(5);
        report.Name = "GameCashWaterfall";
        parent.AddChild(report);
        (GameSalesAccount, int?, double?, float, double, int)? rendered = null;
        void Refresh()
        {
            var market = project.Market;
            var state = (market, market?.Receipts.Count, market?.Posted?.CashReceived, project.Revenue,
                ExtensionPendingTotal(project.PlatformCatalogId), Loc.CurrentLang);
            if (rendered == state) return;
            rendered = state;
            string note = ReportText("game_note");
            if (market?.Posted?.EarlierHistory == true || market?.Legacy == true || market?.Posted == null && project.Revenue != 0)
                note += "\n" + ReportText("legacy");
            if (market?.Receipts.Count is null or 0 && project.Revenue == 0) note += "\n" + ReportText("empty_game");
            DrawIndustryReport(report, ReportText("game"), note, IndustryGameRows(project));
        }
        Refresh();
        var timer = new Timer { WaitTime = .5, Autostart = true };
        timer.Timeout += () => { if (report.IsVisibleInTree()) Refresh(); };
        parent.AddChild(timer);
    }

    private Action AddIndustryAnnualReport(VBoxContainer parent)
    {
        var card = WorkspaceUi.Card(parent);
        card.Name = "AnnualCashReport";
        var picker = new OptionButton { Name = "CashReportYear", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            FitToLongestItem = false, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        StyleBusinessPicker(picker);
        card.AddChild(picker);
        var report = WorkspaceUi.Stack(5);
        report.Name = "AnnualCashWaterfall";
        card.AddChild(report);
        int year = 0, lastYear = -1, revision = -1, language = -1, closedMonth = -1;
        void Refresh()
        {
            int now = Math.Max(IndustryYear, CalendarYearAt(PostingMonth(BusinessDay)));
            bool rebuild = lastYear != now || language != Loc.CurrentLang;
            if (!rebuild && revision == _res.CashbookRevision && closedMonth == Kernel.Month) return;
            closedMonth = Kernel.Month;
            var history = _res.AnnualCashHistory();
            if (rebuild)
            {
                int first = history.Length == 0 ? now : Math.Min(now, history[0].Partial ? history[0].Year : CampaignStartYear);
                if (year == 0 || now != lastYear && year == lastYear) year = Math.Max(first, now - 1);
                year = Math.Clamp(year, first, now);
                picker.Clear();
                for (int y = now; y >= first; --y)
                    picker.AddItem(Loc.TrF(y == now ? "industry.report.ytd" : "industry.report.year", y), y);
                picker.Select(picker.GetItemIndex(year));
                picker.AccessibilityName = ReportText("annual");
            }
            revision = _res.CashbookRevision;
            language = Loc.CurrentLang;
            lastYear = now;
            DrawIndustryAnnualCash(report, year, history);
        }
        picker.ItemSelected += index => { year = picker.GetItemId((int)index); revision = -1; Refresh(); };
        Refresh();
        return Refresh;
    }

    private void DrawIndustryAnnualCash(VBoxContainer report, int year, IndustryCashYear[] history)
    {
        var ledger = history.FirstOrDefault(y => y.Year == year);
        double carried = history.LastOrDefault(y => y.Year < year)?.Closing ?? history.FirstOrDefault()?.Opening ?? _res.Money;
        double opening = ledger?.Opening ?? carried;
        double closing = ledger?.Closing ?? carried;
        var rows = new List<IndustryWaterfallRow> { new(ReportText("opening"), 0, opening, Total: true) };
        double running = opening;
        foreach (var line in (ledger?.Lines ?? new()).OrderByDescending(l => l.Income).ThenBy(l => l.Category, StringComparer.Ordinal)
            .ThenBy(l => l.FundingMonth).ThenBy(l => l.Reason is "industry.report.budget_loss" or "industry.report.holiday_loss" ? 1 : 0).ThenBy(l => l.Reason, StringComparer.Ordinal))
        {
            // Reuse the cashbook's localized reason and fallback for mod or retired categories.
            string label = CashbookReason(new(1, (float)line.Amount, 0, line.Category, null, line.Reason));
            if (line.FundingMonth is int month) label = Loc.TrF("industry.date", year, month + 1) + " · " + label;
            rows.Add(new(label, running, running + line.Amount, line.Basis));
            running += line.Amount;
        }
        rows.Add(new(ReportText("closing"), closing, closing, Total: true));
        string note = ReportText("finance_note");
        if (ledger?.Partial == true) note += "\n" + ReportText("partial");
        if (rows.Count == 2) note += "\n" + ReportText("no_activity");
        DrawIndustryReport(report, ReportText("annual"), note, rows, opening);
        var closes = Kernel.Finance.Statements.Where(s => CalendarYearAt(s.Month - 1) == year).ToArray();
        if (closes.Length == 0) return;
        // Bridge only the observed monthly closes. Intra-month postings remain visible in the original cash waterfall.
        var accrual = WorkspaceUi.Stack(4);
        accrual.Name = "IndustryAccrualReport";
        report.AddChild(accrual);
        double cashChange = closes.Sum(s => s.Receipts - s.Payments);
        var bridge = new List<IndustryWaterfallRow>();
        double amount = 0;
        void Add(string zh, string en, double delta) {
            bridge.Add(new(Loc.UiText(zh, en), amount, amount + delta));
            amount += delta;
        }
        Add("已结月份现金净流量", "Net cash flow in closed months", cashChange);
        Add("扣除净融资", "Remove net financing", -closes.Sum(s => s.Financing));
        Add("加回资本支出", "Add capital expenditure", closes.Sum(s => s.Capex));
        Add("库存及在途成本变动", "Inventory and goods in transit", closes.Sum(s => s.InventoryChange));
        Add("分类折旧", "Depreciation by asset life", -closes.Sum(s => s.Depreciation));
        double profit = closes.Sum(s => s.Profit);
        if (Math.Abs(profit - amount) > .005) Add("应计、资产处置及其他账面调整", "Accruals, asset disposals and other adjustments", profit - amount);
        bridge.Add(new(Loc.UiText("已结月份净利润", "Net profit in closed months"), profit, profit, Total: true));
        string months = string.Format(Loc.UiText("{1} 年已结 {0} 个月", "{0} closed months in {1}"), closes.Length, year);
        DrawIndustryReport(accrual, Loc.UiText("现金流与利润调节", "Cash flow to profit"), months, bridge);
        foreach (var v in Kernel.Finance.BasisVouchers.Where(v => v.Disposed && CalendarYearAt(Math.Max(0, v.RecordedMonth - 1)) == year)) {
            string source = v.Source == IndustryBasisSource.Estimated ? Loc.UiText("估算分摊", "Estimated allocation") : Loc.UiText("成本凭证", "Cost record");
            string voucher = string.Format(Loc.UiText("设备 {0} · {1} · 批次月 {2} · 原值 {3} · 转出净值 {4}",
                "Equipment {0} · {1} · vintage {2} · cost {3} · basis removed {4}"),
                v.Owner, source, v.Start, ReportMoney(v.OriginalCost), ReportMoney(v.CarryingValue));
            if (v.ReceiptDay > 0) voucher += string.Format(Loc.UiText("，第 {0} 天原分录 {1}", ", day {0} original posting {1}"),
                v.ReceiptDay, ReportMoney(v.ReceiptAmount));
            accrual.AddChild(WorkspaceUi.Text(voucher));
        }
    }

    private static string ReportMoney(double value) => $"\u2066{(value < 0 ? "−" : "")}¥{Math.Abs(value):#,##0.##}\u2069";

    private static void DrawIndustryReport(VBoxContainer parent, string title, string note, List<IndustryWaterfallRow> rows, double baseline = 0)
    {
        int focused = -1;
        var focus = parent.IsInsideTree() ? parent.GetViewport().GuiGetFocusOwner() : null;
        if (focus != null && parent.IsAncestorOf(focus) && focus.HasMeta("report_row")) focused = focus.GetMeta("report_row").AsInt32();
        WorkspaceUi.Clear(parent);
        WorkspaceUi.Heading(parent, title, rows[^1].Label + "  " + ReportMoney(rows[^1].After));
        parent.AddChild(WorkspaceUi.Text(note, 13, WorkspaceUi.Muted));
        double low = Math.Min(baseline, rows.Min(r => Math.Min(r.Total ? baseline : r.Before, r.After)));
        double high = Math.Max(baseline, rows.Max(r => Math.Max(r.Total ? baseline : r.Before, r.After)));
        var overview = new IndustryPostMortemOverview { Name = "WaterfallPlot", Rows = rows,
            Low = low, High = high, Baseline = baseline, CustomMinimumSize = new(0, 90), MouseFilter = Control.MouseFilterEnum.Ignore };
        parent.AddChild(overview);
        var stops = new List<Control>();
        foreach (var row in rows)
        {
            int index = stops.Count;
            var item = WorkspaceUi.Stack(1);
            stops.Add(item);
            item.Name = "CashStep" + index;
            item.FocusMode = Control.FocusModeEnum.All;
            item.SetMeta("report_row", index);
            parent.AddChild(item);
            // Round endpoints first so each displayed increment reconciles at the displayed precision.
            double start = Math.Round(row.Before, 2, MidpointRounding.AwayFromZero), end = Math.Round(row.After, 2, MidpointRounding.AwayFromZero);
            double delta = end - start;
            string change = $"\u2066{(delta < 0 ? "−" : "+")}¥{Math.Abs(delta):#,##0.##}\u2069";
            string text = row.Total ? ReportMoney(end) : Loc.TrF("industry.report.change", change, ReportMoney(start), ReportMoney(end));
            if (!row.Total && row.Basis > 0)
                text = Loc.TrF("industry.report.basis", text, $"\u2066{(row.After-row.Before)/row.Basis:+0.##%;−0.##%;0%}\u2069", ReportMoney(row.Basis));
            item.AccessibilityName = row.Label + " " + text;
            Color ink = row.Featured ? (delta < 0 ? WorkspaceUi.Warn : WorkspaceUi.Accent) : WorkspaceUi.Ink;
            item.AddChild(WorkspaceUi.Text(row.Label, row.Total || row.Featured ? 15 : 13, ink));
            item.AddChild(WorkspaceUi.Text(text, 12, WorkspaceUi.Muted));
            var bar = new IndustryPostMortemBar { Low = low, High = high, Baseline = baseline, Start = row.Total ? baseline : row.Before,
                End = row.After, Total = row.Total, CustomMinimumSize = new(0, 12), MouseFilter = Control.MouseFilterEnum.Ignore };
            item.AddChild(bar);
            item.FocusEntered += () => {
                for (Node n = item.GetParent(); n != null; n = n.GetParent())
                    if (n is ScrollContainer scroll) scroll.EnsureControlVisible(item);
                bar.Highlight = true; bar.QueueRedraw();
                overview.Selected = index; overview.QueueRedraw();
            };
            item.FocusExited += () => {
                bar.Highlight = false; bar.QueueRedraw();
                overview.Selected = -1; overview.QueueRedraw();
            };
            item.GuiInput += input => {
                if (input is not InputEventKey { Pressed: true } key) return;
                int target = key.Keycode switch { Key.Up => index-1, Key.Down => index+1, Key.Home => 0,
                    Key.End => stops.Count-1, Key.Pageup => index-5, Key.Pagedown => index+5, _ => -100 };
                if (target == -100) return;
                stops[Math.Clamp(target, 0, stops.Count-1)].GrabFocus();
                item.AcceptEvent();
            };
        }
        EnableIndustryArchiveWaterfall(parent);
        if (focused >= 0 && parent.IsVisibleInTree()) stops[Math.Min(focused, stops.Count-1)].GrabFocus();
    }
}

internal partial class IndustryPostMortemBar : Control
{
    internal double Low, High, Start, End, Baseline;
    internal bool Total, Highlight;
    public override void _Draw()
    {
        float X(double value)
        {
            float fraction = High > Low ? (float)((value - Low) / (High - Low)) : 0;
            return 2 + (IsLayoutRtl() ? 1 - fraction : fraction) * Math.Max(0, Size.X - 4);
        }
        float a = X(Start), b = X(End);
        DrawLine(new(2, 6), new(Size.X-2, 6), new Color("cad5d1"));
        DrawLine(new(X(Baseline), 0), new(X(Baseline), 12), WorkspaceUi.Muted);
        var color = Total ? WorkspaceUi.Ink : End < Start ? WorkspaceUi.Warn : WorkspaceUi.Accent;
        DrawRect(new Rect2(Math.Min(a,b), 3, Math.Max(1, Math.Abs(b-a)), 6), color);
        DrawLine(new(b, 1), new(b, 11), color, 2);
        if (Highlight) DrawRect(new Rect2(Vector2.Zero, Size), WorkspaceUi.Ink, false, 2);
    }
}

internal partial class IndustryPostMortemOverview : Control
{
    internal List<IndustryWaterfallRow> Rows;
    internal double Low, High, Baseline;
    internal int Selected = -1;

    public override void _Draw()
    {
        if (Rows == null || Rows.Count == 0 || Size.X <= 4) return;
        float Y(double value) => High > Low ? 6 + (float)((High - value) / (High - Low)) * (Size.Y - 12) : Size.Y / 2;
        float slot = (Size.X - 4) / Rows.Count;
        float width = .72f * slot;
        bool rtl = IsLayoutRtl();
        DrawLine(new(2, Y(Baseline)), new(Size.X - 2, Y(Baseline)), WorkspaceUi.Muted);
        for (int i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            float x = 2 + slot * ((rtl ? Rows.Count-1-i : i) + .14f);
            float start = Y(row.Total ? Baseline : row.Before), end = Y(row.After);
            if (i + 1 < Rows.Count)
            {
                float edge = rtl ? x : x + width;
                DrawLine(new(edge, end), new(edge + (rtl ? -1 : 1) * (slot-width), end), WorkspaceUi.Muted);
            }
            var rect = new Rect2(x, Math.Min(start,end), width, Math.Max(1, Math.Abs(start-end)));
            DrawRect(rect, row.Total ? WorkspaceUi.Ink : row.After < row.Before ? WorkspaceUi.Warn : WorkspaceUi.Accent);
            if (Selected == i || row.Featured) DrawRect(rect.Grow(1), WorkspaceUi.Ink, false, Selected == i ? 2 : 1);
        }
    }
}
