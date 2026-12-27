using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    public bool ConfigureDmSurveyRenewal(string buyerId, string contractId, bool enabled, int cadenceMonths, long budget, int endMonth) =>
        CanRunDmSurveyCommandFor(buyerId) && ConfigureDmSurveyRenewalAt(buyerId, contractId, enabled, cadenceMonths, budget, endMonth, GameMonth);

    private bool ConfigureDmSurveyRenewalAt(string buyerId, string contractId, bool enabled, int cadenceMonths, long budget, int endMonth, int month)
    {
        if (DmSurveyFind(contractId) is not { } c || c.Buyer != buyerId || !c.BuyerConfirmed || !c.SupplierConfirmed ||
            c.Status is not (DmSurveyContractStatus.Signed or DmSurveyContractStatus.Closed)) return false;
        if (enabled && (cadenceMonths is < 1 or > 24 || budget < c.Periods[^1].Terms.Price || budget > DmSurveyMaxPrice ||
            endMonth <= month || endMonth > month + 120L || c.Periods.Any(p => p.Terminal && p.Status != DmSurveyPeriodStatus.Accepted))) return false;
        c.AutoRenew = enabled;
        c.RenewalCadence = enabled ? cadenceMonths : 0;
        c.RenewalBudget = enabled ? budget : 0;
        c.RenewalEndMonth = enabled ? endMonth : 0;
        return true;
    }

    private void DmSurveyRenew(DmSurveyContract c, int month)
    {
        var last = c.Periods[^1];
        if (last.Status != DmSurveyPeriodStatus.Accepted || month >= c.RenewalEndMonth)
        { c.AutoRenew = false; return; }
        int start = Math.Max(Math.Max(last.Terms.StartMonth + c.RenewalCadence, last.Terms.DisputeEndMonth + 1), last.SettledMonth.GetValueOrDefault() + 1);
        if (month < start - 1) return;
        if (!c.SupplierRenewalConsent && DmSurveyDepartmentFor(c.Supplier) is not { Plan.AutoManage: true })
        { c.AutoRenew = false; return; }
        var t = DmSurveyShiftTerms(last.Terms, Math.Max(start, month + 1) - last.Terms.StartMonth);
        var p = new DmSurveyPeriod { Index = c.Periods.Count, Terms = t };
        if (t.DeliveryMonth > c.RenewalEndMonth || t.Price > c.RenewalBudget || !DmSurveyOperating(c.Buyer) || !DmSurveyCanSupply(c.Supplier, t) ||
            !DmSurveyCanFund(c, t.Price, t.Guarantee) || !DmSurveyPlan(c.Supplier, [p], month + 1, null, out var reservations))
        { c.AutoRenew = false; return; }
        DmSurveyLock(c, p, month);
        p.Reservations = reservations[p.Index];
        p.History.Add(new(1, month, t, DmSurveyClearance(c, p, "lock"), "renewal-policy", "standing-terms"));
        c.Periods.Add(p);
        c.Status = DmSurveyContractStatus.Signed;
    }

    public bool AuthorizeDmSurveyRenewal(string supplierId, string contractId, bool authorized) =>
        CanRunDmSurveyCommandFor(supplierId) && AuthorizeDmSurveyRenewalAt(supplierId, contractId, authorized);
    private bool AuthorizeDmSurveyRenewalAt(string supplierId, string contractId, bool authorized)
    {
        if (DmSurveyFind(contractId) is not { } c || c.Supplier != supplierId || !c.SupplierConfirmed ||
            c.Status is not (DmSurveyContractStatus.Signed or DmSurveyContractStatus.Closed)) return false;
        c.SupplierRenewalConsent = authorized;
        if (!authorized) c.AutoRenew = false;
        return true;
    }

    private static DmSurveyTerms DmSurveyShiftTerms(DmSurveyTerms t, int offset) => t with
    {
        ObserveFrom = Math.Max(0, t.ObserveFrom + offset), ObserveThrough = t.ObserveThrough + offset,
        StartMonth = t.StartMonth + offset, DeliveryMonth = t.DeliveryMonth + offset, AcceptanceMonth = t.AcceptanceMonth + offset,
        DisputeEndMonth = t.DisputeEndMonth + offset, LastUsefulMonth = t.LastUsefulMonth + offset
    };

    private void DmSurveyRespondToDemand(int month)
    {
        var pending = DmSurveyBook.Contracts.Values.Where(c => c.Status == DmSurveyContractStatus.Requested && c.Periods[0].Terms.DeliveryMonth > month)
            .OrderBy(c => c.Id, StringComparer.Ordinal).ToArray();
        DmSurveyDevelopOrdinarySupplier(pending, month);
        foreach (var c in pending)
        {
            foreach (var (supplier, department) in DmSurveyBook.Departments.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (supplier == c.Buyer || supplier == DmSurveySessionCompany || !department.Plan.AutoManage) continue;
                var quote = c.Periods.Select(p => DmSurveySupplierTerms(p.Terms, department.Plan) with
                    { StartMonth = Math.Max(p.Terms.StartMonth, month + 1) }).ToArray();
                if (!QuoteDmSurveyAt(supplier, c.Id, quote, month)) continue;
                ConfirmDmSurveyAt(supplier, c.Id, c.QuoteVersion, month, false);
                break;
            }
        }
        foreach (var c in DmSurveyBook.Contracts.Values.Where(c => c.Status == DmSurveyContractStatus.Quoted && c.BuyerConfirmed && !c.SupplierConfirmed)
            .OrderBy(c => c.Id, StringComparer.Ordinal))
        {
            if (c.Supplier != DmSurveySessionCompany && DmSurveyDepartmentFor(c.Supplier) is { Plan.AutoManage: true })
                ConfirmDmSurveyAt(c.Supplier, c.Id, c.QuoteVersion, month, false);
        }
        DmSurveyTryFoundSpecialist(pending, month);
    }

    private void DmSurveyDevelopOrdinarySupplier(DmSurveyContract[] pending, int month)
    {
        if (pending.Length == 0 || DmSurveyBook.Departments.Values.Any(d => d.OpenedMonth >= month - 2)) return;
        foreach (var contract in pending)
        {
            var t = contract.Periods[0].Terms;
            if (DmSurveyBook.Departments.Keys.Any(s => s != contract.Buyer && DmSurveyCanSupply(s, t))) continue;
            string region = EconomicRegionCatalog.ForEconomy(t.Scope.Economies[0]);
            if (region == null || t.Scope.Economies.Any(e => EconomicRegionCatalog.ForEconomy(e) != region)) continue;
            var candidate = _competitor.OperatingStudios.Where(s => s.EmployeeCount >= 3 && StudioOfficeRegion(s) == region)
                .OrderBy(s => TechParty(s), StringComparer.Ordinal).FirstOrDefault(s =>
                {
                    string company = TechParty(s);
                    return company != contract.Buyer && company != DmSurveySessionCompany && DmSurveyOperating(company) &&
                        !DmSurveyBook.Departments.ContainsKey(company) && DmSurveySpendable(company, t.Price) >= t.Price;
                });
            if (candidate == null) continue;
            string supplier = TechParty(candidate);
            var candidatePlan = new DmSurveyDepartmentPlan(new(55, 30, 15), default, t.Scope.Economies.ToArray(), [t.Method],
                true, false, Math.Max(1, t.Price / 20), 300, .8, .8, .8, Buffer: .1, AutoManage: true);
            if (DmSurveySupplierTerms(t, candidatePlan).Price > t.Price) continue;
            DmSurveyBook.Departments.Add(supplier, new() { OpenedMonth = month, Plan = candidatePlan });
            return;
        }
    }

    private static DmSurveyTerms DmSurveySupplierTerms(DmSurveyTerms t, DmSurveyDepartmentPlan plan)
    {
        var quote = EstimateDmSurveyPrice(t, Math.Max(1, plan.CostPerSample + 200), plan.CostPerSample);
        long price = quote == null ? DmSurveyMaxPrice : quote.Total;
        return t with { Price = price, Guarantee = Math.Min(t.Guarantee, price), CancellationLimit = Math.Min(t.CancellationLimit, price) };
    }

    private void DmSurveyTryFoundSpecialist(DmSurveyContract[] pending, int month)
    {
        int window = Industry.F22LastEquityClose;
        if (window < month - 3 || window < 0 || !VentureTechnologyReady(EmpireKind.Software)) return;
        // One entrant per recent cohort, based on actually paid market orders and an active gap.
        if (DmSurveyBook.Departments.Values.Any(d => d.Plan.Specialist && d.OpenedMonth >= month - 3)) return;
        long payments = DmSurveyBook.Ledger.Values.Where(e => e.Month > month - 6 && e.Reason != "buyer-cancelled").Sum(e => e.AcceptedPrice);
        if (payments <= 0) return;
        foreach (var request in pending.Where(c => c.Status == DmSurveyContractStatus.Requested))
        {
            var t = request.Periods[0].Terms;
            if (DmSurveyBook.Departments.Keys.Any(s => s != request.Buyer && DmSurveyCanSupply(s, t) &&
                DmSurveyPlan(s, request.Periods, month + 1, null, out _))) continue;
            string region = EconomicRegionCatalog.ForEconomy(t.Scope.Economies[0]);
            if (region == null) continue;
            var founders = VentureApplicants(TalentMarketDomain.Software, region);
            if (!CanHireVentureFounders(founders)) continue;
            var office = new AIStudio().QuoteOffice(region, founders.Length, month);
            long seats = (office.Full?.Seats ?? 0) + (office.Tail?.Seats ?? 0);
            if (seats < founders.Length || !double.IsFinite(office.MoveCost + office.AdditionalRent) ||
                F22PoolRemaining(CompanyEquityRound.Venture, window) < PopRules.SeedCash) continue;
            long wages = (long)Math.Ceiling(founders.Sum(p => (double)p.Salary) * 100);
            double startupCost = office.MoveCost + 3 * (office.AdditionalRent + wages / 100d);
            if (wages <= 0 || payments < wages || PopRules.SeedCash < startupCost) continue;
            var studio = FundPopulationStartup(EmpireKind.Software, null, null, 0, null, PopRules.SeedCash, officeRegion: region);
            if (studio == null) continue;
            HireVentureFounders(studio, office, founders);
            RecordF22Startup(CompanyEquityRound.Venture, PopRules.SeedCash, CompetitorCompanyId(studio.Name));
            string company = TechParty(studio);
            int team = founders.Length;
            DmSurveyBook.Departments.Add(company, new() { OpenedMonth = month, Plan = new(
                new(team * 80, team * 50, team * 30), default, DmSurveySampling.Copy(t.Scope).Economies, [t.Method],
                true, true, Math.Max(1, wages / 5), 300, .8, .8, .8, Buffer: .1,
                StaffIds: founders.Select(p => p.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray(), AutoManage: true) });
            break;
        }
    }
}
