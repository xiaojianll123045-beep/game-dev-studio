#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private const string DmProbeRegion = "NA";
    private const string DmProbeOtherRegion = "EU";
    private static void DmProbeCheck(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private void DmProbeOpen(int month)
    {
        GameMonth = month;
        var wallet = HouseholdWallet.Open([10_000_000, 10_000_000, 10_000_000], 1);
        Industry.HouseholdBook = new(month, new(StringComparer.Ordinal)
        {
            [DmProbeRegion] = wallet,
            [DmProbeOtherRegion] = HouseholdWallet.Open([10_000_000, 10_000_000, 10_000_000], 1)
        });
        DynamicMarketMonth = new(month, 1211) { Retail = new() { Offers = new(StringComparer.Ordinal) } };
    }

    private DmCohortGroup DmProbeHousehold(string id, string hardware, string system, int major, int units,
        string region = DmProbeRegion, string economy = null)
    {
        var layer = new DmCohortLayer { Id = id, RootId = id, Count = units, WalletMinor = 50_000, TimeMinutes = 180 };
        layer.Devices.Add("pc", new("pc", Platform.PC.ToString(), system, hardware, major));
        // These fixture economies are market region IDs, including NA (also the ISO code for Namibia).
        var group = new DmCohortGroup
        {
            Id = id, EconomyId = economy ?? region, ClassId = "1", PurposeId = "household",
            CurrencyId = DmRetailCurrency, HardConstraintId = economy == null ? "legacy-region" : "", Layers = [layer]
        };
        DmProbeCheck(DmCohortGroupRegion(group) == region, $"household {id} does not map to market {region}");
        DynamicMarket.Cohorts.Groups.Add(group);
        return group;
    }

    private void DmProbeIntent(DmRetailOffer offer, DmCohortGroup group, DmCohortLayer layer)
    {
        var retail = DynamicMarketMonth.Retail;
        var key = (offer.Region, offer.ProductId);
        retail.Offers.TryAdd(offer.Key, offer);
        retail.Managed.Add(key);
        if (!retail.Intents.TryGetValue(key, out var intents)) retail.Intents.Add(key, intents = new());
        intents.Add(new(new(group, layer), offer, layer.Count, 0));
    }

    internal object RunDmB04Probe()
    {
        const int first = 1, units = 100;
        const string hardware = "qa-dm-b04-pc";
        var system = new SoftwareSystemSupport("WIN", 0);
        DmProbeOpen(first);
        var buy = Make("buy", SoftwareMode.Buyout, 40);
        var free = Make("free", SoftwareMode.Free, 0);
        var sub = Make("sub", SoftwareMode.Subscription, 20);
        var buyers = DmProbeHousehold("qa-buy", hardware, system.SystemId, 0, units);
        var buyersEu = DmProbeHousehold("qa-buy-eu", hardware, system.SystemId, 0, units, DmProbeOtherRegion);
        var freebies = DmProbeHousehold("qa-free", hardware, system.SystemId, 0, units);
        var subscribers = DmProbeHousehold("qa-sub", hardware, system.SystemId, 0, units);
        Intent(buy, buyers, 4000);
        Intent(buy, buyersEu, 4000);
        Intent(free, freebies, 0);
        Intent(sub, subscribers, 2000, term: 1);
        var demand = new[] { DmProbeRegion, DmProbeOtherRegion }.Select(region => new SoftwareRegionalDemand(
            new(region, SoftwareCategory.Media, MarketBuyer.SoftwarePersonal, system, 0, 0, MarketDeviceForm.Computer),
            1500, 0, 1, 0, 0, 1) { UsesObservedAdoption = true }).ToArray();
        var products = new[] { buy, free, sub }.Select(Listing).ToArray();
        var result = CloseSoftwareProductLineMonth(first, demand, products, new(50, .9, 10), null);
        var buyReceipt = Receipt(buy, first);
        var buyEuReceipt = Receipt(buy, first, DmProbeOtherRegion);
        var freeReceipt = Receipt(free, first);
        var subReceipt = Receipt(sub, first);
        var buyLedger = buy.ProductLine.Regions[DmProbeRegion];
        var freeLedger = free.ProductLine.Regions[DmProbeRegion];
        var subLedger = sub.ProductLine.Regions[DmProbeRegion];
        DmProbeCheck(result.Retail.Count == 4 && buyReceipt.Units == units && buyReceipt.UnitMinor == 4000 &&
            buyEuReceipt.Units == units && buyEuReceipt.Id != buyReceipt.Id &&
            Paid(buyEuReceipt, HouseholdUse.Software, DmProbeOtherRegion).Gross == units * 4000 &&
            Rights(buyersEu, buyEuReceipt.Id, true) == units - buy.ProductLine.Regions[DmProbeOtherRegion].Returns,
            "B04 cross-region paid orders missing, collided, or not reconciled");
        DmProbeCheck(buyLedger.Orders == units && buyLedger.Returns > 0 && buyReceipt.RevokedUnits == buyLedger.Returns &&
            Paid(buyReceipt, HouseholdUse.Software).Immediate == buyLedger.Returns * 4000 &&
            Paid(buyReceipt, HouseholdUse.Software).Gross == units * 4000 && Rights(buyers, buyReceipt.Id, true) == units - buyLedger.Returns,
            "B04 refund, authority payment, or net rights mismatch");
        DmProbeCheck(freeReceipt.Units == units && freeReceipt.UnitMinor == 0 && Rights(freebies, freeReceipt.Id, true) == units &&
            freeLedger.Active == units && freeLedger.Received == 0 &&
            !Industry.HouseholdBook.Regions[DmProbeRegion].Payments.ContainsKey($"{HouseholdUse.Software}:{freeReceipt.Id}"), "free license or zero payment mismatch");
        DmProbeCheck(subReceipt.Units == units && Rights(subscribers, subReceipt.Id, true) == units &&
            subscribers.Layers.SelectMany(x => x.Entitlements.Values).Single().EndMonthExclusive == first + 1 &&
            Paid(subReceipt, HouseholdUse.Services).Gross == units * 2000, "subscription signup invoice or term mismatch");
        DmProbeCheck(CloseSoftwareProductLineMonth(first, demand, products, new(50, .9, 10), null).Retail.Count == 0 &&
            DynamicMarket.Retail.Receipts.Count == 4, "same-month B04 replay duplicated the receipts");
        DmProbeOpen(first + 1);
        var original = subscribers.Layers.SelectMany(x => x.Entitlements.Values).Single();
        DmProbeCheck(original.OrderId == subReceipt.Id && original.EndMonthExclusive == first + 1,
            "renewal fixture lost its original term before checkout");
        // The production shelf registers initial purchase and renewal as separate managed SKUs.
        DynamicMarketMonth.Retail.Managed.Add((DmProbeRegion, DmSoftwareSku(sub)));
        Intent(sub, subscribers, 2000, term: 1, renewal: true);
        DmProbeCheck(DmRetailLimit(DmProbeRegion, DmSoftwareRenewal(sub), units, 2000, Platform.PC.ToString(), system.SystemId) == units,
            "renewal fixture has no matching live intent for the original license");
        CloseSoftwareProductLineMonth(first + 1, demand, products, new(50, .9, 10), null);
        var renewed = DynamicMarket.Retail.Receipts.Values.SingleOrDefault(x => x.ProductId == DmSoftwareRenewal(sub));
        DmProbeCheck(renewed != null, "B04 did not post renewal of the eligible paid original receipt");
        var right = subscribers.Layers.SelectMany(x => x.Entitlements.Values).Single();
        DmProbeCheck(renewed.Units == units && right.OrderId == subReceipt.Id && right.EndMonthExclusive == first + 2 &&
            right.RenewalTerms.ContainsKey(renewed.Id) && Paid(renewed, HouseholdUse.Services).Gross == units * 2000 &&
            subLedger.Renewals == units, "B04 renewal must extend original right and bill the renewal receipt once");
        return new { buyReceipt.Units, buyLedger.Returns, free = freeReceipt.Units, signed = subReceipt.Units, renewed = renewed.Units, right.EndMonthExclusive };

        SoftwareRelease Make(string suffix, SoftwareMode mode, int price)
        {
            var plan = new SoftwareProject { DesktopId = "qa-dm-b04-" + suffix, Name = "QA DM B04 " + suffix,
                Mode = mode, Price = price, MonthlyPrice = price, Year = 2010, LaunchDay = 1, Genre = (int)SoftwareCategory.Media,
                ProductLine = new() { LanguageId = "C", Targets = [system] } };
            var release = new SoftwareRelease { Plan = plan, Rating = 83, Bugs = mode == SoftwareMode.Buyout ? 8 : 0 };
            SoftwareProductLine.InitializeRelease(release, 0);
            _software.Library.Add(release);
            return release;
        }
        SoftwareMarketProduct Listing(SoftwareRelease release) => new(release, 30, 0, 50, 50, 1, 1, 0, 0, 1, RegionalPriceTier.Parity,
            OpenRegions: release == buy ? new HashSet<string> { DmProbeRegion, DmProbeOtherRegion } : new HashSet<string> { DmProbeRegion },
            Channels: (_, region, _) => region == DmProbeRegion || release == buy && region == DmProbeOtherRegion
                ? [new(SoftwareChannelKind.Direct, null, "qa", .1, .1, 1, 0, 0)] : [], FirstSalesDay: 1, LastSalesDay: _calendar.Start(first));
        void Intent(SoftwareRelease release, DmCohortGroup group, long price, int term = 0, bool renewal = false)
        {
            var sku = DmSoftwareSku(release);
            DmProbeIntent(new(group.EconomyId, renewal ? DmSoftwareRenewal(release) : sku, "qa-media",
                renewal ? DmExposureProductKind.Renewal : DmExposureProductKind.Software, price)
            { PlatformId = Platform.PC.ToString(), SystemId = system.SystemId, RequiredDeviceId = hardware, LicenseId = sku, TermMonths = term },
                group, group.Layers.Single());
        }
        DmRetailReceipt Receipt(SoftwareRelease release, int month, string region = DmProbeRegion) => DynamicMarket.Retail.Receipts.Values.Single(x =>
            x.ProductId == DmSoftwareSku(release) && x.Month == month && x.Audiences.Single().EconomyId == region);
        HouseholdPayment Paid(DmRetailReceipt receipt, HouseholdUse use, string region = DmProbeRegion) =>
            Industry.HouseholdBook.Regions[region].Payments[$"{use}:{receipt.Id}"];
        long Rights(DmCohortGroup group, string order, bool active) => group.Layers.Where(layer => layer.Entitlements.Values.Any(right =>
            right.OrderId == order && (right.RevokedMonth == null) == active)).Sum(layer => layer.Count);
    }
}
#endif
