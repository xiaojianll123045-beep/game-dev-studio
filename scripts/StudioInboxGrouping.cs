using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static object InboxGroup(StudioEvent item) =>
        item.Tone != IndustryAlertTone.Red && StudioNotificationGroup(item) is { } key ? key : item;

    private static void UpdateInboxGroupCaption(Button header)
    {
        string arrow = header.ButtonPressed ? "▾" : header.IsLayoutRtl() ? "◂" : "▸";
        header.Text = arrow + "  " + header.AccessibilityName;
    }

    private void BuildDesktopInboxContents(DragPanel panel)
    {
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var body = WorkspaceUi.Stack();
        scroll.AddChild(body);
        var markAll = WorkspaceUi.ActionButton(Loc.Tr("interface.inbox.mark_all"), () => MarkStudioReportsRead());
        markAll.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        markAll.Name = "InboxMarkAllRead";
        body.AddChild(markAll);
        var urgent = WorkspaceUi.Text("", 15, AlertRed);
        urgent.Name = "InboxPendingRed";
        body.AddChild(urgent);
        var monthTasks = WorkspaceUi.Stack(5);
        body.AddChild(monthTasks);
        var monthReports = WorkspaceUi.Stack(5);
        body.AddChild(monthReports);
        int selectedReportMonth = -1;
        var list = WorkspaceUi.Stack(5);
        list.Name = "InboxRows";
        body.AddChild(list);
        var empty = WorkspaceUi.Text(Loc.Tr("inbox.empty"));
        body.AddChild(empty);
        body.AddChild(WorkspaceUi.ActionButton(T("行业新闻", "Industry news"), OpenNewsHistory));
        var rows = new Dictionary<object, VBoxContainer>();
        var groups = new Dictionary<(string Type, string Subtype, int Month), VBoxContainer>();
        string markRead = T("标为已读", "Mark as read");
        string details = T("详细信息", "Details");

        void Refresh()
        {
            if (!Alive(panel)) return;
            var obsoleteRows = rows.Keys.ToHashSet();
            var obsoleteGroups = groups.Keys.ToHashSet();
            int position = 0;
            void Place(StudioEvent key, VBoxContainer parent, int index, string title, string message, string label, Action action)
            {
                obsoleteRows.Remove(key);
                if (!rows.TryGetValue(key, out var row))
                {
                    row = MakeDesktopInboxRow(title, message, label, action);
                    if (key.Tone != IndustryAlertTone.Report) StyleIndustryAlertButton(row.GetNode<Button>("Summary"), key.Tone);
                    if (key.CanMarkRead && label == details)
                    {
                        var actions = row.GetNode<Control>("Detail").GetChild<Container>(0);
                        actions.AddChild(WorkspaceUi.ActionButton(markRead, () => MarkStudioEventRead(key)));
                    }
                    parent.AddChild(row);
                    rows.Add(key, row);
                    if (parent != list) row.GetNode<Button>("Summary").ButtonPressed = true;
                }
                else if (row.GetParent() != parent)
                {
                    row.Reparent(parent, false);
                    row.GetNode<Button>("Summary").ButtonPressed = parent != list;
                }
                if (row.GetIndex() != index) parent.MoveChild(row, index);
            }
            DrawMonthlyInboxTasks(monthTasks);
            DrawMonthlyReportSummary(monthReports, selectedReportMonth, month => selectedReportMonth = month);
            int red = PendingStudioRedCount + _monthlyInbox.CriticalTaskCount;
            urgent.Text = Loc.TrF("interface.inbox.pending_red", red);
            urgent.Visible = red > 0;
            var pending = _studioEvents.AsEnumerable().Reverse()
                .Where(item => item.Tone != IndustryAlertTone.Red || IsPendingStudioRed(item))
                .OrderByDescending(item => item.Tone)
                .ThenByDescending(item => item.Tone == IndustryAlertTone.Red ? StudioRedPriority(item) : 0);
            foreach (var batch in pending.GroupBy(InboxGroup))
            {
                var parent = list;
                int member = 0;
                if (batch.Key is ValueTuple<string, string, int> groupKey && batch.Count() > 1)
                {
                    (string Type, string Subtype, int Month) key = groupKey;
                    obsoleteGroups.Remove(key);
                    if (!groups.TryGetValue(key, out var group))
                    {
                        group = WorkspaceUi.Stack(4);
                        var toggle = new Button { Name = "GroupSummary", ToggleMode = true,
                            AutowrapMode = TextServer.AutowrapMode.WordSmart,
                            Alignment = Loc.IsRTL ? HorizontalAlignment.Right : HorizontalAlignment.Left };
                        WorkspaceUi.ButtonStyle(toggle);
                        if (batch.First().Tone == IndustryAlertTone.Amber) StyleIndustryAlertButton(toggle, IndustryAlertTone.Amber);
                        group.AddChild(toggle);
                        var members = WorkspaceUi.Stack(6);
                        members.Name = "Members";
                        members.Hide();
                        group.AddChild(members);
                        toggle.Toggled += expanded => {
                            members.Visible = expanded;
                            UpdateInboxGroupCaption(toggle);
                        };
                        groups.Add(key, group);
                        list.AddChild(group);
                    }
                    string month = Loc.TrF("industry.date", CalendarYearAt(key.Month), key.Month % 12 + 1);
                    var header = group.GetNode<Button>("GroupSummary");
                    string[] titles = batch.Select(item => item.ShortTitle).Distinct().Take(2).ToArray();
                    string title = titles.Length == 1 ? titles[0] : batch.First().IndustrySource?.Kind == "empire"
                        ? EmpireEvent(batch.First().IndustrySource.Detail) : Loc.Tr("inbox.messages");
                    header.AccessibilityName = Loc.TrF("interface.inbox.group", title, month, batch.Count());
                    UpdateInboxGroupCaption(header);
                    if (group.GetIndex() != position) list.MoveChild(group, position);
                    position++;
                    parent = group.GetNode<VBoxContainer>("Members");
                }
                foreach (var item in batch)
                {
                    bool inspect = !item.CanMarkRead || item.BuildForm != null || item.Important;
                    Place(item, parent, parent == list ? position++ : member++, item.Title, item.Message,
                        inspect ? details : markRead, () => {
                            if (inspect) OpenStudioEventDetail(item, fromInbox: true);
                            else MarkStudioEventRead(item);
                        });
                }
            }
            foreach (var key in obsoleteRows)
            {
                rows.Remove(key, out var row);
                row.GetParent().RemoveChild(row);
                row.QueueFree();
            }
            foreach (var key in obsoleteGroups)
            {
                groups.Remove(key, out var group);
                list.RemoveChild(group);
                group.QueueFree();
            }
            list.Visible = rows.Count > 0;
            empty.Visible = rows.Count == 0 && !monthTasks.Visible && !monthReports.Visible;
            markAll.Disabled = !_studioEvents.Any(item => item.CanMarkRead);
        }
        _refreshDesktopInbox = Refresh;
        panel.TreeExiting += () => {
            if (_desktopInboxWindow != panel) return;
            _desktopInboxWindow = null;
            _refreshDesktopInbox = null;
        };
        Refresh();
    }
}
