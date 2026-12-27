#if DEBUG
using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class L3Probe : Node
{
    private const ulong Seed = 198001;
    private const int Months = 240;
    private const int SaveMonth = 120;
    private const long Companies = 1_000_000;

    public override void _Ready()
    {
        try
        {
            Check(DisplayServer.GetName() == "headless" && SteamManager.QaIsolationActive && !SteamManager.Initialized,
                "start the scene with the isolated Godot Debug profile");
            CheckResourceLimits();
            var service = new L3Region { Wage = 1000m };
            Check(L3World.RepairDemand(service) == 0m, "no repairs without devices");
            service.HouseholdComputers = 160 * MarketDeviceLife.Lifetime(MarketDeviceForm.Computer);
            decimal quote = L3World.RepairDemand(service);
            Check(L3World.PreventiveHours(service) == 360m && L3World.CorrectiveHours(service) == 320m && quote == 10625m,
                "preventive work exists independently of failures and shares one service budget");
            service.HouseholdComputers *= 2;
            Check(quote > 0 && L3World.RepairDemand(service) == 2 * quote, "repairs follow device stock");
            service.HouseholdComputers = 0;
            service.HouseholdMobiles = 160 * MarketDeviceLife.Lifetime(MarketDeviceForm.Mobile);
            Check(L3World.PreventiveHours(service) == 100m && L3World.CorrectiveHours(service) == 160m, "mobile service hours");
            service.HouseholdConsoles = 160 * MarketDeviceLife.Lifetime(MarketDeviceForm.Console);
            Check(L3World.PreventiveHours(service) == 460m && L3World.CorrectiveHours(service) == 400m, "console and mobile service hours");
            CheckSubsidiaryEntry();
            CheckServicePurchases();
            CheckServiceTiers();
            CheckViews();
            CheckViewReplay();
            CheckTransfers();
            RunStress();
            GD.Print("L3_PROBE PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"L3_PROBE FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private static void RunStress()
    {
        var world = CreateWorld(Companies, 1_000m, workers: true, regions: 2);
        var control = CreateWorld(Companies, 1_000m, workers: true, regions: 2);
        Check(world.ActiveCount == Companies && world.Month == 0, "synthetic million-company opening at month zero");
        var opening = world.Regions.Select(Balances).ToArray();
        double settlementMs = 0;
        double peakSettlementMs = 0;
        long allocated = 0;
        int peakSegments = SegmentCount(world);
        long minActive = Companies, maxActive = Companies;

        for (int month = 1; month <= Months; month++)
        {
            long startBytes = GC.GetAllocatedBytesForCurrentThread();
            long startTime = Stopwatch.GetTimestamp();
            world.Advance(month);
            double elapsed = Stopwatch.GetElapsedTime(startTime).TotalMilliseconds;
            allocated += GC.GetAllocatedBytesForCurrentThread() - startBytes;
            settlementMs += elapsed;
            peakSettlementMs = Math.Max(peakSettlementMs, elapsed);
            control.Advance(month);

            Check(world.Month == month, $"month {month} committed");
            Check(world.ActiveCount == world.Regions.Sum(region => region.Buckets.Sum(bucket => bucket.Count)),
                $"month {month} active count matches buckets");
            for (int i = 0; i < opening.Length; i++)
                CheckRegion(world.Regions[i], opening[i], month);
            peakSegments = Math.Max(peakSegments, SegmentCount(world));
            minActive = Math.Min(minActive, world.ActiveCount);
            maxActive = Math.Max(maxActive, world.ActiveCount);

            if (month == 1)
            {
                var buckets = world.Regions[0].Buckets;
                Check(buckets.Any(bucket => bucket.Sector == "local" && bucket.Revenue > 0 && bucket.Payroll > 0)
                    && buckets.Any(bucket => bucket.Sector == "repair" && bucket.Revenue > 0)
                    && buckets.Any(bucket => bucket.Sector == "logistics" && bucket.Revenue > 0),
                    "funded opening exercises resident sales, payroll and logistics");
            }

            if (month % 12 == 0)
            {
                world.ValidateLedger(month);
                string before = Snapshot(world);
                long id = FirstActiveId(world);
                Check(id == 0 || world.View(id, month) != null, $"month {month} project an active business");
                Check(before == Snapshot(world), $"month {month} view preserves persisted simulation state");
                Check(before == Snapshot(control), $"month {month} deterministic replay without detail views");
            }

            if (month == SaveMonth)
            {
                long id = FirstActiveId(world);
                Check(world.View(id, month) != null && world.CachedViews > 0, "warm detail cache before writing");
                world = RoundTrip(world);
            }
        }

        GD.Print(FormattableString.Invariant(
            $"L3_STRESS synthetic opening={Companies} months={Months} activeMin={minActive} activeMax={maxActive} peakSegments={peakSegments} settleMs={settlementMs:F2} msPerMonth={settlementMs / Months:F3} peakMonthMs={peakSettlementMs:F3} managedBytes={allocated}"));
    }

    private static L3World RoundTrip(L3World world)
    {
        var campaign = new IndustryCampaignData { LastMonth = world.Month, Background = world };
        string save = CampusPersistence.WriteCampaign(campaign);
        using var document = JsonDocument.Parse(save);
        var loaded = CampusPersistence.ReadCampaign(document.RootElement).Background;
        Check(loaded != null && Snapshot(world) == Snapshot(loaded), "campaign save preserves the entire L3 state");
        loaded.ValidateLedger(world.Month);
        Check(loaded.CachedViews == 0 && loaded.CachedEmployeeViews == 0,
            "opened profiles and employee names are transient across save and load");
        int bytes = System.Text.Encoding.UTF8.GetByteCount(document.RootElement.GetProperty(nameof(campaign.Background)).GetRawText());
        GD.Print($"L3_SAVE month={world.Month} backgroundJsonBytes={bytes}");
        return loaded;
    }

    private static void CheckResourceLimits()
    {
        foreach (bool workers in new[] { true, false })
        {
            var world = CreateWorld(30, workers ? 0m : 1_000m, workers);
            var region = world.Regions[0];
            var opening = Balances(region);
            long nextId = world.NextId;
            for (int month = 1; month <= 12; month++)
            {
                world.Advance(month);
                CheckRegion(region, opening, month);
                Check(world.NextId == nextId, "entry requires both financing and available workers");
                Check(region.Buckets.All(bucket => bucket.Revenue == 0 && bucket.Payroll == 0 && bucket.Purchases == 0),
                    "no sales, payroll, or purchases without funding or workers");
            }
        }
    }

    private static void CheckSubsidiaryEntry()
    {
        var world = new L3World { Seed = Seed };
        var region = new L3Region
        {
            Id = "USA",
            Wage = 1_000m,
            MonthlyDemand = 30_000m,
            Wallet = 30_000m,
            FreeWorkers = 5
        };
        var parent = new L3Bucket { Sector = "local", Staff = 1, Cash = 100_000m, Capacity = 20_000m };
        world.Regions.Add(region);
        region.Buckets.Add(parent);
        world.AddBatch(parent, 1, 0, "probe-opening");
        var opening = Balances(region);

        world.Advance(1);

        var delivery = region.Buckets.Single(bucket => bucket.Sector == "logistics");
        CheckRegion(region, opening, 1);
        Check(delivery.Count == 1 && delivery.Staff == 1 && delivery.Segments.Single() == new L3Segment(2, 1, 1, "subsidiary:local"),
            "an unmet delivery order creates one new subsidiary with the parent sector recorded");
        Check(delivery.Cash == 3_000m && parent.Cash == 97_000m && region.Capital == 0m,
            "the parent funds the subsidiary payroll reserve");
    }

    private static void CheckServiceTiers()
    {
        var world = new L3World { Seed = Seed };
        var region = new L3Region { Id = "USA", Wage = 1000 };
        var pool = new L3Bucket { Sector = "art", Cash = 9000, Staff = 3, Capacity = 7500 };
        region.Buckets.Add(pool); world.Regions.Add(region);
        world.AddBatch(pool, 3, 0, "personal");
        decimal money = 9000;
        foreach (decimal fee in new decimal[]{5000,6500,7000,7500,7500,7500,7500,1000,1000,1000})
        {
            Check(world.TryBuyService("USA", "art", fee), "tier sale");
            money += fee;
            if (world.Month == 4) Check(region.Buckets.Single(b=>b.IsIndividual).Revenue==2500, "individual receives fair share");
            world.Advance(world.Month+1);
            world.ValidateLedger(world.Month);
            CheckRegion(region,(3L,money),world.Month);
            Check(world.ActiveCount==3 && world.NextId==4, "no tier births");
            int singles=region.Buckets.Count(b=>b.IsIndividual);
            Check(singles==(world.Month>=4 && world.Month<10?1:0), $"tier transition {world.Month} singles={singles}");
            if(world.Month is 2 or 7){world=RoundTrip(world);region=world.Regions.Single();}
        }
        world.Advance(16);
        CheckRegion(region,(3L,money),16);
        Check(world.ActiveCount==0 && world.View(1,16)==null && region.Buckets.Single(b=>b.Sector=="art").ServiceTierMonth==0,"empty cohort cleared");
        Check(world.TryBuyService("USA","art",2500m) && world.View(4,16)!=null && world.View(1,16)==null,"replacement gets a fresh ID");
        CheckRegion(region,(3L,money+2500m),16);
        GD.Print("L3 TIERS PASS upgrade=4 stable=7 merge=10 replacement=16");
    }

    private static void CheckServicePurchases()
    {
        const decimal fee = 30_000m;
        const decimal funding = 100_000m;
        const long workers = 12;
        foreach (var (sector, capital, savings) in new[]
        {
            ("art", funding, 0m),
            ("audio", 0m, funding),
            ("qa", funding, 0m)
        })
        {
            var world = new L3World { Seed = Seed };
            var region = new L3Region
            {
                Id = "USA", Wage = 1_000m, Capital = capital, Savings = savings, FreeWorkers = workers
            };
            world.Regions.Add(region);
            long nextId = world.NextId;

            Check(world.TryBuyService(region.Id, sector, fee), $"{sector} takes its first paid order with funding and workers");
            var supplier = region.Buckets.Single(bucket => bucket.Sector == sector);
            decimal stake = capital + savings - region.Capital - region.Savings;
            Check(stake > 0m && (capital > 0m ? region.Capital < capital && region.Savings == 0m
                : region.Savings < savings && region.Capital == 0m), $"{sector} draws its startup stake from the available funding source");
            Check(supplier.Count > 0 && supplier.Staff > 0 && region.FreeWorkers == workers - supplier.Staff
                && world.NextId == nextId + supplier.Count, $"{sector} starts staffed suppliers with new IDs");
            Check(supplier.Revenue == fee && supplier.Cash == stake + fee, $"{sector} receives the entire fee in its supplier bucket");
            var paidBalance = (Workers: workers, Money: funding + fee);
            CheckRegion(region, paidBalance, 0);

            var loaded = RoundTrip(world);
            world.Advance(1);
            loaded.Advance(1);
            Check(Snapshot(world) == Snapshot(loaded), $"{sector} settles identically after reloading the paid order");
            Check(supplier.Revenue == 0m && supplier.Payroll == supplier.Staff * region.Wage && supplier.Payroll > 0m
                && world.NextId == nextId + supplier.Count, $"{sector} pays wages without replaying the order as new demand");
            CheckRegion(region, paidBalance, 1);
        }

        foreach (var (capital, freeWorkers, reason) in new[]
        {
            (funding, 0L, "without workers"),
            (funding, 5L, "with insufficient capacity"),
            (funding, 11L, "one worker short"),
            (0m, workers, "without startup funds")
        })
        {
            var world = new L3World { Seed = Seed };
            var region = new L3Region { Id = "USA", Wage = 1_000m, Capital = capital, FreeWorkers = freeWorkers };
            world.Regions.Add(region);
            var opening = Balances(region);
            string before = Snapshot(world);
            Check(!world.TryBuyService(region.Id, "art", fee) && Snapshot(world) == before,
                $"a service purchase {reason} fails without changing persisted state");
            world.Advance(1);
            Check(world.ActiveCount == 0 && region.Buckets.All(bucket => bucket.Sector != "art" || bucket.Revenue == 0m),
                $"a rejected service purchase {reason} creates no later sales");
            CheckRegion(region, opening, 1);
        }

        var unpaid = new L3World { Seed = Seed };
        var funded = new L3Region { Id = "USA", Wage = 1_000m, Capital = funding, Savings = funding, FreeWorkers = workers };
        unpaid.Regions.Add(funded);
        string unpaidOpening = Snapshot(unpaid);
        Check(!unpaid.TryBuyService(funded.Id, "qa", 0m) && Snapshot(unpaid) == unpaidOpening,
            "an unpaid order leaves the funded region untouched");
        unpaid.Advance(1);
        Check(unpaid.ActiveCount == 0 && funded.Buckets.Sum(bucket => bucket.Revenue) == 0m,
            "funds and workers alone do not create service demand at settlement");
        CheckRegion(funded, (workers, funding * 2m), 1);
    }

    private static void CheckViews()
    {
        var world = CreateWorld(30, 1_000m, workers: true);
        long id = world.Regions[0].Buckets[0].Segments[0].First;
        string before = Snapshot(world);
        var preview = world.Preview(id, 0);
        Check(preview != null && preview.Staff == 1 && preview.Employees.Length == 0
            && world.CachedViews == 1 && world.CachedEmployeeViews == 0,
            "an unexpanded staffed enterprise has a profile without generated employee names");
        Check(world.Preview(world.NextId, 0) == null && world.CachedViews == 1,
            "previewing a missing ID does not create a profile");
        var profile = world.View(id, 0);
        Check(profile != null && profile.Id == id && profile.Region == world.Regions[0].Id
            && profile.Sector == "local" && profile.Staff == 1 && profile.Cash == 3_000m
            && profile.Name == preview.Name && !string.IsNullOrWhiteSpace(profile.Name)
            && profile.Employees.Length == 1 && world.CachedEmployeeViews == 1
            && !string.IsNullOrWhiteSpace(profile.Employees[0]), "project an active enterprise and its employee");
        Check(world.Preview(id, 0).Employees.Length == 0, "a preview hides employee names after expansion");
        Check(world.View(world.NextId, 0) == null && world.CachedViews == 1, "missing IDs do not create profiles");
        world.View(id, 3);
        world.Evict(8);
        Check(world.CachedViews == 1, "cache retained five months after the most recent access");
        world.Evict(9);
        Check(world.CachedViews == 0, "cache evicted six months after the most recent access");
        var rebuilt = world.View(id, 9);
        Check(rebuilt != null && rebuilt.Name == profile.Name && rebuilt.Staff == profile.Staff && rebuilt.Cash == profile.Cash
            && rebuilt.Employees.SequenceEqual(profile.Employees), "profile regenerates with the same details");
        Check(before == Snapshot(world), "view, touch, and eviction preserve persisted simulation state");
    }

    private static void CheckViewReplay()
    {
        const int reloadMonth = 4;
        const int lastViewedMonth = 8;
        const int expiryMonth = lastViewedMonth + 6;
        const int reopenMonth = 30;
        var watched = CreateWorld(30, 10_000m, workers: true);
        var control = CreateWorld(30, 10_000m, workers: true);
        var opening = Balances(watched.Regions.Single());
        long id = FirstActiveId(watched);
        Check(watched.TryLocate(id, out _, out var bucket, out _) && !bucket.IsIndividual,
            "view replay exercises an anonymous enterprise");
        var initial = watched.View(id, 0);
        Check(initial != null && initial.Employees.Length > 0, "the watched enterprise starts with employee names");

        for (int month = 1; month <= reopenMonth; month++)
        {
            watched.Advance(month);
            control.Advance(month);

            if (month <= lastViewedMonth)
            {
                var preview = watched.Preview(id, month);
                var expanded = watched.View(id, month);
                Check(preview != null && preview.Employees.Length == 0 && preview.Name == initial.Name
                    && expanded != null && expanded.Employees.Length > 0 && expanded.Employees[0] == initial.Employees[0]
                    && watched.CachedViews == 1 && watched.CachedEmployeeViews == 1,
                    $"month {month} repeated anonymous enterprise views preserve deterministic names");
                if (month == reloadMonth)
                    watched = RoundTrip(watched);
            }

            if (month == expiryMonth - 1)
                Check(watched.CachedViews == 1 && watched.CachedEmployeeViews == 1,
                    "the last opened profile and its employee names survive five months of inactivity");
            if (month >= expiryMonth)
                Check(watched.CachedViews == 0 && watched.CachedEmployeeViews == 0,
                    $"month {month} the unopened profile and employee cache have expired");

            watched.ValidateLedger(month);
            control.ValidateLedger(month);
            CheckRegion(watched.Regions.Single(), opening, month);
            Check(control.CachedViews == 0 && control.CachedEmployeeViews == 0 && Snapshot(watched) == Snapshot(control),
                $"month {month} frequent views, reload, and inactivity preserve the same-seed economic ledger");
        }

        var reopened = watched.Preview(id, reopenMonth);
        Check(reopened != null && reopened.Name == initial.Name && reopened.Staff > 0 && reopened.Employees.Length == 0
            && watched.CachedViews == 1 && watched.CachedEmployeeViews == 0,
            "reopening after expiration restores the company without generating employee names");
        var regenerated = watched.View(id, reopenMonth);
        var firstOpened = control.View(id, reopenMonth);
        Check(regenerated != null && firstOpened != null && regenerated.Employees.Length > 0
            && regenerated.Id == firstOpened.Id && regenerated.Name == firstOpened.Name
            && regenerated.Sector == firstOpened.Sector && regenerated.Region == firstOpened.Region
            && regenerated.Staff == firstOpened.Staff && regenerated.Cash == firstOpened.Cash
            && regenerated.Employees.SequenceEqual(firstOpened.Employees),
            "the expired company regenerates the same profile and employees as the previously unviewed same-seed company");
        Check(Snapshot(watched) == Snapshot(control), "regenerating anonymous enterprise profiles preserves the ledger");
    }

    private static void CheckTransfers()
    {
        var world = CreateWorld(30, 1_000m, workers: true);
        var region = world.Regions[0];
        var pool = region.Buckets[0];
        var origin = pool.Segments[0];
        long id = origin.First + 1;
        long active = world.ActiveCount, nextId = world.NextId;
        var opening = Balances(region);
        int bucketCount = region.Buckets.Count;

        Check(world.TryPromote(region.Id, "repair", id) == null && world.TryPromote(region.Id, pool.Sector, nextId) == null,
            "promotion requires an active member of the selected pool");
        var individual = world.TryPromote(region.Id, pool.Sector, id);
        Check(individual != null && individual.IsIndividual && individual.Count == 1 && individual.Staff == 1 && individual.Cash == 3_000m
            && individual.Segments.Single() == new L3Segment(id, 1, origin.Month, origin.Source), "promotion transfers the original ID and its share");
        Check(pool.Count == origin.Count - 1 && region.Buckets.Count == bucketCount + 1 && world.ActiveCount == active && world.NextId == nextId,
            "promotion moves one company without issuing a new ID");
        Check(world.TryPromote(region.Id, pool.Sector, id) == individual && region.Buckets.Count == bucketCount + 1,
            "repeat promotion returns the same individual");
        CheckRegion(region, opening, 0);
        var loaded = RoundTrip(world);
        Check(loaded.TryLocate(id, out _, out var restored, out var restoredSegment) && restored.IsIndividual
            && restoredSegment == individual.Segments[0], "save and load preserve the promoted company");

        Check(world.TryDemote(region.Id, pool.Sector, id), "demote the individual into its original pool");
        Check(!world.TryDemote(region.Id, pool.Sector, id) && region.Buckets.Count == bucketCount
            && pool.Count == origin.Count && world.ActiveCount == active && world.NextId == nextId
            && pool.Segments.Contains(new L3Segment(id, 1, origin.Month, origin.Source)), "demotion preserves ID and origin");
        CheckRegion(region, opening, 0);
        Check(world.TryPromote(region.Id, pool.Sector, id) != null, "demoted member can be promoted by the same ID");

        var tail = region.Buckets.Single(bucket => bucket.Sector == "logistics");
        long retired = nextId - 1;
        Check(world.View(retired, 0) != null, "tail member exists before retirement");
        world.Retire(tail, 1);
        Check(world.View(retired, 0) == null && world.NextId == nextId && world.ActiveCount == active - 1,
            "retirement clears the last ID without rolling back the allocator");
        world.AddBatch(tail, 1, 0, "probe-replacement");
        Check(world.View(nextId, 0) != null && world.View(retired, 0) == null && world.ActiveCount == active,
            "a replacement uses a new ID after retirement");
    }

    private static L3World CreateWorld(long companies, decimal funding, bool workers, int regions = 1)
    {
        var world = new L3World { Seed = Seed, Month = 0 };
        long regionCompanies = companies / regions;
        long perSector = regionCompanies / 3;
        for (int i = 0; i < regions; i++)
        {
            var region = new L3Region
            {
                Id = i == 0 ? "USA" : "JPN",
                Wage = 1_000m,
                MonthlyDemand = regionCompanies * 1_500m,
                HouseholdComputers = regionCompanies * 100L,
                FreeWorkers = workers ? regionCompanies / 5 : 0,
                Savings = regionCompanies * funding * 2,
                Capital = regionCompanies * funding * 2,
                Wallet = regionCompanies * funding * 2
            };
            world.Regions.Add(region);
            foreach (string sector in new[] { "local", "repair", "logistics" })
            {
                long count = sector == "logistics" ? regionCompanies - 2 * perSector : perSector;
                var bucket = new L3Bucket
                {
                    Sector = sector,
                    Staff = workers ? count : 0,
                    Cash = count * funding * 3,
                    Capacity = workers ? count * region.Wage * 2.5m : 0
                };
                region.Buckets.Add(bucket);
                world.AddBatch(bucket, count, 0, "probe-opening");
            }
        }
        return world;
    }

    private static int SegmentCount(L3World world) =>
        world.Regions.Sum(region => region.Buckets.Sum(bucket => bucket.Segments.Count));

    private static long FirstActiveId(L3World world) =>
        world.Regions.SelectMany(region => region.Buckets).SelectMany(bucket => bucket.Segments)
            .Select(segment => segment.First).FirstOrDefault();

    private static (long Workers, decimal Money) Balances(L3Region region) =>
        (region.FreeWorkers + region.Buckets.Sum(bucket => bucket.Staff),
            region.Savings + region.Capital + region.Wallet + region.Buckets.Sum(bucket => bucket.Cash));

    private static void CheckRegion(L3Region region, (long Workers, decimal Money) opening, int month)
    {
        var current = Balances(region);
        Check(current.Workers == opening.Workers, $"{region.Id} month {month} conserved workers");
        Check(current.Money == opening.Money, $"{region.Id} month {month} conserved money ({opening.Money} -> {current.Money})");
        Check(region.FreeWorkers >= 0 && region.Savings >= 0 && region.Capital >= 0 && region.Wallet >= 0,
            $"{region.Id} month {month} household and capital balances are nonnegative");
        foreach (var bucket in region.Buckets)
        {
            Check(bucket.Count >= 0 && bucket.Staff >= 0 && bucket.Cash >= 0 && bucket.Capacity >= 0
                && bucket.Revenue >= 0 && bucket.Payroll >= 0 && bucket.Purchases >= 0,
                $"{region.Id} month {month} {bucket.Sector} balances and flows are nonnegative");
            Check(bucket.Count == bucket.Segments.Sum(segment => segment.Count),
                $"{region.Id} month {month} {bucket.Sector} ID ranges cover the bucket count");
        }
    }

    private static string Snapshot(L3World world) => JsonSerializer.Serialize(world);

    private static void Check(bool condition, string rule)
    {
        if (!condition) throw new InvalidOperationException(rule);
    }
}
#endif
