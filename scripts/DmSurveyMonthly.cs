using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal void CloseDmSurveyMonth(int month, IEnumerable<DmSurveySample> permittedSamples)
    {
        var book = DmSurveyBook;
        if (book == null || month <= book.LastClosedMonth) return;
        ulong seed = DynamicMarketMonth is { } active ? unchecked((uint)active.Seed) : ReplayStreams?.DomainSeed("dm-survey") ?? 0;
        DmUnitSurveyConsent.ApplyWithdrawals(book, month, seed);
        var current = (permittedSamples ?? []).Concat(DmSurveyPublicEvidence(month)).Where(DmSurveySampling.Valid)
            .Where(s => s.VisibleMonth <= month && DmSurveySampleConsent(s)).ToArray();
        var eligible = book.RecentSamples.Concat(current).Where(s => s.VisibleMonth >= month - 12 && DmSurveySampleConsent(s));
        static (string,string,int,string,string,string,string,long?) Key(DmSurveySample s) =>
            (s.SubjectId, s.SourceId, s.ObservedMonth, s.EconomyId, s.Metric, s.AuthorizedCompany, s.AuthorizedContract, s.InterviewAuthorization);
        var input = new List<DmSurveySample>(book.RecentSamples.Count + current.Length);
        var seen = new HashSet<(string,string,int,string,string,string,string,long?)>();
        int lastObserved = int.MinValue;
        foreach (var sample in eligible) {
            // ObservedMonth is part of the key. Late evidence can revisit a previous month.
            if (sample.ObservedMonth < lastObserved) {
                input = eligible.DistinctBy(Key).ToList();
                break;
            }
            if (sample.ObservedMonth != lastObserved) {
                seen.Clear();
                lastObserved = sample.ObservedMonth;
            }
            if (seen.Add(Key(sample))) input.Add(sample);
        }
#if DEBUG
        if (Environment.GetEnvironmentVariable("GDT_DM_GROWTH") == "1") {
            if (!eligible.DistinctBy(Key).SequenceEqual(input)) throw new InvalidOperationException("Survey window order mismatch");
            Godot.GD.Print($"SURVEY INDEX month={month} capacity={seen.EnsureCapacity(0)} count={input.Count}");
            int shelf = 0, fresh = 0;
            foreach (var sample in input) {
                if (sample.SourceId == "observed-retail-shelf") shelf++;
                if (sample.ObservedMonth == month) fresh++;
            }
            Godot.GD.Print($"SURVEY WINDOW month={month} prior={book.RecentSamples.Count} current={current.Length} retained={input.Count} fresh={fresh} shelf={shelf}");
        }
#endif
        book.RecentSamples = input;
        DmSurveyPublishPublic(current, month);
        var capacity = new Dictionary<string, DmSurveyWork>(StringComparer.Ordinal);
        foreach (var (company, d) in book.Departments.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            if (d.Suspended) continue;
            if (!DmSurveyCompanyExists(company)) { DmSurveyExit(company, d, month); continue; }
            if (!DmSurveyOperating(company)) continue;
            long expense = d.Plan.MonthlyCost;
            if (DmSurveySpendable(company, expense) < expense)
            {
                if (d.Plan.AutoManage) DmSurveyExit(company, d, month);
                continue;
            }
            if (expense > 0)
            {
                string id = FormattableString.Invariant($"dm-survey/overhead/{Uri.EscapeDataString(company)}/{month}");
                DmSurveyPost(new(id, null, -1, 1, month, null, company, 0, -expense, 0, 0, expense, 0, 0, "department-overhead"));
            }
            capacity[company] = DmSurveyCapacity(company, d.Plan, true, false);
        }
        foreach (var c in book.Contracts.Values.OrderBy(c => c.Id, StringComparer.Ordinal).ToArray())
        {
            if (c.Status is DmSurveyContractStatus.Requested or DmSurveyContractStatus.Quoted)
            {
                if (c.Periods[0].Terms.DeliveryMonth <= month || !DmSurveyOperating(c.Buyer))
                {
                    c.Status = DmSurveyContractStatus.Closed;
                    foreach (var p in c.Periods) { p.Status = DmSurveyPeriodStatus.Cancelled; p.SettledMonth = month; p.Reason = "quote-expired"; }
                }
                continue;
            }
            if (c.AutoRenew && c.Periods.All(p => p.Terminal)) DmSurveyRenew(c, month);
            if (c.Status != DmSurveyContractStatus.Signed) continue;
            // A completed installment may release its slot before a second installment starts in the same month.
            foreach (var p in c.Periods.Where(p => !p.Terminal && p.Terms.StartMonth <= month))
            {
                if (p.Index > 0 && c.Periods[p.Index - 1].Status != DmSurveyPeriodStatus.Accepted) break;
                if (p.Escrow == 0)
                {
                    if (DmSurveyCompanyExists(c.Buyer) && DmSurveyCompanyExists(c.Supplier) &&
                        (!DmSurveyOperating(c.Buyer) || !DmSurveyOperating(c.Supplier)) && month < p.Terms.DeliveryMonth) break;
                    if (!DmSurveyOperating(c.Buyer) || !DmSurveyCanFund(c, p.Terms.Price, p.Terms.Guarantee) || !DmSurveyOperating(c.Supplier))
                    { DmSurveySettle(c, p, month, 0, 0, "installment-unfunded"); break; }
                    DmSurveyLock(c, p, month);
                }
                if (!DmSurveyCompanyExists(c.Buyer))
                { DmSurveySettle(c, p, month, Math.Min(p.DirectCost, p.Terms.CancellationLimit), 0, "buyer-cancelled"); break; }
                if (CanReadCheckoutPeriod(c, p)) DmSurveyTryAutomaticAmendment(c, p, month);
                if (p.Status is not (DmSurveyPeriodStatus.Delivered or DmSurveyPeriodStatus.Disputed))
                    DmSurveyWorkPeriod(c, p, input, capacity, month, seed);
                if (CanReadCheckoutPeriod(c, p)) DmSurveyOfferRiskAmendment(c, p, month);
                if (p.Status == DmSurveyPeriodStatus.Disputed ? month >= p.Terms.DisputeEndMonth : month >= p.Terms.AcceptanceMonth)
                {
                    bool qualifies = DmSurveyMeets(c, p);
                    DmSurveySettle(c, p, month, qualifies ? p.Escrow : 0, qualifies ? 0 : p.Guarantee,
                        qualifies ? "automatic-acceptance" : "deadline-evidence-failed");
                }
                if (p.Status != DmSurveyPeriodStatus.Accepted) break;
            }
        }
        foreach (string company in capacity.Keys.Order(StringComparer.Ordinal))
            DmSurveyWorkBrief(company, book.Departments[company], input, month, seed);
        DmSurveyRespondToDemand(month);
        book.LastClosedMonth = month;
    }

    private void DmSurveyWorkPeriod(DmSurveyContract c, DmSurveyPeriod p, IReadOnlyList<DmSurveySample> input,
        Dictionary<string, DmSurveyWork> capacity, int month, ulong seed)
    {
        if (p.LastWorkMonth >= month) return;
        p.LastWorkMonth = month;
        var terms = p.Terms;
        var plan = DmSurveyDepartmentFor(c.Supplier)?.Plan;
        var need = DmSurveyRequired(terms).Remaining(p.Completed);
        var available = capacity.GetValueOrDefault(c.Supplier);
        var slot = p.Reservations.GetValueOrDefault(month);
        bool deviceQuestion = IsDmSurveyDeviceQuestion(terms);
        bool checkoutQuestion = DmUnitSurveyClassification.IsMetric(terms.Scope.Metric);
        if (deviceQuestion && month < terms.ObserveThrough || checkoutQuestion && month < terms.ObserveFrom) return;
        var hours = DmSurveySerialHours(need, DmSurveyWork.Min(available, slot));
        DmSurveySample[] sources = plan == null ? [] : input.Where(s => plan.Economies.Contains(s.EconomyId, StringComparer.Ordinal) && plan.Methods.Contains(s.Method)).ToArray();
        p.Samples.RemoveAll(s => !DmSurveySampleConsent(s) || checkoutQuestion && !DmUnitSurveyConsent.MatchesPeriod(DmSurveyBook, s, c, p));
        int limit = plan == null ? 0 : Math.Min(100_000 - p.Samples.Count, (int)Math.Min(100_000, Math.Floor(hours.Sampling * 5d * plan.SurveySkill)));
        if (checkoutQuestion && limit > 0 && plan.CostPerSample > 0)
            limit = (int)(DmSurveySpendable(c.Supplier, checked(limit * plan.CostPerSample)) / plan.CostPerSample);
        var device = deviceQuestion && p.FrameAudit == null ? DmSurveyRunDeviceQuestion(c.Supplier, terms, month, seed, limit) : default;
        var checkout = checkoutQuestion && DmSurveyOperating(c.Supplier) && DmSurveyOperating(c.Buyer) ?
            CollectDmCheckoutFollowUp(c, p, month, seed, limit) : default;
        var observations = checkoutQuestion ? Array.Empty<DmSurveySample>() : deviceQuestion ? device.Samples ?? [] : DmSurveySampling.Draw(sources, p.Samples, terms, c.Supplier,
            DmSurveyClearance(c, p, "sample"), month, seed, limit, contractId: c.Id);
        long unitCost = plan?.CostPerSample ?? 0;
        long cost = checkoutQuestion ? DmUnitSurveyContacts.Cost(checkout.Contacts, unitCost) :
            checked((device.Audit?.Invited ?? observations.Length) * unitCost);
        long unpaid = cost - DmSurveySpendable(c.Supplier, cost);
        if (unpaid > 0) { hours = default; observations = []; cost = 0; }
        else if (device.Audit != null) p.FrameAudit = device.Audit;
        if (cost > 0)
            DmSurveyPost(new(DmSurveyClearance(c, p, FormattableString.Invariant($"work/{month}")), c.Id, p.Index, p.Version, month,
                c.Buyer, c.Supplier, 0, -cost, 0, 0, cost, 0, 0, "sampling-cost"));
        if (unpaid == 0 && checkout.Contacts is { Length: > 0 })
        {
            DmSurveyBook.CheckoutContacts.AddRange(checkout.Contacts);
            observations = DmUnitSurveyConsent.Record(DmSurveyBook, checkout.Responses);
        }
        if (capacity.ContainsKey(c.Supplier)) capacity[c.Supplier] = available.Remaining(hours);
        p.Completed += hours;
        p.DirectCost = checked(p.DirectCost + cost);
        p.Samples.AddRange(observations);
        string reportId = DmSurveyClearance(c, p, "report");
        var view = DmSurveyWithFrame(DmSurveySampling.Summarize(reportId, terms, p.Samples, month), p.FrameAudit);
        var remaining = DmSurveyRequired(terms).Remaining(p.Completed);
        var reasons = new List<string>();
        int earliest = remaining == default ? Math.Max(month, terms.ObserveThrough) : terms.DeliveryMonth + 1;
        if (remaining != default && DmSurveyPlan(c.Supplier, [p], month + 1, p, out var schedule))
        {
            p.Reservations = schedule[p.Index];
            earliest = Math.Max(terms.ObserveThrough, schedule[p.Index].Keys.DefaultIfEmpty(month).Max());
        }
        if (earliest > terms.DeliveryMonth) reasons.Add("delivery");
        if (view.Coverage < terms.MinimumCoverage) reasons.Add("coverage");
        if ((view.EffectiveSamples ?? view.Sources.Length) < terms.TargetEffectiveSamples ||
            terms.Method == DmSurveyMethod.Probability && (view.SamplingError == null || view.SamplingError > terms.MaximumError)) reasons.Add("precision");
        if (unpaid > 0) reasons.Add("cash");
        if (checkoutQuestion && checkout.Invited == 0 && p.Samples.Count == 0) reasons.Add("sample-frame");
        if (deviceQuestion && p.FrameAudit is { CanRepresentTarget: false }) reasons.Add("sample-frame");
        p.Warning = new(earliest, view.EffectiveSamples ?? 0, view.Coverage, remaining, unpaid, reasons.ToArray());
        p.WorkLog.Add(new(month, p.Version, hours, cost, observations.Length, reasons.FirstOrDefault()));
        p.Status = remaining.Sampling > 0 ? DmSurveyPeriodStatus.Sampling : remaining.Analysis > 0 ? DmSurveyPeriodStatus.Analysis : DmSurveyPeriodStatus.Review;
        if (remaining != default || month < terms.ObserveThrough || month > terms.DeliveryMonth) return;
        DmSurveyBook.Reports.Add(reportId, new(view, c.Supplier, false, false, false, p.Samples.ToArray()));
        p.ReportId = reportId;
        p.SubmittedMonth = month;
        p.Reservations.Clear();
        p.Status = DmSurveyPeriodStatus.Delivered;
    }

    private void DmSurveyWorkBrief(string company, DmSurveyDepartment d, IReadOnlyList<DmSurveySample> input, int month, ulong seed)
    {
        if (d.Plan.MonthlyBrief is not { } template || month < template.StartMonth || d.InternalLastMonth >= month) return;
        d.InternalLastMonth = month;
        int span = template.ObserveThrough - template.ObserveFrom;
        var terms = template with { ObserveFrom = Math.Max(0, month - span), ObserveThrough = month, StartMonth = month, DeliveryMonth = month };
        string id = FormattableString.Invariant($"dm-survey/internal/{Uri.EscapeDataString(company)}/{month}");
        var work = DmSurveySerialHours(DmSurveyRequired(terms), DmSurveyCapacity(company, d.Plan, false));
        int limit = Math.Min(terms.TargetEffectiveSamples, (int)Math.Min(100_000, Math.Floor(work.Sampling * 5d * d.Plan.SurveySkill)));
        bool deviceQuestion = IsDmSurveyDeviceQuestion(terms);
        var device = deviceQuestion ? DmSurveyRunDeviceQuestion(company, terms, month, seed, limit) : default;
        var observations = deviceQuestion ? device.Samples ?? [] : DmSurveySampling.Draw(input, [], terms, company, id, month, seed, limit);
        long cost = (device.Audit?.Invited ?? observations.Length) * d.Plan.CostPerSample;
        if (DmSurveySpendable(company, cost) < cost) { work = default; observations = []; cost = 0; device = default; }
        if (cost > 0) DmSurveyPost(new(id + "/work", null, -1, 1, month, null, company, 0, -cost, 0, 0, cost, 0, 0, "internal-sampling"));
        d.InternalCycle = month;
        d.InternalCompleted = work;
        d.InternalSamples = observations.ToList();
        // Material awaiting review is kept in the department work log and never returned as decision evidence.
        DmSurveySample[] released = work.Review >= DmSurveyRequired(terms).Review ? observations : [];
        var view = DmSurveyWithFrame(DmSurveySampling.Summarize(id, terms, released, month),
            released.Length == observations.Length ? device.Audit : null);
        bool publishable = released.Length > 0 && released.All(s => s.MayPublish && s.AuthorizedCompany == null && s.AuthorizedContract == null);
        DmSurveyBook.Reports.Add(id, new(view, company, publishable, publishable, true, released));
        if (publishable && d.Plan.AutoManage && d.Plan.SellsServices)
            ListDmSurveyReportAt(company, id, id + "/offer", Math.Min(DmSurveyMaxPrice, Math.Max(10_000, cost + 10_000)), true, month);
    }

    private void DmSurveyPublishPublic(IEnumerable<DmSurveySample> input, int month)
    {
        foreach (var group in input.Where(s => s.Method == DmSurveyMethod.PublicFeedback && s.AuthorizedCompany == null && s.AuthorizedContract == null && s.MayPublish)
            .GroupBy(s => (s.Metric, s.Category, s.Platform, s.Audience)).OrderBy(g => g.Key.Metric, StringComparer.Ordinal)
            .ThenBy(g => g.Key.Category, StringComparer.Ordinal).ThenBy(g => g.Key.Platform, StringComparer.Ordinal).ThenBy(g => g.Key.Audience, StringComparer.Ordinal))
        {
            var k = group.Key;
            string Key(string value) => value == null ? "-" : "+" + Uri.EscapeDataString(value);
            string id = FormattableString.Invariant($"dm-survey/public/{month}/{Key(k.Metric)}/{Key(k.Category)}/{Key(k.Platform)}/{Key(k.Audience)}");
            var scope = new DmSurveyScope(k.Metric, DmSurveySampling.Distinct(group.Select(s => s.EconomyId)), k.Category, k.Platform, k.Audience);
            var terms = new DmSurveyTerms(scope, DmSurveyMethod.PublicFeedback, group.Min(s => s.ObservedMonth), group.Max(s => s.ObservedMonth),
                month, month, month, month, month, 1, 1, 0, 1, 0);
            var view = DmSurveySampling.Summarize(id, terms, group, month, true);
            DmSurveyBook.Reports.Add(id, new(view, null, false, false, true, []));
        }
    }

    private bool DmSurveySampleConsent(DmSurveySample sample) => DmUnitSurveyConsent.IsCheckoutSample(sample) ?
        DmUnitSurveyConsent.Allows(sample, DmSurveyBook.CheckoutResponses) : DmBusinessInterviewConsent.Allows(DynamicMarket.Business, sample);

    private IEnumerable<DmSurveySample> DmSurveyPublicEvidence(int month)
    {
        foreach (var signal in DynamicMarket.Trust.FrozenSignals.Where(s => s.VisibleMonth == month &&
            s.Kind is DmTrustSignalKind.Preview or DmTrustSignalKind.PublishedReview))
        {
            var context = signal.Context;
            if (context == null || !DmSurveySampling.Text(context.EconomyId)) continue;
            yield return new(signal.WorkId ?? signal.Id, signal.SourceId ?? signal.Id, null, context.EconomyId, "dm.survey.metric.experience",
                month, month, signal.Value >= .5, DmSurveyMethod.PublicFeedback, "public_media_reviews", "published_in_market",
                Category: context.CategoryId, Audience: context.AudienceId, MayPublish: true);
        }
    }
}
