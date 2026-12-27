using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    public bool AuthorizeDmSurveyAmendment(string companyId, string contractId, DmSurveyAmendmentAuthority authority) =>
        CanRunDmSurveyCommandFor(companyId) && AuthorizeDmSurveyAmendmentAt(companyId, contractId, authority, GameMonth, true);

    private bool AuthorizeDmSurveyAmendmentAt(string companyId, string contractId, DmSurveyAmendmentAuthority authority, int month, bool checkpoint)
    {
        if (authority == null || !DmSurveySampling.Text(authority.Id) ||
            DmSurveyFind(contractId) is not { } c || !DmSurveyParty(c, companyId) ||
            DmSurveyAt(c, authority.ContractPeriod) is not { } p || !DmSurveyActive(p) ||
            authority.OldVersion != p.Version || authority.ValidThroughMonth < month ||
            authority.LastDeliveryMonth > p.Terms.LastUsefulMonth || authority.MinimumPrice < 0 ||
            authority.MaximumPrice < authority.MinimumPrice || authority.MaximumPrice > DmSurveyMaxPrice ||
            authority.MaximumGuarantee < 0 || authority.MinimumEffectiveSamples < 0 ||
            !DmSurveySampling.Fraction(authority.MaximumError) || !DmSurveySampling.Fraction(authority.MinimumCoverage)) return false;
        void Authorize()
        {
            if (c.Buyer == companyId) p.BuyerAuthority = authority; else p.SupplierAuthority = authority;
            DmSurveyTryAutomaticAmendment(c, p, month);
        }
        if (checkpoint) ExecuteDmSurveyCommand(Authorize); else Authorize();
        return true;
    }

    public bool ProposeDmSurveyAmendment(string companyId, string contractId, int period, int version,
        string proposalId, DmSurveyTerms[] options, int expiresMonth) => CanRunDmSurveyCommandFor(companyId) &&
        ProposeDmSurveyAmendmentAt(companyId, contractId, period, version, proposalId, options, expiresMonth, GameMonth, true);
    private bool ProposeDmSurveyAmendmentAt(string companyId, string contractId, int period, int version,
        string proposalId, DmSurveyTerms[] options, int expiresMonth, int month, bool checkpoint)
    {
        if (DmSurveyFind(contractId) is not { } c || !DmSurveyParty(c, companyId) ||
            DmSurveyAt(c, period) is not { } p || p.Version != version || !DmSurveyActive(p) ||
            p.Status == DmSurveyPeriodStatus.Disputed || p.Status == DmSurveyPeriodStatus.Delivered && DmSurveyMeets(c, p) || !DmSurveySampling.Text(proposalId) ||
            options is not { Length: > 0 and <= 8 } || expiresMonth < month || expiresMonth > p.Terms.AcceptanceMonth ||
            p.Amendment != null || !options.All(t => DmSurveyAmendmentFits(c, p, t, month))) return false;
        void Propose()
        {
            p.Amendment = new() { Id = proposalId, OldVersion = version, NewVersion = checked(version + 1),
                ExpiresMonth = expiresMonth, Candidates = options.Select(t => DmSurveyCopy(t with
                    { BuyerDepartments = p.Terms.BuyerDepartments, DecisionUse = p.Terms.DecisionUse })).ToArray() };
            DmSurveyTryAutomaticAmendment(c, p, month);
        }
        if (checkpoint) ExecuteDmSurveyCommand(Propose); else Propose();
        return true;
    }

    public bool ConfirmDmSurveyAmendment(string companyId, string contractId, int period, int oldVersion,
        string proposalId, int candidate) => CanRunDmSurveyCommandFor(companyId) &&
        ConfirmDmSurveyAmendmentAt(companyId, contractId, period, oldVersion, proposalId, candidate, GameMonth, true);
    private bool ConfirmDmSurveyAmendmentAt(string companyId, string contractId, int period, int oldVersion,
        string proposalId, int candidate, int month, bool checkpoint)
    {
        if (DmSurveyFind(contractId) is not { } c || !DmSurveyParty(c, companyId) ||
            DmSurveyAt(c, period) is not { Amendment: { } a } p || a.Id != proposalId || a.OldVersion != oldVersion ||
            (uint)candidate >= a.Candidates.Length) return false;
        if (a.Result == "applied") return a.BuyerCandidate == candidate && a.SupplierCandidate == candidate;
        if (a.Result != null || !DmSurveyActive(p) || p.Version != oldVersion || month > a.ExpiresMonth) return false;
        void Confirm()
        {
            if (c.Buyer == companyId) { a.BuyerCandidate = candidate; a.BuyerAuthorization = "explicit-buyer"; }
            else { a.SupplierCandidate = candidate; a.SupplierAuthorization = "explicit-supplier"; }
            DmSurveyTryAutomaticAmendment(c, p, month);
        }
        if (checkpoint) ExecuteDmSurveyCommand(Confirm); else Confirm();
        return a.Result is null or "applied";
    }

    public bool RejectDmSurveyAmendment(string companyId, string contractId, int period, string proposalId)
    {
        if (!CanRunDmSurveyCommandFor(companyId) || DmSurveyFind(contractId) is not { } c || !DmSurveyParty(c, companyId) ||
            DmSurveyAt(c, period) is not { Amendment: { } a } p || a.Id != proposalId || !DmSurveyActive(p) ||
            a.Result != null || GameMonth > a.ExpiresMonth) return false;
        a.Result = "rejected";
        return true;
    }

    private static bool DmSurveyAmendmentFits(DmSurveyContract c, DmSurveyPeriod p, DmSurveyTerms t, int month) =>
        t != null && DmSurveyValidTerms(t, Math.Min(month, t.StartMonth)) && t.DeliveryMonth >= month &&
        t.DeliveryMonth <= p.Terms.LastUsefulMonth && t.LastUsefulMonth <= p.Terms.LastUsefulMonth &&
        t.Method == p.Terms.Method && t.ObserveFrom == p.Terms.ObserveFrom && t.ObserveThrough >= p.Terms.ObserveThrough &&
        DmSurveySampling.SameQuestion(t.Scope, p.Terms.Scope) && t.Scope.Economies.All(e => p.Terms.Scope.Economies.Contains(e, StringComparer.Ordinal)) &&
        (p.Index + 1 >= c.Periods.Count || t.AcceptanceMonth <= c.Periods[p.Index + 1].Terms.StartMonth);

    private static bool DmSurveyPreauthorized(DmSurveyAmendmentAuthority a, DmSurveyPeriod p, DmSurveyTerms t, int month) =>
        a != null && a.OldVersion == p.Version && a.ContractPeriod == p.Index && month <= a.ValidThroughMonth &&
        t.Price >= a.MinimumPrice && t.Price <= a.MaximumPrice && t.Guarantee <= a.MaximumGuarantee &&
        t.DeliveryMonth <= a.LastDeliveryMonth && t.MaximumError <= a.MaximumError && t.MinimumCoverage >= a.MinimumCoverage &&
        t.TargetEffectiveSamples >= a.MinimumEffectiveSamples && (a.AllowNarrowerScope || DmSurveySampling.Same(t.Scope, p.Terms.Scope));

    private void DmSurveyTryAutomaticAmendment(DmSurveyContract c, DmSurveyPeriod p, int month)
    {
        if (p.Amendment is not { Result: null } a || !DmSurveyActive(p)) return;
        if (month > a.ExpiresMonth) { a.Result = "expired"; return; }
        if (p.Version != a.OldVersion || p.Status == DmSurveyPeriodStatus.Disputed || p.Status == DmSurveyPeriodStatus.Delivered && DmSurveyMeets(c, p))
        { a.Result = "version-conflict"; return; }
        for (int i = 0; i < a.Candidates.Length; i++)
        {
            var t = a.Candidates[i];
            bool buyer = a.BuyerCandidate == i || !a.BuyerCandidate.HasValue && DmSurveyPreauthorized(p.BuyerAuthority, p, t, month);
            bool supplier = a.SupplierCandidate == i || !a.SupplierCandidate.HasValue && DmSurveyPreauthorized(p.SupplierAuthority, p, t, month);
            if (!buyer || !supplier) continue;
            string buyerAuthorization = a.BuyerCandidate == i ? a.BuyerAuthorization : p.BuyerAuthority.Id;
            string supplierAuthorization = a.SupplierCandidate == i ? a.SupplierAuthorization : p.SupplierAuthority.Id;
            var proposal = new DmSurveyPeriod { Index = p.Index, Terms = t, Completed = p.Completed };
            long delta = t.Price - p.Escrow, bond = t.Guarantee - p.Guarantee;
            if (!DmSurveyAmendmentFits(c, p, t, month) || !DmSurveyCanSupply(c.Supplier, t) || !DmSurveyOperating(c.Buyer) ||
                !DmSurveyCanFund(c, Math.Max(0, delta), Math.Max(0, bond)) || !DmSurveyPlan(c.Supplier, [proposal], month, p, out var slots))
            {
                if (a.BuyerCandidate == i && a.SupplierCandidate == i) { a.Result = "recheck-failed"; return; }
                continue;
            }
            string id = DmSurveyClearance(c, p, FormattableString.Invariant($"amend/{a.NewVersion}/{Uri.EscapeDataString(a.Id)}"));
            DmSurveyPost(new(id, c.Id, p.Index, a.NewVersion, month, c.Buyer, c.Supplier, -delta, -bond, delta, bond, 0, 0, 0, "amend"));
            p.Terms = t;
            c.AutoRenew = false;
            c.SupplierRenewalConsent = false;
            if (p.Status == DmSurveyPeriodStatus.Delivered)
            {
                p.ReportId = null;
                p.SubmittedMonth = null;
                p.Status = DmSurveyPeriodStatus.Review;
            }
            p.Escrow = t.Price;
            p.Guarantee = t.Guarantee;
            p.Version = a.NewVersion;
            p.Reservations = slots[p.Index];
            p.History.Add(new(p.Version, month, t, id, buyerAuthorization, supplierAuthorization));
            a.BuyerCandidate = a.SupplierCandidate = i;
            a.BuyerAuthorization = buyerAuthorization;
            a.SupplierAuthorization = supplierAuthorization;
            a.Result = "applied";
            return;
        }
    }

    private void DmSurveyOfferRiskAmendment(DmSurveyContract contract, DmSurveyPeriod period, int month)
    {
        if (period.Amendment != null || period.Warning is not { } warning || period.Terminal || period.Status == DmSurveyPeriodStatus.Disputed ||
            contract.Supplier == DmSurveySessionCompany || DmSurveyDepartmentFor(contract.Supplier) is not { Plan.AutoManage: true }) return;
        var terms = period.Terms;
        if (month >= terms.AcceptanceMonth || warning.Risks.Length == 0) return;
        var candidates = new List<DmSurveyTerms>();
        if (warning.EarliestDelivery > terms.DeliveryMonth && warning.EarliestDelivery <= terms.LastUsefulMonth)
        {
            int delivery = warning.EarliestDelivery;
            int acceptance = Math.Max(terms.AcceptanceMonth, delivery);
            candidates.Add(terms with { DeliveryMonth = delivery, AcceptanceMonth = acceptance,
                DisputeEndMonth = Math.Max(terms.DisputeEndMonth, acceptance) });
        }
        if (period.Status == DmSurveyPeriodStatus.Delivered && period.ReportId != null &&
            DmSurveyBook.Reports.TryGetValue(period.ReportId, out var delivered))
        {
            int sample = (int)Math.Floor(delivered.View.EffectiveSamples ?? delivered.View.Sources.Length);
            double? error = terms.Method == DmSurveyMethod.Probability ? delivered.View.SamplingError : 1;
            if (sample > 0 && error.HasValue && month < terms.LastUsefulMonth &&
                (sample < terms.TargetEffectiveSamples || error.Value > terms.MaximumError || delivered.View.Coverage < terms.MinimumCoverage))
            {
                long price = Math.Max(1, terms.Price - terms.Price / 4);
                candidates.Add(terms with { TargetEffectiveSamples = Math.Min(terms.TargetEffectiveSamples, sample),
                    MaximumError = Math.Max(terms.MaximumError, error.Value), MinimumCoverage = Math.Min(terms.MinimumCoverage, delivered.View.Coverage),
                    Price = price, Guarantee = Math.Min(terms.Guarantee, price), CancellationLimit = Math.Min(terms.CancellationLimit, price),
                    DeliveryMonth = Math.Max(terms.DeliveryMonth, month + 1), AcceptanceMonth = Math.Max(terms.AcceptanceMonth, month + 1),
                    DisputeEndMonth = Math.Max(terms.DisputeEndMonth, month + 1) });
            }
        }
        var options = candidates.Where(t => DmSurveyAmendmentFits(contract, period, t, month)).ToArray();
        if (options.Length == 0) return;
        string id = DmSurveyClearance(contract, period, "supplier-review");
        if (ProposeDmSurveyAmendmentAt(contract.Supplier, contract.Id, period.Index, period.Version, id, options, terms.AcceptanceMonth, month, false) &&
            period.Amendment.Result == null)
            ConfirmDmSurveyAmendmentAt(contract.Supplier, contract.Id, period.Index, period.Version, id, 0, month, false);
    }

    // The case resolver is owned by the simulation. Management callers may only request the dispute.
    internal bool ResolveDmSurveyDispute(string contractId, int period, int version, DmSurveyDecision decision, long discountedPrice = 0)
    {
        if (!CanRunDmSurveyCommand || DmSurveyFind(contractId) is not { } c || DmSurveyAt(c, period) is not { } p || p.Version != version ||
            p.Status != DmSurveyPeriodStatus.Disputed || GameMonth > p.Terms.DisputeEndMonth) return false;
        return decision switch
        {
            DmSurveyDecision.Accept when DmSurveyMeets(c, p) => DmSurveySettleCommand(c, p, p.Escrow, 0, "arbitrated-accept"),
            DmSurveyDecision.Refund => DmSurveySettleCommand(c, p, 0, p.Guarantee, "arbitrated-refund"),
            DmSurveyDecision.Discount when discountedPrice > 0 && discountedPrice < p.Escrow && p.ReportId != null =>
                DmSurveySettleCommand(c, p, discountedPrice, 0, "arbitrated-discount"),
            _ => false
        };
    }
}
