using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private bool TryReadDmDesktopFactoryClose(IndustryRivalFirm firm, IndustryHardwareProduct model, in FactoryClose close,
        out FactoryClose result)
    {
        result = close;
        if (OpenDmFirmCapacity == null || !DmFirmHouseholdDesktop(model?.Blueprint)) return false;
        var active = DynamicMarketMonth;
        if (active is { Retail.Closed: true })
            active.DesktopDemandByProduct ??= BuildDmUnitMarketStatistics(active).Quotes.ToLookup(row => row.Quote.ProductId, StringComparer.Ordinal);
        string sku = RivalRegionalModel(firm, model);
        var purchased = new Dictionary<string, long>(StringComparer.Ordinal);
        var missing = new Dictionary<string, long>(StringComparer.Ordinal);
        if (active is { Retail.Closed: true } && active.Month == GameMonth) {
            string vendor = RivalTechCompany(firm.Name);
            foreach (var row in active.DesktopDemandByProduct[sku]) {
                string region = row.Quote.Region;
                if (row.Quote.VendorId != vendor || !DmRetailManaged(region, sku) ||
                    !active.Retail.PublicListings.TryGetValue((region, sku), out var listing) ||
                    listing.Kind != DmExposureProductKind.Hardware || listing.VendorId != vendor || listing.UnitMinor != row.Quote.UnitMinor) continue;
                purchased[region] = checked(purchased.GetValueOrDefault(region) + (row.Counts.Purchased ?? 0));
                missing[region] = checked(missing.GetValueOrDefault(region) + (row.Counts.Stockout ?? 0));
            }
        }

        bool marketObserved = purchased.Count != 0 || missing.Count != 0;
        long sales = 0, orders = 0, stockCredit = 0, pipelineCredit = 0;
        string hub = F21RivalFactoryRegion(firm);
        long latestArrival = (long)GameMonth + close.Lead;
        foreach (string region in purchased.Keys.Union(missing.Keys, StringComparer.Ordinal)) {
            long sold = purchased.GetValueOrDefault(region);
            long demand = checked(sold + missing.GetValueOrDefault(region));
            if (demand <= 0) continue;
            long stock = firm.Manufacturing.Dealers.Shelves.Where(lot => lot.Device == model.Id && lot.Region == region && lot.Units > 0)
                .Sum(lot => (long)lot.Units);
            if (model.Inventory > 0 && FixF21HardwareOrigin.ValidStock(model)) {
                stock += model.StockOrigins == null ? (region == hub ? model.Inventory : 0) : model.StockOrigins
                    .Where(lot => (lot.ClearedRegion ?? hub) == region).Sum(lot => (long)lot.Units);
            }
            long pipeline = model.InTransit.Where(lot => (lot.ClearedRegion ?? hub) == region && lot.Cost > 0 &&
                (lot.OwnLine || lot.FoundryPurchase != null) && lot.ValidFoundryPurchase(GameMonth) &&
                lot.DueMonth <= latestArrival).Sum(lot => (long)lot.Units);
            sales = checked(sales + sold);
            orders = checked(orders + demand);
            stockCredit = checked(stockCredit + Math.Min(demand, stock));
            pipelineCredit = checked(pipelineCredit + Math.Min(Math.Max(0, demand - stock), pipeline));
        }
        result = close with { Sales = (int)Math.Min(sales, int.MaxValue), Orders = (int)Math.Min(orders, int.MaxValue),
            DmDesktop = true,
            Observed = model.FirstSale != null, Recent = marketObserved, SoldThisMonth = marketObserved,
            DemandAverage = 0, UnfilledAverage = 0, SalesMonths = 1, Stock = stockCredit, Pipeline = pipelineCredit };
        return true;
    }
}
