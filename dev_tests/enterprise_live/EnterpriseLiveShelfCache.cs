#if DEBUG
using System;
using System.Linq;

public partial class GameManager
{
    internal void EnterpriseQaVerifyShelfCache(int[] pair)
    {
        int month = GameMonth;
        var first = RivalStudio(PopulationById(pair[0]).Name);
        var second = RivalStudio(PopulationById(pair[1]).Name);
        string firstOwner = B04SoftwareChannelOwner(first);
        string secondOwner = B04SoftwareChannelOwner(second);
        string firstHome = StudioOfficeRegion(first) ?? HomeRegion;
        string secondHome = StudioOfficeRegion(second) ?? HomeRegion;
        var accounts = MarketLifecycle.Channels.Accounts;
        string region = RegionalMarket.Regions.First(id => id != firstHome && id != secondHome &&
            !accounts.Any(row => row.OwnerId == firstOwner && row.Kind == MarketChannelKind.Software && row.RegionId == id));
        var account = new MarketChannelAccount { OwnerId = firstOwner, RegionId = region, Kind = MarketChannelKind.Software,
            Enabled = true, PaidThrough = month - 1 };
        const SoftwareCategory category = SoftwareCategory.Office;
        var system = new SoftwareSystemSupport("qa-shelf-cache-system", 1);
        var firstRelease = Release(42, SoftwareMode.Buyout);
        var secondRelease = Release(13, SoftwareMode.Subscription);
        var baselineRelease = Release(27, SoftwareMode.Buyout);
        DmFirmShelf[] shelves = [new(firstRelease, firstOwner, firstHome),
            new(secondRelease, secondOwner, region), new(baselineRelease, SoftwarePlayerOwner, region)];
        var market = new DmFirmExpansionMarket(this, month, shelves);
        var installed = new RivalResearchInstalledMarket(this, month);
        accounts.Add(account);
        try
        {
            var firstRead = market.PublicComparables(first, region);
            var secondRead = market.PublicComparables(second, region);
            EnterpriseLiveProbe.Check(firstRead != null && secondRead != null, "the two real companies enter the frozen shelf batch");
            var opening = firstRead(system, category);
            EnterpriseLiveProbe.Check(ReferenceEquals(opening, secondRead(system, category)) && opening.SequenceEqual(shelves),
                "the second company reuses the first company’s ordered open shelf lookup");
            var before = Compare(shelves);

            B04SetSoftwareChannelStrategy(firstOwner, region, false, account, market);
            var closed = Compare(shelves.Skip(1).ToArray());
            EnterpriseLiveProbe.Check(!account.Enabled && before.Competitors == closed.Competitors + 1 &&
                before.BuyoutPrices.Length == closed.BuyoutPrices.Length + 1,
                "the first company’s paid shelf disappears from the second company’s same-month inputs");

            B04SetSoftwareChannelStrategy(firstOwner, region, true, account, market);
            var reopened = Compare(shelves);
            EnterpriseLiveProbe.Check(account.Enabled && reopened.BuyoutPrices.SequenceEqual(before.BuyoutPrices),
                "the second company sees the reopened paid shelf in the same month");
            Godot.GD.Print($"ENTERPRISE_LIVE SHELF_CACHE M{month} region={region} companies={pair[0]},{pair[1]} open={before.Competitors} closed={closed.Competitors} reopened={reopened.Competitors}");

            DmFirmMarketSlice Compare(DmFirmShelf[] expected)
            {
                var cachedShelves = secondRead(system, category);
                var directShelves = DmFirmComparableShelves(shelves, region, month - 1, system, category);
                EnterpriseLiveProbe.Check(cachedShelves.SequenceEqual(directShelves) && directShelves.SequenceEqual(expected),
                    "cached shelves match an uncached scan in catalog order");
                var cached = DmFirmObserve(region, system, category, installed, shelves, [], secondRelease, secondOwner, cachedShelves);
                var direct = DmFirmObserve(region, system, category, installed, shelves, [], secondRelease, secondOwner);
                EnterpriseLiveProbe.Check(cached.BuyoutSpend == direct.BuyoutSpend && cached.SubscriptionSpend == direct.SubscriptionSpend &&
                    cached.CompatibleDevices.Equals(direct.CompatibleDevices) && cached.Competitors == direct.Competitors &&
                    cached.Competitors == expected.Length - 1 && cached.BuyoutPrices.SequenceEqual(direct.BuyoutPrices) &&
                    cached.SubscriptionPrices.SequenceEqual(direct.SubscriptionPrices),
                    "the second company’s cached and direct market slices agree after owner exclusion");
                return cached;
            }
        }
        finally { accounts.Remove(account); }

        SoftwareRelease Release(int price, SoftwareMode mode) => new() {
            Plan = new() { Genre = (int)category, Mode = mode, Price = price, MonthlyPrice = price, ProductLine = new() },
            ProductLine = new() { SupportedSystems = [system] }
        };
    }
}
#endif
