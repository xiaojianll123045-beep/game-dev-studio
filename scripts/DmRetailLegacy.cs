using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal void AttachDmRetailLegacyGame(GameProject game, GameSalesReceipt receipt)
    {
        if (DynamicMarketMonth is not { } active || active.Month != receipt.Month ||
            active.Retail is not { Closed: false } retail || receipt.Pricing.Model != PriceModel.BuyToPlay ||
            receipt.Trade is not { } trade) return;
        for (int i = 0; i < trade.Lines.Length; i++)
        {
            var line = trade.Lines[i];
            if (line.DmOfferKey != null || line.Paid <= 0 || line.Refunds != 0 || line.Used != 0 ||
                line.Preorders != 0 || line.ImportSource != null || line.ConsumerAuthorizations is not { Length: > 0 } slices ||
                string.IsNullOrEmpty(line.B01Device) || slices.Sum(slice => (long)slice.Units) != line.Paid ||
                !DmRetailHasLegacyBuyerLinks(line)) continue;
            string id = EcoGameSales.Key(game.DesktopId, receipt.Month, i);
            if (DynamicMarket.Retail.Receipts.ContainsKey(id)) continue;
            long ticket = EcoGameSales.Cents(1, line.Price);
            var quotes = retail.Offers.Values.Where(quote => quote.ProductId == game.DesktopId && quote.Region == line.Region &&
                quote.Kind == DmExposureProductKind.Content && quote.PlatformId == line.Sku.Form.ToString() &&
                quote.RequiredDeviceId == line.B01Device && quote.SystemId == line.B01System && quote.SystemMajor == line.B01SystemMajor &&
                quote.UnitMinor == ticket && quote.OnSale && quote.HouseholdRetail).Take(2).ToArray();
            if (quotes.Length != 1 || ticket <= 0 || slices.Any(slice => slice.Pool.Region != line.Region ||
                slice.Pool.BusinessMonth != active.Month || slice.UnitCents != ticket || !slice.Wallet.HasCapture(slice.Purchase))) continue;
            var offer = quotes[0];
            var buyers = new List<DmRetailLayer>();
            foreach (var slice in slices)
            {
                var proof = line.DmLegacyBuyers.Single(link => link.Purchase == slice.Purchase);
                var group = DynamicMarket.Cohorts.Groups.Find(group => group.Id == proof.GroupId &&
                    DmCohortGroupRegion(group) == line.Region && group.ClassId == DmExposurePools.Number(slice.Pool.IncomeBand));
                var layer = group?.Layers.Find(layer => layer.Id == proof.LayerId && layer.Count == slice.Units);
                if (layer == null || !layer.Devices.TryGetValue(proof.DeviceId, out var device) ||
                    device.HardwareId != line.B01Device || !DmRetailDeviceMatches(device, offer) ||
                    !DmRetailEligibility(layer, offer, active.Month).Eligible) break;
                buyers.Add(new(group, layer));
            }
            if (buyers.Count != slices.Length) continue;
            var audience = new List<DmRetailAudience>();
            var payers = new List<DmRetailPayerSlice>();
            foreach (var buyer in buyers)
            {
                var layer = buyer.Layer;
                var action = DmRetailDeliveryAction(layer, offer, id, active.Month);
                var delivered = DmCohortService.PlanFulfilment(layer, layer.Count, layer.Count, action, unchecked((uint)active.Seed),
                    active.Month, "legacy-paid-attachment", 0, id);
                if (delivered.Units != layer.Count) throw new InvalidOperationException("Paid legacy entitlement could not be reconciled");
                ReplaceDmRetailLayer(buyer, delivered.Delivered, delivered.Unselected);
                audience.Add(new(buyer.Group.EconomyId, buyer.Group.ClassId, delivered.Units));
                foreach (var span in DmCountryUnits.Households(delivered.Delivered))
                    payers.Add(new(buyer.Group.EconomyId, buyer.Group.CurrencyId, span, ticket, 0));
            }
            DynamicMarket.Retail.Receipts.Add(id, new(id, game.DesktopId, offer.CategoryId, active.Month, line.Paid, ticket)
            {
                Source = "legacy-paid", Region = line.Region, CashUse = DmUnitCashUse.Games, Payers = payers,
                VendorId = offer.VendorId, Content = true, Audiences = audience
                    .GroupBy(a => (a.EconomyId, a.ClassId)).Select(rows => new DmRetailAudience(rows.Key.EconomyId, rows.Key.ClassId, rows.Sum(a => a.Units))).ToList(),
                UseProfile = offer.ActualQuality is double quality ? new(offer.ProductId, offer.CategoryId, offer.License, offer.SeriesId,
                    offer.VendorId, offer.StudioId, offer.PlatformId, offer.SystemId, offer.SystemMajor, offer.RequiredDeviceId, quality) : null
            });
        }
    }

    private static bool DmRetailHasLegacyBuyerLinks(GameTradeLine line) =>
        line.DmLegacyBuyers is { Length: > 0 } links && line.ConsumerAuthorizations is { Length: > 0 } paid &&
        links.Length == paid.Length && links.Select(link => (link.GroupId, link.LayerId)).Distinct().Count() == links.Length &&
        links.Select(link => link.Purchase).Distinct().Count() == links.Length && paid.All(slice => links.Any(link => link.Purchase == slice.Purchase));
}
