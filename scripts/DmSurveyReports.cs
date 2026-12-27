using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal string DmSurveySessionCompany => TechParty(ReadCommandControl()?.Studio);
    private bool DmSurveyPlayer(string company) => company == DmSurveySessionCompany && DmSurveyBook != null;
    private bool CanRunDmSurveyCommandFor(string company) => CanRunDmSurveyCommand && DmSurveyPlayer(company);
    public IReadOnlyList<DmSurveyReportView> GetDmSurveyReports(string companyId, string departmentId, int month) =>
        DmSurveyPlayer(companyId) ? GetDmSurveyReportsFor(companyId, departmentId, month) : [];
    internal IReadOnlyList<DmSurveyReportView> GetDmSurveyReportsFor(string companyId, string departmentId, int month)
    {
        if (DmSurveyBook == null || companyId == null || month < 0 || month > GameMonth) return [];
        var grants = DmSurveyBook.Grants.Where(g => g.Company == companyId && g.GrantedMonth <= month &&
            g.RevokedMonth == null && (g.Departments == null || departmentId != null && g.Departments.Contains(departmentId, StringComparer.Ordinal)))
            .Select(g => g.ReportId).ToHashSet(StringComparer.Ordinal);
        return DmSurveyBook.Reports.Values.Where(r => r.View.PublishedMonth <= month && r.Samples.All(DmSurveySampleConsent) &&
                (r.View.Public && !DmUnitSurveyClassification.IsMetric(r.View.Scope.Metric) ||
                 r.Accepted && (r.Owner == companyId || grants.Contains(r.View.Id))))
            .OrderByDescending(r => r.View.PublishedMonth).ThenBy(r => r.View.Id, StringComparer.Ordinal)
            .Select(r => DmSurveyViewCopy(r.View, month)).ToArray();
    }

    private static DmSurveyReportView DmSurveyViewCopy(DmSurveyReportView view, int month) => view with
    {
        Scope = DmSurveySampling.Copy(view.Scope), CoveredEconomies = view.CoveredEconomies.ToArray(), MissingEconomies = view.MissingEconomies.ToArray(),
        Sources = view.Sources.ToArray(), Frames = view.Frames.ToArray(), Eligibility = view.Eligibility.ToArray(),
        GeographyVersions = view.GeographyVersions.ToArray(), Historical = (long)month - view.ObserveThrough > 2,
        Confidence = (long)month - view.ObserveThrough > 2 && view.Confidence == DmSurveyConfidence.Representative
            ? DmSurveyConfidence.Directional : view.Confidence
    };

    public DmSurveyReportView CombineDmSurveyReports(string companyId, string departmentId, int month, string[] reportIds) =>
        DmSurveyPlayer(companyId) ? CombineDmSurveyReportsFor(companyId, departmentId, month, reportIds) : null;
    internal DmSurveyReportView CombineDmSurveyReportsFor(string companyId, string departmentId, int month, string[] reportIds)
    {
        if (reportIds is not { Length: >= 2 and <= 16 } || reportIds.Any(id => id == null) ||
            reportIds.Distinct(StringComparer.Ordinal).Count() != reportIds.Length) return null;
        var known = GetDmSurveyReportsFor(companyId, departmentId, month).ToDictionary(r => r.Id, StringComparer.Ordinal);
        if (reportIds.Any(id => !known.ContainsKey(id))) return null;
        var reports = reportIds.Order(StringComparer.Ordinal).Select(id => DmSurveyBook.Reports[id]).ToArray();
        var basis = reports[0].View;
        if (basis.Method != DmSurveyMethod.Probability || reports.Any(r => r.View.Method != basis.Method ||
            !DmSurveySampling.Same(r.View.Scope, basis.Scope) || r.View.ObserveFrom != basis.ObserveFrom ||
            r.View.ObserveThrough != basis.ObserveThrough || !r.View.Eligibility.SequenceEqual(basis.Eligibility) ||
            !r.View.GeographyVersions.SequenceEqual(basis.GeographyVersions))) return null;
        var sources = new HashSet<string>(StringComparer.Ordinal);
        var subjects = new List<DmSurveySample>();
        foreach (var report in reports)
        {
            var newSources = report.View.Sources.Where(source => sources.Add(source)).ToHashSet(StringComparer.Ordinal);
            subjects.AddRange(report.Samples.Where(s => newSources.Contains(s.SourceId) && s.AuthorizedContract == null));
        }
        var terms = new DmSurveyTerms(basis.Scope, basis.Method, basis.ObserveFrom, basis.ObserveThrough, month, month, month, month, month,
            100, .10, 1, 1, 0);
        var view = DmSurveySampling.Summarize(null, terms, subjects, reports.Max(r => r.View.PublishedMonth));
        return DmSurveyViewCopy(view, month);
    }

    public IReadOnlyList<DmSurveyOfferView> GetDmSurveyOffers(string companyId, int month) =>
        DmSurveyPlayer(companyId) ? GetDmSurveyOffersFor(companyId, month) : [];
    internal IReadOnlyList<DmSurveyOfferView> GetDmSurveyOffersFor(string companyId, int month) => DmSurveyBook == null || companyId == null ||
        month < 0 || month > GameMonth ? [] : DmSurveyBook.Listings.Values.Where(o => o.ListedMonth <= month && o.Supplier != companyId &&
            !DmUnitSurveyClassification.IsMetric(DmSurveyBook.Reports[o.ReportId].View.Scope.Metric) &&
            DmSurveyOperating(o.Supplier) && DmSurveyDepartmentFor(o.Supplier) is { Suspended: false, Plan.SellsServices: true })
            .OrderBy(o => o.Id, StringComparer.Ordinal).Select(o =>
            {
                var preview = DmSurveyViewCopy(DmSurveyBook.Reports[o.ReportId].View, month) with
                { PositiveWeight = null, TotalWeight = null, Estimate = null, Lower = null, Upper = null, Finding = null };
                return new DmSurveyOfferView(o.Id, o.Supplier, preview, o.Price, o.Resellable);
            }).ToArray();

    public bool ListDmSurveyReport(string supplierId, string reportId, string offerId, long price, bool resellable) =>
        DmSurveyPlayer(supplierId) && CanRunDmSurveyCommand && ListDmSurveyReportAt(supplierId, reportId, offerId, price, resellable, GameMonth);
    private bool ListDmSurveyReportAt(string supplierId, string reportId, string offerId, long price, bool resellable, int month)
    {
        if (!DmSurveySampling.Text(offerId) || reportId == null || !DmSurveyBook.Reports.TryGetValue(reportId, out var report) ||
            !report.Accepted || report.View.Public || !report.Publishable || DmUnitSurveyClassification.IsMetric(report.View.Scope.Metric) ||
            price <= 0 || price > DmSurveyMaxPrice ||
            !DmSurveyOperating(supplierId) || DmSurveyDepartmentFor(supplierId) is not { Suspended: false, Plan.SellsServices: true } ||
            report.Owner != supplierId && !DmSurveyBook.Grants.Any(g => g.ReportId == reportId && g.Company == supplierId && g.CanResell && g.RevokedMonth == null) ||
            resellable && !report.Resellable) return false;
        var listing = new DmSurveyListing(offerId, reportId, supplierId, price, month, resellable);
        return DmSurveyBook.Listings.TryAdd(offerId, listing) || DmSurveyBook.Listings[offerId] == listing;
    }

    public bool BuyDmSurveyReport(string buyerId, string offerId, string transactionId) => DmSurveyPlayer(buyerId) &&
        CanRunDmSurveyCommand && BuyDmSurveyReportAt(buyerId, offerId, transactionId, GameMonth, true);
    internal bool BuyDmSurveyReportFor(string buyerId, string offerId, string transactionId) => DmSurveyBook != null && !_gameOver &&
        BuyDmSurveyReportAt(buyerId, offerId, transactionId, GameMonth, !_closingMonth);
    private bool BuyDmSurveyReportAt(string buyerId, string offerId, string transactionId, int month, bool checkpoint)
    {
        if (offerId == null || !DmSurveySampling.Text(transactionId) || !DmSurveyBook.Listings.TryGetValue(offerId, out var offer) ||
            offer.Supplier == buyerId || !DmSurveyOperating(buyerId) ||
            DmUnitSurveyClassification.IsMetric(DmSurveyBook.Reports[offer.ReportId].View.Scope.Metric)) return false;
        string clearance = $"dm-survey/store/{Uri.EscapeDataString(buyerId)}/{Uri.EscapeDataString(transactionId)}";
        if (DmSurveyBook.Ledger.TryGetValue(clearance, out var prior)) return prior.ContractId == offerId && prior.Buyer == buyerId;
        if (!DmSurveyOperating(offer.Supplier) || DmSurveyDepartmentFor(offer.Supplier) is not { Suspended: false, Plan.SellsServices: true } ||
            DmSurveyBook.Grants.Any(g => g.ReportId == offer.ReportId && g.Company == buyerId && g.RevokedMonth == null) ||
            DmSurveySpendable(buyerId, offer.Price) < offer.Price) return false;
        void Purchase()
        {
            DmSurveyPost(new(clearance, offerId, -1, 1, month, buyerId, offer.Supplier, -offer.Price, offer.Price, 0, 0, 0, offer.Price, 0, "report-purchase"));
            DmSurveyBook.Grants.Add(new(offer.ReportId, buyerId, null, month, null, offer.Resellable, offerId));
        }
        if (checkpoint) ExecuteDmSurveyCommand(Purchase); else Purchase();
        return true;
    }

    public IReadOnlyList<DmSurveyContractView> GetDmSurveyContracts(string companyId) =>
        DmSurveyPlayer(companyId) ? GetDmSurveyContractsFor(companyId) : [];
    internal IReadOnlyList<DmSurveyContractView> GetDmSurveyContractsFor(string companyId) => DmSurveyBook == null || companyId == null ? [] :
        DmSurveyBook.Contracts.Values.Where(c => DmSurveyParty(c, companyId))
            .OrderBy(c => c.Id, StringComparer.Ordinal).Select(c => DmSurveyContractViewFor(c, companyId)).ToArray();

    private DmSurveyContractView DmSurveyContractViewFor(DmSurveyContract c, string viewer)
    {
        bool supplier = c.Supplier == viewer;
        return new(c.Id, c.Buyer, c.Supplier, c.QuoteVersion, c.Status, c.Periods.Select(p => new DmSurveyPeriodView(
            p.Index, p.Version, supplier ? DmSurveyCopy(p.Terms) with { BuyerDepartments = null, DecisionUse = null } : DmSurveyCopy(p.Terms),
            p.Status, p.Completed, DmSurveyRequired(p.Terms), p.Escrow, p.Guarantee,
            supplier ? p.DirectCost : 0, CanReadCheckoutPeriod(c, p) ? p.ReportId : null, p.Reason,
            p.Warning == null || !CanReadCheckoutPeriod(c, p) ? null : p.Warning with
            { CashShortfall = supplier ? p.Warning.CashShortfall : 0, Risks = p.Warning.Risks.Where(r => supplier || r != "cash").ToArray() },
            p.Amendment is not { } a || !CanReadCheckoutPeriod(c, p) ? null : new(a.Id, a.OldVersion, a.NewVersion, a.ExpiresMonth,
                a.Candidates.Select(t => supplier ? DmSurveyCopy(t) with { BuyerDepartments = null, DecisionUse = null } : DmSurveyCopy(t)).ToArray(),
                a.BuyerCandidate, a.SupplierCandidate, a.Result))).ToArray(),
            c.BuyerConfirmed, c.SupplierConfirmed, c.AutoRenew);
    }

    private bool CanReadCheckoutPeriod(DmSurveyContract c, DmSurveyPeriod p) =>
        !DmUnitSurveyClassification.IsMetric(p.Terms.Scope.Metric) ||
        (p.ReportId == null || DmSurveyBook.Reports.TryGetValue(p.ReportId, out var report) && report.Samples.All(DmSurveySampleConsent)) &&
        p.Samples.All(s => DmSurveySampleConsent(s) && DmUnitSurveyConsent.MatchesPeriod(DmSurveyBook, s, c, p));

    public DmSurveyReportView GetDmSurveyDelivery(string companyId, string contractId, int period) =>
        DmSurveyPlayer(companyId) ? GetDmSurveyDeliveryFor(companyId, contractId, period) : null;
    internal DmSurveyReportView GetDmSurveyDeliveryFor(string companyId, string contractId, int period)
    {
        var c = DmSurveyFind(contractId);
        var p = DmSurveyAt(c, period);
        if (!DmSurveyParty(c, companyId) || p?.ReportId == null ||
            c.Buyer == companyId && p.Status is not (DmSurveyPeriodStatus.Delivered or DmSurveyPeriodStatus.Disputed or DmSurveyPeriodStatus.Accepted)) return null;
        var report = DmSurveyBook.Reports.GetValueOrDefault(p.ReportId);
        if (report == null || report.View.PublishedMonth > GameMonth || !report.Samples.All(DmSurveySampleConsent)) return null;
        if (c.Buyer == companyId) return DmSurveyViewCopy(report.View, GameMonth) with
            { Sources = [], Frames = [], Eligibility = [], PositiveWeight = null, TotalWeight = null, Estimate = null, Lower = null, Upper = null };
        return DmSurveyViewCopy(report.View, GameMonth);
    }

    public IReadOnlyList<DmSurveyContractView> GetDmSurveyRequests(string supplierId) => DmSurveyPlayer(supplierId) &&
        DmSurveyDepartmentFor(supplierId) is { Suspended: false, Plan.SellsServices: true } ?
        DmSurveyBook.Contracts.Values.Where(c => c.Status == DmSurveyContractStatus.Requested && c.Buyer != supplierId &&
            c.Periods.All(p => DmSurveyCanSupply(supplierId, p.Terms)))
            .OrderBy(c => c.Id, StringComparer.Ordinal).Select(c => DmSurveyContractViewFor(c, supplierId) with
            { Periods = c.Periods.Select(p => new DmSurveyPeriodView(p.Index, 1, DmSurveyCopy(p.Terms) with
                { BuyerDepartments = null, DecisionUse = null }, DmSurveyPeriodStatus.Scheduled, default, DmSurveyRequired(p.Terms), 0, 0, 0, null, null, null, null)).ToArray() }).ToArray() : [];
}
