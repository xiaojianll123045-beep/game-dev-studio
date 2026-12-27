#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class DmSurveyProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            bool entrantCap = OS.GetCmdlineUserArgs().SequenceEqual(new[] { "entrant-cap" });
            if (entrantCap && (!SteamManager.QaIsolationActive || SteamManager.Initialized || DisplayServer.GetName() != "headless"))
                throw new InvalidOperationException("Entrant cap fixture requires isolated headless Debug QA");
            if (!entrantCap) DmSurveyRegression.VerifyDeviceFrame();
            const int year = 2000;
            const ulong seed = 198001;
            const string region = "NA";
            GD.Seed(seed);
            GlobalSettings.EnsureLoaded();
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.WindowGuidesEnabled = false;
            GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.MusicEnabled = false;
            GlobalSettings.SoundEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Paused = true;
            gm.Founder.HasCreated = true;
            var opening = WorldOpening.For(year);
            gm.SetCareerOpening(year, region, opening.Area(region).StandardCash);
            gm.SetIndustryReplaySeed(seed);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            GetTree().CurrentScene = gm;
            for (int i = 0; i < 120 && (gm.Engines.Count == 0 || gm.UiLayer.FindChild("ToggleTime", true, false) == null); i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (gm.OpeningSnapshot?.Year != year || gm.Engines.Count == 0)
                throw new InvalidOperationException("Market survey test career was not initialized");
            gm.CloseAll();
            if (entrantCap)
            {
                gm.VerifyBackgroundEntrantCap();
                GD.Print("ENTRANT_CAP PASS");
                GetTree().Quit(0);
                return;
            }
            gm.VerifyDmSurveyCourtRegression();
            gm.VerifyDmSurveyInterviewConsentRegression();
            gm.VerifyDmCheckoutFollowUpRegression();
            GD.Print("DM_SURVEY PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("DM_SURVEY FAIL ", error);
            GetTree().Quit(1);
        }
    }
}
public partial class GameManager
{
    internal void VerifyBackgroundEntrantCap()
    {
        static void Require(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }

        const int signedMonth = 3, cappedMonth = signedMonth + 1, externalCapital = 10_000;
        const string contractId = "qa-entrant-cap-survey", metric = "dm.survey.metric.experience";
        const CompanyEquityRound round = CompanyEquityRound.Venture;
        int cap = PopRules.VentureMaxBirths;
        Require(HasIndustryCampaign && GameMonth == 0 && DmSurveyBook != null, "expected a fresh industry career");

        // Drive only the production phases under test. Fix the capital window and supply one
        // survey observation so the result is independent of naturally generated demand.
        GameMonth = signedMonth;
        var supplier = FundPopulationStartup(EmpireKind.Software, null, "QA incumbent supplier", PopRules.Founders,
            null, externalCapital: 4 * PopRules.SeedCash, officeRegion: HomeRegion);
        Require(supplier != null && CanFinancePopulationVenture(supplier), "fixture supplier cannot finance its queued venture");
        int sponsorId = CompetitorCompanyId(supplier.Name);
        string supplierKey = TechParty(supplier);
        var department = new DmSurveyDepartment
        {
            Plan = new(new(10, 10, 10), default, ["USA"], [DmSurveyMethod.Convenience], true, false, 0, 0)
        };
        DmSurveyBook.Departments.Add(supplierKey, department);
        var terms = new DmSurveyTerms(new(metric, ["USA"]), DmSurveyMethod.Convenience, cappedMonth, cappedMonth,
            cappedMonth, cappedMonth, cappedMonth, cappedMonth, cappedMonth, 1, 1, 1, 30_000, 3_000);
        Require(RequestDmSurveyAt(PlayerTechCompany, contractId, [terms], signedMonth) &&
            QuoteDmSurveyAt(supplierKey, contractId, [terms], signedMonth), "fixture survey request or quote failed");
        var contract = DmSurveyFind(contractId);
        Require(ConfirmDmSurveyAt(PlayerTechCompany, contractId, contract.QuoteVersion, signedMonth, false) &&
            ConfirmDmSurveyAt(supplierKey, contractId, contract.QuoteVersion, signedMonth, false) &&
            contract.Status == DmSurveyContractStatus.Signed, "fixture survey did not sign before the cap month");
        var period = contract.Periods.Single();
        Require(period.Escrow == terms.Price && period.Guarantee == terms.Guarantee, "fixture escrow was not funded");

        Industry.F22LastEquityClose = signedMonth;
        Industry.F22EquityPoolYear = CalendarYearAt(signedMonth - 1);
        Industry.CapitalWindow = EcoCapitalWindow.Open(null, Industry.F22EquityPoolYear, Industry.F22EquityPoolYear,
            signedMonth, Industry.F22EquityPoolSpent, Enumerable.Repeat((cap + 2) * (decimal)externalCapital, 3).ToArray());

        // Legacy orders predate the planner cap. Two distinct financing paths must stay untouched
        // after the month fills, even though either can finance a qualified startup.
        var external = new CompetitorVentureOrder(-1, 0, signedMonth, externalCapital);
        var sponsored = new CompetitorVentureOrder(sponsorId, 1, signedMonth);
        Require(Population.VentureOrders.Count == 0 && Population.Incubators.Count == 0, "expected empty fixture queues");
        Population.VentureOrders.AddRange(Enumerable.Repeat(external, cap));
        Population.VentureOrders.Add(external);
        Population.VentureOrders.Add(sponsored);
        var released = Enumerable.Range(0, 2).Select(i => Recruitment.AddReleased(
            new TalentApplicant(0, $"QA released founder {i}", TalentMarketDomain.Software, 0, 10, 100, signedMonth,
                signedMonth, TalentSource.Released) { Region = HomeRegion, Origin = supplier.Name }, signedMonth)).ToArray();
        var future = new CompetitorIncubator(0, EmpireKind.Engine, cappedMonth + 2, 1, 0, 0);
        Population.Incubators.AddRange([future,
            new(0, EmpireKind.Games, cappedMonth, 3, 0, 0),
            new(sponsorId, EmpireKind.Software, cappedMonth, released.Length, 0, 0) { ApplicantRegion = HomeRegion },
            new(0, EmpireKind.Hardware, cappedMonth - 1, 2, 0, 0)]);
        Population.IncubatorsScheduled = false;
        int talentBefore = Empire.TalentPool;
        decimal f22Before = Industry.F22EquityPoolSpent[(int)round];
        var sponsorBefore = supplier.Wallet;
        var originalIds = Population.Active.Select(company => company.Id).ToHashSet();

        GameMonth = cappedMonth;
        Require(CanAdmitBackgroundStartup(), "fixture started the month without a slot");
        ApplyPopulationVentures();
        var admitted = Population.Active.Where(company => !originalIds.Contains(company.Id)).ToArray();
        Require(admitted.Length == cap && admitted.All(c => c.Founded == cappedMonth && c.Funding?.Cash == externalCapital) &&
            !CanAdmitBackgroundStartup() && Population.VentureOrders.Count == 0, "legacy orders did not fill and clear at the cap");
        var draws = Industry.CapitalWindow.Draws;
        Require(draws.Count == cap && draws.All(d => d.Month == cappedMonth && d.Round == round && d.Startup && d.Amount == externalCapital) &&
            draws.Select(d => d.CompanyId).Order().SequenceEqual(admitted.Select(c => c.Id).Order()) &&
            Industry.F22EquityPoolSpent[(int)round] == f22Before + cap * externalCapital && supplier.Wallet == sponsorBefore,
            "excess orders changed the F22 ledger or sponsor wallet");

        ResolvePopulationIncubators();
        ResolvePopulationIncubators();
        Require(Population.Incubators.SequenceEqual([future]) && Empire.TalentPool == talentBefore + 5 &&
            Empire.TalentUntil >= cappedMonth + PopRules.TalentMonths &&
            released.All(p => Recruitment.FindApplicant(p.Id) == p), "due waves accumulated, repeated a refund, or removed regional applicants");
        Require(Population.Active.Count == originalIds.Count + cap && draws.Count == cap && supplier.Wallet == sponsorBefore,
            "excess incubator changed companies or funds");

        var sample = new DmSurveySample("qa-subject", "qa-observation", null, "USA", metric, cappedMonth, cappedMonth,
            true, DmSurveyMethod.Convenience, "qa-frame", "qa-eligibility");
        CloseDmSurveyMonth(cappedMonth, [sample]);
        CloseDmSurveyMonth(cappedMonth, [sample]);
        var settlement = DmSurveyBook.Ledger.Values.Single(e => e.ContractId == contractId && e.AcceptedPrice > 0);
        Require(!CanAdmitBackgroundStartup() && period.Status == DmSurveyPeriodStatus.Accepted && period.ReportId != null &&
            period.SubmittedMonth == cappedMonth && period.SettledMonth == cappedMonth && period.Escrow == 0 && period.Guarantee == 0 &&
            department.SuccessfulPeriods == 1 && settlement.AcceptedPrice == terms.Price && settlement.Month == cappedMonth,
            "the incumbent survey did not deliver and settle exactly once at the cap");
        GD.Print($"ENTRANT_CAP capped={cappedMonth} admitted={admitted.Length} blocked=2 f22Draws={draws.Count} talentReturned=5 survey=accepted");

        GameMonth = cappedMonth + 1;
        Require(CanAdmitBackgroundStartup() && Population.VentureOrders.Count == 0, "monthly slot did not recover or old orders survived");
        var nextSponsorWallet = supplier.Wallet;
        int nextSerial = Population.Serial + 1;
        // A freshly signed equivalent order proves the same sponsor route can actually spend after the cap resets.
        Population.VentureOrders.Add(sponsored with { SignedMonth = cappedMonth });
        ApplyPopulationVentures();
        ApplyPopulationVentures();
        ResolvePopulationIncubators();
        var entrant = Population.Active.Single(c => c.Founded == GameMonth && c.Funding?.InvestorId == sponsorId);
        Require(Population.Serial == nextSerial && entrant.Funding.Cash == PopRules.SeedCash &&
            supplier.Wallet.Available == nextSponsorWallet.Available - PopRules.SeedCash &&
            draws.Count == cap && Industry.F22EquityPoolSpent[(int)round] == f22Before + cap * externalCapital &&
            Population.VentureOrders.Count == 0 && Population.Incubators.SequenceEqual([future]) && Empire.TalentPool == talentBefore + 5,
            "next-month admission did not settle once or revived old obligations");
        GD.Print($"ENTRANT_CAP recovered={GameMonth} company={entrant.Id} sponsorDebit={PopRules.SeedCash}");
    }
}

#endif
