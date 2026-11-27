using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void ShowSoftwareLaunch(SoftwareProject p)
    {
        if (p != _software.Current || p.LaunchDay > 0) { ShowSoftwareDesk(); return; }
        var page = BusinessPage("软件发行","Publish software");
        SoftwareHeading(page,p.Name,p.Name);
        var model = BusinessLabel(page,"","");
        Action refresh = () => {};
        SoftwarePick(page,"发行市场","Market",new[]{("国内","Domestic"),("海外","Overseas")},p.Overseas ? 1 : 0,i => {p.Overseas=i==1; refresh();});
        SoftwarePick(page,"盈利方式","Business model",SoftwareModes,(int)p.Mode,i => {p.Mode=(SoftwareMode)i; refresh();});
        var price = SoftwareNumber(page,"买断定价 ¥","Buyout price ¥",1,1000000,p.Price,i => {p.Price=i; refresh();});
        var ads = SoftwareNumber(page,"广告位数量","Ad placements",0,5,p.Ads,i => {p.Ads=i; refresh();});
        var strengths = new[]{("轻","Low"),("中","Medium"),("强","High")};
        var adStrength = SoftwarePick(page,"广告强度","Ad intensity",strengths,p.AdStrength,i => {p.AdStrength=i; refresh();});
        var iap = SoftwareNumber(page,"内购项数量","Purchase offers",0,5,p.Purchases,i => {p.Purchases=i; refresh();});
        var iapStrength = SoftwarePick(page,"内购强度","Purchase intensity",strengths,p.PurchaseStrength,i => {p.PurchaseStrength=i; refresh();});
        SoftwarePick(page,"发行合同","Distribution deal",new[]{("自发","Self-publish"),("保底分成","Minimum guarantee"),("联合营销","Joint marketing"),("免费活动赞助","Free-event sponsor")},(int)p.Deal,i => {p.Deal=(SoftwareDeal)i; refresh();});
        var deal = BusinessLabel(page,"","");
        SoftwareNumber(page,"延后上线（天）","Delay after review (days)",0,30,p.Delay,i => {p.Delay=i; refresh();});
        var forecast = BusinessLabel(page,"","");
        var card = new PanelContainer();
        page.AddChild(card);
        var surface = Theme.Panel(DeskPaper, null, 6);
        surface.BorderWidthLeft = 5;
        surface.ContentMarginLeft = 14; surface.ContentMarginRight = 12;
        surface.ContentMarginTop = surface.ContentMarginBottom = 8;
        card.AddThemeStyleboxOverride("panel", surface);
        var decision = new BoxContainer();
        decision.AddThemeConstantOverride("separation", 10);
        card.AddChild(decision);
        void FitDecision() => decision.Vertical = card.Size.X < 540;
        card.Resized += FitDecision;
        FitDecision();
        var summary = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        decision.AddChild(summary);
        var verdict = BusinessLabel(summary,"","");
        verdict.AddThemeFontSizeOverride("font_size",19);
        var reason = BusinessLabel(summary,"","");
        var terms = BusinessLabel(summary,"","");
        var actions = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        decision.AddChild(actions);
        var submit = BusinessButton(actions,"确认提交发行","Submit for release",() => {
            if (SoftwareSubmit(p)) { if (_software.Current == p) ShowSoftwareProduction(p); else ShowSoftwareRelease(_software.Library.Last()); }
            else refresh();
        });
        BusinessButton(page,"返回开发与资质","Back to development & permits",()=>ShowSoftwareProduction(p));
        refresh = () => {
            price.GetParent<Control>().Visible=p.Mode==SoftwareMode.Buyout;
            ads.GetParent<Control>().Visible=adStrength.GetParent<Control>().Visible=p.HasAds;
            iap.GetParent<Control>().Visible=iapStrength.GetParent<Control>().Visible=p.HasPurchases;
            var preview=SoftwareMarket.Forecast(p,SoftwareYear,_fanMgr.TotalFans);
            // Run the launch day on the detached forecast. No cash, review dates or sales change here.
            SoftwareMarket.Trade(preview,p.LaunchDay);
            int wait=SoftwareMarket.LaunchIn(p), fee=SoftwareMarket.Fee(p,SoftwareYear);
            model.Text=SoftwareName(SoftwareGenres[p.Genre])+"  ·  "+SoftwareName(SoftwarePlatforms[p.Platform]);
            deal.Text=p.Deal switch {
                SoftwareDeal.Guarantee => BusinessText("上线保底 ¥6,000，发行方分走前 45 天净收入的 34%。至少准备 5 天。","¥6,000 on launch. The publisher takes 34% of net receipts for 45 days. Allow five days to prepare."),
                SoftwareDeal.Joint => BusinessText("预计触达 +32%。发行方分走前 30 天净收入的 16%，至少准备 7 天。","Reach increases by 32%. The publisher takes 16% of net receipts for 30 days. Allow seven days to prepare."),
                SoftwareDeal.Sponsored => BusinessText("仅限免费软件。赞助费 ¥3,000，至少准备 14 天。","Free software only. Receive ¥3,000 in sponsorship. Allow 14 days to prepare."),
                _ => BusinessText("自行发行，保留平台分成后的全部净收入。","Keep all receipts after the platform fee and sales commission.")};
            int min=SoftwareMarket.Minimum[p.Platform], max=SoftwareMarket.BugLimit(p);
            string blocker=SoftwareSubmitBlock(p);
            forecast.Text = BusinessText($"品质 {p.Quality:F1} / 要求 {min}　·　缺陷 {p.Bugs} / 上限 {max}\n预计评分 {preview.Rating}，首日新增 {preview.Users:N0} 人，首日应收 ¥{preview.Revenue:N0}。",
                $"Quality {p.Quality:F1} / minimum {min}   ·   Defects {p.Bugs} / limit {max}\nForecast rating {preview.Rating}, {preview.Users:N0} new users and ¥{preview.Revenue:N0} receivable on day one.");
            bool ready = blocker.Length == 0;
            verdict.Text = ready ? BusinessText("预检通过", "Ready to submit") : BusinessText("暂不能发行", "Release blocked");
            surface.BorderColor = ready ? DeskTeal : new Color("8a5317");
            surface.BgColor = ready ? new Color("e0efe6") : new Color("fff0d8");
            reason.Text = blocker;
            reason.Visible = !ready;
            terms.Text = BusinessText($"发行费 ¥{fee:N0}　·　预计第 {BusinessDay+wait} 天上线", $"Platform fee ¥{fee:N0}   ·   Estimated launch day {BusinessDay+wait}");
            submit.Disabled = !ready;
        };
        refresh(); BusinessDaily(refresh);
    }
    private void ShowSoftwareLibrary()
    {
        var page=BusinessPage("软件作品库","Software catalog");
        var totals=BusinessLabel(page,"","");
        // Only append newly published rows. Existing controls and the scroll position survive a day tick.
        var rows=new VBoxContainer(); page.AddChild(rows);
        int shown=0;
        void Refresh()
        {
            var works=_software.Library;
            long users=works.Sum(r=>r.Users), paid=works.Sum(r=>r.Paid), pending=works.Sum(r=>r.Pending);
            totals.Text=BusinessText($"{works.Count} 款软件 · 累计用户 {users:N0}\n已到账 ¥{paid:N0} · 本期应收 ¥{pending:N0}",
                $"{works.Count} titles · {users:N0} lifetime users\nPaid ¥{paid:N0} · Receivable ¥{pending:N0}");
            while(shown<works.Count)
            {
                var r=works[shown++];
                var b=BusinessButton(rows,r.Plan.Name+" · 销售与维护",r.Plan.Name+" · Sales & maintenance",()=>ShowSoftwareRelease(r));
                rows.MoveChild(b,0);
            }
        }
        Refresh(); BusinessDaily(Refresh);
        BusinessButton(page,"返回工作台","Back to studio",ShowSoftwareDesk);
    }
    private void ShowSoftwareRelease(SoftwareRelease r)
    {
        var p=r.Plan;
        var page=BusinessPage("软件销售与维护","Software sales & maintenance");
        SoftwareHeading(page,p.Name,p.Name);
        string product=string.Join("  ·  ",SoftwareName(SoftwareGenres[p.Genre]), SoftwareName(SoftwarePlatforms[p.Platform]),
            p.Overseas ? BusinessText("海外","Overseas") : BusinessText("国内","Domestic"),SoftwareName(SoftwareModes[(int)p.Mode]));
        BusinessLabel(page,$"第 {p.LaunchDay} 天发行 · {product}",$"Released on day {p.LaunchDay} · {product}");
        var sales=BusinessLabel(page,"","");
        SoftwareHeading(page,"收入明细","Receipts");
        var money=BusinessLabel(page,"","");
        SoftwareHeading(page,"免费维护","Free updates");
        var update=BusinessLabel(page,"","");
        var buttons=new Button[3];
        Action refresh=()=>{};
        for (int i=0;i<3;i++)
        {
            var kind=(SoftwareUpdate)(i+1);
            buttons[i]=BusinessButton(page,"","",()=>{SoftwareMaintain(r,kind); refresh();});
        }
        BusinessButton(page,"返回作品库","Back to catalog",ShowSoftwareLibrary);
        refresh=()=>{
            sales.Text=BusinessText($"评分 {r.Rating}/100 · 缺陷 {r.Bugs} · 好评 {r.Positive:N0}/{r.Reviews:N0}\n累计用户 {r.Users:N0} · 买断订单 {r.Orders:N0} · 退款 {r.Refunds:N0}",
                $"Rating {r.Rating}/100 · Defects {r.Bugs} · Positive reviews {r.Positive:N0}/{r.Reviews:N0}\nUsers {r.Users:N0} · Buyout orders {r.Orders:N0} · Refunds {r.Refunds:N0}");
            if(p.Mode!=SoftwareMode.Buyout) sales.Text+=BusinessText($" · 活跃用户 {r.Active:N0}",$" · Active users {r.Active:N0}");
            int settlement=(BusinessDay-1)/BusinessDaysPerMonth*BusinessDaysPerMonth+BusinessDaysPerMonth+1;
            money.Text=BusinessText($"买断 ¥{r.SalesIncome:N0}　广告 ¥{r.AdIncome:N0}　内购 ¥{r.PurchaseIncome:N0}　保底/赞助 ¥{r.Guarantee:N0}\n已到账 ¥{r.Paid:N0} · 第 {settlement} 天结算应收 ¥{r.Pending:N0}",
                $"Buyout ¥{r.SalesIncome:N0}   Ads ¥{r.AdIncome:N0}   Purchases ¥{r.PurchaseIncome:N0}   Guarantee/sponsor ¥{r.Guarantee:N0}\nPaid ¥{r.Paid:N0} · Receivable ¥{r.Pending:N0} settles on day {settlement}");
            var active=_software.Library.FirstOrDefault(w=>w.MaintenanceDue>0);
            update.Text=active==null ? BusinessText($"已更新 {r.Updates} 次。修复可减少退款，兼容更新带来较持久的曝光，内容更新可提高评分。",$"{r.Updates} completed updates. Fixes reduce refunds, compatibility extends discovery, and content improves ratings.") :
                BusinessText($"《{active.Plan.Name}》正在进行{SoftwareName(SoftwareUpdates[(int)active.Maintenance])}，第 {active.MaintenanceDue} 天完工。",
                    $"{active.Plan.Name} · {SoftwareName(SoftwareUpdates[(int)active.Maintenance])} in progress, due day {active.MaintenanceDue}.");
            bool teamReserved=SidePatchReserved(r);
            if (teamReserved) update.Text=BusinessText("此作品已有团队维护工单。", "A team already has a maintenance order for this product.");
            for(int i=0;i<buttons.Length;i++)
            {
                var kind=(SoftwareUpdate)(i+1); int days=SoftwareUpdateDays(kind);
                buttons[i].Text=SoftwareName(SoftwareUpdates[i+1])+BusinessText($" · {days} 天",$" · {days} days");
                buttons[i].Disabled=active!=null || teamReserved;
            }
        };
        refresh(); BusinessDaily(refresh);
    }
}
