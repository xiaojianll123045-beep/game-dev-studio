#if DEBUG
using System;
using Godot;

public partial class FirmScaleClosePriceProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            FirmScaleProbe.Check(SteamManager.QaIsolationActive && !SteamManager.Initialized && DisplayServer.GetName() == "headless",
                "close price fixture requires an isolated headless profile");
            FirmScaleProbe.Check(Guid.TryParse(OS.GetEnvironment("GDT_FIRM_SCALE_QA_MVID"), out var mvid) &&
                mvid == typeof(GameManager).Module.ModuleVersionId, "close price fixture requires the locked Debug assembly");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            const ulong seed = 198001;
            const int year = 1980;
            const string home = "USA";
            GD.Seed(seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(seed);
            string area = EconomicRegionCatalog.ForEconomy(home);
            game.SetCareerOpening(year, area, WorldOpening.For(year).Area(area).StandardCash, home);
            game.Founder.HasCreated = true;
            game.Founder.CompanyName = "QA Close Price";
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int frame = 0; frame < 3000 && (game.AnnualHistory == null || game.Engines.Count == 0); frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            FirmScaleProbe.Check(game.HasIndustryCampaign && game.AnnualHistory != null && game.Engines.Count > 0 &&
                game.GameMonth == 0 && game.Kernel.Month == 0 && game.ReplayStreams?.Seed == seed, "production career M0 ready");
            game.SetStudioClockPaused(true);
            game.SetProcess(false);
            game.CloseAll();
            game.FirmScaleCheckClosePrice();
            GD.Print("FIRM_SCALE PASS close-price");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("FIRM_SCALE FAIL close-price " + error);
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void FirmScaleCheckClosePrice()
    {
        CheckMarketEstimate();
        CheckFeedback();
    }

    private void CheckMarketEstimate()
    {
        var markets = Empire.Markets;
        var priorMarket = Empire.HardwareMarket;
        var priorMaturity = Empire.SupplyMaturity;
        var priorMargin = Empire.MarketMargin;
        try
        {
            // Exact demand of twelve units leaves quote arithmetic free of tolerance checks.
            Empire.Markets = new() { ["qa-close-price"] = new() { Orders = [1, 0, 0] } };
            var quoted = new IndustryRivalFirm { Name = "QA Quoted", Price = 200 };
            var unquoted = new IndustryRivalFirm { Name = "QA Unquoted", Price = 0 };
            ReadEntrantMarket(0, [quoted, unquoted]);
            FirmScaleProbe.Check(Empire.HardwareMarket == 2400, "only the 200 quote contributes to the price denominator");

            quoted.Price = 0;
            quoted.EntrantRetailMonth = 0;
            quoted.EntrantRetailGross = 300;
            quoted.EntrantRetailCost = 200;
            ReadEntrantMarket(0, [quoted, unquoted]);
            FirmScaleProbe.Check(Empire.HardwareMarket == 1200 && quoted.EntrantRetailGross == 300 && quoted.EntrantRetailCost == 200,
                "all unquoted retain annualized settled sales at the original gross and basis");

            ReadEntrantMarket(3, [quoted, unquoted]);
            FirmScaleProbe.Check(Empire.HardwareMarket == 0, "all unquoted without in-window sales contribute zero");
        }
        finally
        {
            Empire.Markets = markets;
            Empire.HardwareMarket = priorMarket;
            Empire.SupplyMaturity = priorMaturity;
            Empire.MarketMargin = priorMargin;
        }
    }

    private void CheckFeedback()
    {
        var firm = new IndustryRivalFirm { Name = "QA Close Price Feedback", Price = 0 };
        var historical = new IndustryCompetitorFrame(Cash: 1000, Staff: 1, Price: 120, Cost: 80, Sdk: 0,
            Share: .2, Orders: 10, Age: 0, Lead: 1, Gain: 0, AtWall: false, PriceWar: false, Challenge: false,
            Innovation: "", SwitchCost: 0, Deal: "", Ask: 0, Hostile: false, Fit: 0, CanLease: false,
            HasRights: false, HasModel: true);
        Check(historical, 400, "old orders retain their historical price even though the current firm is unquoted");
        Check(historical with { RealizedContribution = 0 }, 0, "realized zero takes precedence over price inference");
        Check(historical with { RealizedContribution = -25 }, -25, "realized loss takes precedence over price inference");
        Check(historical with { Price = 0, Unlisted = true, RealizedContribution = 150 }, 150,
            "settled gross 950 less original basis 800 survives the disappearance of a quote");
        Check(historical with { Price = 0, Unlisted = true }, null,
            "orders and costs without aligned revenue carry no contribution baseline");
        Check(historical with { Price = 0 }, null, "a zero legacy price carries no contribution baseline");

        void Check(IndustryCompetitorFrame frame, double? expected, string description)
        {
            var desk = new IndustryCompetitorDesk { Name = firm.Name, Close = frame,
                Project = new("sdk", "", 0, 1, 1, 1, 0, false) };
            EndCompetitorProject(firm, desk, success: true);
            FirmScaleProbe.Check(desk.Project == null && ReferenceEquals(desk.Close, frame),
                "settlement completes the project without altering its original close");
            FirmScaleProbe.Check(expected is { } value
                ? desk.AwaitingSales.Count == 1 && desk.AwaitingSales[0].Contribution == value
                : desk.AwaitingSales.Count == 0, description);
            if (expected.HasValue) return;
            var rules = CompetitorConfig.Value;
            IndustryCompetitorPolicy.Learn(desk, RivalQuarter + 1, frame.Share, 100, rules);
            FirmScaleProbe.Check(!desk.Returns.ContainsKey("sdk"), "an unknown baseline cannot synthesize a later reward");
        }
    }
}
#endif
