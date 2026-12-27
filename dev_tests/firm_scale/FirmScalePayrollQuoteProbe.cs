#if DEBUG
using System;
using Godot;

public partial class FirmScalePayrollQuoteProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            FirmScaleProbe.Check(SteamManager.QaIsolationActive && !SteamManager.Initialized && DisplayServer.GetName() == "headless",
                "payroll quote fixture requires an isolated headless profile");
            FirmScaleProbe.Check(Guid.TryParse(OS.GetEnvironment("GDT_FIRM_SCALE_QA_MVID"), out var mvid) &&
                mvid == typeof(GameManager).Module.ModuleVersionId, "payroll quote fixture requires the locked Debug assembly");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            const ulong seed = 199001;
            const int year = 1990;
            const string home = "USA";
            GD.Seed(seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(seed);
            string area = EconomicRegionCatalog.ForEconomy(home);
            game.SetCareerOpening(year, area, WorldOpening.For(year).Area(area).StandardCash, home);
            game.Founder.HasCreated = true;
            game.Founder.CompanyName = "QA Payroll Quote";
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
            game.FirmScaleCheckPayrollQuote();
            GD.Print("FIRM_SCALE PASS payroll-quote");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("FIRM_SCALE FAIL payroll-quote " + error);
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void FirmScaleCheckPayrollQuote()
    {
        const string source = "regional/qa-payroll";
        const string region = "SAS";
        const int projects = 2;
        int month = GameMonth;
        var studio = new AIStudio { Name = "QA Synthetic Payroll Studio", EmployeeCount = 6, Money = 0, CashManager = this,
            Payroll = new StudioPayroll() };
        studio.Payroll.Contracts.Add(new(source, 1000, 6, IndustryDepartment.Production, region));
        Recruitment.RegisterStaff(studio.Name, new TalentApplicant(0, "QA Trainee", TalentMarketDomain.Games, 0, 10,
            1000, month, month, TalentSource.Opening, Contract: source) { F19Work = new() { Course = 1, ReturnMonth = month + 1 } });
        var title = (studio, new AIStudio.AIGameRelease { Name = "QA Active Title" }, 2);
        _competitor.UpcomingReleases.Add(title);
        var research = new RivalProductResearchProject { CompanyId = CompetitorAI.IndustryStudioId(studio),
            Id = "qa-payroll", DirectionId = "qa-payroll", RequiredPersonMonths = 2, CompletedPersonMonths = 1 };
        _rivalProductResearch.Active.Add(research);
        try {
            FirmScaleProbe.Check(F19RivalTrainees(studio).Length == 1, "one signed seat is on paid training leave");
            var gross = QuoteUnbilledRivalPayroll(studio, month);
            var hr = F19Payroll.Rules;
            if (Math.Abs(StaffPolicy.Current.CrunchWorkHoursMultiplier - 1.8) < 1e-6 && hr.OvertimeRate == 1.5 &&
                hr.RivalStaffPerProject == 6 && F19SocialInsurance(1000, region, month) == 120 &&
                F19SocialInsurance(2200, region, month) == 264)
                FirmScaleProbe.Check(gross == (12000m, 1440m), "current rules yield 12000 gross wages and 1440 social insurance");

            studio.Payroll.RegionalPrepaid = 3250;
            studio.Payroll.RegionalPaidMonth = month - 1;
            FirmScaleProbe.Check(QuoteUnbilledRivalPayroll(studio, month) == gross, "prior-month prepayment does not offset this month");
            studio.Payroll.RegionalPaidMonth = month;
            var net = QuoteUnbilledRivalPayroll(studio, month);
            FirmScaleProbe.Check(net == (gross.Wages - 3250m, gross.SocialInsurance),
                "same-month prepayment reduces wages without reducing insurance");
            FirmScaleProbe.Check(studio.Payroll.BilledMonth == -1 && studio.Payroll.QuarterBills == 0 &&
                studio.Payroll.WageBalance == 0 && studio.Payroll.F19SocialInsuranceDue == 0 &&
                studio.Payroll.RegionalPrepaid == 3250 && studio.Wallet.Available == 0, "quoting does not post or consume prepayment");
            studio.BillStaff(month, projects);
            FirmScaleProbe.Check(studio.Payroll.WageBalance == net.Wages && studio.Payroll.F19SocialInsuranceDue == net.SocialInsurance,
                "formal same-snapshot accrual equals the quote with an empty wallet");
            FirmScaleProbe.Check(QuoteUnbilledRivalPayroll(studio, month) == (0m, 0m) &&
                studio.BillStaff(month, projects) == 0 && studio.Payroll.QuarterBills == 1 &&
                studio.Payroll.WageBalance == net.Wages && studio.Payroll.F19SocialInsuranceDue == net.SocialInsurance &&
                studio.Payroll.RegionalPrepaid == 0, "booked month produces no additional quote or accrual and retains arrears");
        } finally {
            _competitor.UpcomingReleases.Remove(title);
            _rivalProductResearch.Active.Remove(research);
        }
    }
}
#endif
