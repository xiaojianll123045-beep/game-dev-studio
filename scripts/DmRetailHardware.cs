using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private void CollectDmRetailHardwareOffers(List<DmRetailOffer> offers)
    {
        void Add(IndustryHardwareProduct product, IndustryHardwareQuote quote, string id, double price,
            string vendor, bool player, IndustryRivalFirm firm = null)
        {
            var form = MarketForm(product.Blueprint.Form) switch
            {
                MarketDeviceForm.Computer => Platform.PC,
                MarketDeviceForm.Mobile => Platform.Mobile,
                _ => Platform.Console
            };
            bool checkedFallback = false;
            (string System, int Major)? fallbackSystem = null;
            foreach (string region in RegionalMarket.Regions)
            {
                if (!HardwareSafetyMarketOpen(product, region, firm) || !HouseholdConsoleReady(product, firm, region)) continue;
                var preload = DealerShipmentPreload(product, FixF10HardwareRoot(id), vendor, region);
                if (preload == null && !checkedFallback)
                {
                    fallbackSystem = HardwareFallbackSystem(product, vendor);
                    checkedFallback = true;
                }
                var fallback = preload == null ? fallbackSystem : null;
                double localPrice = player ? price * RegionPrice(region) : price;
                if (!double.IsFinite(localPrice) || localPrice < .01 || localPrice > int.MaxValue) continue;
                offers.Add(new(region, id, "hardware", DmExposureProductKind.Hardware, EcoGameSales.Cents(1, localPrice))
                {
                    PlatformId = form.ToString(), DeviceId = id, LicenseId = id, VendorId = vendor,
                    InstalledSystemId = preload?.SystemId ?? fallback?.System,
                    InstalledSystemMajor = preload?.MajorVersion ?? fallback?.Major ?? 0,
                    Coverage = region == HomeRegion ? .75 : .35, ActualQuality = Math.Clamp(quote.Performance / 100d, 0, 1)
                });
            }
        }
        foreach (var product in Hardware.Products.Where(p => !p.Retired && !p.Blueprint.Workstation &&
            HardwareSegment(p.Blueprint) == 0 && p.LaunchMonth <= GameMonth && p.RespinDue <= 0 && p.F13Service.Incident == null))
        {
            string id = RivalHardwareId(product);
            // Dealer lots settle independently inside the regional quote and keep their existing authority.
            if (Channels.Shelves.Any(lot => lot.Device == product.Id && lot.Units > 0) ||
                Channels.Awards.Any(award => award.Won && award.Bid.Item == id && GameMonth >= award.Bid.Close && GameMonth - award.Bid.Close < 3)) continue;
            if (product.ShippedUnits == 0 && HardwareFirstShipmentError(product).Length > 0) continue;
            var quote = HardwareQuote(product.Blueprint, HardwareEfficiency(product.Blueprint), product.CrossArchitecture);
            Add(product, quote, id, quote.Retail, PlayerTechCompany, true);
            if (!product.Blueprint.Binning || !product.BinBook.Listed) continue;
            var flagship = PlayerHardwareOffer(id, product.Blueprint, quote, HardwareLimits, 0, 0);
            var cut = EngineeringCutOffer(flagship, product, quote);
            Add(product, quote, EngineeringCutId(id), cut.PriceRatio * quote.Envelope.Price, PlayerTechCompany, true);
        }
        foreach (var sku in ReadRivalRetailShelf().Where(s => HardwareSegment(s.Product.Blueprint) == 0 && !s.Product.Blueprint.Workstation))
        {
            string model = RivalRegionalModel(sku.Firm, sku.Product);
            string company = RivalTechCompany(sku.Firm.Name);
            if (sku.ListFlagship) Add(sku.Product, sku.Quote, model, sku.Quote.Retail, company, false, sku.Firm);
            if (sku.Cut != null) Add(sku.Product, sku.Quote, EngineeringCutId(model),
                sku.Cut.PriceRatio * sku.Quote.Envelope.Price, company, false, sku.Firm);
        }
    }

    private int DmRetailHardwareDemand(string region, string product, int legacy, double price)
    {
        if (!DmRetailManaged(region, product)) return legacy;
        long ticket = EcoGameSales.Cents(1, price);
        if (ticket <= 0) return 0;
        return DmRetailHardwareFunding(region, product, int.MaxValue, ticket).Units;
    }

    private DmRetailHardwareCheckout DmRetailHardwareFunding(string region, string product, int requested, long ticket,
        string paymentId = null, bool includeSlices = false)
    {
        var active = DynamicMarketMonth;
        // The evidence path can read an existing allowance without opening or expanding a book.
        var book = includeSlices ? Industry.HouseholdBook : null;
        var wallet = book != null && book.Month == active?.Month ? book.Regions.GetValueOrDefault(region) : null;
        if (includeSlices && wallet == null) return new(paymentId, 0, ticket, 0, []);
        long free = wallet?.Available(HouseholdUse.Hardware) ?? HouseholdAvailableCents(region, GameMonth, HouseholdUse.Hardware);
        long protectedCash = wallet?.HardwareSavingsAvailable ?? HouseholdHardwareSavingsAvailable(region, GameMonth);
#if DEBUG
        bool observe = !includeSlices && paymentId == null && ActiveDmHardwareChannels != null;
        long selected = 0, executable = 0;
        if (observe && active?.Retail is { } retail && retail.Intents.TryGetValue((region, product), out var intents))
            foreach (var intent in intents)
                if (intent.Offer.Kind == DmExposureProductKind.Hardware && intent.Offer.UnitMinor == ticket)
                    selected += Math.Max(0, intent.Remaining);
#endif
        int units = 0;
        long savings = 0;
        var accepted = paymentId != null || includeSlices ? new List<DmRetailCheckoutSlice>() : null;
        foreach (var slice in DmRetailCheckoutSlices(active, region, product, ticket))
        {
            if (units == requested) break;
            if (slice.Intent.Offer.Kind != DmExposureProductKind.Hardware) continue;
#if DEBUG
            if (observe) executable += slice.Units;
#endif
            long fromSavings = slice.Payment.SavingsMinor;
            long fromWallet = slice.Payment.OrdinaryMinor;
            long paid = Math.Min(Math.Min(requested - units, slice.Units), Math.Min(fromSavings == 0 ? long.MaxValue : protectedCash / fromSavings,
                fromWallet == 0 ? long.MaxValue : free / fromWallet));
            if (paid <= 0) continue;
            accepted?.Add(slice with { Units = paid });
            units += (int)paid;
            long thisSavings = checked(paid * fromSavings);
            protectedCash -= thisSavings;
            savings += thisSavings;
            free -= paid * fromWallet;
        }
#if DEBUG
        if (observe) ObserveDmHardwareFunding(product, region, ticket, selected, executable, units);
#endif
        return new(paymentId, units, ticket, savings, accepted);
    }

    private void BookDmRetailHardwarePayment(string region, string product, string ledgerId, int units, double price)
    {
        if (units <= 0) return;
        if (!DmRetailManaged(region, product))
        {
            ChargeDeviceRetail(region, ledgerId, units * price);
            return;
        }
        long unitMinor = EcoGameSales.Cents(1, price);
        var checkouts = DynamicMarketMonth.Retail.HardwareCheckouts;
        var key = (region, product);
        if (checkouts.TryGetValue(key, out var pending))
        {
            if (pending.PaymentId != ledgerId || pending.Units != units || pending.UnitMinor != unitMinor)
                throw new InvalidOperationException("Conflicting hardware checkout replay");
            return;
        }
        var wallet = HouseholdFor(region, GameMonth);
        if (wallet.Payments.TryGetValue($"{HouseholdUse.Hardware}:{ledgerId}", out var prior))
        {
            if (prior.Gross != checked(units * unitMinor)) throw new InvalidOperationException("Conflicting hardware payment replay");
            return;
        }
        var funding = DmRetailHardwareFunding(region, product, units, unitMinor, ledgerId);
        if (funding.Units != units)
        {
#if DEBUG
            if (DmHardwareChannel(product, region) is { } row && row.Quote.UnitMinor == unitMinor &&
                ActiveDmHardwareChannels is { } trace)
            {
                row.CheckoutFailure = "checkout_funding_changed";
                trace.Sampled = true;
                EmitDmHardwareChannels(trace, "provisional");
            }
#endif
            throw new InvalidOperationException("Hardware checkout lost its authorized funding");
        }
        checkouts.Add(key, funding);
    }

    private void DmRetailHardwareDelivered(string region, string product, string route, int units, double price)
    {
        if (!DmRetailManaged(region, product) || units <= 0) return;
        string receipt = DmExposurePools.Key("hardware", DmExposurePools.Number(GameMonth), region, product, route);
        long ticket = EcoGameSales.Cents(1, price);
#if DEBUG
        var row = DmHardwareChannel(product, region);
        if (row?.Quote.UnitMinor == ticket) row.DeliveryEntered = true;
#endif
        DmRetailDelivered(region, product, receipt, units, ticket);
#if DEBUG
        if (row != null && row.Quote.UnitMinor == ticket &&
            DynamicMarket.Retail.Receipts.TryGetValue(receipt, out var posted) && posted.Month == GameMonth &&
            posted.ProductId == product && posted.Region == region && posted.VendorId == row.Quote.VendorId &&
            posted.UnitMinor == ticket)
            row.Delivered = posted.Units;
#endif
    }

    private double DmRetailHardwareCashPrice(string region, string product, double price) => DmRetailManaged(region, product)
        ? EcoGameSales.Cents(1, price) / 100d : price;
}
