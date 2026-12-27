using Godot;
using System.Linq;

public partial class GameManager
{
    internal void FillExecutiveEmpire(VBoxContainer body)
    {
        var cash = WorkspaceUi.Card(body);
        ExecText(cash, BusinessText("平台与渠道现金", "Platform and channel cash"), true);
        ExecText(cash, Loc.TrF("loc.dynamic.9", Distribution.Accounts, Distribution.Fee, Distribution.LastFeeIncome));
        int close = Channels.LastClose;
        if (close >= 0)
        {
            double net = Channels.Receipts.Where(r => r.Month == close).Sum(r => r.Cash);
            double paid = Channels.Payments.Where(p => p.Month == close).Sum(p => p.Amount);
            double due = Channels.Invoices.Sum(i => i.Amount);
            ExecText(cash, TargetDate(close) + Loc.TrF("loc.dynamic.10", net, paid, due));
        }
        var links = ExecRow(cash);
        ExecAction(links, BusinessText("渠道账本", "Channel ledger"), () => U02ShowDistribution(2));
        if (IndustryHardwareOpen) ExecAction(links, Loc.Tr("industry.tab.hardware"), () => ShowIndustryDesk("hardware"));

        var sdk = WorkspaceUi.Card(body);
        var offers = ListPlatformSdkTargets().Select(t => PreviewPlatformSdk(PlayerTechCompany, t))
            .Where(q => q.Seller == PlayerTechCompany && q.Terms != null).ToArray();
        var receipts = PlatformSdkReceipts(PlayerTechCompany).Where(r => r.Seller == PlayerTechCompany).ToLookup(r => r.Target);
        ExecText(sdk, BusinessText("自有平台 SDK", "Own platform SDKs") + $" · {offers.Length}", true);
        foreach (var offer in offers)
        {
            var terms = offer.Terms;
            var status = terms.AcceptingDevelopers ? BusinessText("开放申请", "Open") : BusinessText("暂停申请", "Closed");
            ExecText(sdk, $"{offer.Name} · {status} · SDK ¥{terms.KitPrice:N0} + {U02Text("account")} ¥{terms.ProgramFee:N0} · {BusinessText("授权记录", "License records")} {receipts[offer.Target].Count()}");
        }
        ExecAction(ExecRow(sdk), BusinessText("SDK 与版税", "SDKs and royalties"), () => U02ShowDistribution(4));

        var catalog = WorkspaceUi.Card(body);
        var titles = SignedStudioLibrary().Where(t => t.Game.Distribution.Model.ProductId > 0)
            .Select(t => (t.Owner, t.Game, Deal: t.Game.Distribution))
            .Select(t => (t.Owner, t.Game, t.Deal, Rights: IndustryDistributionMarket.Rights(t.Deal.Exclusive, t.Deal.Until, GameMonth)))
            .Where(t => t.Rights is DistributionRights.Exclusive or DistributionRights.Timed)
            .OrderBy(t => t.Rights == DistributionRights.Timed ? t.Deal.Until : int.MaxValue).ToArray();
        ExecText(catalog, BusinessText("已发售第三方独占", "Released third-party exclusives") + $" · {titles.Length}", true);
        foreach (var title in titles.Take(8))
        {
            string term = DistributionRightsText(title.Rights);
            if (title.Rights == DistributionRights.Timed)
            {
                term += " · " + TargetDate(title.Deal.Until);
                if (Channels.ExclusiveRenewals.TryGetValue(DistributionRenewalKey(title.Owner, title.Game), out var renewal) && renewal.Enabled)
                    term += $" · {DistributionText("auto_exclusive")} ¥{DistributionRenewalCost(title.Game, renewal.Months):N0}";
            }
            ExecText(catalog, $"{title.Game.Name} · {title.Deal.Model.Name} · {term}");
        }
        ExecAction(ExecRow(catalog), BusinessText("签约与续约", "Contracts and renewals"), () => U02ShowDistribution(1));

        var group = WorkspaceUi.Card(body);
        var controlled = _competitor.Studios.Where(ControlsCorporateStudio).ToArray();
        ExecText(group, BusinessText("控股工作室", "Controlled studios") + $" · {controlled.Length}", true);
        foreach (var studio in controlled)
        {
            ExecText(group, studio.Name + Loc.TrF("loc.dynamic.11", studio.Money, studio.EmployeeCount, studio.LastQuarterProfit));
            ExecAction(ExecRow(group), BusinessText("公司详情", "Company details"), () => ShowStudioMarketDetail(studio));
        }
        if (IndustryGovernanceOpen) ExecAction(ExecRow(group), Loc.Tr("industry.tab.governance"), () => ShowIndustryDesk("governance"));
        if (!EraShowsApp("market")) return;

        var assets = WorkspaceUi.Card(body);
        ExecText(assets, BusinessText("静态证券与收购标的 · 不计入工作室", "Securities and private deals · Excluded from studio count"), true);
        var x = _exchange;
        long market = x == null ? 0 : x.S.Spot.Sum(p => ExchangeModel.Gross(p.Value.Shares, x.Mark(p.Key)));
        ExecText(assets, Loc.TrF("loc.dynamic.12", market));
        if (x != null)
            foreach (var (id, stake) in x.S.Stakes.Where(p => p.Value.Percent > 0))
            {
                var target = ExchangeModel.Targets[id];
                ExecText(assets, $"{BusinessText(target.Zh, target.En)} · {stake.Percent}% · {BusinessText("累计实收", "Paid to date")} ¥{stake.Paid:N0}");
            }
        void Open(int tab)
        {
            _exchangeTab = tab;
            _exchangeNotice = default;
            ShowExchangeDesk();
        }
        ExecAction(ExecRow(group), BusinessText("游戏公司股市", "Studio stock market"), () => Open(5));
        var trade = ExecRow(assets);
        ExecAction(trade, BusinessText("投资组合与委托", "Portfolio and orders"), () => Open(1));
        ExecAction(trade, BusinessText("控股收购", "Private acquisitions"), () => Open(4));
    }
}
