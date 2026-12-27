#if DEBUG
using Godot;
using System;
using System.Linq;

public partial class EcoLangLive : Node
{
    public override async void _Ready()
    {
        try
        {
            if (!SteamManager.QaIsolationActive || SteamManager.Initialized || DisplayServer.GetName() != "headless") throw new Exception("Isolation");
            GlobalSettings.EnsureLoaded(); GlobalSettings.Language = 1; Loc.Init();
            GlobalSettings.NewGame = true; GlobalSettings.LoadGame = false; GlobalSettings.SaveSlot = 1;
            GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless(); game.SetIndustryReplaySeed(701); game.Founder.HasCreated = true; game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game); GetTree().CurrentScene = game;
            for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.SetProcess(false);
            GD.Print($"LANG build={typeof(EcoLangLive).Assembly.ManifestModule.ModuleVersionId} seed=701");
            game.RunTranslationFixture();
            GD.Print("LANG PASS"); GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr("LANG FAIL " + e); GetTree().Quit(2); }
    }
}

public partial class GameManager
{
    internal void RunTranslationFixture()
    {
        static void Check(bool ok, string label) { if (!ok) throw new Exception(label); }
        _devMgr.CompletedProjects.Add(new() { IsReleased = true, Name = "Fixture predecessor" });
        _res.Money = 100000;
        GameProject Title(string name, float scale)
        {
            var p = new GameProject { Name = name, Genre = GameGenre.RPG, Scale = scale, Platform = Platform.PC,
                Phase = DevPhase.Developing, EstimatedMonths = 12, SuggestedPrice = 12 };
            _devMgr.Projects.Add(p); return p;
        }
        var t = Title("Translation", 1);
        string region = RegionalMarket.Regions.First(r => !CanAdapt(t, "0", r, GameMonth));
        string code = GameLocalizationLanguages(region).First();
        var worker = new Employee { Name = "Interpreter" };
        worker.Hr.Career = CareerExperience.Empty with { OriginRegion = region, History = [new("HQ", HomeRegion, 0)] };
        var team = new Team { Members = [worker], Name = "Translations" };
        _teamMgr.Teams.Add(team); _empMgr.Employees.Add(worker);
        var scope = new GameLocalizationScope(region, code) { Owner = new TranslationOwner(team.DesktopId) };
        Check(SaveTranslationOwner(code, scope.Owner) && !CanAdapt(t, "0", region, GameMonth), "assignment");
        var own = PreviewGameLocalization(t, scope with { Qa = false });
        var proof = PreviewGameLocalization(t, scope);
        var mixed = PreviewGameLocalization(t, scope with { OutsourceOverflow = true });
        var outside = PreviewGameLocalization(t, scope with { Owner = null });
        foreach (var q in new[] { own, proof, mixed, outside })
        {
            GD.Print($"LANG quote {region}/{code} qa={q.QaHours} staff={q.StaffHours} external={q.OutsourcedWords} fee={q.Fee} allocation={q.StaffCost} due={q.Scheduled}");
            Check(q.CanOrder, q.DisabledReason);
        }
        Check(own.Fee == 0 && proof.Fee < mixed.Fee && mixed.Fee < outside.Fee && mixed.StaffHours > 0, "quotes");
        CommissionOrder Sign(GameProject p, GameLocalizationQuote q)
        {
            float before = _res.Money;
            Check(OrderGameLocalization(p, q), "sign " + p.Name + q.DisabledReason);
            Check(!OrderGameLocalization(p, q) && before - _res.Money == q.Fee, "single charge");
            GD.Print($"LANG debit {p.Name} {before - _res.Money}");
            return p.Commissions.Single();
        }
        var split = EcoLanguageOffers("language").Single(o => o.Name == "overflow" && o.Language == code && o.Detail == t.Name);
        Check(split.Purchase == 7650 && split.Rework == 3240 && split.Purchase + split.Rework == split.Upfront &&
            split.Upfront == mixed.Fee && split.Payroll == mixed.StaffCost, "mixed cost split");
        float initial = _res.Money;
        var first = Sign(t, mixed);
        Check(initial - _res.Money == split.Upfront && !split.Execute(), "mixed debit and duplicate rejection");
        Check(initial - _res.Money == split.Upfront, "no duplicate debit");
        GD.Print($"LANG split purchase={split.Purchase} qa={split.Rework} debit={initial - _res.Money} payroll={split.Payroll}");
        var secondTitle = Title("Second", .2f);
        var second = Sign(secondTitle, PreviewGameLocalization(secondTitle, scope with { Qa = false }));
        var third = Title("Vendor", 1);
        var vendor = Sign(third, PreviewGameLocalization(third, scope with { Owner = null }));
        double Units()
        {
            var offer = new RegionalMarketOffer("translated", 1, 12, 12, 1, 85, 85, 85, 0)
            { Reach = CanAdapt(t, "0", region, GameMonth) ? 1 : 0, Conversion = LocalizedGameConversion(t, "0", region) };
            var rival = offer with { Id = "control", Reach = 1, Conversion = 1 };
            return RegionalMarket.SettleGame(region, 2000, 1, MarketBuyer.CorePlayer, 10000, [offer, rival], null, offer.Id)
                .Orders.TryGetValue(offer.Id, out var row) ? row.PaidUnits : 0;
        }
        double start = Units(); Check(start == 0, "pending reach");
        GameMonth++; worker.PersonalLeaveWorkdays = 20;
        EcoAllocateTranslationHours(20); SettleCommissionOrders();
        Check(!first.Delivered && EcoTranslationHours(worker) == 0 && Units() == 0, "absent");
        GD.Print("LANG full leave=20 hours=0 paid=0");
        worker.PersonalLeaveWorkdays = 0;
        for (int m = 0; m < 8 && (!second.Delivered || !first.Delivered || !vendor.Delivered); m++)
        {
            GameMonth++;
            int completed = first.Localization.CompletedHours + second.Localization.CompletedHours;
            float before = team.ProductionAttendance(worker, 20);
            EcoAllocateTranslationHours(20); EcoAllocateTranslationHours(20);
            int used = first.Localization.CompletedHours + second.Localization.CompletedHours - completed;
            float after = team.ProductionAttendance(worker, 20);
            Check(used <= 40 && used == EcoTranslationHours(worker) && Math.Abs((before - after) * 160 - used) < .001, "attendance");
            SettleCommissionOrders();
            GD.Print($"LANG M{GameMonth} used={used} main={before}->{after} h1={first.Localization.CompletedHours} h2={second.Localization.CompletedHours} delivered={first.Delivered} paid={Units()}");
        }
        Check(first.Delivered && second.Delivered && vendor.Delivered && Units() > 0, "delivery");
        double paid = Units(); int receipt = first.Received;
        SettleCommissionOrders(); t.Commissions.Add(first with { });
        Check(first.Received == receipt && Units() == paid, "repeat");
        GD.Print($"LANG delivered M{receipt} paid={start}->{paid} repeat={Units()} conversion={LocalizedGameConversion(t, "0", region)}");
    }
}
#endif
