using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public partial class GameManager
{
    internal DmAdvisorRanking GetDmAdvisorRanking(string companyId, string departmentId, DmAdvisorQuery query = null)
    {
        int closed = HasIndustryCampaign ? DynamicMarket.LastClosedMonth : -1;
        if (closed < 0 || companyId != DmSurveySessionCompany) return new(closed, []);
        query ??= new();
        var evidence = GetDmAdvisorEvidence(companyId, departmentId, GameMonth, query.SalesMonths).ToArray();
        var pilots = DmAdvisorOwnPilots(companyId, closed, query.SalesMonths).ToArray();
        var proposals = pilots.Select(p => p.Candidate).ToArray();
        var candidates = proposals.Concat(evidence.Select(e => e.Scope).Distinct()
            .Where(scope => !proposals.Any(p => p.Scope == scope)).Select(scope => new DmAdvisor.Candidate(DmAdvisorScopeId(scope), scope)));
        return DmAdvisor.Rank(closed, GameMonth, query, candidates, evidence.Concat(pilots.Select(p => p.Evidence)));
    }

    internal DmAdvisorWindowCheck RecheckDmAdvisorOpportunity(string companyId, string departmentId, DmAdvisorQuery query, DmAdvisorRow oldRow) =>
        DmAdvisor.Recheck(oldRow, GetDmAdvisorRanking(companyId, departmentId, query).Rows.FirstOrDefault(r => r.Id == oldRow?.Id));

    internal DmAdvisorRanking RankDmAdvisorQuotes(string companyId, string departmentId, DmAdvisorQuery query,
        IEnumerable<DmAdvisor.Candidate> companyQuotes)
    {
        int closed = HasIndustryCampaign ? DynamicMarket.LastClosedMonth : -1;
        if (closed < 0 || !DmSurveyOperating(companyId)) return new(closed, []);
        query ??= new();
        return DmAdvisor.Rank(closed, GameMonth, query, companyQuotes, GetDmAdvisorEvidence(companyId, departmentId, GameMonth, query.SalesMonths));
    }

    private static string DmAdvisorScopeId(DmAdvisorScope scope) => string.Concat(new[] { scope.EconomyId, scope.RegionId,
        scope.PlatformId, scope.Category }.Select(v => (v?.Length ?? -1).ToString(CultureInfo.InvariantCulture) + ":" + v));

    private IEnumerable<DmAdvisor.Evidence> GetDmAdvisorEvidence(string companyId, string departmentId, int month, int salesMonths)
    {
        foreach (var report in GetDmSurveyReportsFor(companyId, departmentId, month))
        {
            if (report.Scope == null || report.Confidence == DmSurveyConfidence.Unknown || report.Scope.Audience != null) continue;
            string economy = report.Scope.Economies.Length == 1 ? report.Scope.Economies[0] : null;
            var regions = report.Scope.Economies.Select(EconomicRegionCatalog.ForEconomy).Distinct().ToArray();
            var scope = new DmAdvisorScope(economy, regions.Length == 1 ? regions[0] : null, report.Scope.Platform, report.Scope.Category);
            string source = report.Sources.FirstOrDefault() ?? report.Scope.Metric;
            yield return new(new(report.Id, source, report.ObserveThrough, report.PublishedMonth), scope, salesMonths, null, null, null, null);
        }
    }

    internal DmAdvisorPolicy GetDmAdvisorPolicy(string companyId) => HasIndustryCampaign && companyId == DmSurveySessionCompany &&
        DynamicMarket.Advisor.Policies.TryGetValue(companyId, out var policy) ? DmAdvisorAutomation.Copy(policy) : new();

    internal bool SetDmAdvisorPolicy(string companyId, DmAdvisorPolicy policy, int expectedVersion)
    {
        if (!CanRunDmSurveyCommandFor(companyId) || !DmSurveyOperating(companyId) || !DmAdvisorAutomation.Valid(policy) ||
            expectedVersion != GetDmAdvisorPolicy(companyId).Version || expectedVersion == int.MaxValue) return false;
        DynamicMarket.Advisor.Policies[companyId] = DmAdvisorAutomation.Copy(policy) with { Version = expectedVersion + 1 };
        return true;
    }

    internal IReadOnlyList<DmAdvisorActivity> GetDmAdvisorActivity(string companyId) => HasIndustryCampaign &&
        companyId == DmSurveySessionCompany && DynamicMarket.Advisor.Activity.TryGetValue(companyId, out var log)
        ? log.Select(a => a with { ReportIds = a.ReportIds.ToArray() }).ToArray() : [];

    internal DmAdvisorPolicyPreview PreviewDmAdvisorPolicy(string companyId, DmAdvisorPolicy policy) =>
        !HasIndustryCampaign || companyId != DmSurveySessionCompany || !DmSurveyOperating(companyId) || !DmAdvisorAutomation.Valid(policy) ? null :
        PreviewDmAdvisorAt(companyId, policy, GameMonth);

    private string DmAdvisorHome(string companyId) => companyId == PlayerTechCompany ? HomeEconomy :
        DmSurveyStudio(companyId) is { } studio ? EconomicRegionCatalog.DefaultEconomy(F02StudioHome(studio)) : null;

    private long DmAdvisorCash(string companyId) => companyId == PlayerTechCompany ? DmSurveySpendable(companyId, long.MaxValue) :
        DmSurveyStudio(companyId) is { } studio ? (long)Math.Min(long.MaxValue, decimal.Floor(TechFreeCapital(studio) * 100m)) : 0;

    private long DmAdvisorCommitted(string companyId, int month)
    {
        var due = GetDmSurveyContractsFor(companyId).Where(c => c.Buyer == companyId && c.Status == DmSurveyContractStatus.Signed)
            .SelectMany(c => c.Periods).Where(p => p.Escrow == 0 && p.Terms.StartMonth <= month &&
                p.Status is not (DmSurveyPeriodStatus.Accepted or DmSurveyPeriodStatus.Refunded or DmSurveyPeriodStatus.Cancelled));
        return (long)Math.Clamp(due.Sum(p => (decimal)p.Terms.Price), 0m, long.MaxValue);
    }

    private DmAdvisorPolicyPreview PreviewDmAdvisorAt(string companyId, DmAdvisorPolicy policy, int month) =>
        DmAdvisorAutomation.Preview(policy, DmAdvisorHome(companyId), month, DmAdvisorCash(companyId), DmAdvisorCommitted(companyId, month + policy.IntervalMonths),
            GetDmSurveyReportsFor(companyId, null, month), GetDmSurveyOffersFor(companyId, month));

    private void DmAdvisorLog(string companyId, DmAdvisorActivity entry)
    {
        var logs = DynamicMarket.Advisor.Activity;
        if (!logs.TryGetValue(companyId, out var list)) logs[companyId] = list = [];
        list.Add(entry);
    }

    internal void CloseDmAdvisorMonth(int month)
    {
        var state = DynamicMarket.Advisor;
        if (month <= state.LastClosedMonth) return;
        foreach (var (companyId, policy) in state.Policies.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!policy.Enabled || !DmSurveyOperating(companyId) || state.LastRuns.TryGetValue(companyId, out int last) &&
                month - last < policy.IntervalMonths) continue;
            DmAdvisorRun(companyId, policy, month);
            state.LastRuns[companyId] = month;
        }
        state.LastClosedMonth = month;
    }

    private void DmAdvisorRun(string companyId, DmAdvisorPolicy policy, int month)
    {
        var preview = PreviewDmAdvisorAt(companyId, policy, month);
        var offers = GetDmSurveyOffersFor(companyId, month).ToDictionary(o => o.Id, StringComparer.Ordinal);
        var authorized = GetDmSurveyReportsFor(companyId, null, month);
        long spent = DmAdvisorManageContracts(companyId, policy, month, preview.Topics, preview.CommittedCents, authorized);
        foreach (string offerId in preview.OfferIds)
        {
            var offer = offers[offerId];
            long room = DmAdvisorAutomation.Room(policy, DmAdvisorCash(companyId), preview.CommittedCents, spent);
            if (!DmAdvisorAutomation.TryAuthorize(policy, DmAdvisorAutomationAction.Buy, offer.Supplier, offer.Price, room))
            {
                DmAdvisorLog(companyId, new(month, policy.Version, DmAdvisorAutomationAction.Buy, offerId, 0, "budget", true, []));
                continue;
            }
            string id = DmAdvisorOperationId(month, policy.Version, companyId, offerId);
            bool bought = BuyDmSurveyReportAt(companyId, offerId, id, month, false);
            if (bought)
            {
                spent += offer.Price;
                DmAdvisorStageDecision(companyId, month, policy.Version, "report-purchase", null, offerId, []);
            }
            DmAdvisorLog(companyId, new(month, policy.Version, DmAdvisorAutomationAction.Buy, offerId, bought ? offer.Price : 0,
                bought ? "covered" : "offer-changed", !bought, bought ? [offer.Preview.Id] : []));
        }
        foreach (string reason in preview.Alerts)
            DmAdvisorLog(companyId, new(month, policy.Version, null, null, 0, reason, true, []));
        var currentReports = GetDmSurveyReportsFor(companyId, null, month);
        var gaps = preview.Topics.Where(topic => topic.Required &&
            !currentReports.Any(report => DmAdvisorAutomation.Covers(report, topic, month))).ToArray();
        foreach (var topic in gaps)
            DmAdvisorLog(companyId, new(month, policy.Version, null, topic.Metric, 0, "public-fallback", true, []));
        DmAdvisorRequestGaps(companyId, policy, month, gaps,
            DmAdvisorAutomation.Room(policy, DmAdvisorCash(companyId), preview.CommittedCents, spent));
        foreach (var request in DynamicMarket.Advisor.Requests.Where(r => r.Value.Company == companyId &&
                     DmSurveyFind(r.Key)?.Status is DmSurveyContractStatus.Signed or DmSurveyContractStatus.Closed).Select(r => r.Key).ToArray())
            DynamicMarket.Advisor.Requests.Remove(request);
    }
}
