using System;

// All scales are in units of the January 1980 buyer pool. Money is in constant cash units.
internal sealed record IndustryMarketGrowth(double TargetScale, double TargetYears, double CeilingScale,
    double OrganicCapacity, double SpendPerMarket, double FollowersPerMarket, double RivalMonthlyUnitsPerWorker)
{
    internal void Validate()
    {
        if (!(TargetScale is > 1 and <= 1000 && TargetYears is >= 1 and <= 200 && CeilingScale > TargetScale && CeilingScale <= 2000 &&
            OrganicCapacity is > 0 and <= 10 && SpendPerMarket is >= 1 and <= 1e12 && FollowersPerMarket is >= 1 and <= 1e9 &&
            RivalMonthlyUnitsPerWorker is >= 1 and <= 10000)) throw new ArgumentException("Invalid industry market growth configuration");
    }

    internal IndustryMarketPeriod At(int month, bool prehistory = false)
    {
        double rate = Math.Log((CeilingScale - 1) * TargetScale / (CeilingScale - TargetScale)) / (12 * TargetYears);
        double potential = CeilingScale / (1 + (CeilingScale - 1) * Math.Exp(-rate * (prehistory ? month : Math.Max(0, month))));
        return new(this, potential);
    }

    internal double Capacity(double paid, double followers) => OrganicCapacity +
        Math.Max(0, paid) / SpendPerMarket + Math.Max(0, followers) / FollowersPerMarket;

    internal double SoftwareCapacity(double marketing, double followers, double production) =>
        Math.Min(Capacity(marketing, followers), OrganicCapacity + Math.Max(0, production) / SpendPerMarket);

    internal int RivalHardwareShipments(int orders, int staff, double availableCash, double unitCost, int lineCapacity = 0)
    {
        double production = 3 * (Math.Max(0, staff) * RivalMonthlyUnitsPerWorker + lineCapacity);
        double funded = unitCost > 0 ? Math.Floor(Math.Max(0, availableCash) / unitCost) : 0;
        return (int)Math.Min(orders, Math.Min(funded, production));
    }
}

internal readonly record struct IndustryMarketPeriod(IndustryMarketGrowth Rules, double Potential)
{
    // Extra buyers must be both in the market and reachable through the release's distribution.
    // At fixed investment the increment approaches capacity, even as the global pool expands.
    internal double Reachable(double capacity)
    {
        if (Potential < 1) return Potential;
        double added = Potential - 1;
        return added <= 0 || capacity <= 0 ? 1 : 1 + added * capacity / (added + capacity);
    }

    internal int RivalGameUnits(int interested, double capacity, double pressure)
    {
        // The planned review estimates interested buyers; even the founding market needs a distribution channel.
        double baseOrders = Math.Min(interested, capacity * Rules.FollowersPerMarket);
        return (int)Math.Clamp(Math.Floor(baseOrders * Reachable(capacity) / (1 + pressure)), 0, int.MaxValue);
    }
}
