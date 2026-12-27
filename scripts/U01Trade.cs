using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

public partial class GameManager
{
    internal string U01SdkSeller(PlatformSdkQuote quote) => quote.Seller == null
        ? FixF01SdkBalance.Settings.HistoricalModels.GetValueOrDefault(quote.Target.Id)?.Maker ?? quote.Name
        : SdkStudio(quote.Seller)?.Name ?? quote.Seller;

    internal static string U01RegionName(string region) => CampusRegionName(region);

    internal void RegisterDistributionGuide(Control owner, GameProject project)
    {
        if (CanManageGameTrade(project)) RegisterPageTutorial(owner, "physical_distribution",
            Loc.Tr("industry.report.retail"), DistributionGuideText());
    }

    private static string DistributionGuideText() => Loc.CurrentLangCode switch
    {
        "zh" => """
            1. 先看项目、平台和日期
            自己可管理的正式游戏版本，到了打磨、测试或待发行阶段，可在「制作进度」找「零售与数字发行」。已发售的作品可在「发行后定价」往下找这张卡。实体介质由平台和机型决定，卡片会列出软盘、光盘、卡带等可订购的介质。只有数字介质的平台没有实体订购行。

            2. 先选渠道，再点「确认」
            第一次可以选「自动」，由游戏按平台、年代和渠道条件安排。「仅实体」要求每条发行路线都能使用实体介质。「仅数字」要求每条路线都支持已开放的数字发行。只要有一条路线不满足，对应选项就无法确认。改好后点渠道下方的「确认」，刷新后选项和「自动补货」勾选状态会保留。如果两项都没改，「确认」会置灰。

            3. 对照到货日期再买入
            找到对应的「平台 · 介质」行，调整数量，核对「到货」日期以及制造费、授权费和总价。首批可以从系统预填的最低起订量看起，按首发计划和可用现金决定。点「买入」时就扣费。成功后查看「在途」的数量和日期，发售前已到的批次会显示「到货」数量。发售后等结算入库，再看库存数量。「在途」期间还不能用这批货出货。

            4. 怎么判断实体版能卖
            「买入」可点只说明这笔采购通过了检查。要卖出实体版，作品须已发售，目标平台和地区须能走实体渠道，还要有可供货的库存。产业战役里，可到「游戏地区发行」检查目标地区的渠道是否「已启用」，再回项目核对适用的发行审核和平台认证。某个地区卖不动，先查准入，再查库存和需求。

            5. 控制费用并排查卡点
            缺货会限制实体销量，订多了会占用现金。「自动补货」可能按预测另下付费订单，同样要等交期，也受资金限制。「库存报废」显示 ¥0，处理掉的货不会退回制造费或授权费。
            如果「买入」置灰，读数量下方的原因。报数量范围就检查最低起订量，已有库存和在途批次也可能顶到上限。报现金不足就减量到仍满足起订要求，或等资金充足。报介质不支持时，先看是否已选「仅数字」、作品是否已免费，再核对机型和年代。点击后没有新增「在途」或「到货」记录时，先核对刷新后的报价和状态再决定是否重试。
            """,
        "en" => """
            1. Check the project, platform and date
            For a game edition you manage, find Retail and digital distribution under Production progress once the project is polishing, testing or ready to release. After launch, scroll to this card in Manage release pricing. The platform and model determine the medium, such as a floppy disk, disc or cartridge. A platform with digital media only has no physical order row.

            2. Choose a channel and press Confirm
            Start with Automatic to let the game handle the mix according to platform, era and channel conditions. Physical only requires physical media on every release route. Digital only requires digital distribution to be open and supported on every route. A single unsupported route blocks confirmation. Press the Confirm button under the channel controls and check that the choice and Automatic restocking setting survive the refresh. Confirm is disabled when both settings already match.

            3. Check the arrival date before buying
            In the platform and medium row, change the quantity and read Arrival, the manufacturing and licensing charges, and the total. Use the prefilled minimum as a starting point and weigh your launch date against available cash. Buy charges you immediately. Check In transit for the quantity and date. Batches delivered before release show an Arrival count. After launch, check the stock count after settlement. Copies in transit cannot fill sales yet.

            4. Check whether physical copies can sell
            An enabled Buy button means the purchase passed its checks. To sell physical copies, the title must be released, the platform and region must allow a physical route, and stock must be available. In the industry campaign, check whether the target channel is active in Regional game distribution, then check any required publication approvals or platform certification for the project. If a region has no sales, check market access first, then stock and demand.

            5. Manage costs and troubleshoot blocked orders
            Stockouts limit physical sales, and excess inventory ties up cash. Automatic restocking can place more paid orders based on demand and still depends on cash and lead time. Scrap stock shows ¥0 and does not refund manufacturing or licensing charges.
            If Buy is disabled, read the reason under the quantity. For a quantity error, check the minimum and remember that stock and incoming orders can count toward the cap. If you are short on cash, reduce the batch without going below the minimum or wait until you can afford it. For a media error, check whether you chose Digital only or the title is free, then check the model and era. If buying adds no In transit or Arrival entry, check the refreshed quote and status before trying again.
            """,
        _ => Loc.Tr("fix.f03.media_hint")
    };

    internal void U01Trade(Container parent, GameProject project, Action refresh)
    {
        if (!CanManageGameTrade(project)) return;
        var state = GameTradeState(project, project.Market, null);
        var card = WorkspaceUi.Card(parent);
        card.AddChild(WorkspaceUi.HintText(Loc.Tr("industry.report.retail"), Loc.Tr("fix.f03.media_hint")));
        var mix = new OptionButton();
        foreach (string key in new[] { "auto", "physical", "digital" }) mix.AddItem(Loc.Tr("r2.u01." + key));
        mix.Name = "U01Mix";
        mix.Select((int)state.Mix);
        card.AddChild(mix);
        var replenish = new CheckBox { Text = Loc.Tr("r2.u01.reorder"), ButtonPressed = state.AutoReorder };
        global::Theme.StyleToggle(replenish);
        replenish.TooltipText = replenish.AccessibilityDescription = Loc.Tr("tut.tooltip.reorder");
        card.AddChild(replenish);
        GameTradePolicyQuote policy = null;
        var reason = WorkspaceUi.Text("");
        var save = WorkspaceUi.ActionButton(Loc.Tr("ui.confirm"), () => { ApplyGameTradePolicy(project, policy); refresh(); });
        save.Name = "U01SaveMix";
        replenish.Name = "U01Replenish";
        card.AddChild(save);
        card.AddChild(reason);
        void Policy()
        {
            policy = PreviewGameTradePolicy(project, (GameTradeMix)mix.Selected, replenish.ButtonPressed);
            reason.Text = policy.Reason ?? "";
            reason.Visible = policy.Reason != null;
            save.Disabled = policy.Reason != null || policy.Mix == state.Mix && policy.AutoReorder == state.AutoReorder;
        }
        mix.ItemSelected += _ => Policy();
        replenish.Toggled += _ => Policy();
        Policy();
        string mediaHint = Loc.Tr("fix.f03.media_hint");
        card.AddChild(WorkspaceUi.Text(mediaHint, color: WorkspaceUi.Muted));
        foreach (var route in B02GameRoutes(project).DistinctBy(route => route.Form))
        {
            var platform = route.Form;
            var sku = TradeSkuFor(state, platform, route.Target, GameMonth);
            var medium = sku.Medium;
            if (medium == IndustryMedium.Digital) continue;
            var quantity = new SpinBox { MinValue = 1, MaxValue = int.MaxValue, Value = Math.Max(1, GameTradeRules.Settings.Media[medium].Minimum) };
            string mediumKey = sku is { Form: Platform.PC, Model: false, Medium: IndustryMedium.Disk }
                ? "fix.f03.pc_floppy" : "industry.hardware.IndustryMedium." + medium;
            var mediaTitle = WorkspaceUi.HintText(Loc.Tr("plat." + platform) + " · " + Loc.Tr(mediumKey), mediaHint);
            card.AddChild(mediaTitle);
            card.AddChild(quantity);
            var details = WorkspaceUi.Text("");
            card.AddChild(details);
            GameMediaOrder quote = null;
            var order = WorkspaceUi.ActionButton(Loc.Tr("ui.buy"), () => { OrderGameMedia(project, quote); refresh(); });
            order.Name = "U01Order" + platform;
            card.AddChild(order);
            void Preview()
            {
                quote = PreviewGameMediaOrder(project, platform, (int)quantity.Value);
                order.Disabled = quote.Reason != null;
                details.Text = (quote.Batch is {} b ? $"{b.Units:N0} · {Loc.Tr("r2.u01.arrival")} {CommissionDate(b.Arrives)}\n{Loc.Tr("r2.u01.manufacture")} ¥{b.Manufacturing:N2} + {Loc.Tr("r2.u01.license")} ¥{b.License:N2} {b.Licensee} = ¥{quote.Total:N2}" : "") + " " + quote.Reason;
            }
            quantity.ValueChanged += _ => Preview();
            Preview();
            foreach (var batch in state.Orders.Where(b => b.Sku.Form == platform && b.Arrives > GameMonth))
                card.AddChild(WorkspaceUi.HintText($"{Loc.Tr("r2.u01.transit")} {batch.Units:N0} → {CommissionDate(batch.Arrives)}", Loc.Tr("tut.tooltip.transit")));
            if (!project.IsReleased)
            {
                // Prelaunch receipts enter the sales account on its first settlement. Show arrived lots immediately.
                long arrived = state.Orders.Where(b => b.Sku.Form == platform && b.Arrives <= GameMonth).Sum(b => (long)b.Units);
                if (arrived > 0) card.AddChild(WorkspaceUi.Text(Loc.Tr("r2.u01.arrival") + $" · {arrived:N0}"));
            }
            foreach (var stock in state.Stock.Where(s => s.Sku.Form == platform))
            {
                card.AddChild(WorkspaceUi.Text(Loc.TrF("industry.competition.inventory", stock.Units)));
                if (project.Market?.TradeInventory == null) continue;
                var discard = new SpinBox { MinValue = 1, MaxValue = stock.Units, Value = 1 };
                GameMediaDisposal disposal = null;
                var scrap = WorkspaceUi.ActionButton(Loc.Tr("r2.u01.scrap"), () => { ScrapGameMedia(project, disposal); refresh(); });
                void Disposal()
                {
                    disposal = PreviewGameMediaDisposal(project, stock.Sku, (int)discard.Value);
                    scrap.Disabled = disposal.Reason != null;
                    scrap.Text = Loc.Tr("r2.u01.scrap") + $" ({disposal.Available} → {disposal.Available - disposal.Units}) · ¥0";
                    scrap.TooltipText = disposal.Reason ?? "";
                }
                discard.ValueChanged += _ => Disposal();
                card.AddChild(discard);
                scrap.Name = "U01Scrap" + platform;
                card.AddChild(scrap);
                Disposal();
            }
        }
    }
}
