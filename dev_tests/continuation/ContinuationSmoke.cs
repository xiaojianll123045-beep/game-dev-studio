#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using Godot;

public partial class ContinuationSmoke : Node
{
    public override async void _Ready()
    {
        try
        {
            GlobalSettings.TutorialCompleted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gm.Paused = true;
            var dev = Services.GameDevManager;
            var res = gm.ResMgr;
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var build = typeof(GameManager).GetMethod("BuildSaveJson", flags);
            var load = typeof(GameManager).GetMethod("LoadGame", flags, new[] {typeof(string)});
            var loanPhase = typeof(GameManager).GetMethod("MonthEndPhase_LoanProcessing", flags);
            var failures = new List<string>();
            int cases = 0;
            void Check(bool ok, string msg) { cases++; if (!ok) failures.Add(msg); }
            void Load(JsonObject json) {
                const string slot = "user://qa-continuation.json";
                using (var file = FileAccess.Open(slot, FileAccess.ModeFlags.Write)) file.StoreString(json.ToJsonString());
                load.Invoke(gm, new object[]{slot});
            }
            GameProject NewProject(string name) => dev.CreateProject(false, name, GameGenre.RPG, GameTheme.Modern,
                Platform.Console, 8, MarketingStrategy.LowKey, 0);
            var live = NewProject("first release");
            live.IsReleased = true; live.Phase = DevPhase.Released; live.Sales = 10_000; live.SuggestedPrice = 35;
            live.TotalLifetimeSales = 320_000; live.MonthsOnMarket = 1; live.Revenue = 37_440;
            live.MonthlySalesHistory.Add(live.Revenue); dev.CompletedProjects.Add(live);
            var active = NewProject("second project");
            active.BaseQualityScore = 63; active.BaseProgramScore = 71; active.BaseArtScore = 55;
            active.DesignProfile = new[]{0.4f,0.1f,0.2f,0.25f,0.05f}; active.EquippedComponents.Add("demo-component");
            active.DevelopmentCost = 123456; active.TechDebt = 11; active.PolishMonths = 4; active.HasTriggeredMidDevDecision = true;
            live.MarketingExtensionMonths = 11;
            gm.BuyDevKitNext();
            var nextConsole = typeof(GameManager).GetMethod("CheckConsoleLifecycle", flags);
            var cycleMonths = typeof(GameManager).GetField("_monthsUntilNextConsole", flags);
            cycleMonths.SetValue(gm, 2);
            gm.MonthProgress = 0.73f;
            dev.IsListed = dev.IsPublisher = true; dev.IPOProceeds = 3000000; dev.PriceHistory.Add((5,113f));
            dev.AvailableDeals.Add(new(){GameName="deal-a", MonthsRemaining=3});
            dev.PublishedProjects.Add(new(){GameName="signed", IsPublished=true, MarketingCost=6000});
            dev.MonthlyProfitLog.Add((5,50000,6000)); dev.MonthlyRevenueLog.Add((5,live.Name,37440));
            dev.TotalRevenue = 37440; res.TotalRevenue = 38440; res.MonthlyIncome = 949; res.MonthlyExpense = 721;
            res.HasLegalInsurance = true; res.InsuranceExpiryMonth = 14; res.MonthlyMarketingBudget = 1250;
            res.MonthlyCapitalInflow = 345; res.MonthlyCapitalOutflow = 123; res.MonthlyLedgerClosed = true;
            var savedTransactions = res.Cashbook.ToArray();
            Check(savedTransactions.Any(entry => entry.Category == "dev_kit" && entry.Amount < 0), "dev kit purchase was not recorded");
            var save = JsonNode.Parse((string)build.Invoke(gm,null)).AsObject();
            res.RestoreCashbook(null);
            dev.IsListed = dev.IsPublisher = false; dev.IPOProceeds = 0; dev.PriceHistory.Clear(); dev.AvailableDeals.Clear();
            dev.PublishedProjects.Clear(); dev.MonthlyProfitLog.Clear(); dev.MonthlyRevenueLog.Clear(); dev.TotalRevenue = 0;
            res.MonthlyExpense = res.MonthlyIncome = res.TotalRevenue = res.MonthlyMarketingBudget = 0; res.HasLegalInsurance = false;
            res.MonthlyLedgerClosed = false; res.MonthlyCapitalInflow = res.MonthlyCapitalOutflow = 0;
            gm.MonthProgress = 0;
            nextConsole.Invoke(gm,null); nextConsole.Invoke(gm,null);
            Load(save);
            Check(res.Cashbook.SequenceEqual(savedTransactions), "itemized cashbook survived save and load");
            float beforeKit = res.Money;
            Check(gm.CurrentConsoleGen == 1 && gm.BuyDevKitNext() && res.Money == beforeKit, "purchased console kit remains paid");
            nextConsole.Invoke(gm,null); nextConsole.Invoke(gm,null);
            Check(gm.CurrentConsoleGen == 2 && gm.HasDevKitForPlatform(Platform.Console), "saved console transition");
            active = dev.Projects.Single(p => p.Name == active.Name); live = dev.Projects.Single(p => p.Name == live.Name);
            Check(live.TotalLifetimeSales == 320000 && live.MonthlySalesHistory.SequenceEqual(new[]{37440f}), "release forecast and history");
            Check(active.BaseQualityScore == 63 && active.BaseProgramScore == 71 && active.BaseArtScore == 55, "production score");
            Check(active.DesignProfile[0] == .4f && active.EquippedComponents.Contains("demo-component"), "design and components");
            Check(active.DevelopmentCost == 123456 && active.TechDebt == 11 && active.PolishMonths == 4 && active.HasTriggeredMidDevDecision, "cost, debt and decisions");
            Check(gm.MonthProgress == .73f, "calendar fraction");
            Check(dev.IsListed && dev.IPOProceeds == 3000000 && dev.PriceHistory.LastOrDefault() == (5,113f), "IPO and price history");
            Check(dev.IsPublisher && dev.AvailableDeals.LastOrDefault()?.MonthsRemaining == 3 && dev.PublishedProjects.LastOrDefault()?.MarketingCost == 6000, "publishing contracts");
            Check(dev.MonthlyProfitLog.Contains((5,50000,6000)) && dev.MonthlyRevenueLog.Contains((5,live.Name,37440)) && dev.TotalRevenue == 37440, "company reports");
            Check(res.TotalRevenue == 38440 && res.MonthlyIncome == 949 && res.MonthlyExpense == 721 && res.HasLegalInsurance && res.MonthlyMarketingBudget == 1250, "current ledger");
            Check(res.MonthlyLedgerClosed && res.MonthlyCapitalInflow == 345 && res.MonthlyCapitalOutflow == 123, "closing ledger and financing survive a load");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gm.GameMonth++; dev.ProcessMonthlySales(); Check(live.Revenue > 39000 && live.MonthlySalesHistory.Count == 2, "sales after resuming");
            live.IsLongTail = true; live.MonthsOnMarket = 36; gm.GameMonth++; dev.ProcessMonthlySales(); Check(live.MonthsOnMarket == 37, "extended sales window");
            live.MonthsOnMarket = 48; dev.ProcessMonthlySales(); Check(live.MonthsOnMarket == 48, "extended sales end");
            live.MonthsOnMarket = 9; live.ApplyOngoingMarketing(); live.ApplyOngoingMarketing();
            Check(live.MarketingExtensionMonths == 12 && live.MonthsOnMarket == 8, "marketing cap survives load");
            live.PriceModel = PriceModel.Free; live.MonthsOnMarket = 29; gm.GameMonth++; dev.ProcessMonthlySales();
            Check(live.MonthsOnMarket == 30 && live.SalesLifetimeMonths == 30, "free mod kit sales window");
            live.ApplyOngoingMarketing(); dev.ProcessMonthlySales(); Check(live.MonthsOnMarket == 30, "expired free title");
            var legacy = save.DeepClone().AsObject(); legacy.Remove("studioFinance"); legacy.Remove("consoleCycle"); legacy["meta"].AsObject().Remove("MonthProgress");
            foreach (string key in new[]{"projects","completed"}) foreach(var row in legacy[key].AsArray()) row.AsObject().Remove("continuation");
            Load(legacy); live=dev.Projects.Single(p=>p.IsReleased);
            Check(live.TotalLifetimeSales == live.Sales * live.SuggestedPrice && gm.MonthProgress == 0, "legacy sales and calendar");
            Check(!dev.IsListed && !dev.IsPublisher && dev.AvailableDeals.Count == 0 && dev.MonthlyProfitLog.Count == 0, "legacy slot isolation");
            Check(res.Cashbook.Count == 0, "legacy slot inherited transactions from another save");
            Check(res.TotalRevenue == live.Revenue && dev.TotalRevenue == (long)live.Revenue, "legacy ledger derived from this slot");
            legacy["loan"]["principal"] = 120000; legacy["loan"]["months"] = 5; legacy["loan"]["payment"] = 11000;
            legacy["loan"].AsObject().Remove("outstandingPrincipal"); Load(legacy);
            Check(gm.Loan.RemainingMonths == 5 && Math.Abs(gm.Loan.GetEarlyPayoff()-50000)<1, "legacy loan principal migration");
            float startingCash = res.Money = 200000;
            gm.Loan = new(); gm.Loan.TakeLoan(120000,200000); float totalScheduled = 120000 + 780000 * gm.Loan.InterestRate;
            var closeLoan = typeof(GameManager).GetMethod("CloseSolvency", flags)!;
            void CloseInstallment() { gm.GameMonth++; loanPhase.Invoke(gm,null); closeLoan.Invoke(gm,null); }
            res.Money = 0; CloseInstallment(); Check(gm.Loan.RemainingMonths == 12 && gm.Loan.OverdueMonths == 1,"unpaid installment kept outstanding");
            res.Money = startingCash; typeof(GameManager).GetMethod("SettleDue", flags)!.Invoke(gm,null);
            Check(Math.Abs(gm.Loan.GetEarlyPayoff()-110000)<1 && gm.Loan.OverdueMonths == 0,"early payoff subtracts principal paid");
            for(int i=1;i<12;i++) CloseInstallment();
            Check(!gm.Loan.HasActiveLoan && Math.Abs(startingCash-res.Money-totalScheduled)<1,"all twelve installments charged");
            var rivalMarket = gm.GetNode<CompetitorAI>("CompetitorAI");
            var buyer = new AIStudio { Name = "License QA studio", Money = 250000 };
            rivalMarket.Studios.Add(buyer);
            var licensed = new GameEngine { Name = "License QA engine", BizModel = EngineBizModel.Subscription, SubscriptionPrice = 1200 };
            gm.Engines.Add(licensed);
            int licenseSlot = gm.Engines.IndexOf(licensed);
            Check(rivalMarket.SignEngineLicense(buyer, licenseSlot, gm.GameMonth), "subscription signing");
            licensed.SubscriptionPrice = 49000;
            rivalMarket.UpcomingReleases.Add((buyer, new AIStudio.AIGameRelease { Name = "Pipeline QA", Genre = GameGenre.RPG,
                Theme = GameTheme.Fantasy, EngineSlot = licenseSlot, RoyaltyRate = .12f }, 3));
            Load(JsonNode.Parse((string)build.Invoke(gm,null)).AsObject());
            var loadedBuyer = rivalMarket.Studios.Single(s => s.Name == "License QA studio");
            Check(loadedBuyer.License is { Fee: 1200 } contract && contract.EngineSlot == licenseSlot && contract.PaidThrough == gm.GameMonth,
                "save retained customer terms and last paid month");
            Check(loadedBuyer.Money == 248800 && loadedBuyer.QuarterLicenseExpense == 1200 && gm.Engines[licenseSlot].TotalRevenue == 1200,
                "save retained both sides of a license payment without rebilling");
            var savedRelease = rivalMarket.UpcomingReleases.Single(r => r.game.Name == "Pipeline QA");
            Check(savedRelease.game.RoyaltyRate == .12f && savedRelease.game.EngineSlot == licenseSlot, "pipeline retains rate agreed at project start");
            var menu = GD.Load<PackedScene>("res://scenes/menu.tscn").Instantiate<MenuManager>();
            GlobalSettings.SoundEnabled = false; GlobalSettings.MusicEnabled = true;
            GetTree().Root.AddChild(menu);
            for (int i=0; i<10; i++) menu._Process(1.0/60);
            var music = menu.GetNode<AudioStreamPlayer>("MenuMusic");
            Check(!music.Playing, "menu honors master mute at startup");
            GlobalSettings.SoundEnabled = true; GlobalSettings.MusicVolume = 60;
            menu.Call("ApplyMusicVol");
            Check(music.Playing && Math.Abs(music.VolumeDb + 32) < 0.1f, "menu applies saved music volume");
            GlobalSettings.SoundEnabled = false;
            menu.Call("ApplyMusicVol");
            Check(!music.Playing, "menu can be muted immediately");
            if(failures.Count>0) throw new InvalidOperationException(string.Join(", ",failures));
            // Release the music players before shutting down the headless audio server.
            gm.GetNode<SoundManager>("SoundManager").StopBgm();
            menu.QueueFree(); gm.QueueFree();
            await ToSignal(GetTree().CreateTimer(.20), SceneTreeTimer.SignalName.Timeout);
            GD.Print($"PASS continuation ({cases} checks)"); GetTree().Quit();
        }
        catch(Exception ex) { GD.PushError("FAIL continuation: " + ex); GetTree().Quit(1); }
    }
}
#endif
