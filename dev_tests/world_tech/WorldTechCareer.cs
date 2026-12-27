#if DEBUG
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;
using ResearchPortfolio;

public partial class WorldTechCareer : Node
{
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            string output = args[0];
            bool deals = args.Length == 2 && args[1] == "tech-deals";
            Directory.CreateDirectory(output);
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
            game.Founder.HasCreated = game.Paused = true;
            await Frame();
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int frame = 0; frame < 180 && game.Engines.Count == 0; frame++) await Frame();
            if (deals) game.CheckPaidTechnologyDeals(output);
            else game.CheckWorldTechCareer(output);
            GetTree().CurrentScene = this;
            game.QueueFree();
            await Frame();
            GD.Print(deals ? "TECH_DEALS_PASS" : "WORLD_TECH_CAREER_PASS");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("WORLD_TECH_CAREER_FAIL " + error);
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void CheckWorldTechCareer(string output)
    {
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            GD.Print("WORLD_TECH_CHECK " + name);
        }
        Check(HasStudioClock && GameMonth == 0 && Engines.Count > 0, "new career initialized");
        Check(WorldTechnology.IsAvailable("2d_v1") && WorldTechnology.HasAcquired(PlayerTechCompany, "2d_v1") &&
            WorldTechnology.FirstEvidence("2d_v1") is { Kind: WorldTechEvidenceKind.Snapshot, Month: 0 }, "opening snapshot");
        Check(!WorldTechnology.IsAvailable("cross_v1") && !WorldTechnology.IsAvailable("genre_hor"),
            "founding roster does not randomly unlock technology");
        Check(ModAPI.GetWorldTechIds().Contains("industry.wall.geometry") && ModAPI.GetWorldTechPrerequisites("3d_v1").Contains("2d_v2"),
            "Mod world catalog includes both trees");
        Check(!ModAPI.TryUnlockTech("3d_v1") && !ModAPI.IsWorldTechAvailable("3d_v1"), "locked release needs its prerequisite");

        var undo = IndustryKernelMonthUndo.Begin(this);
        try
        {
            Check(ModAPI.TryUnlockTech("2d_v2") && ModAPI.TryUnlockTech("3d_v1") &&
                ModAPI.GetWorldTechOrigin("3d_v1") is { Kind: WorldTechEvidenceKind.Actual, CompanyId: PlayerTechCompany, Month: 0 },
                "runtime Mod sees the settled world origin");
            undo.Restore();
            Check(!ModAPI.IsWorldTechAvailable("2d_v2") && !ModAPI.IsTechResearched("3d_v1"), "monthly journal restores world and player holdings");
        }
        finally { undo.Release(); }

        var desktopProbe = new IndustryRivalFirm { Name = "Desktop qualification", EntrantKey = 4, Price = 1000 };
        var desktopUndo = IndustryKernelMonthUndo.Begin(this);
        try
        {
            Check(QualifyRivalModel(desktopProbe) == null, "a fresh garage era does not qualify a general-purpose rival desktop");
            foreach (string component in new[] { "wide", "os.Timer", "os.Preempt" })
                WorldTechnology.Record(new(component, "studio/desktop-validation", WorldTechEvidenceKind.Actual,
                    "ai_research", GameMonth, "desktop-validation/" + component));
            Check(QualifyRivalModel(desktopProbe) == null, "a wider CPU and scheduler still require a working hardware abstraction layer");
            WorldTechnology.Record(new("os.Hal", "studio/desktop-validation", WorldTechEvidenceKind.Actual,
                "ai_research", GameMonth, "desktop-validation/os.Hal"));
            var desktopQuote = QuoteCompetitorMask(desktopProbe, RivalReferenceBlueprint(desktopProbe) with { Asic = true });
            Check(desktopQuote.Design is { Form: IndustryDevice.Desktop, Architecture: >= 2 } prototypeBoard &&
                desktopQuote.Nre > 0 && GeneralPurposeBoard(prototypeBoard) && MaskFits(prototypeBoard) &&
                QualifyRivalModel(desktopProbe) == null && !WorldTechnology.IsAvailable("device.Desktop"),
                "a capable desktop can be quoted for funded prototyping before standard production qualifies");
            WorldTechnology.Record(new("device.Desktop", "studio/desktop-validation", WorldTechEvidenceKind.Actual,
                RivalProductSource, GameMonth, "desktop-validation/device.Desktop"));
            Check(QualifyRivalModel(desktopProbe) is { Form: IndustryDevice.Desktop, Architecture: >= 2 } board &&
                GeneralPurposeBoard(board) && MaskFits(board), "standard desktop production reads the established device receipt");
            desktopUndo.Restore();
        }
        finally { desktopUndo.Release(); }

        const string geometry = CampusFacilityAccess.GeometryTech;
        const string assembly = "industry.wall.assembly";
        GameMonth = 12 * 160;
        Check(!WorldTechnology.IsAvailable(geometry) && !FacilityAccess.Allows("mocap_stage"), "late calendar alone does not unlock a facility");
        GameMonth = 0;
        _tutorialMgr.SkipAll();
        _res.Money = 5_000_000;
        for (int month = 1; month <= 24; month++)
        {
            OnMonthEnd();
            if (GameMonth != month || Industry.LastMonth != month)
                throw new InvalidOperationException($"The 1982 case stopped at {GameMonth}/{Industry.LastMonth} targeting {month}.");
        }
        Check(!FacilityAccess.Allows("mocap_stage"), "facility locked before proof");
        var rival = _competitor.Studios.First();
        string rivalId = RivalTechCompany(rival.Name);
        void SeedPrerequisites(string id)
        {
            if (WorldTechnology.IsAvailable(id)) return;
            foreach (string prerequisite in WorldTechCatalog.PrerequisitesFor(id)) SeedPrerequisites(prerequisite);
            WorldTechnology.Record(new(id, rivalId, WorldTechEvidenceKind.Actual, "fixture_prerequisite", GameMonth, "fixture/" + id));
        }
        SeedPrerequisites(assembly);
        WorldTechnology.Record(new(geometry, rivalId, WorldTechEvidenceKind.Actual, "fixture_ai_completion", GameMonth, "fixture/geometry"));
        Check(IndustryYear == 1982 && FacilityAccess.Allows("mocap_stage") &&
            !WorldTechnology.HasAcquired(PlayerTechCompany, geometry), "simulated 1982 rival receipt enables the shared facility gate");
        Check(WorldTechnology.FirstEvidence(geometry) is { Month: 24 } first && first.CompanyId == rivalId, "the recorded researcher owns the origin");
        const string rendered = "3d_v4";
        var benchmark = WorldTechCatalog.BuiltIn.Find(rendered);
        Check(benchmark is { HistoricalYear: 2019, HistoricalMonth: 6 } &&
            !HistoricalOpening.Contains(CampaignStartYear, benchmark.HistoricalYear, benchmark.HistoricalMonth) &&
            HistoricalOpening.Contains(2020, benchmark.HistoricalYear, benchmark.HistoricalMonth) &&
            WorldTechnology.FirstEvidence(rendered) == null && !WorldTechnology.IsAvailable(rendered),
            "the documented 2019 release belongs to a later opening, not the early campaign");
        SeedPrerequisites(rendered);
        var renderedOrigin = WorldTechnology.FirstEvidence(rendered);
        Check(renderedOrigin is { Kind: WorldTechEvidenceKind.Actual, Month: 24, Source: "fixture_prerequisite", EvidenceId: "fixture/3d_v4" } &&
            renderedOrigin.CompanyId == rivalId && WorldTechnology.IsAvailable(rendered),
            "real prerequisite-backed research can establish the technology in 1982 without a historical year lock");

        string slot = Path.Combine(output, "world-tech-save.json");
        Check(SaveGame(slot), "production slot written");
        using var savedSlot = SaveFileIO.Read(slot);
        var save = JsonObject.Create(savedSlot.RootElement);
        var cleanLedger = save["worldTech"].ToJsonString();
        Check(save["techs"]["researched"] == null && save["replaySimulation"]["Market"]["Firms"][0]["Technology"] == null,
            "save persists one technology ledger");
        Check(LoadGame(slot) && JsonNode.Parse(BuildSaveJson())["worldTech"].ToJsonString() == cleanLedger && FacilityAccess.Allows("mocap_stage"),
            "production save reload preserves technology receipts and gates");
        Check(WorldTechnology.FirstEvidence(rendered) == renderedOrigin && WorldTechnology.IsAvailable(rendered) &&
            WorldTechnology.Snapshot().Count(row => row.TechId == rendered) == 1,
            "reload preserves the early researcher and actual month without adding opening evidence or a duplicate");

        var corrupt = (JsonObject)save.DeepClone();
        corrupt["worldTech"]["evidence"].AsArray().Last()["month"] = GameMonth + 1;
        string corruptPath = Path.Combine(output, "world-tech-future.json");
        bool writeRejected = false;
        try { SaveFileIO.WriteAtomic(corruptPath, corrupt.ToJsonString()); }
        catch (System.Text.Json.JsonException) { writeRejected = true; }
        Check(writeRejected && !File.Exists(corruptPath), "save writer rejects a future receipt");
        File.WriteAllText(corruptPath, corrupt.ToJsonString());
        var resident = WorldTechnology;
        Check(!LoadGame(corruptPath) && ReferenceEquals(resident, WorldTechnology) && FacilityAccess.Allows("mocap_stage"),
            "future receipt rejected before replacing the resident world");

        save.Remove("worldTech");
        save["techs"]["researched"] = new JsonArray("2d_v1", "cross_v1");
        var firms = save["replaySimulation"]["Market"]["Firms"].AsArray();
        foreach (var firm in firms) firm["Technology"] = new JsonObject();
        firms[0]["Technology"]["genre_hor"] = true;
        string oldPath = Path.Combine(output, "world-tech-legacy.json");
        SaveFileIO.WriteAtomic(oldPath, save.ToJsonString());
        Check(LoadGame(oldPath) && WorldTechnology.IsAvailable("cross_v1") && WorldTechnology.IsAvailable("genre_hor") &&
            WorldTechnology.FirstEvidence("cross_v1") is { Kind: WorldTechEvidenceKind.Legacy, Month: null } &&
            WorldTechnology.HasAcquired(rivalId, "genre_hor"), "legacy player and ordered rival research migrate without an invented date");

        const string software = "office";
        _res.Money = 5_000_000;
        var frame = EmpireContext();
        var prototype = frame.Rules.Products.Single(a => a.Id == software);
        Check(!Empire.Launch(frame, software, "NA") && Empire.Found(frame, EmpireKind.Software),
            "software launch requires a prototype and a division");
        var department = Empire.Find(EmpireKind.Software);
        department.Target = department.Staff = 24;
        void SelectSoftwareResearch(string technology)
        {
            string domain = WorldTechCatalog.BuiltIn.Find(technology).Domain;
            var plan = ReadCurrentPortfolio().Policy;
            Check(TrySetResearchPortfolio(plan with
            {
                Mode = BudgetMode.Fixed,
                FixedBudget = 8_000,
                ProfitShare = Ratio.Zero,
                Domains = [..plan.Domains.Select(share => share with { Share = share.DomainId == domain ? Ratio.One : Ratio.Zero })],
                Assignments = [new(PortfolioDivision(EmpireKind.Software), domain, Ratio.One)]
            }, GameMonth), "fund the software division through the research portfolio");
            SetResearchTargets(domain, technology, ImmutableSortedSet<string>.Empty, GameMonth, IndustryTech);
            Check(ResearchPriority(domain) == technology, "select the requested software research target");
        }

        IndependentResearchProject SoftwareProject(string technology) =>
            Industry.IndependentResearch?.Projects.GetValueOrDefault(IndependentResearchProject.PortfolioId(technology));

        void AdvanceSoftwareResearchMonth()
        {
            int next = GameMonth + 1;
            OnMonthEnd();
            if (GameMonth != next || Industry.LastMonth != next)
                throw new InvalidOperationException("Could not settle the paid software project month.");
        }

        void SettleSoftwareResearch(string technology)
        {
            int deadline = GameMonth + 30;
            while (GameMonth < deadline && SoftwareProject(technology) is { Status: "active" })
                AdvanceSoftwareResearchMonth();
            Check(SoftwareProject(technology) is { Status: "completed" }, "the paid software project completes");
        }

        SelectSoftwareResearch(prototype.RequiredTech);
        AdvanceSoftwareResearchMonth();
        Check(SoftwareProject(prototype.RequiredTech) is { Status: "active", PortfolioMonths.Count: 1 } &&
            !WorldTechnology.IsAvailable(prototype.RequiredTech), "funding a prototype does not publish it early");
        string projectPath = Path.Combine(output, "software-prototype.json");
        Check(SaveGame(projectPath) && LoadGame(projectPath) &&
            SoftwareProject(prototype.RequiredTech) is { Status: "active", PortfolioMonths.Count: 1 },
            "the active software prototype survives save and load");
        SettleSoftwareResearch(prototype.RequiredTech);
        Check(WorldTechnology.FirstEvidence(prototype.RequiredTech) is { Kind: WorldTechEvidenceKind.Actual,
            CompanyId: PlayerTechCompany, Source: "player_research" } developed && developed.Month == GameMonth &&
            Empire.Launch(EmpireContext(), software, "NA"), "paid monthly research unlocks the prototype for commercial launch");
        var preLedger = JsonNode.Parse(BuildSaveJson()).AsObject();
        preLedger.Remove("worldTech");
        preLedger["industryCampaign"][nameof(IndustryCampaignData.IndependentResearch)][nameof(IndependentResearchBook.Projects)]
            .AsObject().Remove(IndependentResearchProject.PortfolioId(prototype.RequiredTech));
        foreach (var oldFirm in preLedger["replaySimulation"]["Market"]["Firms"].AsArray())
            oldFirm["Technology"] = new JsonObject();
        var legacyPath = Path.Combine(output, "software-legacy.json");
        SaveFileIO.WriteAtomic(legacyPath, preLedger.ToJsonString());
        Check(LoadGame(legacyPath) && Empire.Products.Any(p => p.Id == software) &&
            WorldTechnology.FirstEvidence(prototype.RequiredTech) is { Kind: WorldTechEvidenceKind.Legacy, Month: null },
            "legacy commercial software retains its known technology without an invented research date");

        var unitTesting = GameComponentDB.GetAllWithMods().Single(c => c.Id == "unit_test");
        Check(!EraComponent(unitTesting), "unit testing starts locked");
        SelectSoftwareResearch(unitTesting.RequiredTech);
        AdvanceSoftwareResearchMonth();
        Check(SoftwareProject(unitTesting.RequiredTech) is { Status: "active", PortfolioMonths.Count: 1 } &&
            !EraComponent(unitTesting), "unit testing stays locked when its paid software research begins");
        SettleSoftwareResearch(unitTesting.RequiredTech);
        Check(WorldTechnology.FirstEvidence(unitTesting.RequiredTech) is { Kind: WorldTechEvidenceKind.Actual,
            CompanyId: PlayerTechCompany, Source: "player_research" } testing && testing.Month == GameMonth &&
            EraComponent(unitTesting), "completed software research makes the existing unit testing component available");

        const string licensedTech = "memory_v1";
        AIStudio seller = _competitor.OperatingStudios.First(CanOfferRivalTechnology);
        string sellerId = RivalTechCompany(seller.Name);
        if (!WorldTechnology.HasAcquired(sellerId, licensedTech))
            WorldTechnology.Record(new(licensedTech, sellerId, WorldTechEvidenceKind.Actual, "ai_research", GameMonth,
                "fixture/paid-license-inventor"));
        _res.Money = 5_000_000;
        var quote = RivalTechnologyQuotes(seller).Single(offer => offer.TechId == licensedTech);
        Check(BuyRivalTechnology(quote), "the exact technology is bought through the quoted business action");
        string licensedPath = Path.Combine(output, "world-tech-paid-license.json");
        Check(SaveGame(licensedPath) && LoadGame(licensedPath) &&
            Industry.TechnologyLicenses.Any(contract => contract.TechId == licensedTech && contract.Seller == sellerId) &&
            WorldTechnology.HasAcquired(PlayerTechCompany, licensedTech), "paid technology contract survives the production save and load");
        using var savedLicense = SaveFileIO.Read(licensedPath);
        var invalidLicense = JsonObject.Create(savedLicense.RootElement);
        var paidReceipt = invalidLicense["worldTech"]["evidence"].AsArray().Single(row =>
            row["evidenceId"].GetValue<string>().StartsWith(PaidTechnologyLicensePrefix, StringComparison.Ordinal));
        paidReceipt["sourceCompanyId"] = "studio/unrelated-seller";
        string invalidLicensePath = Path.Combine(output, "world-tech-invalid-license.json");
        File.WriteAllText(invalidLicensePath, invalidLicense.ToJsonString());
        resident = WorldTechnology;
        Check(!LoadGame(invalidLicensePath) && ReferenceEquals(resident, WorldTechnology) &&
            WorldTechnology.HasAcquired(PlayerTechCompany, licensedTech), "mismatched paid license rejects the whole slot without changing the resident game");

        Check(IndustryYear < 2008 && !_res.FundIndieGame(Engines[0]),
            "industry sponsorship requires an eligible engine and publishing history, even in the early campaign");
        var sponsorEngine = new GameEngine { Name = "Sponsorship QA", Generation = 1 };
        Engines.Add(sponsorEngine);
        _devMgr.CompletedProjects.Clear();
        _devMgr.CompletedProjects.Add(new GameProject { IsReleased = true });
        Check(!CanFundIndustryIndie(sponsorEngine), "one released title does not qualify for sponsorship");
        _devMgr.CompletedProjects.Add(new GameProject { IsReleased = true });
        _res.Money = 5_000_000;
        int offers = _devMgr.AvailableDeals.Count;
        Check(CanFundIndustryIndie(sponsorEngine) && _res.FundIndieGame(sponsorEngine) &&
            _res.Money == 5_000_000 - IndustryIndieGrant && _devMgr.AvailableDeals.Count == offers + 1 &&
            _devMgr.AvailableDeals[^1].SponsoredEngineSlot == Engines.IndexOf(sponsorEngine) &&
            GameInitialUnlocks.IsThemeUnlocked(_devMgr.AvailableDeals[^1].Theme, WorldTechnology),
            "the same campaign finance command signs a real sponsored offer before 2008");

        var riscDraft = new IndustryHardwareBlueprint { Risc = true };
        Check(!OsHardwareReady(riscDraft), "the OS profiler rejects a draft with unproven RISC hardware");
        SeedPrerequisites("risc");
        Check(!IndustryTech.HasRoute("risc") && OsHardwareReady(riscDraft),
            "the OS profiler accepts the same hardware as soon as another company proves RISC");

        var baseStation = new IndustryHardwareBlueprint { Form = IndustryDevice.BaseStation };
        var baseStationQuote = HardwareQuote(baseStation, 1, false) with { Retail = 100 };
        SeedPrerequisites("network.fixed_broadband");
        Check(IndustryCommercialQuote(baseStation, baseStationQuote).Retail == 125,
            "a new base station market receives the existing novelty premium");
        SeedPrerequisites("device.BaseStation");
        Check(IndustryCommercialQuote(baseStation, baseStationQuote).Retail == 100,
            "market adoption ends the novelty premium before the historical benchmark");

        var frontierLeader = FindRivalFirm(IndustryFrontierRival);
        frontierLeader.Stage = 1;
        int settledMonth = GameMonth;
        GameMonth = 12 * 70;
        TickFrontierRaces();
        Check(Frontiers.Races.Count == 0, "a late calendar cannot launch the frontier race without bandwidth technology");
        GameMonth = settledMonth;
        SeedPrerequisites("industry.wall.bandwidth");
        TickFrontierRaces();
        Check(Frontiers.Races.Single().Deadline == GameMonth + FrontierConfig.WarningMonths,
            "a research-ready rival issues the normal frontier warning as soon as bandwidth is proven");
    }
}
#endif
