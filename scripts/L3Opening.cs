using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal static decimal BackgroundLaborShare => EconomyRules.UnemploymentTarget;

    private L3World OpenBackgroundEconomy()
    {
        if (AnnualHistory is not { Snapshot: { } snapshot } history) return new L3World();
        var world = L3World.ReplayHistory(history.WorldSeed, history.Years);
        var named = _recruitment == null ? null : F21RegionalJobseekers();
        var orders = snapshot.Contracts.Where(o => o.Paid < o.Total && o.BuyerId.StartsWith("external/households/", StringComparison.Ordinal))
            .ToLookup(o => o.BuyerId, StringComparer.Ordinal);
        foreach (var row in snapshot.Regions)
        {
            string id = row.RegionId;
            decimal digital = CreateHouseholdWallet(id, 1, null).IncomeCents.Sum() / 100m;
            decimal due = orders["external/households/" + id].Sum(o => o.Total - o.Paid);
            world.ApplyLaborMarket(row, history.StartYear, named?.GetValueOrDefault(EconomyArea(id)) ?? 0, digital + due, false);
        }
        world.ImportAnnualServicePools(snapshot.ServicePools, history.StartYear);
        world.ValidateLedger(0);
        return world;
    }
}

public sealed partial class L3World
{
    // History is a derived ledger. Keep the annual input and saved observations immutable.
    internal static L3World ReplayHistory(ulong seed, WorldAnnualYear[] years)
    {
        var world = new L3World { Seed = seed };
        for (int i = 0; i < years.Length; i++)
        {
            var year = years[i];
            if (year.Year != WorldAnnualEngine.FirstYear + i) throw new InvalidOperationException("Non-contiguous L3 history");
            foreach (var row in year.Regions)
                world.ApplyLaborMarket(row, year.Year, 0, row.HouseholdSpending / 12m, true);
            world.Advance(12 * (i + 1));
        }
        // Convert one-based simulation ticks to months relative to the playable January.
        foreach (var region in world.Regions)
        foreach (var bucket in region.Buckets)
        for (int j = 0; j < bucket.Segments.Count; j++)
        {
            var segment = bucket.Segments[j];
            bucket.Segments[j] = segment with { Month = segment.Month - world.Month - 1 };
        }
        world.ForecastEpoch = world.Month;
        world.Month = 0;
        world.ValidateLedger(0);
        return world;
    }

    internal void ImportAnnualServicePools(WorldAnnualServicePool[] pools, int startYear)
    {
        if (pools == null || pools.Length == 0) return;

        foreach (var rows in pools.OrderBy(pool => pool.RegionId, StringComparer.Ordinal)
            .ThenBy(pool => pool.FirstYear).ThenBy(pool => pool.EconomyId, StringComparer.Ordinal).GroupBy(pool => pool.RegionId))
        {
            var region = Regions.Find(region => region.Id == rows.Key)
                ?? throw new InvalidOperationException($"No L3 region for annual service pool: {rows.Key}");
            var before = Balances(region);
            long firstId = NextId;
            var bucket = new L3Bucket { Sector = "services" };
            foreach (var pool in rows)
            {
                int month = checked((pool.FirstYear - startYear) * 12);
                AddBatch(bucket, pool.Count, month, "annual:services");
                bucket.Staff = checked(bucket.Staff + pool.Staff);
                bucket.Cash += pool.Cash;
                bucket.Revenue += pool.Revenue;
            }

            // The annual employment count already covers these workers. Only the transferred cohort joins the L3 ledger.
            bucket.Capacity = bucket.Staff * (region.Wage * L3SalesPerWage);
            region.Buckets.Add(bucket);
            if (bucket.Count != NextId - firstId || Balances(region) != (checked(before.Workers + bucket.Staff), before.Cash + bucket.Cash))
                throw new InvalidOperationException($"L3 annual service handoff mismatch: {region.Id}");
        }
    }

    internal void ApplyLaborMarket(WorldAnnualRegion row, int year, int named, decimal digital, bool history)
    {
        var region = Regions.Find(r => r.Id == row.RegionId);
        bool first = region == null;
        if (first) Regions.Add(region = new L3Region { Id = row.RegionId });
        long reserved = Math.Max(named, (long)Math.Ceiling(CompetitorPopulationRules.Value.OpeningDeveloperCount(row.RegionId, year)));
        long labor = Math.Max(0L, row.LaborPool - row.Employed - reserved);
        // Incumbents keep their jobs. Only jobseekers outside the roster are available for new hires.
        long employed = Math.Min(labor, region.Buckets.Sum(b => b.Staff));
        long seeking = (long)decimal.Floor((labor - employed) * GameManager.BackgroundLaborShare);
        long target = employed + seeking;
        var before = Balances(region);
        ResizeLabor(region, target);
        var profile = WorldOpening.For(year - year % 10).Area(row.RegionId);
        decimal wage = decimal.Round((decimal)EmpireState.RegionalPayroll(1, profile.LaborIndex, 0), 2);
        if (wage != region.Wage)
            foreach (var b in region.Buckets) b.Capacity = b.Staff * (wage * L3SalesPerWage);
        region.Wage = wage;
        decimal income = Math.Max(0m, (labor - seeking) * wage - digital);
        decimal plan = decimal.Round(income * .20m, 2);
        // Only new disposable income expands circulating balances. Never replenish spent capital from a target.
        decimal inflow = first ? plan : history ? Math.Max(0m, plan - region.MonthlyDemand) : 0m;
        decimal reserve = decimal.Round(inflow / 2m, 2);
        region.Wallet += inflow;
        region.Capital += reserve;
        region.Savings += inflow - reserve;
        region.MonthlyDemand = plan;
        region.HouseholdComputers = Math.Max(0L, row.InstalledComputers - row.InstitutionalComputers);
        if (Balances(region) != (target, before.Cash + 2m * inflow)) throw new InvalidOperationException("L3 historical ledger mismatch");
    }
}
