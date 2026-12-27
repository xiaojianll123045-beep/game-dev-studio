#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class FirmFocusProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            Check(SteamManager.QaIsolationActive && !SteamManager.Initialized && DisplayServer.GetName() == "headless",
                "firm focus fixture requires an isolated headless profile");
            Check(Guid.TryParse(OS.GetEnvironment("GDT_FIRM_FOCUS_QA_MVID"), out var mvid) &&
                mvid == typeof(GameManager).Module.ModuleVersionId, "firm focus fixture requires the locked Debug assembly");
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
            game.Founder.CompanyName = "QA Firm Focus";
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int frame = 0; frame < 3000 && (game.AnnualHistory == null || game.Engines.Count == 0); frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(game.HasIndustryCampaign && game.AnnualHistory != null && game.Engines.Count > 0 &&
                game.GameMonth == 0 && game.Kernel.Month == 0 && game.ReplayStreams?.Seed == seed, "production career M0 ready");
            game.SetStudioClockPaused(true);
            game.SetProcess(false);
            game.CloseAll();
            game.FirmFocusCheck();
            GD.Print("FIRM_FOCUS PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("FIRM_FOCUS FAIL " + error);
            GetTree().Quit(1);
        }
    }

    internal static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

public partial class GameManager
{
    internal void FirmFocusCheck()
    {
        const string economy = "USA";
        string region = EconomicRegionCatalog.ForEconomy(economy);
        var enterprise = new DmEnterpriseState { EffectiveMonth = 1, LastCommittedMonth = 0 };
        DynamicMarket.Enterprise = enterprise;
        var empty = AddFirm("Empty", registerCountry: true);
        var ordinaryLoan = AddFirm("Loan", registerCountry: true);
        var legacy = AddFirm("Legacy Debt", registerCountry: true);
        var denied = AddFirm("Legacy Denial", registerCountry: true);
        var called = AddFirm("Called Loan", registerCountry: true);
        var overdue = AddFirm("Overdue Loan", registerCountry: true);
        var frozen = AddFirm("Court", registerCountry: true);
        var noCountry = AddFirm("Unknown Country", registerCountry: false);

        var loan = NewLoan();
        Court.Companies.Add(empty.Id, new());
        Court.Companies.Add(noCountry.Id, new());
        Court.Companies.Add(ordinaryLoan.Id, new() { TermLoan = loan, BankPrincipal = loan.ExactPrincipal, LastBankBill = 0 });
        Court.Companies.Add(legacy.Id, JsonSerializer.Deserialize<CompetitorWorkout>("""{"Stage":0,"BankPrincipal":1200}"""));
        Court.Companies.Add(denied.Id, JsonSerializer.Deserialize<CompetitorWorkout>("""{"Stage":0,"Denials":1}"""));
        Court.Companies.Add(called.Id, new() { TermLoan = NewLoan(), BankPrincipal = loan.ExactPrincipal, BankCalled = true, LastBankBill = 0 });
        var overdueLoan = NewLoan();
        overdueLoan.BillNext(0);
        Court.Companies.Add(overdue.Id, new() { TermLoan = overdueLoan, BankPrincipal = overdueLoan.ExactPrincipal, LastBankBill = 0 });
        Court.Companies.Add(frozen.Id, new() { Stage = CompetitorCourtStage.Court });

        GameMonth = 1;
        ScheduleDmRivalBankDue(ordinaryLoan.Id, Court.Companies[ordinaryLoan.Id]);
        string dueId = DmRivalBankId(ordinaryLoan.Id, Court.Companies[ordinaryLoan.Id].BankContractGeneration, 2);
        FirmFocusProbe.Check(loan.Due == 0 && enterprise.Risk.Pending.TryGetValue(dueId, out var due) && due.Amount > 0,
            "a performing loan has a scheduled hard due in M2");
        Freeze(1, units => {
            FirmFocusProbe.Check(Grouped(units, empty.Id) && Grouped(units, ordinaryLoan.Id),
                "empty Monitoring and performing loan both group at the actual freeze");
            foreach (int id in new[] { legacy.Id, denied.Id, called.Id, overdue.Id, frozen.Id })
                AssertFocus(units, id, 1);
            AssertPendingCountry(units);
        });

        Court.Companies[legacy.Id] = new();
        Freeze(2, units => {
            AssertFocus(units, legacy.Id, 1);
            AssertFocus(units, denied.Id, 2);
            FirmFocusProbe.Check(Grouped(units, empty.Id) && Grouped(units, ordinaryLoan.Id) && enterprise.Risk.Pending.ContainsKey(dueId),
                "M2 freeze leaves the performing loan grouped and the hard due untouched");
            AssertPendingCountry(units);
        });
        Freeze(3, units => AssertFocus(units, legacy.Id, 1));
        Freeze(4, units => {
            FirmFocusProbe.Check(Grouped(units, legacy.Id) && Grouped(units, empty.Id),
                "the third clear month groups the former focus while an empty account remains grouped");
            AssertFocus(units, denied.Id, 4);
            AssertPendingCountry(units);
        });

        (int Id, AIStudio Studio) AddFirm(string label, bool registerCountry)
        {
            string name = "QA Focus " + label;
            string key = IndustryReplay.StudioKey(name);
            Industry.CompanyRegister.Register(key);
            int id = Industry.CompanyRegister.Find(key);
            var studio = new AIStudio { Name = name, FoundedMonth = -12, EmployeeCount = 6, Money = 1_000_000 };
            _competitor.Studios.Add(studio);
            var company = AdmitPopulationCompany(id, name, studio.FoundedMonth, CompetitorTier.Specialist, "studio", new(region, "qa"));
            FirmFocusProbe.Check(studio.Audited && company.Divisions.Count <= 1, "fixture company is an audited specialist");
            if (registerCountry) enterprise.Units.RegisteredCountries.Add(id, new(economy, region, 1));
            studio.PostCash(100.01, StudioCashKind.Investment, "qa-focus", exact: 100.01m);
            return (id, studio);
        }

        void Freeze(int month, Action<DmFirmUnitsState> check)
        {
            GameMonth = month;
            var wallet = ordinaryLoan.Studio.Wallet;
            var expected = ordinaryLoan.Studio.CashCompany.CashBook.ExpectedWallet;
            var vouchers = ordinaryLoan.Studio.CashCompany.CashBook.Vouchers.ToArray();
            string court = JsonSerializer.Serialize(Court.Companies);
            string risk = JsonSerializer.Serialize(enterprise.Risk);
            enterprise.Begin(month, month - 1);
            FreezeDmFirmUnits(month);
            check(enterprise.Units);
            FirmFocusProbe.Check(ordinaryLoan.Studio.Wallet == wallet && ordinaryLoan.Studio.CashCompany.CashBook.ExpectedWallet == expected &&
                ordinaryLoan.Studio.CashCompany.CashBook.Vouchers.SequenceEqual(vouchers) &&
                JsonSerializer.Serialize(Court.Companies) == court && JsonSerializer.Serialize(enterprise.Risk) == risk,
                "freeze leaves wallet, cash vouchers, court records and risk instructions unchanged");
            if (month == 2) RetireDmRivalBankDue(ordinaryLoan.Id);
            enterprise.Commit(month);
        }

        static LoanSystem NewLoan()
        {
            var result = new LoanSystem();
            FirmFocusProbe.Check(result.SignTerms(1200, 1200, null), "create a twelve-month instalment loan");
            return result;
        }

        static bool Grouped(DmFirmUnitsState units, int id) => units.Units.Any(unit => unit.Members.Contains(id));

        static void AssertFocus(DmFirmUnitsState units, int id, int lastMonth) =>
            FirmFocusProbe.Check(units.Independent.Any(row => row.CompanyId == id && row.Level == DmFirmUnitLevel.Focus &&
                row.LastFocusMonth == lastMonth), $"company {id} retains focus evidence from M{lastMonth}");

        void AssertPendingCountry(DmFirmUnitsState units) =>
            FirmFocusProbe.Check(units.Independent.Any(row => row.CompanyId == noCountry.Id &&
                row.Level == DmFirmUnitLevel.PendingCountry && row.Key == null && row.LastFocusMonth == -1),
                "an unevidenced country remains independent without artificial focus");
    }
}
#endif
