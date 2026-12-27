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
        if (book.Version == 1) {
            if (book.Pending != Application.None) {
                int filed = Math.Max(1, book.PhaseEnd - (book.Pending == Application.Review ? 35 : 49));
                long audit = IssuerTarget(CalendarYearAt(_calendar.MonthOf(filed)), IssuerLiquidityTargets) / 20;
                book.Terms = new(IssuerBook.Size.Standard, Math.Max(1, IssuerShares), audit, true);
            }
            book.Version = 2;
        }
        if ((long)book.ControlShares + book.FounderShares + IssuerPrivateOutsideShares > IssuerShares)
            throw new JsonException("Invalid controlling shareholder position");
        _issuer = book;
        IssuerReconcile();
    }
    private void IssuerReconcile()
    {
        if (_devMgr == null) return;
        // StockMarket is restored first. Also recognize external listings (e.g. founder succession).
        if (_issuer.FirstListed == 0 && (_devMgr.IsListed || _devMgr.IPOProceeds > 0)) {
            _issuer.FirstListed = _issuer.LastFinancing = BusinessDay;
            _issuer.FounderShares = Math.Max(1, (int)(((IssuerShares - (long)IssuerPrivateOutsideShares) * 3 + 2) / 4));
            _issuer.Through = BusinessDay;
            _issuer.Terms = null;
            _issuer.Pending = Application.None;
            _issuer.PhaseEnd = _issuer.OfferCents = _issuer.Retry = 0;
            IssuerNotice("已接管原上市股本与行情。", "Existing share register and quote adopted.");
        }
        if (_issuer.FirstListed == 0) return;
        if (_devMgr.IsListed && IssuerPublicShares <= 0) {
            _devMgr.IsListed = false;
            _devMgr.SharePrice = 0;
            _companyListNeedRebuild = true;
            IssuerNotice("公众持股为零，已恢复退市状态。", "The public float is zero. The company has been returned to delisted status.");
        }
        if (!_devMgr.IsListed && _issuer.Delisted == 0) {
            _issuer.Delisted = BusinessDay;
            _issuer.WarningSince = _issuer.CureSince = 0;
            _issuer.Retry = BusinessDay + 365;
            _issuer.Through = BusinessDay;
        } else if (_devMgr.IsListed && _issuer.Delisted > 0) {
            _issuer.Delisted = _issuer.WarningSince = _issuer.CureSince = _issuer.Retry = _issuer.LossQuarters = _issuer.DistressedMonths = 0;
            _issuer.Terms = null;
            _issuer.Pending = Application.None;
            _issuer.PhaseEnd = _issuer.OfferCents = 0;
        }
    }
    private static readonly Lazy<double[]> InvestorExplorationLimits = new(() =>
        JsonSerializer.Deserialize<double[]>(FileAccess.GetFileAsString("res://scripts/world_economy/issuer_covenants.json")));

    private static IssuerCovenant InvestorCounterproposal(IssuerCovenant draft)
    {
        if (draft is not { Valid: true }) return null;
        double limit = InvestorExplorationLimits.Value[draft.MinimumRigor];
        return draft.ExplorationCap > limit ? draft with { ExplorationCap = limit } : draft;
    }
    private static string InvestorResponse(IssuerCovenant draft)
    {
        var response = InvestorCounterproposal(draft);
        if (response == null) return "";
        return response == draft ? Loc.Tr("world_economy.issuer.accepted") :
            Loc.TrF("world_economy.issuer.counter", response.ExplorationCap);
    }

    private bool IssuerApply(out string message, IssuerBook.Size size = IssuerBook.Size.Standard, decimal? publicPercent = null, IssuerCovenant covenant = null)
    {
        IssuerReconcile();
        if (_issuer.Delisted > 0) { size = IssuerBook.Size.Standard; publicPercent = null; covenant = null; }
        if (covenant is { Valid: false } || !Enum.IsDefined(size) || _devMgr.IsListed || _issuer.Pending != Application.None || IssuerShares <= 0 || (_issuer.FirstListed == 0 && IssuerIssueSize(IssuerShares, size, publicPercent) <= 0))
            return IssuerFail("当前无法申请上市。","The company cannot apply at this time.",out message);
        if (covenant != null && InvestorCounterproposal(covenant) != covenant) {
            message = InvestorResponse(covenant);
            return false;
        }
        var f = IssuerReadLedger();
        var unmet = IssuerRequirements(f).FirstOrDefault(r=>!r.Met);
        if (unmet != null) return IssuerFail(unmet.Zh+"未达标。", unmet.En+" requirement not met.",out message);
        if (HasIndustryCampaign && !PlayerCompanyListingReady(size, publicPercent)) {
            message = Loc.Tr("industry.company_finance.listing_requirements");
            return false;
        }
        long fee = IssuerFee;
        if (_issuer.FirstListed == 0 && IssuerIpoQuote(f, size, publicPercent).Net <= fee)
            return IssuerFail("预计到账不足以覆盖审计费。", "Estimated proceeds do not cover the audit fee.", out message);
        if (!_res.SpendMoney(fee, "buy_stock", null, "cashbook.tx.listing_audit")) return IssuerFail("现金不足以支付审计费。","Insufficient cash for the audit fee.",out message);
        _issuer.Terms = new(size, IssuerShares, fee, false, publicPercent, covenant);
        _issuer.Pending = Application.Review;
        _issuer.PhaseEnd = BusinessDay + F22ReviewDays(0);
        _issuer.Retry = 0;
        _issuer.Through = BusinessDay;
        IssuerNotice($"申请进入审核，已支付审计费 ¥{fee:N0}。", $"Application under review. Audit fee paid: ¥{fee:N0}.");
        message = ""; return true;
    }
    private void IssuerEndApplication(int wait,string zh,string en)
    {
        _issuer.Pending = Application.None;
        _issuer.Terms = null;
        _issuer.Retry = BusinessDay+wait;
        _issuer.PhaseEnd = _issuer.OfferCents = 0;
        IssuerNotice($"{zh} 可于第 {_issuer.Retry} 天再申请。", $"{en} Reapply from day {_issuer.Retry}.");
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
        var terms = _issuer.Terms;
        if (terms.BaseShares != IssuerShares) {
            IssuerEndApplication(90, "申请时的股本已变动，须重新定价。", "The share register changed. A new filing is required.");
            return;
        }
        if (HasIndustryCampaign && (!PlayerCompanyListingReady(terms.Size, terms.PublicPercent) || terms.Audit <= 0)) {
            string unmet = Loc.Tr("industry.company_finance.listing_requirements");
            IssuerEndApplication(90, unmet, unmet);
            return;
        }
        int fair = IssuerFair(f);
        var quote = IssuerIpoQuote(f, terms.Size, terms.PublicPercent);
        if (_issuer.Pending == Application.Review) {
            _issuer.OfferCents = first ? quote.Cents : fair;
            _issuer.Pending = Application.Offering;
            _issuer.PhaseEnd = BusinessDay + IssueOfferDays;
            if (first) IssuerNotice($"招股开始。{quote.Issued:N0} 股，每股 ¥{quote.Cents/100m:N2}，预计到账 ¥{quote.Net:N0}。",
                $"Offering opened for {quote.Issued:N0} shares at ¥{quote.Cents/100m:N2}. Estimated net ¥{quote.Net:N0}.");
            else IssuerNotice("重新挂牌进入公示期。使用原股本，募资为零。", "Relisting notice period opened. Existing shares only, zero proceeds.");
            return;
        }
        // V1 books promised a ceiling and could clear below it. New offers are firm.
        if (first && _issuer.OfferCents * 100L > fair * (terms.Legacy ? 125L : 100L)) {
            IssuerEndApplication(90, $"每股估值 ¥{fair/100m:N2} 无法支持招股价 ¥{_issuer.OfferCents/100m:N2}。",
                $"Fair value ¥{fair/100m:N2} no longer supports the offer at ¥{_issuer.OfferCents/100m:N2}.");
            return;
        }
        int initial = first ? quote.Cents : fair;
        if (first) {
            if (quote.Issued <= 0 || quote.Net <= 0) { IssuerEndApplication(90,"发行规模不足。","Offering too small to settle."); return; }
            _issuer.Charter = terms.Covenant;
            _issuer.FounderShares = IssuerFounderShares;
            _issuer.FirstListed = _issuer.LastFinancing = BusinessDay;
            _devMgr.SharesOutstanding = quote.Total;
            _devMgr.IPOProceeds = quote.Net;
            IssuerCreditCapital(quote.Net, "cashbook.tx.first_issue");
            IssuerDisclosePlacement(quote);
        } else IssuerNotice($"恢复挂牌，每股 ¥{fair/100m:N2}。原股本 {IssuerShares:N0} 股，零增发、零募资。",
            $"Relisted at ¥{fair/100m:N2}. All {IssuerShares:N0} existing shares retained. No new shares or proceeds.");
        _issuer.Terms = null;
        _issuer.Pending = Application.None;
        _issuer.PhaseEnd = _issuer.OfferCents = _issuer.Retry = _issuer.Delisted = 0;
        _issuer.WarningSince = _issuer.CureSince = _issuer.LossQuarters = _issuer.DistressedMonths = 0;
        _devMgr.IsListed = true;
        if (HasIndustryCampaign) TickGovernanceBoard();
        _devMgr.ExpectedProfit = f.Sum(m=>m.Profit,0,3);
        IssuerClose(initial,initial,initial,initial);
        _companyListNeedRebuild = true;
        if (first) ModAPI.FireHooks(ModAPI.GameHook.OnCompanyIPO);
    }
    private void IssuerAdvanceDay()
    {
        AdvanceStudioOfferings();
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
        bool monthly = BusinessDay == _calendar.Start(IssuerMonth) + 2 && IssuerMonth > 0;
        if (monthly && IssuerMonth%3 == 0) {
            if (f.Has(0,3)) IssuerPublish(f);
            else {
                _issuer.LossQuarters++;
                IssuerNotice("本季缺少月度账目，记为一次未达标披露。", "Monthly accounts incomplete. This quarter failed disclosure review.");
            }
        }
        IssuerRisk(f,monthly);
        if (_devMgr.IsListed && _issuer.CureSince == 0 && trading && (_issuer.Bars.Count == 0 || _issuer.Bars[^1].Day < BusinessDay)) IssuerTrade(f);
    }
    private static int? IssuerGrowth(long current, long previous) => previous == 0 ? null :
        (int)Math.Clamp(Math.Floor((current-previous)*10000d/Math.Abs(previous)+0.5),-100000,100000);
    private void IssuerPublish(IssuerFinancials f)
    {
        long revenue = f.Sum(m=>m.Revenue,0,3), profit = f.Sum(m=>m.Profit,0,3);
        int period = IssuerMonth-1, year = CalendarYearAt(period), quarter = period%12/3+1;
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
            if (monthly && _issuer.WarningSince > 0) {
                _issuer.WarningSince = _issuer.CureSince = 0;
                IssuerNotice("月度复核通过，解除限制，交易日正常报价。", "Monthly review passed. Restrictions lifted and trading resumes on market days.");
            }
            return;
        }
        string zh = debtRisk ? "流动性或债务风险" : "连续季度经营或披露未达标";
        string en = debtRisk ? "liquidity or debt distress" : "weak or missing quarterly reports";
        if (_issuer.WarningSince == 0) {
            _issuer.WarningSince = BusinessDay;
            IssuerNotice($"风险警示：{zh}。暂停股东资金操作，仍可交易。", $"Warning for {en}. Capital actions frozen. Trading continues.");
        }
        if (!monthly) return;
        if (_issuer.CureSince == 0) {
            if (_issuer.DistressedMonths >= 2 || _issuer.LossQuarters >= 3) {
                _issuer.CureSince = BusinessDay;
                IssuerNotice($"进入整改：{zh}。暂停交易，下次月度复核为第 {_calendar.Start(IssuerMonth + 1) + 2} 天。",
                    $"Remediation for {en}. Trading suspended. Next monthly review on day {_calendar.Start(IssuerMonth + 1) + 2}.");
            }
            return; // Give the issuer at least one full review interval to cure.
        }
        if ((_issuer.DistressedMonths >= 3 || _issuer.LossQuarters >= 4) && BusinessDay - _issuer.WarningSince >= 45) {
            _devMgr.IsListed = false; _devMgr.SharePrice = 0;
            _issuer.Delisted = BusinessDay; _issuer.Retry = BusinessDay + 365;
            _issuer.WarningSince = _issuer.CureSince = 0;
            _companyListNeedRebuild = true;
            IssuerQuoteChanged?.Invoke();
            IssuerNotice($"整改后仍有{zh}，终止挂牌。保留原股本，最早第 {_issuer.Retry} 天可申请重新挂牌。",
                $"Delisted after remediation for {en}. Shares retained. Earliest relisting application on day {_issuer.Retry}.");
        }
    }
    private event Action IssuerQuoteChanged;

    private void IssuerClose(int open,int high,int low,int close)
    {
        _devMgr.SharePrice = close/100f;
        _issuer.Bars.Add(new(BusinessDay,open,high,low,close));
        if (_issuer.Bars.Count>260) _issuer.Bars.RemoveAt(0);
        // Parent charts store month indexes. Update this month's latest trading close in place.
        StudioShares.RecordClose(_devMgr.PriceHistory, IssuerMonth, _devMgr.SharePrice);
        IssuerQuoteChanged?.Invoke();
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
    private void IssuerCreditCapital(long net, string reasonKey)
    {
        // Use the host cashbook and capital-flow classification without recognizing a sale.
        float revenue = _res.TotalRevenue;
        _res.EarnMoney(net, "ipo", null, reasonKey);
        _res.TotalRevenue = revenue;
    }
    private void IssuerDisclosePlacement(IssuerPlacement q)
    {
        IssuerNotice($"发行 {q.Issued:N0} 股 × ¥{q.Cents/100m:N2}。总募资 ¥{q.Gross:N0}，发行费用 ¥{q.Costs:N0}，到账 ¥{q.Net:N0}。创始人 {q.BeforePct:F1}% → {q.AfterPct:F1}%。",
            $"Issued {q.Issued:N0} shares at ¥{q.Cents/100m:N2}. Gross ¥{q.Gross:N0}, costs ¥{q.Costs:N0}, net ¥{q.Net:N0}. Founder {q.BeforePct:F1}% → {q.AfterPct:F1}%.");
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
            var quote = IssuerFollowOn((int)quantity, limits.IssuePrice);
            long proceeds = quote.Net;
            if (proceeds<=0) return IssuerFail("净募资不足一元。","Net proceeds are below one yuan.",out message);
            IssuerCreditCapital(proceeds, "cashbook.tx.followon_issue");
            _devMgr.SharesOutstanding = quote.Total;
            _devMgr.SharePrice=IssuerClampPrice((oldValue+proceeds)*100/IssuerShares)/100f;
            _issuer.Refinancings++; _issuer.LastFinancing=BusinessDay;
            IssuerDisclosePlacement(quote);
        } else {
            long cost=action==IssuerAction.Buyback ? IssuerBuybackCost((int)quantity) : quantity;
            if (!_res.SpendMoney(cost, action == IssuerAction.Buyback ? "buy_stock" : "dividend", null,
                action == IssuerAction.Buyback ? "cashbook.tx.share_buyback" : "cashbook.tx.dividend")) return IssuerFail("现金不足。","Insufficient cash.",out message);
            if (action==IssuerAction.Buyback) {
                _devMgr.SharesOutstanding-=(int)quantity; _issuer.LastBuyback=BusinessDay;
                _devMgr.SharePrice=IssuerClampPrice((oldValue-cost)*100/IssuerShares)/100f;
                IssuerNotice($"回购并注销 {quantity:N0} 股，支出 ¥{cost:N0}。",$"Bought back and retired {quantity:N0} shares for ¥{cost:N0}.");
            } else {
                _devMgr.SharePrice=IssuerClampPrice(IssuerPrice-Math.Floor(quantity*100d/IssuerShares+0.5))/100f;
                _issuer.DividendReport=_issuer.Reports.FirstOrDefault()?.Day ?? 0;
                CreditTalentDividends(quantity);
                long publicAmount=(long)((decimal)quantity*IssuerPublicShares/IssuerShares);
                IssuerNotice($"现金分红 ¥{quantity:N0}，其中公众股东 ¥{publicAmount:N0}。",$"Distributed ¥{quantity:N0}, including ¥{publicAmount:N0} to public shareholders.");
            }
        }
        StudioShares.RecordClose(_devMgr.PriceHistory, IssuerMonth, _devMgr.SharePrice);
        IssuerQuoteChanged?.Invoke();
        _companyListNeedRebuild=true;
        message=""; return true;
    }
}
