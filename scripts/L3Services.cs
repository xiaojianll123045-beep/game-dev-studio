using System;
using System.Collections.Generic;

public sealed partial class L3World
{
    private static bool IsService(string sector) => sector is "art" or "audio" or "qa";

    internal bool CanBuyService(string regionId, string sector, decimal fee) =>
        ServiceOrder(regionId, sector, fee, false);

    // The payer owns the debit. Neither an inquiry nor an unfilled order reserves resources.
    internal bool TryBuyService(string regionId, string sector, decimal fee) =>
        ServiceOrder(regionId, sector, fee, true);

    private bool ServiceOrder(string regionId, string sector, decimal fee, bool settle)
    {
        if (!IsService(sector) || fee <= 0 || fee > long.MaxValue) return false;
        var region = Regions.Find(r => r.Id == regionId);
        if (region == null || region.Wage <= 0) return false;
        L3Bucket pool = null;
        decimal spare = 0;
        foreach (var b in region.Buckets)
        {
            if (b.Sector != sector) continue;
            if (!b.IsIndividual) pool = b;
            if (b.Staff > 0 && b.Count > 0) spare += Math.Max(0m, b.Capacity - b.Revenue);
        }
        // Monthly contract value per worker. QA uses a pair, audio requires more equipment.
        int team = sector == "qa" ? 2 : 1;
        decimal output = region.Wage * L3SalesPerWage;
        decimal stake = region.Wage * team * (sector == "audio" ? 4 : 3);
        decimal gap = Math.Max(0m, fee - spare);
        decimal jobs = decimal.Ceiling(gap / output);
        if (jobs > region.FreeWorkers) return false;
        long expand = 0;
        if (pool is { Count: > 0 } && pool.Revenue + fee > pool.Capacity * .85m)
        {
            long room = (long)Math.Min(jobs, Math.Max(0m, 5m * pool.Count - pool.Staff));
            expand = L3AffordableUnits(L3SpendableCash(pool, region.Wage), region.Wage * L3ReserveMonths, room);
        }
        long births = (long)decimal.Ceiling((jobs - expand) / team);
        if (births > (region.FreeWorkers - expand) / team || births > long.MaxValue - NextId) return false;
        long venture = L3AffordableUnits(region.Capital, stake, births);
        long founders = births - venture;
        if (founders * stake > Math.Max(0m, region.Savings - region.MonthlyDemand)) return false;
        if (!settle) return true;

        var before = Balances(region);
        if (births > 0 && pool == null) region.Buckets.Add(pool = new L3Bucket { Sector = sector });
        if (expand > 0) L3Hire(region, pool, expand);
        if (venture > 0) region.Capital -= L3Start(region, pool, venture, team, stake, Month, "venture");
        if (founders > 0) region.Savings -= L3Start(region, pool, founders, team, stake, Month, "personal");
        decimal remaining = fee;
        decimal available = spare + (expand + births * team) * output;
        foreach (var b in region.Buckets)
        {
            if (b.Sector != sector || b.Staff == 0 || b.Count == 0) continue;
            decimal room = Math.Max(0m, b.Capacity - b.Revenue);
            decimal paid = L3TakeShare(remaining, room, available);
            available -= room;
            b.Cash += paid;
            b.Revenue += paid;
            remaining -= paid;
            if (remaining == 0) break;
        }
        if (remaining != 0 || Balances(region) != (before.Workers, before.Cash + fee))
            throw new InvalidOperationException("Unbalanced supplier receipt");
        return true;
    }
}

public partial class GameManager
{
    // An unfilled domestic order keeps its original external provider and fee.
    internal void RecordPaidService(string sector, decimal fee)
    {
        if (HasIndustryCampaign && fee > 0) Industry.Background.TryBuyService(HomeRegion, sector, fee);
    }
}
