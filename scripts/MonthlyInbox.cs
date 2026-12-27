using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record MonthlyInboxSnapshot(int LastMonth, InboxItem[] Staged, InboxItem[] Tasks, InboxItem[] Summaries);

// Model only. UI actions and clock effects are owned by the host, after a successful close.
internal sealed class MonthlyInbox
{
    private readonly Dictionary<InboxIdentity, InboxItem> _staged = new();
    private readonly Dictionary<InboxIdentity, InboxItem> _tasks = new();
    private readonly Dictionary<(int Month, InboxIdentity Identity), InboxItem> _summaries = new();
    internal int LastMonth { get; private set; } = -1;
    internal int TaskCount => _tasks.Count;
    internal int CriticalTaskCount => _tasks.Values.Count(item => item.Severity == InboxSeverity.Critical);

    internal void Record(InboxItem item)
    {
        if (_staged.TryGetValue(item.Identity, out var prior))
        {
            item = item with {
                RequiresDecision = prior.RequiresDecision || item.RequiresDecision,
                Severity = Higher(prior.Severity, item.Severity),
                SubjectName = item.SubjectName ?? prior.SubjectName,
                SubjectNameKey = item.SubjectNameKey ?? prior.SubjectNameKey,
                Detail = item.Detail ?? prior.Detail
            };
        }
        _staged[item.Identity] = item;
    }

    internal bool Resolve(InboxIdentity key)
    {
        if (_staged.TryGetValue(key, out var item) && item.RequiresDecision) _staged.Remove(key);
        return _tasks.Remove(key);
    }

    internal void Publish(int month)
    {
        if (month <= LastMonth) return;
        foreach (var (identity, staged) in _staged)
        {
            var item = staged with { Month = month };
            _tasks.TryGetValue(identity, out var pending);
            if (!item.RequiresDecision)
            {
                if (pending == null) _summaries[(month, identity)] = item;
                continue;
            }
            _tasks[identity] = pending == null ? item : item with {
                Month = pending.Month, Severity = Higher(pending.Severity, item.Severity)
            };
        }
        _staged.Clear();
        LastMonth = month;
    }

    internal InboxItem[] Pending(InboxCategory? category) => Sort(_tasks.Values.Where(item => category == null || item.Category == category)).ToArray();
    internal bool IsPending(InboxItem item) => _tasks.ContainsKey(item.Identity);
    internal int[] ReportMonths() => _summaries.Keys.Select(key => key.Month).Append(LastMonth).Where(month => month >= 0).Distinct().OrderDescending().ToArray();
    internal InboxItem[] Summary(int month) => Sort(_summaries.Values.Where(item => item.Month == month)).ToArray();

    internal MonthlyInboxSnapshot Snapshot() => new(LastMonth, Sort(_staged.Values).ToArray(),
        Pending(null), Sort(_summaries.Values).ToArray());

    internal void Restore(MonthlyInboxSnapshot snapshot)
    {
        LastMonth = snapshot?.LastMonth ?? -1;
        _staged.Clear();
        _tasks.Clear();
        _summaries.Clear();
        foreach (var item in snapshot?.Staged ?? []) Record(item);
        foreach (var item in snapshot?.Tasks ?? []) _tasks[item.Identity] = item;
        foreach (var item in snapshot?.Summaries ?? []) _summaries[(item.Month, item.Identity)] = item;
    }

    private static InboxSeverity Higher(InboxSeverity left, InboxSeverity right) => left >= right ? left : right;
    private static IOrderedEnumerable<InboxItem> Sort(IEnumerable<InboxItem> items) => items
        .OrderByDescending(item => item.Severity).ThenByDescending(item => item.Month)
        .ThenBy(item => item.Kind).ThenBy(item => item.SubjectId, StringComparer.Ordinal)
        .ThenBy(item => item.OccurrenceId, StringComparer.Ordinal);
}
