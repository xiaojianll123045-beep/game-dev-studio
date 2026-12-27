using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

public sealed partial class DmHistoryState
{
    internal ImmutableArray<DmHistoryDecision> Decisions(DmHistoryReader reader, int limit = 8,
        string projectId = null, string contractId = null)
    {
        if (!HasText(reader?.CompanyId) || !_decisionIndex.TryGetValue(reader.CompanyId, out var months)) return [];
        return months.Where(pair => pair.Key <= reader.CurrentMonth)
            .SelectMany(pair => pair.Value.OrderBy(s => s.Id, StringComparer.Ordinal))
            .Where(s => s.RecordedMonth <= reader.CurrentMonth && (projectId == null || s.ProjectId == projectId) &&
                (contractId == null || s.ContractId == contractId))
            .Take(Limit(limit)).Select(s => new DmHistoryDecision(s.Id, s.Month, s.DecisionVersion, s.ProjectId, s.ContractId))
            .ToImmutableArray();
    }

    internal DmHistoryReplay Replay(string decisionId, DmHistoryReader reader, DmHistoryReplayView view, int limit = 8,
        DmHistoryKind? kind = null)
    {
        if (!HasText(decisionId) || reader == null || !Enum.IsDefined(view) ||
            !_snapshots.TryGetValue(decisionId, out var seal) || seal.CompanyId != reader.CompanyId || seal.RecordedMonth > reader.CurrentMonth)
            return null;

        IEnumerable<DmHistoryEvent> visibleAtDecision = seal.KnownEvents.Select(r => _events[r]);
        var projection = new HistoryProjection(this, reader, view == DmHistoryReplayView.AtDecision ? seal : null);
        var candidates = view == DmHistoryReplayView.AtDecision ? visibleAtDecision : visibleAtDecision
            .Concat(_linked.GetValueOrDefault(seal.Id) ?? [])
            .Concat(Subject(DmHistoryScope.Project, seal.ProjectId))
            .Concat(Subject(DmHistoryScope.Contract, seal.ContractId));
        var visible = projection.Select(candidates).Where(e => !kind.HasValue || e.Kind == kind);
        return new(seal.DecisionVersion, seal.Month, Timeline(visible, projection, limit));
    }

    internal DmHistoryYear Annual(int year, DmHistoryReader reader, string companyId = null, int limit = 8)
    {
        if (reader == null) return new(year, []);
        var projection = new HistoryProjection(this, reader, publicOnly: companyId == null);
        var visible = projection.Select(_annual.GetValueOrDefault((year, companyId)) ?? []).Where(e => e.AnnualCandidate);
        return new(year, Timeline(visible, projection, limit));
    }

    internal DmHistoryLineage Trace(string productId, DmHistoryReader reader, DmHistoryCoverage coverage = null)
    {
        if (!HasText(productId) || reader == null) return new([], [], [], []);
        var projection = new HistoryProjection(this, reader);
        var visible = projection.Select(Subject(DmHistoryScope.Product, productId))
            .Where(e => e.Kind is DmHistoryKind.Inspiration or DmHistoryKind.FirstContact or DmHistoryKind.Adoption or DmHistoryKind.Release)
            .Where(e => Matches(e.Access.Coverage, coverage)).OrderBy(e => e.EventMonth).ThenBy(e => e.Id, StringComparer.Ordinal).ToArray();
        return new(Entries(DmHistoryKind.Inspiration), First(DmHistoryKind.FirstContact),
            First(DmHistoryKind.Adoption), Entries(DmHistoryKind.Release));

        ImmutableArray<DmHistoryEntry> Entries(DmHistoryKind kind) => visible.Where(e => e.Kind == kind)
            .Select(projection.Entry).ToImmutableArray();
        ImmutableArray<DmHistoryEntry> First(DmHistoryKind kind) => visible.Where(e => e.Kind == kind)
            .DistinctBy(e => e.Access.Coverage).Select(projection.Entry).ToImmutableArray();
    }

    internal ImmutableArray<DmHistoryRef> SealKnown(IEnumerable<DmHistoryRef> requested, DmHistoryReader reader,
        IReadOnlyDictionary<DmHistoryRef, DmHistoryEvent> sameCloseEvents = null)
    {
        if (reader == null) return [];
        var projection = new HistoryProjection(this, reader, pending: sameCloseEvents);
        var authorized = new HashSet<DmHistoryRef>();
        foreach (var key in requested ?? []) {
            if (!projection.Authorized(key)) continue;
            var sources = new Stack<DmHistoryRef>();
            sources.Push(key);
            while (sources.TryPop(out var source)) {
                if (!authorized.Add(source)) continue;
                foreach (var child in Required(projection.Find(source))) sources.Push(child);
            }
        }
        return authorized.OrderBy(r => r.Id, StringComparer.Ordinal).ThenBy(r => r.Version).ToImmutableArray();
    }

    private IEnumerable<DmHistoryEvent> Subject(DmHistoryScope scope, string id) =>
        id == null ? [] : _subjects.GetValueOrDefault((scope, id)) ?? [];

    private static int Limit(int limit) => Math.Clamp(limit, 1, 10);
    private static bool Matches(DmHistoryCoverage actual, DmHistoryCoverage filter) => filter == null ||
        (filter.EconomyId == null || filter.EconomyId == actual?.EconomyId) &&
        (filter.RegionId == null || filter.RegionId == actual?.RegionId) &&
        (filter.PlatformId == null || filter.PlatformId == actual?.PlatformId) &&
        (filter.CategoryId == null || filter.CategoryId == actual?.CategoryId) &&
        (filter.AudienceId == null || filter.AudienceId == actual?.AudienceId) &&
        (filter.CatalogVersion == null || filter.CatalogVersion == actual?.CatalogVersion);

    private static ImmutableArray<DmHistoryGroup> Timeline(IEnumerable<DmHistoryEvent> visible, HistoryProjection projection, int limit) =>
        visible.GroupBy(e => (e.CauseId != null, e.CauseId ?? e.Id))
            .Select(g => g.OrderByDescending(e => e.Significance.Score).ThenBy(e => e.EventMonth)
                .ThenBy(e => e.Id, StringComparer.Ordinal).ToArray())
            .OrderByDescending(rows => rows[0].Significance.Score).ThenBy(rows => rows[0].EventMonth)
            .ThenBy(rows => rows[0].Id, StringComparer.Ordinal).Take(Limit(limit))
            .OrderBy(rows => rows[0].EventMonth).ThenBy(rows => rows[0].Id, StringComparer.Ordinal)
            .Select(rows => new DmHistoryGroup(projection.Entry(rows[0]), rows.Skip(1)
                .OrderBy(e => e.EventMonth).ThenBy(e => e.Id, StringComparer.Ordinal).Select(projection.Entry).ToImmutableArray()))
            .ToImmutableArray();

    private sealed class HistoryProjection(DmHistoryState state, DmHistoryReader reader, DmHistorySnapshot seal = null,
        bool publicOnly = false, IReadOnlyDictionary<DmHistoryRef, DmHistoryEvent> pending = null)
    {
        private readonly HashSet<DmHistoryRef> _known = seal?.KnownEvents.ToHashSet();
        private readonly Dictionary<DmHistoryRef, bool> _grants = new();

        internal DmHistoryEvent Find(DmHistoryRef key) => pending?.GetValueOrDefault(key) ?? state._events.GetValueOrDefault(key);

        internal IEnumerable<DmHistoryEvent> Select(IEnumerable<DmHistoryEvent> candidates) =>
            candidates.Where(e => Authorized(e.Reference)).GroupBy(e => e.Id, StringComparer.Ordinal)
                .Select(g => g.MaxBy(e => e.Version));

        internal bool Authorized(DmHistoryRef key)
        {
            if (_grants.TryGetValue(key, out bool visible)) return visible;
            var e = Find(key);
            // Deny cycles even while projecting staged evidence. Archived cycles are rejected during close.
            _grants[key] = false;
            if (e == null || !InMonth(e, reader.CurrentMonth) ||
                (seal != null && (!_known.Contains(key) || !InSeal(e, seal))) ||
                (publicOnly && e.Access.Visibility != DmHistoryVisibility.Public) || !CouldRead(e.Access, reader.CompanyId)) return false;
            if (e.Access.Visibility == DmHistoryVisibility.Grant && reader.GrantAllowed?.Invoke(reader.CompanyId, e.Access) != true)
                return false;
            return _grants[key] = Required(e).All(Authorized);
        }

        internal DmHistoryEntry Entry(DmHistoryEvent e) => new(Node(e), Required(e).Select(Find)
            .OrderBy(source => source.EventMonth).ThenBy(source => source.Id, StringComparer.Ordinal).ThenBy(source => source.Version)
            .Select(Node).ToImmutableArray());

        private static DmHistoryNode Node(DmHistoryEvent e) => new(e.Id, e.Kind, e.Claim, e.EventMonth, e.VisibleMonth,
            e.RecognizedMonth, e.Summary, e.Access.Precision, e.Access.Coverage, e.InspirationSourceIds,
            e.Access.Precision == DmHistoryPrecision.Exact ? e.ObservedCoverage : null, e.AdoptionThreshold, e.WeakSignal,
            e.Version, e.AuthorityId);
    }
}
