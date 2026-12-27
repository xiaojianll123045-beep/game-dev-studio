using System;

internal static class EconomyHardware
{
    // Affordability multiplier for household hardware demand; institutional demand is a separate floor.
    internal static double Budget(string economyCode, int year)
    {
        var y = EconomyData.Get(economyCode, year);
        double household = y.Low * y.LowShare + y.Middle * y.MiddleShare + y.High * y.HighShare;
        double users = Math.Max(1, y.Computers);
        return Math.Clamp((household * .6 + y.PcPower * .4) / Math.Max(0.25, users / Math.Max(1d, y.Population) * 4), .05, 2.0);
    }
    internal static double RegionalBudget(string region, int year) =>
        Budget(EconomicRegionCatalog.DefaultEconomy(region) ?? EconomyData.Default(region), year);
    internal static double Affordability(EconomyYear row, double price)
    {
        if (row == null || !double.IsFinite(price) || price < 0 || !double.IsFinite(row.PcPower) || row.PcPower <= 0) return 0;
        double basePrice = Math.Max(1, price / row.PcPower);
        double low = Math.Clamp(row.Low / basePrice, 0, 1);
        double middle = Math.Clamp(row.Middle / basePrice, 0, 1);
        double high = Math.Clamp(row.High / basePrice, 0, 1);
        return Math.Clamp(low * row.LowShare + middle * row.MiddleShare + high * row.HighShare, 0, 1);
    }
    internal static bool Admits(string origin, string destination, int year, out EconomyRoute route)
    {
        route = EconomyTrade.Route(origin, destination, year, "hardware");
        return !route.Blocked && route.Access > 0;
    }

    internal static double MarketFactor(string region, string origin, int year, double price)
    {
        var economies = EconomicRegionCatalog.Economies(region);
        if (economies.Count == 0) economies = new[] { new EconomyInfo(EconomyData.Default(region), region, region) };
        double weighted = 0, users = 0;
        foreach (var e in economies)
        {
            var y = EconomyData.Get(e.Code, year);
            if (y.Computers <= 0) continue;
            users += y.Computers;
            var route = EconomyTrade.Route(origin, e.Code, year, "hardware");
            if (route.Blocked || route.Access <= 0) continue;
            double affordability = Affordability(y, price);
            weighted += y.Computers * affordability * route.Access;
        }
        return users > 0 ? Math.Clamp(weighted / users, 0, 1) : 0;
    }
}
