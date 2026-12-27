using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record RailItem(object Id, bool Decision, string Kind, string Impact, string Title,
        Func<string> Summary, Action Open, Func<bool> Valid, Action Dismiss = null, int Count = 1);

    private RailItem[] CollectRailItems()
    {
        var cards = new List<(int Month, RailItem Item)>();
        if (HasIndustryCampaign && BuildRailAdvisor() is { } advisor) cards.Add((GameMonth, advisor));
        if (U08HasDecisions())
            cards.Add((GameMonth, new("special-decisions", true, "law", "warning", Loc.Tr("monthly_inbox.tasks"),
                () => Loc.Tr("monthly_inbox.tasks"), ShowStudioTasks, U08HasDecisions)));
        var groups = _studioEvents.AsEnumerable().Reverse().Where(x => x.Valid?.Invoke() != false)
            .GroupBy(x => x.CanMarkRead ? InboxGroup(x) : x);
        foreach (var group in groups)
        {
            var top = group.First();
            var members = group.Select(RailEvent).ToArray();
            var row = members[0];
            if (members.Length > 1)
                row = row with { Count = members.Length, Open = () => OpenRailGroup(members),
                    Valid = () => members.Any(m => m.Valid()),
                    Dismiss = () => { foreach (var m in members) if (m.Valid()) m.Dismiss?.Invoke(); } };
            cards.Add((top.CreatedMonth, row));
        }
        foreach (var task in PendingInboxItems())
        {
            if (task.Kind is InboxEventKind.TalentDepartureIntent or InboxEventKind.TalentPoaching &&
                int.TryParse(task.SubjectId, out int id) &&
                _empMgr.Employees.Find(e => e.Id == id && e.PendingRaise != null) is { } employee &&
                _studioEvents.Any(e => e.Key == $"salary-review:{employee.LastPayProposalMonth}" && e.Valid?.Invoke() != false)) continue;
            var (kind, impact) = RailClassify(task);
            cards.Add((task.Month, new(task.Identity, true, kind, impact, InboxItemTitle(task),
                () => RailSummary(task), () => OpenInboxItem(task), () => _monthlyInbox.IsPending(task))));
        }
        return cards.OrderByDescending(x => x.Month).Select(x => x.Item).ToArray();
    }

    private RailItem RailEvent(StudioEvent item)
    {
        var (kind, impact) = RailClassify(item);
        return new(item, !item.CanMarkRead, kind, impact, item.ShortTitle, () => RailSummary(item),
            () => OpenStudioEventDetail(item, fromInbox: true),
            () => _studioEvents.Contains(item) && item.Valid?.Invoke() != false,
            item.CanMarkRead ? () => MarkStudioEventRead(item) : null);
    }
}