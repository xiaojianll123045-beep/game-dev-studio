using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string PacingText(string key, params object[] args) => key == "stop.standard"
        ? Loc.UiText("危机台有一项待审阅的标准联盟表决。", "A standards vote awaits review at the crisis desk.")
        : Loc.TrF("industry.pacing." + key, args);
    private static string PacingCycleKey(IndustryOfficeCycle cycle) => cycle switch {
        IndustryOfficeCycle.Annual => "annual", IndustryOfficeCycle.Urgent => "urgent", _ => "garage" };

    private string OfficeReportTitle(IndustryOfficeReport report)
    {
        int last = report.EndMonth - 1;
        return PacingText("report." + PacingCycleKey(report.Cycle), CalendarYearAt(last), last % 12 / 3 + 1);
    }

    private static string OfficeReportFigures(IndustryOfficeReport report)
    {
        string totals = PacingText("figures", report.Revenue, report.Expense, report.Revenue - report.Expense);
        int period = IndustryPacingState.Period(report.Cycle);
        return report.Months == period ? totals : PacingText("partial", report.Months, period, totals);
    }

    private (int month, long revenue, long expense) OpenOfficePeriod()
    {
        var cycle = OfficeCycle;
        int end = IndustryPacingState.NextReview(GameMonth, cycle);
        int start = end - IndustryPacingState.Period(cycle);
        long revenue = 0, expense = 0;
        foreach (var row in _devMgr.MonthlyProfitLog)
        {
            if (row.month <= start || row.month > GameMonth) continue;
            revenue += row.revenue;
            expense += row.expense;
        }
        if (!_res.MonthlyLedgerClosed && !_closingMonth)
        {
            revenue += (long)(_res.MonthlyIncome - _res.MonthlyCapitalInflow);
            expense += (long)(_res.MonthlyExpense - _res.MonthlyCapitalOutflow);
        }
        return (end, revenue, expense);
    }

    private string CurrentOfficePeriodTitle() => OfficeCycle == IndustryOfficeCycle.Annual
        ? PacingText("year_to_date", IndustryYear) : PacingText("quarter_to_date", IndustryYear, GameMonth % 12 / 3 + 1);

    private string OfficeFinanceFlow()
    {
        var current = OpenOfficePeriod();
        return CurrentOfficePeriodTitle() + "\n" + PacingText("figures", current.revenue, current.expense, current.revenue - current.expense);
    }

    private IReadOnlyList<(int month, long revenue, long expense)> OfficeLedgerPlot()
    {
        if (!HasIndustryCampaign) return _devMgr.MonthlyProfitLog;
        var current = OpenOfficePeriod();
        int period = IndustryPacingState.Period(OfficeCycle);
        return OfficePacing.Reports.AsEnumerable().Reverse().Where(r => IndustryPacingState.Period(r.Cycle) == period)
            .Take(11).Reverse().Select(r => (r.EndMonth, r.Revenue, r.Expense)).Append(current).ToList();
    }

    private string OfficeLedgerHover((int month, long revenue, long expense) row)
    {
        if (!HasIndustryCampaign) return Loc.TrF("fin.hover_fmt", row.month, FormatMoney(row.revenue), FormatMoney(row.expense), FormatMoney(row.revenue - row.expense));
        var report = row.month > GameMonth ? null : OfficePacing.Reports.FindLast(r => r.EndMonth == row.month &&
            IndustryPacingState.Period(r.Cycle) == IndustryPacingState.Period(OfficeCycle));
        string title = report == null ? CurrentOfficePeriodTitle() : OfficeReportTitle(report);
        return title + " · " + PacingText("figures", row.revenue, row.expense, row.revenue - row.expense);
    }

    private void InstallIndustryClock()
    {
        if (!HasIndustryCampaign) return;
        _speedOpt.FitToLongestItem = false;
        _speedOpt.AddSeparator();
        _speedOpt.AddItem(Loc.UiText("跳至下季度", "Skip to quarter close"));
        _speedOpt.AddItem(Loc.UiText("跳至年底预算", "Skip to January budget"));
        _speedOpt.AddItem(Loc.UiText("跳至下一重要事件", "Skip to next important event"));
        _speedOpt.AddSeparator();
        _speedOpt.AddItem(Loc.Tr("set.notifications"));
        var window = GetWindow();
        window.FocusExited += CancelIndustryFastForward;
        _clockBar.TreeExiting += () => window.FocusExited -= CancelIndustryFastForward;
    }

    private void SelectIndustryClockCommand(int index)
    {
        _speedOpt.Select(_industryClock.Speed - 1);
        switch (index) {
            case 4: StartIndustryJump(IndustryMonthJump.Quarter); break;
            case 5: StartIndustryJump(IndustryMonthJump.Budget); break;
            case 6: RequestIndustryFastForward(); break;
            case 8: ShowIndustryMonthEventSettings(); break;
        }
    }

    private void RequestIndustryFastForward()
    {
        if (!StartIndustryFastForward()) ShowToast(PacingText("seek"), PacingText("stop.hold"), DeskTeal);
    }

    internal void BuildIndustryPacing(VBoxContainer body)
    {
        if (!HasIndustryCampaign) return;
        var card = WorkspaceUi.Card(body, WorkspaceUi.Soft, DeskTeal);
        card.Name = "OfficeReview";
        var cycle = OfficeCycle;
        int due = IndustryPacingState.NextReview(GameMonth, cycle);
        WorkspaceUi.Heading(card, PacingText("office"), PacingText("cycle." + PacingCycleKey(cycle)));
        card.AddChild(WorkspaceUi.Text(PacingText("next", CalendarYearAt(due), due % 12 + 1)));
        var actions = WorkspaceUi.Actions();
        card.AddChild(actions);
        var seek = WorkspaceUi.ActionButton(PacingText("seek"), RequestIndustryFastForward);
        seek.Name = "SeekIndustryDecision";
        actions.AddChild(seek);
        if (IndustryGroupActive) actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("industry.tab.governance"), () => ShowIndustryDesk("governance")));
        var reports = OfficePacing.Reports;
        if (reports.Count == 0) return;
        var title = WorkspaceUi.Text("", 15, DeskTeal);
        var amounts = WorkspaceUi.Text("");
        card.AddChild(title);
        card.AddChild(amounts);
        int index = reports.Count - 1;
        var pages = WorkspaceUi.Actions();
        card.AddChild(pages);
        Button earlier = null, later = null;
        earlier = WorkspaceUi.ActionButton(Loc.Tr("industry.history.previous"), () => { index--; Draw(); });
        later = WorkspaceUi.ActionButton(Loc.Tr("industry.history.next"), () => { index++; Draw(); });
        pages.AddChild(earlier);
        pages.AddChild(later);
        void Draw()
        {
            title.Text = OfficeReportTitle(reports[index]);
            amounts.Text = OfficeReportFigures(reports[index]);
            earlier.Disabled = index == 0;
            later.Disabled = index == reports.Count - 1;
            pages.Visible = reports.Count > 1;
        }
        Draw();
    }
}
