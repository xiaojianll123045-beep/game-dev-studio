#if DEBUG
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ReverseEngineeringUi : Node
{
    public override async void _Ready()
    {
        try {
            string lang = OS.GetEnvironment("REVERSE_UI_LANG");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = lang == "en" ? 1 : 0;
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            Loc.Init(); Loc.SetLang(GlobalSettings.Language);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.SetIndustryReplaySeed(198001);
            game.SetCareerOpening(1980, "NA", "2000000");
            game.Founder.HasCreated = game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 240 && game.Engines.Count == 0; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            for (int i = 0; i < 8; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var decline = game.FindChildren("DeclineTutorial", "Button", true, false).OfType<Button>().FirstOrDefault(b => b.IsVisibleInTree());
            decline?.EmitSignal(BaseButton.SignalName.Pressed);
            GlobalSettings.DisplayMode = 0;
            GlobalSettings.Resolution = 4;
            GlobalSettings.ApplyDisplay(GetTree().Root);
            for (int i = 0; i < 8; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.SetProcess(false);
            await game.CheckReverseEngineeringDesk();
            GD.Print("REVERSE_UI_PASS " + lang);
            GetTree().Quit();
        } catch (Exception ex) { GD.PushError(ex.ToString()); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    internal async Task CheckReverseEngineeringDesk()
    {
        static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
        async Task Frames(int count = 3) {
            for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        T Named<T>(string name) where T : Control => FindChildren(name, "", true, false).OfType<T>()
            .Last(n => n.IsVisibleInTree() && !n.IsQueuedForDeletion());
        void Click(string name) {
            var button = Named<Button>(name);
            Check(!button.Disabled, name + " disabled");
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
        string History() => string.Join("\n", Named<VBoxContainer>("PlayerReverseOrders").FindChildren("*", "Label", true, false).OfType<Label>().Select(l => l.Text));
        async Task Photo(string stage, Control target) {
            for (Node p = target; p != null; p = p.GetParent()) {
                if (p is ScrollContainer scroll) { scroll.EnsureControlVisible(target); break; }
            }
            await Frames(5);
            var probe = stage is "hardware" or "software" ? Named<Button>("OrderRivalTeardown") :
                stage == "restoration" ? Named<Button>("OrderRestoration") : (Control)Named<OptionButton>("RivalTeardownSamples");
            var point = probe.GetGlobalTransformWithCanvas() * (probe.Size / 2);
            var viewport = probe.GetViewport();
            viewport.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
            var hit = viewport.GuiGetHoveredControl();
            Check(hit == probe || hit != null && probe.IsAncestorOf(hit), $"{stage} obscured by {hit?.GetPath()}");
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            Check(image.SavePng(Path.Combine(OS.GetEnvironment("REVERSE_UI_OUT"), stage + ".png")) == Error.Ok, stage);
        }
        Check(HasStudioClock && Engines.Count > 0, "career initialization");
        const string hardwareName = "Meridian Electronics", softwareName = "North Coast Software", tech = "2d_v2";
        const int quarter = 4;
        GameMonth = 12;
        _res.Money = 2_000_000;
        foreach (string name in new[] { hardwareName, softwareName }) _competitor.Studios.Add(new AIStudio { Name = name, EmployeeCount = 5, Money = 120_000 });
        ShowIndustryDesk("rivals");
        var seller = new IndustryRivalFirm { Name = hardwareName, Type = "performance", Asset = "silicon" };
        MarketRivals.Firms.Add(seller);
        Population.Active.Add(new CompetitorLegalCompany { Id = 9001, Name = hardwareName, Tier = CompetitorTier.Full });
        IndexPopulationCompany(Population.Active.Last());
        Check(IndependentRival(seller), "independent hardware supplier");
        var board = new IndustryHardwareBlueprint { Medium = IndustryMedium.Disc };
        seller.ModelBlueprints.Add(quarter, board);
        seller.ShippedModels.Add(quarter, new(GameMonth, 100, board.Medium));
        string hw = RivalTechCompany(hardwareName), sw = RivalTechCompany(softwareName);
        RecordRivalOutput(WorldTechnology, board, hw, GameMonth, ProductReceiptId(hw, quarter));
        RecordSoftwareSample(sw, "release-a", new() { [tech] = 1 });
        var hardware = ListWorldTechTeardownSamples().First(q => q.SourceCompanyId == hw && q.TechId == "media.Disc");
        var software = ListWorldTechTeardownSamples().Single(q => q.SourceCompanyId == sw && q.TechId == tech);
        // An AI buyer's pending order must stay out of both the player's history and the player's availability checks.
        Industry.TeardownOrders.Add(hardware with { Buyer = sw });
        Click("OpenReverseEngineeringDesk");
        CloseManagementPanel(Named<DragPanel>("IndustryChronicle"));
        await Frames();
        var picker = Named<OptionButton>("RivalTeardownSamples");
        void Pick(WorldTechTeardownOrder q, string maker) {
            int index = Enumerable.Range(0, picker.ItemCount).Single(i => picker.GetItemText(i) == ReverseSampleName(q, _ => maker));
            picker.Select(index);
            picker.EmitSignal(OptionButton.SignalName.ItemSelected, (long)index);
            var detail = Named<Label>("RivalTeardownQuote").Text;
            Check(detail.Contains(ReverseDeskText("terms", q.Fee, q.DueMonth - q.OrderedMonth, TargetDate(q.DueMonth))) &&
                detail.Contains(ReverseDeskText(q.SourceKind == "hardware" ? "shipped" : "released", TargetDate(q.FirstShipment), q.Grade)), "sample terms " + detail);
        }
        Check(History().Contains(ReverseDeskText("no_orders")), "AI order exposed");
        Pick(hardware, hardwareName);
        await Photo("hardware", Named<Label>("RivalTeardownQuote"));
        Pick(software, softwareName);
        await Photo("software", Named<Label>("RivalTeardownQuote"));
        float cash = _res.Money;
        GameMonth++;
        Click("OrderRivalTeardown");
        Check(Industry.TeardownOrders.Count == 1 && cash == _res.Money, "stale teardown charged");
        software = ListWorldTechTeardownSamples().Single(q => q.SourceCompanyId == sw && q.TechId == tech);
        picker = Named<OptionButton>("RivalTeardownSamples");
        Pick(software, softwareName);
        Click("OrderRivalTeardown");
        Check(Industry.TeardownOrders.Last() == software && cash - _res.Money == software.Fee &&
            History().Contains(ReverseDeskText("in_lab", TargetDate(software.DueMonth), software.Grade)), "paid teardown");
        void Settle(int month) { GameMonth = month; MarketRivals.Quarter = RivalQuarter; SettleWorldTechReverseEngineering(); }
        Settle(software.DueMonth);
        await ToSignal(GetTree().CreateTimer(.7), SceneTreeTimer.SignalName.Timeout);
        var restore = QuoteWorldTechRestoration(tech);
        Check(restore != null && restore.FromGrade == software.Grade, "missing partial holding");
        string terms = Named<Label>("RestorationQuote").Text;
        Check(terms.Contains(ReverseDeskText("restore_grade", software.Grade)) && terms.Contains(ReverseDeskText("terms", restore.Fee,
            restore.DueMonth - restore.OrderedMonth, TargetDate(restore.DueMonth))), "restoration quote: " + terms);
        await Photo("restoration", Named<Button>("OrderRestoration"));
        cash = _res.Money;
        _res.Money = 0;
        await ToSignal(GetTree().CreateTimer(.7), SceneTreeTimer.SignalName.Timeout);
        Check(Named<Button>("OrderRestoration").Disabled, "insufficient funds");
        _res.Money = cash;
        await ToSignal(GetTree().CreateTimer(.7), SceneTreeTimer.SignalName.Timeout);
        GameMonth++;
        Click("OrderRestoration");
        Check(Industry.RestorationOrders.Count == 0 && _res.Money == cash, "stale restoration charged");
        restore = QuoteWorldTechRestoration(tech);
        Click("OrderRestoration");
        Check(Industry.RestorationOrders.Single() == restore && cash - _res.Money == restore.Fee &&
            History().Contains(ReverseDeskText("restoring", TargetDate(restore.DueMonth))), "paid restoration");
        await Photo("pending", Named<VBoxContainer>("PlayerReverseOrders"));
        Settle(restore.DueMonth);
        await ToSignal(GetTree().CreateTimer(.7), SceneTreeTimer.SignalName.Timeout);
        Check(WorldTechnology.UsableRestorationGrade(PlayerTechCompany, tech) == 1 && History().Contains(ReverseDeskText("acquired", TargetDate(software.DueMonth),
            software.Grade, 1d)) && History().Contains(ReverseDeskText("restored", TargetDate(restore.DueMonth))) &&
            !Named<VBoxContainer>("PlayerReverseOrders").GetParent().FindChildren("OrderRestoration", "Button", true, false).Any(), "restoration did not complete");
        await Photo("completed", Named<VBoxContainer>("PlayerReverseOrders"));
    }
}
#endif
