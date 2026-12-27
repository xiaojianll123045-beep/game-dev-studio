using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static readonly int[] IssuerYears = {1990,2000,2010,2020,2026};
    private static readonly int[] IssuerRevenueTargets = {14000,32000,43000,48000,55000};
    private static readonly int[] IssuerProfitTargets = {2400,7500,14000,19000,23000};
    private static readonly int[] IssuerLiquidityTargets = {2000,5000,11000,20000,25000};
    private int IssuerMonth => _calendar.MonthOf(BusinessDay);
    private int IssuerYear => CalendarYearAt(IssuerMonth);
    private long IssuerCash => (long)Math.Clamp((double)_res.Money, -1e15, 1e15);
    private long IssuerDebt => HasIndustryCampaign ? (long)Math.Clamp(IndustryCompanyDebt, 0, 1e15) : LegacyIssuerDebt;
    private long LegacyIssuerDebt => (long)Math.Clamp((double)(Loan?.GetEarlyPayoff() ?? 0),0,1e15) + (_exchange?.Debt ?? 0) + (_exchange?.S.ShortDebt ?? 0);
    private int IssuerWorks => _devMgr.CompletedProjects.Count(p => p.IsReleased && p.Revenue > 0)
        + _software.Library.Count(r => r.Revenue > 0) + _voice.Releases.Count(v => v.Revenue > 0) + PlayerOtherCommercialProducts();
    private int IssuerShares => _devMgr.SharesOutstanding;
    private int IssuerPrivateOutsideShares => TalentVotingShares + (HasIndustryCampaign ? FinanceInvestorShares(GetCompanyFinance()) : 0);
    private int IssuerFounderShares => _issuer.FirstListed > 0 ? Math.Min(_issuer.FounderShares, IssuerShares) : IssuerShares - IssuerPrivateOutsideShares;
    private int IssuerPublicShares => IssuerShares - IssuerFounderShares - _issuer.ControlShares - IssuerPrivateOutsideShares;
    private int IssuerPrice => _devMgr.IsListed ? IssuerClampPrice(Math.Round(_devMgr.SharePrice * 100d)) : 0;
    private static int IssuerClampPrice(double cents) => (int)Math.Clamp(cents,1,10000000);
    private static long IssuerTarget(int year, int[] values)
    {
        for (int i = 1; i < IssuerYears.Length; i++) {
            if (year > IssuerYears[i]) continue;
            int elapsed = Math.Max(0,year - IssuerYears[i-1]);
            return values[i-1] + (values[i] - values[i-1]) * elapsed / (IssuerYears[i] - IssuerYears[i-1]);
        }
        return values[^1];
    }
    private sealed record IssuerMonthRow(int Start, long Revenue, long Profit, long NormalRevenue, long NormalProfit, long Cost);
    private sealed class IssuerFinancials
    {
        internal readonly IssuerMonthRow[] Months = new IssuerMonthRow[16];
        internal long Sum(Func<IssuerMonthRow,long> get, int start, int count) => Months.Skip(start).Take(count).Where(x => x != null).Sum(get);
        internal bool Has(int start, int count) => Months.Skip(start).Take(count).Count(x => x != null) == count;
        internal int Profitable(long floor, int months, int from = 1) => Months.Take(months).Count(x => x != null && x.Start >= from && x.NormalProfit >= floor);
        internal long Revenue => Sum(m => m.NormalRevenue,0,12);
        internal long Profit => Sum(m => m.NormalProfit,0,12);
    }
    // Ledger month 1 closes at the start of business month 2. Missing months keep their
    // position, so a missing report cannot silently turn into a different comparison quarter.
    private IssuerFinancials IssuerReadLedger()
    {
        var result = new IssuerFinancials();
        foreach (var row in _devMgr.MonthlyProfitLog) {
            int offset = IssuerMonth - row.month;
            if (row.month < 1 || (uint)offset >= result.Months.Length) continue;
            result.Months[offset] = IssuerLedgerRow(row.month, row.revenue, row.expense);
        }
        return result;
    }
    private IssuerMonthRow IssuerLedgerRow(int month, long receipts, long expenses)
    {
        long cap = IssuerTarget(CalendarYearAt(month - 1), IssuerRevenueTargets) / 4;
        long rawRevenue = Math.Max(0,receipts);
        double rawProfit = (double)receipts - expenses;
        long revenue = Math.Min(1000000000,rawRevenue);
        long profit = (long)Math.Clamp(rawProfit,-1000000000,revenue);
        long scaled = (long)Math.Clamp(rawProfit > 0 && rawRevenue > cap ? rawProfit * cap / rawRevenue : rawProfit,-1000000000,Math.Min(cap/2,revenue));
        return new(_calendar.Start(month - 1) + 1, revenue,profit,Math.Min(cap,rawRevenue),scaled,(long)Math.Clamp(rawRevenue-rawProfit,0,1000000000));
    }
    private sealed record IssuerRule(string Zh, string En, long Current, long Target, bool Maximum = false)
    {
        internal bool Met => Maximum ? Current <= Target : Current >= Target;
    }
    private List<IssuerRule> IssuerRequirements(IssuerFinancials f) => IssuerRequirements(f, BusinessDay-1, IssuerWorks,
        IssuerCash, IssuerDebt, _issuer.Pending == IssuerBook.Application.None, _issuer.Retry, _issuer.Delisted, IssuerPublicShares);
    private List<IssuerRule> IssuerRequirements(IssuerFinancials f, int ageDays, int works, long liquidity, long debt,
        bool filing, int retry, int delisted, int publicShares)
    {
        long profit = IssuerTarget(IssuerYear,IssuerProfitTargets), cash = IssuerTarget(IssuerYear,IssuerLiquidityTargets);
        long floor = Math.Max(1,profit/36);
        var rules = new List<IssuerRule> {
            new("经营天数","Days in business",ageDays,365), new("已创收作品","Revenue-generating releases",works,2),
            new("近十二月经常性营收","Trailing 12-month normalized revenue",f.Revenue,IssuerTarget(IssuerYear,IssuerRevenueTargets)),
            new("近十二月经常性净利润","Trailing 12-month normalized profit",f.Profit,profit),
            new("十二月内达标盈利月份","Profitable months in last 12",f.Profitable(floor,12),4),
            new("三月内达标盈利月份","Profitable months in last 3",f.Profitable(floor,3),1),
            new("公司现金（预留申请审计费）","Cash (allowing for filing fee)",liquidity,cash + (filing ? IssuerFee : 0)), new("债务上限","Maximum debt",debt,Math.Max(cash,f.Revenue/2),true) };
        if (retry > BusinessDay) rules.Add(new("冷静期剩余天数","Cooldown days remaining",retry-BusinessDay,0,true));
        if (delisted > 0) {
            rules.Add(new("可流通的公众股数", "Public shares available to trade", publicShares, 1));
            rules.Add(new("退市后达标盈利月份","Profitable months after delisting",f.Profitable(floor,12,delisted+1),6));
        }
        return rules;
    }
    private long IssuerValuation(IssuerFinancials f)
    {
        if (HasIndustryCampaign && _issuer.Terms?.Legacy != true && KernelLastStatement != null)
            return (long)Math.Clamp(CapitalQuote(0).Cap, 0, 1e15);
        long cash = IssuerCash;
        if (_issuer.Terms?.Legacy == true) {
            // V1 review/offer contracts were underwritten with limited credit for cash.
            cash = Math.Clamp(cash, 0, Math.Max(IssuerTarget(IssuerYear, IssuerLiquidityTargets), f.Revenue / 2));
        }
        // A funded loan adds both cash and a liability. A placement adds only its net cash.
        return OperatingIssueValue(f, IssuerShares, cash, IssuerDebt);
    }
    private static long OperatingIssueValue(IssuerFinancials f, int shares, long cash, long debt)
    {
        long operatingValue = f.Revenue * 3 / 4 + Math.Max(0,f.Profit) * 5 + Math.Min(0,f.Profit);
        return Math.Max(shares / 100, operatingValue + cash - debt);
    }
    private int IssuerFair(IssuerFinancials f) => IssuerClampPrice(IssuerValuation(f)*100/Math.Max(1,IssuerShares));
    private bool IssuerDistressed(IssuerFinancials f) => IssuerDistressed(f, IssuerCash, IssuerDebt);
    private bool IssuerDistressed(IssuerFinancials f, long cash, long debt)
    {
        long min = IssuerTarget(IssuerYear,IssuerLiquidityTargets);
        return cash < 0 || (cash < min/2 && debt > min) || debt - cash > Math.Max(min,f.Revenue);
    }
    private static int IssuerIssueSize(int existing, IssuerBook.Size size, decimal? publicPercent = null)
    {
        if (publicPercent.HasValue) {
            decimal percent = publicPercent.Value;
            if (percent is <= 0 or >= 100) return 0;
            return (int)Math.Min(int.MaxValue - (long)existing, Math.Ceiling(existing * percent / (100 - percent)));
        }
        int divisor = size switch { IssuerBook.Size.Compact => 5, IssuerBook.Size.Broad => 2, _ => 3 };
        return (int)Math.Min(int.MaxValue - (long)existing, (existing + (long)divisor - 1) / divisor);
    }
    private long IssuerFee => Math.Max(1,IssuerTarget(IssuerYear,IssuerLiquidityTargets)/20);

    // Whole-yuan settlement. Retain the original whole-yuan net convention for open V1 books.
    private sealed record IssuerPlacement(int BaseShares, int Founder, int Issued, int Cents, int FeePercent)
    {
        internal int Total => BaseShares + Issued;
        internal decimal BeforePct => 100m * Founder / Math.Max(1, BaseShares);
        internal decimal AfterPct => 100m * Founder / Math.Max(1, Total);
        internal long Gross => (long)Issued * Cents / 100;
        internal long Net => (long)Issued * Cents * (100 - FeePercent) / 10000;
        internal long Costs => Gross - Net;
    }
    private int IssuerDiscount(IssuerFinancials f, IssuerBook.Size size, long debt)
    {
        // Larger placements require more buyers. A thinner earnings record and leverage
        // also raise the concession investors demand against the pre-money valuation.
        int supply = size switch { IssuerBook.Size.Compact => 5, IssuerBook.Size.Broad => 12, _ => 8 };
        int thinMonths = 12 - f.Profitable(Math.Max(1, IssuerTarget(IssuerYear, IssuerProfitTargets) / 36), 12);
        int leverage = (int)Math.Clamp((decimal)debt * 10 / Math.Max(1, f.Revenue), 0, 8);
        return supply + thinMonths + leverage;
    }
    private IssuerPlacement IssuerIpoQuote(IssuerFinancials f, IssuerBook.Size choice, decimal? publicPercent = null)
    {
        var terms = _issuer.Terms;
        int existing = terms?.BaseShares ?? IssuerShares;
        var size = terms?.Size ?? choice;
        if (terms != null) publicPercent = terms.PublicPercent;
        if (publicPercent.HasValue)
            size = publicPercent <= 100m / 6 ? IssuerBook.Size.Compact : publicPercent >= 100m / 3 ? IssuerBook.Size.Broad : IssuerBook.Size.Standard;
        int fair = IssuerFair(f);
        int discount = terms?.Legacy == true ? 10 : IssuerDiscount(f, size, IssuerDebt);
        int cents = _issuer.Pending == IssuerBook.Application.Offering ? _issuer.OfferCents : IssuerClampPrice(fair * (100L - discount) / 100);
        if (terms?.Legacy == true) cents = Math.Min(cents, fair);
        return new(existing, IssuerFounderShares, IssuerIssueSize(existing, size, publicPercent), cents, FirstIssueFeePercent);
    }
    private static IssuerPlacement FirstPlacement(int existing, IssuerBook.Size size, int cents) =>
        new(existing, existing, IssuerIssueSize(existing, size), cents, FirstIssueFeePercent);
    private static IssuerPlacement FurtherPlacement(int existing, int founder, int shares, int cents) => new(existing, founder, shares, cents, 4);
    private IssuerPlacement IssuerFollowOn(int shares, int price) => FurtherPlacement(IssuerShares, IssuerFounderShares, shares, price);
    private long IssuerBuybackCost(int shares) => IssuerBuybackCost(shares, IssuerPrice);
    private static long IssuerBuybackCost(int shares, int price) => ((long)shares * price * 103 + 9999) / 10000;
    private static int IssuerBuybackLimit(long payoutRoom, int price, int shares, int publicShares)
    {
        long floatRoom = publicShares - (shares - publicShares + 3L) / 4;
        long affordable = (long)Math.Min(int.MaxValue, (decimal)payoutRoom * 10000 / (price * 103L));
        return (int)Math.Max(0, Math.Min(floatRoom, affordable));
    }
    private sealed record IssuerLimits(long Dividend, int Buyback, int Refinance, int IssuePrice,
        long DistributableProfit = 0, long SolvencyCash = 0, string IssueReason = "");
    private sealed record IssuerIntervalRules(int DaysBetweenIssues, int DaysAfterBuyback);
    private static readonly Lazy<IssuerIntervalRules> IssuerIntervals = new(() =>
        System.Text.Json.JsonSerializer.Deserialize<IssuerIntervalRules>(Godot.FileAccess.GetFileAsString("res://scripts/world_economy/issuer_intervals.json")));

    private IssuerLimits IssuerAllowances(IssuerFinancials f)
    {
        int issuePrice = IssuerClampPrice(Math.Min(IssuerPrice, IssuerFair(f)) * 85L / 100);
        if (!_devMgr.IsListed) return new(0, 0, 0, issuePrice);
        long minimum = IssuerTarget(IssuerYear, IssuerLiquidityTargets);
        long reserve = Math.Max(minimum, f.Sum(m => m.Cost, 0, 3));
        long distributableProfit = IssuerDistributableProfit(f);
        long solvencyCash = IssuerSolvencyCash(IssuerCash, IssuerDebt, reserve, Math.Max(minimum, f.Revenue), StudioDue);
        long payoutRoom = !HasIndustryCampaign || F22InvestorPayoutAllowed(0) ? Math.Min(distributableProfit, solvencyCash) : 0;
        int buy = IssuerBuybackLimit(payoutRoom, IssuerPrice, IssuerShares, IssuerPublicShares);

        long target = IssuerTarget(IssuerYear, IssuerProfitTargets);
        var intervals = IssuerIntervals.Value;
        int issueDay = Math.Max(_issuer.LastFinancing + intervals.DaysBetweenIssues, _issuer.LastBuyback + intervals.DaysAfterBuyback);
        long issue = 0;
        string issueReason = "";
        if (CapitalControlled || PlayerFinanceControlLost)
            issueReason = PublicFundingText("增发须经股东多数批准。", "A follow-on issue requires shareholder majority approval.",
                "يتطلب إصدار أسهم إضافية موافقة أغلبية المساهمين.");
        else if (_issuer.WarningSince > 0 || IssuerDistressed(f))
            issueReason = BusinessText("股东资金操作冻结。复核日期和恢复条件见持续上市规则。", "Capital actions frozen. See supervision for the next review and recovery criteria.");
        else if (BusinessDay < issueDay) issueReason = BusinessText($"最早增发日 {issueDay}。", Loc.InlineFormat($"Earliest issue on day {issueDay}."));
        else if (f.Profitable(Math.Max(1, target / 36), 3) < 2 || f.Profit < target)
            issueReason = BusinessText($"近三月需两月盈利达标，近十二月经常性利润须达 ¥{target:N0}。", Loc.InlineFormat($"Requires two qualifying months in the last three and trailing normalized profit of ¥{target:N0}."));
        else {
            issue = SupportedIssue(f, IssuerShares, IssuerFounderShares, IssuerPublicShares, issuePrice);
            if (issue <= 0 || IssuerFollowOn((int)issue, issuePrice).Net <= 0) {
                issue = 0;
                issueReason = BusinessText("股本余量或经营利润支持的发行规模不足。", "Insufficient share headroom or earnings to support an issue.");
            }
        }
        return new(payoutRoom, buy, (int)issue, issuePrice, distributableProfit, solvencyCash, issueReason);
    }

    private long IssuerDistributableProfit(IssuerFinancials f)
    {
        int firstDay = _calendar.Start(IssuerMonth - IssuerMonth % 12) + 1;
        long profit = f.Months.Where(row => row != null && row.Start >= firstDay).Sum(row => row.NormalProfit);
        // Annual cash history survives the rolling cashbook and includes payments from older saves.
        var year = _res.AnnualCashHistory().FirstOrDefault(row => row.Year == IssuerYear);
        return IssuerProfitAfterPayouts(profit, year?.Lines);
    }

    private static long IssuerProfitAfterPayouts(long profit, IEnumerable<IndustryCashLine> lines)
    {
        double payouts = lines?.Where(line => !line.Income && line.Reason is ("cashbook.tx.dividend" or "cashbook.tx.share_buyback"))
            .Sum(line => -line.Amount) ?? 0;
        return (long)Math.Max(0, Math.Floor(profit - payouts));
    }

    private static long IssuerSolvencyCash(long cash, long debt, long operatingReserve, long netDebtLimit, double due)
    {
        // The operating reserve already covers the supervision minimum. Test each other floor
        // against the same post-payment cash balance, including the net-debt ceiling.
        double floor = Math.Max(Math.Max(operatingReserve, Math.Ceiling(due)), debt - netDebtLimit);
        return (long)Math.Max(0, cash - floor);
    }
    private static long SupportedIssue(IssuerFinancials f, int shares, int founder, int publiclyHeld, int price)
    {
        long limit = Math.Min(2L * founder / 3 - publiclyHeld, shares / 10);
        long funds = Math.Min(f.Profit, Math.Max(0, f.Sum(m => m.NormalProfit, 0, 6)) * 2);
        return Math.Max(0, Math.Min(int.MaxValue - (long)shares, Math.Min(limit, funds * 10000 / (price * 96L))));
    }

}
