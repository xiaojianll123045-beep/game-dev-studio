#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class PhysicalNodeCareer : Node
{
    public override async void _Ready()
    {
        try {
            string output = OS.GetCmdlineUserArgs().Single();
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
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 180 && game.Engines.Count == 0; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.CheckPhysicalNodeCareer(output);
            GetTree().CurrentScene = this;
            game.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print("PHYSICAL_NODE_PASS");
            GetTree().Quit();
        } catch (Exception error) { GD.PrintErr("PHYSICAL_NODE_FAIL " + error); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    internal void CheckPhysicalNodeCareer(string output)
    {
        static void Check(bool condition, string reason) {
            if (!condition) throw new InvalidOperationException(reason);
        }
        int[] legacyNm = [350, 250, 130, 65, 28, 14, 7, 3];
        double[] legacyNre = [600000, 1000000, 2000000, 5000000, 15000000, 40000000, 120000000, 500000000];
        for (int i = 0; i < legacyNm.Length; i++) {
            var old = JsonSerializer.Deserialize<IndustryHardwareBlueprint>($"{{\"Process\":{i + 1},\"Asic\":true}}");
            Check(old.NodeNm == legacyNm[i] && old.PhysicalProcessGrade == i + 1 && IndustryHardwareDesign.MaskNre(old) == legacyNre[i] &&
                old.LearningKey == $"1/0/0/{i + 1}" && !JsonSerializer.Serialize(old).Contains("IntermediateMaskIndex"), "Legacy mask or save changed");
        }
        foreach (string bad in new[] {
            "{\"Process\":3,\"Asic\":true,\"IntermediateMaskIndex\":3}",
            "{\"Process\":4,\"IntermediateMaskIndex\":3}",
            "{\"Process\":8,\"Asic\":true,\"IntermediateMaskIndex\":99}" }) {
            bool rejected = false;
            try { JsonSerializer.Deserialize<IndustryHardwareBlueprint>(bad); } catch (JsonException) { rejected = true; }
            Check(rejected, "Invalid saved tier/mask combination accepted");
        }
        GD.Print("PHYSICAL_NODE_LEGACY 8 tier mappings, die grades, learning keys and original NREs verified");
        _tutorialMgr.SkipAll();
        Check(ModAPI.TryUnlockTech("industry.wall.address") && ModAPI.TryUnlockTech("asic"), "ASIC prerequisite fixture");
        // Supply the existing R&D/line capabilities and cash. All target masks, lots and receipts must be earned below.
        IndustryTech.ProcessMaturity = 100;
        Check(ModAPI.TryUnlockTech("industry.wall.assembly"), "Second engineering wall for the shared process lab");
        _res.Money = 1_000_000_000;
        (int Nm, int Tier, double Price, IndustryDevice Form)[] cases = [
            (90, 4, 3000000, IndustryDevice.Peripheral), (45, 5, 8000000, IndustryDevice.Coprocessor), (5, 8, 250000000, IndustryDevice.GraphicsCard)];
        bool HasNode(int nm) => WorldTechnology.IsAvailable($"process.{nm}nm");
        Check(HardwareLimits.Process == 8 && cases.All(c => !HasNode(c.Nm)), "No origin from available process tiers");
        foreach (var c in cases) {
            var board = Hardware.Draft = new() { Form = c.Form, Price = 89, Bid = IndustryBid.Priority };
            if (HardwareDateChoiceNeeded) {
                RecordDateStandard(FirmwareDateLine, 4, "Fixture");
                Check(HardwareDateDigits == 4, "Date standard");
            }
            Hardware.DraftName = $"Mask-{c.Nm}";
            var sheet = new VBoxContainer { Visible = false };
            AddChild(sheet);
            DrawHardwareDesign(sheet);
            var picker = sheet.FindChildren("*", "OptionButton", true, false).OfType<OptionButton>()
                .Single(p => Enumerable.Range(0,p.ItemCount).Any(i => p.GetItemText(i).Contains("90 nm")));
            int option = Enumerable.Range(0,picker.ItemCount).Single(i => picker.GetItemText(i).Contains($"· {c.Nm} nm"));
            Check(picker.IsItemDisabled(option), "Intermediate mask requires ASIC");
            var asic = sheet.FindChildren("*", "CheckButton", true, false).OfType<CheckButton>().Single(button => button.Text == HardwareText("asic"));
            asic.ButtonPressed = true;
            picker.GetPopup().EmitSignal(PopupMenu.SignalName.AboutToPopup);
            Check(!picker.IsItemDisabled(option), "ASIC option still disabled");
            picker.Select(option);
            picker.EmitSignal(OptionButton.SignalName.ItemSelected, option);
            Check(board.NodeNm == c.Nm && board.Process == c.Tier && board.ValidMask, "UI selected wrong node");
            sheet.Free();
            var lower = board with { Process = c.Tier - 1, IntermediateMaskIndex = null };
            var upper = board with { IntermediateMaskIndex = null };
            double area = HardwareEngineeringPhysics.Areas(board).Total;
            Check(area < HardwareEngineeringPhysics.Areas(lower).Total && area > HardwareEngineeringPhysics.Areas(upper).Total,
                "The selected node must change actual die geometry");
            double nre = HardwareQuote(board, 1, false).Nre;
            Check(nre == c.Price && !HasNode(c.Nm), "Wrong mask quote or premature unlock");
            float funded = _res.Money;
            _res.Money = 0;
            Check(!CommissionHardware() && !HasNode(c.Nm), "Unpaid tapeout started");
            _res.Money = funded;
            Check(CommissionHardware(), "Paid tapeout rejected: " + HardwareDesignError(board, HardwareQuote(board, 1, false), PreviousHardware(board)));
            var model = Hardware.Products.Last();
            Check(Math.Abs(funded - _res.Money - nre) < 64 && model.Blueprint.NodeNm == c.Nm && model.LaunchMonth > GameMonth && !HasNode(c.Nm), "Paid tapeout origin/price mismatch");
            model.StockTarget = 25;
            int revision = model.Blueprint.MaskRevision;
            Check(EngineeringDraft(upper).MaskRevision == revision + 1 && EngineeringDraft(board).MaskRevision == revision, "Mask reuse across different nodes");
            GD.Print($"PHYSICAL_NODE_COMMISSION {c.Nm}nm tier={c.Tier} product={model.Id} paid={nre} die={area:F4} launch={model.LaunchMonth}");
        }
        void Advance() {
            int prior = GameMonth;
            OnMonthEnd();
            Check(GameMonth == prior + 1 && Hardware.LastMonth == GameMonth, $"Hardware close failed at {prior}");
        }
        for (int i = 0; i < 60 && Hardware.Products.Any(p => p.ShippedUnits + p.Inventory == 0); i++) Advance();
        Check(Hardware.Lines.Count == 0 && Hardware.Products.All(p => p.ShippedUnits + p.Inventory > 0) && cases.All(c => !HasNode(c.Nm)), "Foundry-only receipt qualified an owned process or failed to arrive");
        GD.Print($"PHYSICAL_NODE_FOUNDRY month={GameMonth} external delivery verified for all three, no process origin");
        Check(BuyHardwareLine(), "Buy compatible internal line");
        foreach (var product in Hardware.Products) { product.StockTarget = 300; product.Overflow = false; }
        int[] due = new int[cases.Length];
        for (int i = 0; i < 50 && due.Any(m => m == 0); i++) {
            Advance();
            foreach (var model in Hardware.Products) {
                var lot = model.InTransit.FirstOrDefault(l => l.OwnLine && l.Units > 0);
                if (due[model.Id-1] == 0 && lot != null) {
                    due[model.Id-1] = lot.DueMonth;
                    Check(!HasNode(model.Blueprint.NodeNm) && lot.DueMonth > GameMonth, "In-transit lot gave evidence");
                }
            }
        }
        Check(due.All(m => m > 0), "Missing paid own-line lot");
        string pending = Path.Combine(output, "in-transit.json");
        Check(SaveGame(pending) && LoadGame(pending), "Reload paid lots");
        Check(Hardware.Products.All(p => p.Blueprint.NodeNm == cases[p.Id-1].Nm), "Wrong mask after reload");
        while (GameMonth <= due.Max()) Advance();
        foreach (var model in Hardware.Products) {
            string id = $"process.{model.Blueprint.NodeNm}nm";
            var row = WorldTechnology.FirstEvidence(id);
            Check(row is { Kind: WorldTechEvidenceKind.Actual, Source: "hardware_production" } && row.CompanyId == PlayerTechCompany &&
                row.Month == due[model.Id-1] && row.EvidenceId == $"hardware.production/{model.Id}" && WorldTechnology.HasAcquired(PlayerTechCompany,id), "Wrong production receipt for " + id);
            Check(!HasNode(legacyNm[model.Blueprint.Process-1]), "Default tier node also credited");
            GD.Print($"PHYSICAL_NODE_RECEIPT {id} company={row.CompanyId} month={row.Month} source={row.Source} id={row.EvidenceId}");
        }
        string final = Path.Combine(output, "qualified.json");
        var receipts = WorldTechnology.Snapshot().Where(r => r.TechId.StartsWith("process.")).ToArray();
        Check(SaveGame(final) && LoadGame(final), "Reload completed qualifications");
        Advance();
        Check(receipts.SequenceEqual(WorldTechnology.Snapshot().Where(r => r.TechId.StartsWith("process."))), "Duplicate or changed evidence after reload and next close");
        GD.Print("PHYSICAL_NODE_SAVE in-transit and completed career saves verified");
    }
}
#endif
