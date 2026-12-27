using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;

public partial class GameManager
{
    private sealed class DmHistoryBatch
    {
        internal readonly Dictionary<DmHistoryRef, DmHistoryEvent> Events = new();
        internal readonly Dictionary<string, DmHistorySnapshot> Snapshots = new(StringComparer.Ordinal);
    }

    // Keyed by the in-flight context so an interrupted close never carries a staging queue into a restored world.
    private readonly ConditionalWeakTable<DmCoreMonth, DmHistoryBatch> _dmHistoryBatches = new();

    internal void StageDmHistoryEvent(DmHistoryEvent item)
    {
        if (DynamicMarketMonth is not { } active || item == null || active.Month != item.RecordedMonth)
            throw new InvalidOperationException("Dynamic market history requires the active close month");
        var batch = _dmHistoryBatches.GetValue(active, _ => new());
        if (batch.Events.TryAdd(item.Reference, item)) return;
        var prior = batch.Events[item.Reference];
        if (prior != (item with { Evidence = prior.Evidence, InspirationSourceIds = prior.InspirationSourceIds }) ||
            !prior.Evidence.SequenceEqual(item.Evidence) || !prior.InspirationSourceIds.SequenceEqual(item.InspirationSourceIds))
            throw new InvalidOperationException("Conflicting staged dynamic market event");
    }

    internal void StageDmHistorySnapshot(DmHistorySnapshot snapshot)
    {
        if (DynamicMarketMonth is not { } active || snapshot == null || snapshot.RecordedMonth != active.Month ||
            snapshot.Month < 0 || snapshot.Month > active.Month)
            throw new InvalidOperationException("Dynamic market history seal requires the active close month");
        var batch = _dmHistoryBatches.GetValue(active, _ => new());
        if (batch.Snapshots.TryAdd(snapshot.Id, snapshot)) return;
        var prior = batch.Snapshots[snapshot.Id];
        if (prior != (snapshot with { KnownEvents = prior.KnownEvents }) || !prior.KnownEvents.SequenceEqual(snapshot.KnownEvents))
            throw new InvalidOperationException("Conflicting staged dynamic market decision seal");
    }

    // The observation is an already published contact/coverage fact, not a raw exposure or sale.
    internal void StageDmHistoryAudienceMilestone(DmHistoryEvent observation, string productId,
        decimal? coveredShare = null, decimal? adoptionThreshold = null)
    {
        if (observation == null || observation.Claim != DmHistoryClaim.Fact ||
            observation.Kind is DmHistoryKind.FirstContact or DmHistoryKind.Adoption ||
            string.IsNullOrWhiteSpace(productId) || observation.ProductId != productId ||
            string.IsNullOrWhiteSpace(observation.AuthorityId) ||
            string.IsNullOrWhiteSpace(observation.Access?.Coverage?.AudienceId) ||
            observation.Access.Visibility == DmHistoryVisibility.Restricted ||
            coveredShare.HasValue != adoptionThreshold.HasValue || coveredShare is < 0 or > 1 ||
            adoptionThreshold is <= 0 or > 1)
            throw new ArgumentException("An audience milestone requires a dated observation for the product and audience");

        StageDmHistoryEvent(observation);
        DmHistoryKind kind = adoptionThreshold.HasValue ? DmHistoryKind.Adoption : DmHistoryKind.FirstContact;
        if (coveredShare < adoptionThreshold) return;
        string id = DmHistoryKey(kind.ToString(), observation.Id);
        StageDmHistoryEvent(observation with
        {
            Id = id, Kind = kind, Version = 1, Corrects = null, AnnualCandidate = true,
            Evidence = [observation.Reference], ObservedCoverage = coveredShare, AdoptionThreshold = adoptionThreshold
        });
    }

    internal void CloseDmHistoryMonth()
    {
        if (DynamicMarketMonth is not { } active) return;
        var history = DynamicMarket.History;
        if (history.LastClosedMonth >= active.Month) return;
        var batch = _dmHistoryBatches.GetValue(active, _ => new());
        CollectDmHistoryPublicReleases(history, batch, active.Month);
        CollectDmHistoryInfluence(history, batch, active.Month);
        CollectDmHistorySurvey(history, batch, active.Month);
        var attestedDecisions = batch.Events.Values.Where(e => e.SnapshotId != null && e.Kind == DmHistoryKind.Decision)
            .ToLookup(e => e.SnapshotId, StringComparer.Ordinal);
        var seals = batch.Snapshots.Values.Select(snapshot =>
        {
            var known = history.SealKnown(snapshot.KnownEvents, DmReadHistory(snapshot.CompanyId, snapshot.Month), batch.Events);
            // A delayed archive can retain the company-attested signature as it was known at signing.
            known = known.Concat(attestedDecisions[snapshot.Id].Where(e =>
                e.CompanyId == snapshot.CompanyId && e.Access.Visibility == DmHistoryVisibility.Company &&
                e.Access.Key == snapshot.CompanyId && e.EventMonth == snapshot.Month && e.VisibleMonth == snapshot.Month &&
                e.Evidence.IsEmpty && !string.IsNullOrWhiteSpace(e.AuthorityId)).Select(e => e.Reference))
                .Distinct().OrderBy(r => r.Id, StringComparer.Ordinal).ThenBy(r => r.Version).ToImmutableArray();
            return snapshot with { KnownEvents = known };
        });
        history.CommitMonth(active.Month, batch.Events.Values, seals);
        _dmHistoryBatches.Remove(active);
    }

    // Both readers use the current company identity from their trusted session/AI adapter.
    internal ImmutableArray<DmHistoryDecision> DmHistoryDecisions(string companyId, int limit = 8,
        string projectId = null, string contractId = null) => !HasIndustryCampaign ? [] :
        DynamicMarket.History.Decisions(DmReadHistory(companyId, GameMonth), limit, projectId, contractId);

    internal DmHistoryReplay QueryDmHistoryReplay(string companyId, string decisionId, DmHistoryReplayView view,
        int limit = 8, DmHistoryKind? kind = null) => !HasIndustryCampaign ? null :
        DynamicMarket.History.Replay(decisionId, DmReadHistory(companyId, GameMonth), view, limit, kind);

    internal DmHistoryYear QueryDmHistoryAnnual(string companyId, int year, string subjectCompanyId = null, int limit = 8) =>
        !HasIndustryCampaign ? new(year, []) : DynamicMarket.History.Annual(year, DmReadHistory(companyId, GameMonth), subjectCompanyId, limit);

    internal DmHistoryLineage QueryDmHistoryLineage(string companyId, string productId, DmHistoryCoverage coverage = null) =>
        !HasIndustryCampaign ? new([], [], [], []) : DynamicMarket.History.Trace(productId, DmReadHistory(companyId, GameMonth), coverage);

    private DmHistoryReader DmReadHistory(string companyId, int month)
    {
        var published = new Lazy<Dictionary<string, DmSurveyReportView>>(() =>
            GetDmSurveyReportsFor(companyId, null, month).ToDictionary(r => r.Id, StringComparer.Ordinal));
        return new(companyId, month, (_, access) => published.Value.TryGetValue(access.Key, out var view) &&
            CanReadDmHistoryReport(view, access));
    }

    private static bool CanReadDmHistoryReport(DmSurveyReportView view, DmHistoryAccess access)
    {
        if (access.Precision == DmHistoryPrecision.Exact && view.Estimate == null ||
            access.Precision == DmHistoryPrecision.Banded && (view.Lower == null || view.Upper == null)) return false;
        var scope = access.Coverage;
        if (scope == null) return true;
        return scope.RegionId == null && (scope.EconomyId == null ||
            view.CoveredEconomies is [var economy] && scope.EconomyId == economy) &&
            (scope.PlatformId == null || scope.PlatformId == view.Scope.Platform) &&
            (scope.CategoryId == null || scope.CategoryId == view.Scope.Category) &&
            (scope.AudienceId == null || scope.AudienceId == view.Scope.Audience) &&
            (scope.CatalogVersion == null || view.GeographyVersions is [var geography] && scope.CatalogVersion == geography);
    }

    private void CollectDmHistoryPublicReleases(DmHistoryState history, DmHistoryBatch batch, int month)
    {
        // Read the public intelligence register. It already applies legal disclosure lag to booked releases.
        foreach (var report in ObserveCompetitorGameReleases(month))
        {
            if (report.Available <= history.LastClosedMonth || report.MarketMonth < 0) continue;
            int when = report.MarketMonth;
            string id = DmHistoryKey("release", report.WorkId);
            AddDmHistoryEvent(history, batch, new(id, DmHistoryKind.Release, when, report.Available, month,
                CalendarYearAt(when), report.Title, DmHistoryAccess.Public)
            {
                CompanyId = report.StudioId, ProjectId = report.WorkId, ProductId = report.WorkId,
                AnnualCandidate = true, AuthorityId = report.WorkId, Significance = new(1, 0, 0, 3)
            });
        }
    }

    private void CollectDmHistorySurvey(DmHistoryState history, DmHistoryBatch batch, int month)
    {
        var survey = DynamicMarket.Survey;
        // Retain only verified signing, delivery and clearance milestones. Do not archive sample subjects or cash balances.
        foreach (var contract in survey.Contracts.Values)
        foreach (var period in contract.Periods)
        foreach (string party in new[] { contract.Buyer, contract.Supplier })
        {
            if (string.IsNullOrWhiteSpace(party)) continue;
            var owner = new DmHistoryAccess(DmHistoryVisibility.Company, party);
            foreach (var version in period.History)
            {
                if (!InWindow(version.EffectiveMonth)) continue;
                string seal = DmHistoryKey("survey-decision", version.ClearanceId, party);
                string eventId = DmHistoryKey("survey-signing", version.ClearanceId, party);
                if (history.Contains(new(eventId, 1))) continue;
                AddDmHistoryEvent(history, batch, new(eventId, DmHistoryKind.Decision, version.EffectiveMonth,
                    version.EffectiveMonth, month, CalendarYearAt(version.EffectiveMonth), contract.Id, owner)
                {
                    CompanyId = party, ContractId = contract.Id, SnapshotId = seal, AuthorityId = version.ClearanceId,
                    Significance = new(0, 1, 3, 3), AnnualCandidate = true
                });
                batch.Snapshots.TryAdd(seal, new(seal, party, version.EffectiveMonth, FormattableString.Invariant($"{contract.Id} · {period.Index + 1}/{version.Version}"))
                { RecordedMonth = month, ContractId = contract.Id, KnownEvents = [new(eventId, 1)] });
            }
            if (period.SubmittedMonth is int submitted && InWindow(submitted) &&
                period.ReportId is { } reportId && survey.Reports.TryGetValue(reportId, out var report))
            {
                string id = DmHistoryKey("survey-report", reportId, party);
                AddDmHistoryEvent(history, batch, new(id, DmHistoryKind.Fulfillment, submitted,
                    Math.Max(submitted, report.View.PublishedMonth), month, CalendarYearAt(submitted),
                    reportId, new(DmHistoryVisibility.Grant, reportId, ViewerCompanyId: party))
                { CompanyId = party, ContractId = contract.Id, AuthorityId = reportId, Significance = new(0, 1, 2, 2) });
            }
            if (period.SettledMonth is int settled && InWindow(settled))
            {
                string clearance = DmSurveyClearance(contract, period, "settle");
                if (!survey.Ledger.TryGetValue(clearance, out var entry)) continue;
                string id = DmHistoryKey("survey-settlement", clearance, party);
                AddDmHistoryEvent(history, batch, new(id, DmHistoryKind.Outcome, settled, settled, month,
                    CalendarYearAt(settled), string.IsNullOrWhiteSpace(entry.Reason) ? entry.Id : entry.Reason, owner)
                {
                    CompanyId = party, ContractId = contract.Id, AuthorityId = entry.Id,
                    Significance = new(0, 2, 2, 3), AnnualCandidate = true
                });
            }
        }

        bool InWindow(int occurred) => occurred >= 0 && occurred <= month && occurred >= Math.Max(0, history.LastClosedMonth);
    }

    private void CollectDmHistoryInfluence(DmHistoryState history, DmHistoryBatch batch, int month)
    {
        // The social publication exposes credited designs. Similarity alone cannot establish a reference.
        var access = new DmHistoryAccess(DmHistoryVisibility.Company, PlayerTechCompany);
        foreach (var post in _socialPosts.Where(p => p.Month >= Math.Max(0, history.LastClosedMonth) && p.Month <= month))
        {
            if (post.Influence is not { } entry || entry.Month < 0 || entry.Month > post.Month) continue;
            bool recognition = entry.Kind == IndustryInfluenceKind.CulturalHistory;
            int when = recognition ? entry.Origin.ReleaseMonth : entry.Month;
            if (when < 0 || when > post.Month) continue;
            if (!recognition && entry.Adopter.WorkId == entry.Source.WorkId) continue;
            string authority = post.Id.ToString("D");
            string receipt = DmHistoryKey("credited-design-post", authority);
            string id = DmHistoryKey("credited-design", authority);
            AddDmHistoryEvent(history, batch, new(receipt, DmHistoryKind.PublicMilestone, post.Month, post.Month, month,
                CalendarYearAt(post.Month), entry.Adopter.Title, access) { AuthorityId = authority });
            AddDmHistoryEvent(history, batch, new(id, recognition ? DmHistoryKind.TurningPoint : DmHistoryKind.Inspiration,
                when, post.Month, month, CalendarYearAt(when),
                recognition ? entry.Origin.Title : entry.Adopter.Title, access)
            {
                CompanyId = PlayerTechCompany, ProjectId = recognition ? null : entry.Adopter.WorkId,
                ProductId = recognition ? entry.Origin.WorkId : entry.Adopter.WorkId,
                InspirationSourceIds = recognition ? [] : [entry.Source.WorkId],
                Evidence = [new(receipt, 1)], AuthorityId = authority,
                RecognizedMonth = recognition ? post.Month : null,
                AnnualCandidate = recognition, Significance = new(2, 0, 0, 3)
            });
        }
    }

    internal static string DmHistoryKey(string kind, params string[] parts) => kind + "/" +
        string.Concat(parts.Select(part => FormattableString.Invariant($"{part.Length}:{part}")));

    private static void AddDmHistoryEvent(DmHistoryState history, DmHistoryBatch batch, DmHistoryEvent item)
    {
        if (!history.Contains(item.Reference)) batch.Events.TryAdd(item.Reference, item);
    }
}
