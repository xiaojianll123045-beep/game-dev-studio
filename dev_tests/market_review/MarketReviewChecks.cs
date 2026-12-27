#if DEBUG
using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Godot;

public partial class MarketReviewChecks : Node
{
    private static void Check(bool condition, string assertion)
    {
        if (!condition) throw new InvalidOperationException(assertion);
        GD.Print("MARKET REVIEW PASS " + assertion);
    }

    public override void _Ready()
    {
        try
        {
            switch (OS.GetCmdlineUserArgs().FirstOrDefault())
            {
                case "events": Events(); break;
                case "empire-incidents": EmpireIncidents(); break;
                case "macro": Macro(); break;
                case "regional-sales": RegionalSales(); break;
                case "culture": Culture(); break;
                default: throw new InvalidOperationException("Specify a case");
            }
            GD.Print("MARKET REVIEW DONE " + OS.GetCmdlineUserArgs().First());
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private static void Culture()
    {
        var project = new GameProject { OriginalReleaseMonth = 1, PublishedReviewScore = 10 };
        var metrics = new LiveOpsMetrics { ObservedSales = 100, ActivePlayers = 58, LastSettledMonth = 10 };
        Check(!LiveOpsSystem.HasCultureMarketEvidence(project, metrics), "no sales cannot seed a culture market");
        project.SetBookedUnits(100);
        Check(!LiveOpsSystem.HasCultureMarketEvidence(project, null) && !LiveOpsSystem.HasCultureMarketEvidence(project, metrics),
            "missing or estimated activity cannot count as retention");
        metrics.LastActivityMonth = 2;
        metrics.ActivePlayers = 0;
        Check(!LiveOpsSystem.HasCultureMarketEvidence(project, metrics), "zero retained players cannot seed a culture market");
        metrics.ActivePlayers = 58;
        Check(LiveOpsSystem.HasCultureMarketEvidence(project, metrics), "shipped sales and later retention qualify without a review threshold");
        metrics.Paused = true;
        Check(!LiveOpsSystem.HasCultureMarketEvidence(project, metrics), "paused operations cannot supply a retention witness");
        metrics.Paused = false;

        const int module = DesignBlueprint.LargeMaps;
        var origin = new IndustryInfluenceWork("origin", "Origin", IndustryInfluence.PlayerStudioId, "Player",
            GameGenre.SIM, GameTheme.Modern, 1, module);
        var lineage = new IndustryInfluence();
        bool qualified = false;
        void Ship(int month, int mask)
        {
            var work = new IndustryInfluenceWork("peer/" + month, "Peer release", "studio/" + month, "Peer",
                origin.Genre, origin.Theme, month, mask);
            lineage.Record(work, new(origin, origin, module), null, id => id == origin.WorkId && qualified &&
                LiveOpsSystem.HasCultureMarketEvidence(project, metrics));
        }
        Ship(2, module);
        Ship(8, module | DesignBlueprint.LocalCoop);
        Ship(14, module);
        Check(lineage.Events.Count == 3 && lineage.Culture.Count == 0 && !lineage.Markets.Any(), "adoption alone cannot open a player market");
        qualified = true;
        Ship(20, module);
        Check(lineage.Culture.Single().Origin == origin && lineage.Markets.Count() == 1 &&
            lineage.Quote(origin.Genre, module, 20).Factor == 1 && lineage.Quote(origin.Genre, module, 21).Factor > 1,
            "eligible lineage opens a permanent market from the following month");
        var restored = new IndustryInfluence();
        restored.Restore(lineage.Releases, lineage.Events, lineage.Culture, lineage.Markets);
        Check(restored.Markets.Count() == 1 && restored.Quote(origin.Genre, module, 100).Factor > 1,
            "a saved recognition remains permanent after reload");
    }

    private static void RegionalSales()
    {
        var dev = new GameDevManager();
        var p = new GameProject { Name = "Regional release", Market = new() { LastMonth = 200, Gross = 1000 } };
        p.SetBookedUnits(100);
        p.Market.Receipts.Add(new(200, 0, 1, 1, 1, 0, 1, 1, 1, 1, 100, 1000, 700, null, 0));
        p.MonthlySalesHistory.Add(700);
        dev.RecordRegionalGameSales(p, 200, 12, 90, 63);
        dev.RecordRegionalGameSales(p, 200, 8, 110, 80);
        Check(p.Market.RegionalReceipts.Single() == new RegionalGameSalesReceipt(200, 20, 200, 143),
            "the same month's regional receipts aggregate by title");
        Check(p.Sales == 120 && p.Market.Gross == 1200 && p.MonthlySalesHistory.SequenceEqual(new[] { 843f }),
            "regional sales enter the same month's title totals");
        Check(p.Market.Receipts.Single().Units == 100 && p.Market.Receipts.Single().Gross == 1000 && p.Revenue == 0,
            "storefront demand inputs stay separate and recording never reposts cash");
        dev.RecordRegionalGameSales(p, 201, 2, 20, 14);
        Check(p.MonthlySalesHistory.SequenceEqual(new[] { 843f, 14f }) && dev.TotalRevenue == 157,
            "a regional-only month posts its own history entry");
        var restored = System.Text.Json.JsonSerializer.Deserialize<GameSalesAccount>(System.Text.Json.JsonSerializer.Serialize(p.Market));
        Check(restored.RegionalReceipts.SequenceEqual(p.Market.RegionalReceipts) && restored.Gross == 1220,
            "regional receipts round-trip through title market save data");
        Check(System.Text.Json.JsonSerializer.Deserialize<GameSalesAccount>("{\"Gross\":1000}").RegionalReceipts.Count == 0,
            "earlier title market saves load without adding regional sales twice");
        dev.Free();
    }

    private static void Macro()
    {
        var offer = new IndustryHardwareOffer("console", 2, 1, 1, 1);
        var regular = IndustryHardwareMarkets.Allocate([offer], 1983, 36);
        var shocked = IndustryHardwareMarkets.Allocate([offer], 1983, 36, consoleCrash: true);
        Check(regular.Wait.Experience < shocked.Wait.Experience && regular.PerformancePool == shocked.PerformancePool,
            "1983 only the affected shelf has more waiting consumers");
        var game = new GameManager();
        typeof(GameManager).GetField("_calendar", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .SetValue(game, new StudioCalendar(0, 0, 1980, StudioScenarioKind.Industry));
        typeof(GameManager).GetProperty(nameof(GameManager.GameMonth)).SetValue(game, 36);
        Check(game.IndustryYear == 1983 && game.IndustryCrisisDemandFactor == 1,
            "the 1983 calendar alone applies no global demand cut");
        Check(new[] { "NA", "EU", "EA", "EM", "AU" }.All(area => !game.IsRegionalConsoleCrash(area, 0)),
            "the 1983 calendar alone raises no regional console crash");
        Check(game.RegionalGameDemandFactor(Platform.Console, 36) == 1 && game.RegionalGameDemandFactor(Platform.PC, 36) == 1,
            "console and PC demand start neutral until the first regional economic report");
        game.Free();
    }

    private static void Events()
    {
        var studio = new GameManager { GameMonth = 8 };
        try
        {
            SetYear(studio, 2030);
            typeof(GameManager).GetProperty("IndustryHeadless", Instance).SetValue(studio, true);
            var development = new GameDevManager { Name = "GameDevManager" };
            studio.AddChild(development);
            studio.AddChild(new EmployeeManager { Name = "EmployeeManager" });
            Check(Enumerable.Range(0, 7).All(i => !BlackSwanManager.CanRunTemplate(i, studio)), "late year without products or recession has no built-ins");
            Check(BlackSwanManager.CanRunTemplate(7, studio), "Mod slot remains eligible");

            GameProject Work(string id, bool released = true, bool openWorld = true, int units = 100,
                PostReleaseType kind = PostReleaseType.None) => new()
            {
                DesktopId = id, Name = id, IsReleased = released, EquippedComponents = openWorld ? ["open_world"] : [],
                Sales = units, OriginalReleaseMonth = 1, PostRelease = kind
            };
            development.CompletedProjects.AddRange([Work("first"), Work("second"), Work("unsold", units: 0),
                Work("linear", openWorld: false), Work("port", kind: PostReleaseType.Port)]);
            development.Projects.AddRange([development.CompletedProjects[0], Work("upcoming", released: false)]);
            Check(!BlackSwanManager.CanRunTemplate(0, studio), "unreleased, unsold, unrelated, duplicate and port entries do not create fatigue");

            var swan = new IndustryReplaySwan("openworld_fatigue", 6, 4, false, 0, new() { ["genre_sales_openworld"] = .6f }, false, 0);
            BlackSwanManager.RestoreReplay(studio, [swan]);
            Check(BlackSwanManager.ActiveEvents.Count == 0 && BlackSwanManager.EventHistory.Single().RemainingMonths == 0,
                "unsupported late-year replay moves to history");

            SetYear(studio, 1980);
            development.CompletedProjects.Add(Work("third", kind: PostReleaseType.Sequel));
            Check(BlackSwanManager.CanRunTemplate(0, studio), "early-year marketed open-world works meet the red-ocean threshold");
            ulong seed = Enumerable.Range(1, 1000).Select(i => (ulong)i)
                .First(i => new IndustryReplayState { Seed = i }.Get("black-swan").NextDouble() < .03);
            using (new IndustryReplay.Detached(seed)) BlackSwanManager.MonthlyTick(studio);
            var active = BlackSwanManager.ActiveEvents.Single();
            Check(active.Id == swan.Id && active.RemainingMonths == 6, "the monthly draw starts the early-year story");
            active.RemainingMonths = 4;
            active.PlayerResponded = true;
            active.PlayerChoice = 1;
            var replay = JsonSerializer.Deserialize<IndustryReplaySwan[]>(JsonSerializer.Serialize(BlackSwanManager.CaptureReplay()));
            var saved = development.CompletedProjects.Select(RoundTripProject).ToArray();
            development.Projects.Clear();
            development.CompletedProjects.Clear();
            development.CompletedProjects.AddRange(saved);
            BlackSwanManager.RestoreReplay(studio, replay);
            active = BlackSwanManager.ActiveEvents.Single();
            Check(active.Id == swan.Id && active.RemainingMonths == 4 && active.PlayerResponded && active.PlayerChoice == 1,
                "saved project facts restore the same eligible story including timer and response");
            BlackSwanManager.RestoreReplay(studio, [swan with { Id = "economic_crisis", TemplateIndex = 2, Responded = true }]);
            Check(!studio.HasEconomicRecession && BlackSwanManager.ActiveEvents.Single().Id == "economic_crisis",
                "an active recession story still restores after the economic signal has cleared");
            BlackSwanManager.ResetReplay();

            var game = new GameProject { EquippedComponents = ["open_world"], PublishedReviewScore = 86 };
            var fatigue = new BlackSwanEvent { Id = "openworld_fatigue", ActiveModifiers = new() { ["genre_sales_openworld"] = .6f } };
            BlackSwanManager.ActiveEvents.Add(fatigue);
            Check(BlackSwanManager.GetSalesModifier(game) == .6f && BlackSwanManager.GetSalesModifier(new()) == 1, "fatigue targets open-world component");
            fatigue.PlayerResponded = true;
            Check(BlackSwanManager.GetSalesModifier(game) == .8f, "adjusting release strategy halves sales penalty");
            fatigue.PlayerChoice = 1;
            Check(BlackSwanManager.GetSalesModifier(game) == 1.2f, "score above 85 improves fatigued market demand");
            game.PublishedReviewScore = 85;
            Check(BlackSwanManager.GetSalesModifier(game) == .6f, "score of 85 keeps the full penalty");
            BlackSwanManager.ResetReplay();
            BlackSwanManager.ActiveEvents.Add(BlackSwanManager.CreateEconomicCrisis());
            Check(BlackSwanManager.GetSalesModifier(game) == .8f, "economic crisis reduces new orders by 20 percent");
            BlackSwanManager.ResetReplay();
        }
        finally { BlackSwanManager.ResetReplay(); FreeIncidentStudio(studio); }
    }

    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void SetYear(GameManager game, int year) => typeof(GameManager).GetField("_calendar", Instance)
        .SetValue(game, new StudioCalendar(0, 0, year, StudioScenarioKind.Industry));

    private static void FreeIncidentStudio(GameManager studio)
    {
        // The detached fixture never runs _Ready to attach this input node and its timer.
        var touch = studio.TouchContext;
        ((Timer)typeof(TouchContextInput).GetField("_timer", Instance).GetValue(touch)).Free();
        touch.Free();
        studio.Free();
    }

    private static GameProject RoundTripProject(GameProject project)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        string saved = (string)typeof(GameManager).GetMethod("SerializeProj", flags).Invoke(null, [project]);
        using var json = JsonDocument.Parse(saved);
        return (GameProject)typeof(GameManager).GetMethod("DeserializeProj", flags).Invoke(null, [json.RootElement]);
    }

    private static void EmpireIncidents()
    {
        const int month = 8;
        var studio = new GameManager { GameMonth = month };
        var industry = (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", Instance).GetValue(studio);
        var service = typeof(Services).GetProperty(nameof(Services.GameManager));
        var previous = service.GetValue(null);
        service.SetValue(null, studio);
        try
        {
            var rules = EmpireScenario.Load(FileAccess.GetFileAsString("res://scripts/EmpireScenario.json"));
            int Seed(int salt, double from, double below) => Enumerable.Range(1, 100_000).First(seed =>
                EmpireState.Draw(seed, month, salt) is var roll && roll >= from && roll < below);
            int defect = Seed(81, 0, .012), breach = Seed(82, .002, .015), rareBreach = Seed(82, 0, .002);
            EmpireState Close(int year, int seed, double hardware = 0, bool secure = false, double sales = 0,
                EmpireKind[] divisions = null, int unresolved = -1, bool suite = false, bool owned = true)
            {
                SetYear(studio, year);
                var model = new EmpireState { Defect = unresolved, LockIn = .5 };
                if (owned) industry.Empire = model;
                foreach (var kind in divisions ?? []) model.Divisions.Add(new() { Kind = kind });
                if (suite)
                {
                    var security = new EmpireSoftware { Id = "security", Region = "NA", Users = 100 };
                    model.Divisions.Add(new() { Kind = EmpireKind.Software, Staff = security.Locked, Target = security.Locked });
                    model.Products.Add(security);
                }
                if (!model.Close(new() { Month = month, Year = year, Seed = seed, Rules = rules,
                    HardwareRevenue = hardware, TotalRevenue = sales, SecureKernel = secure, Pay = (_, _) => true,
                    Receive = (_, _) => {} })) throw new InvalidOperationException("Empire did not close the month");
                return model;
            }

            Check(Close(1980, defect, hardware: 500).History.Single(n => n.Code == "defect").Month == month,
                "early hardware revenue can trigger a defect");
            Check(Close(2030, defect, sales: 500).Defect == -1, "late unrelated revenue cannot trigger a hardware defect");
            var pending = Close(1980, defect, hardware: 500, unresolved: 1);
            Check(pending.Defect == 1 && pending.History.All(n => n.Code != "defect"), "unresolved defect prevents a duplicate");
            Check(Close(2030, breach, divisions: [EmpireKind.OS, EmpireKind.Store]).SecurityIncident == -1,
                "late organization with OS and store divisions has no exposed product");

            var os = industry.OperatingSystem;
            os.Release = new(HardwareEngineeringKernel.Balanced, default, false, IndustryOsDistribution.Oem, 1, 2, 1);
            Check(Close(1980, breach, divisions: [EmpireKind.OS]).SecurityIncident == -1, "published OS without deployments is unexposed");
            os.LicensedBase = 100;
            var attack = Close(1980, breach, divisions: [EmpireKind.OS]);
            Check(attack.SecurityIncident == month && attack.StandingDelta == -5 && attack.LockIn == .45 &&
                attack.History.Any(n => n.Code == "breach"), "early deployed OS can suffer a breach with the original loss");
            Check(Close(1980, breach, secure: true, divisions: [EmpireKind.OS]).SecurityIncident == -1 &&
                Close(1980, breach, divisions: [EmpireKind.OS], suite: true).SecurityIncident == -1,
                "secure kernel and active security suite retain their lower incident probability");
            var protectedAttack = Close(1980, rareBreach, secure: true, divisions: [EmpireKind.OS, EmpireKind.Legal]);
            Check(protectedAttack.SecurityIncident == month && protectedAttack.StandingDelta == -2,
                "protection retains a rare breach chance and legal retains its damage buffer");
            Check(Close(1980, breach, divisions: [EmpireKind.OS], owned: false).SecurityIncident == -1,
                "a detached Empire cannot borrow the active campaign's exposures");
            os.LicensedBase = 0;
            os.EmbeddedRevisions.Add(1, 1);
            industry.Hardware.Products.Add(new() { Id = 1, ShippedUnits = 10 });
            Check(Close(1980, breach, divisions: [EmpireKind.OS]).SecurityIncident == month, "embedded OS shipments are exposure");

            var store = industry.Commerce.Trials["store"] = new() { Joined = 3, LastOperated = month };
            Check(Close(1980, breach, divisions: [EmpireKind.Store]).SecurityIncident == -1, "store without accounts is unexposed");
            industry.Commerce.Accounts = 100;
            Check(Close(1980, breach, divisions: [EmpireKind.Store]).SecurityIncident == month, "an operating early store with accounts is exposed");
            store.Paused = true;
            Check(Close(2030, breach, divisions: [EmpireKind.Store]).SecurityIncident == -1, "paused store does not borrow exposure from residual accounts");
        }
        finally { service.SetValue(null, previous); FreeIncidentStudio(studio); }
    }
}
#endif
