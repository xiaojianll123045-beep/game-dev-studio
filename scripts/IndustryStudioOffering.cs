using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record StudioPlacementReceipt(int Day, int Existing, int Founder, int Issued, int Cents, long Gross, long Fees, long Net);
public sealed record StudioFiling(int CompanyId, string Company);
public sealed record StudioOffering(string Company, int BaseShares, int DueDay, int OfferCents, float DividendRate, float ExpectedProfit);
public partial class IndustryCampaignData
{
    public Dictionary<int,StudioOffering> StudioOfferings { get; set; } = new();
}

public partial class GameManager
{
    private void CreditStudioPlacement(AIStudio studio, IssuerPlacement quote, string source)
    {
        studio.PostCash((float)quote.Net, StudioCashKind.ShareIssue, source);
        studio.FinanceBook.Placements.Add(new(BusinessDay,quote.BaseShares,quote.Founder,quote.Issued,quote.Cents,quote.Gross,quote.Costs,quote.Net));
        studio.FinanceBook.LastIssueDay = BusinessDay;
    }
    internal bool HasStudioOffering(int id) => Industry.StudioOfferings.ContainsKey(id);
    internal bool CreditSignedStudioIssue(AIStudio studio, IndustryStudioListing order)
    {
        int issued = order.Shares - order.FounderShares;
        var quote = new IssuerPlacement(order.FounderShares, order.FounderShares, issued,
            IssuerClampPrice(Math.Round(order.Quote * 100d)), FirstIssueFeePercent);
        if (quote.Net <= 0 || HasIndustryCampaign && (studio.Shareholders.Count != 0 || !RivalCompanyListingReady(studio, issued, order.Shares))) return false;
        studio.OpenOperatingBooks(StudioPostingMonth);
        CreditStudioPlacement(studio, quote, "first-issue");
        return true;
    }

    private const int FirstIssueFeePercent = 5;
    private const int IssueReviewDays = 35, IssueOfferDays = 14;
    private sealed record StudioIssueTerms(IssuerFinancials Results, long Debt, long Cash, int Fair, int Quote, long Fee);

    private static int StudioPlacementBase(AIStudio studio) => studio.SharesOutstanding > 0
        ? studio.SharesOutstanding : AIStudio.InitialCapitalShares;

    private StudioIssueTerms ReadStudioIssue(AIStudio studio)
    {
        var results = new IssuerFinancials();
        int through = HasIndustryCampaign ? Math.Min(IssuerMonth, KernelLastStatement?.Month ?? Kernel.Month) : Math.Min(IssuerMonth, studio.Payroll?.BilledMonth ?? 0);
        foreach (var row in ClosedStudioAccounts(studio, through)) {
            int offset = IssuerMonth - row.Month;
            if ((uint)offset < results.Months.Length)
                results.Months[offset] = IssuerLedgerRow(row.Month, (long)Math.Clamp(row.Income, 0, 1e15), (long)Math.Clamp(row.StatementCost, -1e15, 1e15));
        }
        int baseShares = StudioPlacementBase(studio);
        double liabilities = HasIndustryCampaign ? TierOneAssets(studio).Debt : studio.SeniorPayrollDue;
        long debt = (long)Math.Clamp(liabilities, 0, 1e15);
        long value = HasIndustryCampaign ? (long)Math.Clamp(StudioCapitalQuote(studio, 0, through).Cap, 0, 1e15) :
            OperatingIssueValue(results, baseShares, (long)studio.Money, debt);
        int fair = IssuerClampPrice(value * 100 / baseShares);
        int discount = IssuerDiscount(results, IssuerBook.Size.Standard, debt);
        return new(results, debt, (long)Math.Clamp((double)studio.Money, -1e15, 1e15), fair,
            IssuerClampPrice(fair * (100L-discount) / 100), IssuerFee);
    }

    private bool CanFirstIssue(AIStudio s, StudioIssueTerms terms, bool filing)
    {
        int age = BusinessDay - 1 - _calendar.Start(s.FoundedMonth);
        int existing = StudioPlacementBase(s);
        int issued = IssuerIssueSize(existing, IssuerBook.Size.Standard);
        return !s.IsListed && !s.MarketRecord.Delisted &&
            (!HasIndustryCampaign ? s.Shareholders.Count == 0 : RivalCompanyListingReady(s, issued, existing + issued)) &&
            IssuerRequirements(terms.Results, age, s.Releases.Count(r => r.Sales > 0) + (HasIndustryCampaign ? RivalOtherCommercialProducts(s) : 0), terms.Cash, terms.Debt,
                filing, s.FinanceBook?.RetryDay ?? 0, 0, 0).All(r => r.Met);
    }

    internal void FileStudioIssue(AIStudio studio, int id, float dividend, float expected)
    {
        if (HasIndustryCampaign ? Industry.StudioOfferings.ContainsKey(id) || !CanApplyIndustryStudioAction(studio, id) :
            studio.FinanceBook?.LegacyOffering != null || !studio.IsOperating || ControlsCorporateStudio(studio)) return;
        studio.OpenOperatingBooks(StudioPostingMonth);
        var terms = ReadStudioIssue(studio);
        if (studio.IsListed) { SettleStudioFollowOn(studio, terms); return; }
        int baseShares = StudioPlacementBase(studio);
        if (!CanFirstIssue(studio, terms, true) || FirstPlacement(baseShares, IssuerBook.Size.Standard, terms.Quote).Net <= terms.Fee) return;
        studio.PostCash(-terms.Fee, StudioCashKind.IssueFee, "listing-audit");
        var sale = new StudioOffering(studio.Name, baseShares, BusinessDay + F22ReviewDays(id), 0, dividend, expected);
        if (HasIndustryCampaign) Industry.StudioOfferings.Add(id, sale);
        else studio.FinanceBook.LegacyOffering = sale;
    }

    private void AdvanceStudioOfferings()
    {
        if (_competitor == null) return;
        if (!HasIndustryCampaign) {
            foreach (var studio in _competitor.OperatingStudios) {
                if (studio.FinanceBook?.LegacyOffering is {} legacy && OfferingDue(legacy))
                    AdvanceStudioOffering(studio, legacy, !ControlsCorporateStudio(studio), next => studio.FinanceBook.LegacyOffering = next);
            }
            return;
        }
        if (Industry.StudioOfferings.Count == 0) return;
        foreach (var (id, sale) in Industry.StudioOfferings.ToArray()) {
            if (!OfferingDue(sale)) continue;
            var s = RivalStudio(sale.Company);
            if (s == null || !s.IsOperating) { Industry.StudioOfferings.Remove(id); continue; }
            AdvanceStudioOffering(s, sale, CanApplyIndustryStudioAction(s,id), next => {
                if (next == null) Industry.StudioOfferings.Remove(id);
                else Industry.StudioOfferings[id] = next;
            });
        }
    }
    private bool OfferingDue(StudioOffering sale) => BusinessDay >= sale.DueDay && (sale.OfferCents == 0 || ExchangeModel.Weekday(BusinessDay));
    private void AdvanceStudioOffering(AIStudio s, StudioOffering sale, bool authorized, Action<StudioOffering> set)
    {
        var terms = ReadStudioIssue(s);
        if (!authorized || !CanFirstIssue(s, terms, false) || StudioPlacementBase(s) != sale.BaseShares || sale.OfferCents > terms.Fair) {
            s.FinanceBook.RetryDay = BusinessDay + 90;
            set(null);
            return;
        }
        if (sale.OfferCents == 0) {
            set(sale with { OfferCents = terms.Quote, DueDay = BusinessDay + IssueOfferDays });
            return;
        }
        var q = FirstPlacement(sale.BaseShares, IssuerBook.Size.Standard, sale.OfferCents);
        set(null);
        if (q.Net <= 0 || q.Issued <= 0) { s.FinanceBook.RetryDay = BusinessDay + 90; return; }
        CreditStudioPlacement(s, q, "first-issue");
        if (s.Shareholders.Count == 0) s.Shareholders[StudioShares.Founder] = q.Founder;
        s.Shareholders[StudioShares.Public] = q.Issued;
        s.SharesOutstanding = q.Total;
        s.SharePrice = sale.OfferCents / 100f;
        s.IsListed = true;
        s.DividendRate = sale.DividendRate;
        s.ExpectedProfit = sale.ExpectedProfit;
        s.PriceHistory.Clear();
        Endings?.EnsureControl(s);
        _competitor.AnnounceStudioIssue(s);
    }

    private void SettleStudioFollowOn(AIStudio s, StudioIssueTerms terms)
    {
        var book = s.FinanceBook;
        if (s.MarketStatus != StudioMarketStatus.Listed || book.FollowOns >= 2 || BusinessDay < book.LastIssueDay + 180 ||
            IssuerDistressed(terms.Results, terms.Cash, terms.Debt)) return;
        var f = terms.Results;
        int offset = IssuerMonth % 3, quarter = IssuerMonth - offset;
        // A full, closed, profitable report must exist. The player publishes it on day two.
        int publication = _calendar.Start(quarter) + 2;
        if (BusinessDay < publication || BusinessDay - publication >= 100 || !f.Has(offset,3) ||
            f.Sum(m => m.Profit,offset,3) <= 0 || f.Sum(m => m.NormalProfit,offset,3) <= 0) return;
        long target = IssuerTarget(IssuerYear, IssuerProfitTargets);
        if (f.Profitable(Math.Max(1, target/36),3) < 2 || f.Profit < target) return;
        int close = IssuerClampPrice(Math.Round(s.SharePrice * 100d));
        int price = IssuerClampPrice(Math.Min(close, terms.Fair) * 85L / 100);
        int founder = s.Shareholders.GetValueOrDefault(StudioShares.Founder);
        int count = (int)SupportedIssue(f, s.SharesOutstanding, founder, s.SharesOutstanding - founder, price);
        var q = FurtherPlacement(s.SharesOutstanding, founder, count, price);
        if (q.Net <= 0) return;
        long value = (long)close * s.SharesOutstanding / 100;
        CreditStudioPlacement(s, q, "follow-on");
        s.Shareholders[StudioShares.Public] = checked(s.Shareholders.GetValueOrDefault(StudioShares.Public) + count);
        s.SharesOutstanding = q.Total;
        s.SharePrice = IssuerClampPrice((value + q.Net) * 100 / q.Total) / 100f;
        book.FollowOns++;
        if (HasIndustryCampaign) ReconcileIndustryShareControl(s);
    }
}
