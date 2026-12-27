using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;

public partial class IndustryCampaignData
{
    public HashSet<string> PublishedAlerts { get; set; } = new();
}

public partial class GameManager
{
    // Office periods and incidents refer to the same saved facts as their respective industry desks.
    private sealed record IndustryInboxSource(string Kind, int Month = 0, string Detail = null, IndustryOfficeCycle Cycle = default, string IncidentKind = null,
        string Subject = null, double Value = 0, int Occurrence = 0);

    private enum IndustryAlertTone { Report, Amber, Red }
    private static readonly Color AlertRed = new("942f35"), AlertAmber = new("794a10");
    private static string IndustryToneText(IndustryAlertTone tone) => tone == IndustryAlertTone.Red
        ? Loc.UiText("红色急电", "Urgent dispatch") : Loc.UiText("琥珀简报", "Amber brief");
    private static void StyleIndustryAlertButton(Button button, IndustryAlertTone tone) =>
        BusinessButtonColors(button, tone == IndustryAlertTone.Red ? new Color("f8dedc") : new Color("ffedc2"),
            tone == IndustryAlertTone.Red ? AlertRed : AlertAmber);

    private static int IndustryRedPriority(IndustryInboxSource source) => (source?.Kind, source?.Detail) switch {
        ("rescue", _) => 100,
        ("insolvency", _) => 90,
        ("empire", "takeover") => 80,
        ("antitrust", _) => 70,
        ("audit", _) => 60,
        ("rollover", _) => 50,
        ("empire", "y2k") => 40,
        ("strike", _) => 30,
        ("empire", "bid_loss") => 20,
        ("technology", _) => 10,
        _ => 0
    };

    private static bool IsIndustryToast(IndustryInboxSource source) => source.Kind == "empire" &&
        source.Detail is "transition" or "rework" or "substitute_hiring";

    private static bool PermanentIndustryPublication(IndustryInboxSource source) =>
        source.Kind is "hardware-first" or "office" or "incident" or "board" || IsIndustryToast(source);

    private static string FactKey(IndustryInboxSource s) => "industry-fact:" + JsonSerializer.Serialize(s);
    // Remember publication separately from unread state, so acknowledging a live fact survives rescans and saves.
    private IndustryCampaignData _scannedAlertCampaign;
    private EmpireNotice _lastEmpireNotice;
    private int _scannedAlertMonth = -1;
    private (int Defaults, int Revision, IndustryCharter Charter) _scannedOffice;

    private readonly List<IndustryInboxSource> _closingIndustryNotices = new();

    private static string AuditAssetNoticeKey(IndustryDateAsset asset) => "industry-audit-asset:" +
        JsonSerializer.Serialize(new[] { asset.Kind, asset.Id });

    private void QueueIndustryAuditForNewExposure()
    {
        if (!IndustryAuditWindow) return;
        bool newExposure = false;
        foreach (var asset in Crisis.Assets.Where(asset => asset.Exposed))
            newExposure |= _publishedStudioReports.Add(AuditAssetNoticeKey(asset));
        if (!newExposure) return;
        // A new asset updates the outstanding audit and makes it eligible for the new month's dispatch.
        RemoveStudioEvent("industry-audit");
        QueueIndustryInbox(new("audit"));
    }

    private void QueueIndustryInbox(IndustryInboxSource source)
    {
        if (KernelPhase.HasValue && KernelPhase != IndustryKernelPhase.Chronicle)
        {
            if (!_closingIndustryNotices.Contains(source)) _closingIndustryNotices.Add(source);
            return;
        }
        RefreshIndustryInboxLanguage();
        if (MakeIndustryInboxEvent(source) is not { } item || item.Valid?.Invoke() == false) return;
        if (PermanentIndustryPublication(source) && !_publishedStudioReports.Add(FactKey(source))) return;
        if (!item.IndustryDecision && item.Tone != IndustryAlertTone.Red && !item.IsFlagshipReport)
        {
            if (!PermanentIndustryPublication(source) && !_publishedStudioReports.Add(FactKey(source))) return;
            EnqueueStudioEvent(item, published: true);
            return;
        }
        EnqueueStudioEvent(item);
    }

    // Called both when a notice is posted and when its view is restored. All actions stay inside button callbacks.
    private StudioEvent MakeIndustryInboxEvent(IndustryInboxSource source)
    {
        StudioEvent Decision(string title, Func<string> body, Func<bool> valid, StudioEventOption[] options,
            Action<VBoxContainer> form = null) => new(title, null, DeskTeal, options, "industry-" + source.Kind, valid)
            { CurrentMessage = body, BuildForm = form };
        StudioEventOption Open(string label, string tab) => StudioOption(label, () => ShowIndustryDesk(tab));

        StudioEvent item;
        switch (source.Kind)
        {
            case "lottery-prize":
                if (!LotteryNoticePending(source)) return null;
                string lotteryMessage = source.Detail == "deadline"
                    ? Loc.TrF("sim.lottery.claim_notice", (long)source.Value, LotteryDate(source.Month))
                    : Loc.TrF("sim.lottery.draw_notice", LotteryDate(source.Month), (long)source.Value);
                item = new(Loc.Tr("cashbook.tx.lottery_prize"), lotteryMessage, DeskTeal,
                    [OpenPending(() => LotteryBinder(true), Loc.Tr("cashbook.tx.lottery_prize"))],
                    FactKey(source), () => LotteryNoticePending(source));
                break;
            case "hardware-first":
                if (!int.TryParse(source.Detail, out int id) || Hardware.Products.Find(p => p.Id == id) is not { FirstSale: { } first } product ||
                    first.Month != source.Month) return null;
                item = new(product.Name, HardwareText("first.sale", first.Units, first.HardwareGross, first.NetCash), DeskMint, [],
                    "industry-hardware-first-" + id, null) { BuildForm = card => DrawHardwareReceipt(card, first), FactMonth = first.Month };
                break;
            case "office":
                var report = OfficePacing.Reports.FindLast(r => r.EndMonth == source.Month && r.Cycle == source.Cycle);
                if (report == null) return null;
                item = new(OfficeReportTitle(report), OfficeReportFigures(report), DeskTeal, [], FactKey(source), null) {
                    BuildForm = report.Cycle == IndustryOfficeCycle.Annual ? body => {
                        var chart = WorkspaceUi.Stack(5);
                        body.AddChild(chart);
                        DrawIndustryAnnualCash(chart, CalendarYearAt(report.EndMonth - 1), _res.AnnualCashHistory());
                    } : null,
                    FactMonth = Math.Max(0, report.EndMonth - 1)
                };
                break;
            case "incident":
                var incident = AllIndustryIncidents().FirstOrDefault(i => i.Starts == source.Month && (source.IncidentKind == null || i.Kind == source.IncidentKind));
                if (incident == null || source.Detail is not ("warning" or "active")) return null;
                string incidentKey = "industry-incident-" + incident.Starts + source.Detail;
                if (incident != Crisis.Incident) incidentKey += "-" + incident.Kind;
                item = new(CT("incident." + incident.Kind), IncidentMessage(incident, source.Detail, Loc.CurrentLang), DeskTeal, [],
                    incidentKey, () => AllIndustryIncidents().Contains(incident) && GameMonth < incident.Ends) {
                    FactMonth = source.Detail == "warning" ? incident.Warning : incident.Starts
                };
                break;
            case "audit":
                item = Decision(CT("audit"), () => CT("audit.window"), () => IndustryAuditWindow && Crisis.Assets.Any(a => a.Exposed && InstalledDateAsset(a)),
                    [OpenPending(() => ShowIndustryDesk("crisis"))]);
                break;
            case "date-choice":
                item = Decision(CT("dates"), DateChoiceDescription, () => DateChoiceOpen,
                    [new(CT("date.two"), () => ChooseIndustryDate(2)), new(CT("date.four"), () => ChooseIndustryDate(4))]);
                break;
            case "rollover":
                var milestone = Industry.Milestones.Find(m => m.Id == "y2k-rollover");
                if (milestone == null && (Crisis.Rollover == null || Crisis.RolloverRead)) return null;
                string title = milestone == null ? CT("rollover." + Crisis.Rollover) : Loc.TrF(milestone.Key, milestone.Names);
                item = Decision(title, PlayerRolloverReport, () => !Crisis.RolloverRead,
                    [StudioOption(CT("ack"), () => Crisis.RolloverRead = true)]);
                break;
            case "rescue":
                item = Decision(CT("rescue"), RescueDescription, () => IndustryRescueAwaitingDecision, RescueOptions());
                break;
            case "holiday":
                item = Decision(CT("holiday", Crisis.EffectiveHolidaySeasonYear), () => CT("holiday.offer", Crisis.HolidayTitle, HolidayBudget), () => HolidayOpen,
                    [new(CT("holiday.fund"), () => DecideHoliday(true), () => _res.Money >= HolidayBudget), new(CT("holiday.defer"), () => DecideHoliday(false))]);
                break;
            case "holiday-report":
                item = Decision(CT("holiday.result"), HolidayWaterfall, () => Crisis.HolidayReport && !Crisis.HolidayReportRead,
                    [StudioOption(CT("ack"), () => Crisis.HolidayReportRead = true)], BuildHolidayChart);
                break;
            case "governance":
                item = new(GT(source.Detail == "review.annual" ? "budget" : "review"), GT(source.Detail), DeskGold, [source.Detail is "review.annual" or "transition.offer" ? OpenPending(() => ShowIndustryDesk("governance"), GT("open")) : Open(GT("open"), "governance")],
                    "industry-governance:" + source.Month + ":" + source.Detail, () => source.Detail switch {
                         "review.annual" => GovernancePlanOpen && GameMonth == source.Month,
                         "transition.offer" => Gov.LastReview < 0 && CanChangeIndustryCharter(IndustryCharter.Independent),
                         _ => GameMonth == source.Month
                     });
                break;
            case "board":
                item = new(GT("board"), GT("board.request", GT("mandate." + source.Detail), CalendarYearAt(source.Month), source.Month % 12 + 1),
                    DeskGold, [Open(GT("open"), "governance")], FactKey(source), () => GameMonth < source.Month);
                break;
            case "technology":
                bool wall = TechRoadmap.WallIds.Contains(source.Detail) || TechRoadmap.IsOsWall(source.Detail);
                item = new(TechText("proposal." + source.Detail), wall ? TechText("wall." + source.Detail) : TechText("cto"), DeskTeal,
                    [OpenPending(() => ShowIndustryDesk("technology"), wall ? Loc.Tr("industry.tech.review") : null)], "industry.tech.review." + source.Detail,
                    () => CurrentTechNotices().Any(p => p.Id == source.Detail));
                break;
            case "empire":
                bool pending = source.Detail is "npe_claim" or "legal_policy" or "defect" or "takeover" or "y2k";
                var notice = new EmpireNotice(source.Month, EmpireSeverity.Brief, source.Detail, source.Subject, source.Value);
                string page = source.Detail switch { "y2k" or "transition" => "software", "takeover" or "bid_loss" or "defect" or "breach" => "world",
                    "legal_policy" or "npe_claim" or "frand" => "legal", "outage" => "cloud", "rework" => "org", _ => "history" };
                string subject = Enum.TryParse<EmpireKind>(notice.Subject, out var unit) ? EmpireName(unit) :
                    EmpireRules.Value.Products.FirstOrDefault(p => p.Id == notice.Subject) is { } productType ? BusinessText(productType.Zh, productType.En) : notice.Subject;
                void OpenEmpireNotice() => ShowEmpireDesk(page, Enum.TryParse<EmpireKind>(source.Subject, out var division) ? division : EmpireKind.Games);
                item = new(EmpireEvent(notice.Code) + (string.IsNullOrEmpty(subject) ? "" : " · " + subject), EmpireNoticeText(notice), DeskGold,
                    IsIndustryToast(source) ? [] : [pending ? OpenPending(OpenEmpireNotice) : StudioOption(ReviewAction, OpenEmpireNotice)],
                    FactKey(source), () => source.Detail switch {
                        "takeover" => Empire.BidUntil >= GameMonth, "npe_claim" => Empire.NpeDemandUntil >= GameMonth,
                        "legal_policy" => !Empire.LegalTutor, "defect" => Empire.Defect >= 0,
                        "y2k" => IndustryYear <= 2000 && Empire.Products.Any(product => product.Id == source.Subject && !product.Audited),
                        _ => GameMonth - source.Month < ReportLifetimeMonths
                    }) { FactMonth = source.Month };
                break;
            case "division":
                if (!Enum.TryParse<EmpireKind>(source.Detail, out var kind)) return null;
                item = new(EmpireName(kind) + " · " + Loc.UiText("工程方案审批", "Engineering approval"), EmpireName(kind), DeskGold,
                    [OpenPending(() => ShowEmpireDivision(kind))], FactKey(source), () => DivisionApprovalOpen(Empire.Find(kind), source.Month));
                break;
            case "equipment":
            case "design-win":
                bool equipment = source.Kind == "equipment";
                var part = equipment ? null : Hardware.Products.Find(p => p.Id.ToString() == source.Detail);
                if (!equipment && part == null) return null;
                item = new(equipment ? Loc.UiText("机台配额投标", "Equipment allocation bid") : Loc.UiText("定制芯片竞标", "Custom chip tender") + " · " + part.Name,
                    equipment ? Loc.UiText("年度机台配额已开放投标。", "The annual equipment allocation is open for bids.") : part.Name,
                    DeskGold, [OpenPending(() => { _hardwarePage = "engineeringSupply"; ShowIndustryDesk("hardware"); })],
                    FactKey(source), () => IndustryYear == source.Month && (equipment ? EquipmentBidOpen : DesignWinWindow(part)));
                break;
            case "strike":
                item = new(FrontierText("wall." + source.Detail), FrontierText("event.strike." + source.Detail, source.Subject), DeskGold,
                    [Open(ReviewAction, "endgame")], FactKey(source), () => GameMonth - source.Month < ReportLifetimeMonths);
                break;
            case "antitrust":
                item = new(RivalText("remedy.split"), RivalText("review", source.Detail), DeskGold,
                    [OpenPending(() => ShowIndustryDesk("rivals"))], FactKey(source), () => DivestitureOpen(source.Detail));
                break;
            case "insolvency":
                item = new(Loc.UiText("濒临破产", "Bankruptcy risk"), SolvencyStatus(), DeskGold,
                    [OpenPending(ShowFinancePanel, Loc.Tr("tasks.ledger"))], FactKey(source), () => Defaults == DefaultLimit - 1);
                break;
            default:
                return null;
        }
        item.Tone = IndustryNotificationTone(source);
        item.IndustryDecision = source.Kind switch {
            "empire" => source.Detail is "npe_claim" or "legal_policy" or "defect" or "takeover" or "y2k",
            "governance" => source.Detail is "review.annual" or "transition.offer",
            "holiday-report" or "rollover" or "board" or "strike" => false,
            _ => item.Options.Length > 0
        };
        // Only choices with an immediate resolution path may block the clock.
        // Audit exposure, solvency warnings and takeover defense may require more time or funds.
        item.UrgentDecision = item.IndustryDecision && source.Kind is ("rescue" or "date-choice" or "antitrust");
        item.IndustrySource = source;
        return item;
    }

    private IndustryAlertTone IndustryNotificationTone(IndustryInboxSource source) => source.Kind switch {
        "rescue" or "audit" or "strike" or "antitrust" or "insolvency" => IndustryAlertTone.Red,
        "technology" when TechRoadmap.WallIds.Contains(source.Detail) || TechRoadmap.IsOsWall(source.Detail) => IndustryAlertTone.Red,
        "empire" when source.Detail is "y2k" or "takeover" or "bid_loss" => IndustryAlertTone.Red,
        "rollover" when Crisis.Rollover == "recall" => IndustryAlertTone.Red,
        "empire" or "division" or "equipment" or "design-win" or "technology" or "board" or "governance" or "date-choice" or "holiday" or "rollover" => IndustryAlertTone.Amber,
        _ => IndustryAlertTone.Report
    };

    private static string ReviewAction => Loc.UiText("查看详情", "View details");

    private StudioEventOption OpenPending(Action open, string label = null) => new(label ?? ReviewAction, () => {
        CloseStudioEventDetail();
        open();
        return false; // Resolution is owned by the business state backing the notification.
    });

    private bool DivisionApprovalOpen(EmpireDivision d, int cycle)
    {
        if (d == null || d.Route != null || d.NextCycle != cycle || GameMonth < cycle || d.Weight <= 0 || Empire.Budget <= 0) return false;
        int count = Empire.Divisions.Sum(unit => unit.Staff) + _empMgr.Employees.Count;
        if (count < 100 || (!d.Zoom && (d.Auto || count >= 10000))) return false;
        int staff = d.Staff + (d.Kind == EmpireKind.Games ? (int)Math.Floor(_empMgr.Employees.Count * IndustryServiceLifeResearchShare) : 0);
        return staff - (d.Kind == EmpireKind.Software ? Empire.Products.Sum(p => p.Locked) : 0) >= 3;
    }

    private bool EquipmentBidOpen => HasIndustryCampaign && CanBidForEquipment(EquipmentReserve) &&
        (Hardware.Lines.Count > 0 || Hardware.Products.Any(p => !p.Retired && !p.Runout));

    private bool DesignWinWindow(IndustryHardwareProduct part) => TryQuoteDesignWin(part, out _, out _);

    private bool DivestitureOpen(string claimant) => claimant.Length > 0 && IndustryEndlessRuleEnabled("antitrust") &&
        MarketRivals.Complainant == claimant && CanDivestTo(claimant);

    // Older implementations remain researchable without becoming new alerts.
    private IEnumerable<TechProposal> CurrentTechNotices() =>
        IndustryTech.Proposals().Where(p => p.Benchmark >= IndustryYear);

    private IEnumerable<IndustryInboxSource> CurrentIndustryAlerts()
    {
        if (IndustryRescueAwaitingDecision) yield return new("rescue");
        if (DateChoiceOpen) yield return new("date-choice");
        if (GovernancePlanOpen) yield return new("governance", GameMonth, "review.annual");
        foreach (var proposal in CurrentTechNotices()) yield return new("technology", Detail: proposal.Id);
        foreach (var d in Empire.Divisions.Where(d => DivisionApprovalOpen(d, d.NextCycle)))
            yield return new("division", d.NextCycle, d.Kind.ToString());
        if (EquipmentBidOpen) yield return new("equipment", IndustryYear);
        foreach (var p in Hardware.Products.Where(DesignWinWindow)) yield return new("design-win", IndustryYear, p.Id.ToString());
        foreach (var race in Frontiers.Races.Where(r => r.StrikeMonth == GameMonth && IndustryEndlessRuleEnabled("rivals")))
            yield return new("strike", race.StrikeMonth, race.Wall, Subject: race.Studio);
        // Identical records can occur twice in the same close. Count them within their complete fact, not within the event type.
        var occurrences = new Dictionary<IndustryInboxSource, int>();
        foreach (var n in Empire.History.Where(n => n.Month == GameMonth && n.Level != EmpireSeverity.Chronicle))
        {
            var fact = new IndustryInboxSource("empire", n.Month, n.Code, Subject: n.Subject, Value: n.Value);
            int ordinal = occurrences.GetValueOrDefault(fact);
            occurrences[fact] = ordinal + 1;
            yield return fact with { Occurrence = ordinal };
        }
    }

    private void ScanIndustryAlerts()
    {
        foreach (var source in _closingIndustryNotices) QueueIndustryInbox(source);
        _closingIndustryNotices.Clear();
        var published = Industry.PublishedAlerts ?? new();
        var current = new HashSet<string>();
        foreach (var source in CurrentIndustryAlerts())
        {
            string key = FactKey(source);
            current.Add(key);
            if (!published.Contains(key)) QueueIndustryInbox(source);
        }
        Industry.PublishedAlerts = current;
        _lastEmpireNotice = Empire.History.LastOrDefault();
        _scannedOffice = (Defaults, _empireRevision, Gov.Charter);
        _scannedAlertMonth = GameMonth;
        _scannedAlertCampaign = Industry;
    }

    private void RefreshIndustryAlertsAfterLoad()
    {
        if (!HasIndustryCampaign || !HasStudioClock || _devMgr == null || Kernel.InFlight.HasValue) return;
        RestoreResearchFundingNotices();
        ShowLoadedResearchPlanNotice();
        if (_scannedAlertCampaign != Industry || _scannedAlertMonth != GameMonth || _scannedOffice != (Defaults, _empireRevision, Gov.Charter) ||
            !ReferenceEquals(_lastEmpireNotice, Empire.History.LastOrDefault()))
            ScanIndustryAlerts();
    }

    private string IncidentMessage(IndustryIncident incident, string stage, int language) =>
        Loc.FormatForLanguage(language, "industry.crisis.incident." + stage, CalendarYearAt(incident.Starts), incident.Starts % 12 + 1);

    // Match the title and figures that the snapshot-only save format actually wrote.
    private string LegacyOfficeTitle(IndustryOfficeReport report, int lang)
    {
        int last = report.EndMonth - 1;
        return Loc.FormatForLanguage(lang, "industry.pacing.report." + PacingCycleKey(report.Cycle), CalendarYearAt(last), last % 12 / 3 + 1);
    }

    private static string LegacyOfficeFigures(IndustryOfficeReport report, int lang)
    {
        string totals = Loc.FormatForLanguage(lang, "industry.pacing.figures", report.Revenue, report.Expense, report.Revenue - report.Expense);
        int period = IndustryPacingState.Period(report.Cycle);
        return report.Months == period ? totals : Loc.FormatForLanguage(lang, "industry.pacing.partial", report.Months, period, totals);
    }

    // Old saves have neither a language nor a source tag. Require the complete original rendering AND its backing record.
    private IndustryInboxSource LegacyIndustrySource(StudioReport saved)
    {
        if (saved.Title == null || saved.Message == null) return null;
        if (saved.Important && saved.Color == DeskMint.ToHtml())
        {
            foreach (var product in Hardware.Products)
            {
                if (product.FirstSale is not { } sale || product.Name != saved.Title ||
                    !_restoredEventMonths.ContainsKey("industry-hardware-first-" + product.Id) || saved.CreatedMonth.HasValue && saved.CreatedMonth != sale.Month) continue;
                for (int lang = 0; lang < Loc.LangNames.Length; lang++)
                    if (saved.Message == Loc.FormatForLanguage(lang, HardwarePrefix + "first.sale", sale.Units, sale.HardwareGross, sale.NetCash))
                        return new("hardware-first", sale.Month, product.Id.ToString());
            }
        }
        if (saved.Important || saved.Color != DeskTeal.ToHtml()) return null;
        foreach (var incident in AllIndustryIncidents())
        {
            foreach (string stage in new[] { "warning", "active" })
            {
                int posted = stage == "warning" ? incident.Warning : incident.Starts;
                if (saved.CreatedMonth.HasValue && saved.CreatedMonth != posted) continue;
                for (int lang = 0; lang < Loc.LangNames.Length; lang++)
                    if (saved.Title == Loc.TrForLanguage(lang, "industry.crisis.incident." + incident.Kind) &&
                        saved.Message == IncidentMessage(incident, stage, lang)) return new("incident", incident.Starts, stage, IncidentKind: incident.Kind);
            }
        }
        if (Industry.Pacing == null) return null;
        foreach (var report in Industry.Pacing.Reports.AsEnumerable().Reverse())
        {
            if (saved.CreatedMonth < report.EndMonth) continue;
            for (int lang = 0; lang < Loc.LangNames.Length; lang++)
                if (saved.Title == LegacyOfficeTitle(report, lang) && saved.Message == LegacyOfficeFigures(report, lang))
                    return new("office", report.EndMonth, Cycle: report.Cycle);
        }
        return null;
    }

    private void RefreshIndustryInboxLanguage()
    {
        if (_inboxLanguage == Loc.CurrentLang) return;
        _inboxLanguage = Loc.CurrentLang;
        for (int i = 0; i < _studioEvents.Count; i++)
        {
            var previous = _studioEvents[i];
            if (previous.IndustrySource == null || MakeIndustryInboxEvent(previous.IndustrySource) is not { } item) continue;
            item.CreatedMonth = previous.CreatedMonth;
            item.Announced = previous.Announced;
            _studioEvents[i] = item;
            if (previous == _openStudioEvent || previous == _resumeIndustryDetail)
            {
                if (previous == _openStudioEvent) CloseStudioEventDetail();
                _resumeIndustryDetail = item;
            }
        }
        StudioMessagesChanged();
    }
}
