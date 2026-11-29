using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    internal sealed record StudioEventOption(string Label, Func<bool> Apply, Func<bool> Available = null);
    private sealed class StudioEvent(string title, string message, Color accent, StudioEventOption[] options,
        string key, Func<bool> valid)
    {
        public string Title { get; } = title;
        public string Message { get; } = message;
        public Color Accent { get; } = accent;
        public StudioEventOption[] Options { get; } = options;
        public string Key { get; } = key;
        public Func<bool> Valid { get; } = valid;
    }

    private sealed record StudioReport(string Title, string Message, string Color);
    private const float StudioMessagesTop = 240;
    private const float StudioMessageGap = 10;
    private const float StudioMessageRowHeight = 34;
    private const int StudioMessageSpacing = 5;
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
        float CashShortfall = 0, StudioEvent Decision = null);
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
        if (key != null)
        {
            _studioEvents.RemoveAll(item => item.Key == key && item.Valid?.Invoke() == false);
            if (_studioEvents.Any(item => item.Key == key)) return;
        }
        _studioEvents.Add(new(title, message, color, options.Where(option => !string.IsNullOrWhiteSpace(option.Label)).ToArray(), key, valid));
        // Bound old unread reports, but never drop a decision just because the inbox has many entries.
        if (_studioEvents.Count(item => item.Options.Length == 0) > 150)
            _studioEvents.RemoveAt(_studioEvents.FindIndex(item => item.Options.Length == 0));
        StudioMessagesChanged();
    }

    internal void RemoveStudioEvent(string key)
    {
        if (_studioEvents.RemoveAll(item => item.Key == key) == 0) return;
        StudioMessagesChanged();
    }

    private string SaveStudioInbox() => JsonSerializer.Serialize(_studioEvents
        .Where(item => item.Options.Length == 0)
        .Select(item => new StudioReport(item.Title, item.Message, item.Accent.ToHtml())));

    private void RestoreStudioInbox(JsonElement save)
    {
        _studioEvents.Clear();
        if (save.TryGetProperty("studioInbox", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var report in (data.Deserialize<StudioReport[]>() ?? Array.Empty<StudioReport>()).TakeLast(150))
                if (report != null && report.Title != null && report.Message != null)
                    _studioEvents.Add(new(report.Title, report.Message, new Color(report.Color ?? "687b85"),
                        Array.Empty<StudioEventOption>(), null, null));
        }
        StudioMessagesChanged();
    }

    private void BuildStudioMessages()
    {
        // A desk child shares its scaling and stays behind every management window.
        _studioMessages = new Panel { Name = "StudioMessages", ClipContents = true };
        _studioMessageButtons.Clear();
        Theme.ApplyPanel(_studioMessages, DeskPaper);
        _desk.AddChild(_studioMessages);
        _studioMessages.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        _studioMessages.OffsetLeft = -236;
        _studioMessages.OffsetRight = -16;
        _studioMessages.OffsetTop = StudioMessagesTop;
        _studioNoticeHeight = 0;
        _desk.Resized += FitStudioMessages;

        var header = DeskCardHeader(_studioMessages, 220, 36);
        header.MouseFilter = Control.MouseFilterEnum.Ignore;
        DeskLabel(header, Loc.Tr("inbox.messages"), 13, DeskPaper, 12, 0, 142, 36);
        _studioMessageCount = DeskLabel(header, "", 12, DeskMint, 156, 0, 52, 36);
        _studioMessageCount.HorizontalAlignment = HorizontalAlignment.Right;

        var scroll = new ScrollContainer { Name = "MessageScroll", FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _studioMessages.AddChild(scroll);
        scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        scroll.OffsetTop = 44;
        scroll.OffsetLeft = 8;
        scroll.OffsetRight = -8;
        scroll.OffsetBottom = -8;
        _studioMessageRows = new VBoxContainer { Name = "MessageRows", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _studioMessageRows.AddThemeConstantOverride("separation", StudioMessageSpacing);
        scroll.AddChild(_studioMessageRows);
        _studioMessageEmpty = StudioInboxText(Loc.Tr("inbox.empty"), 13, DeskMuted);
        _studioMessageRows.AddChild(_studioMessageEmpty);
        RenderStudioMessages();
    }

    private void ReserveStudioNoticeSpace(float height)
    {
        _studioNoticeHeight = height;
        FitStudioMessages();
    }

    private void FitStudioMessages()
    {
        if (!IsInstanceValid(_studioMessages) || !_studioMessages.IsInsideTree()) return;
        float reserve = _studioNoticeHeight > 0 ? _studioNoticeHeight + StudioMessageGap : 0;
        float available = _desk.Size.Y - StudioMessagesTop - DeskNewsBottomInset - reserve;
        int rowCount = Math.Max(1, _studioEvents.Count);
        float preferred = 52 + rowCount * StudioMessageRowHeight + (rowCount - 1) * StudioMessageSpacing;
        _studioMessages.OffsetBottom = StudioMessagesTop + Mathf.Clamp(available, 0, preferred);
    }

    private void StudioMessagesChanged()
    {
        if (_studioMessagesDirty) return;
        _studioMessagesDirty = true;
        Callable.From(RenderStudioMessages).CallDeferred();
    }

    private void RefreshStudioInboxBadge()
    {
        if (_studioEvents.RemoveAll(item => item.Valid != null && !item.Valid()) > 0) StudioMessagesChanged();
        if (_openStudioEvent != null && !_studioEvents.Contains(_openStudioEvent)) CloseStudioEventDetail();
        foreach (var (button, available) in _studioOptionStates)
            if (IsInstanceValid(button)) button.Disabled = !available();
        if (IsInstanceValid(_studioTaskWindow) && !_studioTaskWindow.IsQueuedForDeletion() &&
            (_taskSnapshot.GuideStep != _tutorialMgr.DisplayStep || (!_browseTutorial && _taskSnapshot != ReadTaskSnapshot())))
            RenderStudioTasks();
    }

    private void RenderStudioMessages()
    {
        _studioMessagesDirty = false;
        if (!IsInstanceValid(_studioMessages) || !_studioMessages.IsInsideTree()) return;
        if (_openStudioEvent != null && !_studioEvents.Contains(_openStudioEvent)) CloseStudioEventDetail();
        _studioMessageCount.Text = _studioEvents.Count.ToString();
        _studioMessageEmpty.Visible = _studioEvents.Count == 0;
        FitStudioMessages();

        foreach (var item in _studioMessageButtons.Keys.Except(_studioEvents).ToArray())
        {
            var button = _studioMessageButtons[item];
            _studioMessageRows.RemoveChild(button);
            button.QueueFree();
            _studioMessageButtons.Remove(item);
        }

        // Decisions come first. Messages within each section stay in arrival order.
        int index = 1;
        foreach (var item in _studioEvents.OrderBy(entry => entry.Options.Length == 0))
        {
            if (!_studioMessageButtons.TryGetValue(item, out var button))
            {
                bool decision = item.Options.Length > 0;
                string title = item.Title.Replace('\n', ' ');
                button = Theme.CreateButton((decision ? "◆  " : "·  ") + title, () => OpenStudioEventDetail(item));
                button.Alignment = HorizontalAlignment.Left;
                button.ClipText = true;
                button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                button.CustomMinimumSize = new(0, StudioMessageRowHeight);
                button.AddThemeFontSizeOverride("font_size", 13);
                button.TooltipText = title;
                BusinessButtonColors(button, decision ? new Color("dcebe1") : new Color("f2eee4"), decision ? DeskTeal : DeskInk);
                _studioMessageRows.AddChild(button);
                _studioMessageButtons.Add(item, button);
                AnimateStudioMessage(button, .19f, .45f);
            }
            if (button.GetIndex() != index) _studioMessageRows.MoveChild(button, index);
            index++;
        }
    }

    private void CloseStudioEventDetail()
    {
        var window = _studioEventDetail;
        _studioEventDetail = null;
        _openStudioEvent = null;
        _studioOptionStates.Clear();
        if (IsInstanceValid(window) && !window.IsQueuedForDeletion()) CloseManagementPanel(window);
    }

    private void OpenStudioEventDetail(StudioEvent item)
    {
        if (!CanUseDeskWindows || !_studioEvents.Contains(item)) return;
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
        var window = MakeWorkspaceWindow(item.Title, new(550, 356), new(320, 220));
        window.Name = "StudioEventDetail";
        _studioEventDetail = window;
        _openStudioEvent = item;
        window.TreeExiting += () => {
            if (_studioEventDetail != window) return;
            _studioEventDetail = null;
            _openStudioEvent = null;
            _studioOptionStates.Clear();
        };
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var content = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 11);
        scroll.AddChild(content);
        content.AddChild(new ColorRect { Color = DeskTeal.Lerp(item.Accent, .6f), CustomMinimumSize = new(0, 3),
            MouseFilter = Control.MouseFilterEnum.Ignore });
        if (EventResourceText.HasAmounts(item.Message))
            content.AddChild(EventResourceText.Format(item.Message, 15, DeskInk, content.GetThemeDefaultFont()));
        else content.AddChild(StudioInboxText(item.Message, 15, DeskInk));
        if (item.Key == FanPetitionEventKey) BuildFanPetitionRequirements(content);
        if (item.Options.Length == 0)
        {
            // Keep acknowledgement reachable even when a long report fills the scroll area.
            var acknowledge = CreateStudioAnswer(item, StudioOption(Loc.Tr("ui.got_it"), null));
            acknowledge.Alignment = HorizontalAlignment.Center;
            window.AddChild(acknowledge);
            acknowledge.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
            acknowledge.OffsetLeft = 15;
            acknowledge.OffsetRight = -15;
            acknowledge.OffsetTop = -49;
            acknowledge.OffsetBottom = -13;
            scroll.OffsetBottom = -58;
        }
        else
        {
            var answers = new VBoxContainer();
            answers.AddThemeConstantOverride("separation", 7);
            content.AddChild(answers);
            foreach (var option in item.Options) answers.AddChild(CreateStudioAnswer(item, option));
        }
        float top = scroll.OffsetTop;
        scroll.OffsetTop = top + 8;
        var motion = scroll.CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        motion.TweenProperty(scroll, "offset_top", top, .20f);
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
            answer.Disabled = !option.Available();
            _studioOptionStates.Add((answer, option.Available));
        }
        return answer;
    }

    private void ApplyStudioEventOption(StudioEvent item, StudioEventOption option)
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
        _applyingStudioOption = true;
        try
        {
            EventResourceText.Balance ReadBalance() => new(_res.Money, _fanMgr.TotalFans, _res.Inspiration, _devMgr.PlayerTrust);
            var before = ReadBalance();
            if (option.Apply?.Invoke() == false) return;
            var changes = ReadBalance().ChangesSince(before);
            if (changes.Length > 0) ShowToast(item.Title, changes, DeskTeal);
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
        _studioTaskWindow = window;
        window.TreeExiting += () => {
            if (_studioTaskWindow != window) return;
            _studioTaskWindow = null;
            _studioTaskRows = null;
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
        if (_tutorialMgr.Active || _browseTutorial) return new(_tutorialMgr.DisplayStep);
        bool empty = _empMgr.Employees.Count == 0;
        bool needsTeam = !empty && _devMgr.Projects.Any(p => p.Phase == DevPhase.Planning) &&
            !_teamMgr.Teams.Any(t => t.Task == TeamTask.None && t.Members.Count > 0);
        float fixedCosts = _empMgr.Employees.Sum(e => e.Salary) + _roomMgr.TotalMonthlyRent;
        return new(-1, empty, needsTeam, Mathf.Ceil(Mathf.Max(0, fixedCosts - _res.Money)),
            _studioEvents.FirstOrDefault(item => item.Options.Length > 0));
    }

    private void RenderStudioTasks()
    {
        foreach (Node child in _studioTaskRows.GetChildren())
        {
            _studioTaskRows.RemoveChild(child);
            child.QueueFree();
        }
        _taskSnapshot = ReadTaskSnapshot();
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
        if (_taskSnapshot.Decision is { } decision)
            AddTask(Loc.TrF("tasks.decision", decision.Title), "tasks.respond", () => OpenStudioEventDetail(decision));
        if (!_taskSnapshot.EmptyRoster && !_taskSnapshot.NeedsTeam && _taskSnapshot.CashShortfall == 0 && _taskSnapshot.Decision == null)
            _studioTaskRows.AddChild(StudioInboxText(Loc.Tr("tasks.quiet"), 15, DeskSlate));
        AddGuideButton(_studioTaskRows, "TutorialReference", "tut.reference", () => SwitchTutorialView(true));
    }

    private void QueueSprintPlanning(Team team)
    {
        var project = team.CurrentProject;
        if (project?.TryClaimDirection() != true) return;
        project.SprintPlanningPending = true;
        RestoreSprintPlanning(team);
    }

    private static string SprintMessageKey(Team team) => $"sprint:{team.GetHashCode()}";

    internal void RestoreSprintPlanning(Team team)
    {
        var project = team.CurrentProject;
        if (project is not { SprintPlanningPending: true, CanReceiveDirection: true }) return;
        bool Valid() => team.CurrentProject == project && team.Task == TeamTask.DevelopGame && project.CanReceiveDirection;
        QueueStudioEvent(SprintMessageKey(team), Valid, Loc.TrF("sprint.title", project.Name), Loc.Tr("inbox.sprint"), DeskTeal,
            new StudioEventOption(Loc.Tr("inbox.sprint_open"), () => {
                CloseStudioEventDetail();
                ShowSprintPlanning(team);
                return false;
            }),
            StudioOption(Loc.Tr("inbox.sprint_skip"), () => project.SprintPlanningPending = false));
    }
}
