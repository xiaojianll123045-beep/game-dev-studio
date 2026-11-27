using System;
using System.Linq;
using System.Text.Json;
using Application = IssuerBook.Application;

public partial class GameManager
{
    private IssuerBook _issuer = new();
    private void IssuerNotice(string zh, string en)
    {
        _issuer.Notices.Insert(0,new(BusinessDay,zh,en));
        if (_issuer.Notices.Count > 40) _issuer.Notices.RemoveAt(40);
    }
    private bool IssuerFail(string zh, string en, out string message)
    {
        message = BusinessText(zh,en); return false;
    }
    private static void ValidateIssuer(string json) => IssuerBook.Read(json);
    private string IssuerSave()
    {
        IssuerReconcile();
        return JsonSerializer.Serialize(_issuer);
    }
    private void IssuerLoad(string json)
    {
        var book = IssuerBook.Read(json);
        if (book.Through > BusinessDay) throw new JsonException("Issuer date ahead of business calendar");
        _issuer = book;
        IssuerReconcile();
    }
    private void IssuerReconcile()
    {
        if (_devMgr == null) return;
        // StockMarket is restored first. Also recognize external listings (e.g. founder succession).
        if (_issuer.FirstListed == 0 && (_devMgr.IsListed || _devMgr.IPOProceeds > 0)) {
            _issuer.FirstListed = _issuer.LastFinancing = BusinessDay;
            _issuer.FounderShares = Math.Max(1,(int)((IssuerShares*3L+2)/4));
            _issuer.Through = BusinessDay;
            _issuer.Pending = Application.None;
            _issuer.PhaseEnd = _issuer.OfferCents = _issuer.Retry = 0;
            IssuerNotice("已接管原上市股本与行情。", "Existing share register and quote adopted.");
        }
        if (_issuer.FirstListed == 0) return;
        if (!_devMgr.IsListed && _issuer.Delisted == 0) {
            _issuer.Delisted = BusinessDay;
            _issuer.WarningSince = 0;
            _issuer.Retry = BusinessDay + 365;
            _issuer.Through = BusinessDay;
        } else if (_devMgr.IsListed && _issuer.Delisted > 0) {
            _issuer.Delisted = _issuer.WarningSince = _issuer.Retry = _issuer.LossQuarters = _issuer.DistressedMonths = 0;
            _issuer.Pending = Application.None;
            _issuer.PhaseEnd = _issuer.OfferCents = 0;
        }
    }
    private bool IssuerApply(out string message)
    {
        IssuerReconcile();
        if (_devMgr.IsListed || _issuer.Pending != Application.None || IssuerShares <= 0 || (_issuer.FirstListed == 0 && IssuerNewShares <= 0))
            return IssuerFail("当前无法申请上市。","The company cannot apply at this time.",out message);
        var unmet = IssuerRequirements(IssuerReadLedger()).FirstOrDefault(r=>!r.Met);
        if (unmet != null) return IssuerFail(unmet.Zh+"未达标。", unmet.En+" requirement not met.",out message);
        long fee = IssuerFee;
        if (!_res.SpendMoney(fee,"buy_stock")) return IssuerFail("现金不足以支付审计费。","Insufficient cash for the audit fee.",out message);
        _issuer.Pending = Application.Review;
        _issuer.PhaseEnd = BusinessDay+35;
        _issuer.Retry = 0;
        _issuer.Through = BusinessDay;
        IssuerNotice($"申请进入审核，已支付审计费 ¥{fee:N0}。", $"Application under review. Audit fee paid: ¥{fee:N0}.");
        message = ""; return true;
    }
    private void IssuerEndApplication(int wait,string zh,string en)
    {
        _issuer.Pending = Application.None;
        _issuer.Retry = BusinessDay+wait;
        _issuer.PhaseEnd = _issuer.OfferCents = 0;
        IssuerNotice(zh,en);
    }
    private bool IssuerCancel(out string message)
    {
        IssuerReconcile();
        if (_issuer.Pending == Application.None || _devMgr.IsListed) return IssuerFail("没有待撤回的申请。","No pending application.",out message);
        IssuerEndApplication(30,"申请已撤回，审计费不退。","Application withdrawn. The audit fee is nonrefundable.");
        message = ""; return true;
    }
    private void IssuerReview(IssuerFinancials f)
    {
        var rule = IssuerRequirements(f).FirstOrDefault(x => !x.Met);
        if (rule != null) { IssuerEndApplication(90,"申请失败："+rule.Zh,"Application failed: "+rule.En); return; }
        bool first = _issuer.FirstListed == 0;
        int fair = IssuerFair(f);
        if (_issuer.Pending == Application.Review) {
            _issuer.Pending = Application.Offering; _issuer.PhaseEnd = BusinessDay+14;
            _issuer.OfferCents = IssuerClampPrice(fair*90L/100);
            IssuerNotice(first ? "审核通过，进入招股期。" : "恢复上市审核通过，进入公示期。", first ? "Review passed. Offering opened." : "Relisting review passed. Notice period opened.");
            return;
        }
        if (first && _issuer.OfferCents*100L > fair*125L) {
            IssuerEndApplication(90,"估值回落，招股失败。","Offering failed after a decline in fair value."); return;
        }
        int initial = first ? Math.Min(fair,_issuer.OfferCents) : fair;
        if (first) {
            int issued = IssuerNewShares;
            long proceeds = IssuerNet(issued,initial,95);
            if (issued <= 0 || proceeds <= 0) { IssuerEndApplication(90,"发行规模不足。","Offering too small to settle."); return; }
            _issuer.FounderShares = IssuerShares;
            _issuer.FirstListed = _issuer.LastFinancing = BusinessDay;
            _devMgr.SharesOutstanding += issued;
            _devMgr.IPOProceeds = proceeds;
            _res.EarnMoney(proceeds,"ipo");
            IssuerNotice($"挂牌，发行 {issued:N0} 股，净募资 ¥{proceeds:N0}。", $"Listed. Issued {issued:N0} shares for net proceeds of ¥{proceeds:N0}.");
        } else IssuerNotice("恢复挂牌，沿用原股本。","Relisted with the existing share register.");
        _issuer.Pending = Application.None;
        _issuer.PhaseEnd = _issuer.OfferCents = _issuer.Retry = _issuer.Delisted = 0;
        _issuer.WarningSince = _issuer.LossQuarters = _issuer.DistressedMonths = 0;
        _devMgr.IsListed = true;
        _devMgr.ExpectedProfit = f.Sum(m=>m.Profit,0,3);
        IssuerClose(initial,initial,initial,initial);
        _companyListNeedRebuild = true;
        if (first) ModAPI.FireHooks(ModAPI.GameHook.OnCompanyIPO);
    }
    private void IssuerAdvanceDay()
    {
        IssuerReconcile();
        if (_issuer.Through >= BusinessDay) return;
        _issuer.Through = BusinessDay;
        bool trading = ExchangeModel.Weekday(BusinessDay);
        bool due = _issuer.Pending != Application.None && BusinessDay >= _issuer.PhaseEnd && (_issuer.Pending == Application.Review || trading);
        if (!due && !_devMgr.IsListed) return;
        var f = IssuerReadLedger();
        if (due) IssuerReview(f);
        if (!_devMgr.IsListed) return;
        // Day 1 can precede the parent month-end ProfitLogging phase. Day 2 sees its final row.
        bool monthly = (BusinessDay-1)%BusinessDaysPerMonth == 1 && IssuerMonth > 0;
        if (monthly && IssuerMonth%3 == 0 && f.Has(0,3)) IssuerPublish(f);
        IssuerRisk(f,monthly);
        if (_devMgr.IsListed && trading && (_issuer.Bars.Count == 0 || _issuer.Bars[^1].Day < BusinessDay)) IssuerTrade(f);
    }
    private static int? IssuerGrowth(long current, long previous) => previous == 0 ? null :
        (int)Math.Clamp(Math.Floor((current-previous)*10000d/Math.Abs(previous)+0.5),-100000,100000);
    private void IssuerPublish(IssuerFinancials f)
    {
        long revenue = f.Sum(m=>m.Revenue,0,3), profit = f.Sum(m=>m.Profit,0,3);
        int period = IssuerMonth-1, year = IssuerEpoch+period/12, quarter = period%12/3+1;
        var r = new IssuerBook.Report(BusinessDay,year,quarter,revenue,profit,IssuerCash,IssuerDebt,
            f.Has(3,3) ? IssuerGrowth(profit,f.Sum(m=>m.Profit,3,3)) : null,
            f.Has(12,3) ? IssuerGrowth(profit,f.Sum(m=>m.Profit,12,3)) : null);
        _issuer.Reports.Insert(0,r);
        if (_issuer.Reports.Count>20) _issuer.Reports.RemoveAt(20);
        bool weak = f.Sum(m=>m.NormalProfit,0,3) < 0 || revenue < IssuerTarget(IssuerYear,IssuerRevenueTargets)/32;
        _issuer.LossQuarters = weak ? _issuer.LossQuarters+1 : 0;
        _devMgr.ExpectedProfit = _devMgr.ExpectedProfit*0.6f+profit*0.4f;
        IssuerNotice($"{year} 年第 {quarter} 季度财报披露，经营利润 ¥{profit:N0}。", $"{year} Q{quarter} report published. Operating profit ¥{profit:N0}.");
    }
    private void IssuerRisk(IssuerFinancials f,bool monthly)
    {
        bool debtRisk = IssuerDistressed(f);
        if (monthly) _issuer.DistressedMonths = debtRisk ? _issuer.DistressedMonths+1 : 0;
        if (!debtRisk && _issuer.LossQuarters < 2) {
            if (monthly && _issuer.WarningSince > 0) { _issuer.WarningSince = 0; IssuerNotice("财务状况改善，解除警示。","Financial recovery. Warning lifted."); }
            return;
        }
        if (_issuer.WarningSince == 0) {
            _issuer.WarningSince = BusinessDay;
            IssuerNotice(debtRisk ? "触发现金或债务风险警示。" : "连续两个季度经营疲弱，触发警示。",
                debtRisk ? "Warning issued for liquidity or debt distress." : "Warning issued after two weak quarters.");
        }
        if ((_issuer.DistressedMonths>=3 || _issuer.LossQuarters>=4) && BusinessDay-_issuer.WarningSince>=45) {
            _devMgr.IsListed = false; _devMgr.SharePrice = 0;
            _issuer.Delisted = BusinessDay; _issuer.Retry = BusinessDay+365; _issuer.WarningSince = 0;
            _companyListNeedRebuild = true;
            IssuerNotice("持续风险导致退市。满一年并恢复盈利后可申请重新挂牌。","Delisted for persistent distress. Relisting requires a year and a return to profitable operations.");
        }
    }
    private void IssuerClose(int open,int high,int low,int close)
    {
        _devMgr.SharePrice = close/100f;
        _issuer.Bars.Add(new(BusinessDay,open,high,low,close));
        if (_issuer.Bars.Count>260) _issuer.Bars.RemoveAt(0);
        // Parent charts store month indexes. Update this month's latest trading close in place.
        var history = _devMgr.PriceHistory;
        if (history.Count>0 && history[^1].month==IssuerMonth) history[^1]=(IssuerMonth,_devMgr.SharePrice);
        else history.Add((IssuerMonth,_devMgr.SharePrice));
        if (history.Count>36) history.RemoveRange(0,history.Count-36);
    }
    private void IssuerTrade(IssuerFinancials f)
    {
        int price = IssuerPrice, target = IssuerFair(f);
        var r = _issuer.Reports.FirstOrDefault();
        if (r != null) {
            int momentum = Math.Clamp((r.Qoq??0)/5,-1000,1000)+Math.Clamp((r.Yoy??0)/5,-1600,1600);
            target = IssuerClampPrice(target*(10000L+momentum)/10000);
        }
        bool warning = _issuer.WarningSince>0;
        if (warning) target=IssuerClampPrice(target*65L/100);
        int band=Math.Max(1,price/(warning?20:10)), low=IssuerClampPrice(price-band), high=IssuerClampPrice(price+band);
        int noise=(unchecked(BusinessDay*79+IssuerYear*11)&63)-32;
        double pull=Math.Clamp((target-price)*0.13,-price*0.025,price*0.025);
        int step=(int)Math.Floor(pull+price*(noise/12000d)+0.5);
        if (step==0 && Math.Abs(target-price)>=2) step=Math.Sign(target-price);
        int close=Math.Clamp(IssuerClampPrice(price+step),low,high), range=Math.Max(1,price/150);
        IssuerClose(price, Math.Min(high,Math.Max(price,close)+(noise>0?range:range/2)),
            Math.Max(low,Math.Min(price,close)-(noise<0?range:range/2)),close);
    }
    private enum IssuerAction { Dividend, Buyback, Refinance }
    private bool IssuerExecute(IssuerAction action,long quantity,out string message)
    {
        IssuerReconcile();
        var limits=IssuerAllowances(IssuerReadLedger());
        long max=action switch { IssuerAction.Dividend=>limits.Dividend, IssuerAction.Buyback=>limits.Buyback, IssuerAction.Refinance=>limits.Refinance, _=>0 };
        if (quantity<=0 || quantity>max) return IssuerFail("超出当前额度，请核对最新财报、储备与冷静期。","Outside the current allowance. Check the report, reserves and cooldowns.",out message);
        long oldValue=(long)IssuerPrice*IssuerShares/100;
        if (action==IssuerAction.Refinance) {
            long proceeds=IssuerNet((int)quantity,limits.IssuePrice,96);
            if (proceeds<=0) return IssuerFail("净募资不足一元。","Net proceeds are below one yuan.",out message);
            _res.EarnMoney(proceeds,"ipo"); _devMgr.SharesOutstanding+=(int)quantity;
            _devMgr.SharePrice=IssuerClampPrice((oldValue+proceeds)*100/IssuerShares)/100f;
            _issuer.Refinancings++; _issuer.LastFinancing=BusinessDay;
            IssuerNotice($"增发 {quantity:N0} 股，净募资 ¥{proceeds:N0}。",$"Issued {quantity:N0} shares for net proceeds of ¥{proceeds:N0}.");
        } else {
            long cost=action==IssuerAction.Buyback ? IssuerBuybackCost((int)quantity) : quantity;
            if (!_res.SpendMoney(cost, action==IssuerAction.Buyback ? "buy_stock" : "dividend")) return IssuerFail("现金不足。","Insufficient cash.",out message);
            if (action==IssuerAction.Buyback) {
                _devMgr.SharesOutstanding-=(int)quantity; _issuer.LastBuyback=BusinessDay;
                _devMgr.SharePrice=IssuerClampPrice((oldValue-cost)*100/IssuerShares)/100f;
                IssuerNotice($"回购并注销 {quantity:N0} 股，支出 ¥{cost:N0}。",$"Bought back and retired {quantity:N0} shares for ¥{cost:N0}.");
            } else {
                _devMgr.SharePrice=IssuerClampPrice(IssuerPrice-Math.Floor(quantity*100d/IssuerShares+0.5))/100f;
                _issuer.DividendReport=_issuer.Reports[0].Day;
                long publicAmount=(long)((decimal)quantity*IssuerPublicShares/IssuerShares);
                IssuerNotice($"现金分红 ¥{quantity:N0}，其中公众股东 ¥{publicAmount:N0}。",$"Distributed ¥{quantity:N0}, including ¥{publicAmount:N0} to public shareholders.");
            }
        }
        _companyListNeedRebuild=true;
        message=""; return true;
    }
}
