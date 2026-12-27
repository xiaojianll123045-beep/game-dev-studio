#if DEBUG
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

public partial class IndustryGateCareer : Node
{
    public override async void _Ready()
    {
        try {
            var args = OS.GetCmdlineUserArgs();
            string output = args[0];
            bool openingConsole = args.Length == 2 && args[1] == "opening-console";
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GlobalSettings.CustomSavePath = "";
            StudioSaveLibrary.ActivePath = null;
            const ulong seed = 198001;
            GD.Seed(seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(seed);
            if (!openingConsole) game.SetCareerOpening(1970, "NA", WorldOpening.For(1970).Area("NA").StandardCash);
            game.Founder.HasCreated = game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 180 && game.Engines.Count == 0; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (openingConsole) game.CheckOpeningConsoleCareer(output);
            else game.CheckIndustryGateCareer(output);
            GetTree().CurrentScene = this;
            game.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print(openingConsole ? "OPENING_CONSOLE_PASS" : "INDUSTRY_GATE_PASS");
            GetTree().Quit();
        } catch (Exception error) { GD.PrintErr("INDUSTRY_GATE_FAIL " + error); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    internal void CheckIndustryGateCareer(string output)
    {
        static void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
            GD.Print("INDUSTRY_GATE_CHECK " + reason);
        }
        Check(IndustryYear == 1970 && !WorldTechnology.IsAvailable("device.Home") &&
            !WorldTechnology.IsAvailable("media.Cartridge"), "1970 lacks the future console and cartridge input receipts");
        _tutorialMgr.SkipAll();
        _res.Money = 5_000_000;
        OnMonthEnd();
        string start = Path.Combine(output, "start.json");
        Check(SaveGame(start), "saved early career");
        var tech = IndustryTech;
        var inventor = RivalTechCompany(_competitor.Studios.First().Name);
        void Discover(string id) {
            if (WorldTechnology.IsAvailable(id)) return;
            foreach (string prerequisite in WorldTechCatalog.PrerequisitesFor(id)) Discover(prerequisite);
            WorldTechnology.Record(new(id, inventor, WorldTechEvidenceKind.Actual, "ai_research", GameMonth, "test/ai/" + id));
        }
        tech.ArchitecturePerformance = tech.PerformanceCeiling;
        AuthorizeIndustryRoute(TechRoadmap.Route("bank"), GameMonth);
        var work = tech.RoutePortfolioWork;
        Check(work > 0 && tech.ActiveRouteId == "bank" && !tech.HasClearedWall("address"), "paid unfinished route cannot open the wall");
        double performance = tech.ArchitecturePerformance;
        Discover("industry.wall.assembly");
        Discover("wide");
        Check(tech.HasClearedWall("address") && tech.HasClearedWall("assembly") && QualifiedHardwareGeneration == 3 &&
            tech.WallsCleared == 0 && tech.Generation == 1 && !tech.HasRoute("wide") && tech.ArchitecturePerformance == performance &&
            tech.RoutePortfolioWork == work && tech.Decisions.Count == 0 && !tech.StartLicense(true, GameMonth, "buyer", 1, 1),
            "foreign wall and wide core enable generation 3 hardware during paid local work, with no local engineering or license");
        string modern = Path.Combine(output, "with-world.json");
        Check(SaveGame(modern) && LoadGame(modern) && IndustryTech.HasClearedWall("assembly") && IndustryTech.RoutePortfolioWork == work &&
            !IndustryTech.HasRoute("wide") && IndustryTech.WallsCleared == 0 && IndustryTech.ArchitecturePerformance == performance,
            "current slot preserves external origin, personal work and raw performance");
        tech = IndustryTech;
        tech.Decisions.Add(new("backend", "registers", 0, GameMonth));
        tech.CompilerMaturity = 100;
        var risc = TechRoadmap.Route("risc");
        Check(!tech.HasRoute("registers") && tech.PrototypeCost(risc) == risc.Cost, "unprojected decision cannot supply a backend recipe");
        Discover("registers");
        Check(tech.PrototypeCost(risc) == risc.Cost, "other company's backend gives no private discount");
        WorldTechnology.Record(new("registers", PlayerTechCompany, WorldTechEvidenceKind.Acquisition, "joint_development", GameMonth, "test/held", inventor));
        Check(tech.HasRoute("registers") && tech.PrototypeCost(risc) < risc.Cost, "held backend and compiler maturity reduce prototype cost");
        foreach (var id in new[] { "industry.wall.address", "industry.wall.assembly", "bank" }) {
            Discover(id);
            WorldTechnology.Record(new(id, PlayerTechCompany, WorldTechEvidenceKind.Acquisition, "acquisition_use", GameMonth, "test/use/" + id, inventor));
        }
        Check(tech.WallsCleared == 2 && tech.Generation == 1 && !tech.CanLicenseGeneration(true),
            "two held walls and a use-only bank recipe cannot sublicense the first generation");
        WorldTechnology.Record(new("wide", PlayerTechCompany, WorldTechEvidenceKind.Acquisition, "acquisition_use", GameMonth, "test/use/wide", inventor));
        Check(tech.Generation == 3 && !tech.CanLicenseGeneration(true) && !tech.CanLicenseGeneration(false),
            "a use-only wide core cannot sublicense the frontier or trailing generation");
        foreach (var id in new[] { "industry.wall.address", "industry.wall.assembly", "wide" })
            WorldTechnology.Record(new(id, PlayerTechCompany, WorldTechEvidenceKind.Acquisition, "acquisition_title", GameMonth, "test/title/" + id, inventor));
        Check(tech.CanLicenseGeneration(false) && tech.StartLicense(true, GameMonth, "buyer", 1, 1) &&
            tech.License.Generation == 3 && tech.License.LicensedPerformance == tech.EffectivePerformance,
            "acquired title permits signing a generation license at this company's actual performance");
        Check(LoadGame(start), "restored world before discovery");
        tech = IndustryTech;
        tech.ArchitecturePerformance = tech.PerformanceCeiling;
        Check(!tech.Proposals().Any(p => p.Id == "assembly"), "assembly research requires the address wall");
        Discover("industry.wall.address");
        Check(tech.Proposals().Any(p => p.Id == "assembly") && tech.StartRoute("disc", GameMonth, _ => true),
            "external address breakthrough enables the next paid project");
        CheckRivalGateCases(Discover, Check);
        Check(LoadGame(start), "restored before third-party platform contract cases");
        CheckRivalTargetContracts(output, Check);
        Check(LoadGame(start), "restored before AI pioneer case");
        CheckPioneerGate(Discover, Check);
        Check(LoadGame(start), "restored before licensing a wall without its company recipe");
        Discover("industry.wall.address");
        WorldTechnology.Record(new("industry.wall.address", PlayerTechCompany, WorldTechEvidenceKind.Acquisition, "acquisition_use",
            GameMonth, "test/licensed-address", inventor));
        AuthorizeIndustryRoute(TechRoadmap.Route("bank"), GameMonth);
        Check(IndustryTech.WallsCleared == 1 && !IndustryTech.HasRoute("bank") && IndustryTech.ActiveRouteId == "bank" && IndustryTech.RoutePortfolioWork > 0,
            "holding the address wall still permits funding a missing personal mapper implementation");
        Check(LoadGame(start), "restored before sparse snapshot case");
        WorldTechnology.Record(new("industry.wall.assembly", null, WorldTechEvidenceKind.Snapshot, "opening_snapshot", 0, "test/sparse"));
        IndustryTech.ArchitecturePerformance = IndustryTech.PerformanceCeiling;
        AuthorizeIndustryRoute(TechRoadmap.Route("sprites"), GameMonth);
        Check(!WorldTechnology.IsAvailable("industry.wall.address") && IndustryTech.ActiveRouteId == "sprites" && IndustryTech.RoutePortfolioWork > 0,
            "a sparse opening receipt for assembly permits geometry research without inventing an address receipt");
        Check(LoadGame(start), "restored before pre-ledger migration");
        using var savedSlot = SaveFileIO.Read(start);
        var old = JsonObject.Create(savedSlot.RootElement);
        old.Remove("worldTech");
        foreach (var firm in old["replaySimulation"]["Market"]["Firms"].AsArray()) firm["Technology"] = new JsonObject();
        var prior = old["industryCampaign"]["Technology"];
        prior["Decisions"] = JsonSerializer.SerializeToNode(new[] { new IndustryTechDecision("address", "wide", 0, 1) });
        prior["ArchitecturePerformance"] = 73.125;
        prior["ActiveRouteId"] = "disc";
        prior["RouteStartedMonth"] = 1;
        prior["RoutePortfolioWork"] = 123.5;
        var profile = new IndustryBuildProfile(100, 1.25, .73125, .953125, 1);
        prior["BuildProfiles"]["old-title"] = JsonSerializer.SerializeToNode(profile);
        string legacy = Path.Combine(output, "pre-ledger.json");
        SaveFileIO.WriteAtomic(legacy, old.ToJsonString());
        Check(LoadGame(legacy) && QualifiedHardwareGeneration == 2 && IndustryTech.HasRoute("wide") && IndustryTech.WallsCleared == 1 &&
            WorldTechnology.FirstEvidence("wide") is { CompanyId: PlayerTechCompany, Month: 1 } && !IndustryTech.HasClearedWall("assembly") &&
            IndustryTech.RoutePortfolioWork == 123.5 && IndustryTech.ArchitecturePerformance == 73.125 && IndustryTech.BuildProfiles["old-title"] == profile,
            "pre-ledger slot reconstructs the completed route and preserves fractional work, signed rates and hardware performance");
        Check(IndustryTech.HardwareGenerationAt(0) == 1 && IndustryTech.HardwareGenerationAt(1) == 2,
            "reconstruction uses the old project's signing month and completed route");
        int receipts = WorldTechnology.ToSave().Evidence.Count;
        string migrated = Path.Combine(output, "migrated.json");
        Check(SaveGame(migrated) && LoadGame(migrated) && WorldTechnology.ToSave().Evidence.Count == receipts &&
            IndustryTech.BuildProfiles["old-title"] == profile && IndustryTech.RoutePortfolioWork == 123.5, "migration is idempotent");
        string historic = Path.Combine(output, "species-save.json");
        var original = JsonNode.Parse(File.ReadAllText(historic))["industryCampaign"];
        Check(LoadGame(historic) && Math.Abs(IndustryTech.ArchitecturePerformance - (double)original["Technology"]["ArchitecturePerformance"]) < 1e-12,
            "archived pre-ledger species career loads its original performance");
        int masks = 0;
        foreach (var originalFirm in original["Rivals"]["Firms"].AsArray()) {
            var loaded = MarketRivals.Firms.Single(f => f.Name == (string)originalFirm["Name"]);
            foreach (var (key, value) in originalFirm["ModelBlueprints"].AsObject()) {
                var expected = value.Deserialize<IndustryHardwareBlueprint>();
                Check(RivalModelBlueprint(loaded, int.Parse(key)) == expected, "archived exact mask " + loaded.Name + "/" + key);
                masks++;
            }
        }
        Check(masks > 0, "archived career physical masks verified: " + masks);
    }
    private void CheckRivalTargetContracts(string output, Action<bool, string> check)
    {
        const int quarter = 0;
        var firms = MarketRivals.Firms.Take(3).ToArray();
        var wide = new IndustryHardwareBlueprint { Form = IndustryDevice.Home, Architecture = 3, Memory = 3,
            Medium = IndustryMedium.Disc, Accelerator = IndustryAccelerator.Graphics, AbiDepth = 2,
            Compatibility = IndustryCompatibility.Translation, Risc = true };
        var narrow = new IndustryHardwareBlueprint { Form = IndustryDevice.Home, Architecture = 1, Medium = IndustryMedium.Cartridge };
        firms[0].ModelBlueprints[quarter] = wide;
        firms[1].ModelBlueprints[quarter] = narrow;
        firms[2].ModelBlueprints.Remove(quarter);
        firms[2].Manufacturing = null;
        // Opening installed bases precede the sampled monthly retail ledger.
        firms[0].ShippedModels[quarter] = new(0, 50, wide.Medium);
        firms[1].ShippedModels[quarter] = new(0, 50, narrow.Medium);
        firms[2].ShippedModels[quarter] = new(0, 50, IndustryMedium.Cartridge);

        var wideTarget = RivalTarget(firms[0], quarter);
        var narrowTarget = RivalTarget(firms[1], quarter);
        var estimated = RivalTarget(firms[2], quarter);
        check(wideTarget?.Specification == wide && !ReferenceEquals(wideTarget.Specification, wide) && narrowTarget?.Specification == narrow,
            "actual rival shipments sign copies of the installed hardware specifications");
        check(estimated is { Specification: null }, "an estimated historical rival board remains unsigned");

        GameProject Sign(string name, IndustryPlatformTarget target)
        {
            var project = new GameProject { Name = name, Platform = target.Platform, Phase = DevPhase.Planning,
                Scale = .5f, Blueprint = new() { Target = target }, EngineName = Engines.First().Name,
                MemoryCardAdjustment = 128f / (1024 * 1024) };
            project.SignMachineMeters();
            check(project.PerformanceSpec is { SpecificTarget: true }, name + " signs the normal performance contract");
            _devMgr.Projects.Add(project);
            return project;
        }

        var wideGame = Sign("Early wide core", wideTarget);
        var narrowGame = Sign("Physical 8-bit core", narrowTarget);
        var oldGame = Sign("Pre-specification contract", wideTarget with { Specification = null });
        var estimatedGame = Sign("Reconstructed cartridge", estimated);
        check(!ExceedsEarlyRam(wideGame, out double wideRam, out _) && wideRam > 64 &&
            ExceedsEarlyRam(narrowGame, out _, out double narrowLimit) && narrowLimit == 64 && ExceedsEarlyRam(oldGame, out _, out _),
            "early-date RAM uses physical architecture for new deals and the existing date fallback for old contracts");
        check(CommerceExpansionMedium(wideGame) && CommerceExpansionMedium(oldGame) &&
            !CommerceExpansionMedium(narrowGame) && !CommerceExpansionMedium(estimatedGame),
            "expansion eligibility uses signed or shipped media, including specification-free contracts");

        var signedMask = wideTarget.Specification;
        wide.Accelerator = IndustryAccelerator.None;
        wide.Risc = false;
        wide.AbiDepth = 0;
        check(signedMask is { Accelerator: IndustryAccelerator.Graphics, Risc: true, AbiDepth: 2, Compatibility: IndustryCompatibility.Translation },
            "the signed board retains graphics, source architecture and service ABI after a catalogue change");
        string path = Path.Combine(output, "rival-platform-contracts.json");
        check(SaveGame(path) && LoadGame(path), "rival platform contracts save and reload");
        var restored = _devMgr.Projects.Single(p => p.Name == wideGame.Name);
        var restoredOld = _devMgr.Projects.Single(p => p.Name == oldGame.Name);
        check(restored.PlatformTarget.Specification == signedMask && !ExceedsEarlyRam(restored, out _, out _) &&
            restoredOld.PlatformTarget.Specification == null && ExceedsEarlyRam(restoredOld, out _, out _) && CommerceExpansionMedium(restoredOld),
            "new contracts preserve the exact mask and legacy contracts preserve their saved absence and fallback behavior");
    }

    internal void CheckOpeningConsoleCareer(string output)
    {
        string[] ids = ["device.Home", "media.Cartridge"];
        void Require(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
            GD.Print("OPENING_CONSOLE_CHECK " + reason);
        }
        bool HasOpeningReceipts() => ids.All(id => WorldTechnology.FirstEvidence(id) is
            { CompanyId: null, Kind: WorldTechEvidenceKind.Snapshot, Month: 0 } evidence &&
            evidence.EvidenceId == $"world_start/1980/{id}");
        Require(GameMonth == 0 && IndustryYear == 1980 && HasOpeningReceipts(), "Historical home console and cartridge available in the 1980 opening");
        string snapshot = Path.Combine(output, "opening.json");
        Require(SaveGame(snapshot), "Saved production 1980 opening");
        using var savedSlot = SaveFileIO.Read(snapshot);
        var old = JsonObject.Create(savedSlot.RootElement);
        var evidence = old["worldTech"]["evidence"].AsArray();
        for (int i = evidence.Count - 1; i >= 0; i--)
            if (ids.Contains((string)evidence[i]["techId"])) evidence.RemoveAt(i);
        string oldSnapshot = Path.Combine(output, "missing-console.json");
        float cash = _res.Money;
        SaveFileIO.WriteAtomic(oldSnapshot, old.ToJsonString());
        Require(LoadGame(oldSnapshot) && HasOpeningReceipts() && _res.Money == cash,
            "Existing ledger fills only the missing opening receipts, with cash preserved");
        string resaved = Path.Combine(output, "restored.json");
        Require(SaveGame(resaved) && LoadGame(resaved) && HasOpeningReceipts() && ids.All(id =>
            WorldTechnology.ToSave().Evidence.Count(row => row.TechId == id) == 1), "Opening receipt restore is idempotent");
        string oldLegacy = Path.Combine(output, "pre-ledger-console.json");
        var archived = JsonNode.Parse(File.ReadAllText(oldLegacy)).AsObject();
        Require(!archived.ContainsKey("worldTech") && !archived.ContainsKey("opening") && LoadGame(oldLegacy) &&
            HasOpeningReceipts() && _res.Money == (float)archived["meta"]["Money"],
            "Archived pre-ledger slot uses its actual 1980 start and preserves cash");
        Require(LoadGame(snapshot) && HasOpeningReceipts(), "Restored fresh opening to observe rival manufacturing");
        _tutorialMgr.SkipAll();
        bool shipped = false;
        CompetitorFactoryPlan[] openingPlans = [];
        for (int month = 1; month <= 15; month++) {
            OnMonthEnd();
            if (month == 1) {
                var makers = MarketRivals.Firms.Where(PopulationDeviceMaker).ToArray();
                Require(makers.Length > 0 && MarketRivals.Firms.Select(firm => firm.Name).Distinct().Count() == MarketRivals.Firms.Count &&
                    makers.All(firm => firm.Manufacturing is { ProductionMonth: 1, MarketMonth: 1, PlanMonth: < 1, Built: 0 }),
                    "Opening device makers enter the first production and retail closes before deliveries");
                openingPlans = Industry.FactoryPlans.Where(plan => plan is { SignedMonth: 1, Order: { Month: 1, Units: > 0 } }).ToArray();
                Require(openingPlans.Length > 0 && openingPlans.Select(plan => plan.CompanyId).Distinct().Count() == openingPlans.Length,
                    "Opening manufacturers queue unique signed production orders for the next tick in month one");
            }
            if (month == 2) {
                Require(openingPlans.All(plan => MarketRivals.Firms.Single(firm => firm.Name == plan.Company).Manufacturing is
                    { ProductionMonth: 2, PlanMonth: 1 } book && book.Order == plan.Order),
                    "Manufacturing applies the first signed orders exactly once on the next tick");
            }
            shipped = MarketRivals.Firms.Any(firm => firm.ShippedModels.Any(entry =>
                entry.Value.TotalShipped > 0 && firm.ModelBlueprints.GetValueOrDefault(entry.Key) is
                    { Form: IndustryDevice.Home, Medium: IndustryMedium.Cartridge } &&
                WorldTechnology.ToSave().Evidence.Any(row => row.TechId == "device.Home" &&
                    row.Kind == WorldTechEvidenceKind.Actual && row.Source == RivalProductSource &&
                    row.EvidenceId == ProductReceiptId(RivalTechCompany(firm.Name), entry.Key))));
            if (shipped) break;
        }
        Require(shipped && HasOpeningReceipts(), $"Ordinary AI factory sold a home cartridge console with its own shipment receipt in month {GameMonth}");
    }

    private void CheckPioneerGate(Action<string> discover, Action<bool, string> check)
    {
        var firm = MarketRivals.Firms.First(f => PopulationDeviceMaker(f) && !OwnRivalFab(f) && f.Manufacturing?.Models.Count == 0);
        var studio = RivalStudio(firm.Name);
        var board = BoardFor(CompetitorCompanyId(firm.Name));
        var follower = new IndustryRivalFirm { Name = "Gate follower", Type = "toys", Price = 500 };
        var order = new IndustryCompetitorChoice("generation", "", 12, 0, 0, false, 0);
        studio.PostCash(80_000_000, StudioCashKind.PaidIn, "fixture capital");
        check(!WorldTechnology.IsAvailable("device.Home") && !WorldTechnology.IsAvailable("asic") && QualifyRivalModel(follower) == null &&
            PrepareGovernedProject(board, firm, studio, ref order, studio.Money) && board.PendingMask is { Asic: true },
            "funded pioneer may propose the first ASIC while ordinary factories lack the device");
        var desk = new IndustryCompetitorDesk { Name = firm.Name, Project = new("generation", "", GameMonth, GameMonth + order.Months, 0, 0, 0, false) };
        Industry.Competitors.Firms.Add(desk);
        double opening = studio.Money;
        check(QueueCompetitorMask(firm, desk, board) && firm.Manufacturing.Mask is { Funded: true, Nre: > 0 } && studio.Money < opening &&
            !WorldTechnology.IsAvailable("device.Home"), "signed AI mask paid actual NRE before validation or first sale");
        for (int step = 0; step < 18 && firm.Manufacturing.Mask is {} job; step++) {
            GameMonth = Math.Max(GameMonth, job.Product.LaunchMonth);
            AdvanceCompetitorMask(firm, studio);
        }
        var model = firm.Manufacturing.Models.Single();
        string company = RivalTechCompany(firm.Name);
        check(ReferenceEquals(FactoryModel(firm), model) && WorldTechnology.HasAcquired(company, "hardware_design") &&
            ResearchBook.Projects[model.MaskResearchProjectId].Status == "completed" && !WorldTechnology.IsAvailable("device.Home") &&
            QualifyRivalModel(follower) == null, "validated pioneer mask belongs to its own factory while the market still awaits first delivery");
        discover("industry.wall.address");
        model.Inventory = 4;
        model.InventoryValue = 400;
        var shelf = new RegionalShelf();
        string offer = RivalSkuId(firm, model);
        shelf.Quotas[offer] = [new(new EmpireRegionMarket(), 4, "NA")];
        CloseCompetitorRetail(firm, studio, shelf, offer, 4);
        check(model.Inventory == 0 && firm.ShippedModels[firm.ModelQuarter].TotalShipped == 4 &&
            WorldTechnology.FirstEvidence("device.Home") is { Source: "shipped_product" } device && device.CompanyId == company && device.Month == GameMonth &&
            WorldTechnology.HasAcquired(company, "asic") && QualifyRivalModel(follower) != null,
            "four delivered units establish the pioneer device and permit ordinary manufacturing in the same month");
    }

    private void CheckRivalGateCases(Action<string> discover, Action<bool, string> check)
    {
        var firm = MarketRivals.Firms.First();
        var archive = new IndustryRivalFirm { Name = firm.Name, Type = firm.Type, Asset = firm.Asset, ModelQuarter = 400, Price = 250 };
        archive.ShippedModels[400] = new(1200, 8, IndustryMedium.Disc);
        var estimate = RivalModelBlueprint(archive, 400);
        check(estimate is { Architecture: 1, Process: 1, Chiplet: false, Medium: IndustryMedium.Disc } &&
            estimate.Accelerator == IndustryAccelerator.None && QualifyRivalModel(archive) == null && !archive.ModelBlueprints.ContainsKey(400),
            "late model date and surviving disc sale cannot mint an advanced CPU, process or factory mask");
        var exact = new IndustryHardwareBlueprint { Architecture = 4, Process = 4, IntermediateMaskIndex = HardwareEngineeringBalance.DefaultMaskIndex(3) + 1, Asic = true,
            Memory = 3, Medium = IndustryMedium.Disc, Form = IndustryDevice.Home, MaskRevision = 7, FabTier = 2, Vf = 2 };
        archive.Manufacturing = new();
        archive.Manufacturing.Models.Add(new() { Id = 401, Blueprint = exact });
        check(ReferenceEquals(RivalModelBlueprint(archive, 400), exact) && QualifyRivalModel(archive) == null && exact.ValidMask,
            "archived physical mask keeps its precise node, generation and revision without authorizing a new registration");
        int liveMonth = GameMonth;
        GameMonth = 1203;
        var retired = new IndustryRivalFirm { Name = firm.Name, Type = "silicon", Asset = "foundry", ModelQuarter = 401, Performance = 12 };
        retired.ShippedModels[400] = new(1200, 8, IndustryMedium.Disc);
        var legacyService = RivalModelBlueprint(retired, 400);
        check(legacyService.Architecture == 1 + IndustryTechnologyState.HistoricalWallCount(_calendar.HistoryMonth(1200)) && legacyService.Chiplet &&
            legacyService.Medium == IndustryMedium.Disc && CompetitorMaskQuote(retired, legacyService).RawPerformance > CompetitorMaskQuote(retired, estimate).RawPerformance &&
            !retired.ModelBlueprints.ContainsKey(400) && !WorldTechnology.IsAvailable("chiplets"),
            "retired pre-mask installed base reproduces the old service performance without registering a process or chiplet");
        GameMonth = liveMonth;
        check(RivalBenchmark(0) == RivalBenchmark(400), "calendar alone cannot raise market performance");
        Industry.MarketDeviceSales.Add(new(GameMonth, 1, firm.Name, 0, 1, 20));
        Industry.MarketDeviceSales.Add(new(GameMonth, 2, "second", 0, 3, 40));
        check(RivalBenchmark(400) == 35, "future-quarter market reference uses actual shipped-unit weights (1 x 20 + 3 x 40) / 4 = 35");
        Industry.MarketDeviceSales.Add(new(GameMonth + 1, 1, firm.Name, 0, 2, null));
        check(ObservedRivalMarketPerformance(GameMonth + 1) == 35, "runout sales without a performance quote preserve the last measured market");
        discover("wide");
        discover("industry.wall.geometry");
        var unsold = new IndustryRivalFirm { Name = firm.Name, Type = firm.Type, Asset = firm.Asset, Price = 9000 };
        check(!WorldTechnology.IsAvailable("device.Home") && !FactoryBook(unsold).Models.Contains(FactoryModel(unsold)),
            "ordinary AI factory cannot establish the first home device from core and medium receipts");
        discover("device.Home");
        var model = FactoryModel(unsold);
        check(unsold.Manufacturing.Models.Contains(model) && model.Blueprint.Architecture > 1 && model.Blueprint.Architecture <= QualifiedHardwareGeneration,
            "AI factory registers a new model using actual world engineering before its benchmark");
        var service = new IndustryRivalFirm { Name = firm.Name, Type = firm.Type, ModelQuarter = 0 };
        service.ShippedModels[0] = new(0, 0, IndustryMedium.Disc) { ShippedUnits = 5 };
        var oldBoard = RivalModelBlueprint(service, 0);
        check(oldBoard.Architecture == 1 && oldBoard.Medium == IndustryMedium.Disc && service.Manufacturing == null,
            "non-player shipment keeps its medium and excludes discoveries after the model quarter");
        check(!service.ModelBlueprints.ContainsKey(0) && !FactoryBook(service).Models.Contains(FactoryModel(service)),
            "factory cannot register a service estimate for a shipped model");
        discover("asic");
        discover("process.65nm");
        discover("media.Cartridge");
        var silicon = new IndustryRivalFirm { Name = firm.Name, Type = firm.Type, ModelQuarter = 0, Price = 250 };
        var intermediate = new IndustryHardwareBlueprint { Form = IndustryDevice.Home, Medium = IndustryMedium.Cartridge, Asic = true,
            Process = 4, IntermediateMaskIndex = HardwareEngineeringBalance.DefaultMaskIndex(3) + 1, MaskRevision = 7 };
        silicon.ShippedModels[0] = new(0, 5, intermediate.Medium);
        silicon.ModelBlueprints[0] = intermediate;
        check(intermediate.NodeNm == 90 && QualifyRivalModel(silicon) == null && ReferenceEquals(RivalModelBlueprint(silicon, 0), intermediate),
            "the available 65 nm tier does not qualify an exact 90 nm catalogue mask for new factory registration");
        check(RivalUnitCost(silicon) == RivalProductionInvoice(silicon, RivalReferenceBlueprint(silicon)),
            "a catalogue-only unqualified mask cannot set the AI unit-cost quote");
        discover("process.90nm");
        check(ReferenceEquals(QualifyRivalModel(silicon), intermediate) && FactoryModel(silicon).Blueprint == (intermediate with { Price = silicon.Price }),
            "the exact 90 nm receipt permits registering the preserved mask and revision");
        int q = firm.ModelQuarter;
        firm.ShippedModels[q] = new(GameMonth, 12, IndustryMedium.Disc);
        firm.ModelBlueprints[q] = exact with { Kernel = HardwareEngineeringKernel.Balanced, Accelerator = IndustryAccelerator.Graphics,
            Plugins = HardwareEngineeringPlugin.Timer | HardwareEngineeringPlugin.Preempt | HardwareEngineeringPlugin.Hal | HardwareEngineeringPlugin.Graphics };
        var target = RivalTarget(firm, q);
        var port = new GameProject { Blueprint = new() { Target = target }, EstimatedMonths = 8, PostRelease = PostReleaseType.Port };
        var input = new IndustryBuildProfile(100, 1, 1, 1, GameMonth);
        double PortLabor() => IndustryOsBuildProfile(port, IndustryTech, input).PortLabor;
        double baseline = PortLabor();
        discover("platform_api");
        check(!IndustryTech.HasRoute("platform_api") && Math.Abs(PortLabor() - baseline * OsBalance.Value.ApiClosedPort) < 1e-9,
            "unlicensed graphics port sees the external platform driver standard");
        discover("open_api");
        check(!IndustryTech.HasRoute("open_api") && Math.Abs(PortLabor() - baseline * OsBalance.Value.ApiOpenPort) < 1e-9,
            "external open API applies immediately to the same port quote");
        var graphicsBoard = firm.ModelBlueprints[q];
        OsProduct.Release = new(graphicsBoard.Kernel, graphicsBoard.Plugins, true, IndustryOsDistribution.Oem, 1, GameMonth, OsProduct.DriverGeneration);
        check(OsProduct.Certify(GameMonth, OsRivalId(firm.Name, q), 12, graphicsBoard, OsBalance.Value,
            cost => _res.SpendMoney((float)cost, "research")) && OsSignedTarget(target), "OEM signed the graphics driver for this exact model");
        var certifiedBoard = IndustryOsDeviceProfile(OsRivalId(firm.Name, q), graphicsBoard);
        var certified = IndustryOsProjectProfile(port, certifiedBoard, IndustryOsWorkload(port, IndustryTech.AssemblyRatio),
            IndustryTech, Math.Max(1, firm.Performance), false);
        check(Math.Abs(PortLabor() - (1 + certified.PortMonths * HardwareEngineeringPortLabor / port.EstimatedMonths)) < 1e-9,
            "the certified OEM port retains its signed driver and receives no cross-platform API multiplier");
        OsProduct.Release = null;
        firm.ModelBlueprints[q] = exact with { Plugins = HardwareEngineeringPlugin.None };
        double withoutGraphics = PortLabor();
        var plain = IndustryOsProjectProfile(port, firm.ModelBlueprints[q], IndustryOsWorkload(port, IndustryTech.AssemblyRatio),
            IndustryTech, Math.Max(1, firm.Performance), false);
        check(Math.Abs(withoutGraphics - (1 + plain.PortMonths * HardwareEngineeringPortLabor / port.EstimatedMonths)) < 1e-9,
            "a board without installed graphics receives neither API multiplier");
    }

}
#endif
