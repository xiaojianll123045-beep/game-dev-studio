using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    internal sealed record StudioEventOption(string Label, Func<bool> Apply, Func<bool> Available = null,
        string Preview = null, Func<string> Result = null);
    private sealed class StudioEvent(string title, string message, Color accent, StudioEventOption[] options,
        string key, Func<bool> valid)
    {
        public IndustryReplayNotice Notice { get; init; }
        public string ShortTitle => Notice == null ? title : Loc.Tr(Notice.TitleKey);
        public string Title => Tone == IndustryAlertTone.Report ? ShortTitle : IndustryToneText(Tone) + " · " + ShortTitle;
        public string Message => CurrentMessage?.Invoke() ?? Notice?.Message() ?? message;
        public Func<string> CurrentMessage { get; init; }
        public IndustryInboxSource IndustrySource { get; set; }
        public IndustryAlertTone Tone { get; set; }
        public Color Accent => Tone switch { IndustryAlertTone.Red => AlertRed, IndustryAlertTone.Amber => AlertAmber, _ => accent };
        public bool StopsDecisionSeek => IndustrySource == null ? Options.Length > 0 : IndustryDecision;
        public bool IndustryDecision { get; set; }
        public StudioEventOption[] Options { get; } = options;
        public string Key { get; } = key;
        public Func<bool> Valid { get; } = valid;
        public int CreatedMonth { get; set; }
        private readonly bool _important;
        public bool Important { get => _important || Tone == IndustryAlertTone.Red; init => _important = value; }
        public bool UrgentDecision { get; set; }
        public bool Announced { get; set; }
        public Action<VBoxContainer> BuildForm { get; init; }
        public bool IsFlagshipReport => IndustrySource?.Kind == "holiday-report";
        public bool OpensAutomatically => UrgentDecision || Tone == IndustryAlertTone.Red ||
            IsFlagshipReport && GlobalSettings.ReportPopupsEnabled ||
            IndustrySource == null && Important && (GlobalSettings.ReportPopupsEnabled || Options.Length > 0 || BuildForm != null);
        public bool NeedsAttention => OpensAutomatically && !Announced;
        public string ReportType { get; init; }
        public string ReportSubtype { get; init; }
        public int? FactMonth { get; init; }
        public bool CanMarkRead => Options.Length == 0 && !StopsDecisionSeek &&
            (BuildForm == null || IndustrySource?.Kind is "office" or "hardware-first");
    }

    private sealed record StudioReport(string Title, string Message, string Color, int? CreatedMonth = null, bool Important = false,
        IndustryInboxSource IndustrySource = null, bool Announced = false, bool Open = false, bool Literal = false,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IndustryReplayNotice Notice = null,
        string Key = null, string ReportType = null, string ReportSubtype = null, int? FactMonth = null);
    private StudioEvent _resumeIndustryDetail;
    private int _inboxLanguage = Loc.CurrentLang;
    internal const int ReportLifetimeMonths = 2;
    private const int UnreadReportLimit = 8;
    private const float StudioMessagesTop = 240;
    private const float StudioMessageGap = 10;
    private const float StudioMessageRowHeight = 34;
    private const int StudioMessageSpacing = 5;
    private Dictionary<string, int> _restoredEventMonths = new();
    private HashSet<string> _restoredAnnouncedEvents = new();
    private HashSet<string> _publishedStudioReports = new();
    private int? _lastRedPresentationMonth;

    private static (string Type, string Subtype, int Month)? StudioNotificationGroup(StudioEvent item)
    {
        if (item.Notice is { } replay) return ("replay", replay.TitleKey, item.CreatedMonth);
        if (item.IndustrySource is { } source)
        {
            string subtype = source.Kind switch {
                "empire" or "governance" or "technology" => source.Detail,
                "incident" => source.IncidentKind + "/" + source.Detail,
                "office" => source.Cycle.ToString(),
                _ => null
            };
            return ("industry/" + source.Kind, subtype, item.FactMonth ?? item.CreatedMonth);
        }
        string type = item.ReportType ?? (item.Key switch {
            "fan-petition" => "fan-petition",
            null => null,
            var key when key.Contains(':') => key[..key.IndexOf(':')],
            _ => null
        });
        return type == null ? null : (type, item.ReportSubtype, item.FactMonth ?? item.CreatedMonth);
    }

    private bool IsInboxBackedMonthAlert(IndustryMonthEvent entry) => entry.Payload switch {
        StudioEvent item => item.IndustrySource != null,
        IndustryInboxSource => true,
        _ => false
    };

    private bool IsPendingStudioRed(StudioEvent item) => item.Tone == IndustryAlertTone.Red &&
        item != _openStudioEvent && item.Valid?.Invoke() != false;

    private int PendingStudioRedCount => _studioEvents.Count(IsPendingStudioRed);

    private static int StudioRedPriority(StudioEvent item)
    {
        if (item.ReportType != "month-dispatch") return IndustryRedPriority(item.IndustrySource);
        return item.Key?.Split('/').LastOrDefault()?.Split(':')[0] switch {
            "cash" => 90, "takeover" => 80, "respin" => 20, "ai-breakthrough" => 10, _ => 0
        };
    }

    private StudioEvent NextUrgentStudioEvent() => _studioEvents
        .Where(item => ShouldPauseForStudioEvent(item) && !item.Announced)
        .OrderByDescending(item => IndustryRedPriority(item.IndustrySource)).FirstOrDefault();

    private StudioEvent NextStudioRedEvent() => _lastRedPresentationMonth == GameMonth ? null :
        _studioEvents.FirstOrDefault(item => item.Tone == IndustryAlertTone.Red && !item.UrgentDecision &&
            item.NeedsAttention && item.Valid?.Invoke() != false);
    private float _studioNoticeHeight;
    private readonly List<StudioEvent> _studioEvents = new();
    private readonly Dictionary<StudioEvent, Button> _studioMessageButtons = new();
    private Panel _studioMessages;
    private Label _studioMessageCount;
    private Label _studioMessageEmpty;
    private VBoxContainer _studioMessageRows;
    private bool _studioMessagesDirty;
    private DragPanel _studioEventDetail;
    private StudioEvent _openStudioEvent;
    private bool _applyingStudioOption;
    private readonly List<(Button button, Func<bool> available)> _studioOptionStates = new();
    private DragPanel _studioTaskWindow;
    private VBoxContainer _studioTaskRows;
    private readonly record struct TaskSnapshot(int GuideStep, bool EmptyRoster = false, bool NeedsTeam = false,
        float CashShortfall = 0, string GuideTopic = null, bool WaitingForDelivery = false, bool CanResumeDelivery = false);
    private TaskSnapshot _taskSnapshot;

    internal static StudioEventOption StudioOption(string label, Action apply) => new(label, () => {
        apply?.Invoke();
        return true;
    });

    internal void QueueStudioEvent(string title, string message, Color color, params StudioEventOption[] options) =>
        QueueStudioEvent(null, null, title, message, color, options);

    internal void QueueStudioEvent(string key, Func<bool> valid, string title, string message, Color color,
        params StudioEventOption[] options)
    {
        AddStudioEvent(key, valid, title, message, color, options, false);
    }

    internal void ShowImportantEvent(string title, string message, Color color, params StudioEventOption[] options) =>
        AddStudioEvent(null, null, title, message, color, options, true);

    internal void AddStudioEvent(string key, Func<bool> valid, string title, string message, Color color,
        StudioEventOption[] options, bool important, Action<VBoxContainer> buildForm = null, bool? urgentDecision = null)
    {
        var choices = options.Where(option => !string.IsNullOrWhiteSpace(option.Label)).ToArray();
        // A blocking event must offer a way to act without advancing the month.
        bool urgent = urgentDecision == true ? choices.Length > 0 || buildForm != null : urgentDecision == null && important && choices.Length > 0;
        EnqueueStudioEvent(new(title, message, color, choices, key, valid) {
            Important = important, BuildForm = buildForm, UrgentDecision = urgent
        });
    }

    internal void QueueStudioReport(string type, string subtype, int month, string fact, string title, string message, Color color)
    {
        string key = "studio-report:" + JsonSerializer.Serialize(new[] { type, subtype, fact });
        if (!_publishedStudioReports.Add(key)) return;
        EnqueueStudioEvent(new(title, message, color, [], key, null) { ReportType = type, ReportSubtype = subtype, FactMonth = month }, published: true);
    }

    private void EnqueueStudioEvent(StudioEvent item, bool published = false)
    {
        if (item == null || (item.Important || item.Tone == IndustryAlertTone.Red) && _gameOver) return;
        if (item.Valid?.Invoke() == false) return;
        bool actionable = item.IndustrySource == null ? item.Options.Length > 0 || item.BuildForm != null : item.IndustryDecision;
        if (!actionable && !item.Important && item.Tone != IndustryAlertTone.Red && !item.IsFlagshipReport &&
            item.ReportType is not ("insurance" or "ai-difficulty"))
            if (!published && item.Key != null && !_publishedStudioReports.Add(item.Key)) return;
        if (item.Key is { } key)
        {
            _studioEvents.RemoveAll(e => e.Key == key && e.Valid?.Invoke() == false);
            if (_studioEvents.Any(e => e.Key == key)) return;
        }
        item.CreatedMonth = item.Key != null && _restoredEventMonths.Remove(item.Key, out int month) ? month : GameMonth;
        if (item.Key != null && _restoredAnnouncedEvents.Remove(item.Key) && !item.UrgentDecision) item.Announced = true;
        _studioEvents.Add(item);
        TrimStudioReports();
        StudioMessagesChanged();
    }

    private bool MarkStudioEventRead(StudioEvent item)
    {
        if (!item.CanMarkRead || !_studioEvents.Remove(item)) return false;
        RecordRailHistory(item);
        StudioMessagesChanged();
        return true;
    }

    private int MarkStudioReportsRead()
    {
        foreach (var item in _studioEvents.Where(i => i.CanMarkRead)) RecordRailHistory(item);
        int count = _studioEvents.RemoveAll(item => item.CanMarkRead);
        if (count > 0) StudioMessagesChanged();
        return count;
    }

    private void TrimStudioReports()
    {
        var reports = _studioEvents.Where(e => e.ReportType is not ("insurance" or "month-dispatch") && !e.OpensAutomatically && e.CanMarkRead && e != _openStudioEvent && e != _resumeIndustryDetail).ToArray();
        foreach (var report in reports.Take(Math.Max(0, reports.Length - UnreadReportLimit)))
        { RecordRailHistory(report); _studioEvents.Remove(report); }
    }

    private bool ShouldPauseForStudioEvent(StudioEvent item) => !_gameOver && item.UrgentDecision &&
        item.Valid?.Invoke() != false;

    // Urgency is independent of color, display preferences, acknowledgement and popup limits.
    private bool ImportantEventWaiting => _studioEvents.Any(ShouldPauseForStudioEvent);

    internal bool WasStudioEventPending(string key) => _restoredEventMonths.ContainsKey(key);

    internal void RemoveStudioEvent(string key)
    {
        if (_studioEvents.RemoveAll(item => item.Key == key) == 0) return;
        StudioMessagesChanged();
    }

    private string SaveStudioEventMonths() => JsonSerializer.Serialize(_studioEvents.Where(e => e.Key != null)
        .Where(e => e.Valid?.Invoke() != false).ToDictionary(e => e.Key, e => e.CreatedMonth));

    private string SaveStudioNotificationState() => JsonSerializer.Serialize(new {
        RedPresentationMonth = _lastRedPresentationMonth,
        Announced = _studioEvents.Where(e => e.Key != null && e.Announced && e.Valid?.Invoke() != false).Select(e => e.Key),
        PublishedReports = _publishedStudioReports.Order(StringComparer.Ordinal)
    });

    private sealed record StudioNotificationState(int? RedPresentationMonth, string[] Announced, string[] PublishedReports);

    private string SaveStudioInbox() => JsonSerializer.Serialize(_studioEvents
        .Where(item => item.Valid?.Invoke() != false && (item.IndustrySource != null || item.CanMarkRead))
        .Select(item => item.IndustrySource != null
            ? new StudioReport(null, null, item.Accent.ToHtml(), item.CreatedMonth, item.Important, item.IndustrySource,
                item.Announced, item == _openStudioEvent || item == _resumeIndustryDetail)
            : new StudioReport(item.Notice == null ? item.Title : null, item.Notice == null ? item.Message : null,
                item.Accent.ToHtml(), item.CreatedMonth, item.Important, Announced: item.Announced, Literal: true, Notice: item.Notice,
                Key: item.Key, ReportType: item.ReportType, ReportSubtype: item.ReportSubtype, FactMonth: item.FactMonth)));

    private static (Dictionary<string, int> Months, StudioReport[] Reports) ReadStudioInbox(JsonElement save)
    {
        var months = save.TryGetProperty("studioEventMonths", out var ages) && ages.ValueKind == JsonValueKind.Object
            ? ages.Deserialize<Dictionary<string, int>>() : null;
        var reports = save.TryGetProperty("studioInbox", out var data) && data.ValueKind == JsonValueKind.Array
            ? data.Deserialize<StudioReport[]>() : null;
        return (months ?? new(), reports ?? Array.Empty<StudioReport>());
    }

    private InsuranceMemoEntry ReadInsuranceInboxMemo(StudioReport report)
    {
        const string prefix = "studio-report:";
        if (report.Key?.StartsWith(prefix, StringComparison.Ordinal) != true) return null;
        try
        {
            if (JsonSerializer.Deserialize<string[]>(report.Key[prefix.Length..]) is not ["insurance", var kind, var fact] ||
                kind != report.ReportSubtype || fact == null ||
                JsonSerializer.Deserialize<string[]>(fact) is not [string incidentId, var policyId] ||
                !_insurance.Incidents.ContainsKey(incidentId)) return null;
            return new(BusinessDay, _res.Money, kind, incidentId, policyId);
        }
        catch (JsonException) { return null; }
    }

    private void RestoreStudioInbox(JsonElement save)
    {
        var inbox = ReadStudioInbox(save);
        CloseStudioEventDetail();
        _resumeIndustryDetail = null;
        _studioEvents.Clear();
        _inboxLanguage = Loc.CurrentLang;
        _restoredEventMonths = inbox.Months;
        var state = save.TryGetProperty("studioNotificationState", out var stateJson) && stateJson.ValueKind == JsonValueKind.Object
            ? stateJson.Deserialize<StudioNotificationState>() : null;
        // Legacy keyed choices only recorded their month. Keep their actions accessible without replaying old reminders.
        _restoredAnnouncedEvents = new(state?.Announced ?? (state == null ? inbox.Months.Keys.ToArray() : []));
        _publishedStudioReports = new(state?.PublishedReports ?? []);
        _lastRedPresentationMonth = state?.RedPresentationMonth;
        _closingIndustryNotices.Clear();
        _scannedAlertCampaign = null;
        var restoredByKey = new Dictionary<string, StudioEvent>();
        foreach (var report in inbox.Reports)
        {
            if (report == null) continue;
            var source = report.IndustrySource ?? (report.Literal ? null : LegacyIndustrySource(report));
            if (source != null && PermanentIndustryPublication(source)) _publishedStudioReports.Add(FactKey(source));
            if (state == null && source?.Kind == "audit")
                _publishedStudioReports.UnionWith(Crisis.Assets.Where(asset => asset.Exposed).Select(AuditAssetNoticeKey));
            if (source != null && IsIndustryToast(source)) continue;
            var item = source == null ? null : MakeIndustryInboxEvent(source);
            if (source != null && source.Kind != "lottery-prize" && item?.IndustryDecision == false)
                _publishedStudioReports.Add(FactKey(source));
            if (source?.Kind == "lottery-prize" && item == null) continue;
            if (item == null)
            {
                InsuranceMemoEntry insurance = null;
                if (report.ReportType == "insurance" && (report.ReportSubtype is "incident" or "paid" or "denied" or "payable"))
                {
                    if (report.Key != null) _publishedStudioReports.Add(report.Key);
                    insurance = ReadInsuranceInboxMemo(report);
                    // Do not display stale literal bodies if their source no longer exists.
                    if (insurance == null || HideMitigationReport(insurance.Kind, _insurance.Incidents[insurance.IncidentId])) continue;
                }
                var notice = report.Notice ?? LegacyHealthNotice(report);
                if (notice?.TitleKey == "ach.unlock_title") continue;
                if (insurance == null && notice == null && (report.Title == null || report.Message == null)) continue;
                item = new(insurance == null ? report.Title : InsuranceName(insurance.Kind), report.Message,
                    new Color(report.Color ?? "687b85"), [], report.Key, null) {
                    Important = report.Important, Notice = notice, ReportType = report.ReportType,
                    CurrentMessage = insurance == null ? null : () => InsuranceMemoText(insurance),
                    ReportSubtype = report.ReportSubtype, FactMonth = report.FactMonth
                };
                if (report.ReportType != null && report.Key != null) _publishedStudioReports.Add(report.Key);
            }
            if (state == null && item.Tone == IndustryAlertTone.Red && !item.UrgentDecision && (report.Announced || report.Open))
                _lastRedPresentationMonth = Math.Max(_lastRedPresentationMonth ?? -1, report.Open ? GameMonth : report.CreatedMonth ?? GameMonth);
            if (item.Key != null && restoredByKey.TryGetValue(item.Key, out var prior))
            {
                prior.Announced |= !prior.UrgentDecision && (report.Announced || report.Open);
                continue;
            }
            if (item.Key != null) restoredByKey.Add(item.Key, item);
            item.CreatedMonth = report.CreatedMonth ?? GameMonth;
            item.Announced = !item.UrgentDecision && (report.Announced || report.Open);
            _studioEvents.Add(item);
        }
        foreach (string key in restoredByKey.Keys)
        {
            _restoredEventMonths.Remove(key);
            _restoredAnnouncedEvents.Remove(key);
        }
        TrimStudioReports();
        StudioMessagesChanged();
    }

    private void BuildStudioMessages()
    {
        RefreshIndustryInboxLanguage();
        BuildRail();
        RenderStudioMessages();
    }

    private void ReserveStudioNoticeSpace(float height)
    {
        _studioNoticeHeight = height;
        FitStudioMessages();
    }

    private void FitStudioMessages() => FitRail();

    private void StudioMessagesChanged()
    {
        _studioAttentionRetryAt = 0;
        if (IndustryHeadless) return;
        RefreshDesktopInboxCount();
        _refreshDesktopInbox?.Invoke();
        if (_studioMessagesDirty) return;
        _studioMessagesDirty = true;
        Callable.From(RenderStudioMessages).CallDeferred();
    }

    private void ExpireStudioEvents()
    {
        foreach (var item in _studioEvents.Where(item => item.Valid?.Invoke() == false || ((!item.OpensAutomatically || item.Announced) && item != _openStudioEvent && item != _resumeIndustryDetail &&
            item.ReportType != "insurance" && item.CanMarkRead && GameMonth - item.CreatedMonth >= ReportLifetimeMonths)).ToArray())
        { RecordRailHistory(item); _studioEvents.Remove(item); StudioMessagesChanged(); }
    }

    private ulong _studioEventExpiryAt;
    private ulong _studioAttentionRetryAt;
    private ulong _studioTaskRefreshAt;

    private void RefreshStudioInboxBadge()
    {
        RefreshIndustryInboxLanguage();
        RefreshIndustryAlertsAfterLoad();
        ulong now = Time.GetTicksMsec();
        if (_studioEvents.Count > 0 && (IndustryHeadless || now >= _studioEventExpiryAt))
        {
            ExpireStudioEvents();
            _studioEventExpiryAt = now + 200;
        }
        if (_openStudioEvent != null && !_studioEvents.Contains(_openStudioEvent)) CloseStudioEventDetail();
        if (_studioEvents.Count > 0 && (IndustryHeadless || _resumeIndustryDetail != null || now >= _studioAttentionRetryAt) &&
            !_gameOver && CanUseDeskWindows &&
            _uiLayer?.HasNode("ReleaseReviewOverlay") != true)
        {
            if (_resumeIndustryDetail is { } pending && !_studioEvents.Contains(pending)) _resumeIndustryDetail = null;
            StudioEvent next = null;
            if (_openStudioEvent?.UrgentDecision != true)
                next = NextUrgentStudioEvent();
            if (next == null && _openStudioEvent?.OpensAutomatically != true)
            {
                next = _resumeIndustryDetail;
                // Don't interrupt a business page while the player resolves a blocking choice there.
                if (next == null && !ImportantEventWaiting)
                    next = NextStudioRedEvent() ?? _studioEvents.FirstOrDefault(e =>
                        e.Tone != IndustryAlertTone.Red && e.NeedsAttention && e.Valid?.Invoke() != false);
            }
            // Back off empty searches. A newly queued message resets the retry time.
            if (next == null) _studioAttentionRetryAt = now + 150;
            else
            {
                bool resuming = next == _resumeIndustryDetail;
                if (resuming) _resumeIndustryDetail = null;
                OpenStudioEventDetail(next);
                if (!resuming && _openStudioEvent == next && next.Tone == IndustryAlertTone.Red && !next.UrgentDecision)
                    _lastRedPresentationMonth = GameMonth;
            }
        }
        foreach (var (button, available) in _studioOptionStates)
            if (IsInstanceValid(button)) button.Disabled = !available();
        if (Alive(_studioTaskWindow) && _studioTaskWindow.IsVisibleInTree() &&
            (_taskSnapshot.GuideStep != _tutorialMgr.DisplayStep || (!_browseTutorial && now >= _studioTaskRefreshAt)))
        {
            var snapshot = ReadTaskSnapshot();
            _studioTaskRefreshAt = now + 250;
            if (_taskSnapshot != snapshot) RenderStudioTasks(snapshot);
        }
    }

    private void RenderStudioMessages()
    {
        _studioMessagesDirty = false;
        if (!IsInstanceValid(_studioMessages) || !_studioMessages.IsInsideTree()) return;
        if (_openStudioEvent != null && !_studioEvents.Contains(_openStudioEvent)) CloseStudioEventDetail();
        RenderRail(CollectRailItems());
    }

    private void CloseStudioEventDetail()
    {
        bool red = _openStudioEvent?.Tone == IndustryAlertTone.Red;
        var window = _studioEventDetail;
        _studioEventDetail = null;
        _openStudioEvent = null;
        _studioOptionStates.Clear();
        if (IsInstanceValid(window) && !window.IsQueuedForDeletion()) CloseManagementPanel(window);
        _studioAttentionRetryAt = 0;
        if (red) StudioMessagesChanged();
    }

    private void OpenStudioEventDetail(StudioEvent item, bool fromInbox = false)
    {
        if (!CanUseDeskWindows || !_studioEvents.Contains(item)) return;
        if (!fromInbox &&
            _openStudioEvent?.OpensAutomatically == true && (!item.UrgentDecision || _openStudioEvent.UrgentDecision) && _openStudioEvent != item &&
            Alive(_studioEventDetail) && _studioEvents.Contains(_openStudioEvent))
        {
            RaiseManagementPanel(_studioEventDetail);
            return;
        }
        if (item.Valid != null && !item.Valid())
        {
            _studioEvents.Remove(item);
            StudioMessagesChanged();
            return;
        }
        if (_openStudioEvent == item && IsInstanceValid(_studioEventDetail) && !_studioEventDetail.IsQueuedForDeletion())
        {
            RaiseManagementPanel(_studioEventDetail);
            return;
        }

        CloseStudioEventDetail();
        if (IndustryHeadless)
        {
            _openStudioEvent = item;
            item.Announced = true;
            return;
        }
        bool plainReport = item.Options.Length == 0 && item.BuildForm == null;
        // Plain reports should hug their content; actionable forms retain their
        // larger working area. Long report text remains scrollable below.
        var window = MakeWorkspaceWindow(item.Title, item.BuildForm == null ? new(550, 300) : new(550, 460), new(320, plainReport ? 120 : 220));
        window.Name = "StudioEventDetail";
        if (item.BuildForm == null && (fromInbox || !item.OpensAutomatically)) RegisterLesson(window, "inbox", "page.inbox");
        _studioEventDetail = window;
        _openStudioEvent = item;
        item.Announced = true;
        if (item.Tone == IndustryAlertTone.Red) StudioMessagesChanged();
        if (item.OpensAutomatically) window.GetNodeOrNull<Button>("WindowMinimize")?.Hide();
        window.TreeExiting += () => {
            if (_studioEventDetail != window) return;
            _studioEventDetail = null;
            _openStudioEvent = null;
            _studioOptionStates.Clear();
            _studioAttentionRetryAt = 0;
            if (item.IndustrySource != null && _inboxLanguage != Loc.CurrentLang) _resumeIndustryDetail = item;
            else if (MarkStudioEventRead(item)) return;
            if (item.Tone == IndustryAlertTone.Red) StudioMessagesChanged();
        };
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var content = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 11);
        scroll.AddChild(content);
        content.AddChild(new ColorRect { Color = item.Tone == IndustryAlertTone.Report ? DeskTeal.Lerp(item.Accent, .6f) : item.Accent, CustomMinimumSize = new(0, 3),
            MouseFilter = Control.MouseFilterEnum.Ignore });
        if (EventResourceText.HasAmounts(item.Message))
            content.AddChild(EventResourceText.Format(item.Message, 15, DeskInk, content.GetThemeDefaultFont()));
        else content.AddChild(StudioInboxText(item.Message, 15, DeskInk));
        item.BuildForm?.Invoke(content);
        if (item.Key == FanPetitionEventKey) BuildFanPetitionRequirements(content, ActiveFanPetition);
        float insets = scroll.OffsetTop - scroll.OffsetBottom;
        BoxContainer footer = null;
        if (item.Options.Length == 0)
        {
            var layout = new VBoxContainer();
            window.AddChild(layout);
            layout.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            layout.OffsetLeft = scroll.OffsetLeft;
            layout.OffsetRight = scroll.OffsetRight;
            layout.OffsetTop = scroll.OffsetTop;
            layout.OffsetBottom = scroll.OffsetBottom;
            layout.AddThemeConstantOverride("separation", 8);
            scroll.Reparent(layout, false);
            scroll.SizeFlagsVertical = Control.SizeFlags.ExpandFill;

            insets += layout.GetThemeConstant("separation");
            footer = new BoxContainer { Name = "ReportActions" };
            footer.AddThemeConstantOverride("separation", 8);
            layout.AddChild(footer);
            Button ActionButton(string key, string name, Action apply)
            {
                var option = item.BuildForm != null && !item.CanMarkRead
                    ? new StudioEventOption(Loc.Tr(key), () => {
                        CloseStudioEventDetail();
                        return false; // Only the form can resolve this event.
                    })
                    : StudioOption(Loc.Tr(key), apply);
                var button = Theme.CreateButton(option.Label, () => ApplyStudioEventOption(item, option));
                button.Name = name;
                button.Alignment = HorizontalAlignment.Center;
                button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                button.CustomMinimumSize = new(0, 36);
                BusinessButtonColors(button, apply == null ? DeskTeal : BusinessFieldFill, apply == null ? Colors.White : DeskInk);
                footer.AddChild(button);
                return button;
            }
            var acknowledge = ActionButton("ui.got_it", "AcknowledgeReport", null);
            if (item.IndustrySource == null && item.BuildForm == null && item.Tone != IndustryAlertTone.Red && GlobalSettings.ReportPopupsEnabled)
            {
                var mute = ActionButton("ui.dont_notify_again", "MuteReportPopups", () => {
                    GlobalSettings.ReportPopupsEnabled = false;
                    GlobalSettings.Save();
                    TrimStudioReports();
                });
                mute.TooltipText = Loc.Tr("set.report_popups_hint");
                float LabelWidth(Button button) => button.GetThemeFont("font").GetStringSize(button.Text,
                    fontSize: button.GetThemeFontSize("font_size")).X + button.GetThemeStylebox("normal").GetMinimumSize().X;
                void FitActions() => footer.Vertical = layout.Size.X < 2 * Mathf.Max(LabelWidth(acknowledge), LabelWidth(mute)) + 8;
                layout.Resized += FitActions;
                FitActions();
            }
        }
        else
        {
            var answers = new VBoxContainer();
            answers.AddThemeConstantOverride("separation", 7);
            content.AddChild(answers);
            foreach (var option in item.Options)
            {
                var button = CreateStudioAnswer(item, option);
                if (item.Tone != IndustryAlertTone.Report) StyleIndustryAlertButton(button, item.Tone);
                else if (item.BuildForm != null) WorkspaceUi.ButtonStyle(button, primary: option == item.Options[0]);
                if (option.Preview == null) answers.AddChild(button);
                else
                {
                    var card = WorkspaceUi.Card(answers);
                    card.AddChild(button);
                    card.AddChild(WorkspaceUi.Text(option.Preview, 13, DeskSlate));
                }
            }
        }
        if (item.Options.Length > 0)
        {
            float top = scroll.OffsetTop;
            scroll.OffsetTop = top + 8;
            var motion = scroll.CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            motion.TweenProperty(scroll, "offset_top", top, .20f);
        }
        // Let layout restoration and nested cards finish wrapping before measuring once.
        GetTree().Connect(SceneTree.SignalName.ProcessFrame, Callable.From(() => {
            if (_studioEventDetail != window || !IsInstanceValid(window) || window.IsQueuedForDeletion() || !window.IsInsideTree()) return;
            float height = insets + content.GetCombinedMinimumSize().Y + 6;
            if (footer != null) height += footer.GetCombinedMinimumSize().Y;
            window.FitInitialContentHeight(plainReport ? height : Mathf.Max(window.Size.Y, height));
        }), (uint)(GodotObject.ConnectFlags.OneShot | GodotObject.ConnectFlags.Deferred));
        AnimateStudioMessage(window, .18f, .52f);
    }

    private Button CreateStudioAnswer(StudioEvent item, StudioEventOption option)
    {
        var answer = Theme.CreateButton(option.Label, () => ApplyStudioEventOption(item, option));
        answer.Alignment = HorizontalAlignment.Left;
        answer.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        answer.CustomMinimumSize = new(0, 36);
        BusinessButtonColors(answer, DeskTeal, Colors.White);
        if (EventResourceText.HasAmounts(option.Label))
        {
            BusinessButtonColors(answer, BusinessFieldFill, DeskInk);
            // Keep the native button text for sizing, keyboard navigation and accessibility.
            var colored = EventResourceText.Format(option.Label, answer.GetThemeFontSize("font_size"), DeskInk,
                answer.GetThemeFont("font"));
            colored.VerticalAlignment = VerticalAlignment.Center;
            answer.AddChild(colored);
            colored.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            colored.OffsetLeft = 9; colored.OffsetRight = -9;
            Theme.ApplyButtonTextColor(answer, Colors.Transparent);
            void Sync() => colored.Visible = !answer.Disabled;
            answer.Draw += Sync;
            Sync();
        }
        if (option.Available != null)
        {
            var available = option.Available;
            if (item.Key == "black_swan:economic_crisis")
                available = () => answer.Visible = option.Available();
            answer.Disabled = !available();
            _studioOptionStates.Add((answer, available));
        }
        return answer;
    }

    private void ApplyStudioEventOption(StudioEvent item, StudioEventOption option, bool confirmed = false)
    {
        if (_applyingStudioOption || _openStudioEvent != item || !IsInstanceValid(_studioEventDetail) ||
            !IsTopManagementPanel(_studioEventDetail) || !_studioEvents.Contains(item)) return;
        if (item.Valid != null && !item.Valid())
        {
            _studioEvents.Remove(item);
            CloseStudioEventDetail();
            StudioMessagesChanged();
            return;
        }
        if (option.Available?.Invoke() == false) return;
        if (!confirmed && (item.Tone == IndustryAlertTone.Red || item.UrgentDecision || !string.IsNullOrWhiteSpace(option.Preview)))
        {
            ConfirmRailAction(item.ShortTitle, option.Label + "\n" + (option.Preview ?? RailSummary(item)),
                () => ApplyStudioEventOption(item, option, true));
            return;
        }
        _applyingStudioOption = true;
        try
        {
            EventResourceText.Balance ReadBalance() => new(_res.Money, _fanMgr.TotalFans, _res.Inspiration, _devMgr.PlayerTrust);
            var before = ReadBalance();
            if (option.Apply?.Invoke() == false) return;
            var changes = ReadBalance().ChangesSince(before);
            if (option.Result?.Invoke() is { Length: > 0 } result)
                changes = changes.Length == 0 ? result : $"{result}   ·   {changes}";
            if (changes.Length > 0) ShowToast("✓ " + item.Title, changes, DeskTeal);
            RecordRailHistory(item);
            _studioEvents.Remove(item);
            if (_openStudioEvent == item) CloseStudioEventDetail();
            StudioMessagesChanged();
        }
        finally { _applyingStudioOption = false; }
    }

    private static void AnimateStudioMessage(Control control, float seconds, float initialAlpha)
    {
        control.Modulate = new Color(1, 1, 1, initialAlpha);
        control.CreateTween().SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out)
            .TweenProperty(control, "modulate", Colors.White, seconds);
    }

    private void ShowStudioTasks()
    {
        if (IsInstanceValid(_studioTaskWindow) && !_studioTaskWindow.IsQueuedForDeletion())
        {
            RaiseManagementPanel(_studioTaskWindow);
            return;
        }
        var window = MakeWorkspaceWindow(Loc.Tr("inbox.tasks"), new(540, 390), new(330, 245));
        window.Name = "StudioTaskGuide";
        RegisterLesson(window, "tasks", "page.tasks");
        _studioTaskWindow = window;
        window.TreeExiting += () => {
            if (_studioTaskWindow != window) return;
            _studioTaskWindow = null;
            _studioTaskRows = null;
            _refreshMonthlyTaskRows = null;
            _browseTutorial = false;
        };
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        _studioTaskRows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _studioTaskRows.AddThemeConstantOverride("separation", 9);
        scroll.AddChild(_studioTaskRows);
        RenderStudioTasks();
        AnimateStudioMessage(window, .18f, .52f);
    }

    private static Label StudioInboxText(string text, int size, Color color)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore };
        Theme.ApplyLabel(label, size, color);
        label.AddThemeConstantOverride("line_spacing", 4);
        return label;
    }

    private TaskSnapshot ReadTaskSnapshot()
    {
        if (_tutorialMgr.Active || _browseTutorial)
            return new(_tutorialMgr.DisplayStep, WaitingForDelivery: WaitingForFirstDelivery, CanResumeDelivery: WaitingForFirstDelivery && Paused);
        bool empty = _empMgr.Employees.Count == 0;
        bool needsTeam = !empty && _devMgr.Projects.Any(p => p.Phase == DevPhase.Planning) &&
            !_teamMgr.Teams.Any(_devMgr.CanTakeProject);
        float fixedCosts = _empMgr.Employees.Sum(IndustryPayrollCost) + _roomMgr.TotalMonthlyRent;
        return new(-1, empty, needsTeam, Mathf.Ceil(Mathf.Max(0, fixedCosts - _res.Money)),
            NextWindowGuide());
    }

    private void RenderStudioTasks(TaskSnapshot? snapshot = null)
    {
        foreach (Node child in _studioTaskRows.GetChildren())
        {
            _studioTaskRows.RemoveChild(child);
            child.QueueFree();
        }
        var inboxTasks = WorkspaceUi.Stack(5);
        _studioTaskRows.AddChild(inboxTasks);
        _refreshMonthlyTaskRows = () => {
            if (Alive(inboxTasks)) DrawMonthlyInboxTasks(inboxTasks, () => CloseManagementPanel(_studioTaskWindow));
        };
        _refreshMonthlyTaskRows();
        _taskSnapshot = snapshot ?? ReadTaskSnapshot();
        AddGuideButton(_studioTaskRows, "PlayerManual", "manual.link", () => _uiSysEx.ShowPlayerManual());
        AddGuideButton(_studioTaskRows, "TutorialEarningsMap", "tut.money_map.open", OpenTutorialEarningsMap, primary: true);
        if (_browseTutorial)
        {
            RenderTutorialReference(_studioTaskRows);
            return;
        }
        if (_tutorialMgr.Active)
        {
            RenderTutorialChapter(_studioTaskRows);
            return;
        }
        WorkspaceUi.Heading(_studioTaskRows, Loc.Tr("tasks.operations"));
        void AddTask(string message, string actionKey, Action open)
        {
            var card = WorkspaceUi.Card(_studioTaskRows);
            card.AddChild(WorkspaceUi.Text(message, 15));
            var button = WorkspaceUi.ActionButton(Loc.Tr(actionKey), () => {
                CloseManagementPanel(_studioTaskWindow);
                open();
            });
            button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            card.AddChild(button);
        }
        if (_taskSnapshot.EmptyRoster)
            AddTask(Loc.Tr("tasks.empty_roster"), "tasks.recruit", ShowRecruitPanel);
        if (_taskSnapshot.CashShortfall > 0)
            AddTask(Loc.TrF("tasks.shortfall", _taskSnapshot.CashShortfall), "tasks.ledger", ShowFinancePanel);
        if (_taskSnapshot.NeedsTeam)
            AddTask(Loc.Tr("tasks.needs_team"), "panel.team_manage", ShowTeamPanel);
        if (!_taskSnapshot.EmptyRoster && !_taskSnapshot.NeedsTeam && _taskSnapshot.CashShortfall == 0)
            _studioTaskRows.AddChild(StudioInboxText(Loc.Tr("tasks.quiet"), 15, DeskSlate));
        RenderFollowupGuide(_studioTaskRows, _taskSnapshot.GuideTopic);
        AddGuideButton(_studioTaskRows, "TutorialReference", "tut.reference", () => SwitchTutorialView(true));
    }

    private void QueueSprintPlanning(Team team)
    {
        var project = team.CurrentProject;
        if (project?.TryClaimDirection() != true) return;
        project.SprintPlanningPending = true;
        RestoreSprintPlanning(team);
    }

    private static string SprintMessageKey(Team team) => $"sprint:{team.DesktopId}";

    // Retire a choice when its original development phase ends; keep DirectionPrompted.
    internal void RetireSprintPlanning(GameProject project)
    {
        if (!project.SprintPlanningPending) return;
        project.SprintPlanningPending = false;
        foreach (var team in _teamMgr.Teams.Where(t => t.CurrentProject == project))
            RemoveStudioEvent(SprintMessageKey(team));
    }

    private void RestoreSavedSprintPlanning()
    {
        foreach (var team in _teamMgr.Teams)
        {
            if (team.Task != TeamTask.DevelopGame || team.CurrentProject is not { SprintPlanningPending: true } project) continue;
            if (WasStudioEventPending(SprintMessageKey(team)) && project.CanReceiveDirection)
            {
                RestoreSprintPlanning(team);
                continue;
            }
            // Old saves could retain an expired flag through standalone marketing and back into development.
            if (!project.CanReceiveDirection || project.MarketingSprintStarted && !GameDevManager.IsSequelProject(project))
                RetireSprintPlanning(project);
        }
    }

    internal void RestoreSprintPlanning(Team team)
    {
        var project = team.CurrentProject;
        if (project is not { SprintPlanningPending: true, CanReceiveDirection: true }) return;
        bool Valid() => team.CurrentProject == project && team.Task == TeamTask.DevelopGame &&
            project.SprintPlanningPending && project.CanReceiveDirection;
        QueueStudioEvent(SprintMessageKey(team), Valid, Loc.TrF("sprint.title", project.Name), Loc.Tr("inbox.sprint"), DeskTeal,
            new StudioEventOption(Loc.Tr("inbox.sprint_open"), () => {
                CloseStudioEventDetail();
                ShowSprintPlanning(team);
                return false;
            }),
            StudioOption(Loc.Tr("inbox.sprint_skip"), () => project.SprintPlanningPending = false));
    }
}
