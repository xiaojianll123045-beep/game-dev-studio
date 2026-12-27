#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class HardwarePreloadBudgetProbe : Node
{
    public override async void _Ready()
    {
        if (OS.GetEnvironment("GDT_QA_NO_STEAM") != "1" || !SteamManager.QaIsolationActive ||
            SteamManager.Initialized || DisplayServer.GetName() != "headless") {
            GD.PrintErr("HARDWARE_PRELOAD_BUDGET_REQUIRES_ISOLATED_HEADLESS_QA");
            GetTree().Quit(2);
            return;
        }
        try {
            using var game = new GameManager();
            game.ProbeHardwarePreloadBudget(OS.GetCmdlineUserArgs().Contains("--baseline", StringComparer.Ordinal));
            game.ProbeHardwareEntryPreloadRoute();
            if (OS.GetCmdlineUserArgs().Contains("--preparation", StringComparer.Ordinal)) {
                using var preparation = new GameManager();
                preparation.ProbeHardwareVenturePreparation();
            }
            if (OS.GetCmdlineUserArgs().Contains("--preparation-career", StringComparer.Ordinal)) {
                GlobalSettings.EnsureLoaded();
                GlobalSettings.Language = 1;
                Loc.Init();
                GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
                GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = false;
                GlobalSettings.ReportPopupsEnabled = GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
                GlobalSettings.CustomSavePath = "";
                StudioSaveLibrary.ActivePath = null;
                var career = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
                career.EnableIndustryHeadless();
                career.SetIndustryReplaySeed(701);
                career.Founder.HasCreated = career.Paused = true;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                GetTree().Root.AddChild(career);
                GetTree().CurrentScene = career;
                for (int i = 0; i < 300 && career.Engines.Count == 0; i++)
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                career.SetProcess(false);
                career.ProbeHardwarePreparationCareer();
            }
            GetTree().Quit();
        } catch (Exception e) {
            GD.PrintErr("HARDWARE_PRELOAD_BUDGET_FAIL " + e);
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void ProbeHardwareVenturePreparation()
    {
        const string owner = "studio/prep-probe", model = "rival/prep-probe/4", systemId = "prep-probe-os";
        GameMonth = 12;
        _calendar = new(0, 0, 1980);
        TechAvailability.InitializeNewCareer(1980);
        var board = new IndustryHardwareBlueprint { Form = IndustryDevice.Home, Architecture = 5, Memory = 16 };
        var market = new PressureMarketKey("NA", "Console", "system");
        var system = new OsProduct { Id = systemId, CompanyId = ProductResearchCompany, Architecture = OsArchitecture.Monitor,
            License = new(OsLicensePolicy.OemLicense, 10) };
        var version = new OsVersion { Major = 1, ReleasedMonth = 0, Hardware = [OsTargetFromBlueprint("reference/other", board)],
            CommercialOffer = FixF12OsOffer.FromLicense(system.License) };
        system.Versions.Add(version);
        OsProjects.Products.Add(system);
        void Check(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); }
        OsChannelQuote Adapt(decimal capital = 1000, IndustryHardwareBlueprint blueprint = null) =>
            QuoteHardwarePreparationLicense(system, version, blueprint ?? board, owner, model, market, GameMonth, 20, capital, 100);
        Check(Adapt() == null, "no published supplier");
        Check(TechAvailability.PublishSystem(system.CompanyId, system.Id), "publish controlled supplier");
        Check(Adapt() is { UnitFee: 10 } && !CanShipWithOs(system.Id, 1, model, owner, OsDistributionChannel.Oem, market, board),
            "purchasable adaptation does not authorize shipment");
        Check(Adapt(9) == null && Adapt(1000, board with { Risc = !board.Risc }) == null, "fee and ISA gates");
        version.CertificationPolicy = new(false);
        Check(Adapt() == null, "closed certification gate");
        version.CertificationPolicy = new(true);
        version.ScheduledSupportEndMonth = 20;
        Check(Adapt() == null, "support through first delivery");
        version.ScheduledSupportEndMonth = null;
        var state = new HardwareVenturePreparation("prep-probe", model, market.RegionId, system.Id, 1, board, "driver/prep", 19, 400, 3, 2, 30) { Failed = true };
        Industry.HardwareVenturePreparations.Add(state.Maker, state);
        var save = System.Text.Json.JsonSerializer.Serialize(Industry);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<IndustryCampaignData>(save);
        Check(loaded?.HardwareVenturePreparations[state.Maker] is { Failed: true, Model: model, Region: "NA",
            LaunchReserve: 400, Deadline: 19 }, "failed persistent gate round trip");
        var order = new CompetitorVentureOrder(1, 1, 12, 1000) { HardwarePreparationSystem = system.Id, HardwarePreparationMajor = 1 };
        var restored = System.Text.Json.JsonSerializer.Deserialize<CompetitorVentureOrder>(System.Text.Json.JsonSerializer.Serialize(order));
        Check(restored == order, "signed supplier and major round trip");
        var target = OsTargetFromBlueprint(model, board);
        string work = DriverResearchId(system.Id, 1, model);
        Check(OsProjects.TryStartDriver(owner, system.Id, 1, work, model, owner, OsDriverSource.HardwareMaker,
            70, 1, 120, target), "create existing driver work order");
        double paid = 0;
        bool Spend(OsWorkRequest request, double years) { paid += years * request.CostPerPersonYear; return true; }
        bool Advance(int month, double effort, bool funded) => OsProjects.AdvanceCompanyMonth(owner, month,
            _ => effort, (request, years) => funded && Spend(request, years), _ => false);
        Check(Advance(13, .5, false) && paid == 0 && !system.SupportsHardware(model, 1), "unfunded work does not progress");
        Check(Advance(14, .5, true) && paid == 60 && !system.SupportsHardware(model, 1), "half effort charged without commercial target");
        Check(!Advance(14, .5, true) && paid == 60, "same period cannot charge twice");
        Check(Advance(15, .5, true) && paid == 120 && system.SupportsHardware(model, 1) &&
            !system.SupportsHardwareTarget(target, 1), "paid effort creates an uncertified driver only");
        Check(OsProjects.OemAgreements.Count == 0 && system.InstallsByHardware.Count == 0, "adaptation appraisal did not sign or ship");
        GD.Print("HARDWARE_VENTURE_PREPARATION_QUOTE_PASS");
    }

    internal void ProbeHardwareEntryPreloadRoute()
    {
        const string buyer = "studio/probe-maker";
        const string model = "rival/probe-maker/3";
        const int admission = 10, firstSale = 15;
        GameMonth = admission;
        _calendar = new(0, 0, 1980);
        TechAvailability.InitializeNewCareer(1980);
        var board = new IndustryHardwareBlueprint { Form = IndustryDevice.Home, Architecture = 5, Memory = 16 };
        var target = OsTargetFromBlueprint(model, board);
        void Check(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); }
        HardwareEntryPreload Route(string region, string hardware = model, decimal cash = 1000, string owner = buyer) =>
            QuoteHardwareEntryPreload(board, owner, hardware, region, admission, firstSale, cash, 100);
        var system = new OsProduct { Id = "probe-entry-oem", CompanyId = ProductResearchCompany,
            Architecture = OsArchitecture.Monitor, License = new(OsLicensePolicy.OemLicense, 10) };
        var release = new OsVersion { Major = 1, ReleasedMonth = 0, Hardware = [target],
            CommercialOffer = FixF12OsOffer.FromLicense(system.License) };
        system.Versions.Add(release);
        OsProjects.Products.Add(system);
        Check(Route("NA") == null, "unpublished image rejected");
        Check(TechAvailability.PublishSystem(system.CompanyId, system.Id), "publish fixture OEM image");
        Check(Route("NA", model + "-other") == null, "another model has no compatible target");
        release.Hardware[0] = target with { RequiresCertifiedDriver = true };
        Check(Route("NA") == null, "exact target requires a certified driver");
        release.Hardware[0] = target;
        Check(Route("NA", cash: 9) == null, "underfunded OEM rejected");
        Check(Route("NA") is { Quote.UnitFee: 10 } && OsProjects.OemAgreements.Count == 0, "quote does not sign");
        OsProjects.OemAgreements.Add(new(system.Id, 1, model, buyer, 17, admission, firstSale + 1) {
            MarketKey = "NA/Console/system", SupplierId = ProductResearchCompany, CpuFamily = target.CpuFamily });
        var na = Route("NA");
        var eu = Route("EU");
        Check(na is { Quote.UnitFee: 17 } && eu is { Quote.UnitFee: 10 }, "market-specific OEM lock");
        Check(QuoteOsBatch(na.Quote, na.Market, firstSale, 3, na.Quote.UnitFee, out _, out _) == 51 &&
            QuoteOsBatch(eu.Quote, eu.Market, firstSale, 3, eu.Quote.UnitFee, out _, out _) == 30, "actual regional batch invoices");
        release.ScheduledSupportEndMonth = firstSale;
        Check(Route("NA") == null && Route("EU") == null, "recheck rejects support ending at delivery");
        var native = new OsProduct { Id = "probe-entry-native", CompanyId = buyer, Architecture = OsArchitecture.Monitor,
            License = new(OsLicensePolicy.FirstPartyPreinstall, 0) };
        native.Versions.Add(new() { Major = 1, ReleasedMonth = 0, Hardware = [target],
            CommercialOffer = FixF12OsOffer.FromLicense(native.License) });
        OsProjects.Products.Add(native);
        Check(TechAvailability.PublishSystem(buyer, native.Id), "publish fixture first-party image");
        Check(Route("NA", cash: 0) is { Quote.UnitFee: 0, Image.Channel: OsDistributionChannel.FirstPartyPreinstall } &&
            Route("NA", cash: 0, owner: "studio/probe-other") == null, "free only for lawful owner");
        Check(OsProjects.OemAgreements.Count == 1 && Industry.F24LicenseAccounts.Count == 0 &&
            Industry.F24RegionalPreloads.Count == 0 && system.InstallsByHardware.Count == 0, "appraisal has no commercial side effects");
        GD.Print("HARDWARE_ENTRY_PRELOAD_ROUTE_PASS NA=51 EU=30 paymentDuringAppraisal=0");
    }

    internal void ProbeHardwarePreloadBudget(bool baseline)
    {
        const string owner = "probe-hardware-maker";
        var os = new OsProduct { Id = "probe-hardware-system", CompanyId = owner, Architecture = OsArchitecture.Monitor };
        var board = new OsHardwareTarget("probe-home", OsHardwareKind.Console, 32, 1024 * 1024, true);
        var market = new PressureMarketKey("NA", "Console", "system");
        var firstParty = new OsChannelQuote(0, false, null, default, owner);
        var paidOem = new OsChannelQuote(10, false, null, default, ProductResearchCompany);
        var zeroOem = paidOem with { UnitFee = 0 };
        void Check(bool ok, string name) { if (!ok) throw new InvalidOperationException(name); }
        decimal? Quote(OsChannelQuote quote, OsDistributionChannel channel, decimal cash, double margin, OsHardwareTarget target = null) =>
            RivalShipmentPreloadInvoice(target ?? board, os, quote, channel, market, cash, margin);
        const OsDistributionChannel native = OsDistributionChannel.FirstPartyPreinstall;
        const OsDistributionChannel oem = OsDistributionChannel.Oem;
        TechAvailability.InitializeNewCareer(1980);
        Check(Quote(firstParty, native, 100, 50) is null, "unpublished system");
        Check(TechAvailability.PublishSystem(owner, os.Id), "publish fixture system");
        Check(Quote(firstParty, native, 100, 50) == 0, "first-party setup");
        decimal? zeroCash = Quote(firstParty, native, 0, 50);
        Check(baseline ? zeroCash is null : zeroCash == 0, "zero-cash first-party preload");
        Check(Quote(firstParty, native, 0, 50, board with { AddressBits = 1 }) is null, "incompatible hardware");
        Check(Quote(null, native, 0, 50) is null, "no approved channel");
        Check(Quote(zeroOem, oem, 100, 50) is null, "zero-fee OEM");
        Check(Quote(paidOem, oem, 0, 50) is null && Quote(paidOem, oem, 9, 50) is null, "unfunded OEM");
        Check(Quote(paidOem, oem, 10, 9) is null && Quote(paidOem, oem, 10, 10) == 10, "OEM margin and wallet boundaries");
        var state = new OsProjectState();
        os.License = new(OsLicensePolicy.OemLicense, 10);
        os.Versions.Add(new() { Major = 1, ReleasedMonth = 0, Hardware = [board],
            CommercialOffer = FixF12OsOffer.FromLicense(os.License) });
        state.Products.Add(os);
        int payments = 0;
        double wallet = 10;
        bool Pay(double amount)
        {
            payments++;
            if (amount > wallet) return false;
            wallet -= amount;
            return true;
        }
        Check(state.RecordInstallBatch(os.Id, 1, board.Id, 1, "probe-shipment", "probe-buyer", oem, 1, out double paid, Pay) &&
            paid == 10 && payments == 1 && wallet == 0, "funded installation debits once");
        var restored = System.Text.Json.JsonSerializer.Deserialize<OsProjectState>(System.Text.Json.JsonSerializer.Serialize(state));
        Check(restored != null && restored.FindProduct(os.Id).InstallsByHardware[board.Id] == 1, "install survives serialization");
        Check(!restored.RecordInstallBatch(os.Id, 1, board.Id, 1, "probe-shipment", "probe-buyer", oem, 1, out double repeated, Pay) &&
            repeated == 0 && payments == 1 && wallet == 0, "save/load duplicate bypasses payment");
        GD.Print("HARDWARE_PRELOAD_INSTALL_ROUNDTRIP_PASS paymentCalls=1 duplicateCharge=0");
        GD.Print($"HARDWARE_PRELOAD_BUDGET_PASS baseline={baseline} zeroCash={zeroCash?.ToString() ?? "rejected"}");
    }
}
#endif
