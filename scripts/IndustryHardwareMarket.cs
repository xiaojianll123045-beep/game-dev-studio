using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record IndustryHardwareOffer(string Id, double Performance, double Value, double Ecosystem, double PriceRatio, double Fatigue = 0, double ChannelSpend = 0, double Following = 0, double AnnouncedWait = 0)
{
    internal double Catalog { get; init; }
    internal double CatalogPerformance { get; init; }
    internal double EcosystemSdk { get; init; }
    internal double EcosystemRetention { get; init; } = 1;
    internal bool RequiresCatalog { get; init; }
    internal double CatalogReach => RequiresCatalog ? .07 + .93 * (1 - Math.Exp(-4 * Catalog)) : 1;

    internal IndustryHardwareOffer WithCatalog(double catalog)
    {
        catalog = Math.Max(0, catalog);
        double sdkWeight = RequiresCatalog ? .10 + .60 * (1 - Math.Exp(-4 * catalog)) : .70;
        double baseline = RequiresCatalog ? .03 : .25;
        return this with { Catalog = catalog, Ecosystem = (baseline + sdkWeight * EcosystemSdk + .75 * catalog) *
            EcosystemRetention * (1 - .55 * Fatigue) };
    }
}
internal sealed record IndustryHardwareDemand(double Performance, double Experience);
internal sealed record IndustryHardwareMarket(Dictionary<string, IndustryHardwareDemand> Shares, IndustryHardwareDemand Wait,
    int PerformancePool, int ExperiencePool)
{
    internal Dictionary<string,int> OrderOverrides { get; init; }
    internal int Orders(string id) => OrderOverrides?.GetValueOrDefault(id) ??
        (int)Math.Floor(PerformancePool * Shares[id].Performance + ExperiencePool * Shares[id].Experience);
}

internal static class IndustryHardwareMarkets
{
    internal static double EconomyBudget(string economy, int year) => EconomyHardware.Budget(economy, year);

    internal static bool TradeAdmitted(string origin, string destination, int year, string product = "hardware")
    {
        var route = EconomyTrade.Route(origin, destination, year, product);
        return !route.Blocked && route.Access > 0;
    }

    internal static IndustryHardwareMarket Allocate(IReadOnlyList<IndustryHardwareOffer> offers, int year, int month,
        IndustryMarketPeriod? period = null, bool consoleCrash = false, string region = "NA")
    {
        var shelf = offers.OrderBy(o => o.Id, StringComparer.Ordinal).ToArray();
        var candidates = shelf.Select(o => {
            double capacity = period?.Rules.Capacity(o.ChannelSpend, o.Following) ?? 0;
            double reach = period is { } era ? era.Reachable(capacity) / era.Potential : 1;
            double peer = Math.Clamp(50 + 50 * (o.Value - 1.25 / (.45 + o.PriceRatio)), 0, 100);
            double price = Math.Max(0, o.PriceRatio);
            return new RegionalMarketOffer(o.Id, Math.Max(1e-9, Math.Pow(2, o.Performance) - 1), price, 1,
                o.Ecosystem, peer, peer, peer, 12)
            {
                Fatigue = o.Fatigue,
                Reach = reach * o.CatalogReach * (1 - Math.Clamp(o.AnnouncedWait, 0, 1)),
            };
        }).ToArray();
        var performance = RegionalMarket.Settle(region, year, month, MarketBuyer.HardwarePerformance, 1, candidates);
        var value = RegionalMarket.Settle(region, year, month, MarketBuyer.HardwareValue, 1, candidates);
        var experience = RegionalMarket.Settle(region, year, month, MarketBuyer.HardwareExperience, 1, candidates);
        // Maintain the two legacy audit buckets. The experience bucket now contains its value and experience cohorts.
        // Numeric v1 §5.2 gives no population split for these two segments.
        double Retained(double share) => consoleCrash ? share / (share + (1 - share) * 2.4) : share;
        var shares = shelf.ToDictionary(o => o.Id, o => new IndustryHardwareDemand(
            performance.Orders[o.Id].Share, (value.Orders[o.Id].Share + experience.Orders[o.Id].Share) / 2));
        double perfSold = shares.Values.Sum(o => o.Performance), expSold = shares.Values.Sum(o => o.Experience);
        double perfFactor = perfSold > 0 ? Retained(perfSold) / perfSold : 1;
        double expFactor = expSold > 0 ? Retained(expSold) / expSold : 1;
        if (consoleCrash)
            foreach (var id in shares.Keys.ToArray()) shares[id] = new(shares[id].Performance * perfFactor, shares[id].Experience * expFactor);
        double scale = (period?.Potential ?? (1 + .065 * Math.Clamp(year - 1986, 0, 75))) * (month % 12 == 11 ? 1.4 : 1);
        return new(shares, new(Math.Max(0, 1 - perfSold * perfFactor), Math.Max(0, 1 - expSold * expFactor)), (int)(300 * scale), (int)(650 * scale));
    }

    internal static IndustryHardwareOffer Offer(string id, IndustryHardwareBlueprint b, IndustryHardwareQuote q,
        IndustryHardwareLimits tech, double fatigue, double catalog)
    {
        double ratio = q.Retail / q.Envelope.Price;
        double capability = Math.Log2(1 + q.Performance / (12 * Math.Pow(1.47, tech.Architecture - 1)));
        double portability = b.Form is IndustryDevice.Handheld or IndustryDevice.Touch ? .6 * (1 - q.Watts / (2 * q.Envelope.Watts)) : 0;
        double value = 1.25 / (.45 + ratio) + portability;
        return new IndustryHardwareOffer(id, capability, value, 0, ratio, fatigue)
        {
            CatalogPerformance = q.Performance,
            EcosystemSdk = tech.Sdk,
            EcosystemRetention = q.Retention,
            RequiresCatalog = b.Workstation || IndustryHardwareDesign.IsPlatform(b.Form)
        }.WithCatalog(catalog);
    }

    // Hold the competitive shelf constant and change one attribute at a time. Integer deltas telescope to booked orders.
    internal static void Attribute(IndustryHardwareSale sale, IReadOnlyList<IndustryHardwareOffer> offers, IndustryHardwareOffer actual,
        double sdk, int year, IndustryMarketPeriod? period = null)
    {
        int OrdersAt(IndustryHardwareOffer alternative)
        {
            var market = Allocate(offers.Select(o => o.Id == actual.Id ? alternative : o).ToArray(), year, sale.Month, period);
            var share = market.Shares[actual.Id];
            return (int)Math.Floor(share.Performance * sale.PerformancePool + share.Experience * sale.ExperiencePool);
        }
        var rested = actual with { Fatigue = 0, Ecosystem = actual.Ecosystem / (1 - .55 * actual.Fatigue) };
        var baselineSdk = rested.RequiresCatalog
            ? (rested with { EcosystemSdk = 0 }).WithCatalog(rested.Catalog)
            : rested with { Ecosystem = Math.Max(0, rested.Ecosystem - .7 * sdk) };
        var neutral = baselineSdk with { PriceRatio = 1, Value = baselineSdk.Value - 1.25 / (.45 + actual.PriceRatio) + 1.25 / 1.45 };
        sale.NeutralOrders = OrdersAt(neutral);
        int withPrice = OrdersAt(baselineSdk), withSdk = OrdersAt(rested);
        sale.PriceEffect = withPrice - sale.NeutralOrders;
        sale.SdkEffect = withSdk - withPrice;
        sale.FatigueEffect = sale.Orders - withSdk;
    }

    internal static void Sell(IndustryHardwareProduct p, IndustryHardwareSale s, IndustryHardwareQuote q, double catalog,
        double sdk, double softwareShare, bool commercial = false, int dealerUnits = 0, double dealerBasis = 0)
    {
        int direct = Math.Min(s.Orders - dealerUnits, p.Inventory);
        s.Units = direct + dealerUnits;
        s.HardwareBasis = direct * StockUnitBasis(p) + dealerBasis;
        s.Alpha = q.Alpha;
        s.Beta = q.Beta;
        s.Players = InstalledPlayers(p, s, s.Units, commercial);
        // A peripheral or a component can earn a hardware margin but does not install a new software platform.
        s.Tie = !commercial && IndustryHardwareDesign.IsPlatform(p.Blueprint.Form) ? catalog * (1 + 2 * sdk) * q.Retention * (1 - .55 * IndustryHardwareDesign.RemainingFatigue(p, s.Month)) : 0;
        // The campaign books software against surviving cohorts after launch bundle claims.
        s.HardwareGross = s.Units * q.Retail;

        RemoveStock(p, direct);
        p.ShippedUnits += s.Units;
        p.PlayerUnits += s.Players;
        p.LastSale = s;
    }

    internal static double StockUnitBasis(IndustryHardwareProduct p) => p.InventoryUnitBom > 0 || p.Inventory == 0
        ? p.InventoryUnitBom : p.InventoryValue / p.Inventory;

    internal static void RemoveStock(IndustryHardwareProduct p, int units)
    {
        if (units == 0) return;
        FixF21HardwareOrigin.Remove(p, units);
        p.InventoryValue *= 1 - units / (double)p.Inventory;
        p.Inventory -= units;
    }

    private static int InstalledPlayers(IndustryHardwareProduct p, IndustryHardwareSale sale, int sold, bool commercial) =>
        commercial || !IndustryHardwareDesign.HasPlayerInstallBase(p.Blueprint.Form) ? 0 : (int)Math.Floor(sold * (1 - sale.Alpha));

    internal static int SellCut(IndustryHardwareProduct p, IndustryHardwareSale sale, IndustryHardwareQuote quote, int orders,
        bool commercial, Func<double> balance, Func<double,bool> pay, Action<double> earn, double price)
    {
        var book = p.BinBook;
        var row = book.At(sale.Month);
        row.FlagSold = sale.Units;
        row.FlagPrice = quote.Retail;
        row.FlagRevenue = sale.HardwareGross;
        row.FlagStock = p.Inventory;
        double openingBasis = row.ReleasedBasis, openingFinishing = row.Finishing;
        int cut = book.Sell(sale.Month, price, orders, balance, pay, earn);
        int players = InstalledPlayers(p, sale, cut, commercial);
        sale.CutOrders = orders;
        sale.Orders += orders;
        sale.Units += cut;
        sale.Players += players;
        sale.HardwareGross += cut * price;
        double finishing = row.Finishing - openingFinishing;
        sale.HardwareBasis += row.ReleasedBasis - openingBasis + finishing;
        sale.ProductionCost += finishing;
        p.ShippedUnits += cut;
        p.PlayerUnits += players;
        return cut;
    }

    // Older receipts predate the basis snapshot. Continue to read them at their recorded SKU cost.
    internal static double SettledBasis(IndustryHardwareProduct p, IndustryHardwareSale sale)
    {
        if (sale.HardwareBasis is double basis) return basis;
        var cut = p.BinBook.Months.GetValueOrDefault(sale.Month);
        return (sale.Units - (cut?.Sold ?? 0)) * StockUnitBasis(p) + (cut?.ReleasedBasis ?? 0) + (cut?.Finishing ?? 0);
    }
}
