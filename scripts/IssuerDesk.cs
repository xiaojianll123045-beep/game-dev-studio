using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Application = IssuerBook.Application;

public partial class GameManager
{
    private string IssuerStatusText() => _devMgr.IsListed
        ? (_issuer.CureSince > 0 ? BusinessText("停牌整改", "Suspended for remediation") :
           _issuer.WarningSince > 0 ? BusinessText("风险警示", "Risk warning") : BusinessText("已上市", "Listed"))
        : _issuer.Pending switch {
            Application.Review => BusinessText("审核中", "Under review"),
            Application.Offering when _issuer.Delisted > 0 => BusinessText("重新挂牌公示中", "Relisting notice period"),
            Application.Offering => BusinessText("招股中", "Offering"),
            _ => _issuer.Delisted > 0 ? BusinessText("已退市", "Delisted") : BusinessText("未上市", "Private") };

    private static string IssuerPlacementText(IssuerPlacement q) => BusinessText(
        $"新发 {q.Issued:N0} 股 × ¥{q.Cents/100m:N2}   总募资 ¥{q.Gross:N0}\n发行费用（{q.FeePercent}%）¥{q.Costs:N0}   到账 ¥{q.Net:N0}\n发行后 {q.Total:N0} 股   创始人 {q.BeforePct:F1}% → {q.AfterPct:F1}%",
        Loc.InlineFormat($"{q.Issued:N0} new shares × ¥{q.Cents/100m:N2}   Gross ¥{q.Gross:N0}\nIssue costs ({q.FeePercent}%) ¥{q.Costs:N0}   Net proceeds ¥{q.Net:N0}\n{q.Total:N0} shares after issue   Founder {q.BeforePct:F1}% → {q.AfterPct:F1}%"));

    private string IssuerFilingText(IssuerFinancials f, IssuerBook.Size size, decimal publicPercent)
    {
        long audit = _issuer.Terms?.Audit ?? IssuerFee;
        string auditText = _issuer.Pending == Application.None ? BusinessText($"申请时支付审计费 ¥{audit:N0}，撤回或失败均不退。",
            Loc.InlineFormat($"Audit fee ¥{audit:N0} due on filing, retained on withdrawal or failure.")) : BusinessText($"已支付审计费 ¥{audit:N0}。", Loc.InlineFormat($"Audit fee of ¥{audit:N0} already paid."));
        if (_issuer.Delisted > 0 && IssuerPublicShares <= 0)
            return BusinessText("重新挂牌要求原股本中有可流通的公众股。当前公众持股为零，无法申请。",
                "Relisting requires publicly held shares that can resume trading. The current public float is zero.");
        if (_issuer.Delisted > 0) return BusinessText($"退市满 365 天，且退市后近十二月至少 6 个月盈利达标，方可申请。按原股本 {IssuerShares:N0} 股恢复交易。零增发、零募资，创始人持股比例不变。复牌价按结算时估值确定。",
            Loc.InlineFormat($"Apply after 365 days and six qualifying post-delisting months in the trailing year. Resume trading on {IssuerShares:N0} existing shares. Zero issuance or proceeds. Founder ownership stays fixed. The reopening price uses fair value at settlement.")) + "\n" + auditText;
        var q = IssuerIpoQuote(f, size, publicPercent);
        string pricing;
        if (_issuer.Terms?.Legacy == true)
            pricing = BusinessText("原申请沿用限额现金估值和 10% 折让条款，以招股价为上限，估值下跌可调低成交价。", "Legacy valuation caps eligible cash and uses a 10% discount and an offer ceiling. A lower fair value can reduce the settlement price.");
        else if (_issuer.Pending == Application.Offering)
            pricing = BusinessText("发行价与股数已锁定。结算时若估值低于发行价，招股失败。", "Price and size are locked. The offer fails if fair value falls below the offer price at settlement.");
        else {
            decimal? percentage = _issuer.Terms == null ? publicPercent : _issuer.Terms.PublicPercent;
            var discountSize = percentage == null ? _issuer.Terms?.Size ?? size : percentage <= 100m / 6 ? IssuerBook.Size.Compact :
                percentage >= 100m / 3 ? IssuerBook.Size.Broad : IssuerBook.Size.Standard;
            int discount = IssuerDiscount(f, discountSize, IssuerDebt);
            pricing = BusinessText($"预计定价 · 折让 {discount}%。发行规模越大、盈利月份越少或债务越高，折让越大。审核通过时定价。",
                Loc.InlineFormat($"Indicative price · {discount}% discount. Larger issues, fewer profitable months and higher debt widen the discount. Price locks on approval."));
        }
        return pricing + "\n" + BusinessText($"发行前估值 ¥{IssuerFair(f)/100m:N2}/股（经常性营收、利润、现金，扣除债务）", Loc.InlineFormat($"Pre-money value ¥{IssuerFair(f)/100m:N2}/share from normalized sales, earnings and cash, less debt")) + "\n" +
            IssuerPlacementText(q) + "\n" + auditText + " " + BusinessText($"含审计费的全程现金增量 ¥{q.Net-audit:N0}。", Loc.InlineFormat($"Cash raised after audit ¥{q.Net-audit:N0}."));
    }
    private string IssuerSupervisionText(IssuerFinancials f)
    {
        long min = IssuerTarget(IssuerYear, IssuerLiquidityTargets), netDebtLimit = Math.Max(min, f.Revenue);
        int nextReview = _calendar.Start(IssuerMonth) + 2;
        if (nextReview <= BusinessDay || IssuerMonth == 0) nextReview = _calendar.Start(IssuerMonth + 1) + 2;
        string review = _devMgr.IsListed ? BusinessText($"月度复核 · 第 {nextReview} 天\n偿债风险连续 {_issuer.DistressedMonths} 月，季度经营或披露连续 {_issuer.LossQuarters} 季未达标。",
            Loc.InlineFormat($"Monthly review · day {nextReview}\nConsecutive distressed months {_issuer.DistressedMonths}. Weak or missing quarters {_issuer.LossQuarters}.")) : BusinessText("挂牌后的持续上市规则", "Continuing requirements once listed");
        return review + "\n" + BusinessText(
            $"现金为负，或现金低于 ¥{min/2:N0} 且债务超过 ¥{min:N0}，或净债务超过 ¥{netDebtLimit:N0}，触发偿债风险。季报缺失、季度经常性亏损或营收低于 ¥{IssuerTarget(IssuerYear,IssuerRevenueTargets)/32:N0}，该季未达标。\n警示 · 出现偿债风险或连续 2 季未达标，冻结增发。\n整改 · 连续 2 次月度偿债复核或连续 3 季未达标，暂停交易。\n退市 · 整改后再次复核，连续 3 次月度偿债复核或连续 4 季未达标，且警示已满 45 天。\n恢复 · 月度复核时偿债风险消除且连续未达标少于 2 季，即可解除限制。",
            Loc.InlineFormat($"Debt distress follows negative cash, cash below ¥{min/2:N0} with debt above ¥{min:N0}, or net debt above ¥{netDebtLimit:N0}. A missing report, normalized quarterly loss or revenue below ¥{IssuerTarget(IssuerYear,IssuerRevenueTargets)/32:N0} fails a quarter.\nWarning · Debt distress or 2 failed quarters freezes follow-on issuance.\nRemediation · 2 distressed monthly reviews or 3 failed quarters suspends trading.\nDelisting · A further review finds 3 distressed months or 4 failed quarters after at least 45 days on warning.\nRecovery · Restrictions lift at monthly review once debt distress clears and the failed-quarter streak is below 2."));
    }
    private void ShowIssuerDesk()
    {
        IssuerReconcile();
        var page = BusinessPage("上市与股东事务", "Listing & shareholders", BusinessSection.Exchange);
        AddWindowGuide(page, "listing");
        var summary = BusinessLabel(page,"", "");
        var feedback = BusinessLabel(page,"", ""); feedback.Visible = false;
        Action refresh = null;
        void Finish(bool ok,string error) {
            feedback.Visible = true;
            feedback.Text = ok ? BusinessText(_issuer.Notices[0].Zh,_issuer.Notices[0].En) : error;
            refresh();
        }
        var sections = new[] { new VBoxContainer(), new VBoxContainer(), new VBoxContainer(), new VBoxContainer(), new VBoxContainer() };
        XSelect(page, new[]{BusinessText("发行与股东决策","Capital decisions"), BusinessText("准入与持续上市规则","Eligibility & supervision"),
            BusinessText("发行人公告","Issuer notices"), BusinessText("季度财报","Quarterly reports"), BusinessText("历史行情","Price history")}, 0,
            index => { for (int i=0;i<sections.Length;i++) sections[i].Visible=i==index; });
        for (int i=0;i<sections.Length;i++) { page.AddChild(sections[i]); sections[i].Visible=i==0; }
        var decisions = sections[0];
        var filing = new VBoxContainer(); decisions.AddChild(filing);
        var size = _issuer.Terms?.Size ?? IssuerBook.Size.Standard;
        var picker = new SpinBox { MinValue = .1, MaxValue = 99.9, Step = .1, Value = (double)(_issuer.Terms?.PublicPercent ?? 25),
            Suffix = "%", TooltipText = BusinessText("公众股", "Public float") };
        picker.ValueChanged += _ => refresh();
        filing.AddChild(picker);
        var covenantControls = new HBoxContainer();
        filing.AddChild(covenantControls);
        var minimumRigor = new OptionButton();
        minimumRigor.AddItem(BusinessText("低", "Low"));
        minimumRigor.AddItem(BusinessText("中", "Medium"));
        minimumRigor.AddItem(BusinessText("高", "High"));
        minimumRigor.Select(_issuer.Terms?.Covenant?.MinimumRigor ?? 1);
        var explorationCap = new SpinBox { MinValue = 0, MaxValue = 30, Step = .1,
            Value = (_issuer.Terms?.Covenant?.ExplorationCap ?? EmpireExploration.BoardCap) * 100, Suffix = "%" };
        covenantControls.AddChild(WorkspaceUi.Text(BusinessText("交付纪律", "Execution rigor")));
        covenantControls.AddChild(minimumRigor);
        covenantControls.AddChild(WorkspaceUi.Text(BusinessText("探索配额", "Exploration quota")));
        covenantControls.AddChild(explorationCap);
        var terms = BusinessLabel(filing,"", "");
        IssuerCovenant DraftCovenant() => new(minimumRigor.Selected, explorationCap.Value / 100);
        minimumRigor.ItemSelected += _ => refresh?.Invoke();
        explorationCap.ValueChanged += _ => refresh?.Invoke();
        var apply = BusinessButton(filing,"","", () => { bool ok = IssuerApply(out var e,size,(decimal)picker.Value,DraftCovenant()); Finish(ok,e); });
        var cancel = BusinessButton(filing,"撤回申请（审计费不退）","Withdraw application (forfeit audit fee)", () => { bool ok = IssuerCancel(out var e); Finish(ok,e); });
        var actions = new VBoxContainer(); decisions.AddChild(actions);
        var instructions = BusinessLabel(actions,"", "");
        var entries = new List<(IssuerAction Action, LineEdit Input, Label Quote, Button Submit)>();
        foreach (var (act,zh,en,unitZh,unitEn) in new[]{
            (IssuerAction.Dividend,"现金分红","Cash dividend","分红总额（元）","Total distribution (yuan)"),
            (IssuerAction.Buyback,"回购并注销","Buy back and retire","回购股数","Shares to retire"),
            (IssuerAction.Refinance,"增发融资","Issue new shares","增发股数","Shares to issue") }) {
            var quote = BusinessLabel(actions,"", "");
            var input = new LineEdit { PlaceholderText = BusinessText(unitZh,unitEn), MaxLength = 16 };
            StyleBusinessInput(input); actions.AddChild(input);
            var submit = BusinessButton(actions,zh,en, () => {
                long.TryParse(input.Text,out long n);
                bool ok = IssuerExecute(act,n,out var error); Finish(ok,error);
            });
            entries.Add((act,input,quote,submit));
            input.TextChanged += _ => refresh?.Invoke();
        }
        BusinessLabel(sections[1],"本交易所采用游戏内经营指标和复核周期。","This exchange uses in-game financial benchmarks and review periods.");
        var rules=BusinessLabel(sections[1],"", "");
        int reportPage=0, pricePage=0, noticePage=0;
        Label Paged(VBoxContainer section, Action<int> step) {
            var label = BusinessLabel(section,"", "");
            var row=new HBoxContainer(); section.AddChild(row);
            foreach (int direction in new[]{-1,1}) {
                var slot = new VBoxContainer(); row.AddChild(slot);
                BusinessButton(slot,direction<0?"上页":"下页",direction<0?"Previous":"Next",()=>{ step(direction); refresh(); });
            }
            return label;
        }
        var news=Paged(sections[2],i=>noticePage+=i); var reports=Paged(sections[3],i=>reportPage+=i); var bars=Paged(sections[4],i=>pricePage+=i);
        static string Growth(int? bps) => bps.HasValue ? (bps.Value/100d).ToString("+0.00;-0.00;0.00")+"%" : "—";
        static string Rows<T>(IEnumerable<T> sequence,int count,ref int pageNumber,Func<T,string> render,string title) {
            int pages=Math.Max(1,(count+4)/5); pageNumber=Math.Clamp(pageNumber,0,pages-1);
            return title+$"   {pageNumber+1}/{pages}\n"+(count==0 ? BusinessText("暂无记录","No entries yet") : string.Join("\n",sequence.Skip(pageNumber*5).Take(5).Select(render)));
        }
        void Update() {
            var f=IssuerReadLedger(); var requirements=IssuerRequirements(f); var caps=IssuerAllowances(f);
            bool listed=_devMgr.IsListed, pending=_issuer.Pending!=Application.None;
            double founderPct=IssuerFounderShares*100d/Math.Max(1,IssuerShares);
            summary.Text = IssuerStatusText() + "   ·   " + BusinessText($"现金 ¥{IssuerCash:N0}   债务 ¥{IssuerDebt:N0}",Loc.InlineFormat($"Cash ¥{IssuerCash:N0}   Debt ¥{IssuerDebt:N0}")) + "\n" +
                BusinessText($"总股本 {IssuerShares:N0}   创始人 {founderPct:F1}%   公众 {IssuerPublicShares:N0} 股",Loc.InlineFormat($"Shares {IssuerShares:N0}   Founder {founderPct:F1}%   Public float {IssuerPublicShares:N0}"));
            if (listed) summary.Text += "\n"+BusinessText($"最近报价 ¥{IssuerPrice/100m:N2}   市值 ¥{(long)IssuerPrice*IssuerShares/100m:N0}", Loc.InlineFormat($"Last quote ¥{IssuerPrice/100m:N2}   Market cap ¥{(long)IssuerPrice*IssuerShares/100m:N0}"));
            if (_issuer.WarningSince>0) summary.Text += "\n"+BusinessText($"第 {_issuer.WarningSince} 天起警示。偿债风险连续 {_issuer.DistressedMonths} 月，经营或披露连续 {_issuer.LossQuarters} 季未达标。",Loc.InlineFormat($"Warning since day {_issuer.WarningSince}. Distressed months {_issuer.DistressedMonths}. Failed quarters {_issuer.LossQuarters}."));
            if (pending) summary.Text += "\n"+(_issuer.Pending==Application.Review ? BusinessText($"第 {_issuer.PhaseEnd} 天复核资格。",Loc.InlineFormat($"Eligibility reviewed on day {_issuer.PhaseEnd}.")) :
                BusinessText($"第 {_issuer.PhaseEnd} 天起首个交易日复核并结算。",Loc.InlineFormat($"Final review and settlement on the first trading day on or after day {_issuer.PhaseEnd}.")));
            filing.Visible=!listed; actions.Visible=listed;
            if (!listed) {
                picker.Visible=_issuer.Delisted==0 && !pending;
                covenantControls.Visible=picker.Visible;
                apply.Visible=!pending; cancel.Visible=pending;
                var unmet=requirements.FirstOrDefault(r=>!r.Met);
                bool viable=_issuer.Delisted>0 || IssuerIpoQuote(f,size,(decimal)picker.Value).Net>IssuerFee;
                terms.Text=IssuerFilingText(f,size,(decimal)picker.Value);
                if (!pending) {
                    terms.Text += "\n"+BusinessText("审核 35 天，再公示 14 天。撤回后等 30 天，失败后等 90 天。","Review takes 35 days, then 14 days of notice. Withdrawal starts a 30-day cooldown, failure 90 days.");
                    if (_issuer.Retry>BusinessDay) terms.Text+="\n"+BusinessText($"最早申请日 · 第 {_issuer.Retry} 天",Loc.InlineFormat($"Earliest application · day {_issuer.Retry}"));
                    if (unmet!=null) terms.Text+="\n"+BusinessText($"待达标 · {unmet.Zh}（当前 {unmet.Current:N0}，要求 {(unmet.Maximum?"≤":"≥")} {unmet.Target:N0}）",Loc.InlineFormat($"Pending · {unmet.En} ({unmet.Current:N0}, needs {(unmet.Maximum?"≤":"≥")} {unmet.Target:N0})"));
                    else if (!viable) terms.Text+="\n"+BusinessText("预计到账不足以覆盖审计费。","Estimated proceeds do not cover the audit fee.");
                }
                var draft = DraftCovenant();
                if (_issuer.Delisted == 0 && _issuer.Pending == IssuerBook.Application.None)
                    terms.Text += "\n" + InvestorResponse(draft);
                covenantControls.Visible = _issuer.Delisted == 0 && _issuer.Pending == IssuerBook.Application.None;
                apply.Disabled=unmet!=null || !viable || _issuer.Delisted == 0 && InvestorCounterproposal(draft) != draft;
                apply.Text=_issuer.Delisted>0 ? BusinessText("支付审计费并申请重新挂牌","Pay audit fee and apply for relisting") : BusinessText("支付审计费并申请 IPO","Pay audit fee and file for IPO");
            }
            if (CapitalControlled) summary.Text += "\n" + CapitalControlText();
            rules.Text = (listed ? "" : string.Join("\n",requirements.Select(r=>(r.Met?"✓ ":"○ ")+BusinessText(r.Zh,r.En)+$"   {r.Current:N0} / "+(r.Maximum?"≤ ":"≥ ")+r.Target.ToString("N0")))+"\n\n") + IssuerSupervisionText(f);
            if (listed) instructions.Text = Loc.TrF("issuer.payout_basis", caps.DistributableProfit, caps.SolvencyCash);
            foreach (var e in entries) {
                long max=e.Action switch { IssuerAction.Dividend=>caps.Dividend, IssuerAction.Buyback=>caps.Buyback, _=>caps.Refinance };
                bool valid=long.TryParse(e.Input.Text,out long n) && n>0 && n<=max;
                if (valid && e.Action == IssuerAction.Refinance) valid = IssuerFollowOn((int)n,caps.IssuePrice).Net > 0;
                e.Submit.Disabled=!valid;
                e.Quote.Text=e.Action switch {
                    IssuerAction.Dividend=>Loc.TrF("issuer.dividend_limit", max),
                    IssuerAction.Buyback=>Loc.TrF("issuer.buyback_limit", max),
                    _=>Loc.TrF("issuer.issue_limit", max, caps.IssuePrice / 100m) };
                if (e.Action == IssuerAction.Refinance)
                    e.Quote.Text += "\n" + (caps.IssueReason.Length > 0 ? caps.IssueReason : Loc.Tr("issuer.issue_basis"));
                if (valid) e.Quote.Text += "\n"+(e.Action switch {
                    IssuerAction.Refinance=>IssuerPlacementText(IssuerFollowOn((int)n,caps.IssuePrice)),
                    IssuerAction.Buyback=>BusinessText($"支出 ¥{IssuerBuybackCost((int)n):N0}，注销后创始人 {100m*IssuerFounderShares/(IssuerShares-n):F1}%",Loc.InlineFormat($"Cash cost ¥{IssuerBuybackCost((int)n):N0}, founder after retirement {100m*IssuerFounderShares/(IssuerShares-n):F1}%")),
                    _=>BusinessText($"支出 ¥{n:N0}，其中公众股东 ¥{(long)((decimal)n*IssuerPublicShares/IssuerShares):N0}",Loc.InlineFormat($"Cash cost ¥{n:N0}, of which ¥{(long)((decimal)n*IssuerPublicShares/IssuerShares):N0} to public holders")) });
            }
            reports.Text=Rows(_issuer.Reports,_issuer.Reports.Count,ref reportPage,r=>$"{r.Year} Q{r.Quarter}   "+BusinessText($"营收 ¥{r.Revenue:N0}   利润 ¥{r.Profit:N0}   环比 {Growth(r.Qoq)}   同比 {Growth(r.Yoy)}   现金 ¥{r.Cash:N0}   债务 ¥{r.Debt:N0}",
                Loc.InlineFormat($"Revenue ¥{r.Revenue:N0}   Profit ¥{r.Profit:N0}   QoQ {Growth(r.Qoq)}   YoY {Growth(r.Yoy)}   Cash ¥{r.Cash:N0}   Debt ¥{r.Debt:N0}")),BusinessText("季度财报","Quarterly reports"));
            bars.Text=Rows(_issuer.Bars.AsEnumerable().Reverse(),_issuer.Bars.Count,ref pricePage,b=>$"{b.Day}    {b.Open/100d:F2}    {b.High/100d:F2}    {b.Low/100d:F2}    {b.Close/100d:F2}",BusinessText("交易日   开 / 高 / 低 / 收（元）","Trading day   O / H / L / C (yuan)"));
            news.Text=Rows(_issuer.Notices,_issuer.Notices.Count,ref noticePage,n=>$"{n.Day}   "+BusinessText(n.Zh,n.En),BusinessText("发行人公告","Issuer notices"));
        }
        refresh=Update; Update(); BusinessDaily(Update);
    }
}
