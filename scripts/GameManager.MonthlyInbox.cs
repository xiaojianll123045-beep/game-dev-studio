using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private readonly MonthlyInbox _monthlyInbox = new();
    private readonly Dictionary<InboxRoute, Action<InboxItem>> _monthlyInboxRoutes = new();
    private Action _refreshMonthlyTaskRows;

    internal void RecordInboxItem(InboxEventKind kind, string subjectId, string subjectName,
        string occurrenceId = null, bool? requiresDecision = null, InboxSeverity? severity = null,
        string detail = null, string subjectNameKey = null)
    {
        if (string.IsNullOrWhiteSpace(subjectId)) throw new ArgumentException("Missing inbox subject identity", nameof(subjectId));
        var defaults = InboxCatalog.For(kind);
        _monthlyInbox.Record(new(kind, defaults.Category, severity ?? defaults.Severity, subjectId, subjectName,
            occurrenceId ?? "", defaults.Route, requiresDecision ?? defaults.RequiresDecision, GameMonth, subjectNameKey, detail));
    }

    internal void ResolveInboxItem(InboxEventKind kind, string subjectId, string occurrenceId = null)
    {
        if (_monthlyInbox.Resolve(new(kind, subjectId, occurrenceId ?? ""))) PublishAfterMonth(RefreshMonthlyInboxViews);
    }

    internal InboxItem[] PendingInboxItems(InboxCategory? category = null) => _monthlyInbox.Pending(category);
    internal InboxItem[] MonthlyInboxSummary(int month) => _monthlyInbox.Summary(month);

    internal void RegisterInboxRoute(InboxRoute route, Action<InboxItem> open)
    {
        if (open == null) _monthlyInboxRoutes.Remove(route);
        else _monthlyInboxRoutes[route] = open;
    }

    // Stage reports/tasks before the save. Any blocking decision is presented separately by its domain.
    internal void PublishMonthlyInbox()
    {
        if (_monthlyInbox.LastMonth >= GameMonth) return;
        CollectBaselineInboxFacts();
        if (HasIndustryCampaign) RecordIndustryMonthResults();
        _monthlyInbox.Publish(GameMonth);
        if (HasIndustryCampaign)
        {
            PublishGenreObservations();
            CloseAdMarket(GameMonth);
            UpdateRepairStock();
            Industry.Background.Advance(GameMonth);
        }
        PublishAfterMonth(RefreshMonthlyInboxViews);
    }

    private void RecordIndustryMonthResults()
    {
        var world = Kernel.World.LastOrDefault(entry => entry.Month == GameMonth);
        var systems = OsProjects.Products.Where(p => p.CompanyId == ProductResearchCompany)
            .Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        long newerInstalls = HardwareDevelopment.HardwareSystemSales.Where(s => s.Month == GameMonth && s.SystemId != null && systems.Contains(s.SystemId))
            .Sum(s => s.Units);
        double previousInstalls = OsProduct.Statement?.Month == GameMonth ? OsProduct.Statement.Installs : 0;
        var library = _software.Library.Where(r => r.Plan.LaunchDay <= BusinessDay).ToArray();
        int releases = library.Count(r => r.Plan.LaunchDay > _calendar.Start(Math.Max(0, GameMonth - 1)) &&
            r.Plan.LaunchDay <= _calendar.Start(GameMonth));
        var closed = library.Where(r => r.LastCloseMonth == GameMonth).Select(r => r.LastClose).ToArray();
        string detail = Loc.TrF("monthly_inbox.business_facts", _res.DisplayCash, world?.PlayerShipments ?? 0,
            newerInstalls + previousInstalls, releases, closed.Sum(r => (decimal)r.NewUsers), closed.Sum(r => (decimal)r.Receipts));
        RecordInboxItem(InboxEventKind.CompanyMonthResults, "company:results", Founder.CompanyName,
            GameMonth.ToString(CultureInfo.InvariantCulture), detail: detail);
    }

    // Bridge facts already modeled by the baseline. New domain implementations should
    // produce their own cases and replace these specific baseline producers at integration.
    private static string StaffInboxId(Employee staff) => staff.Id.ToString(CultureInfo.InvariantCulture);

    private void CollectBaselineInboxFacts()
    {
        foreach (var task in PendingInboxItems(InboxCategory.Talent).Where(item =>
            item.OccurrenceId.Length == 0 && (item.Kind is InboxEventKind.TalentDepartureIntent or InboxEventKind.TalentPoaching)))
        {
            if (!int.TryParse(task.SubjectId, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) ||
                !_empMgr.Employees.Any(staff => staff.Id == id))
                ResolveInboxItem(task.Kind, task.SubjectId, task.OccurrenceId);
        }
        if (Defaults > 0 && !TerminalDefault && !_gameOver && (!HasIndustryCampaign || !IndustryRescueAwaitingDecision))
            RecordInboxItem(InboxEventKind.CompanyDefault, "baseline:player", Founder.CompanyName);
        else ResolveInboxItem(InboxEventKind.CompanyDefault, "baseline:player");

        if (!HasIndustryCampaign) return;
        string claimant = MarketRivals.Complainant;
        foreach (var task in PendingInboxItems(InboxCategory.Difficulty).Where(item =>
            item.Kind == InboxEventKind.AntitrustOpened && item.SubjectId.StartsWith("baseline:review/", StringComparison.Ordinal)))
        {
            if (task.SubjectId != "baseline:review/" + claimant || !IndustryEndlessRuleEnabled("antitrust"))
                ResolveInboxItem(task.Kind, task.SubjectId, task.OccurrenceId);
        }
        if (!string.IsNullOrEmpty(claimant) && IndustryEndlessRuleEnabled("antitrust"))
            RecordInboxItem(InboxEventKind.AntitrustOpened, "baseline:review/" + claimant, claimant);
    }

    private string SaveMonthlyInbox() => JsonSerializer.Serialize(_monthlyInbox.Snapshot());

    private static MonthlyInboxSnapshot ReadMonthlyInboxSnapshot(JsonElement save) =>
        save.TryGetProperty("monthlyInbox", out var data) && data.ValueKind == JsonValueKind.Object
            ? data.Deserialize<MonthlyInboxSnapshot>() : null;

    private void RestoreMonthlyInbox(JsonElement save)
    {
        _monthlyInbox.Restore(ReadMonthlyInboxSnapshot(save));
        RefreshMonthlyInboxViews();
    }

    private void RefreshMonthlyInboxViews()
    {
        if (IndustryHeadless) return;
        _refreshMonthlyTaskRows?.Invoke();
        StudioMessagesChanged();
    }

    internal static string InboxItemTitle(InboxItem item)
    {
        string title = Loc.Tr("monthly_inbox." + item.Kind);
        return item.Severity switch {
            InboxSeverity.Critical => Loc.TrF("monthly_inbox.critical", title),
            InboxSeverity.Warning => Loc.TrF("monthly_inbox.warning", title),
            _ => title
        };
    }

    internal static string InboxItemMessage(InboxItem item)
    {
        string subject = item.SubjectNameKey == null ? item.SubjectName : Loc.Tr(item.SubjectNameKey);
        string detail = item.Detail;
        if (item.Kind is InboxEventKind.CompanySubsidyAssessment or InboxEventKind.CompanyFundAssessment &&
            detail?.StartsWith("company.operations.funding.", StringComparison.Ordinal) == true) detail = Loc.Tr(detail);
        if (string.IsNullOrWhiteSpace(subject)) return detail ?? "";
        return string.IsNullOrWhiteSpace(detail) ? subject : Loc.TrF("monthly_inbox.detail", subject, detail);
    }

    internal void OpenInboxItem(InboxItem item)
    {
        if (item.RequiresDecision && !_monthlyInbox.IsPending(item)) return;
        if (item.Route == InboxRoute.Staff && (item.Kind is InboxEventKind.TalentDepartureIntent or InboxEventKind.TalentPoaching) &&
            int.TryParse(item.SubjectId, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) &&
            _empMgr.Employees.Find(staff => staff.Id == id && staff.PendingRaise != null) is { } employee &&
            _studioEvents.FirstOrDefault(e => e.Key == $"salary-review:{employee.LastPayProposalMonth}") is { } group)
        {
            OpenStudioEventDetail(group, fromInbox: true);
            return;
        }
        if (_monthlyInboxRoutes.TryGetValue(item.Route, out var open)) { open(item); return; }
        switch (item.Route)
        {
            case InboxRoute.Automation:
            case InboxRoute.Campus: SetCompanyPane(0); OpenCampusTools(); break;
            case InboxRoute.Finance: ShowFinancePanel(); break;
            case InboxRoute.Staff: ShowTeamPanel(); break;
            case InboxRoute.Market: ShowIndustryDesk("rivals"); break;
            case InboxRoute.Regulation: U08RegulationSubject=item.SubjectId; _competitorSection=0; ShowIndustryDesk("rivals"); break;
            case InboxRoute.Licensing:
            case InboxRoute.Language: ShowIndustryDesk("technology"); break;
            case InboxRoute.OperatingSystem: ShowIndustryDesk("os"); break;
        }
    }

    private void DrawMonthlyInboxTasks(VBoxContainer target, Action beforeOpen = null)
    {
        WorkspaceUi.Clear(target);
        var items = PendingInboxItems();
        bool u08Pending = U08HasDecisions();
        target.Visible = items.Length > 0 || u08Pending;
        if (!target.Visible) return;
        WorkspaceUi.Heading(target, Loc.Tr("monthly_inbox.tasks"));
        if (u08Pending) U08DecisionLinks(target, beforeOpen);
        foreach (var item in items) AddMonthlyInboxRow(target, item, beforeOpen);
    }

    private void AddMonthlyInboxRow(VBoxContainer target, InboxItem item, Action beforeOpen = null)
    {
        string action = Loc.Tr(item.RequiresDecision ? "monthly_inbox.open" : "monthly_inbox.view");
        string message = InboxItemMessage(item);
        string category = Loc.Tr("monthly_inbox." + item.Category);
        var row = MakeDesktopInboxRow(InboxItemTitle(item), string.IsNullOrEmpty(message) ? category :
            Loc.TrF("monthly_inbox.line", category, message), action, () => { beforeOpen?.Invoke(); OpenInboxItem(item); });
        if (item.Severity != InboxSeverity.Info)
            StyleIndustryAlertButton(row.GetNode<Button>("Summary"), item.Severity == InboxSeverity.Critical ? IndustryAlertTone.Red : IndustryAlertTone.Amber);
        target.AddChild(row);
    }

    private void DrawMonthlyReportSummary(VBoxContainer target, int preferredMonth, Action<int> rememberMonth)
    {
        WorkspaceUi.Clear(target);
        int[] months = _monthlyInbox.ReportMonths();
        target.Visible = months.Length > 0;
        if (months.Length == 0) return;
        WorkspaceUi.Heading(target, Loc.Tr("monthly_inbox.report"));
        var picker = new OptionButton();
        StyleBusinessPicker(picker);
        target.AddChild(picker);
        var rows = WorkspaceUi.Stack(5);
        target.AddChild(rows);
        foreach (int month in months) picker.AddItem(Loc.TrF("industry.date", CalendarYearAt(month), month % 12 + 1), month);
        void Display(int month)
        {
            WorkspaceUi.Clear(rows);
            var items = MonthlyInboxSummary(month);
            if (items.Length == 0) rows.AddChild(WorkspaceUi.Text(Loc.Tr("monthly_inbox.quiet")));
            foreach (var item in items) AddMonthlyInboxRow(rows, item);
        }
        int preferredIndex = Array.IndexOf(months, preferredMonth);
        picker.Select(Math.Max(0, preferredIndex));
        picker.ItemSelected += index => {
            int month = picker.GetItemId((int)index);
            rememberMonth(month);
            Display(month);
        };
        Display(picker.GetSelectedId());
    }
}
