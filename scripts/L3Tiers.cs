using System;
using System.Text.Json.Serialization;

public sealed partial class L3Bucket
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ServiceTierMonth { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ServiceTierGoodMonths { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ServiceTierWeakMonths { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public decimal ServiceTierPreviousSales { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public decimal ServiceTierStreakBaseline { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public decimal ServiceTierLastPromotionSales { get; set; }
}

public sealed partial class L3World
{
    private const int L3ServiceTierStreak = 3;
    private const decimal L3ServicePromotionUtilization = .85m;
    private const decimal L3ServiceDemotionUtilization = .50m;

    private void ReviewServiceTiers(L3Region region, int month)
    {
        foreach (string sector in L3ServiceSectors)
            ReviewServiceTier(region, sector, month);
    }

    private static readonly string[] L3ServiceSectors = { "art", "audio", "qa" };

    private void ReviewServiceTier(L3Region region, string sector, int month)
    {
        L3Bucket pool = null;
        decimal sales = 0m;
        foreach (L3Bucket bucket in region.Buckets)
        {
            if (bucket.Sector != sector)
                continue;
            sales += bucket.Revenue;
            if (!bucket.IsIndividual)
                pool = bucket;
        }

        // Only the materialized businesses have their own records. The pool is evaluated once.
        decimal returnedCapacity = 0m;
        for (int i = region.Buckets.Count - 1; i >= 0; i--)
        {
            L3Bucket business = region.Buckets[i];
            if (!business.IsIndividual || business.Sector != sector || business.ServiceTierMonth == month)
                continue;

            bool weak = business.Capacity <= 0m || business.Revenue <= business.Capacity * L3ServiceDemotionUtilization
                || L3OperatingProfit(business) <= 0m || business.Cash < business.Staff * region.Wage;
            int weakMonths = business.ServiceTierMonth == month - 1 ? business.ServiceTierWeakMonths : 0;
            business.ServiceTierWeakMonths = weak ? Math.Clamp(weakMonths, 0, L3ServiceTierStreak - 1) + 1 : 0;
            business.ServiceTierMonth = month;
            if (business.ServiceTierWeakMonths == L3ServiceTierStreak
                && TryDemote(region.Id, sector, business.Segments[0].First))
            {
                returnedCapacity += business.Capacity;
                if (pool == null)
                {
                    pool = business;
                    pool.ServiceTierWeakMonths = 0;
                    pool.ServiceTierPreviousSales = sales;
                }
            }
        }

        if (pool == null || pool.ServiceTierMonth == month)
            return;
        if (pool.Count == 0)
        {
            // No surviving cohort can carry this observation into a new business.
            pool.ServiceTierMonth = pool.ServiceTierGoodMonths = pool.ServiceTierWeakMonths = 0;
            pool.ServiceTierPreviousSales = pool.ServiceTierStreakBaseline = pool.ServiceTierLastPromotionSales = 0m;
            return;
        }

        // Compare whole-sector receipts so moving a firm between tiers cannot manufacture growth.
        bool consecutive = pool.ServiceTierMonth > 0 && pool.ServiceTierMonth == month - 1;
        int goodMonths = consecutive ? Math.Clamp(pool.ServiceTierGoodMonths, 0, L3ServiceTierStreak) : 0;
        if (goodMonths == 0)
            pool.ServiceTierStreakBaseline = consecutive ? pool.ServiceTierPreviousSales : sales;
        pool.ServiceTierMonth = month;
        pool.ServiceTierPreviousSales = sales;
        pool.ServiceTierLastPromotionSales = Math.Max(0m, pool.ServiceTierLastPromotionSales - returnedCapacity);

        decimal wage = region.Wage;
        bool healthy = pool.Count > 1 && wage > 0m && pool.Capacity > 0m
            && pool.Revenue >= pool.Capacity * L3ServicePromotionUtilization && L3OperatingProfit(pool) > 0m;
        pool.ServiceTierGoodMonths = healthy ? Math.Min(L3ServiceTierStreak, goodMonths + 1) : 0;
        if (pool.ServiceTierGoodMonths < L3ServiceTierStreak)
            return;

        long staff = pool.Staff / pool.Count;
        if (staff < (sector == "qa" ? 2 : 1))
            return;

        decimal capacity = L3IndividualShare(pool.Capacity, pool.Count);
        decimal cash = L3IndividualShare(pool.Cash, pool.Count);
        decimal baseline = Math.Max(pool.ServiceTierStreakBaseline, pool.ServiceTierLastPromotionSales);
        if (capacity <= 0m || sales - baseline < capacity
            || cash < staff * wage * L3ReserveMonths
            || pool.Cash - cash < (pool.Staff - staff) * wage * L3ReserveMonths)
            return;

        L3Bucket promoted = TryPromote(region.Id, sector, pool.Segments[0].First);
        if (promoted == null)
            return;

        promoted.ServiceTierMonth = month;
        pool.ServiceTierGoodMonths = 0;
        pool.ServiceTierLastPromotionSales = sales;
    }
}
