using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal void ApplyGameImports(GameProject game, GameSalesAccount account, int month, StudioGameSeller seller,
        List<GameRegionOrder> orders)
    {
        if (!HasIndustryCampaign || Empire.RegionLock) return;
        var inventory = GameTradeState(game, account, seller);
        double PhysicalShare(Platform form, string variant, string region)
        {
            var target = GameOrderTarget(game, game.PlatformTarget, form, variant);
            string owner = seller == null ? F02Player : F02Owner(seller.Owner);
            var sku = TradeSkuFor(inventory, form, target, month);
            return B02GameRouteApproved(game, owner, region, form, month, target, sku.Medium) ?
                B02RegionalPhysicalShare(game, B02TradeInventory(game, inventory, form), owner, region, form, target, sku.Medium,
                    GameReleasePricing.At(game, account, month).Model, month) : 0;
        }
        var outlets = orders.Where(o => o.Units > 0 && o.Price > 0 && PhysicalShare(o.Platform, o.Variant, o.Region) > 0)
            .OrderBy(o => o.Price).ThenBy(o => o.Region, StringComparer.Ordinal).ToLookup(o => (o.Platform, o.Variant));
        for (int index = 0; index < orders.Count; index++)
        {
            var row = orders[index];
            var source = outlets[(row.Platform, row.Variant)].FirstOrDefault();
            if (source == null || source.Region == row.Region) continue;
            double destination = row.Price;
            double Connectivity(string id) => PopulationRegion(id)?.GrayCapacity ?? OpeningRegionalRules.Regions.First(r => r.Id == id).Gray;
            double friction = FixF04MarketRules.Value("physicalImportsFriction");
            double fraction = FixF04MarketRules.ImportShare(destination, source.Price, friction,
                Math.Sqrt(Connectivity(row.Region) * Connectivity(source.Region)), locked: false);
            double imports = row.Units * PhysicalShare(row.Platform, row.Variant, row.Region) * fraction;
            if (imports > 0) orders[index] = row with
            {
                Gross = Math.Max(0, row.Gross - imports * (destination - source.Price)),
                ImportSource = source.Region,
                ImportPrice = source.Price,
                Imported = imports
            };
        }
    }
}
