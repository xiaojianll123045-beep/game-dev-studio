#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class HouseholdHdCareer : Node
{
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    public override async void _Ready()
    {
        try
        {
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
            for (int n = 0; n < 180 && game.Engines.Count == 0; n++) await Frame();
            game.CheckHouseholdHdCareer();
            GetTree().CurrentScene = this;
            game.QueueFree();
            await Frame();
            GD.Print("HOUSEHOLD_HD_PASS");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("HOUSEHOLD_HD_FAIL " + error);
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void CheckHouseholdHdCareer()
    {
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            GD.Print("HD_CHECK " + name);
        }
        const string hd = "display.household_hd";
        var board = new IndustryHardwareBlueprint { Form = IndustryDevice.Home, Architecture = 4,
            Accelerator = IndustryAccelerator.Graphics, Process = 2, SpareGroups = 3, Price = 149, Bid = IndustryBid.Priority };
        void Opening(WorldTechState state, string id) => state.Record(new(id, null, WorldTechEvidenceKind.Snapshot,
            "opening_snapshot", 0, "opening/" + id));
        var world = WorldTechnology;
        foreach (string id in new[] { "hardware_design", "wide", "industry.wall.geometry" }) Opening(world, id);
        IndustryTech.ProcessMaturity = 64;
        Engineering.FoundryStarts[board.Process] = 100_000;
        GameMonth = 12;
        Crisis.DateDigits = 4;
        _res.Money = 5_000_000;
        Hardware.Draft = board;
        Hardware.DraftName = "Household display test console";
        string error = HardwareDesignError(board, HardwareQuote(board, 1, false), null);
        Check(CommissionHardware(), "Player commissions the model (design clearance '" + error + "')");
        var product = Hardware.Products.Single();
        GameMonth = product.LaunchMonth;
        TickIndustryHardware();
        Check(product.InTransit.Count > 0 && product.FirstSale == null && !world.IsAvailable(hd), "Paid order in transit keeps HD locked");
        GameMonth = product.InTransit.Min(l => l.DueMonth);
        ReceiveIndustryFactoryStock(product);
        Check(product.Inventory > 0 && product.PlayerUnits == 0 && !world.IsAvailable(hd), "Delivered inventory alone keeps HD locked");
        var undo = IndustryKernelMonthUndo.Begin(this);
        int stock = product.Inventory;
        try {
            TickIndustryHardware();
            var proof = world.FirstEvidence(hd);
            Check(product.FirstSale is { Players: > 0 } && proof is { CompanyId: PlayerTechCompany, Source: "shipped_product" } &&
                proof.Month == GameMonth && IndustryHdDisplayShare == .5, "Player retail settlement opens HD adoption in the shipment month");
            int units = product.FirstSale.Units;
            undo.Restore();
            Check(product.Inventory == stock && product.ShippedUnits == 0 && product.FirstSale == null && !world.IsAvailable(hd) &&
                IndustryHdDisplayShare == 0, "Month rollback restores inventory, retail receipts and adoption");
            TickIndustryHardware();
            TickIndustryHardware();
            Check(product.FirstSale?.Units == units && world.FirstEvidence(hd) == proof &&
                world.ToSave().Evidence.Count(r => r.TechId == hd) == 1, "Retry reproduces the same first shipment exactly once");
            undo.Restore();
        } finally { undo.Release(); }

        var studio = _competitor.Studios.First();
        var firm = FindRivalFirm(studio.Name) ?? new IndustryRivalFirm { Name = studio.Name };
        if (!MarketRivals.Firms.Contains(firm)) MarketRivals.Firms.Add(firm);
        firm.ModelQuarter = RivalQuarter;
        firm.Price = board.Price;
        firm.ModelBlueprints[firm.ModelQuarter] = board;
        var factory = FactoryBook(firm);
        var rivalProduct = new IndustryHardwareProduct { Id = firm.ModelQuarter + 1, Name = "Rival display test", Blueprint = board,
            Inventory = 8, InventoryUnitBom = 25, InventoryValue = 200 };
        factory.Models.Add(rivalProduct);
        string offer = "rival/" + IndustryReplay.StudioKey(firm.Name);
        var shelf = new RegionalShelf();
        shelf.Quotas[offer] = [new(new EmpireRegionMarket(), 8, "NA")];
        undo = IndustryKernelMonthUndo.Begin(this);
        try {
            CloseCompetitorRetail(firm, studio, shelf, offer, 8);
            string owner = RivalTechCompany(firm.Name);
            var proof = world.FirstEvidence(hd);
            var sale = rivalProduct.FirstSale;
            var shipment = firm.ShippedModels.GetValueOrDefault(firm.ModelQuarter);
            Check(sale is { Units: 8, Players: > 0 } && sale.Players == (int)Math.Floor(sale.Units * (1 - sale.Alpha)) &&
                shipment?.TotalShipped == 8 && shipment.Players == sale.Players && proof?.CompanyId == owner && proof.Month == GameMonth &&
                proof.EvidenceId == ProductReceiptId(owner, firm.ModelQuarter) && IndustryHdDisplayShare == .5,
                "Rival sell-through credits the actual maker, SKU and month");
            undo.Restore();
            Check(!firm.ShippedModels.ContainsKey(firm.ModelQuarter) && !world.IsAvailable(hd), "Rival rollback removes both shipment and discovery");
        } finally { undo.Release(); }

        var legacy = new IndustryCampaignData { Replay = new() };
        var archived = new IndustryRivalFirm { Name = "Archived maker" };
        legacy.Rivals.Firms.Add(archived);
        legacy.Replay.StudioKeys[archived.Name] = "archived-maker";
        legacy.Technology.FoundingWallCount = 3;
        var empty = JsonSerializer.SerializeToElement(new { });
        WorldTechState Read(WorldTechState saved = null) => ReadWorldTechnology(saved == null ? empty :
            JsonSerializer.SerializeToElement(new { worldTech = saved.ToSave() }), legacy, new SavedStudioClock(_calendar, 36, 0, 0));
        IndustryHardwareProduct Sold(int id, IndustryHardwareBlueprint model, int month) => new() { Id = id,
            Blueprint = model, ShippedUnits = 10, PlayerUnits = 8, FirstSale = new() { Month = month, Units = 10, Players = 8 } };
        legacy.Hardware.Products.AddRange([Sold(1, board with { Workstation = true }, 1),
            Sold(2, board with { Form = IndustryDevice.Handheld }, 2), Sold(3, new() { Form = IndustryDevice.Home }, 3),
            new() { Id = 4, Blueprint = board, Inventory = 10 }, Sold(5, board with { Form = IndustryDevice.Desktop }, 4)]);
        archived.ShippedModels[0] = new(5, 20);
        archived.ModelBlueprints[1] = board;
        archived.ShippedModels[2] = new(8, 12, IndustryMedium.Disc);
        archived.ModelBlueprints[2] = board;
        Check(!Read().IsAvailable(hd), "Pre-ledger migration excludes SD, workstation, handheld, invalid desktop, stock, unpaired and mismatched rival records");
        var installed = Sold(6, board, 26);
        legacy.Hardware.Products.Add(installed);
        archived.ShippedModels[3] = new(12, 4);
        archived.Manufacturing = new();
        archived.Manufacturing.Models.Add(new() { Id = 4, LaunchMonth = 9, Blueprint = board });
        var restored = Read();
        Check(archived.ModelBlueprints.TryGetValue(3, out var recovered) && recovered == board, "The surviving shipped factory mask restores the catalogue used by adoption");
        var earliest = restored.FirstEvidence(hd);
        Check(earliest is { CompanyId: "studio/archived-maker", Month: 12, Source: "shipped_product" } &&
            restored.ToSave().Evidence.Count(r => r.TechId == hd) == 1, "Pre-ledger migration restores the earliest confirmed model across owners");
        legacy.Hardware.Products.Reverse();
        Check(Read().Snapshot().SequenceEqual(restored.Snapshot()), "Pre-ledger projection is repeatable with the recovered factory mask");
        var repeat = Read(restored);
        Check(restored.Snapshot().SequenceEqual(repeat.Snapshot()), "Reload leaves the recovered ledger identical");

        var dated = new WorldTechState(WorldTechCatalog.PrerequisitesFor);
        Opening(dated, "wide");
        Opening(dated, "industry.wall.assembly");
        dated.Record(new("industry.wall.geometry", "studio/lab", WorldTechEvidenceKind.Actual, "ai_research", 20, "geometry/20"));
        Check(Read(dated).FirstEvidence(hd) is { CompanyId: PlayerTechCompany, Month: 26 },
            "Existing ledger skips the rival model shipped before its prerequisite and credits the later player sale");
        var preQualification = Sold(7, board, 11);
        preQualification.LastSale = new() { Month = 28, Units = 1, Players = 1 };
        legacy.Hardware.Products.Add(preQualification);
        installed.FirstSale.Players = 0;
        installed.ShippedUnits = 50;
        Check(!Read(dated).IsAvailable(hd), "Later lifetime installs cannot be backdated to an unconfirmed consumer sale");
        installed.LastSale = new() { Month = 33, Units = 4, Players = 2 };
        Check(Read(dated).FirstEvidence(hd) is { Month: 33 }, "A surviving dated consumer receipt establishes its own month");
        installed.ShippedUnits = 12;
        Check(Read(dated).FirstEvidence(hd) is { Month: 26 }, "Missing player split recovers when other shipments cannot account for all installs");
        installed.ShippedUnits = 50;
        installed.Blueprint = board with { Binning = true };
        installed.BinBook.At(33).Sold = 4;
        Check(!Read(dated).IsAvailable(hd), "Selling only SD cut-down units cannot credit the unsold HD flagship");
        installed.BinBook.At(33).Sold = 1;
        installed.BinBook.At(33).FlagSold = 3;
        Check(Read(dated).FirstEvidence(hd) is { Month: 33 }, "A confirmed flagship consumer sale qualifies in the same bin ledger");
        var desktop = board with { Form = IndustryDevice.Desktop, Kernel = HardwareEngineeringKernel.Balanced,
            Plugins = HardwareEngineeringPlugin.Timer | HardwareEngineeringPlugin.Preempt | HardwareEngineeringPlugin.Hal | HardwareEngineeringPlugin.Smp };
        foreach (var node in HardwareEngineeringBalance.Nodes.Value)
            if (desktop.Plugins.HasFlag(node.Flag)) Opening(dated, "os." + node.Id);
        legacy.Hardware.Products.Add(Sold(8, desktop, 21));
        Check(Read(dated).FirstEvidence(hd) is { CompanyId: PlayerTechCompany, Month: 21 }, "A qualified consumer desktop can establish the earliest shipment");
    }
}
#endif
