using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static readonly int[] IssuerYears = {1990,2000,2010,2020,2026};
    private static readonly int[] IssuerRevenueTargets = {14000,32000,43000,48000,55000};
    private static readonly int[] IssuerProfitTargets = {2400,7500,14000,19000,23000};
    private static readonly int[] IssuerLiquidityTargets = {2000,5000,11000,20000,25000};
    private const int IssuerEpoch = StudioCalendar.StartYear;
    private int IssuerMonth => _calendar.MonthOf(BusinessDay);
    private int IssuerYear => IssuerEpoch + IssuerMonth / 12;
    private long IssuerCash => (long)Math.Clamp((double)_res.Money, -1e15, 1e15);
    private long IssuerDebt => (long)Math.Clamp((double)(Loan?.Principal ?? 0),0,1e15) + (_exchange?.Debt ?? 0) + (_exchange?.S.ShortDebt ?? 0);
    private int IssuerWorks => _devMgr.CompletedProjects.Count(p => p.IsReleased && p.Revenue > 0)
        + _software.Library.Count(r => r.Revenue > 0) + _voice.Releases.Count(v => v.Revenue > 0);
    private int IssuerShares => _devMgr.SharesOutstanding;
    private int IssuerFounderShares => _issuer.FirstListed > 0 ? Math.Min(_issuer.FounderShares, IssuerShares) : IssuerShares;
    private int IssuerPublicShares => IssuerShares - IssuerFounderShares;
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
            long cap = IssuerTarget(IssuerEpoch + (row.month - 1)/12, IssuerRevenueTargets) / 4;
            long rawRevenue = Math.Max(0,row.revenue);
            double rawProfit = (double)row.revenue - row.expense;
            long revenue = Math.Min(1000000000,rawRevenue);
            long profit = (long)Math.Clamp(rawProfit,-1000000000,revenue);
            long scaled = (long)Math.Clamp(rawProfit > 0 && rawRevenue > cap ? rawProfit * cap / rawRevenue : rawProfit,-1000000000,Math.Min(cap/2,revenue));
            result.Months[offset] = new(_calendar.Start(row.month - 1) + 1, revenue,profit,Math.Min(cap,rawRevenue),scaled,(long)Math.Clamp(rawRevenue-rawProfit,0,1000000000));
        }
        return result;
    }
    private sealed record IssuerRule(string Zh, string En, long Current, long Target, bool Maximum = false)
    {
        internal bool Met => Maximum ? Current <= Target : Current >= Target;
    }
    private List<IssuerRule> IssuerRequirements(IssuerFinancials f)
    {
        long profit = IssuerTarget(IssuerYear,IssuerProfitTargets), cash = IssuerTarget(IssuerYear,IssuerLiquidityTargets);
        long floor = Math.Max(1,profit/36);
        var rules = new List<IssuerRule> {
            new("经营天数","Days in business",BusinessDay-1,365), new("已创收作品","Revenue-generating releases",IssuerWorks,2),
            new("近十二月经常性营收","Trailing 12-month normalized revenue",f.Revenue,IssuerTarget(IssuerYear,IssuerRevenueTargets)),
            new("近十二月经常性净利润","Trailing 12-month normalized profit",f.Profit,profit),
            new("十二月内达标盈利月份","Profitable months in last 12",f.Profitable(floor,12),4),
            new("三月内达标盈利月份","Profitable months in last 3",f.Profitable(floor,3),1),
            new("公司现金（预留申请审计费）","Cash (allowing for filing fee)",IssuerCash,cash + (_issuer.Pending == IssuerBook.Application.None ? IssuerFee : 0)), new("债务上限","Maximum debt",IssuerDebt,Math.Max(cash,f.Revenue/2),true) };
        if (_issuer.Retry > BusinessDay) rules.Add(new("冷静期剩余天数","Cooldown days remaining",_issuer.Retry-BusinessDay,0,true));
        if (_issuer.Delisted > 0) rules.Add(new("退市后达标盈利月份","Profitable months after delisting",f.Profitable(floor,12,_issuer.Delisted+1),6));
        return rules;
    }
    private long IssuerValuation(IssuerFinancials f)
    {
        long operatingValue = f.Revenue * 3 / 4 + Math.Max(0, f.Profit) * 5 + Math.Min(0, f.Profit);
        long cash = IssuerCash;
        if (_issuer.Terms?.Legacy == true) {
            // V1 review/offer contracts were underwritten with limited credit for cash.
            cash = Math.Clamp(cash, 0, Math.Max(IssuerTarget(IssuerYear, IssuerLiquidityTargets), f.Revenue / 2));
        }
        // A funded loan adds both cash and a liability. A placement adds only its net cash.
        return Math.Max(IssuerShares / 100, operatingValue + cash - IssuerDebt);
    }
    private int IssuerFair(IssuerFinancials f) => IssuerClampPrice(IssuerValuation(f)*100/Math.Max(1,IssuerShares));
    private bool IssuerDistressed(IssuerFinancials f)
    {
        long min = IssuerTarget(IssuerYear,IssuerLiquidityTargets), debt = IssuerDebt, cash = IssuerCash;
        return cash < 0 || (cash < min/2 && debt > min) || debt - cash > Math.Max(min,f.Revenue);
    }
    private static int IssuerIssueSize(int existing, IssuerBook.Size size)
    {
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
    private int IssuerDiscount(IssuerFinancials f, IssuerBook.Size size)
    {
        // Larger placements require more buyers. A thinner earnings record and leverage
        // also raise the concession investors demand against the pre-money valuation.
        int supply = size switch { IssuerBook.Size.Compact => 5, IssuerBook.Size.Broad => 12, _ => 8 };
        int thinMonths = 12 - f.Profitable(Math.Max(1, IssuerTarget(IssuerYear, IssuerProfitTargets) / 36), 12);
        int leverage = (int)Math.Clamp((decimal)IssuerDebt * 10 / Math.Max(1, f.Revenue), 0, 8);
        return supply + thinMonths + leverage;
    }
    private IssuerPlacement IssuerIpoQuote(IssuerFinancials f, IssuerBook.Size choice)
    {
        var terms = _issuer.Terms;
        int existing = terms?.BaseShares ?? IssuerShares;
        var size = terms?.Size ?? choice;
        int fair = IssuerFair(f);
        int discount = terms?.Legacy == true ? 10 : IssuerDiscount(f, size);
        int cents = _issuer.Pending == IssuerBook.Application.Offering ? _issuer.OfferCents : IssuerClampPrice(fair * (100L - discount) / 100);
        if (terms?.Legacy == true) cents = Math.Min(cents, fair);
        return new(existing, existing, IssuerIssueSize(existing, size), cents, 5);
    }
    private IssuerPlacement IssuerFollowOn(int shares, int price) => new(IssuerShares, IssuerFounderShares, shares, price, 4);
    private long IssuerBuybackCost(int shares) => ((long)shares * IssuerPrice * 103 + 9999)/10000;
    private sealed record IssuerLimits(long Dividend, int Buyback, int Refinance, int IssuePrice,
        string Hold = "", string DividendReason = "", string BuybackReason = "", string IssueReason = "");
    private IssuerLimits IssuerAllowances(IssuerFinancials f)
    {
        var report = _issuer.Reports.FirstOrDefault();
        int issuePrice = IssuerClampPrice(Math.Min(IssuerPrice, IssuerFair(f)) * 85L / 100);
        IssuerLimits Hold(string zh, string en) => new(0, 0, 0, issuePrice, BusinessText(zh, en));
        if (!_devMgr.IsListed) return new(0, 0, 0, issuePrice);
        if (_issuer.WarningSince > 0 || IssuerDistressed(f))
            return Hold("股东资金操作冻结。复核日期和恢复条件见持续上市规则。", "Capital actions frozen. See supervision for the next review and recovery criteria.");
        if (report == null || BusinessDay - report.Day >= 100)
            return Hold("等待新的盈利季报。", "Waiting for a current profitable quarterly report.");
        int offset = IssuerMonth % 3;
        long profit = f.Sum(m => m.NormalProfit, offset, 3);
        if (report.Profit <= 0 || !f.Has(offset, 3) || profit <= 0)
            return Hold("需要完整季度账目、盈利季报和正的季度经常性利润。", "Requires complete quarterly accounts, a profitable report and positive normalized quarterly earnings.");

        long reserve = Math.Max(IssuerTarget(IssuerYear, IssuerLiquidityTargets), f.Sum(m => m.Cost, 0, 3));
        long surplus = Math.Max(0, IssuerCash - reserve - IssuerDebt);
        bool newReport = report.Day > Math.Max(_issuer.FirstListed, _issuer.DividendReport);
        long dividend = newReport ? Math.Min(Math.Min(surplus, profit * 2 / 5), (IssuerPrice - 1L) * IssuerShares / 100) : 0;
        string cashRoom = BusinessText($"经营储备 ¥{reserve:N0}，另预留债务后可用 ¥{surplus:N0}。", Loc.InlineFormat($"Operating reserve ¥{reserve:N0}. Cash available after debt provision ¥{surplus:N0}."));
        string dividendReason = dividend > 0 ? "" : !newReport ? BusinessText("等待下一份盈利季报。", "Await the next profitable report.") :
            surplus == 0 ? cashRoom : BusinessText("可分配利润或除息后股价余量不足。", "Insufficient distributable earnings or ex-dividend price headroom.");

        int buyDay = Math.Max(_issuer.LastBuyback, _issuer.LastFinancing) + 90;
        long floatRoom = Math.Min(IssuerPublicShares - (IssuerFounderShares + 3L) / 4, IssuerShares / 20);
        long buy = Math.Min(floatRoom, Math.Min(surplus, profit / 2) * 10000 / (IssuerPrice * 103L));
        string buyReason = "";
        if (BusinessDay < buyDay) { buy = 0; buyReason = BusinessText($"最早回购日 {buyDay}。", Loc.InlineFormat($"Earliest buyback on day {buyDay}.")); }
        else if (buy <= 0) buyReason = floatRoom <= 0 ? BusinessText("须保留 20% 公众股。", "Must retain 20% public float.") : cashRoom;

        long target = IssuerTarget(IssuerYear, IssuerProfitTargets);
        int issueDay = Math.Max(_issuer.LastFinancing + 180, _issuer.LastBuyback + 90);
        long issue = 0;
        string issueReason = "";
        if (_issuer.Refinancings >= 2) issueReason = BusinessText("两次增发额度已用完。", "Both follow-on issues have been used.");
        else if (BusinessDay < issueDay) issueReason = BusinessText($"最早增发日 {issueDay}。", Loc.InlineFormat($"Earliest issue on day {issueDay}."));
        else if (f.Profitable(Math.Max(1, target / 36), 3) < 2 || f.Profit < target)
            issueReason = BusinessText($"近三月需两月盈利达标，近十二月经常性利润须达 ¥{target:N0}。", Loc.InlineFormat($"Requires two qualifying months in the last three and trailing normalized profit of ¥{target:N0}."));
        else {
            long limit = Math.Min(2L * IssuerFounderShares / 3 - IssuerPublicShares, IssuerShares / 10);
            long funds = Math.Min(f.Profit, Math.Max(0, f.Sum(m => m.NormalProfit, 0, 6)) * 2);
            issue = Math.Min(int.MaxValue - (long)IssuerShares, Math.Min(limit, funds * 10000 / (issuePrice * 96L)));
            if (issue <= 0 || IssuerFollowOn((int)issue, issuePrice).Net <= 0) {
                issue = 0;
                issueReason = BusinessText("股本余量或经营利润支持的发行规模不足。", "Insufficient share headroom or earnings to support an issue.");
            }
        }
        return new(dividend, (int)Math.Max(0, buy), (int)issue, issuePrice, "", dividendReason, buyReason, issueReason);
    }
}
