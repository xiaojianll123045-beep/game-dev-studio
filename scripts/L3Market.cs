using System;
using System.Collections.Generic;

public sealed partial class L3World
{
    private const decimal L3LocalBudgetShare = 0.70m;
    private const decimal L3DeliveryShare = 0.20m;
    private const decimal L3SalesPerWage = 2.50m;
    private const decimal L3ReserveMonths = 3m;

    private void SettleRegion(L3Region region, int month)
    {
        var local = new List<L3Bucket>();
        var repair = new List<L3Bucket>();
        var logistics = new List<L3Bucket>();
        List<L3Bucket> suppliers = null;
        foreach (L3Bucket bucket in region.Buckets)
        {
            if (IsService(bucket.Sector))
            {
                (suppliers ??= new()).Add(bucket);
                bucket.Payroll = bucket.Purchases = 0m;
                continue;
            }
            bucket.Revenue = bucket.Payroll = bucket.Purchases = 0m;
            switch (bucket.Sector)
            {
                case "services":
                case "local": local.Add(bucket); break;
                case "repair": repair.Add(bucket); break;
                case "logistics": logistics.Add(bucket); break;
            }
        }

        L3Bucket localPool = L3GetAnonymousPool(region, local, "local");
        L3Bucket repairPool = L3GetAnonymousPool(region, repair, "repair");
        L3Bucket logisticsPool = L3GetAnonymousPool(region, logistics, "logistics");

        decimal topUp = Math.Min(region.Savings, Math.Max(0m, region.MonthlyDemand - region.Wallet));
        region.Savings -= topUp;
        region.Wallet += topUp;
        decimal budget = Math.Min(region.Wallet, region.MonthlyDemand);
        decimal localDemand = L3RoundDown(budget * L3LocalBudgetShare);
        decimal repairDemand = Math.Min(budget - localDemand, RepairDemand(region));
        region.Wallet -= L3Sell(local, localDemand);
        region.Wallet -= L3Sell(repair, repairDemand);

        var orders = new List<(L3Bucket Buyer, decimal Budget)>();
        decimal deliveryDemand = L3CollectOrders(local, region.Wage, orders)
            + L3CollectOrders(repair, region.Wage, orders);
        decimal deliverySales = L3Sell(logistics, deliveryDemand);
        decimal remainingOrders = deliveryDemand;
        foreach (var order in orders)
        {
            decimal amount = L3TakeShare(deliverySales, order.Budget, remainingOrders);
            order.Buyer.Cash -= amount;
            order.Buyer.Purchases = amount;
            deliverySales -= amount;
            remainingOrders -= order.Budget;
        }

        L3PayAndClose(region, local);
        L3PayAndClose(region, repair);
        L3PayAndClose(region, logistics);
        if (suppliers != null)
        {
            L3PayAndClose(region, suppliers);
            ReviewServiceTiers(region, month);
        }

        decimal localForecast = L3Forecast(region.Id, "local", month, localDemand);
        decimal repairForecast = L3Forecast(region.Id, "repair", month, repairDemand);
        decimal logisticsForecast = L3Forecast(region.Id, "logistics", month, deliveryDemand);
        L3Expand(region, localPool, localForecast - L3Capacity(local));
        L3Expand(region, repairPool, repairForecast - L3Capacity(repair));
        L3Expand(region, logisticsPool, logisticsForecast - L3Capacity(logistics));

        L3OpenSubsidiaries(region, localPool, logisticsPool, logisticsForecast - L3Capacity(logistics), month);
        L3OpenSubsidiaries(region, repairPool, logisticsPool, logisticsForecast - L3Capacity(logistics), month);

        L3OpenStartups(region, month,
            (localPool, localForecast - L3Capacity(local)),
            (repairPool, repairForecast - L3Capacity(repair)),
            (logisticsPool, logisticsForecast - L3Capacity(logistics)));

        // Distribute realized operating profit above the working-capital reserve.
        foreach (L3Bucket bucket in region.Buckets)
        {
            decimal dividend = Math.Min(Math.Max(0m, L3OperatingProfit(bucket)), L3SpendableCash(bucket, region.Wage));
            bucket.Cash -= dividend;
            region.Savings += dividend;
            if (IsService(bucket.Sector)) bucket.Revenue = 0m;
        }
    }

    // Expected paid cleaning/inspection time averaged over the active fleet, independent of faults.
    internal static decimal PreventiveHours(L3Region region) =>
        (region.HouseholdComputers * 1m + region.HouseholdConsoles * .75m + region.HouseholdMobiles * .5m) / 24m;

    // Estimate one independent corrective visit over a lifetime; no extra retirements or warranty claims.
    internal static decimal CorrectiveHours(L3Region region) =>
        region.HouseholdComputers * 2m / MarketDeviceLife.Lifetime(MarketDeviceForm.Computer)
        + region.HouseholdConsoles * 1.5m / MarketDeviceLife.Lifetime(MarketDeviceForm.Console)
        + (decimal)region.HouseholdMobiles / MarketDeviceLife.Lifetime(MarketDeviceForm.Mobile);

    internal static decimal RepairDemand(L3Region region)
    {
        if (region.Wage <= 0m) return 0m;
        decimal hours = PreventiveHours(region) + CorrectiveHours(region);
        return L3RoundDown(hours * region.Wage * L3SalesPerWage / 160m);
    }

    private static L3Bucket L3GetAnonymousPool(L3Region region, List<L3Bucket> sector, string name)
    {
        L3Bucket pool = sector.Find(bucket => !bucket.IsIndividual && bucket.Sector == name);
        if (pool != null)
            return pool;

        pool = new L3Bucket { Sector = name };
        sector.Add(pool);
        region.Buckets.Add(pool);
        return pool;
    }

    private static decimal L3BucketSupply(L3Bucket bucket) => bucket.Count > 0 && bucket.Staff > 0 ? bucket.Capacity : 0m;

    private static decimal L3Capacity(List<L3Bucket> sector)
    {
        decimal total = 0m;
        foreach (L3Bucket bucket in sector)
            total += L3BucketSupply(bucket);
        return total;
    }

    private static decimal L3Sell(List<L3Bucket> sector, decimal demand)
    {
        decimal supply = L3Capacity(sector);
        decimal sales = Math.Min(supply, demand);
        decimal remaining = sales;
        foreach (L3Bucket bucket in sector)
        {
            decimal capacity = L3BucketSupply(bucket);
            decimal amount = L3TakeShare(remaining, capacity, supply);
            bucket.Revenue = amount;
            bucket.Cash += amount;
            remaining -= amount;
            supply -= capacity;
        }
        return sales;
    }

    private static decimal L3CollectOrders(List<L3Bucket> sector, decimal wage, List<(L3Bucket Buyer, decimal Budget)> orders)
    {
        decimal demand = 0m;
        foreach (L3Bucket bucket in sector)
        {
            decimal budget = Math.Min(L3RoundDown(bucket.Revenue * L3DeliveryShare), Math.Max(0m, bucket.Cash - wage * bucket.Staff));
            if (budget <= 0m)
                continue;
            orders.Add((bucket, budget));
            demand += budget;
        }
        return demand;
    }

    private void L3PayAndClose(L3Region region, List<L3Bucket> sector)
    {
        foreach (L3Bucket bucket in sector)
        {
            if (bucket.Count == 0)
                continue;

            long staff = bucket.Staff;
            decimal owed = region.Wage * staff;
            bucket.Payroll = Math.Min(bucket.Cash, owed);
            bucket.Cash -= bucket.Payroll;
            region.Savings += bucket.Payroll;
            if (staff > 0 && bucket.Payroll == owed)
                continue;

            long paidStaff = region.Wage > 0m ? L3AffordableUnits(bucket.Payroll, region.Wage, staff) : 0;
            long remainingFirms = staff > 0 ? (long)((Int128)bucket.Count * paidStaff / staff) : 0;
            if (bucket.IsIndividual && paidStaff > 0)
                remainingFirms = 1;
            if (remainingFirms == 0)
                paidStaff = 0;
            if (bucket.IsIndividual)
            {
                if (remainingFirms == 0)
                    region.Buckets.Remove(bucket);
            }
            else
            {
                Retire(bucket, bucket.Count - remainingFirms);
            }

            region.FreeWorkers += staff - paidStaff;
            bucket.Staff = paidStaff;
            bucket.Capacity = staff > 0 ? L3RoundDown(bucket.Capacity * (paidStaff / (decimal)staff)) : 0m;
            if (remainingFirms == 0)
            {
                region.Savings += bucket.Cash;
                bucket.Cash = 0m;
            }
        }
        sector.RemoveAll(bucket => bucket.IsIndividual && bucket.Staff == 0);
    }

    private static decimal L3OperatingProfit(L3Bucket bucket) => bucket.Revenue - bucket.Payroll - bucket.Purchases;

    private static decimal L3SpendableCash(L3Bucket bucket, decimal wage) =>
        Math.Max(0m, bucket.Cash - wage * bucket.Staff * L3ReserveMonths);

    private static void L3Expand(L3Region region, L3Bucket pool, decimal gap)
    {
        decimal wage = region.Wage;
        decimal profit = L3OperatingProfit(pool);
        if (pool.Count == 0 || wage <= 0m || profit <= 0m || pool.Revenue <= pool.Capacity * .85m)
            return;

        decimal room = Math.Max(0m, 5m * pool.Count - pool.Staff);
        long jobs = L3AffordableUnits(gap, wage * L3SalesPerWage, (long)Math.Min(room, region.FreeWorkers));
        decimal unfilled = pool.Sector == "logistics" ? 0m : Math.Max(0m, L3RoundDown(pool.Revenue * L3DeliveryShare) - pool.Purchases);
        // Fund new hires from this period's profit and leave the enlarged payroll reserve in cash.
        jobs = L3AffordableUnits(Math.Min(profit, (L3SpendableCash(pool, wage) - unfilled) / (1m + L3ReserveMonths)), wage, jobs);
        decimal onboardingPay = wage * jobs;
        pool.Cash -= onboardingPay;
        pool.Payroll += onboardingPay;
        region.Savings += onboardingPay;
        L3Hire(region, pool, jobs);
    }

    private void L3OpenSubsidiaries(L3Region region, L3Bucket parent, L3Bucket child, decimal gap, int month)
    {
        decimal wage = region.Wage;
        decimal profit = L3OperatingProfit(parent);
        if (parent.Count == 0 || wage <= 0m || profit <= 0m)
            return;

        decimal internalOrders = Math.Max(0m, L3RoundDown(parent.Revenue * L3DeliveryShare) - parent.Purchases);
        long limit = L3AffordableUnits(Math.Min(internalOrders, gap), wage * L3SalesPerWage, Math.Min(parent.Count, region.FreeWorkers));
        decimal stake = wage * L3ReserveMonths;
        decimal investment = Math.Min(profit, L3SpendableCash(parent, wage));
        long count = L3AffordableUnits(investment, stake, limit);
        parent.Cash -= L3Start(region, child, count, 1, stake, month, "subsidiary:" + parent.Sector);
    }

    private void L3OpenStartups(L3Region region, int month, params (L3Bucket Pool, decimal Gap)[] markets)
    {
        decimal wage = region.Wage;
        if (wage <= 0m || region.FreeWorkers == 0)
            return;

        decimal outputPerWorker = wage * L3SalesPerWage;
        // Households commit at most one quarter of savings above their next spending plan.
        decimal individualFunds = Math.Max(0m, region.Savings - region.MonthlyDemand) / 4m;
        region.Savings -= L3PlaceStartups(region, markets, month, individualFunds, wage * 2m, outputPerWorker, 1, "personal");
        region.Capital -= L3PlaceStartups(region, markets, month, region.Capital, wage * L3ReserveMonths * 2m, outputPerWorker * 2m, 2, "venture");
    }

    private decimal L3PlaceStartups(L3Region region, (L3Bucket Pool, decimal Gap)[] markets, int month,
        decimal funds, decimal stake, decimal capacity, int teamSize, string source)
    {
        long limit = L3AffordableUnits(funds, stake, Math.Min(region.FreeWorkers / teamSize, long.MaxValue - NextId));
        if (limit == 0)
            return 0m;

        decimal totalSlots = 0m;
        foreach (var market in markets)
            totalSlots += L3AffordableUnits(market.Gap, capacity, long.MaxValue);
        if (totalSlots == 0m)
            return 0m;

        long remaining = (long)Math.Min(limit, totalSlots);
        decimal invested = 0m;
        for (int i = 0; i < markets.Length; i++)
        {
            var market = markets[i];
            long slots = L3AffordableUnits(market.Gap, capacity, long.MaxValue);
            long count = (long)decimal.Truncate(L3TakeShare(remaining, slots, totalSlots));
            invested += L3Start(region, market.Pool, count, teamSize, stake, month, source);
            markets[i] = (market.Pool, market.Gap - count * capacity);
            remaining -= count;
            totalSlots -= slots;
        }
        return invested;
    }

    private decimal L3Start(L3Region region, L3Bucket pool, long count, int teamSize, decimal stake, int month, string source)
    {
        count = Math.Min(count, long.MaxValue - NextId);
        if (count == 0)
            return 0m;

        decimal investment = count * stake;
        AddBatch(pool, count, month, source);
        pool.Cash += investment;
        L3Hire(region, pool, count * teamSize);
        return investment;
    }

    private static void L3Hire(L3Region region, L3Bucket pool, long jobs)
    {
        region.FreeWorkers -= jobs;
        pool.Staff += jobs;
        pool.Capacity += jobs * (region.Wage * L3SalesPerWage);
    }

    private decimal L3Forecast(string region, string sector, int month, decimal demand)
    {
        // Deterministic expectations can overestimate or underestimate observed demand by 15%.
        ulong hash = Seed ^ 14695981039346656037UL;
        unchecked
        {
            foreach (char c in region)
                hash = (hash ^ c) * 1099511628211UL;
            hash = (hash ^ (uint)(month + ForecastEpoch)) * 1099511628211UL;
            foreach (char c in sector)
                hash = (hash ^ c) * 1099511628211UL;
        }
        return demand * (85m + hash % 31UL) / 100m;
    }

    private static long L3AffordableUnits(decimal budget, decimal price, long limit)
    {
        if (budget <= 0m || limit <= 0)
            return 0;
        if (price <= budget / limit && price * limit <= budget)
            return limit;
        return (long)Math.Min(limit, (budget - budget % price) / price);
    }

    private static decimal L3TakeShare(decimal amount, decimal weight, decimal totalWeight)
    {
        if (weight <= 0m || amount <= 0m)
            return 0m;
        if (weight == totalWeight)
            return amount;
        decimal minimum = amount - (totalWeight - weight);
        return Math.Clamp(L3RoundDown(amount * (weight / totalWeight)), Math.Max(0m, minimum), weight);
    }

    private static decimal L3RoundDown(decimal amount) => decimal.Round(amount, 2, MidpointRounding.ToZero);
}
