using Godot;

public partial class GameManager
{
    private VBoxContainer RailWindowBody(DragPanel panel)
    {
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var body = WorkspaceUi.Stack();
        scroll.AddChild(body);
        return body;
    }

    private void OpenRailHistory()
    {
        if (!CanUseDeskWindows) return;
        HideRailPreview();
        var panel = MakeWorkspaceWindow(Loc.Tr("rail.history"), new(540, 510), new(320, 240));
        panel.Name = "RailHistoryWindow";
        var body = RailWindowBody(panel);
        var inbox = WorkspaceUi.ActionButton(T("通知中心", "Notifications"), OpenDesktopInbox);
        body.AddChild(inbox);
        body.AddChild(WorkspaceUi.ActionButton(T("行业新闻", "Industry news"), OpenNewsHistory));
        var reports = WorkspaceUi.Stack(5);
        body.AddChild(reports);
        DrawMonthlyReportSummary(reports, -1, _ => { });
        WorkspaceUi.Heading(body, Loc.Tr("rail.history"));
        AddRailRows(body, RailHistoryItems());
        inbox.GrabFocus();
    }

    private void ShowRailRecord(string title, string message)
    {
        if (!CanUseDeskWindows) return;
        var panel = MakeWorkspaceWindow(Loc.Tr("rail.history"), new(510, 380), new(300, 220));
        panel.Name = "RailRecord";
        var body = RailWindowBody(panel);
        body.AddChild(StudioInboxText(title, 17, DeskInk));
        body.AddChild(StudioInboxText(message, 15, DeskInk));
    }

    private void OpenRailGroup(RailItem[] items)
    {
        if (!CanUseDeskWindows || items.Length == 0) return;
        HideRailPreview();
        string heading = Loc.Tr(items[0].Decision ? "rail.decisions" : "rail.news");
        var panel = MakeWorkspaceWindow($"{heading} · {items.Length}", new(500, 430), new(300, 225));
        panel.Name = "RailGroup";
        AddRailRows(RailWindowBody(panel), items)?.GrabFocus();
    }

    private Button AddRailRows(VBoxContainer body, RailItem[] items)
    {
        Button first = null;
        foreach (var item in items)
        {
            if (item.Valid?.Invoke() == false) continue;
            string title = item.Title;
            if (item.Id is StudioRailRecord record)
                title = Loc.TrF("industry.date", CalendarYearAt(record.Month), record.Month % 12 + 1) + " · " + title;
            string info = Loc.Tr("rail." + item.Kind) + " · " + Loc.Tr("rail." + item.Impact);
            var row = MakeDesktopInboxRow(title, info + "\n" + item.Summary?.Invoke(), T("详细信息", "Details"), () =>
            {
                if (item.Valid?.Invoke() != false) item.Open();
            });
            body.AddChild(row);
            first ??= row.GetNode<Button>("Summary");
        }
        if (first == null) body.AddChild(WorkspaceUi.Text(Loc.Tr("rail.empty")));
        return first;
    }
}
