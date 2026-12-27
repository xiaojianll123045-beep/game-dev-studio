using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static bool DmAdvisorTermsCover(DmSurveyTerms terms, DmAdvisorTopic topic) =>
        terms.Scope.Metric == topic.Metric && (topic.EconomyId == null || terms.Scope.Economies.Contains(topic.EconomyId)) &&
        (topic.Category == null || terms.Scope.Category == topic.Category) && (topic.PlatformId == null || terms.Scope.Platform == topic.PlatformId) &&
        (topic.MinimumConfidence != DmSurveyConfidence.Representative || terms.Method == DmSurveyMethod.Probability) &&
        terms.TargetEffectiveSamples >= topic.MinimumEffectiveSamples && terms.Price <= topic.MaximumCents;

    private long DmAdvisorManageContracts(string buyer, DmAdvisorPolicy policy, int month, DmAdvisorTopic[] topics, long committed,
        IReadOnlyList<DmSurveyReportView> reports)
    {
        if (policy.Preset == DmAdvisorPreset.PublicOnly) return 0;
        long spent = 0;
        long Room() => DmAdvisorAutomation.Room(policy, DmAdvisorCash(buyer), committed, spent);
        foreach (var c in GetDmSurveyContractsFor(buyer).Where(x => x.Buyer == buyer))
        {
            if (c.Status == DmSurveyContractStatus.Signed)
            {
                foreach (var p in c.Periods.Where(p => p.Amendment is { Result: null } && p.Escrow > 0))
                {
                    var a = p.Amendment;
                    // Only accept the same variant already selected by the supplier with a live proposal.
                    if (a.BuyerCandidate != null || a.SupplierCandidate is not int index || a.ExpiresMonth < month ||
                        a.OldVersion != p.Version || (uint)index >= a.Candidates.Length) continue;
                    var t = a.Candidates[index];
                    var old = p.Terms;
                    long delta = t.Price - p.Escrow;
                    bool narrower = !DmSurveySampling.Same(t.Scope, old.Scope);
                    bool quality = t.MaximumError <= old.MaximumError && t.MinimumCoverage >= old.MinimumCoverage &&
                        t.TargetEffectiveSamples >= old.TargetEffectiveSamples && t.DeliveryMonth <= old.LastUsefulMonth;
                    bool allowed = quality && DmAdvisorAutomation.TryAuthorize(policy, DmAdvisorAutomationAction.Amend, c.Supplier,
                        Math.Max(0, delta), Room(), delta, narrower, t.DeliveryMonth < old.DeliveryMonth, true);
                    if (!allowed)
                    {
                        DmAdvisorLog(buyer, new(month, policy.Version, DmAdvisorAutomationAction.Amend, c.Id, 0, "authority", true, []));
                        continue;
                    }
                    var authority = new DmSurveyAmendmentAuthority(
                        DmAdvisorOperationId(month, policy.Version, buyer, c.Id + "/" + p.Index + "/" + a.Id),
                        p.Index, p.Version, month, t.Price, t.Price, t.Guarantee, t.DeliveryMonth, t.MaximumError,
                        t.MinimumCoverage, narrower, t.TargetEffectiveSamples);
                    if (!AuthorizeDmSurveyAmendmentAt(buyer, c.Id, authority, month, false) ||
                        DmSurveyAt(DmSurveyFind(c.Id), p.Index)?.Version != a.NewVersion)
                    {
                        DmAdvisorLog(buyer, new(month, policy.Version, DmAdvisorAutomationAction.Amend, c.Id, 0, "recheck-failed", true, []));
                        continue;
                    }
                    spent += Math.Max(0, delta);
                    DmAdvisorLog(buyer, new(month, policy.Version, DmAdvisorAutomationAction.Amend, c.Id, delta, "amendment", false, []));
                    DmAdvisorStageDecision(buyer, month, policy.Version, "amendment", c.Id, a.Id, []);
                }
                continue;
            }
            if (c.Status == DmSurveyContractStatus.Closed && c.Periods.Length > 0 && c.Periods.All(p => p.Status == DmSurveyPeriodStatus.Accepted))
            {
                var last = c.Periods[^1];
                if (c.AutoRenew || !topics.Any(t => DmAdvisorTermsCover(last.Terms, t)) ||
                    !DmAdvisorAutomation.TryAuthorize(policy, DmAdvisorAutomationAction.Renew, c.Supplier, last.Terms.Price, Room())) continue;
                if (!ConfigureDmSurveyRenewalAt(buyer, c.Id, true, policy.IntervalMonths, last.Terms.Price, month + 120, month)) continue;
                var state = DmSurveyFind(c.Id);
                DmSurveyRenew(state, month);
                ConfigureDmSurveyRenewalAt(buyer, c.Id, false, 0, 0, 0, month);
                if (state.Periods.Count == c.Periods.Length) continue;
                spent += last.Terms.Price;
                DmAdvisorLog(buyer, new(month, policy.Version, DmAdvisorAutomationAction.Renew, c.Id, last.Terms.Price, "renewal", false, []));
                DmAdvisorStageDecision(buyer, month, policy.Version, "renewal", c.Id, c.Id + "/" + last.Index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    reports.Where(r => r.Id == last.ReportId));
                continue;
            }
            if (c.Status != DmSurveyContractStatus.Quoted || c.BuyerConfirmed || !c.SupplierConfirmed || c.Periods.Length != 1 ||
                !DynamicMarket.Advisor.Requests.TryGetValue(c.Id, out var request) || request.Company != buyer || request.Version != policy.Version) continue;
            var quote = c.Periods[0].Terms;
            if (reports.Any(r => DmAdvisorAutomation.Covers(r, request.Topic, month))) continue;
            if (!DmAdvisorTermsCover(quote, request.Topic) || quote.Price > request.Cap || quote.StartMonth <= month ||
                !DmAdvisorAutomation.TryAuthorize(policy, DmAdvisorAutomationAction.Commission, c.Supplier, quote.Price, Room(),
                    rush: quote.DeliveryMonth - quote.StartMonth < 2)) continue;
            if (!ConfirmDmSurveyAt(buyer, c.Id, c.QuoteVersion, month, false)) continue;
            spent += quote.Price;
            DmAdvisorLog(buyer, new(month, policy.Version, DmAdvisorAutomationAction.Commission, c.Id, quote.Price, "commission", false, []));
            DmAdvisorStageDecision(buyer, month, policy.Version, "commission", c.Id, c.Id, []);
        }
        return spent;
    }

    private void DmAdvisorRequestGaps(string buyer, DmAdvisorPolicy policy, int month, DmAdvisorTopic[] gaps, long room)
    {
        if (policy.Preset == DmAdvisorPreset.PublicOnly) return;
        var current = GetDmSurveyContractsFor(buyer).Where(c => c.Buyer == buyer && c.Status != DmSurveyContractStatus.Closed).ToArray();
        foreach (var topic in gaps)
        {
            if (room <= 0 || topic.EconomyId == null || current.Any(c => c.Periods.Any(p =>
                p.Status is not (DmSurveyPeriodStatus.Accepted or DmSurveyPeriodStatus.Refunded or DmSurveyPeriodStatus.Cancelled) &&
                DmAdvisorTermsCover(p.Terms, topic)))) continue;
            long cap = Math.Min(DmSurveyMaxPrice, Math.Min(room, topic.MaximumCents));
            int start = month + 2, delivery = start + 2;
            var terms = new DmSurveyTerms(new(topic.Metric, [topic.EconomyId], topic.Category, topic.PlatformId),
                topic.MinimumConfidence == DmSurveyConfidence.Representative ? DmSurveyMethod.Probability : DmSurveyMethod.Convenience,
                start, start + 1, start, delivery, delivery + 1, delivery + 2, delivery,
                Math.Max(12, topic.MinimumEffectiveSamples), topic.MinimumConfidence == DmSurveyConfidence.Representative ? .2 : 1,
                1, cap, 0);
            string id = DmAdvisorOperationId(month, policy.Version, buyer, DmAdvisorScopeId(new(topic.EconomyId, topic.Metric, topic.PlatformId, topic.Category)));
            if (!RequestDmSurveyAt(buyer, id, [terms], month)) continue;
            DynamicMarket.Advisor.Requests.Add(id, new(buyer, policy.Version, topic, cap));
            DmAdvisorLog(buyer, new(month, policy.Version, DmAdvisorAutomationAction.Commission, id, 0, "request-quote", false, []));
            DmAdvisorStageDecision(buyer, month, policy.Version, "request-quote", id, id, []);
            room -= cap;
        }
    }

    private void DmAdvisorStageDecision(string company, int month, int version, string reason, string contract,
        string authority, IEnumerable<DmSurveyReportView> reports, string project = null)
    {
        if (DynamicMarketMonth?.Month != month) return;
        string id = DmAdvisorOperationId(month, version, company, reason + "/" + authority);
        List<DmHistoryRef> known = [];
        foreach (var report in reports.DistinctBy(r => r.Id))
        {
            string evidenceId = DmAdvisorOperationId(month, version, company, "evidence/" + report.Id);
            var item = new DmHistoryEvent(evidenceId, DmHistoryKind.WeakSignal, report.ObserveThrough, report.PublishedMonth, month,
                CalendarYearAt(report.ObserveThrough), report.Scope.Metric,
                new(DmHistoryVisibility.Grant, report.Id) { ViewerCompanyId = company })
            { CompanyId = company, AuthorityId = report.Id };
            StageDmHistoryEvent(item);
            known.Add(item.Reference);
        }
        var decision = new DmHistoryEvent(id + "/decision", DmHistoryKind.Decision, month, month, month, CalendarYearAt(month),
            "dm.advisor.decision." + reason, new(DmHistoryVisibility.Company, company))
        { CompanyId = company, ProjectId = project, ContractId = contract, SnapshotId = id, AuthorityId = authority };
        StageDmHistoryEvent(decision);
        known.Add(decision.Reference);
        StageDmHistorySnapshot(new(id, company, month, id) { ContractId = contract, ProjectId = project, KnownEvents = [.. known] });
    }
}
