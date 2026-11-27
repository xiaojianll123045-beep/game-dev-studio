using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Application = IssuerBook.Application;

public partial class GameManager
{
    private string IssuerStatusText() => _devMgr.IsListed
        ? (_issuer.WarningSince > 0 ? BusinessText("风险警示", "Risk warning") : BusinessText("已上市", "Listed"))
        : _issuer.Pending switch {
            Application.Review => BusinessText("审核中", "Under review"),
            Application.Offering when _issuer.Delisted > 0 => BusinessText("重新挂牌公示中", "Relisting notice period"),
            Application.Offering => BusinessText("招股中", "Offering"),
            _ => _issuer.Delisted > 0 ? BusinessText("已退市", "Delisted") : BusinessText("未上市", "Private") };
    private void ShowIssuerDesk()
    {
        IssuerReconcile();
        var page = BusinessPage("上市与股东事务", "Listing & shareholders", BusinessSection.Exchange);
        var summary = BusinessLabel(page,"", "");
        var feedback = BusinessLabel(page,"", ""); feedback.Visible = false;
        var rules = BusinessLabel(page,"", "");
        Action refresh = null;
        void Finish(bool ok,string error) {
            feedback.Visible = true;
            feedback.Text = ok ? BusinessText(_issuer.Notices[0].Zh,_issuer.Notices[0].En) : error;
            refresh();
        }
        var apply = BusinessButton(page,"","", () => { bool ok = IssuerApply(out var e); Finish(ok,e); });
        var cancel = BusinessButton(page,"撤回申请（审计费不退）","Withdraw application (audit fee is nonrefundable)", () => { bool ok = IssuerCancel(out var e); Finish(ok,e); });
        var actions = new VBoxContainer(); page.AddChild(actions);
        var entries = new List<(IssuerAction Action, LineEdit Input, Label Quote, Button Submit)>();
        foreach (var (act,zh,en,unitZh,unitEn) in new[]{
            (IssuerAction.Dividend,"现金分红","Cash dividend","分红总额（元）","Total distribution (yuan)"),
            (IssuerAction.Buyback,"回购并注销","Buy back and retire","回购股数","Shares to retire"),
            (IssuerAction.Refinance,"增发融资","Issue new shares","增发股数","Shares to issue") }) {
            var quote = BusinessLabel(actions,"", "");
            var input = new LineEdit { PlaceholderText = BusinessText(unitZh,unitEn), MaxLength = 16 };
            actions.AddChild(input);
            var submit = BusinessButton(actions,zh,en, () => {
                long.TryParse(input.Text,out long n);
                bool ok = IssuerExecute(act,n,out var error); Finish(ok,error);
            });
            entries.Add((act,input,quote,submit));
            input.TextChanged += _ => refresh?.Invoke();
        }
        BusinessLabel(actions,
            "现金分红每份盈利季报限一次。回购保留至少 20% 公众持股。增发最多两次，创始人保留至少 60%。",
            "One dividend per profitable report. Buybacks retain at least 20% public ownership. Up to two follow-on issues, with at least 60% founder ownership.");
        var reports = BusinessLabel(page,"", ""); var bars = BusinessLabel(page,"", ""); var news = BusinessLabel(page,"", "");
        int reportPage=0, pricePage=0, noticePage=0;
        void Pager(string zh,string en, Action<int> step) {
            var row=new HBoxContainer(); page.AddChild(row);
            foreach (int direction in new[]{-1,1}) {
                var slot = new VBoxContainer(); row.AddChild(slot);
                BusinessButton(slot,zh+(direction<0?" · 上页":" · 下页"),en+(direction<0?" · Previous":" · Next"),()=>{ step(direction); refresh(); });
            }
        }
        Pager("财报","Reports",i=>reportPage+=i); Pager("行情","Prices",i=>pricePage+=i); Pager("公告","Notices",i=>noticePage+=i);
        static string Growth(int? bps) => bps.HasValue ? (bps.Value/100d).ToString("+0.00;-0.00;0.00")+"%" : "—";
        static string Rows<T>(IEnumerable<T> sequence,int count,ref int pageNumber,Func<T,string> render,string title) {
            int pages=Math.Max(1,(count+4)/5); pageNumber=Math.Clamp(pageNumber,0,pages-1);
            return title+$"   {pageNumber+1}/{pages}\n"+string.Join("\n",sequence.Skip(pageNumber*5).Take(5).Select(render));
        }
        void Update() {
            var f=IssuerReadLedger(); var requirements=IssuerRequirements(f); var caps=IssuerAllowances(f);
            double founderPct=IssuerFounderShares*100d/Math.Max(1,IssuerShares);
            summary.Text = IssuerStatusText() + "   ·   " + BusinessText($"现金 ¥{IssuerCash:N0}   债务 ¥{IssuerDebt:N0}",$"Cash ¥{IssuerCash:N0}   Debt ¥{IssuerDebt:N0}") + "\n" +
                BusinessText($"总股本 {IssuerShares:N0}   创始人 {founderPct:F1}%   公众 {IssuerPublicShares:N0} 股",$"Shares {IssuerShares:N0}   Founder {founderPct:F1}%   Public float {IssuerPublicShares:N0}");
            if (_devMgr.IsListed) summary.Text += "\n"+BusinessText($"参考股价 ¥{_devMgr.SharePrice:N2}   市值 ¥{_devMgr.SharePrice*IssuerShares:N0}", $"Reference ¥{_devMgr.SharePrice:N2}   Market cap ¥{_devMgr.SharePrice*IssuerShares:N0}");
            if (_issuer.WarningSince>0) summary.Text += "\n" + BusinessText($"第 {_issuer.WarningSince} 天起风险警示。弱势季度 {_issuer.LossQuarters}，连续偿债风险月份 {_issuer.DistressedMonths}。",$"Warning since day {_issuer.WarningSince}. Weak quarters {_issuer.LossQuarters}, distressed months {_issuer.DistressedMonths}.");
            if (_issuer.Pending!=Application.None) summary.Text += "\n"+BusinessText($"阶段到期日 {_issuer.PhaseEnd}",$"Phase ends on day {_issuer.PhaseEnd}");
            if (_issuer.Pending==Application.Offering) summary.Text += "   ·   "+(_issuer.FirstListed>0 ? BusinessText("原股本重新挂牌","Relisting on existing shares") :
                BusinessText($"发行价 ¥{_issuer.OfferCents/100d:N2}   预计净募资 ¥{IssuerNet(IssuerNewShares,_issuer.OfferCents,95):N0}",
                    $"Offer ¥{_issuer.OfferCents/100d:N2}   Estimated net proceeds ¥{IssuerNet(IssuerNewShares,_issuer.OfferCents,95):N0}"));
            rules.Visible=!_devMgr.IsListed;
            if (rules.Visible) rules.Text=string.Join("\n",requirements.Select(r=>(r.Met?"✓ ":"○ ")+BusinessText(r.Zh,r.En)+$"   {r.Current:N0} / "+(r.Maximum?"≤ ":"≥ ")+r.Target.ToString("N0")));
            apply.Visible=!_devMgr.IsListed && _issuer.Pending==Application.None;
            apply.Disabled=!requirements.All(r=>r.Met); cancel.Visible=_issuer.Pending!=Application.None;
            apply.Text=BusinessText($"提交申请 · 审计费 ¥{IssuerFee:N0}",$"Apply · Audit fee ¥{IssuerFee:N0}");
            actions.Visible=_devMgr.IsListed;
            foreach (var e in entries) {
                long max=e.Action switch { IssuerAction.Dividend=>caps.Dividend, IssuerAction.Buyback=>caps.Buyback, _=>caps.Refinance };
                bool valid=long.TryParse(e.Input.Text,out long n) && n>0 && n<=max;
                e.Submit.Disabled=!valid;
                e.Quote.Text=e.Action switch {
                    IssuerAction.Dividend=>BusinessText($"本季可分红 ¥{max:N0}",$"Dividend allowance ¥{max:N0}"),
                    IssuerAction.Buyback=>BusinessText($"可回购 {max:N0} 股 · 含 3% 溢价",$"Buyback limit {max:N0} shares · 3% premium"),
                    _=>BusinessText($"可增发 {max:N0} 股 · 发行价 ¥{caps.IssuePrice/100d:N2} · 已用 {_issuer.Refinancings}/2 次",$"Issue limit {max:N0} shares · ¥{caps.IssuePrice/100d:N2} each · {_issuer.Refinancings}/2 issues used") };
                if (valid && e.Action!=IssuerAction.Dividend) e.Quote.Text += "   ·   ¥" + (e.Action==IssuerAction.Buyback ? IssuerBuybackCost((int)n) : IssuerNet((int)n,caps.IssuePrice,96)).ToString("N0");
            }
            reports.Text=Rows(_issuer.Reports,_issuer.Reports.Count,ref reportPage,r=>$"{r.Year} Q{r.Quarter}   "+BusinessText($"营收 ¥{r.Revenue:N0}   利润 ¥{r.Profit:N0}   环比 {Growth(r.Qoq)}   同比 {Growth(r.Yoy)}   现金 ¥{r.Cash:N0}   债务 ¥{r.Debt:N0}",
                $"Revenue ¥{r.Revenue:N0}   Profit ¥{r.Profit:N0}   QoQ {Growth(r.Qoq)}   YoY {Growth(r.Yoy)}   Cash ¥{r.Cash:N0}   Debt ¥{r.Debt:N0}"),BusinessText("季度财报","Quarterly reports"));
            bars.Text=Rows(_issuer.Bars.AsEnumerable().Reverse(),_issuer.Bars.Count,ref pricePage,b=>$"{b.Day}    {b.Open/100d:F2}    {b.High/100d:F2}    {b.Low/100d:F2}    {b.Close/100d:F2}",BusinessText("交易日   开 / 高 / 低 / 收（元）","Trading day   O / H / L / C (yuan)"));
            news.Text=Rows(_issuer.Notices,_issuer.Notices.Count,ref noticePage,n=>$"{n.Day}   "+BusinessText(n.Zh,n.En),BusinessText("发行人公告","Issuer notices"));
        }
        refresh=Update; Update(); BusinessDaily(Update);
    }
}
