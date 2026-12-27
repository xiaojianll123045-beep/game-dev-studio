using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private const long DmSurveyMaxPrice = 100_000_000_000_000;
    private static bool DmSurveyValidTerms(DmSurveyTerms t, int month) => t != null && DmSurveySampling.Valid(t.Scope) &&
        Enum.IsDefined(t.Method) && t.ObserveFrom >= 0 && t.ObserveFrom <= t.ObserveThrough && t.ObserveThrough <= t.DeliveryMonth &&
        t.StartMonth >= month && t.StartMonth <= t.DeliveryMonth && t.DeliveryMonth <= t.AcceptanceMonth &&
        t.DeliveryMonth <= t.LastUsefulMonth && t.AcceptanceMonth <= t.DisputeEndMonth && t.DisputeEndMonth <= month + 120L &&
        t.TargetEffectiveSamples is > 0 and <= 100_000 && DmSurveySampling.Fraction(t.MaximumError) &&
        DmSurveySampling.Fraction(t.MinimumCoverage) && t.Price is > 0 and <= DmSurveyMaxPrice &&
        t.Guarantee >= 0 && t.Guarantee <= t.Price && t.CancellationLimit >= 0 && t.CancellationLimit <= t.Price &&
        (t.Method == DmSurveyMethod.Probability || t.MaximumError == 1) &&
        (t.BuyerDepartments == null || t.BuyerDepartments.Length <= 100 && t.BuyerDepartments.All(DmSurveySampling.Text));

    private static DmSurveyTerms DmSurveyCopy(DmSurveyTerms t) => t with
    {
        Scope = DmSurveySampling.Copy(t.Scope),
        BuyerDepartments = t.BuyerDepartments == null ? null : DmSurveySampling.Distinct(t.BuyerDepartments)
    };
    private static DmSurveyWork DmSurveyRequired(DmSurveyTerms t) => new(
        Math.Max(1, (t.TargetEffectiveSamples + 4) / 5) + t.Scope.Economies.Length,
        Math.Max(1, (t.TargetEffectiveSamples + 11) / 12) + t.Scope.Economies.Length,
        Math.Max(1, (t.TargetEffectiveSamples + 29) / 30) + t.Scope.Economies.Length);

    public static DmSurveyPrice EstimateDmSurveyPrice(DmSurveyTerms terms, long samplePrice, long sampleCost, bool resale = false)
    {
        if (terms == null || !DmSurveyValidTerms(terms, terms.StartMonth) || samplePrice <= 0 || samplePrice > DmSurveyMaxPrice / 100_000 ||
            sampleCost < 0 || sampleCost > DmSurveyMaxPrice / 100_000) return null;
        return new(70_000, 30_000L * terms.Scope.Economies.Length, samplePrice * terms.TargetEffectiveSamples,
            (terms.DeliveryMonth - terms.StartMonth < 1 ? 10_000 : 0), resale ? 25_000 : 0,
            60_000 + sampleCost * terms.TargetEffectiveSamples);
    }

    private DmSurveyContract DmSurveyFind(string id) => id == null ? null : DmSurveyBook?.Contracts.GetValueOrDefault(id);
    private static string DmSurveyClearance(DmSurveyContract c, DmSurveyPeriod p, string purpose) =>
        FormattableString.Invariant($"dm-survey/{Uri.EscapeDataString(c.Id)}/{p.Index}/{p.Version}/{purpose}");
    private static bool DmSurveyParty(DmSurveyContract c, string actor) => c != null && actor != null && (c.Buyer == actor || c.Supplier == actor);
    private static DmSurveyPeriod DmSurveyAt(DmSurveyContract c, int period) => c != null && (uint)period < c.Periods.Count ? c.Periods[period] : null;
    private static bool DmSurveyActive(DmSurveyPeriod p) => p != null && !p.Terminal && p.Escrow > 0;
    private static bool DmSurveyTermsList(DmSurveyTerms[] terms, int month) => terms is { Length: > 0 and <= 24 } &&
        terms.All(t => DmSurveyValidTerms(t, month)) && terms.Skip(1).Select((t, i) => t.StartMonth >= terms[i].AcceptanceMonth).All(x => x);

    public bool RequestDmSurvey(string buyerId, string contractId, DmSurveyTerms[] periods) =>
        CanRunDmSurveyCommandFor(buyerId) && RequestDmSurveyAt(buyerId, contractId, periods, GameMonth);
    private bool RequestDmSurveyAt(string buyerId, string contractId, DmSurveyTerms[] periods, int month)
    {
        if (!DmSurveySampling.Text(contractId) || !DmSurveyOperating(buyerId) || !DmSurveyTermsList(periods, month) ||
            DmSurveyBook.Contracts.ContainsKey(contractId)) return false;
        DmSurveyBook.Contracts.Add(contractId, new() { Id = contractId, Buyer = buyerId,
            RequestedTerms = periods.Select(DmSurveyCopy).ToArray(),
            Periods = periods.Select((t, i) => new DmSurveyPeriod { Index = i, Terms = DmSurveyCopy(t) }).ToList() });
        return true;
    }

    public bool QuoteDmSurvey(string supplierId, string contractId, DmSurveyTerms[] periods) =>
        CanRunDmSurveyCommandFor(supplierId) && QuoteDmSurveyAt(supplierId, contractId, periods, GameMonth);
    private bool QuoteDmSurveyAt(string supplierId, string contractId, DmSurveyTerms[] periods, int month)
    {
        if (DmSurveyFind(contractId) is not { Status: DmSurveyContractStatus.Requested or DmSurveyContractStatus.Quoted } c ||
            c.Supplier != null && c.Supplier != supplierId || c.Buyer == supplierId || !DmSurveyTermsList(periods, month) ||
            periods.Length != c.Periods.Count || !DmSurveyOperating(supplierId) || !DmSurveyOperating(c.Buyer)) return false;
        var requested = c.RequestedTerms.Length == periods.Length ? c.RequestedTerms : c.Periods.Select(p => p.Terms).ToArray();
        if (!periods.Select((t, i) => t.Price <= requested[i].Price && t.LastUsefulMonth <= requested[i].LastUsefulMonth &&
            DmSurveySampling.SameQuestion(t.Scope, requested[i].Scope) &&
            t.Scope.Economies.All(e => requested[i].Scope.Economies.Contains(e, StringComparer.Ordinal)) && DmSurveyCanSupply(supplierId, t)).All(x => x)) return false;
        var proposals = periods.Select((t, i) => new DmSurveyPeriod { Index = i, Terms = DmSurveyCopy(t with
            { BuyerDepartments = requested[i].BuyerDepartments, DecisionUse = requested[i].DecisionUse }) }).ToList();
        int sequence = checked(c.QuoteVersion + 1);
        if (!DmSurveyPlan(supplierId, proposals, month, null, out _)) return false;
        c.Supplier = supplierId;
        c.Periods = proposals;
        c.QuoteVersion = sequence;
        c.Status = DmSurveyContractStatus.Quoted;
        c.BuyerConfirmed = c.SupplierConfirmed = false;
        c.SupplierRenewalConsent = false;
        return true;
    }

    public bool ConfirmDmSurvey(string companyId, string contractId, int quoteVersion) =>
        CanRunDmSurveyCommandFor(companyId) && ConfirmDmSurveyAt(companyId, contractId, quoteVersion, GameMonth, true);
    private bool ConfirmDmSurveyAt(string companyId, string contractId, int quoteVersion, int month, bool checkpoint)
    {
        var c = DmSurveyFind(contractId);
        if (!DmSurveyParty(c, companyId) || c.QuoteVersion != quoteVersion) return false;
        if (c.Status is DmSurveyContractStatus.Signed or DmSurveyContractStatus.Closed) return c.BuyerConfirmed && c.SupplierConfirmed;
        if (c.Status != DmSurveyContractStatus.Quoted || !DmSurveyOperating(c.Buyer) || !DmSurveyOperating(c.Supplier)) return false;
        bool buyer = companyId == c.Buyer;
        if (buyer ? !c.SupplierConfirmed : !c.BuyerConfirmed)
        {
            if (buyer) c.BuyerConfirmed = true; else c.SupplierConfirmed = true;
            return true;
        }
        var first = c.Periods[0];
        if (first.Terms.StartMonth < month || c.Periods.Any(p => !DmSurveyCanSupply(c.Supplier, p.Terms)) ||
            !DmSurveyCanFund(c, first.Terms.Price, first.Terms.Guarantee) || !DmSurveyPlan(c.Supplier, c.Periods, month, null, out var slots))
        {
            c.BuyerConfirmed = c.SupplierConfirmed = false;
            return false;
        }
        void Sign()
        {
            DmSurveyLock(c, first, month);
            foreach (var p in c.Periods)
            {
                p.Reservations = slots[p.Index];
                p.History.Add(new(p.Version, month, p.Terms, DmSurveyClearance(c, p, "sign"), "buyer-confirmed", "supplier-confirmed"));
            }
            c.BuyerConfirmed = c.SupplierConfirmed = true;
            c.Status = DmSurveyContractStatus.Signed;
        }
        if (checkpoint) ExecuteDmSurveyCommand(Sign); else Sign();
        return true;
    }

    private bool DmSurveyCanFund(DmSurveyContract c, long price, long guarantee) =>
        DmSurveySpendable(c.Buyer, price) >= price && DmSurveySpendable(c.Supplier, guarantee) >= guarantee;
    private void DmSurveyLock(DmSurveyContract c, DmSurveyPeriod p, int month)
    {
        long price = p.Terms.Price, guarantee = p.Terms.Guarantee;
        DmSurveyPost(new(DmSurveyClearance(c, p, "lock"), c.Id, p.Index, p.Version, month, c.Buyer, c.Supplier,
            -price, -guarantee, price, guarantee, 0, 0, 0, "lock"));
        p.Escrow = price;
        p.Guarantee = guarantee;
    }

    public bool AcceptDmSurvey(string buyerId, string contractId, int period, int version) =>
        CanRunDmSurveyCommandFor(buyerId) && DmSurveyFind(contractId) is { } c && c.Buyer == buyerId &&
        DmSurveyAt(c, period) is { } p && p.Version == version &&
        (p.Status == DmSurveyPeriodStatus.Accepted || p.Status == DmSurveyPeriodStatus.Delivered &&
         GameMonth <= p.Terms.AcceptanceMonth && DmSurveyMeets(c, p) && DmSurveySettleCommand(c, p, p.Escrow, 0, "accepted"));

    public bool DisputeDmSurvey(string buyerId, string contractId, int period, int version) =>
        CanRunDmSurveyCommandFor(buyerId) && DmSurveyFind(contractId) is { } c && c.Buyer == buyerId &&
        DmSurveyAt(c, period) is { } p && p.Version == version &&
        GameMonth <= p.Terms.AcceptanceMonth && GameMonth <= p.Terms.DisputeEndMonth && DmSurveyOpenDispute(p, GameMonth);

    private static bool DmSurveyOpenDispute(DmSurveyPeriod p, int month)
    {
        if (p.Status == DmSurveyPeriodStatus.Disputed) return true;
        if (!DmSurveyActive(p) || (p.Status != DmSurveyPeriodStatus.Delivered && p.Terms.DeliveryMonth > month)) return false;
        p.Status = DmSurveyPeriodStatus.Disputed;
        return true;
    }

    public bool CancelDmSurvey(string buyerId, string contractId, int period, int version) =>
        CanRunDmSurveyCommandFor(buyerId) && DmSurveyFind(contractId) is { } c && c.Buyer == buyerId &&
        DmSurveyAt(c, period) is { } p && p.Version == version &&
        (p.Status == DmSurveyPeriodStatus.Cancelled || DmSurveyActive(p) && p.Status != DmSurveyPeriodStatus.Disputed &&
         DmSurveySettleCommand(c, p, Math.Min(p.DirectCost, p.Terms.CancellationLimit), 0, "buyer-cancelled"));

    private bool DmSurveySettleCommand(DmSurveyContract c, DmSurveyPeriod p, long price, long penalty, string reason)
    {
        ExecuteDmSurveyCommand(() => DmSurveySettle(c, p, GameMonth, price, penalty, reason));
        return true;
    }

    private bool DmSurveyMeets(DmSurveyContract c, DmSurveyPeriod p) => p.SubmittedMonth is int submitted &&
        submitted <= p.Terms.DeliveryMonth && submitted >= p.Terms.ObserveThrough && p.ReportId != null &&
        DmSurveyBook.Reports.TryGetValue(p.ReportId, out var report) && report.Owner == c.Supplier && report.Samples.All(DmSurveySampleConsent) &&
        DmSurveySampling.Same(report.View.Scope, p.Terms.Scope) && report.View.Method == p.Terms.Method &&
        report.View.ObserveFrom == p.Terms.ObserveFrom && report.View.ObserveThrough == p.Terms.ObserveThrough &&
        report.View.Coverage >= p.Terms.MinimumCoverage &&
        (p.Terms.Method == DmSurveyMethod.PublicFeedback ? report.View.Sources.Length >= p.Terms.TargetEffectiveSamples :
            report.View.EffectiveSamples >= p.Terms.TargetEffectiveSamples &&
            (p.Terms.Method != DmSurveyMethod.Probability || report.View.SamplingError <= p.Terms.MaximumError));

    private void DmSurveySettle(DmSurveyContract c, DmSurveyPeriod p, int month, long price, long penalty, string reason)
    {
        if (p.Terminal) return;
        bool cancelled = reason == "buyer-cancelled";
        bool accepted = price > 0 && !cancelled;
        DmSurveyPost(new(DmSurveyClearance(c, p, "settle"), c.Id, p.Index, p.Version, month, c.Buyer, c.Supplier,
            p.Escrow - price + penalty, p.Guarantee - penalty + price, -p.Escrow, -p.Guarantee, 0, price, penalty, reason));
        p.Escrow = p.Guarantee = 0;
        p.Reservations.Clear();
        p.SettledMonth = month;
        p.Reason = reason;
        p.Status = cancelled ? DmSurveyPeriodStatus.Cancelled : accepted ? DmSurveyPeriodStatus.Accepted : DmSurveyPeriodStatus.Refunded;
        if (DmSurveyBook.Departments.TryGetValue(c.Supplier, out var department) && !cancelled)
        {
            if (accepted) department.SuccessfulPeriods++; else department.FailedPeriods++;
        }
        if (accepted && p.ReportId != null && DmSurveyBook.Reports.TryGetValue(p.ReportId, out var report))
        {
            DmSurveyBook.Reports[p.ReportId] = report with { Accepted = true };
            DmSurveyBook.Grants.Add(new(p.ReportId, c.Buyer, p.Terms.BuyerDepartments, month, null, false, c.Id));
        }
        if (!accepted)
        {
            foreach (var future in c.Periods.Skip(p.Index + 1).Where(x => !x.Terminal))
            {
                future.Status = DmSurveyPeriodStatus.Cancelled;
                future.Reservations.Clear();
                future.SettledMonth = month;
                future.Reason = "prior-period-not-accepted";
            }
            c.AutoRenew = false;
        }
        if (c.Periods.All(x => x.Terminal)) c.Status = DmSurveyContractStatus.Closed;
    }
}
