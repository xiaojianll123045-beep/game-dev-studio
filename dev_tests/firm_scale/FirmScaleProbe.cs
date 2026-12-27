#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class FirmScaleProbe : Node
{
    private const ulong Seed = 198001;
    private const int Year = 1980;
    private const string Home = "USA";

    public override async void _Ready()
    {
        try
        {
            Check(SteamManager.QaIsolationActive && !SteamManager.Initialized && DisplayServer.GetName() == "headless",
                "require the isolated headless profile");
            Check(Guid.TryParse(OS.GetEnvironment("GDT_FIRM_SCALE_QA_MVID"), out var expected) &&
                expected == typeof(GameManager).Module.ModuleVersionId, "Debug assembly MVID matches the launcher");
            var args = OS.GetCmdlineUserArgs();
            Check(args.Length == 1 && args[0] is "500" or "1000" or "threshold", "select one scale case");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GD.Seed(Seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(Seed);
            string area = EconomicRegionCatalog.ForEconomy(Home);
            game.SetCareerOpening(Year, area, WorldOpening.For(Year).Area(area).StandardCash, Home);
            game.Founder.HasCreated = true;
            game.Founder.CompanyName = "QA Firm Scale";
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int frame = 0; frame < 3000 && (game.AnnualHistory == null || game.Engines.Count == 0); frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(game.HasIndustryCampaign && game.AnnualHistory != null && game.Engines.Count > 0 &&
                game.GameMonth == 0 && game.Kernel.Month == 0 && game.ReplayStreams?.Seed == Seed, "production career M0 ready");
            game.SetStudioClockPaused(true);
            game.SetProcess(false);
            game.CloseAll();
            game.FirmScaleCheck(args[0]);
            GD.Print("FIRM_SCALE PASS " + args[0]);
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("FIRM_SCALE FAIL " + error);
            GetTree().Quit(1);
        }
    }

    internal static void Check(bool condition, string rule)
    {
        if (!condition) throw new InvalidOperationException(rule);
    }
}

public partial class GameManager
{
    private readonly record struct FirmScaleMemory(long ManagedBytes, long PrivateBytes, long WorkingSetBytes,
        long PeakWorkingSetBytes, long AllocatedBytes)
    {
        internal static FirmScaleMemory Sample(Process process, bool collect = false)
        {
            long managed = GC.GetTotalMemory(collect);
            process.Refresh();
            return new(managed, process.PrivateMemorySize64, process.WorkingSet64, process.PeakWorkingSet64,
                GC.GetTotalAllocatedBytes(precise: true));
        }
    }

    internal void FirmScaleCheck(string scenario)
    {
        const string economy = "JPN";
        string area = EconomicRegionCatalog.ForEconomy(economy);
        FirmScaleProbe.Check(area != null && HomeEconomy != economy, "count excludes the player domicile");
        bool threshold = scenario == "threshold";
        int count = threshold ? 9999 : int.Parse(scenario, System.Globalization.CultureInfo.InvariantCulture);
        var enterprise = new DmEnterpriseState { EffectiveMonth = 1, LastCommittedMonth = 0 };
        DynamicMarket.Enterprise = enterprise;
        var ids = new List<int>();
        var studios = new List<AIStudio>();
        using var process = Process.GetCurrentProcess();
        var baseline = FirmScaleMemory.Sample(process, collect: true);
        Run(1, count, nominal: 100);
        if (threshold) Run(2, 1, nominal: 1000);

        void Run(int month, int addition, int nominal)
        {
            FirmScaleProbe.Check(enterprise.Begin(month, month - 1), "open isolated enterprise transaction");
            var oldIds = ids.ToArray();
            for (int i = 0; i < addition; i++)
            {
                string name = FormattableString.Invariant($"QA Scale Office {ids.Count + 1:D5}");
                var studio = new AIStudio { Name = name, FoundedMonth = -24, EmployeeCount = ids.Count < 3 ? 12 : 8,
                    Money = 2_000_000, SharesOutstanding = 100 };
                studio.Shareholders.Add(StudioShares.Founder, studio.SharesOutstanding);
                string key = IndustryReplay.StudioKey(name);
                Industry.CompanyRegister.Register(key);
                int id = Industry.CompanyRegister.Find(key);
                _competitor.Studios.Add(studio);
                // Seed only fixture inputs. The production snapshot allocates all unit keys and members.
                var company = new CompetitorLegalCompany { Id = id, Name = name, Founded = studio.FoundedMonth,
                    Tier = CompetitorTier.Specialist, Asset = "software", RegisteredOffice = new(area, "qa-scale") };
                Population.Active.Add(company);
                IndexPopulationCompany(company);
                RecordDmFirmCountry(id, area, economy, month);
                ids.Add(id);
                studios.Add(studio);
            }
            GameMonth = month;
            var beforeFreeze = FirmScaleMemory.Sample(process);
            FreezeDmFirmUnits(month);
            var afterFreeze = FirmScaleMemory.Sample(process);
            enterprise.Commit(month);
            var view = ReadDmFirmUnits();
            FirmScaleProbe.Check(view != null && view.Month == month &&
                view.Countries.Single(row => row.Economy == economy) == new DmFirmCountryCount(economy, ids.Count, nominal),
                "formal freeze produces the expected country E and nominal capacity");
            FirmScaleProbe.Check(ids.Take(oldIds.Length).SequenceEqual(oldIds) &&
                ids.Zip(studios).All(pair => Industry.CompanyRegister.Find(IndustryReplay.StudioKey(pair.Second.Name)) == pair.First),
                "scale and tier changes preserve permanent registry IDs");
            var units = enterprise.Units.Units.Where(row => row.Key.Economy == economy).ToArray();
            CheckBatches(0, ids.Skip(3).ToArray());
            CheckBatches(1, ids.Take(3).ToArray());
            FirmScaleProbe.Check(units.All(row => row.Key.Industry == EmpireKind.Software && row.Key.TechnologyBand == 0 &&
                row.Key.SizeBand is 0 or 1 && row.Key.Currency == "SIM") &&
                units.SelectMany(row => row.Members).Order().SequenceEqual(ids), "partition includes every original ID exactly once");

            var beforeShared = FirmScaleMemory.Sample(process);
            int scans = 0;
            if (!threshold) scans = FirmScaleCompareShared(units, ids, studios, area, month);
            var afterShared = FirmScaleMemory.Sample(process);
            var retained = FirmScaleMemory.Sample(process, collect: true);
            if (scenario == "500")
            {
                FirmScaleCheckCandidateSelection(area, month);
                FirmScaleCheckCrossGroupShelf(units, ids, studios, area, month);
            }
            GD.Print("FIRM_SCALE COUNTS " + JsonSerializer.Serialize(new { scope = "fixture", month, companies = ids.Count, nominal,
                full = units.Count(row => !row.Remainder), remainders = units.Where(row => row.Remainder).Select(row => row.Members.Length),
                sharedRequests = threshold ? 0 : ids.Count, observedPublicScans = scans }));
            GD.Print("FIRM_SCALE MEMORY " + JsonSerializer.Serialize(new { scope = "fixture", month, companies = ids.Count,
                baseline, beforeFreeze, afterFreeze, beforeShared, afterShared, retained,
                managedRetainedDelta = retained.ManagedBytes - baseline.ManagedBytes,
                privateRetainedDelta = retained.PrivateBytes - baseline.PrivateBytes,
                processPeakGrowth = retained.PeakWorkingSetBytes - baseline.PeakWorkingSetBytes,
                freezeAllocated = afterFreeze.AllocatedBytes - beforeFreeze.AllocatedBytes,
                sharedAllocated = afterShared.AllocatedBytes - beforeShared.AllocatedBytes }));

            void CheckBatches(int band, int[] expected)
            {
                var batches = units.Where(row => row.Key.SizeBand == band).ToArray();
                int expectedCount = (expected.Length + nominal - 1) / nominal;
                FirmScaleProbe.Check(batches.Length == expectedCount, $"band {band} has {expectedCount} batches");
                for (int i = 0; i < batches.Length; i++)
                {
                    var batch = batches[i];
                    int members = Math.Min(nominal, expected.Length - i * nominal);
                    FirmScaleProbe.Check(batch.Ordinal == i && batch.NominalSize == nominal && batch.Remainder == (members < nominal) &&
                        batch.Members.SequenceEqual(expected.Skip(i * nominal).Take(members)), $"stable member IDs and exact remainder in {band}/{i}");
                }
            }
        }
    }

    private int FirmScaleCompareShared(DmFirmUnit[] units, List<int> ids, List<AIStudio> studios, string region, int month)
    {
        const SoftwareCategory category = SoftwareCategory.Office;
        var target = new SoftwareSystemSupport("qa-scale-system", 1);
        var buyout = Release(42, SoftwareMode.Buyout);
        var subscription = Release(13, SoftwareMode.Subscription);
        DmFirmShelf[] shelves = [new(buyout, "qa-scale-buyout", region), new(subscription, "qa-scale-subscription", region)];
        var market = new DmFirmExpansionMarket(this, month, shelves);
        var installed = new RivalResearchInstalledMarket(this, month);
        var byId = ids.Zip(studios).ToDictionary(pair => pair.First, pair => pair.Second);
        var evaluations = new HashSet<DmFirmShelf[]>(ReferenceEqualityComparer.Instance);
        // A nonempty comparable scan materializes a fresh array. Count actual materializations
        // by reference and separately verify that every request in each batch reuses its array.
        foreach (var unit in units)
        {
            DmFirmShelf[] first = null;
            foreach (int id in unit.Members)
            {
                var lookup = market.PublicComparables(byId[id], region);
                FirmScaleProbe.Check(lookup != null, $"company {id} uses its frozen batch");
                var cached = lookup(target, category);
                first ??= cached;
                evaluations.Add(cached);
                var direct = DmFirmComparableShelves(shelves, region, month - 1, target, category);
                FirmScaleProbe.Check(ReferenceEquals(first, cached) && cached.Length == 2 && cached.SequenceEqual(direct),
                    $"company {id} reuses its group array and preserves catalog order");
                var a = DmFirmObserve(region, target, category, installed, shelves, [], buyout, publicComparables: cached);
                var b = DmFirmObserve(region, target, category, installed, shelves, [], buyout);
                FirmScaleProbe.Check(a.BuyoutSpend == b.BuyoutSpend && a.SubscriptionSpend == b.SubscriptionSpend &&
                    a.CompatibleDevices.Equals(b.CompatibleDevices) && a.Competitors == b.Competitors && a.Competitors == 1 &&
                    a.BuyoutPrices.SequenceEqual(b.BuyoutPrices) && a.SubscriptionPrices.SequenceEqual(b.SubscriptionPrices),
                    $"company {id} shares public inputs and receives the same market slice as direct calculation");
            }
        }
        FirmScaleProbe.Check(evaluations.Count == units.Length, "one actual materialization per frozen batch");
        return evaluations.Count;

        SoftwareRelease Release(int price, SoftwareMode mode) => new() {
            Plan = new() { Genre = (int)category, Mode = mode, Price = price, MonthlyPrice = price, ProductLine = new() },
            ProductLine = new() { SupportedSystems = [target] }
        };
    }
}
#endif
