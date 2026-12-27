using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record F22EquityApplication(CompanyEquityRound Round, double Fraction, int SubmittedMonth, int ClosingMonth);
public sealed record F22EquityResult(CompanyEquityRound Round, int Month, decimal Proceeds, string ReasonKey);
public sealed record F22InvestorAgreement(CompanyEquityRound Round, int SignedMonth, int Shares, int ReviewMonth,
    int Deadline, bool Breached = false)
{
    public double ResearchShare { get; init; }
    public double DebtToValue { get; init; }
}
internal sealed record F22EquityPreview(CompanyEquityQuote Quote, int ClosingMonth, decimal RemainingPool, int Shares,
    double FounderFraction, int BoardSeats, double ResearchShare, int ListingMonths, double DebtToValue, string Reason)
{
    internal bool Available => Reason == null;
}

public partial class IndustryCampaignData
{
    public Dictionary<int, F22EquityApplication> F22EquityApplications { get; set; } = new();
    public Dictionary<int, F22EquityResult> F22EquityResults { get; set; } = new();
    public Dictionary<int, List<F22InvestorAgreement>> F22InvestorAgreements { get; set; } = new();
    public int F22EquityPoolYear { get; set; } = -1;
    public decimal[] F22EquityPoolSpent { get; set; } = new decimal[3];
    public int F22LastEquityClose { get; set; } = -1;
}

public partial class GameManager
{
    private const string F22Unavailable = "fix.f22.unavailable";
    private const string F22PoolDeclined = "fix.f22.pool_declined";

    private int F22NextEquityWindow => checked(GameMonth + 3 - GameMonth % 3);
    private decimal F22PoolRemaining(CompanyEquityRound round, int close)
    {
        int year = CalendarYearAt(close - 1);
        bool current = Industry.F22EquityPoolYear == year;
        if (current && Industry.CapitalWindow is {} window && close <= Industry.F22LastEquityClose)
            return window.Remaining(round, Industry.F22EquityPoolSpent);
        decimal cap = decimal.Round(F22Policy.Value.EquityAnnualPoolBase[(int)round] * FundingMarketScale(close - 1), 2);
        return Math.Max(0m, cap - (current ? Industry.F22EquityPoolSpent[(int)round] : 0m));
    }

    internal F22EquityPreview PreviewPlayerCompanyEquity(CompanyEquityRound round, double fraction)
    {
        var empty = new F22EquityPreview(null, 0, 0, 0, 0, 0, 0, 0, 0, Loc.Tr(F22Unavailable));
        if (!HasIndustryCampaign || !Enum.IsDefined(round)) return empty;
        var quote = QuoteCompanyEquity(0, round, fraction);
        int month = F22NextEquityWindow;
        decimal remaining = F22PoolRemaining(round, month);
        if (quote == null) return empty with { ClosingMonth = month, RemainingPool = remaining };
        int shares = CompanyFinanceRules.NewShares(IssuerShares, fraction);
        var terms = F22Policy.Value;
        string reason = _closingMonth || ModDecisionReadOnly || shares <= 0 || _issuer.Pending != IssuerBook.Application.None ||
            Industry.F22EquityApplications.ContainsKey(0) ? Loc.Tr(F22Unavailable) :
            !CorporatePlacementApproved(null, fraction, quote.Proceeds) ? Loc.Tr(CorporateGovernance.VoteDeclined) :
            quote.Proceeds > remaining ? Loc.Tr(F22PoolDeclined) : null;
        return new(quote, month, remaining, shares, IssuerFounderShares / (double)(IssuerShares + (long)shares),
            round == CompanyEquityRound.Venture ? 1 : 0, round == CompanyEquityRound.Venture ? terms.VentureResearchRevenueShare : 0,
            round == CompanyEquityRound.PrivateEquity ? terms.PrivateEquityListingMonths : 0,
            round == CompanyEquityRound.PrivateEquity ? terms.PrivateEquityDebtToValue : 0, reason);
    }

    internal F22EquityApplication PlayerCompanyEquityApplication => HasIndustryCampaign ? Industry.F22EquityApplications.GetValueOrDefault(0) : null;
    internal F22EquityResult PlayerCompanyEquityResult => HasIndustryCampaign ? Industry.F22EquityResults.GetValueOrDefault(0) : null;
    internal bool TrySubmitPlayerCompanyEquity(CompanyEquityRound round, double fraction) =>
        PreviewPlayerCompanyEquity(round, fraction).Available && TryRaiseCompanyEquity(0, round, fraction);
    internal bool WithdrawPlayerCompanyEquity() => HasIndustryCampaign && !_closingMonth && !_gameOver && !ModDecisionReadOnly &&
        Industry.F22EquityApplications.Remove(0);

    private void CloseF22EquityWindow()
    {
        if (GameMonth <= 0 || GameMonth % 3 != 0 || Industry.F22LastEquityClose >= GameMonth) return;
        Industry.F22LastEquityClose = GameMonth;
        OpenCapitalWindow();
        var requests = Industry.F22EquityApplications.Where(p => p.Value.ClosingMonth <= GameMonth).ToArray();
        var ranked = requests.Select(r => (Id: r.Key, Request: r.Value, Quote: QuoteCompanyEquity(r.Key, r.Value.Round, r.Value.Fraction)))
            .OrderByDescending(r => r.Quote?.Valuation ?? 0).ThenBy(r => r.Request.SubmittedMonth).ThenBy(r => r.Id).ToArray();
        foreach (var (id, request, quote) in ranked) {
            Industry.F22EquityApplications.Remove(id);
            string reason = F22Unavailable;
            decimal paid = 0;
            if (quote != null) {
                reason = F22PoolDeclined;
                if (CanFinanceCompany(id, out var studio) && !CorporatePlacementApproved(studio, request.Fraction, quote.Proceeds))
                    reason = CorporateGovernance.VoteDeclined;
                else if (quote.Proceeds <= F22PoolRemaining(request.Round, GameMonth) && CanFinanceCompany(id, out studio) &&
                    IssueFinanceEquity(id, studio, request.Fraction, quote.Proceeds, 0, out int shares)) {
                    paid = quote.Proceeds;
                    RecordCapitalDraw(request.Round, paid, id, false);
                    CompanyFinanceBook(id).RaisedRounds |= 1 << (int)request.Round;
                    SignF22InvestorAgreement(id, request.Round, shares);
                    reason = null;
                }
            }
            Industry.F22EquityResults[id] = new(request.Round, GameMonth, paid, reason);
        }
    }

    private static void ValidateF22Equity(IndustryCampaignData data, int month)
    {
        if (data.F22AngelIntroductions == null || data.F22AngelIntroductions.Any(p => p.Key < 0 || p.Value < 0 || p.Key == p.Value ||
                data.CompanyFinance?.GetValueOrDefault(p.Key) is not { } finances || (finances.RaisedRounds & 1) == 0) ||
            data.F22EquityPoolSpent is not { Length: 3 } || data.F22EquityPoolSpent.Any(v => v < 0) ||
            data.F22LastEquityClose < -1 || data.F22LastEquityClose > month || data.F22EquityPoolYear < -1 ||
            data.F22EquityApplications == null || data.F22EquityApplications.Any(p => p.Key < 0 || p.Value is not {} a ||
                !CompanyFinanceRules.Eligible(a.Round, a.Round == CompanyEquityRound.PrivateEquity ? 40 : 10, a.Fraction) ||
                a.SubmittedMonth < 0 || a.SubmittedMonth > month || a.ClosingMonth <= a.SubmittedMonth || a.ClosingMonth % 3 != 0) ||
            data.F22EquityResults == null || data.F22EquityResults.Any(p => p.Key < 0 || p.Value is not {} r ||
                !Enum.IsDefined(r.Round) || r.Month < 0 || r.Month > month || r.Proceeds < 0) ||
            data.F22InvestorAgreements == null || data.F22InvestorAgreements.Any(p => p.Key < 0 || p.Value == null ||
                p.Value.Any(a => a == null || !Enum.IsDefined(a.Round) || a.SignedMonth < 0 || a.SignedMonth > month ||
                    a.Shares < 0 || a.ReviewMonth <= a.SignedMonth || a.Deadline <= a.SignedMonth ||
                    !double.IsFinite(a.ResearchShare + a.DebtToValue) || a.ResearchShare is < 0 or > 1 || a.DebtToValue is < 0 or > 1) ||
                p.Value.Select(a => a.Round).Distinct().Count() != p.Value.Count) ||
            data.F22CommercialProducts == null || data.F22CommercialProducts.Any(p => p.Key < 0 || p.Value == null || p.Value.Any(string.IsNullOrWhiteSpace)))
            throw new JsonException("Invalid F22 financing records");
        ValidateCapitalWindow(data, month);
    }
}
