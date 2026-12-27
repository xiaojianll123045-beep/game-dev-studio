#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class KWorldRealism : Node
{
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    public override async void _Ready()
    {
        try {
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.CustomSavePath = "";
            StudioSaveLibrary.ActivePath = null;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(198010);
            game.SetCareerOpening(1980, "NA", "2000000");
            game.Paused = game.Founder.HasCreated = true;
            await Frame();
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 180 && game.Engines.Count == 0; i++) await Frame();
            game.VerifyImplementationK();
            GetTree().CurrentScene = this;
            game.QueueFree();
            await Frame();
            GD.Print("IMPLEMENTATION_K_PASS");
            GetTree().Quit();
        } catch (Exception error) {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void VerifyImplementationK()
    {
        static void Check(bool ok, string name) {
            if (!ok) throw new InvalidOperationException(name);
        }

        GameMonth = 6;
        var studio = _competitor.OperatingStudios.First();
        RegisterIndustryCompanies();
        EnsureCompetitorPopulation();
        var firm = FindRivalFirm(studio.Name) ?? new IndustryRivalFirm { Name = studio.Name };
        if (!MarketRivals.Firms.Contains(firm)) MarketRivals.Firms.Add(firm);
        var company = PopulationCompany(firm.Name) ?? AdmitPopulationCompany(
            CompetitorCompanyId(studio.Name), studio.Name, GameMonth, CompetitorTier.Full, "hardware");
        if (RivalPaidResearchLead(company, CpuDomain) == null)
            company.Divisions.Add(new() { Kind = EmpireKind.ArchitectureLab, Staff = 1 });
        studio.EmployeeCount = Math.Max(1, studio.EmployeeCount);
        Check(!HasProvenEntrantReleaseChannel("subscription"), "unproven channel leaked");
        firm.EntrantCommerce = new();
        firm.EntrantCommerce.Channels.Trials.Add("subscription", new() { Proven = GameMonth + 1 });
        Check(!HasProvenEntrantReleaseChannel("subscription"), "future channel leaked");
        firm.EntrantCommerce.Channels.Trials["subscription"].Proven = GameMonth;
        Check(HasProvenEntrantReleaseChannel("subscription") && !HasProvenEntrantReleaseChannel("store"), "entrant proof is not visible in its closing month");
        firm.EntrantCommerce = null;
        GD.Print("IMPLEMENTATION_K entrant channel proof");

        var intel = new IndustryCompetitorIntelligence();
        var rules = IntelConfig.Value;
        intel.Close(0, GameMonth, 50, 20, 1000, null, rules, minimumPriceRatio: .5);
        intel.Close(1, GameMonth, 60, 20, 1200, null, rules, minimumPriceRatio: .6);
        Check(intel.Observe(0, 1, GameMonth, 1, true, rules).RetailPrice == 0 &&
            intel.ReleasedRetailQuote(0, GameMonth, rules) == null, "same-month quote leaked");
        int published = GameMonth + rules.GameReleaseDelay;
        intel.Close(0, published, 80, 22, 1100, null, rules, minimumPriceRatio: .8);
        intel.Close(1, published, 90, 21, 1250, null, rules, minimumPriceRatio: .9);
        var restored = JsonSerializer.Deserialize<IndustryCompetitorIntelligence>(JsonSerializer.Serialize(intel));
        restored.Validate(published);
        Check(restored.Observe(0, 1, published, 1, true, rules).RetailPrice == 60 &&
            restored.Observe(1, 0, published, 1, true, rules).RetailPrice == 50 &&
            restored.ReleasedRetailQuote(0, published, rules)?.MinimumPriceRatio == .5 &&
            restored.ReleasedRetailQuote(0, published + rules.GameReleaseDelay, rules)?.MinimumPriceRatio == .8,
            "quotes, retention or disclosure delay differed across parties");
        GD.Print("IMPLEMENTATION_K shared delayed retail quotes and save round-trip");

        double full = RivalSoftwareScoreBonus([1]);
        double partial = RivalSoftwareScoreBonus([.8]);
        Check(full > 0 && Math.Abs(partial - .8 * full) < 1e-7 &&
            RivalSoftwareScoreBonus([.8, .1]) > partial && RivalSoftwareScoreBonus([1, .1]) == full,
            "reverse engineering additive grade or cap");
        GD.Print("IMPLEMENTATION_K per-technology software restoration");

        Check(RecordFundedRivalDateAsset(studio, "arcade", "probe/arcade", "Probe Arcade") &&
            !RecordFundedRivalDateAsset(studio, "arcade", "probe/arcade", "Duplicate"), "funded hardware date asset");
        Check(RecordFundedRivalDateAsset(studio, "plc", "probe/line", "Probe Line"), "registered factory line");
        var dates = Crisis.RivalDate[CompetitorCompanyId(studio.Name)];
        Check(dates.Assets.Single(a => a.Id == "probe/arcade") is { Exposed: true, Digits: 2 }, "early installed encoding");
        GameMonth = 120;
        Check(RecordFundedRivalDateAsset(studio, "billing", "probe/billing", "Probe Billing") &&
            dates.Assets.Single(a => a.Id == "probe/billing") is { Exposed: false, Digits: 4 }, "new billing encoding");
        GameMonth = 240;
        SettleIndustryDateEngineering();
        Check(dates.Rollover is { Result: "recall", Claims: > 0 } && IndustryRivalFactoryAvailability(firm) == 0,
            "actual exposure must cause a recall and stop production");
        GameMonth = dates.Rollover.ProductionResumes;
        Check(IndustryRivalFactoryAvailability(firm) == 1, "factory did not reopen");
        GD.Print("IMPLEMENTATION_K Y2K installation, recall and production pause");

        GameMonth = 6;
        var address = TechRoadmap.Walls[0];
        var following = TechRoadmap.Walls[1];
        Check(!WorldTechnology.IsAvailable("industry.wall.address"), "opening wall already recorded");
        firm.Performance = IndustryTechnologyState.CeilingFor(address.Stage) * address.Threshold;
        var choice = default(IndustryCompetitorChoice);
        Check(TryQuoteRivalArchitectureResearch(firm, studio, double.MaxValue, ref choice), "no funded architecture proposal");
        var order = new IndustryCompetitorProject("research", choice.Target, GameMonth, GameMonth + choice.Months, choice.Cost, choice.Cost, 0, false) {
            FundFromNextMonth = true, FundByPortfolio = true, PaidResearchCash = choice.Cost,
            PaidResearchMonths = choice.Months, PortfolioEffectiveInvestment = choice.Cost
        };
        var route = RivalArchitectureRoute(order);
        Check(route != null && !CloseRivalArchitectureResearch(firm, order with { PaidResearchCash = 0 }, route) &&
            !WorldTechnology.IsAvailable("industry.wall.address"), "an unpaid design produced evidence");
        GameMonth = order.Due;
        Check(CloseRivalArchitectureResearch(firm, order, route), "funded architecture qualification failed");
        Check(WorldTechnology.FirstEvidence("industry.wall.address") is { Source: "ai_research" } evidence &&
            evidence.CompanyId == RivalTechCompany(firm.Name) && evidence.Month == GameMonth &&
            WorldTechnology.HasAcquired(evidence.CompanyId, route.Id), "AI breakthrough receipt has incorrect identity or date");
        Check(IndustryFrontierResearch.ArchitectureWallDifficulty(WorldTechnology, following, GameMonth) == 1 &&
            IndustryFrontierResearch.ArchitectureWallDifficulty(WorldTechnology, following, GameMonth + 1) > 1,
            "completed-month interval did not change the following wall");
        var early = new IndustryTechnologyState { ArchitecturePerformance = 16, World = new(WorldTechCatalog.PrerequisitesFor) };
        var late = new IndustryTechnologyState { ArchitecturePerformance = 16, HistoryOffset = 240, World = new(WorldTechCatalog.PrerequisitesFor) };
        Check(early.ArchitectureGain(1, 6) == late.ArchitectureGain(1, 6), "historical start affected identical effective work");
        GD.Print("IMPLEMENTATION_K funded AI wall and next-month wall difficulty");
    }
}
#endif
