using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed partial class DmHistoryState : IJsonOnDeserialized
{
    [JsonInclude] public int LastClosedMonth { get; private set; } = -1;
    [JsonInclude] public int? FirstClosedMonth { get; private set; }
    [JsonInclude] public List<DmHistoryEvent> Events { get; private set; } = [];
    [JsonInclude] public List<DmHistorySnapshot> Snapshots { get; private set; } = [];

    private readonly Dictionary<DmHistoryRef, DmHistoryEvent> _events = new();
    private readonly Dictionary<string, DmHistorySnapshot> _snapshots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SortedDictionary<int, List<DmHistorySnapshot>>> _decisionIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<(DmHistoryScope, string), List<DmHistoryEvent>> _subjects = new();
    private readonly Dictionary<(int, string), List<DmHistoryEvent>> _annual = new();
    private readonly Dictionary<string, List<DmHistoryEvent>> _linked = new(StringComparer.Ordinal);

    internal bool Contains(DmHistoryRef reference) => _events.ContainsKey(reference);

    internal void CommitMonth(int month, IEnumerable<DmHistoryEvent> events = null,
        IEnumerable<DmHistorySnapshot> snapshots = null)
    {
        if (month < 0) throw new ArgumentOutOfRangeException(nameof(month));
        if (month <= LastClosedMonth) return;
        var revisions = (events ?? []).OrderBy(e => e?.Id, StringComparer.Ordinal).ThenBy(e => e?.Version).ToArray();
        var seals = (snapshots ?? []).OrderBy(s => s?.Id, StringComparer.Ordinal).ToArray();
        ValidateBatch(month, revisions, seals);
        foreach (var item in revisions) { Events.Add(item); Index(item); }
        foreach (var seal in seals) { Snapshots.Add(seal); Index(seal); }
        FirstClosedMonth ??= month;
        LastClosedMonth = month;
    }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (LastClosedMonth < -1 || Events == null || Snapshots == null ||
            (LastClosedMonth >= 0) != FirstClosedMonth.HasValue ||
            FirstClosedMonth is < 0 || FirstClosedMonth > LastClosedMonth ||
            Events.Any(e => e == null || !(e.RecordedMonth >= FirstClosedMonth && e.RecordedMonth <= LastClosedMonth)) ||
            Snapshots.Any(s => s == null || !(s.RecordedMonth >= FirstClosedMonth && s.RecordedMonth <= LastClosedMonth)))
            throw new JsonException("Invalid dynamic market history archive");
        var entries = Events.ToLookup(e => e.RecordedMonth);
        var seals = Snapshots.ToLookup(s => s.RecordedMonth);
        foreach (int month in entries.Select(g => g.Key).Concat(seals.Select(g => g.Key)).Distinct().Order()) {
            ValidateBatch(month, entries[month].ToArray(), seals[month].ToArray());
            foreach (var item in entries[month]) Index(item);
            foreach (var seal in seals[month]) Index(seal);
        }
    }

    private void ValidateBatch(int month, IReadOnlyList<DmHistoryEvent> revisions, IReadOnlyList<DmHistorySnapshot> seals)
    {
        var pending = new Dictionary<DmHistoryRef, DmHistoryEvent>();
        var proposedSeals = new Dictionary<string, DmHistorySnapshot>(StringComparer.Ordinal);
        foreach (var e in revisions) {
            if (e == null || !ValidEvent(e, month) || _events.ContainsKey(e.Reference) || !pending.TryAdd(e.Reference, e))
                throw new JsonException("Invalid or duplicate dynamic market event");
        }
        foreach (var s in seals) {
            if (s == null || !HasText(s.Id) || !HasText(s.CompanyId) || !HasText(s.DecisionVersion) ||
                s.Month < 0 || s.Month > month || s.RecordedMonth != month ||
                s.KnownEvents.IsDefault || s.KnownEvents.Distinct().Count() != s.KnownEvents.Length ||
                _snapshots.ContainsKey(s.Id) || !proposedSeals.TryAdd(s.Id, s))
                throw new JsonException("Invalid or duplicate dynamic market decision seal");
        }
        DmHistoryEvent Find(DmHistoryRef key) => pending.GetValueOrDefault(key) ?? _events.GetValueOrDefault(key);
        var dependencies = new Dictionary<DmHistoryRef, int>();
        var dependants = new Dictionary<DmHistoryRef, List<DmHistoryRef>>();
        foreach (var e in revisions) {
            dependencies[e.Reference] = 0;
            if (e.Version > 1 && (Find(e.Corrects.Value) is not { } old || old.RecordedMonth > month ||
                old.EventMonth != e.EventMonth || old.CalendarYear != e.CalendarYear || old.VisibleMonth > e.VisibleMonth ||
                old.Kind != e.Kind || old.CompanyId != e.CompanyId || old.ProjectId != e.ProjectId ||
                old.ContractId != e.ContractId || old.ProductId != e.ProductId || old.Access != e.Access))
                throw new JsonException("Dynamic market correction mismatches the original event");
            if (e.SnapshotId != null && (proposedSeals.GetValueOrDefault(e.SnapshotId) ?? _snapshots.GetValueOrDefault(e.SnapshotId)) is not { })
                throw new JsonException("Missing dynamic market decision seal");
            foreach (var source in Required(e)) {
                if (Find(source) is not { } fact || fact.RecordedMonth > month || fact.VisibleMonth > e.VisibleMonth ||
                    fact.RecognizedMonth > Math.Max(e.VisibleMonth, e.RecognizedMonth ?? e.VisibleMonth))
                    throw new JsonException("Missing or future dynamic market event source");
                if (!pending.ContainsKey(source)) continue;
                dependencies[e.Reference]++;
                if (!dependants.TryGetValue(source, out var list)) dependants.Add(source, list = []);
                list.Add(e.Reference);
            }
        }
        var ready = new Queue<DmHistoryRef>(dependencies.Where(p => p.Value == 0).Select(p => p.Key));
        int verified = 0;
        while (ready.TryDequeue(out var source)) {
            verified++;
            if (!dependants.TryGetValue(source, out var items)) continue;
            foreach (var item in items) if (--dependencies[item] == 0) ready.Enqueue(item);
        }
        if (verified != revisions.Count) throw new JsonException("Cyclic dynamic market evidence");
        foreach (var s in seals) {
            var known = s.KnownEvents.ToHashSet();
            foreach (var key in known) {
                var e = Find(key);
                if (e == null || !InSeal(e, s) || !CouldRead(e.Access, s.CompanyId) ||
                    Required(e).Any(dep => !known.Contains(dep)))
                    throw new JsonException("Invalid evidence version in dynamic market decision seal");
            }
        }
    }

    private static bool ValidEvent(DmHistoryEvent e, int month)
    {
        if (!HasText(e.Id) || !HasText(e.Summary) || e.Version < 1 || !Enum.IsDefined(e.Kind) || !Enum.IsDefined(e.Claim) ||
            e.RecordedMonth != month || e.EventMonth < 0 || e.EventMonth > e.VisibleMonth || e.EventMonth > month ||
            e.RecognizedMonth is int recognized && (recognized < e.EventMonth || recognized > month) ||
            e.CalendarYear <= 0 || e.Access == null || !Enum.IsDefined(e.Access.Precision) ||
            !Enum.IsDefined(e.Access.Visibility) || e.Significance == null || e.Significance.Reach is < 0 or > 3 ||
            e.Significance.Resources is < 0 or > 3 || e.Significance.Decision is < 0 or > 3 ||
            e.Significance.Evidence is < 0 or > 3 || e.Evidence.IsDefault ||
            e.Evidence.Any(r => !HasText(r.Id) || r.Version < 1) || e.Evidence.Distinct().Count() != e.Evidence.Length ||
            e.InspirationSourceIds.IsDefault || e.InspirationSourceIds.Any(id => !HasText(id)) ||
            e.InspirationSourceIds.Distinct(StringComparer.Ordinal).Count() != e.InspirationSourceIds.Length ||
            (e.Access.Visibility is DmHistoryVisibility.Company or DmHistoryVisibility.Grant) != HasText(e.Access.Key) ||
            (e.Access.ViewerCompanyId != null && (e.Access.Visibility != DmHistoryVisibility.Grant || !HasText(e.Access.ViewerCompanyId))) ||
            (e.Version == 1 ? e.Corrects != null : e.Corrects != new DmHistoryRef(e.Id, e.Version - 1) || e.Evidence.Length == 0) ||
            (e.Claim == DmHistoryClaim.SupportedImpact && e.Evidence.Length == 0)) return false;

        bool trace = e.Kind is DmHistoryKind.Inspiration or DmHistoryKind.FirstContact or DmHistoryKind.Adoption;
        if (trace && (e.Claim != DmHistoryClaim.Fact || !HasText(e.ProductId) || e.Evidence.Length == 0)) return false;
        if (e.Kind == DmHistoryKind.Inspiration ? e.InspirationSourceIds.IsEmpty || e.InspirationSourceIds.Contains(e.ProductId) :
            !e.InspirationSourceIds.IsEmpty) return false;
        if (e.Kind is DmHistoryKind.FirstContact or DmHistoryKind.Adoption && !HasText(e.Access.Coverage?.AudienceId)) return false;
        if (e.Kind == DmHistoryKind.Adoption ? e.ObservedCoverage is not (>= 0 and <= 1) ||
            e.AdoptionThreshold is not (> 0 and <= 1) || e.ObservedCoverage < e.AdoptionThreshold :
            e.ObservedCoverage != null || e.AdoptionThreshold != null) return false;
        return e.Kind == DmHistoryKind.WeakSignal
            ? e.WeakSignal is { Count: > 0 } signal && signal.FromMonth >= 0 && signal.FromMonth <= signal.ToMonth &&
                signal.ToMonth <= e.EventMonth && HasText(signal.Source)
            : e.WeakSignal == null;
    }

    private static bool HasText(string value) => !string.IsNullOrWhiteSpace(value);
    private static bool InMonth(DmHistoryEvent e, int month) => e.RecordedMonth <= month && e.VisibleMonth <= month &&
        !(e.RecognizedMonth > month);
    // A privately attested decision can be archived at the next close after the company signed it.
    private static bool InSeal(DmHistoryEvent e, DmHistorySnapshot seal) => InMonth(e, seal.Month) ||
        e.Kind == DmHistoryKind.Decision && e.SnapshotId == seal.Id && e.CompanyId == seal.CompanyId &&
        e.Access.Visibility == DmHistoryVisibility.Company && e.Access.Key == seal.CompanyId &&
        e.EventMonth == seal.Month && e.VisibleMonth == seal.Month && e.Evidence.IsEmpty && HasText(e.AuthorityId);
    private static bool CouldRead(DmHistoryAccess access, string company) => access.Visibility switch {
        DmHistoryVisibility.Public => true,
        DmHistoryVisibility.Grant => access.ViewerCompanyId == null || access.ViewerCompanyId == company,
        DmHistoryVisibility.Company => company == access.Key,
        _ => false
    };
    private static IEnumerable<DmHistoryRef> Required(DmHistoryEvent e) => e.Corrects is { } previous
        ? e.Evidence.Append(previous).Distinct() : e.Evidence;

    private void Index(DmHistoryEvent item)
    {
        _events.Add(item.Reference, item);
        AddSubject(DmHistoryScope.Company, item.CompanyId);
        AddSubject(DmHistoryScope.Project, item.ProjectId);
        AddSubject(DmHistoryScope.Contract, item.ContractId);
        AddSubject(DmHistoryScope.Product, item.ProductId);
        if (HasText(item.SnapshotId)) Add(_linked, item.SnapshotId, item);
        if (item.AnnualCandidate || item.Version > 1) {
            if (item.Access.Visibility == DmHistoryVisibility.Public) Add(_annual, (item.CalendarYear, null), item);
            if (HasText(item.CompanyId)) Add(_annual, (item.CalendarYear, item.CompanyId), item);
        }
        void AddSubject(DmHistoryScope kind, string id) { if (HasText(id)) Add(_subjects, (kind, id), item); }
    }

    private void Index(DmHistorySnapshot seal)
    {
        _snapshots.Add(seal.Id, seal);
        if (!_decisionIndex.TryGetValue(seal.CompanyId, out var months))
            _decisionIndex.Add(seal.CompanyId, months = new(Comparer<int>.Create(static (a, b) => b.CompareTo(a))));
        if (!months.TryGetValue(seal.Month, out var decisions)) months.Add(seal.Month, decisions = []);
        decisions.Add(seal);
    }

    private static void Add<TKey>(Dictionary<TKey, List<DmHistoryEvent>> index, TKey key, DmHistoryEvent item)
    {
        if (!index.TryGetValue(key, out var rows)) index.Add(key, rows = []);
        rows.Add(item);
    }
}
