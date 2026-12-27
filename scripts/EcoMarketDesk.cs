using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private string _ecoMarketRegion;

    private string EcoRegionFilter(VBoxContainer body, int tab)
    {
        var ids = EconomicRegionCatalog.ActiveIds.Prepend("").ToArray();
        int index = Math.Max(0, System.Array.IndexOf(ids, _ecoMarketRegion ?? HomeRegion));
        MarketPicker(body, "EcoMarketRegion", ids.Select(id => id == "" ? Loc.Tr("workui.ach.all") : CampusRegionName(id)).ToArray(),
            index, i => { _ecoMarketRegion = ids[i]; ShowExecutiveDesk(tab); });
        return ids[index];
    }

    private void FillEcoMarket(VBoxContainer body)
    {
        static string Money(long cents) => $"¥{cents / 100m:N2}";
        int month = Kernel.Month;
        bool any = false;
        string selected = EcoRegionFilter(body, 2);
        foreach (string region in EconomicRegionCatalog.ActiveIds.Where(id => selected == "" || id == selected))
        {
            if (ClosedConsumerDemand(region, month) is not { } data) continue;
            any = true;
            var card = WorkspaceUi.Card(body);
            card.Name = "EcoDemand" + region;
            ExecText(card, CampusRegionName(region) + " · " + TargetDate(month), true);
            ExecText(card, Loc.TrF("eco.desk.market.household", Money(data.HouseholdBudgetCents), Money(data.HouseholdSpentCents)));
            foreach (var p in data.Parts)
                ExecText(card, Loc.TrF("eco.desk.market.part", Loc.Tr("eco.desk.market." + p.Use), Money(p.BudgetCents),
                    Money(p.GrossCents), Money(p.ImmediateRefundCents), Money(p.DelayedRefundCents), Money(p.SpentCents)));
            // Direct sales are a subset of Games, never added to the household total.
            ExecText(card, Loc.Tr("eco.desk.market.direct"), true);
            ExecText(card, Loc.Tr("eco.desk.market.scope"));
            ExecText(card, Loc.TrF("eco.desk.market.budget", Money(data.BudgetCents)) + " · " +
                Loc.TrF("eco.desk.market.spent", Money(data.SpentCents)));
            ExecText(card, Loc.TrF("eco.desk.market.details", Money(data.GrossCents),
                Money(data.ImmediateRefundCents), Money(data.HeldCents)));
            ExecText(card, Loc.TrF("eco.desk.market.pull", data.Opportunities.ToString("N0"), data.SupplyPull.ToString("P1")));
        }
        if (!any) ExecText(body, Loc.Tr("eco.desk.empty"));
        foreach (var game in _devMgr.ReleasedGameSources())
        {
            var receipt = game.Market?.Receipts.LastOrDefault(x => x.Month == month);
            if (receipt?.EcoAudience == null) continue;
            ExecText(body, Loc.TrF("eco.desk.market.sales", game.Name, receipt.EcoUniqueUsers, receipt.EcoRepeatUnits));
        }
    }

    private void FillEcoChain(VBoxContainer body)
    {
        static string Trio<T>(T[] x) => $"{x[0]:N0} / {x[1]:N0} / {x[2]:N0}";
        var links = ExecRow(body);
        ExecAction(links, Loc.Tr("eco.nav.compare"), () => ShowExecutiveDesk(9));
        if (IndustryHardwareOpen) ExecAction(links, Loc.Tr("industry.tab.hardware"), () => ShowIndustryDesk("hardware"));
        ExecAction(links, StoreexecText.Current.Market, () => ShowExecutiveDesk(2));
        ExecText(body, Loc.Tr("eco.desk.chain.devices"), true);
        if (Empire.Markets.Count == 0) ExecText(body, Loc.Tr("eco.desk.empty"));
        string selected = EcoRegionFilter(body, 6);
        foreach (var (id, market) in Empire.Markets.Where(x => selected == "" || x.Key == selected).OrderBy(x => x.Key))
        {
            var book = market.Books.LastOrDefault();
            var card = WorkspaceUi.Card(body);
            ExecText(card, CampusRegionName(id) + (book == null ? "" : " · " + TargetDate(book.Month)), true);
            ExecText(card, Loc.TrF("eco.desk.chain.units", Trio(market.Installed),
                book == null ? "—" : Trio(book.Sales), Trio(market.StockoutBuyers), Trio(market.RetryingBuyers)));
        }
        var tools = WorkspaceUi.Card(body);
        var tech = TechAvailability;
        ExecText(tools, Loc.TrF("eco.desk.chain.tech", tech.AvailableSystemIds.Count, tech.AvailableLanguageIds.Count), true);
        ExecText(tools, string.Join(" · ", tech.AvailableSystemIds.OrderBy(id => id).Select(LanguageToolSystemName)));
        foreach (var id in tech.AvailableLanguageIds.OrderByDescending(tech.LanguageDeploymentCount))
        {
            var name = TechHistoryCatalog.Current.FindLanguage(id) is { } entry ? Loc.Tr(entry.NameKey) : id;
            ExecText(tools, Loc.TrF("eco.desk.chain.deploy", name, tech.LanguageDeploymentCount(id)));
        }
    }
}
