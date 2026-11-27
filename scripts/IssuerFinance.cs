using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static readonly int[] IssuerYears = {1990,2000,2010,2020,2026};
    private static readonly int[] IssuerRevenueTargets = {14000,32000,43000,48000,55000};
    private static readonly int[] IssuerProfitTargets = {2400,7500,14000,19000,23000};
    private static readonly int[] IssuerLiquidityTargets = {2000,5000,11000,20000,25000};
    private const int IssuerEpoch = 2025;
    private int IssuerMonth => (BusinessDay - 1) / BusinessDaysPerMonth;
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
            result.Months[offset] = new((row.month-1)*BusinessDaysPerMonth+1, revenue,profit,Math.Min(cap,rawRevenue),scaled,(long)Math.Clamp(rawRevenue-rawProfit,0,1000000000));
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
            new("公司现金","Company cash",IssuerCash,cash), new("债务上限","Maximum debt",IssuerDebt,Math.Max(cash,f.Revenue/2),true) };
        if (_issuer.Retry > BusinessDay) rules.Add(new("冷静期剩余天数","Cooldown days remaining",_issuer.Retry-BusinessDay,0,true));
        if (_issuer.Delisted > 0) rules.Add(new("退市后达标盈利月份","Profitable months after delisting",f.Profitable(floor,12,_issuer.Delisted+1),6));
        return rules;
    }
    private long IssuerValuation(IssuerFinancials f)
    {
        long supportedCash = Math.Min(Math.Max(0,IssuerCash),Math.Max(IssuerTarget(IssuerYear,IssuerLiquidityTargets),f.Revenue/2));
        return Math.Max(IssuerShares/100, f.Revenue*3/4 + Math.Max(0,f.Profit)*5 + Math.Min(0,f.Profit) + supportedCash - IssuerDebt);
    }
    private int IssuerFair(IssuerFinancials f) => IssuerClampPrice(IssuerValuation(f)*100/Math.Max(1,IssuerShares));
    private bool IssuerDistressed(IssuerFinancials f)
    {
        long min = IssuerTarget(IssuerYear,IssuerLiquidityTargets), debt = IssuerDebt, cash = Math.Max(0,IssuerCash);
        return (cash < min/2 && debt > min) || debt - cash > Math.Max(min,f.Revenue);
    }
    private int IssuerNewShares => (int)Math.Min(int.MaxValue-(long)IssuerShares, (IssuerShares+2L)/3);
    private long IssuerFee => Math.Max(1,IssuerTarget(IssuerYear,IssuerLiquidityTargets)/20);
    private static long IssuerNet(int shares, int cents, int percent) => (long)shares * cents * percent / 10000;
    private long IssuerBuybackCost(int shares) => ((long)shares * IssuerPrice * 103 + 9999)/10000;
    private sealed record IssuerLimits(long Dividend, int Buyback, int Refinance, int IssuePrice);
    private IssuerLimits IssuerAllowances(IssuerFinancials f)
    {
        var report = _issuer.Reports.FirstOrDefault();
        int issuePrice = IssuerClampPrice(Math.Min(IssuerPrice,IssuerFair(f))*85L/100);
        int offset = IssuerMonth % 3;
        long profit = f.Sum(m => m.NormalProfit,offset,3);
        if (!_devMgr.IsListed || _issuer.WarningSince > 0 || IssuerDistressed(f) || report == null || BusinessDay-report.Day >= 100 || report.Profit <= 0 || profit <= 0)
            return new(0,0,0,issuePrice);
        long reserve = Math.Max(IssuerTarget(IssuerYear,IssuerLiquidityTargets), f.Sum(m => m.Cost,0,3));
        long surplus = Math.Max(0,IssuerCash - reserve - IssuerDebt);
        long dividend = report.Day <= Math.Max(_issuer.FirstListed,_issuer.DividendReport) ? 0 :
            Math.Min(Math.Min(surplus,profit*2/5), (IssuerPrice-1L)*IssuerShares/100);
        long buy = 0, issue = 0;
        if (BusinessDay-_issuer.LastBuyback >= 90 && BusinessDay-_issuer.LastFinancing >= 90) {
            long limit = Math.Min(IssuerPublicShares-(IssuerFounderShares+3L)/4, IssuerShares/20);
            buy = Math.Min(limit, Math.Min(surplus,profit/2)*10000/(IssuerPrice*103L));
        }
        long target = IssuerTarget(IssuerYear,IssuerProfitTargets);
        if (_issuer.Refinancings < 2 && BusinessDay-_issuer.LastFinancing >= 180 && BusinessDay-_issuer.LastBuyback >= 90 &&
            f.Profitable(Math.Max(1,target/36),3) >= 2 && f.Profit >= target) {
            long limit = Math.Min(2L*IssuerFounderShares/3-IssuerPublicShares, IssuerShares/10);
            long funds = Math.Min(f.Profit,Math.Max(0,f.Sum(m=>m.NormalProfit,0,6))*2);
            issue = Math.Min(int.MaxValue-(long)IssuerShares,Math.Min(limit, funds*10000/(issuePrice*96L)));
            if (issue <= 0 || IssuerNet((int)issue,issuePrice,96) <= 0) issue = 0;
        }
        return new(dividend,(int)Math.Max(0,buy),(int)issue,issuePrice);
    }
}
