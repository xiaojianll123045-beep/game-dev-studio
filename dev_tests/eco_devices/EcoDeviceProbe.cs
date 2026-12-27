#if DEBUG
using Godot;
using System;
using System.Linq;

public partial class EcoDeviceProbe : Node
{
    public override async void _Ready()
    {
        try {
            if (!SteamManager.QaIsolationActive || SteamManager.Initialized || DisplayServer.GetName() != "headless" ||
                !ProjectSettings.GlobalizePath("user://").Contains("eco-devices-qa", StringComparison.OrdinalIgnoreCase)) throw new Exception("Isolation");
            GlobalSettings.EnsureLoaded(); GlobalSettings.Language = 1; Loc.Init();
            string mode = OS.GetCmdlineUserArgs().FirstOrDefault() ?? "fab";
            bool resume = mode == "reload";
            GlobalSettings.NewGame = !resume; GlobalSettings.LoadGame = resume; GlobalSettings.SaveSlot = 1;
            GlobalSettings.CustomSavePath = resume ? "user://devices.json" : ""; StudioSaveLibrary.ActivePath = resume ? GlobalSettings.CustomSavePath : null;
            GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless(); if (!resume) game.SetIndustryReplaySeed(701); game.Founder.HasCreated = !resume; game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game); GetTree().CurrentScene = game;
            for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.SetProcess(false);
            EcoDevicesRegression.Run();
            if (mode == "fab") game.EcoDeviceRecoveryProbe();
            else if (mode == "console") game.DebugEcoConsoleLaunch();
            else game.EcoInstitutionProbe(resume);
            GD.Print("DEVICE PASS"); GetTree().Quit();
        } catch (Exception ex) { GD.PrintErr("DEVICE FAIL " + ex); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    partial void DebugEcoConsoleSales(IndustryRivalFirm firm, AIStudio studio, IndustryPlatformTarget target, string region, int units);

    partial void DebugEcoDeviceAfterLaunch(IndustryRivalFirm firm, AIStudio studio, IndustryHardwareProduct model, OsProduct product)
    {
        string region = BankArea(firm.Name).ToString();
        string owner = RivalTechCompany(firm.Name), hardware = RivalRegionalModel(firm, model);
        if (!firm.Manufacturing.Models.Contains(model) || model.Id != firm.ModelQuarter + 1 || !RivalCatalogMaskReady(firm, model.Blueprint))
            throw new Exception("console qualification changed while researching OS");
        PlanRivalHardwarePreloads(firm, studio);
        var market = new PressureMarketKey(region, MarketForm(model.Blueprint.Form).ToString(), "system");
        var image = F24ShipmentPreload(owner, hardware, market, model.Blueprint.Preload);
        bool eligible = HouseholdConsoleReady(model, firm, region);
        GD.Print($"DEVICE M{GameMonth} model={hardware} region={region} price={firm.Price} cash={studio.Wallet.Available} channel={image?.Channel} os={image?.SystemId} eligible={eligible}");
        if (!eligible || image?.SystemId != product.Id) throw new Exception("prelaunch image unavailable or wrong OS");
        var bare = new IndustryHardwareProduct { Id = model.Id + 100000, Blueprint = model.Blueprint with { Preload = null } };
        if (HouseholdConsoleReady(bare, firm, region)) throw new Exception("unlicensed console accepted");
        OpenRegionalHardwareMonth();
        var area = Empire.Markets[region];
        int units = Math.Min(34, (int)area.Available(0));
        if (units <= 0 || SettleHardwareShipmentPreload(model, hardware, owner, region, "retail", units) != units)
            throw new Exception("launch preload");
        area.Sell(GameMonth, hardware, 0, units, MarketDeviceForm.Console);
        RecordHardwareSystemRetail(model, hardware, owner, region, "retail", units, 1, firm.Price);
        RecordRivalShipment(firm, firm.ModelQuarter, units, units, 0, 1);
        var target = BuildRivalTarget(firm, firm.ModelQuarter, GameMonth);
        if (!EnsureStudioPlatformSdk(studio, ConsoleModelSdkTarget(target))) throw new Exception("launch SDK");
        var cohort = GameDeviceCohorts(region, Platform.Console, GameMonth).First(c => c.Hardware == hardware && c.System == product.Id);
        var title = new GameProject();
        if (!GameRunsInCohort(title, target, Platform.Console, cohort, GameMonth) ||
            GameRunsInCohort(title, target, Platform.Console, new(hardware, null, 0, 34, GameMonth), GameMonth))
            throw new Exception("native vs bare console");
        GD.Print($"DEVICE controlled shipment={hardware} units={units} sdk={product.Id} native=true bare=false");
        DebugEcoConsoleSales(firm, studio, target, region, units);
    }

    private Action EcoDeviceSettlementProbe;
    partial void RunEcoDeviceSettlementProbe() => EcoDeviceSettlementProbe?.Invoke();

    internal void EcoInstitutionProbe(bool resume)
    {
        static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); }
        var state = HardwareDevelopment;
        if (resume) {
            Check(state.InstitutionMonth == GameMonth && state.InstitutionReceipts.Count == 3 &&
                state.InstitutionSpentCents == state.InstitutionReceipts.Values.Sum(), "reload receipts");
            foreach (var row in state.InstitutionReceipts) Check(!ChargeInstitution(row.Key, row.Value / 100d), "duplicate on reload");
            GD.Print($"DEVICE reload M{GameMonth} receipts=3 cents={state.InstitutionSpentCents}");
            return;
        }
        EcoDeviceSettlementProbe = RunInstitutionChannels;
        Check(StepIndustryMonth(), "opening");
        EcoDeviceSettlementProbe = null;
        Check(state.InstitutionReceipts.Count == 3 && SaveGame("user://devices.json"), "save");
    }

    private void RunInstitutionChannels()
    {
        static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); }
        var state = HardwareDevelopment;
        var bare = new GameDeviceCohort("rival/rival/64/0", null, 0, 34, 7);
        Check(!GameRunsInCohort(new GameProject(), null, Platform.Console, bare, 68), "bare console");
        int[] split = AllocateCompetitorStock([8,11,15], 25, 68);
        Check(split.Sum() == 25 && HardwareEntryEconomics.Assess(25, 250, 160, 100, 150, 1, 2000).Viable &&
            !HardwareEntryEconomics.Assess(25, 250, 300, 100, 150, 1, 2000).Viable, "regional viability");
        GD.Print("DEVICE bare console denied, regional controls pass");
        var p = new IndustryHardwareProduct { Id = 91001, Name = "QA", Blueprint = new() { Form = IndustryDevice.Desktop, Workstation = true,
            Architecture = 5, Memory = 5, BusTier = 3, Kernel = HardwareEngineeringKernel.Balanced,
            Plugins = HardwareEngineeringPlugin.Timer | HardwareEngineeringPlugin.Preempt | HardwareEngineeringPlugin.Hal } };
        var image = OsProduct.DraftImage;
        OsProduct.DraftImage = new(p.Blueprint.Kernel, p.Blueprint.Plugins, true, IndustryOsDistribution.Oem, 1, GameMonth, 1);
        OsProduct.EmbeddedRevisions[p.Id] = 1;
        Check(HasGeneralPurposeShipmentImage(p), "workstation image");
        string id = RivalHardwareId(p);
        var q = HardwareQuote(p.Blueprint, HardwareEfficiency(p.Blueprint), false);
        var firm = MarketRivals.Firms.First(f => RivalStudio(f.Name) is { IsOperating: true });
        var studio = RivalStudio(firm.Name);
        var saved = firm.Manufacturing;
        firm.Manufacturing = new();
        var sku = new RivalRetailSku(firm, p, q, 0, new("inst/rival",1,1,1,1), true, null);
        var shelf = new RegionalShelf();
        shelf.Quotas[sku.Flagship.Id] = [new(null, 1, "NA")];
        var market = new IndustryHardwareMarket(new() { [sku.Flagship.Id] = new(1,1) }, new(0,0), 100, 100);
        Check(QuoteInstitutionDevices(market, [sku.Flagship], [sku]).Orders(sku.Flagship.Id) > 0, "unfunded stations");
        long household = Industry.HouseholdBook.Regions["NA"].Available(HouseholdUse.Hardware);
        var dealer = new HardwareDealerListing(new(id,"QA","Desktop",q.Retail,1,0,Device:p), [], new() { ["NA"] = 1 });
        Channels.Shelves.Add(new(p.Id, "NA", 1, q.Retail));
        int posted = EBook.Pending.Count(v => v.Entry is WorldEconomy.Sale);
        for (int pass = 0; pass < 2; pass++) {
            BookPlayerDirectShipment(p,id,id,[new(new(null,1,"NA"),1,1)],"direct",q,q.Retail,false);
            CloseHardwareDealer(dealer,[new(null,1,"NA")],false);
            BookRivalRetail(shelf,sku,studio,false,[1],[1],[1],0);
            int sales = EBook.Pending.Count(v => v.Entry is WorldEconomy.Sale) - posted;
            GD.Print($"DEVICE pass={pass} sales={sales} receipts={state.InstitutionReceipts.Count}");
            Check(sales == 3, "duplicate sale vouchers");
        }
        OsProduct.DraftImage = image;
        OsProduct.EmbeddedRevisions.Remove(p.Id);
        firm.Manufacturing = saved;
        GD.Print($"DEVICE limit={state.InstitutionBudgetCents} spent={state.InstitutionSpentCents} receipts={System.Text.Json.JsonSerializer.Serialize(state.InstitutionReceipts)}");
        Check(state.InstitutionReceipts.Count == 3 && state.InstitutionSpentCents == state.InstitutionReceipts.Values.Sum(), "three receipts");
        Check(Industry.HouseholdBook.Regions["NA"].Available(HouseholdUse.Hardware) == household, "household changed");
        bool refused = false;
        try { ChargeInstitution("excess", state.InstitutionBudgetCents / 100d + 1); } catch (InvalidOperationException) { refused = true; }
        Check(refused && state.InstitutionReceipts.Count == 3, "overflow");
    }

    internal void EcoDeviceRecoveryProbe()
    {
        static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
        Check(HasIndustryCampaign && GameMonth == 0 && StepIndustryMonth(), "fresh campaign");
        var op = FundPopulationStartup(EmpireKind.Fab, null, null, 8, null, 500000, officeRegion: "NA")
            ?? throw new Exception("fab admission");
        var c = PopulationCompany(op.Name);
        var division = c.Divisions.First(d => d.Kind == EmpireKind.Fab);
        division.Staff = Math.Min(8, op.EmployeeCount);
        Check(EcoFabStaff(c.Id) > 0, "no qualified operators");
        var before = op.Wallet.Available;
        // Inject an unserved PC order into this isolated close. Use the production investment and settlement methods.
        Empire.Markets["NA"].RecordStockout(1, 100);
        HardwareDevelopment.EcoFoundryClose = GameMonth - 1;
        EcoFoundryRecoveryMonth();
        var line = HardwareDevelopment.EcoFoundries.Single(l => l.Owner == c.Id);
        Check(before - op.Wallet.Available == line.Paid && line.Ready == GameMonth + 4, "investment");
        GD.Print($"DEVICE build M{GameMonth} cost={line.Paid} ready={line.Ready}");
        var paid = op.Wallet.Available;
        EcoFoundryRecoveryMonth();
        Check(op.Wallet.Available == paid && HardwareDevelopment.EcoFoundries.Count(l => l.Owner == c.Id) == 1, "duplicate");
        while (GameMonth < line.Ready) {
            Check(EcoLineUnits(line) == 0 && StepIndustryMonth(), "premature capacity");
            GD.Print($"DEVICE M{GameMonth} staff={EcoFabStaff(c.Id)} capacity={EcoLineUnits(line)}");
        }
        var site = RegionalFoundries().Single(f => f.Id == line.Site);
        Check(EcoLineUnits(line) > 0, "commission");
        var device = new IndustryHardwareProduct { Blueprint = new IndustryHardwareBlueprint { Process = 1 } };
        var wafer = new HardwareEngineeringWafer(100, 10, 1, 0, 1, 1, 1, 100, 0, 0, 100, 1, 1, 0, 100);
        var prior = op.Wallet.Available;
        var sale = BuyRegionalFoundry(device, GameMonth, site, EcoLineUnits(line), 10m, 0m, site.LeadMonths, wafer, null,
            HomeRegion, "device-probe", false, spot: true);
        GD.Print($"DEVICE purchased={sale.Units} cash={sale.Cash} operator={op.Wallet.Available-prior}");
        Check(sale.Units > 0 && sale.Cash > 0 && op.Wallet.Available > prior, "invoice");
        int due = device.InTransit.Single().DueMonth;
        while (GameMonth < due) {
            IndustryHardwareFactory.Receive(device, GameMonth);
            Check(device.Inventory == 0 && StepIndustryMonth(), "early arrival");
        }
        IndustryHardwareFactory.Receive(device, GameMonth);
        IndustryHardwareFactory.Receive(device, GameMonth);
        Check(device.Inventory == sale.Units && device.InTransit.Count == 0, "duplicate delivery");
        GD.Print($"DEVICE arrival M{GameMonth} stock={device.Inventory}");
    }
}
#endif
