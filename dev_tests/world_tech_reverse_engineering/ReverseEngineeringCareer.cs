#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Godot;

public partial class ReverseEngineeringCareer : Node
{
    public override async void _Ready()
    {
        try {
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
            game.SetIndustryReplaySeed(seed);
            game.Founder.HasCreated = game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 180 && game.Engines.Count == 0; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            string output = OS.GetCmdlineUserArgs().Single();
            Directory.CreateDirectory(output);
            game.CheckReverseEngineeringCareer(output);
            GD.Print("REVERSE_ENGINEERING_CAREER_PASS");
            GetTree().Quit();
        } catch (Exception error) { GD.PrintErr("REVERSE_ENGINEERING_CAREER_FAIL " + error); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    internal void CheckReverseEngineeringCareer(string output)
    {
        const string chip = "risc", rivalSoftware = "memory_v1", playerSoftware = "2d_v2", playerHardware = "media.Disc";
        static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
        static void Equal(double a, double b, string message) => Require(Math.Abs(a - b) < Math.Max(1, Math.Abs(b)) * 1e-9, $"{message}: {a} vs {b}");
        void Learn(string tech, string company = null)
        {
            foreach (string prereq in WorldTechCatalog.PrerequisitesFor(tech))
                if (!WorldTechnology.IsAvailable(prereq)) WorldTechnology.Record(new(prereq, null, WorldTechEvidenceKind.Snapshot, "fixture", null, "fixture/" + prereq));
            WorldTechnology.Record(new(tech, company ?? PlayerTechCompany, WorldTechEvidenceKind.Actual, "fixture", GameMonth, "fixture/" + tech));
        }
        _tutorialMgr.SkipAll();
        _res.Money = 12_000_000;
        OnMonthEnd();
        var firm = MarketRivals.Firms.First(IndependentRival);
        string rival = RivalTechCompany(firm.Name);
        var board = new IndustryHardwareBlueprint { Form = IndustryDevice.Home, Risc = true, Price = 249 };
        Learn(chip, rival);
        // Seed a verifiable sample from the pre-coverage catalogue. Its sale predates the market journal.
        const int sampleQuarter = 0;
        firm.ModelBlueprints[sampleQuarter] = board;
        firm.ShippedModels[sampleQuarter] = new(0, 100, board.Medium) { ShippedUnits = 100 };
        RecordRivalOutput(WorldTechnology, board, rival, 0, ProductReceiptId(rival, sampleQuarter));
        var hardware = ListWorldTechTeardownSamples().Single(q => q.TechId == chip && q.SourceCompanyId == rival && q.ModelQuarter == sampleQuarter);
        Equal(hardware.Grade, .8, "hardware quote grade");
        var oldBuild = new IndustryHardwareProduct { Id = 1, Name = "Prior SKU", Blueprint = board with { }, LaunchMonth = GameMonth, Retired = true };
        Hardware.Products.Add(oldBuild);
        Hardware.Draft = board with { };
        double cash = _res.Money;
        Require(!OrderWorldTechReverseEngineering(hardware with { Fee = hardware.Fee - 1 }) && _res.Money == cash, "edited teardown quote refused");
        _victoryMgr.WagesDue = _res.Money - hardware.Fee + 1;
        Require(!OrderWorldTechReverseEngineering(hardware) && _res.Money == cash, "senior debts outrank teardown");
        _victoryMgr.WagesDue = 0;
        Require(OrderWorldTechReverseEngineering(hardware.SourceCompanyId, hardware.ModelQuarter, hardware.TechId) &&
            !OrderWorldTechReverseEngineering(hardware), "hardware compatibility entry paid exactly once");
        Equal(_res.Money, cash - hardware.Fee, "teardown debit");
        Require(_res.Cashbook.Count(e => e.Detail == PaymentId(hardware) && e.Amount == -hardware.Fee) == 1,
            "one player cashbook posting per teardown");
        Require(Industry.TeardownOrders.Remove(hardware), "remove order temporarily to exercise payment idempotency");
        Require(!OrderWorldTechReverseEngineering(hardware) && _res.Money == cash - hardware.Fee,
            "recorded payment prevents a second debit even before the order is visible");
        Industry.TeardownOrders.Add(hardware);

        Learn(rivalSoftware, rival);
        Learn(playerSoftware);
        var studio = RivalStudio(firm.Name);
        Learn(playerHardware);
        var sold = new IndustryHardwareProduct { Id = 2, Name = "Player hardware sample", LaunchMonth = GameMonth,
            Blueprint = new() { Medium = IndustryMedium.Disc }, Retired = true };
        Hardware.Products.Add(sold);
        Require(QuoteTeardown(rival, PlayerTechCompany, sold.Id, playerHardware, "hardware") == null, "unsold hardware cannot be ordered");
        sold.FirstSale = sold.LastSale = new IndustryHardwareSale { Month = GameMonth, Units = 10, Orders = 10 };
        sold.ShippedUnits = sold.FirstSale.Units;
        Require(QuoteTeardown(rival, PlayerTechCompany, sold.Id, playerHardware, "hardware") == null, "sale without a technology receipt cannot be ordered");
        RecordPlayerFirstHardwareShipmentEvidence(WorldTechnology, sold, GameMonth);
        RecordIndustryArchiveHardware(sold, null);
        var soldArchive = Industry.Archive.Devices[sold.Id];
        Industry.Archive.Devices[sold.Id] = soldArchive with { Units = 9 };
        Require(QuoteTeardown(rival, PlayerTechCompany, sold.Id, playerHardware, "hardware") == null, "mismatched archive cannot be ordered");
        Industry.Archive.Devices[sold.Id] = soldArchive;

        var planned = new AIStudio.AIGameRelease { Name = "AI software sample", Genre = GameGenre.SIM, Theme = GameTheme.Modern,
            Score = 70, EngineSlot = -1, ReleaseMonth = GameMonth + 1, WorkSerial = ++studio.LastWorkSerial };
        SignRivalSoftwareImplementation(studio, ref planned);
        _competitor.UpcomingReleases.Add((studio, planned, 1));
        LegacyProductionContracts.Add(CompetitorAI.GetRivalWorkId(studio, planned));
        var game = _devMgr.CreateProject("Player software sample", GameGenre.SIM, GameTheme.Modern, Platform.PC, 8, MarketingStrategy.LowKey, 0, .15f);
        Require(game != null && Industry.ProjectSoftwareImplementations.TryGetValue(game.DesktopId, out var implementation) &&
            implementation.GetValueOrDefault(playerSoftware) == 1, "player project signs software technology");
        Require(!Industry.SoftwareSamples.Any(s => s.CompanyId == PlayerTechCompany && s.Technologies.ContainsKey(playerSoftware)),
            "unreleased software cannot be ordered");
        game.Phase = DevPhase.ReadyToRelease;
        game.DevProgress = 1;
        game.Playtest = new(PlaytestChoice.Keep, PlaytestFocus.Gameplay, 0, GameMonth);
        Require(_devMgr.TryLaunchProject(game) == null && game.IsReleased, "player software release");
        OnMonthEnd();
        Require(studio.Releases.Any(r => r.Name == planned.Name), "AI software release through scheduled close");
        var software = ListWorldTechTeardownSamples().Single(q => q.SourceKind == "software" && q.SourceCompanyId == rival && q.TechId == rivalSoftware);
        Equal(software.Grade, .8, "software quote grade");
        cash = _res.Money;
        Require(OrderWorldTechReverseEngineering(software) && !OrderWorldTechReverseEngineering(software), "player paid for AI software once");
        Equal(_res.Money, cash - software.Fee, "player software debit");

        var aiSoftware = QuoteSoftwareTeardowns(rival).Single(q => q.SourceCompanyId == PlayerTechCompany && q.TechId == playerSoftware);
        var aiHardware = QuoteTeardown(rival, PlayerTechCompany, sold.Id, playerHardware, "hardware");
        Require(aiHardware != null && aiHardware.Fee == hardware.Fee && aiSoftware.Fee == software.Fee,
            "AI and player use the same fees");
        Equal(aiHardware.Grade, hardware.Grade, "AI and player hardware grade");
        Equal(aiSoftware.Grade, software.Grade, "AI and player software grade");
        studio.PostCash(1_000_000, StudioCashKind.Grant, "fixture.reverse_engineering", exact: 1_000_000);
        var aiCash = studio.Wallet;
        cash = _res.Money;
        Require(!OrderWorldTechReverseEngineering(aiSoftware) && !CommitTeardown(aiSoftware, null) &&
            studio.Wallet == aiCash && _res.Money == cash, "AI order cannot debit the player");
        studio.Payroll ??= new();
        var rentDue = studio.Payroll.RentBalance;
        studio.Payroll.RentBalance = studio.Wallet.Available;
        Require(!CommitTeardown(aiSoftware, studio) && studio.Wallet == aiCash, "AI senior rent outranks teardown");
        studio.Payroll.RentBalance = rentDue;
        void Advance(int month)
        {
            while (GameMonth < month) {
                int previous = GameMonth;
                OnMonthEnd();
                Require(GameMonth > previous, "career clock could not reach the due month");
            }
        }

        int closedQuarter = RivalQuarter;
        Require(MarketRivals.Quarter == closedQuarter && Industry.LastRivalReverseEngineeringQuarter == closedQuarter,
            "the sample appeared after the current quarter was planned");
        Require(!Industry.TeardownOrders.Any(o => o.CompanyId == rival && o.TechId == playerSoftware),
            "a release in a closed quarter does not re-run planning");
        int nextQuarterMonth = GameMonth + 1;
        Advance(nextQuarterMonth);
        Require(RivalQuarter == closedQuarter + 1 && MarketRivals.Quarter == RivalQuarter &&
            Industry.LastRivalReverseEngineeringQuarter == RivalQuarter, "the career close reached the next planning quarter");
        var plannedSoftware = Industry.TeardownOrders.SingleOrDefault(o => o.CompanyId == rival && o.SourceCompanyId == PlayerTechCompany &&
            o.TechId == playerSoftware && o.SourceKind == "software");
        Require(plannedSoftware != null && plannedSoftware.OrderedMonth == nextQuarterMonth &&
            plannedSoftware.ModelQuarter == aiSoftware.ModelQuarter && plannedSoftware.Grade == aiSoftware.Grade && plannedSoftware.Fee == aiSoftware.Fee,
            "AI planner buys player software at the next quarter close");
        aiSoftware = plannedSoftware;
        var cashBook = studio.CashCompany?.CashBook;
        Require(cashBook != null && cashBook.Vouchers.Count(v => v.Month == aiSoftware.OrderedMonth &&
            v.Kind == StudioCashKind.Expense && v.Source == PaymentId(aiSoftware) && v.ExactAmount == -(decimal)aiSoftware.Fee) == 1 &&
            cashBook.ReplayWallet() == studio.Wallet && !_res.Cashbook.Any(e => e.Detail == PaymentId(aiSoftware)),
            "quarter close debits the AI wallet once for software");
        GD.Print($"REVERSE_ENGINEERING_AI_PLAN quarter={RivalQuarter} month={GameMonth} technology={playerSoftware} fee={aiSoftware.Fee} grade={aiSoftware.Grade:P0}");

        aiCash = studio.Wallet;
        cash = _res.Money;
        Require(!CommitTeardown(aiSoftware, studio), "AI software cannot be ordered twice");
        Require(!CommitTeardown(aiHardware, studio), "AI hardware quote from the previous month cannot be used");
        aiHardware = QuoteTeardown(rival, PlayerTechCompany, sold.Id, playerHardware, "hardware");
        Require(aiHardware != null && CommitTeardown(aiHardware, studio) && !CommitTeardown(aiHardware, studio), "AI hardware paid exactly once");
        Require(aiCash.ChangeFrom(studio.Wallet) == (decimal)aiHardware.Fee && _res.Money == cash,
            "AI hardware debit came only from its wallet");
        int payments = Industry.ReverseEngineeringPayments.Count;
        PlanRivalReverseEngineering();
        Require(Industry.ReverseEngineeringPayments.Count == payments && Industry.LastRivalReverseEngineeringQuarter == RivalQuarter,
            "AI quarter planning is idempotent");
        Advance(new[] { hardware.DueMonth, software.DueMonth, aiSoftware.DueMonth, aiHardware.DueMonth }.Max());
        Equal(WorldTechnology.UsableRestorationGrade(PlayerTechCompany, chip), .8, "settled hardware grade");
        Equal(WorldTechnology.UsableRestorationGrade(PlayerTechCompany, rivalSoftware), .8, "settled AI sample with player buyer");
        foreach (var order in new[] { aiHardware, aiSoftware }) {
            var settledOrder = Industry.TeardownOrders.Single(o => o.CompanyId == rival && o.TechId == order.TechId);
            Require(settledOrder.CompletedMonth >= settledOrder.DueMonth, "AI order completed on or after due month");
            Equal(WorldTechnology.Receipt(order.TechId, TeardownReceiptId(order)).RestorationGrade ?? 0, order.Grade, "AI settled grading");
            Equal(WorldTechnology.UsableRestorationGrade(PlayerTechCompany, order.TechId), 1, "player source unchanged");
        }
        var settlements = WorldTechnology.Snapshot().Count(r => r.Source is TeardownSource or RestorationSource);
        cash = _res.Money;
        aiCash = studio.Wallet;
        SettleWorldTechReverseEngineering();
        Require(WorldTechnology.Snapshot().Count(r => r.Source is TeardownSource or RestorationSource) == settlements &&
            _res.Money == cash && studio.Wallet == aiCash, "repeated month settlement neither pays nor records twice");

        Hardware.Draft = board with { };
        if (HardwareDateChoiceNeeded) {
            RecordDateStandard(FirmwareDateLine, 4, "Reverse engineering fixture");
            Require(HardwareDateDigits == 4, "select firmware date standard before commissioning");
            GD.Print($"REVERSE_ENGINEERING_FIRMWARE month={GameMonth} digits={HardwareDateDigits}");
        }
        var reduced = HardwareQuote(Hardware.Draft, HardwareEfficiency(Hardware.Draft), HardwareCross(PreviousHardware(Hardware.Draft), Hardware.Draft));
        Hardware.DraftName = "Reduced SKU";
        Require(CommissionHardware(), $"commission reduced hardware: dateChoice={HardwareDateChoiceNeeded}, " +
            $"designError={HardwareDesignError(Hardware.Draft, reduced, PreviousHardware(Hardware.Draft))}, nre={reduced.Nre}, wallet={_res.Money}");
        var partialSku = Hardware.Products.Last();
        Equal(partialSku.TechRestorationGrade ?? 0, .8, "commissioned grade");
        var restore = QuoteWorldTechRestoration(chip);
        Require(restore != null && restore.DueMonth - restore.OrderedMonth == 6 && restore.Fee == 1400, "quoted restoration terms");
        cash = _res.Money;
        Require(!OrderWorldTechRestoration(restore with { DueMonth = restore.DueMonth - 1 }) && OrderWorldTechRestoration(restore) &&
            !OrderWorldTechRestoration(restore), "restoration ordered exactly once");
        Equal(_res.Money, cash - restore.Fee, "restoration debit");
        Equal(WorldTechnology.UsableRestorationGrade(PlayerTechCompany, chip), .8, "no instant restoration");
        string pending = Path.Combine(output, "pending.json");
        Require(SaveGame(pending), "save paid orders and assets");
        using var savedSlot = SaveFileIO.Read(pending);
        var legacySave = JsonObject.Create(savedSlot.RootElement);
        var legacyCampaign = legacySave["industryCampaign"].AsObject();
        Require(legacyCampaign.Remove(nameof(IndustryCampaignData.ReverseEngineeringPayments)), "payment book exists in new save");
        legacyCampaign.Remove(nameof(IndustryCampaignData.LastRivalReverseEngineeringQuarter));
        var legacyReceipt = legacySave["worldTech"]["evidence"].AsArray().Single(row =>
            row["techId"].GetValue<string>() == chip && row["evidenceId"].GetValue<string>() == TeardownReceiptId(hardware)).AsObject();
        Require(legacyReceipt.Remove("restorationGrade"), "create old full-grade reverse-engineering receipt");
        string legacySlot = Path.Combine(output, "legacy-paid-orders.json");
        File.WriteAllText(legacySlot, legacySave.ToJsonString());
        var invalidSave = JsonObject.Create(savedSlot.RootElement);
        invalidSave["industryCampaign"][nameof(IndustryCampaignData.ReverseEngineeringPayments)][PaymentId(restore)]["Fee"] = restore.Fee - 1;
        string invalidSlot = Path.Combine(output, "invalid-payment.json");
        File.WriteAllText(invalidSlot, invalidSave.ToJsonString());
        cash = _res.Money;
        Require(!LoadGame(invalidSlot) && _res.Money == cash, "mismatched payment rejected without changing the live wallet");
        Require(LoadGame(legacySlot), "load old book with paid pending and settled orders");
        Equal(_res.Money, cash, "migration posts no cash");
        Require(Industry.LastRivalReverseEngineeringQuarter == MarketRivals.Quarter, "previously closed planning quarter migrates");
        Equal(WorldTechnology.UsableRestorationGrade(PlayerTechCompany, chip), .8, "legacy completed order migrates its grade");
        Require(Industry.RestorationOrders.Single(o => o.CompanyId == PlayerTechCompany && o.TechId == chip).CompletedMonth == null &&
            HasReverseEngineeringPayment(PaymentId(restore), PlayerTechCompany, restore.OrderedMonth, restore.Fee) &&
            !OrderWorldTechRestoration(restore) && _res.Money == cash, "legacy pending order stays paid and pending");
        Require(SaveGame(pending) && LoadGame(pending) && _res.Money == cash, "migrated payments round-trip without debit");
        Advance(restore.DueMonth);
        Equal(WorldTechnology.UsableRestorationGrade(PlayerTechCompany, chip), 1, "settled restoration grade");
        Hardware.Draft = board with { };
        var full = HardwareQuote(Hardware.Draft, 1, false);
        var archived = Hardware.Products.Single(p => p.Id == partialSku.Id);
        var archivedQuote = HardwareQuote(archived.Blueprint, 1, false);
        Equal(archivedQuote.Performance / full.Performance, .8, "real production performance");
        Equal(archivedQuote.Watts * .8, full.Watts, "real production watts");
        Equal(archivedQuote.Yield / full.Yield, .8, "real wafer yield");
        Equal(archivedQuote.Foundry.GoodPerWafer / full.Foundry.GoodPerWafer, .8, "foundry good dies");
        var legacy = Hardware.Products.Single(p => p.Id == oldBuild.Id);
        Require(legacy.TechRestorationGrade == null, "pre-existing model kept its legacy spec");
        Equal(HardwareQuote(legacy.Blueprint, 1, false).Performance, full.Performance, "pre-existing model performance preserved");
        Hardware.DraftName = "Restored SKU";
        Require(CommissionHardware(), "commission restored hardware");
        Equal(Hardware.Products.Last().TechRestorationGrade ?? 0, 1, "new SKU certified at full grade");
        string settled = Path.Combine(output, "settled.json");
        Require(SaveGame(settled) && LoadGame(settled), "restored assets and receipts survive reload");
        GD.Print($"REVERSE_ENGINEERING_RESULTS performance={archivedQuote.Performance:F6}/{full.Performance:F6} yield={archivedQuote.Yield:F8}/{full.Yield:F8} watts={archivedQuote.Watts:F6}/{full.Watts:F6} fee={restore.Fee} months=6");
    }
}
#endif
