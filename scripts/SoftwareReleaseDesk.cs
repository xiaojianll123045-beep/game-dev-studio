using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void ShowSoftwareLaunch(SoftwareProject p)
    {
        if (!SoftwareCanConfigureRelease(p)) { ShowSoftwareDesk(); return; }
        bool fromShelf = _side.Shelf.Contains(p);
        var page = BusinessPage("软件发行","Publish software");
        if (fromShelf && HasIndustryCampaign && p.ProductLine == null)
            BusinessButton(page, Loc.Tr("software.line.update.FormatCompatibility"), () => U04TeamRoutes(DraftSoftwareTeamOrder(p.Name, p.Genre, p.Scope, p.Mode, null), null, p));
        var releasePanel = _businessPanel;
        RegisterSoftwarePageGuide(page, "software_release");
        SoftwareHeading(page,p.Name,p.Name);
        var model = BusinessLabel(page,"","");
        Action refresh = () => {};
        SoftwarePick(page,"发行市场","Market",new[]{("国内","Domestic"),("海外","Overseas")},p.Overseas ? 1 : 0,i => {p.Overseas=i==1; refresh();});
        var modes = Enum.GetValues<SoftwareMode>().Where(EraSoftwareMode).ToArray();
        if (!modes.Contains(p.Mode)) p.Mode = SoftwareMode.Buyout;
        SoftwarePick(page,"盈利方式","Business model",modes.Select(m => SoftwareName(SoftwareModes[(int)m])).ToArray(),
            Array.IndexOf(modes, p.Mode), i => { p.Mode = modes[i]; refresh(); });
        var price = SoftwareNumber(page,"买断定价 ¥","Buyout price ¥",ProductPricing.Min,ProductPricing.Max,p.Price,i => {p.Price=i; refresh();});
        var monthlyPrice = SoftwareNumber(page,"每 30 天订阅价 ¥","Price per 30 days ¥",ProductPricing.Min,ProductPricing.Max,p.MonthlyPrice,i => {p.MonthlyPrice=i; refresh();});
        string rangeHint = ProductPricing.RangeHint;
        var priceRange = BusinessLabel(page, rangeHint, rangeHint);
        var ads = SoftwareNumber(page,"广告位数量","Ad placements",0,5,p.Ads,i => {p.Ads=i; refresh();});
        var strengths = new[]{("轻","Low"),("中","Medium"),("强","High")};
        var adStrength = SoftwarePick(page,"广告强度","Ad intensity",strengths,p.AdStrength,i => {p.AdStrength=i; refresh();});
        var iap = SoftwareNumber(page,"内购项数量","Purchase offers",0,5,p.Purchases,i => {p.Purchases=i; refresh();});
        var iapStrength = SoftwarePick(page,"内购强度","Purchase intensity",strengths,p.PurchaseStrength,i => {p.PurchaseStrength=i; refresh();});
        SoftwarePick(page,"发行合同","Distribution deal",new[]{("自发","Self-publish"),("保底分成","Minimum guarantee"),("联合营销","Joint marketing"),("活动赞助","Event sponsorship")},(int)p.Deal,i => {p.Deal=(SoftwareDeal)i; refresh();});
        var hosting = U04Hosting(p.ProductLine == null ? page : U04Section(page, Loc.Tr("desk.nav_server"), "Hosting"), p, () => refresh());
        var channels = U04Channels(p.ProductLine == null ? page : U04Section(page, U04Text("channel"), "Channels"), p, () => refresh(), true);
        var partner = U04Partners(page, p, () => refresh(), out var refreshPartners);
        var deal = BusinessLabel(page,"","");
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
        var submit = BusinessButton(actions, "立即发行", "Publish now", () => {
            if (SoftwareSubmit(p, partner()))
            {
                ShowSoftwareRelease(_software.Library.Last());
                CloseManagementPanel(releasePanel);
            }
            else refresh();
        });
        if (fromShelf) BusinessButton(page, "返回待发行货架", "Back to release shelf", ShowSideSoftwareDesk);
        else BusinessButton(page, "返回开发", "Back to development", () => {
            if (SoftwareCanConfigureRelease(p)) ShowSoftwareProduction(p);
            else
            {
                ShowSoftwareLibrary();
                CloseManagementPanel(releasePanel);
            }
        });
        refresh = () => {
            hosting();
            channels();
            refreshPartners();
            price.GetParent<Control>().Visible=p.Mode==SoftwareMode.Buyout;
            monthlyPrice.GetParent<Control>().Visible = p.Mode == SoftwareMode.Subscription;
            priceRange.Visible = p.Mode is SoftwareMode.Buyout or SoftwareMode.Subscription;
            ads.GetParent<Control>().Visible=adStrength.GetParent<Control>().Visible=p.HasAds;
            iap.GetParent<Control>().Visible=iapStrength.GetParent<Control>().Visible=p.HasPurchases;
            var preview=ForecastSoftwareMarket(p, BusinessDay);
            // Simulate day one on a detached release snapshot.
            if (p.ProductLine == null) SoftwareMarket.Trade(preview, BusinessDay, SoftwareMarketDay(BusinessDay), listed: false);
            model.Text=SoftwareCategoryName(p)+"  ·  "+SoftwarePlatformName(p.Platform);
            var distribution = PreviewSoftwareLaunch(p, partner());
            deal.Text=p.Deal switch {
                SoftwareDeal.Guarantee => BusinessText("上线计入应收保底款 ¥6,000，发行方分走前 45 天净收入的 34%。","¥6,000 accrues on launch. The publisher takes 34% of net receipts for 45 days."),
                SoftwareDeal.Joint => BusinessText("预计触达 +32%。发行方分走前 30 天净收入的 16%。","Reach increases by 32%. The publisher takes 16% of net receipts for 30 days."),
                SoftwareDeal.Sponsored => "",
                _ => BusinessText("自行发行，保留平台分成后的全部净收入。","Keep all receipts after the platform takes its sales commission.")};
            if (p.ProductLine != null)
                deal.Text = distribution.Deal is { } agreement ?
                    agreement.Deal == SoftwareDeal.Sponsored ? Loc.TrF("fix.f08.sponsor_terms", agreement.PartnerName, agreement.Advance,
                        DistributionRegionName(agreement.Region), agreement.Days, agreement.RequiredUsers) :
                    $"{agreement.PartnerName} · {agreement.Region} · {agreement.Days} d · {agreement.Fee:P0} · {agreement.Reach:+0%;-0%;0%} · ¥{agreement.Advance:N0}" : "";
            string blocker = SoftwareSubmitBlock(p, partner());
            forecast.Text = BusinessText(
                $"品质 {p.Quality:F1} · 缺陷 {p.Bugs} 个\n预计评分 {preview.Rating}，首日预计新增 {preview.Users:N0} 人，渠道应收 ¥{preview.Pending:N0}，服务成本 ¥{preview.ServiceCosts:N0}。",
                Loc.InlineFormat($"Quality {p.Quality:F1} · {p.Bugs} defects\nEstimated rating {preview.Rating}, day one: {preview.Users:N0} new users, ¥{preview.Pending:N0} receivable and ¥{preview.ServiceCosts:N0} service cost."));
            if (p.ProductLine != null)
                forecast.Text = Loc.CurrentLangCode == "ar"
                    ? $"التقييم المتوقع {preview.Rating}. يعتمد الطلب على الأنظمة المتوافقة المثبتة في كل منطقة."
                    : Loc.TrF("loc.dynamic.56", preview.Rating);
            bool ready = blocker.Length == 0;
            var publication = distribution.Review;
            verdict.Text = ready && publication?.BlockKey != null ? Loc.Tr(publication.BlockKey) :
                ready ? BusinessText("可以发行", "Ready to publish") : BusinessText("暂不能发行", "Release unavailable");
            surface.BorderColor = ready ? DeskTeal : new Color("8a5317");
            surface.BgColor = ready ? new Color("e0efe6") : new Color("fff0d8");
            reason.Text = blocker;
            reason.Visible = !ready;
            string launchCost = Loc.Tr("fix.f08.cost") + $" ¥{distribution.PublishCost:N0}";
            terms.Text = distribution.NeedsSubmission
                ? Loc.TrF(FixF02Text.Key("quote"), distribution.ReviewCost) + "\n" + launchCost
                : p.ProductLine == null && publication == null && distribution.PublishCost == 0 ? Loc.Tr(FixF02Text.Key("direct")) : launchCost;
            terms.Visible = ready || publication?.Status == FixF02ReviewStatus.Pending ||
                distribution.Block == Loc.Tr("fix.f08.funds");
            submit.Text = distribution.NeedsSubmission ? Loc.Tr(FixF02Text.Key("required")) : BusinessText("立即发行", "Publish now");
            submit.Disabled = !ready || publication?.BlockKey != null;
        };
        refresh();
        BusinessDaily(() => {
            if (SoftwareCanConfigureRelease(p)) refresh();
            // Focus refresh also runs when Catalog closes, even while the game clock is paused.
            // Retire stale settings instead of reopening the Catalog the player just dismissed.
            else CloseManagementPanel(releasePanel);
        });
    }
    private void ShowSoftwareLibrary()
    {
        var page=BusinessPage("软件作品库","Software catalog");
        var catalogPanel = _businessPanel;
        RegisterSoftwarePageGuide(page, "software_catalog");
        var totals=BusinessLabel(page,"","");
        // Only append newly published rows. Existing controls and the scroll position survive a day tick.
        var rows=new VBoxContainer(); page.AddChild(rows);
        int shown=0;
        void Refresh()
        {
            var works=_software.Library;
            long users=works.Sum(r=>r.Users), paid=works.Sum(r=>r.Paid), pending=works.Sum(r=>r.Pending);
            totals.Text=BusinessText($"{works.Count} 款软件 · 累计用户 {users:N0}\n已到账 ¥{paid:N0} · 本期应收 ¥{pending:N0} · 累计产品损益 ¥{works.Sum(r=>r.OperatingResult):N0}",
                Loc.InlineFormat($"{works.Count} titles · {users:N0} lifetime users\nReceived ¥{paid:N0} · Receivable ¥{pending:N0} · Lifetime product profit ¥{works.Sum(r=>r.OperatingResult):N0}"));
            while(shown<works.Count)
            {
                var r=works[shown++];
                var b=BusinessButton(rows,r.Plan.Name+" · 销售与维护",Loc.InlineFormat($"{r.Plan.Name} · Sales & maintenance"),()=>ShowSoftwareRelease(r));
                b.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                b.TooltipText = b.Text;
                rows.MoveChild(b,0);
            }
        }
        Refresh(); BusinessDaily(Refresh);
        BusinessButton(page,"返回工作台","Back to studio",() => {
            ShowSoftwareDesk();
            CloseManagementPanel(catalogPanel);
        });
    }
    private void ShowSoftwareRelease(SoftwareRelease r)
    {
        var p=r.Plan;
        var page=BusinessPage("软件销售与维护","Software sales & maintenance");
        RegisterSoftwarePageGuide(page, "software_maintenance");
        SoftwareHeading(page,p.Name,p.Name);
        string product=string.Join("  ·  ",SoftwareCategoryName(p), SoftwarePlatformName(p.Platform),
            p.Overseas ? BusinessText("海外","Overseas") : BusinessText("国内","Domestic"),SoftwareName(SoftwareModes[(int)p.Mode]));
        BusinessLabel(page,$"第 {p.LaunchDay} 天发行 · {product}",Loc.InlineFormat($"Released on day {p.LaunchDay} · {product}"));
        var sales=BusinessLabel(page,"","");
        SoftwareHeading(page,"经营报告","Operating report");
        var period = BusinessLabel(page,"","");
        var money=BusinessLabel(page,"","");
        SoftwareHeading(page,"结算与成本","Settlement & costs");
        var settlement = BusinessLabel(page,"","");
        AddTitleCashbookButton(page, "software", p.Name);
        SoftwareHeading(page,"免费维护","Free updates");
        var update=BusinessLabel(page,"","");
        var buttons=new Button[3];
        Action refresh=()=>{};
        for (int i=0;i<3;i++)
        {
            var kind=(SoftwareUpdate)(i+1);
            buttons[i]=BusinessButton(page,"","",()=>{SoftwareMaintain(r,kind); refresh();});
        }
        U04PortProgress(page, p);
        var refreshLine = AddSoftwareLineUpdates(page, r);
        BusinessButton(page,"返回作品库","Back to catalog",ShowSoftwareLibrary);
        refresh=()=>{
            sales.Text = SoftwareSalesSummary(r, BusinessDay);
            period.Text = SoftwareCustomerReport(r);
            money.Text = SoftwareIncomeReport(r);
            settlement.Text = SoftwareSettlementReport(r, BusinessDay);
            refreshLine();
            var active=r.MaintenanceDue > 0 ? r : null;
            update.Text=active==null ? BusinessText($"已更新 {r.Updates} 次。修复可减少退款，兼容更新带来较持久的曝光，内容更新可提高评分。",Loc.InlineFormat($"{r.Updates} completed updates. Fixes reduce refunds, compatibility extends discovery, and content improves ratings.")) :
                BusinessText($"《{active.Plan.Name}》正在进行{SoftwareUpdateName(active.Maintenance)}，第 {active.MaintenanceDue} 天完工。",
                    Loc.InlineFormat($"{active.Plan.Name} · {SoftwareUpdateName(active.Maintenance)} in progress, due day {active.MaintenanceDue}."));
            bool teamReserved=SidePatchReserved(r);
            if (teamReserved) update.Text=BusinessText("此作品已有团队维护工单。", "A team already has a maintenance order for this product.");
            if (r.ProductLine is { } line)
            {
                string version = $"{line.MajorVersion}.{line.MinorVersion}";
                update.Text = (line.Retired
                    ? (Loc.CurrentLangCode == "ar"
                        ? $"الإصدار {version} · توقفت الصيانة في اليوم {line.RetiredDay}"
                        : Loc.TrF("loc.dynamic.57", version, line.RetiredDay))
                    : (Loc.CurrentLangCode == "ar"
                        ? $"الإصدار {version}"
                        : Loc.TrF("loc.dynamic.58", version))) + "\n" + update.Text;
            }
            for(int i=0;i<buttons.Length;i++)
            {
                var kind=(SoftwareUpdate)(i+1); int days=SoftwareUpdateDays(kind);
                buttons[i].Text=SoftwareName(SoftwareUpdates[i+1])+BusinessText($" · {days} 天",Loc.InlineFormat($" · {days} days"));
                buttons[i].Disabled=IndustryServiceLifeSoftwareEnded(r.Plan.DesktopId) || SoftwareUpdateReserved(r) || r.ProductLine?.Retired == true;
            }
        };
        refresh(); BusinessDaily(refresh);
    }
    private static readonly (string zh, string en)[] SoftwarePhases = { ("首发期", "Launch"), ("推广期", "Early sales"), ("成熟期", "Mature"), ("长尾期", "Long tail") };
    private static string SoftwareSalesSummary(SoftwareRelease r, int day)
    {
        int age = day - r.Plan.LaunchDay;
        string phase = SoftwareName(SoftwarePhases[SoftwareMarket.Phase(age)]);
        return BusinessText($"{phase} · 上市第 {age + 1} 天 · 竞争分流 {r.Competition:P0} · 季节需求 {r.SeasonalDemand:P0}\n评分 {r.Rating}/100 · 缺陷 {r.Bugs} · 好评 {r.Positive:N0}/{r.Reviews:N0}",
            Loc.InlineFormat($"{phase} · Day {age + 1} on sale · Reach lost to competition {r.Competition:P0} · Seasonal demand {r.SeasonalDemand:P0}\nRating {r.Rating}/100 · Defects {r.Bugs} · Positive reviews {r.Positive:N0}/{r.Reviews:N0}"));
    }
    private static string SoftwareCustomerReport(SoftwareRelease r)
    {
        string result = BusinessText($"累计获客 {r.Users:N0} · 当前活跃 {r.Active:N0}\n本月新增 {r.Period.NewUsers:N0} · 流失 {r.Period.Lost:N0}",
            Loc.InlineFormat($"Lifetime users {r.Users:N0} · Active now {r.Active:N0}\nThis month: {r.Period.NewUsers:N0} acquired · {r.Period.Lost:N0} lost"));
        if (r.Plan.Mode == SoftwareMode.Subscription)
            result += BusinessText($" · 续订 {r.Period.Renewals:N0}\n每人每 30 天 ¥{r.Plan.MonthlyPrice:N0}，在首次订阅和到期续订时收费。",
                Loc.InlineFormat($" · {r.Period.Renewals:N0} renewals\n¥{r.Plan.MonthlyPrice:N0} per 30 days, billed at signup and renewal."));
        if (r.Plan.Mode == SoftwareMode.Buyout)
            result += BusinessText($"\n累计订单 {r.Orders:N0} · 退款 {r.Refunds:N0} 单", Loc.InlineFormat($"\nLifetime orders {r.Orders:N0} · Refunded orders {r.Refunds:N0}"));
        if (r.LastCloseMonth > 0)
            result += BusinessText($"\n第 {r.LastCloseMonth} 月：新增 {r.LastClose.NewUsers:N0} · 流失 {r.LastClose.Lost:N0} · 净回款 ¥{r.LastClose.Receipts:N0} · 服务成本 ¥{r.LastClose.Service:N0}",
                Loc.InlineFormat($"\nMonth {r.LastCloseMonth}: {r.LastClose.NewUsers:N0} acquired · {r.LastClose.Lost:N0} lost · Net receipts ¥{r.LastClose.Receipts:N0} · Service cost ¥{r.LastClose.Service:N0}"));
        return result;
    }
    private static string SoftwareIncomeReport(SoftwareRelease r)
    {
        string result = BusinessText($"累计毛收入 ¥{r.Gross:N0} · 买断 ¥{r.SalesIncome:N0} · 订阅 ¥{r.SubscriptionIncome:N0} · 广告 ¥{r.AdIncome:N0} · 内购 ¥{r.PurchaseIncome:N0}\n退款 ¥{r.RefundAmount:N0} · 渠道费 ¥{r.PlatformFees:N0} · 发行分成 ¥{r.PublisherFees:N0} · 保底/赞助 ¥{r.Guarantee:N0}",
            Loc.InlineFormat($"Lifetime billings ¥{r.Gross:N0} · Buyout ¥{r.SalesIncome:N0} · Subscription ¥{r.SubscriptionIncome:N0} · Ads ¥{r.AdIncome:N0} · Purchases ¥{r.PurchaseIncome:N0}\nRefunds ¥{r.RefundAmount:N0} · Channel fees ¥{r.PlatformFees:N0} · Publisher share ¥{r.PublisherFees:N0} · Guarantee/sponsor ¥{r.Guarantee:N0}"));
        if (r.ProductLine != null && (r.B05SalesTax > 0 || r.B05EngineRoyalties > 0))
            result += "\n" + Loc.TrF("r2.b05.deductions", r.B05SalesTax, r.B05EngineRoyalties);
        if (r.LegacyReceipts > 0) result += BusinessText($"\n旧存档净额 · 买断 ¥{r.LegacySales:N0} · 广告 ¥{r.LegacyAds:N0} · 内购 ¥{r.LegacyPurchases:N0}", Loc.InlineFormat($"\nPrior-save net receipts · Buyout ¥{r.LegacySales:N0} · Ads ¥{r.LegacyAds:N0} · Purchases ¥{r.LegacyPurchases:N0}"));
        return result;
    }
    private string SoftwareSettlementReport(SoftwareRelease r, int day)
    {
        if (r.ProductLine != null)
            return Loc.CurrentLangCode == "ar"
                ? $"صافي الإيرادات ¥{r.Revenue:N0} · المقبوض ¥{r.Paid:N0} · المستحق ¥{r.Pending:N0}\nتكلفة الخدمة: الشهر الماضي ¥{r.LastClose.Service:N0} · المدفوع حتى الآن ¥{r.ServicePaid:N0} · المتأخر ¥{r.Overdue:N0}"
                : Loc.TrF("loc.dynamic.59", r.Revenue, r.Paid, r.Pending, r.LastClose.Service, r.ServicePaid, r.Overdue);
        long next = _calendar.Start(_calendar.MonthOf(day) + 1) + 1;
        return BusinessText($"累计净营收 ¥{r.Revenue:N0} · 已到账 ¥{r.Paid:N0} · 待收 ¥{r.Pending:N0}（第 {next} 天结算）\n服务成本：本月 ¥{r.Period.Service:N0} · 累计已付 ¥{r.ServicePaid:N0} · 逾期 ¥{r.Overdue:N0}\n已付物料 ¥{r.Plan.MaterialsPaid:N0} · 累计产品损益 ¥{r.OperatingResult:N0}（未分摊公司公共开支）",
            Loc.InlineFormat($"Lifetime net revenue ¥{r.Revenue:N0} · Received ¥{r.Paid:N0} · Receivable ¥{r.Pending:N0} (settles on day {next})\nService costs: ¥{r.Period.Service:N0} this month · ¥{r.ServicePaid:N0} paid to date · ¥{r.Overdue:N0} overdue\nMaterials paid ¥{r.Plan.MaterialsPaid:N0} · Lifetime product profit ¥{r.OperatingResult:N0} before shared overhead"));
    }
}
