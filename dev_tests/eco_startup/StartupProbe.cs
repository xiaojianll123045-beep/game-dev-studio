#if DEBUG
using System;
using System.IO;
using System.Linq;
using Godot;

public partial class StartupProbe : Node
{
    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public override async void _Ready()
    {
        var tree = GetTree();
        try {
            string cache = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot"));
            string profile = Path.GetFullPath(OS.GetEnvironment("APPDATA"));
            Require(SteamManager.QaIsolationActive && !SteamManager.Initialized && DisplayServer.GetName() == "headless" &&
                Path.GetDirectoryName(profile).Equals(cache, StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(profile).StartsWith("eco-startup-qa-", StringComparison.Ordinal), "isolated candidate required");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.CustomSavePath = "";
            StudioSaveLibrary.ActivePath = null;
            GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.Paused = true;
            GD.Seed(701);
            game.SetIndustryReplaySeed(701);
            game.SetCareerOpening(1980, EconomicRegionCatalog.ForEconomy("USA"), "10000000", "USA");
            game.Founder.HasCreated = true;
            game.Founder.CompanyName = "Startup QA";
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            tree.Root.AddChild(game);
            tree.CurrentScene = game;
            for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++)
                await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            Require(game.HasIndustryCampaign && game.Engines.Count > 0, "career initialized");
            game.SetProcess(false);
            game.QaGameStartupProtection();
            GD.Print("ECO STARTUP PASS");
            tree.Quit(0);
        } catch (Exception error) {
            GD.PrintErr($"ECO STARTUP FAIL {error}");
            tree.Quit(2);
        }
    }
}

public partial class GameManager
{
    internal void QaGameStartupProtection()
    {
        var require = StartupProbe.Require;
        var vendor = FundPopulationStartup(EmpireKind.Games, null, "QA first game", 2, null, 500000, officeRegion: HomeRegion);
        var buyer = FundPopulationStartup(EmpireKind.Games, null, "QA existing commission buyer", 2, null, 500000, officeRegion: HomeRegion);
        require(vendor != null && buyer != null, "fixture incorporation");
        var legal = PopulationCompany(vendor.Name);
        int month = Math.Max(GameMonth, 1);
        GameMonth = month;
        var plan = new CompetitorStartupGame("ADOS", 0, month + 19, 2);
        legal.StartupGame = plan;
        decimal cash = vendor.Wallet.Available;
        require(CompetitorGameStaff(vendor) == 2, "two delivery seats at incorporation");
        require(!EcoOpenResearchUnit(vendor, EmpireKind.Software) && vendor.Wallet.Available == cash && CompetitorGameStaff(vendor) == 2,
            "protected software setup cannot take cash or a game seat");
        require(!EcoCanSupplyServices(vendor), "two founders cannot sell a reserved seat");
        decimal reserve = EcoGameStartupReserve(vendor);
        decimal expense = 14000m;
        require(reserve > 0 && EcoGameStartupReserve(buyer) == 0 && EcoGameStartupAllowsSpend(buyer, expense),
            "ordinary companies keep their normal spending tests");
        void SetFixtureWallet(decimal target) {
            decimal change = target - vendor.Wallet.Available;
            vendor.PostCash((double)change, StudioCashKind.Contract, "qa-boundary", exact: change);
        }
        SetFixtureWallet(reserve + expense - .01m);
        decimal low = vendor.Wallet.Available;
        require(!EcoGameStartupAllowsSpend(vendor, expense) && vendor.Wallet.Available == low, "one cent below reserve rejects");
        SetFixtureWallet(reserve + expense);
        require(EcoGameStartupAllowsSpend(vendor, expense), "exact reserve boundary allows");
        SetFixtureWallet(reserve + expense + .01m);
        require(EcoGameStartupAllowsSpend(vendor, expense), "one cent above reserve allows");
        var restored = System.Text.Json.JsonSerializer.Deserialize<CompetitorStartupGame>(System.Text.Json.JsonSerializer.Serialize(plan));
        legal.StartupGame = restored;
        require(EcoGameStartupReserve(vendor) == reserve && EcoGameStartupAllowsSpend(vendor, expense), "serialized first-title plan preserves the budget");
        SetFixtureWallet(cash);
        vendor.EmployeeCount = 3;
        require(F17CommissionVendors(CommissionService.Art).Contains(vendor), "spare founder can offer a regular commission");
        long bid = EcoVendorAsk(vendor, 1);
        require(bid > 0 && EcoVendorAccepts(vendor, bid, 1), $"spare founder can submit the real bid {bid}");
        _competitor.UpcomingReleases.Add((buyer, new AIStudio.AIGameRelease { WorkSerial = 9001, ProductionCost = 0 }, 2));
        var existing = new CommissionOrder(CommissionService.Art, 4268, GameMonth - 1, GameMonth, GameMonth) {
            F17Vendor = vendor.Name, F17Escrow = 4268
        };
        buyer.PostCash(-4268, StudioCashKind.Contract, "qa-commission-escrow", exact: -4268);
        Industry.F17RivalCommissions.Add(new(buyer.Name, 9001, existing));
        require(!EcoCanSupplyServices(vendor) && !EcoVendorAccepts(vendor, long.MaxValue, 1), "booked surplus cannot be sold a second time");
        F17SettleRivalCommissions(F17VendorAssignments());
        require(existing.Received == GameMonth && existing.F17Escrow == 0 && vendor.Wallet.Available == cash + 4268,
            $"existing contract settles to actual wallet once: month={GameMonth}; received={existing.Received}; escrow={existing.F17Escrow}; delta={vendor.Wallet.Available - cash}");
        require(Industry.EcoVendorReceipts.TryGetValue(vendor.Name, out var receipts) &&
            receipts.Single() == new EcoVendorMonth(StudioPostingMonth, 4268, 1), "one receipt in the posting period");
        F17SettleRivalCommissions(F17VendorAssignments());
        require(vendor.Wallet.Available == cash + 4268 && receipts.Single().Delivered == 1, "no duplicate contract receipt");
        vendor.EmployeeCount = 2;
        BindTierOne(legal, vendor);
        vendor.Payroll ??= new();
        vendor.Payroll.Contracts.Clear();
        vendor.RegisterStaffContract("qa-teardown-payroll", 1000f, IndustryDepartment.Production, 2);
        QaStartupTeardownProtection(vendor);
        vendor.Releases.Add(new AIStudio.AIGameRelease { WorkSerial = 9002 });
        require(!EcoGameStartupProtected(vendor) && EcoCanSupplyServices(vendor) && EcoGameStartupReserve(vendor) == 0m &&
            EcoGameStartupAllowsSpend(vendor, expense), "shipment releases service seats and the cash reserve");
        require(EcoOpenResearchUnit(vendor, EmpireKind.Software) && vendor.Wallet.Available == cash + 4268 - GroupSetupCost,
            "shipment restores normal paid expansion");
        QaStartupRegularHours();
        GD.Print($"ECO STARTUP RECEIPT salary_seats=2 escrow=4268 expense={GroupSetupCost} final={vendor.Wallet.Available}");
    }

    private void QaStartupRegularHours()
    {
        int month = GameMonth + 1;
        var funded = FundPopulationStartup(EmpireKind.Games, null, "QA scheduled first game", 1, null, 500000, officeRegion: HomeRegion);
        var ordinary = FundPopulationStartup(EmpireKind.Games, null, "QA ordinary schedule", 1, null, 500000, officeRegion: HomeRegion);
        StartupProbe.Require(funded != null && ordinary != null, "payroll fixtures incorporated");
        PopulationCompany(funded.Name).StartupGame = new("ADOS", 0, month + 15, 1);
        foreach (var studio in new[] { funded, ordinary }) {
            BindTierOne(PopulationCompany(studio.Name), studio);
            studio.Payroll.Contracts.Clear();
            studio.RegisterStaffContract("qa-payroll", 100f, IndustryDepartment.Production, 1);
            studio.Payroll.F19Fatigue = 45;
            _competitor.UpcomingReleases.Add((studio, new AIStudio.AIGameRelease { WorkSerial = 1, Production = new(5) }, 15));
        }
        double Progress(AIStudio studio) {
            var labor = RivalGameLabor(studio, 1);
            return new RivalGameProduction(5).Advance(month, labor.Workers, labor.Capacity * F19RivalGameDelivery(studio, 0, 1), labor.Defects).FinishedWork;
        }
        decimal SalaryVoucher(AIStudio studio) {
            studio.BillStaff(month, 1);
            return -studio.CashCompany.CashBook.Vouchers.Last(v => v.Kind == StudioCashKind.Payroll && v.Source == "salary").ExactAmount.GetValueOrDefault();
        }
        var normalWages = SalaryVoucher(funded);
        var oldWages = SalaryVoucher(ordinary);
        double normalWork = Progress(funded), oldWork = Progress(ordinary);
        StartupProbe.Require(normalWages == 100 && oldWages == 220 && normalWork > 0 && normalWork == oldWork &&
            funded.Payroll.F19Fatigue == 30 && ordinary.Payroll.F19Fatigue == 60,
            $"salary and capacity follow regular first-title hours: wages={normalWages}/{oldWages}, work={normalWork}/{oldWork}, fatigue={funded.Payroll.F19Fatigue}/{ordinary.Payroll.F19Fatigue}");
        GD.Print($"ECO STARTUP HOURS salary={normalWages}/{oldWages} work={normalWork}/{oldWork} fatigue={funded.Payroll.F19Fatigue}/{ordinary.Payroll.F19Fatigue}");
    }
}
#endif
