#if DEBUG
using System;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using Godot;

public partial class GameSalesSmoke : Node
{
    private int _checks;
    private void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
        _checks++;
    }
    private void Near(double actual, double expected, string reason, double tolerance = .01) =>
        Check(Math.Abs(actual - expected) <= tolerance, $"{reason}: {actual} vs {expected}");
    private static double Factor(GameProject p, string key) => p.Market.Factors.Single(f => f.Key == key).Value;

    public override async void _Ready()
    {
        try
        {
            Near(GameDevManager.PaidDiscoveryShare(60, 0), .14, "new studio paid discovery floor");
            Near(GameDevManager.PaidDiscoveryShare(100, 1_000_000), .30 + .70 * 1_000_000 / 1_020_000, "perfect-review discovery ceiling unchanged");
            Near(GameDevManager.PaidDiscoveryShare(70, 1_000_000) - (.04 + .26 * Math.Pow(5d / 35, 2) + .70 * 1_000_000 / 1_020_000),
                0, "cold-start generosity fades out for established studios", .002);
            Near(GameManager.ApprovedGamePhysicalShare(.25, true, false), 1, "approved physical fallback");
            Near(GameManager.ApprovedGamePhysicalShare(.25, false, true), 0, "approved digital fallback");
            Near(GameManager.ApprovedGamePhysicalShare(.25, true, true), .25, "two approved routes preserve mix");
            var balanceRetry = new RegionalMarketOffer("retry", 1, 27, 44, 0, 70, 70, 70, 1) { Reach = .00003 };
            var balanceRival = balanceRetry with { Id = "rival", Reach = .99 };
            var balanceWait = new RegionalMarketWaitState { LastMonth = 1, Stockout = 100 };
            var balanceRetried = RegionalMarket.SettleGame("NA", 2003, 2, MarketBuyer.CorePlayer, 0, [balanceRetry, balanceRival], balanceWait, balanceRetry.Id);
            Near(balanceRetried.Orders[balanceRetry.Id].Units, 85, "game stockout retries without second discovery cut");
            Near(balanceRetried.Orders[balanceRival.Id].Units, 0, "game stockout cannot be sold to rivals by another ledger");
            balanceWait = new() { LastMonth = 1, Stockout = 100 };
            var balanceClosed = RegionalMarket.SettleGame("NA", 2003, 2, MarketBuyer.CorePlayer, 0,
                [balanceRetry with { Reach = 0 }, balanceRival], balanceWait, balanceRetry.Id);
            Near(balanceClosed.Orders[balanceRetry.Id].Units, 0, "retry cannot bypass listing access");
            Near(balanceWait.Stockout, 85, "unavailable retries remain waiting with decay");
            GlobalSettings.TutorialCompleted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gm.Paused = true;
            gm.GetNode<SoundManager>("SoundManager").StopBgm();
            if (OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith("--premium=")) is string premium)
            {
                PremiumCampaign.Run(gm, premium[10..]);
                foreach (var player in gm.FindChildren("*", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>())
                {
                    player.Stop();
                    player.Stream = null;
                }
                gm.QueueFree();
                await ToSignal(GetTree().CreateTimer(.25), SceneTreeTimer.SignalName.Timeout);
                GD.Print("PREMIUM PASS");
                GetTree().Quit();
                return;
            }
            if (OS.GetCmdlineUserArgs().Contains("--achievement-market"))
            {
                await MarketWitness.Run(gm);
                foreach (var player in gm.FindChildren("*", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>())
                {
                    player.Stop();
                    player.Stream = null;
                }
                gm.QueueFree();
                await ToSignal(GetTree().CreateTimer(.25), SceneTreeTimer.SignalName.Timeout);
                GD.Print("MARKET WITNESS PASS");
                GetTree().Quit();
                return;
            }
            Services.AchievementManager.Unlocked.UnionWith(Services.AchievementManager.AllAchievements.Select(a => a.Id));
            var dev = Services.GameDevManager;
            var cash = gm.ResMgr;
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            object Call(string method, params object[] args) => typeof(GameManager).GetMethods(flags)
                .Single(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(gm, args);
            Call("ResetTutorialOverlaysForLoad");
            gm.GetNode<TutorialManager>("TutorialManager").SkipAll();
            gm.GetNode<TutorialManager>("TutorialManager").PageGuidesEnabled = false;
            void SalesPhase() => Call("MonthEndPhase_MonthlySales");
            JsonObject Save() => JsonNode.Parse((string)Call("BuildSaveJson")).AsObject();
            void Load(JsonObject save)
            {
                const string path = "user://sales-smoke.json";
                using (var f = FileAccess.Open(path, FileAccess.ModeFlags.Write)) f.StoreString(save.ToJsonString());
                Check((bool)Call("LoadGame", path, false), "actual slot load failed");
            }
            void VerifyReceipt(GameProject p)
            {
                var a = p.Market;
                var r = a.Receipts.Last();
                double conversion = p.PriceModel == PriceModel.Free ? 1 : GameDevManager.PriceConversion(p, r.PurchasePrice);
                double adjustment = r.Age == 0 ? 1 : r.MarketIntent * r.StudioIntent * conversion / a.LaunchMarketFactor;
                Near(r.Units, Math.Round(a.Demand*r.Share*r.Reputation*r.Season*r.Competition*r.Editions*r.Promotion*r.Generation * adjustment * r.SocialReach), "computed units");
                Near(r.Gross, r.Units*a.UnitValue, "record gross");
                Near(r.Net, Math.Round(r.Gross*GameDevManager.StoreShare(p.Platform), MidpointRounding.AwayFromZero), "store remittance");
                Near(p.Sales, a.Receipts.Sum(x => x.Units), "cumulative sold");
                Near(a.Gross, a.Receipts.Sum(x => x.Gross), "cumulative gross");
                Near(p.Revenue, p.MonthlySalesHistory.Sum(x => (double)x), "cumulative receipts", 2);
                Near(dev.MonthlyRevenueLog.Last(x => x.gameName == p.Name).revenue, r.Net, "monthly log");
            }
            // Fixed reviews isolate investment/price/platform effects from the stochastic press score.
            var quoteMethod = typeof(GameDevManager).GetMethod("LaunchAudience", flags);
            GameSalesAccount Quote(GameProject p) => (GameSalesAccount)quoteMethod.Invoke(dev, new object[] { p, 0, null, null, GameDevManager.FairPrice(p, p.ReleaseReviewScore), null, null });
            int scenarios = 0, profitable = 0, lossMaking = 0;
            foreach (int quality in new[] { 55, 75, 95 })
            foreach (int price in new[] { 25, 45, 65 })
            foreach (var platform in new[] { Platform.PC, Platform.Console, Platform.Mobile })
            {
                var full = new GameProject { FinalScore = quality, Platform = platform, SuggestedPrice = price, Scale = 1, DevelopmentCost = 500000,
                    GraphicsScore = quality, GameplayScore = quality, StoryScore = quality, AudioScore = quality, StabilityScore = quality };
                full.Market = Quote(full);
                var edition = new GameProject { PostRelease = PostReleaseType.Port, BaseProject = full, Platform = platform == Platform.PC ? Platform.Console : Platform.PC,
                    SuggestedPrice = price*.7f, FinalScore = quality, Scale = .3f, DevelopmentCost = 100000,
                    GraphicsScore = quality, GameplayScore = quality, StoryScore = quality, AudioScore = quality, StabilityScore = quality };
                var q = Quote(edition);
                double FullContribution(GameProject p, GameSalesAccount account) => account.Demand * account.UnitValue * GameDevManager.StoreShare(p.Platform) - p.DevelopmentCost;
                Check(full.Market.Demand > q.Demand && full.Market.Demand * full.Market.UnitValue > q.Demand * q.UnitValue, "original reaches more buyers than its port");
                if (FullContribution(full, full.Market) > 0) profitable++;
                else lossMaking++;
                full.DevelopmentCost = 0;
                Check(Quote(full).Demand < full.Market.Demand, "paid team expands reach at equal review and scope");
                edition.Platform = platform;
                Near(Quote(edition).Demand, 0, "already served storefront");
                scenarios++;
            }
            Check(profitable > 0 && lossMaking > 0, "investment alone cannot guarantee break-even");
            GD.Print($"SALES CASE {scenarios} controlled price/review/platform scenarios");
            var priceProbe = new GameProject { Name = "Controlled audience", Platform = Platform.PC, PriceModel = PriceModel.BuyToPlay,
                SuggestedPrice = 55, IsReleased = true, PublishedReviewScore = 85, Scale = 1 };
            var earlyQuote = Quote(priceProbe);
            float recommended = ProductPricing.GameRecommendation(priceProbe.Scale);
            gm.GameMonth = 240;
            var lateQuote = Quote(priceProbe);
            Check(lateQuote.Demand > earlyQuote.Demand && lateQuote.ReferencePrice > earlyQuote.ReferencePrice,
                "market maturation did not increase demand and willingness to pay");
            Near(ProductPricing.GameRecommendation(priceProbe.Scale), recommended, "recommended price stays fixed");
            Near(lateQuote.UnitValue, earlyQuote.UnitValue, "maturation does not change the booked retail price");
            gm.GameMonth = 0;
            dev.CompletedProjects.Add(new GameProject { IsReleased = true, PublishedReviewScore = 95 });
            var highReputation = dev.AudienceProfile();
            Check(highReputation.Rating > 50 && Quote(priceProbe).Demand > earlyQuote.Demand && priceProbe.ReleaseReviewScore == 85,
                "a past hit should change studio demand without changing another game's review");
            dev.CompletedProjects.Add(new GameProject { IsReleased = true, PublishedReviewScore = 95, PostRelease = PostReleaseType.Port });
            Check(dev.AudienceProfile() == highReputation, "a port counted the original release twice");
            dev.CompletedProjects.Add(new GameProject { IsReleased = true, PublishedReviewScore = 15, PostRelease = PostReleaseType.Sequel });
            Check(dev.AudienceProfile().Rating < 50 && Quote(priceProbe).Demand < earlyQuote.Demand, "poor reviews did not stick to the studio");
            dev.CompletedProjects.Clear();
            dev.InvalidateAudienceProfile();
            GD.Print("SALES CASE gradual market growth, fixed recommendation, separate cumulative studio and title reviews");
            Check(Services.TechManager.UnlockModTechnology("cross_v1") &&
                Services.TechManager.UnlockModTechnology("cross_v2"), "platform research fixture");
            var original = new GameProject { Name = "Sales QA", Genre = GameGenre.SIM, Theme = GameTheme.Modern, Platform = Platform.PC,
                Scale = 1, DevelopmentCost = 500000, SuggestedPrice = 45, EstimatedMonths = 12, GenreThemeCompatibility = .8f,
                GameplayScore = 82, StabilityScore = 85, GraphicsScore = 80, StoryScore = 70, AudioScore = 75, NetworkScore = 60,
                Phase = DevPhase.ReadyToRelease };
            dev.Projects.Add(original);
            dev.TryApplyPlaytest(original, PlaytestChoice.Keep);
            gm.GameMonth = 10;
            var probe = new GameProject { Genre = GameGenre.SIM, Theme = GameTheme.Modern, Sales = 1000 };
            Call("QueueFanPetition", probe.Genre, GameTheme.Fantasy);
            gm.CheckFanPetitionReward(probe);
            Near(probe.Sales, 1000, "theme mismatch excluded");
            Call("QueueFanPetition", probe.Genre, probe.Theme);
            gm.GameMonth += 13;
            gm.CheckFanPetitionReward(probe);
            Near(probe.Sales, 1000, "expired match excluded");
            gm.GameMonth = 10;
            Call("QueueFanPetition", GameGenre.RPG, original.Theme);
            cash.Money = 2_000_000;
            float prior = cash.Money;
            dev.ReleaseGameDirect(original);
            Check(original.IsReleased && original.Sales > 0 && Factor(original, "production") > 3, "large production ships with earned reach");
            VerifyReceipt(original);
            Near(original.Revenue, cash.Money - prior, "real cash at launch", 1);
            Near(original.Revenue, cash.Cashbook.Last(x => x.Category == "game_sales").Amount, "cashbook at launch", 1);
            Check(cash.Cashbook.Last(x => x.Category == "game_sales").Detail == original.Name, "launch receipt identifies its game");
            Near(Factor(original, "petition"), 1, "genre mismatch excluded");
            prior = cash.Money;
            dev.ReleaseGameDirect(original);
            SalesPhase();
            Near(cash.Money, prior, "launch/month end duplicate");
            Check(original.MonthsOnMarket == 1 && original.Market.Receipts.Count == 1, "launch only once");
            var port = dev.CreatePostReleaseContent(original, PostReleaseType.Port);
            Check(port?.Platform == Platform.Console && dev.NextPortPlatform(original) == Platform.Mobile, "different hardware reserved");
            var crew = Services.TeamManager.Teams.First(dev.CanTakeProject);
            Check(dev.StartDevelopment(port, crew), "assign in-flight console port");
            port.DevProgress = .999f;
            var production = Save();
            gm.GameMonth++;
            Services.FanManager.DiehardFans = 1000;
            Call("QueueFanPetition", port.Genre, port.Theme);
            port.Phase = DevPhase.ReadyToRelease;
            prior = cash.Money;
            dev.ReleaseGameDirect(port);
            VerifyReceipt(port);
            Near(cash.Money - prior, port.Revenue, "port cash", 1);
            Check(cash.Cashbook.Last(x => x.Category == "game_sales").Detail == port.Name, "port receipt identifies its own edition");
            Near(Factor(port, "petition"), 1.4, "matching petition including after port ceiling", .001);
            Check(Services.FanManager.DiehardFans >= 1200 && typeof(GameManager).GetProperty("ActiveFanPetition", flags).GetValue(gm) == null, "petition rewarded and consumed");
            Check(port.Sales < original.Sales && port.Revenue < original.Revenue && dev.NextPortPlatform(port) == null, "large original vs petition port");
            Check(port.Market.Edition is { SourcePlatform: Platform.PC } && port.Market.Edition.Unserved < 1 &&
                port.Market.Receipts[0].CompetingEdition == original.Name, "report stores the realised overlap with its source");
            var originalFirst = original.Market.Receipts[0];
            SalesPhase();
            VerifyReceipt(original);
            Check(original.Market.Receipts[^1].Editions < 1 && port.Market.Receipts.Count == 1, "successor diverts old SKU, port settled once");
            var save = Save();
            Check(save["modData"]?["core.gameSales.v1"]?.AsArray().Count == 2, "sales persisted by real base writer");
            var snapshot = GameSalesReport.Details(original);
            gm.GameMonth++;
            SalesPhase();
            var expected = original.Market.Receipts[^1];
            Load(save);
            original = dev.Projects[0]; port = dev.Projects[1];
            Check(ReferenceEquals(original, dev.CompletedProjects[0]) && port.BaseProject == original && GameSalesReport.Details(original) == snapshot, "reload exact statement and identity");
            prior = cash.Money;
            SalesPhase();
            Near(cash.Money, prior, "no payoff on reload");
            gm.GameMonth++;
            SalesPhase();
            Check(original.Market.Receipts[^1] == expected, "uninterrupted and resumed month agree");
            int booked = original.Sales;
            original.Sales *= 2;
            Check(original.Sales == booked && original.Market.EventDemand == 2, "event changes only remaining demand");
            var rival = gm.GetNode<CompetitorAI>("CompetitorAI").Studios.First(s => s.IsOperating);
            gm.GameMonth++;
            rival.Releases.Add(new AIStudio.AIGameRelease { Name = "Rival", Genre = original.Genre, Score = 90, ReleaseMonth = gm.GameMonth });
            SalesPhase();
            VerifyReceipt(original);
            Check(original.Market.Receipts[^1] is { Rivals: > 0, Competition: < 1, Promotion: 2 }, "actual competitor and story event");
            original.Sales /= 2; // End the temporary promotional event.
            var remaster = dev.CreatePostReleaseContent(original, PostReleaseType.Remaster);
            var team = new Team { Name = "Remaster QA" };
            team.Members.Add(gm.GetNode<EmployeeManager>("EmployeeManager").Employees.First());
            Services.TeamManager.Teams.Add(team);
            Check(dev.StartDevelopment(remaster, team), "remaster enters production");
            remaster.DevProgress = .999f;
            remaster.MarketingSprintStarted = true;
            dev.ProcessMonthlyDev(team, 10);
            Check(remaster.IsReleased && team.CurrentProject == null, "automatic remaster settlement from production");
            VerifyReceipt(remaster);
            Check(remaster.Sales > 0 && Factor(remaster, "edition") < 1 && remaster.Market.Receipts[0].Editions < 1, "same-platform upgrade market");
            var mobile = dev.CreatePostReleaseContent(original, PostReleaseType.Port);
            mobile.PriceModel = PriceModel.Free; mobile.AdIntensity = .5f; mobile.Phase = DevPhase.ReadyToRelease;
            dev.ReleaseGameDirect(mobile);
            VerifyReceipt(mobile);
            Near(mobile.Market.UnitValue, 1.65, "free downloads earn ad/IAP");
            Check(dev.NextPortPlatform(original) == null, "platforms exhausted");
            double cheap = GameDevManager.PriceConversion(original, 60);
            original.SuggestedPrice = 140;
            Check(cheap > 1 && GameDevManager.PriceConversion(original, 60) < .5, "price elasticity");
            original.SuggestedPrice = 45;
            for (int lang = 0; lang < 2; lang++)
            {
                Loc.SetLang(lang);
                var popup = new GameDevPopup(gm);
                popup.ShowProjectStatus(mobile);
                var label = gm.UiLayer.FindChildren("GameSalesStatement", "Label", true, false).OfType<Label>().Last();
                Check(label.Text == GameSalesReport.Details(mobile) && label.Text.Contains(lang == 0 ? "下载" : "downloads") &&
                    label.Text.Contains(lang == 0 ? "实际到款" : "Received") && label.Text.Contains(mobile.Sales.ToString("N0")), "rendered localized statement");
                popup.Close();
            }
            for (int i = 0; i < 40; i++) { gm.GameMonth++; SalesPhase(); }
            VerifyReceipt(original); VerifyReceipt(port); VerifyReceipt(mobile);
            Check(original.MonthsOnMarket == 36 && mobile.MonthsOnMarket == 18 && original.Market.Receipts[^1].Share < originalFirst.Share, "paid/free lifecycle completion");
            Check(original.Revenue > port.Revenue && original.DevelopmentCost > port.DevelopmentCost, "original generated more receipts and carried more production cost than port");
            GD.Print($"SALES CASE original {original.Sales} copies, gross {original.Market.Gross:F0}, received {original.Revenue:F0}, cost {original.DevelopmentCost}; port {port.Sales} copies, gross {port.Market.Gross:F0}, received {port.Revenue:F0}, cost {port.DevelopmentCost}");
            Near(dev.TotalRevenue, dev.MonthlyRevenueLog.Sum(x => x.revenue), "actual title log matches game sales total");
            Near(dev.TotalRevenue, dev.CompletedProjects.Sum(p => (double)p.Revenue), "all title receipts match aggregate", 3);
            var old = save.DeepClone().AsObject();
            old["modData"].AsObject().Remove("core.gameSales.v1");
            old.Remove("projectLinks");
            foreach (string list in new[]{"projects", "completed"}) foreach (var row in old[list].AsArray())
            { row["sales"] = 10000; row["revenue"] = 56700; row["monthsOnMarket"] = 1; row.AsObject().Remove("continuation"); }
            Load(old);
            prior = cash.Money;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            original = dev.Projects[0];
            Check(original.Market is { Legacy: true } && original.Sales == 1800 && original.Revenue == 56700 &&
                original.Market.Receipts.Count == 0 && ReferenceEquals(original, dev.CompletedProjects[0]), "old forecast migration without fabricated receipts");
            SalesPhase(); Near(cash.Money, prior, "no legacy launch replay");
            gm.GameMonth++; SalesPhase();
            Check(dev.TotalRevenue >= dev.MonthlyRevenueLog.Sum(x => x.revenue), "legacy aggregate covers new title settlements");
            int migratedSales = original.Sales;
            Load(Save());
            Check(dev.Projects[0].Sales == migratedSales && dev.Projects[0].Market.Receipts.Count == 1, "migrated slot roundtrip");
            // Lose the snapshot indices exactly as in a pre-link save. A console port and its
            // production team are separately serialized. Exercise the actual load and both launch entries.
            Load(save);
            var staleBase = dev.Projects[0];
            var oldSlot = production.DeepClone().AsObject();
            oldSlot.Remove("projectLinks");
            oldSlot.Remove("modData");
            oldSlot["studioFinance"].AsObject().Remove("CountsDeliveredContent");
            // Previous builds had already counted the order at kickoff.
            oldSlot["projects"][0]["postReleaseCount"] = 1;
            oldSlot["completed"][0]["postReleaseCount"] = 1;
            Load(oldSlot);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            crew = Services.TeamManager.Teams.Single(t => t.CurrentProject != null);
            original = dev.Projects[0]; port = dev.Projects[1];
            GD.Print($"SALES CASE pre-link console port: crew linked={crew.CurrentProject == port}, source linked={port.BaseProject == original}, next platform={dev.NextPortPlatform(original)}");
            Check(crew.CurrentProject == port && port.BaseProject == original && dev.NextPortPlatform(original) == Platform.Mobile,
                "old slot lost its console production team, source or platform reservation");
            prior = cash.Money;
            Check(dev.CreatePostReleaseContent(staleBase, PostReleaseType.Port) == null && cash.Money == prior, "previous slot reserved a port in this slot");
            dev.ProcessMonthlyDev(crew, 100);
            Check(port.IsReleased && port.Market?.Receipts.Count == 1 && port.Market.Edition?.Source == original.Name && crew.CurrentProject == null,
                "old console port failed automatic settlement");
            prior = cash.Money;
            dev.ReleaseGame(crew); dev.ReleaseGameDirect(port); SalesPhase();
            Check(cash.Money == prior && dev.CompletedProjects.Count(p => p == port) == 1, "launch replay from a second entry");
            Load(Save());
            original = dev.Projects[0]; port = dev.Projects[1];
            Check(port.BaseProject == original && port.Market.Receipts.Count == 1 && original.PostReleaseCount == 1, "repaired port roundtrip");
            GD.Print("SALES CASE repaired port: one launch receipt, reserved console platform, retry and resave");
            var patch = dev.CreatePostReleaseContent(port, PostReleaseType.BugFixPatch);
            int ordered = port.PostReleaseCount;
            crew = Services.TeamManager.Teams.First(dev.CanTakeProject);
            Check(dev.StartDevelopment(patch, crew), "assign patch crew");
            patch.DevProgress = .999f;
            dev.ProcessMonthlyDev(crew, 100);
            GD.Print($"SALES CASE first console patch: count at order={ordered}, delivered={port.PostReleaseCount}");
            Check(ordered == 0 && patch.IsReleased && port.PostReleaseCount == 1 && !dev.CompletedProjects.Contains(patch), "one patch counted more than once");
            Load(Save());
            Check(dev.Projects[1].PostReleaseCount == 1, "patch counted again on reload");
            var countedTwice = Save();
            countedTwice["studioFinance"].AsObject().Remove("CountsDeliveredContent");
            countedTwice["projects"][1]["postReleaseCount"] = 2;
            countedTwice["completed"][1]["postReleaseCount"] = 2;
            prior = cash.Money;
            Load(countedTwice);
            Check(dev.Projects[1].PostReleaseCount == 1 && cash.Money == prior, "old patch tally not repaired without replay");

            // With a missing parent an older build completed development, then parked the add-on in polishing.
            port = dev.Projects[1];
            Loc.SetLang(0);
            var skin = dev.CreatePostReleaseContent(port, PostReleaseType.SkinDLC);
            skin.Phase = DevPhase.Polishing; skin.DevProgress = 1;
            var stranded = Save();
            stranded.Remove("projectLinks");
            Loc.SetLang(1);
            Load(stranded);
            skin = dev.Projects.Last(); port = dev.Projects[1];
            Check(skin.BaseProject == port && !skin.IsReleased, "old add-on did not recover its Chinese source log");
            int incomeEntries = cash.Cashbook.Count(e => e.Category == "skin_dlc");
            var skinWindow = new GameDevPopup(gm);
            skinWindow.ShowProjectStatus(skin);
            var panel = gm.UiLayer.GetChildren().OfType<Panel>().Last();
            var deliver = panel.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == Loc.Tr("development.project.deliver"));
            Check(!deliver.Disabled, "fully built add-on is stranded");
            Services.FanManager.DiehardFans = 2000;
            deliver.EmitSignal(BaseButton.SignalName.Pressed);
            prior = cash.Money;
            dev.ReleaseGameDirect(skin);
            Check(skin.IsReleased && port.PostReleaseCount == 2 && !dev.CompletedProjects.Contains(skin) && cash.Money == prior &&
                cash.Cashbook.Count(e => e.Category == "skin_dlc") == incomeEntries + 1, "add-on income replay or catalogue pollution");
            GD.Print("SALES CASE pre-link completed add-on delivered via project detail, one DLC payment");

            // Two indistinguishable source releases: the compatibility path must not pick by list order.
            var twins = oldSlot.DeepClone().AsObject();
            twins["projects"].AsArray().Add(twins["projects"][0].DeepClone());
            twins["completed"].AsArray().Add(twins["completed"][0].DeepClone());
            Load(twins);
            Check(dev.Projects[1].BaseProject == null, "ambiguous same-name edition linked by guess");
            // A second save with the old loader could have a developing list row while its team
            // had already crossed 90% into marketing. The creation log prefix identifies that build.
            Load(save);
            var teams = Services.TeamManager;
            var staff = Services.EmployeeManager;
            var designer = new Employee { Id = 8101, Name = "Senior designer", PlanningLevel = 10 };
            var junior = new Employee { Id = 8102, Name = "Junior designer", PlanningLevel = 2 };
            staff.Employees.AddRange(new[] { designer, junior });
            var designCrew = teams.CreateTeam("Design", new() { designer, junior });
            var concept = dev.CreateProject("Concept test", GameGenre.FPS, GameTheme.War, Platform.PC, 12, MarketingStrategy.LowKey, 0);
            Check(designCrew.Planner == designer && !teams.SetPlanner(designCrew, staff.Employees.First(e => e.IsFounder)), "unique team planner must be a specialist on the team");
            Check(dev.StartDevelopment(concept, designCrew) && concept.Phase == DevPhase.ConceptPlanning && concept.StagePlan.PlannerId == designer.Id,
                "team planner did not start the concept");
            var conceptPlan = concept.StagePlan;
            Check(!dev.AssignStagePlanner(concept, conceptPlan, junior), "two employees booked on the same concept");
            dev.ProcessMonthlyDev(designCrew, 100);
            Check(concept.DevProgress == 0 && !concept.CanReceiveDirection && !GameDevManager.IsReleaseCandidate(concept), "concept enabled production, sprint or launch");
            Check(designCrew.StartVacation(1), "design team vacation");
            dev.AdvanceStagePlanningDay();
            Check(conceptPlan.WorkDone == 0, "planner worked during team vacation");
            teams.FinishTeamVacationDay();
            dev.AdvanceStagePlanningDay();
            Check(conceptPlan.WorkDone == 12 && conceptPlan.EarnedFunWork == 432 && concept.EffectiveGameplayScore > concept.GameplayScore,
                "planning should increase Fun as the work happens");
            Load(Save());
            designCrew = teams.Teams.Single(t => t.Name == "Design");
            concept = dev.Projects.Single(p => p.Name == "Concept test");
            conceptPlan = concept.StagePlan;
            Check(designCrew.CurrentProject == concept && designCrew.Planner?.PlanningLevel == 10 && conceptPlan.PlannerId == designer.Id &&
                conceptPlan.WorkDone == 12 && conceptPlan.EarnedFunWork == 432, "concept planner or completed work lost on reload");
            junior = designCrew.Members.Single(e => e.Id == junior.Id);
            gm.ShowTeamEmployeeDetail(designCrew);
            var plannerPicker = gm.UiLayer.FindChildren("TeamPlanner", "OptionButton", true, false).OfType<OptionButton>().Last();
            int juniorChoice = plannerPicker.GetItemIndex(junior.Id);
            Check(plannerPicker.ItemCount == 3 && plannerPicker.GetSelectedId() == designer.Id && juniorChoice > 0, "team detail did not show one appointed planner and both eligible choices");
            plannerPicker.Select(juniorChoice);
            plannerPicker.EmitSignal(OptionButton.SignalName.ItemSelected, juniorChoice);
            Check(designCrew.Planner == junior && conceptPlan.PlannerId == junior.Id && conceptPlan.WorkDone == 12,
                "replacing the team planner lost work or left the former planner assigned");
            gm.CloseAll();
            teams.RemoveFromTeam(designCrew, junior);
            Check(designCrew.Planner == null && conceptPlan.PlannerId == 0 && conceptPlan.WorkDone == 12, "moving the planner left a stale assignment");
            Check(teams.SetPlanner(designCrew, designCrew.Members.Single()), "appoint returning senior planner");
            for (int day = 0; day < 12 && concept.StagePlan != null; day++) dev.AdvanceStagePlanningDay();
            Check(concept.Phase == DevPhase.Developing && concept.CanReceiveDirection && concept.ConceptFunBonus == 36, "senior plan failed to grant exactly 36 Fun");
            dev.AdvanceStagePlanningDay();
            Check(concept.ConceptFunBonus == 36, "concept credited twice");
            const float productionProbe = 10f;
            Near(concept.AdjustGameplay(productionProbe), 1.5, "production applies 15% of the nominal gain");
            Near(concept.AdjustGameplay(100f), 2.5, "production can only use its remaining Fun budget");
            Near(concept.AdjustGameplay(productionProbe), 0, "production cannot bypass the cap across multiple awards");
            Load(Save());
            concept = dev.Projects.Single(p => p.Name == "Concept test");
            Near(concept.ProductionFunEarned, 4, "production budget persists across reloads");
            Near(concept.AdjustGameplay(productionProbe), 0, "reload cannot replenish the Fun budget");
            float reviewWithSenior = GameDevManager.PreviewReviewScore(concept);
            var launch = typeof(GameDevManager).GetMethod("LaunchAudience", flags);
            GameSalesAccount EstimateLaunch(float score)
            {
                concept.PublishedReviewScore = (int)MathF.Round(score);
                return (GameSalesAccount)launch.Invoke(dev, new object[] { concept, 0, null, null, 20d, null, null });
            }
            var seniorLaunch = EstimateLaunch(reviewWithSenior);
            float seniorFun = concept.EffectiveGameplayScore;
            concept.ConceptFunBonus = 12;
            float reviewWithJunior = GameDevManager.PreviewReviewScore(concept);
            var juniorLaunch = EstimateLaunch(reviewWithJunior);
            Check(seniorFun > concept.EffectiveGameplayScore && reviewWithSenior > reviewWithJunior && seniorLaunch.Demand > juniorLaunch.Demand &&
                dev.QuoteSalesMonth(concept, seniorLaunch, 0, gm.GameMonth).Units > dev.QuoteSalesMonth(concept, juniorLaunch, 0, gm.GameMonth).Units,
                "planner level did not raise Fun, estimated review and sales under identical conditions");
            GD.Print("SALES CASE Concept planning, one planner per team, leave, handover, save and Fun increasing reviews and demand");
            Load(save);
            var console = dev.CreateProject("Console campaign", GameGenre.FPS, GameTheme.War, Platform.Console, 12, MarketingStrategy.LowKey, 0);
            crew = Services.TeamManager.Teams.First(dev.CanTakeProject);
            Check(dev.StartDevelopment(console, crew), "assign original console game");
            RunPlan(console, PlanTarget.Concept, crew.Members[0]);
            var stalePlan = dev.CreateProject("Later plan", GameGenre.SIM, GameTheme.Modern, Platform.Console, 6, MarketingStrategy.LowKey, 0);
            int index = dev.Projects.IndexOf(console);
            console.DevProgress = .89f;
            var oldListRow = Save()["projects"][index].DeepClone();
            dev.ProcessMonthlyDev(crew, 100);
            void RunPlan(GameProject game, PlanTarget target, Employee planner)
            {
                var plan = game.StagePlan;
                Check(plan?.Target == target && plan.PlannerId == 0, "expected unassigned plan for " + target);
                int days = GameDevManager.PlanningDays(game, planner);
                float initialCash = cash.Money;
                int fee = planner == null ? GameDevManager.PlanningFee(game) : 0;
                Check(dev.AssignStagePlanner(game, plan, planner) && !dev.AssignStagePlanner(game, plan, planner), "single booking per stage");
                for (int d = 1; d < days; d++) dev.AdvanceStagePlanningDay();
                Check(game.StagePlan == plan && cash.Money == initialCash - fee, "planning must consume the quoted days and fee");
                dev.AdvanceStagePlanningDay();
                Check(game.StagePlan == null, "planning did not finish");
            }
            Check(console.DevProgress == .9f && !console.MarketingSprintStarted, "progress overshot the marketing gate");
            dev.ProcessMonthlyDev(crew, 100);
            Check(console.Phase == DevPhase.Developing && console.StagePlan.WorkDone == 0, "unassigned plan advanced");
            var planningUI = new GameDevPopup(gm);
            planningUI.ShowProjectStatus(console);
            var planningWindow = gm.UiLayer.GetChildren().OfType<Panel>().Last();
            var plannerButton = planningWindow.FindChild("StagePlanner", true, false) as OptionButton;
            Check(plannerButton?.ItemCount > 1, "no staff picker in project details");
            plannerButton.Select(1);
            plannerButton.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
            Check(console.StagePlan.PlannerId == 0, "picking a planner booked the job before confirmation");
            ((Button)planningWindow.FindChild("AssignStagePlan", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            dev.AdvanceStagePlanningDay();
            int workDone = console.StagePlan.WorkDone;
            Check(workDone > 0, "assigned planner did no work");
            planningUI.Close();
            Load(Save());
            console = dev.Projects[index];
            crew = Services.TeamManager.Teams.Single(t => t.CurrentProject == console);
            Check(console.StagePlan.WorkDone == workDone && console.StagePlan.PlannerId > 0, "plan progress lost on reload");
            var planner = Services.EmployeeManager.Employees.Single(e => e.Id == console.StagePlan.PlannerId);
            planner.OnVacation = true;
            dev.AdvanceStagePlanningDay();
            Check(console.StagePlan.PlannerId == 0 && console.StagePlan.WorkDone == workDone, "unavailable planner lost partial work or stranded project");
            planner.OnVacation = false;
            RunPlan(console, PlanTarget.Marketing, planner);
            Check(console.Phase == DevPhase.Marketing, "console game entered marketing");
            var split = Save();
            split.Remove("modData");
            split["projects"][index] = oldListRow;
            Load(split);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            console = dev.Projects[index];
            crew = Services.TeamManager.Teams.Single(t => t.CurrentProject?.Name == console.Name);
            Check(crew.CurrentProject == console && console.Phase == DevPhase.Marketing, "team campaign progress disappeared on load");
            gm.GameMonth += console.MarketingSprintMonths;
            dev.ProcessMonthlyDev(crew);
            cash.Money = 0;
            Check(!dev.AssignStagePlanner(console, console.StagePlan, null) && console.StagePlan.PlannerId == 0, "unfunded contractor consumed booking");
            cash.Money = 500000;
            RunPlan(console, PlanTarget.FinalDevelopment, null);
            dev.ProcessMonthlyDev(crew, 100);
            RunPlan(console, PlanTarget.Polish, crew.Members[0]);
            Check(console.Phase == DevPhase.Polishing && crew.CurrentProject == null, "canonical game did not finish production");
            Check(!dev.StartDevelopment(stalePlan, crew) && dev.CanTakeProject(crew), "stale project claimed the idle crew");
            // Legacy staffed polishing builds and the project list share the same review/workbench entry.
            crew.CurrentProject = console; crew.Task = TeamTask.DevelopGame;
            dev.ReleaseGame(crew);
            var workbench = gm.UiLayer.GetChildren().OfType<Panel>().Last();
            Button InWorkbench(string title) => workbench.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == title);
            InWorkbench(PlaytestText.Get("Keep")).EmitSignal(BaseButton.SignalName.Pressed);
            InWorkbench(Loc.Tr("proj.btn_release")).EmitSignal(BaseButton.SignalName.Pressed);
            dev.ReleaseGameDirect(console);
            Check(console.IsReleased && crew.CurrentProject == null && console.Market.Receipts.Count == 1 && dev.CompletedProjects.Count(p => p == console) == 1,
                "original console game lost or duplicated its launch");
            GD.Print("SALES CASE original console game recovered marketing progress, finished development and launched once from the workbench");
            Load(save);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var debt = gm.GetNode<TechDebtManager>("TechDebtManager");
            var engineTech = gm.GetNode<TechManager>("TechManager");
            var released = dev.Projects[0];
            Check(dev.CompletedProjects.Contains(released), "test needs a released game in both catalogues");
            var active = dev.CreateProject(released.Name, GameGenre.FPS, GameTheme.War, Platform.PC, 12, MarketingStrategy.LowKey, 0);
            crew = Services.TeamManager.Teams.First(dev.CanTakeProject);
            Check(dev.StartDevelopment(active, crew), "assign a team before cleanup");
            active.TechDebt = 32.5f;
            released.TechDebt = 70;
            gm.Engines[0].TechDebt = 15;
            engineTech.EngineTechDebt = 3;
            Load(Save());
            active = dev.Projects.Last();
            crew = Services.TeamManager.Teams.Single(t => t.CurrentProject == active);
            var breakdown = debt.GetBreakdown();
            Check(breakdown.Active == 32.5 && breakdown.Released == 70 && breakdown.Engines == 18 && breakdown.Risk == 100,
                "same-title projects, engine iteration and dual-listed release must survive reload and count exactly once");
            Near(debt.QuoteCleanup().Fee, 120500, "quote must include debt above the risk cap");
            cash.Money = 120499;
            Check(!debt.TryCommissionCleanup(debt.QuoteCleanup().Fee) && cash.Money == 120499 && debt.GetBreakdown() == breakdown, "underfunded order mutated debt or cash");
            cash.Money = 200000;
            debt.HasCrashed = true;
            debt.CrashRecoveryMonths = 2;
            Call("MonthEndPhase_DebtCrashRecovery");
            Check(crew.Task == TeamTask.Refactor, "test needs a team in forced refactoring");
            foreach (int language in new[] { 0, 1 })
            {
                Loc.SetLang(language);
                var debtButton = gm.UiLayer.FindChildren("DeskTechDebt", "Button", true, false).OfType<Button>().Last();
                debtButton.EmitSignal(BaseButton.SignalName.Pressed);
                var cleanup = gm.UiLayer.FindChildren("CommissionDebtCleanup", "Button", true, false).OfType<Button>().Last();
                Check(!cleanup.Disabled && cleanup.Text == Loc.TrF("debt.order", debt.QuoteCleanup().Fee) && !cleanup.Text.Contains("debt.order"), "localized desk quote");
                if (language == 0) continue;
                active.TechDebt += 1;
                cleanup.EmitSignal(BaseButton.SignalName.Pressed);
                Check(cash.Money == 200000 && active.TechDebt == 33.5f && cleanup.Text == Loc.TrF("debt.order", 121500), "stale button must requote before charging");
                cleanup.EmitSignal(BaseButton.SignalName.Pressed);
                Check(!cleanup.Disabled && Math.Abs(debt.ComputeTotalDebt() - 12.15) < .001 && cash.Money == 78500 && !debt.HasCrashed && debt.CrashRecoveryMonths == 0,
                    "studio cleanup must retain 10% of real debt and end crash recovery");
                Check(crew.Task == TeamTask.DevelopGame && crew.CurrentProject == active, "cleanup lost the interrupted assignment");
                Check(cleanup.Text == Loc.TrF("debt.order", 24300) &&
                    cash.Cashbook.Count(e => e.Category == "debt_cleanup" && e.Amount == -121500) == 1,
                    "cleared ordinary debt must offer a separate residual cleanup");
            }
            Load(Save());
            Check(Math.Abs(debt.GetBreakdown().RepairBalance - 12.15) < .001 && debt.QuoteCleanup().Fee == 24300 && cash.Money == 78500 && cash.Cashbook.Any(e => e.Category == "debt_cleanup"),
                "cleared debt, cash and ledger must survive save/load");
            active = dev.Projects.Last();
            Check(!debt.TryCommissionCleanup(0), "A stale zero quote cannot clean the bug-fix balance");
            active.BugCount = 3;
            active.FixBugs(20);
            Near(debt.GetBreakdown().RepairBalance, 11.4, "Only the three actual fixes pay down protected debt");
            active.FixBugs(20);
            Near(debt.GetBreakdown().RepairBalance, 11.4, "Zero remaining bugs give no repair credit");
            gm.Engines[0].TechDebt += 240;
            Check(debt.TryCommissionCleanup(240000) == false, "New engine debt above risk cap needs full funding");
            cash.Money += 240000;
            Check(debt.TryCommissionCleanup(240000), "New engine work is eligible despite existing repair debt");
            Near(debt.GetBreakdown().RepairBalance, 19.9, "New residual is capped per account");
            active.BugCount = 200;
            active.FixBugs(200);
            Near(debt.GetBreakdown().Total, 0, "Project fixes also retire historical and engine debt");
            engineTech.IterationDebt.Restore(143.64f, 143.64f);
            cash.Money = 180_000_000;
            debt.HasCrashed = true;
            debt.CrashRecoveryMonths = 1;
            Call("MonthEndPhase_DebtCrashRecovery");
            Load(Save());
            active = dev.Projects.Last();
            crew = Services.TeamManager.Teams.Single(t => t.CurrentProject == active);
            debt.MonthlyTick();
            debt.CheckThresholds();
            Check(debt.HasCrashed && debt.CrashRecoveryMonths == 0 && crew.Task == TeamTask.DevelopGame,
                "High debt must not restart a completed recovery period");
            var emergency = debt.QuoteCleanup();
            Check(emergency.Deep && emergency.Fee == 287280 && emergency.CanCommission, "Historic protected debt must be purchasable");
            cash.Money = emergency.Fee - 1;
            Check(!debt.TryCommissionCleanup(emergency) && debt.GetBreakdown().Risk == 100, "Underfunded deep cleanup mutated debt");
            cash.Money = 180_000_000;
            var desk = gm.UiLayer.FindChildren("DeskTechDebt", "Button", true, false).OfType<Button>().Last();
            desk.EmitSignal(BaseButton.SignalName.Pressed);
            var deepButton = gm.UiLayer.FindChildren("CommissionDebtCleanup", "Button", true, false).OfType<Button>().Last();
            Check(!deepButton.Disabled && deepButton.Text == Loc.TrF("debt.order", 287280), "Historic debt cleanup quote is unavailable from the desk");
            deepButton.EmitSignal(BaseButton.SignalName.Pressed);
            Check(deepButton.Disabled && !debt.HasCrashed && debt.GetBreakdown().Total == 0 &&
                cash.Cashbook.Count(e => e.Category == "debt_cleanup" && e.Amount == -287280) == 1 && !debt.TryCommissionCleanup(emergency),
                "Historic debt must clear atomically once");
            GD.Print("SALES CASE studio cleanup from localized desk button, uncapped quote, crash crew recovery and save/load");
            GlobalSettings.ReportPopupsEnabled = true;
            gm.CloseAll();
            gm.SetStudioClockPaused(false);
            Check(!gm.Paused, "event clock precondition failed");
            Panel EventDetail() => gm.UiLayer.GetChildren().OfType<Panel>().Last(w => w.Name.ToString().StartsWith("StudioEventDetail") && !w.IsQueuedForDeletion());
            gm.ShowImportantEvent("Mute routine reports", "Report", Colors.Orange);
            Check(!gm.Paused, "no-option important notification held the clock before presentation");
            Call("RefreshStudioInboxBadge");
            Check(EventDetail().GetMeta("desk_page_title").AsString() == "Mute routine reports" && !gm.Paused,
                "visible informational popup held the clock");
            var mute = (Button)EventDetail().FindChild("MuteReportPopups", true, false);
            Check(mute != null, "informational popup lacks mute control");
            mute.EmitSignal(BaseButton.SignalName.Pressed);
            gm.ShowImportantEvent("Muted report", "Still in the inbox", Colors.Orange);
            Call("RefreshStudioInboxBadge");
            Call("RenderStudioMessages");
            var inbox = gm.UiLayer.GetNode("StudioDesk/StudioMessages");
            Check(!GlobalSettings.ReportPopupsEnabled && !gm.Paused && gm.UiLayer.FindChildren("StudioEventDetail", "", true, false)
                .All(n => n.IsQueuedForDeletion()), "muted information opened automatically or blocked the clock");
            inbox.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text.Contains("Muted report"))
                .EmitSignal(BaseButton.SignalName.Pressed);
            Check(EventDetail().GetMeta("desk_page_title").AsString() == "Muted report" && !gm.Paused,
                "muted information is missing from the inbox or held the clock when opened");
            EventDetail().FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == Loc.Tr("ui.got_it"))
                .EmitSignal(BaseButton.SignalName.Pressed);

            var answered = new System.Collections.Generic.List<string>();
            foreach (string title in new[] { "Decision A", "Decision B" })
                gm.ShowImportantEvent(title, "Required", Colors.Orange, GameManager.StudioOption("Choose", () => answered.Add(title)));
            Check(gm.Paused, "important decisions must hold the running clock immediately");
            foreach (string title in new[] { "Decision A", "Decision B" })
            {
                Call("RefreshStudioInboxBadge");
                var detail = EventDetail();
                Check(detail.GetMeta("desk_page_title").AsString() == title && gm.Paused, "urgent decision was not presented/held in FIFO order");
                detail.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == "Choose").EmitSignal(BaseButton.SignalName.Pressed);
            }
            Check(answered.SequenceEqual(new[] { "Decision A", "Decision B" }) && !gm.Paused,
                "answering the required choices did not restore playback automatically");
            gm.SetStudioClockPaused(true);
            gm.ShowImportantEvent("Expiry report", "Expires", Colors.White);
            gm.QueueStudioEvent("timeless", () => true, "Still actionable", "Decision", Colors.White, GameManager.StudioOption("Choose", () => {}));
            var inboxSave = Save();
            Check(inboxSave["studioInbox"].AsArray().Any(e => (string)e["Title"] == "Expiry report"), "recent report missing from save");
            gm.GameMonth += GameManager.ReportLifetimeMonths;
            Call("ExpireStudioEvents");
            Call("RenderStudioMessages");
            var entries = inbox.FindChildren("*", "Button", true, false).OfType<Button>().Where(b => !b.IsQueuedForDeletion()).ToArray();
            Check(!Save()["studioInbox"].AsArray().Any(e => (string)e["Title"] == "Expiry report") &&
                !entries.Any(b => b.Text.Contains("Expiry report")), "expired report remained in the inbox");
            entries.Single(b => b.Text == "◆  Still actionable").EmitSignal(BaseButton.SignalName.Pressed);
            EventDetail().FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == "Choose")
                .EmitSignal(BaseButton.SignalName.Pressed);
            Call("RenderStudioMessages");
            Check(!inbox.FindChildren("*", "Button", true, false).OfType<Button>().Any(b => !b.IsQueuedForDeletion() && b.Text.Contains("Still actionable")),
                "old decision was not resolved from the inbox");
            GD.Print("SALES CASE report popup does not hold clock, mute retains inbox, urgent decisions restore play, reports expire");
            var employees = Services.EmployeeManager;
            var leaver = employees.Employees.FirstOrDefault(e => e.CanLeaveVoluntarily);
            if (leaver == null) { leaver = employees.GenerateRecruit(); employees.Employees.Add(leaver); }
            int leaverId = leaver.Id;
            gm.Paused = false;
            leaver.Fatigue = 91; leaver.Satisfaction = 10; leaver.Salary = 8000;
            leaver.SetSkill(SkillType.Program, 8);
            var founder = employees.Employees.Single(e => e.IsFounder);
            founder.Satisfaction = 0;
            Check(founder.Satisfaction == 100 && !gm.OfferStaffRetention(founder), "Founder requested a raise or lost morale");
            Check(gm.OfferStaffRetention(leaver), "Could not queue a routine salary review");
            var quoted = leaver.PendingRaise;
            Check(quoted != null && quoted.Reasons.HasFlag(PayReason.Skill | PayReason.Fatigue | PayReason.Morale) &&
                quoted.Target >= quoted.Minimum && quoted.Minimum > 8000 && !gm.Paused && employees.Employees.Contains(leaver),
                "Routine salary review lost its terms or held the clock");
            var retaining = Save();
            retaining["employees"].AsArray().Single(row => (int)row["id"] == 1)["satisfaction"] = 0;
            void OpenSalaryGroup()
            {
                Call("RenderStudioMessages");
                string title = Loc.Tr("evt.salary_title");
                inbox.FindChildren("*", "Button", true, false).OfType<Button>()
                    .Single(b => b.Text == "·  " + title).EmitSignal(BaseButton.SignalName.Pressed);
                Check(EventDetail().GetMeta("desk_page_title").AsString() == title && !gm.Paused,
                    "Routine salary group did not open from the inbox without holding the clock");
            }
            void RestoreReview()
            {
                Load(retaining);
                leaver = employees.Employees.Single(e => e.Id == leaverId);
                Check(employees.Employees.Single(e => e.IsFounder).Satisfaction == 100 && leaver.PendingRaise == quoted,
                    "Legacy morale or pending salary terms changed on load");
                gm.SetStudioClockPaused(false);
                OpenSalaryGroup();
            }
            Button Answer(string key) => EventDetail().FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == Loc.Tr(key));
            LineEdit RaiseInput() => (LineEdit)EventDetail().FindChild("SalaryRaiseAmount", true, false);
            Button CounterButton() => RaiseInput().GetParent().GetChildren().OfType<Button>().Single(b => b.Text == Loc.Tr("pay_request.submit"));
            void EnterAmount(int salary)
            {
                var field = RaiseInput();
                field.Text = salary.ToString(System.Globalization.CultureInfo.InvariantCulture);
                field.EmitSignal(LineEdit.SignalName.TextChanged, field.Text);
            }
            int originalLanguage = Loc.CurrentLang;
            foreach (int language in new[] { 0, 1 })
            {
                Loc.CurrentLang = language;
                RestoreReview();
                foreach (var pay in new[] { (int)quoted.Current, (int)quoted.Minimum })
                {
                    EnterAmount(pay);
                    Check(EventDetail().FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.Text == Loc.Tr(quoted.Reaction(pay))) &&
                        !CounterButton().Disabled && leaver.PendingRaise == quoted && leaver.Salary == quoted.Current,
                        "The localized quote reaction changed the salary before submission");
                }
            }
            Loc.CurrentLang = originalLanguage;
            RestoreReview();
            cash.Money = 0;
            var agree = Answer("pay_request.agree");
            agree.EmitSignal(BaseButton.SignalName.Pressed); agree.EmitSignal(BaseButton.SignalName.Pressed);
            Check(leaver.Salary == quoted.Target && cash.Money == 0 && leaver.PendingRaise == null &&
                !gm.OfferStaffRetention(leaver) && leaver.NextPayReviewMonth == gm.GameMonth + 1, "Full raise did not set recurring pay exactly once");
            var savedRaise = Save(); Load(savedRaise);
            leaver = employees.Employees.Single(e => e.Id == leaverId);
            Check(leaver.Salary == quoted.Target && leaver.NextPayReviewMonth > gm.GameMonth, "Payroll or review cooldown did not persist");
            int proposed = leaver.LastPayProposalMonth;
            foreach (var member in employees.Employees) member.Satisfaction = 100;
            Employee RecruitForReview(float satisfaction)
            {
                var recruit = employees.GenerateRecruit();
                recruit.Satisfaction = satisfaction;
                employees.Employees.Add(recruit);
                return recruit;
            }
            var story = gm.GetNode<StoryEvents>("StoryEvents");
            leaver.Satisfaction = 10;
            var signer = RecruitForReview(10);
            var colleague = RecruitForReview(90);
            Check(story.TryQueueGroupRaise() == null && signer.LastPayProposalMonth < 0,
                "A cooling employee cannot fill the second signature or start a colleague's cooldown");
            var cosigner = RecruitForReview(10);
            Check(story.TryQueueGroupRaise() != null && signer.LastPayProposalMonth == proposed && cosigner.LastPayProposalMonth == proposed &&
                story.TryQueueGroupRaise() == null && !gm.OfferStaffRetention(signer) && colleague.PendingRaise == null,
                "The petition must queue salary reviews only for the eligible signers");
            gm.SetStudioClockPaused(false);
            OpenSalaryGroup();
            float beforePetition = cash.Money;
            float signerTarget = signer.PendingRaise.Target, cosignerTarget = cosigner.PendingRaise.Target;
            var approve = Answer("staff.approve_all");
            approve.EmitSignal(BaseButton.SignalName.Pressed); approve.EmitSignal(BaseButton.SignalName.Pressed);
            Check(signer.Salary == signerTarget && cosigner.Salary == cosignerTarget && signer.PendingRaise == null && cosigner.PendingRaise == null &&
                colleague.Satisfaction == 90 && cash.Money == beforePetition, "Group approval must settle recurring pay only for the signers");
            GD.Print("SALES CASE group raise creates grouped recurring salary reviews and settles once");
            gm.GameMonth = proposed + 1;
            var later = RecruitForReview(10);
            Check(gm.OfferStaffRetention(later), "Another employee can start a separately dated review");
            var staggered = Save(); Load(staggered);
            signer = employees.Employees.Single(e => e.Id == signer.Id);
            later = employees.Employees.Single(e => e.Id == later.Id);
            Check(signer.CanProposeRaise(gm.GameMonth) && later.NextPayReviewMonth == proposed + 2 && !later.CanProposeRaise(gm.GameMonth),
                "Staggered employees did not keep their separately dated eligibility on load");
            Load(savedRaise);
            leaver = employees.Employees.Single(e => e.Id == leaverId);
            leaver.TrainingPaySkill = SkillType.Audio;
            gm.RequestTrainingRaise(leaver);
            Check(!gm.OfferStaffRetention(leaver, PayReason.Rival, "Rival", leaver.Salary * 2) && leaver.PendingRaise == null,
                "Training and poaching must respect the same cooldown");
            gm.GameMonth = proposed + 1;
            gm.RequestTrainingRaise(leaver);
            Check(leaver.PendingRaise?.Reasons.HasFlag(PayReason.Training) == true && leaver.LastPayProposalMonth == gm.GameMonth &&
                !gm.OfferStaffRetention(leaver), "Training generates a single quote when the cooldown expires");
            var oldRaise = savedRaise.DeepClone().AsObject();
            var oldStaff = oldRaise["employees"].AsArray().Single(row => (int)row["id"] == leaverId).AsObject();
            oldStaff.Remove("lastPayProposalMonth"); oldStaff["nextPayReview"] = proposed + 6;
            Load(oldRaise);
            Check(employees.Employees.Single(e => e.Id == leaverId).NextPayReviewMonth == proposed + 1, "Old six-month review migrates to current cooldown");
            RestoreReview(); EnterAmount(-500);
            Check(CounterButton().Disabled && employees.Employees.Contains(leaver), "Invalid input committed a departure");
            EnterAmount((int)quoted.Minimum);
            CounterButton().EmitSignal(BaseButton.SignalName.Pressed);
            Check(leaver.Salary == quoted.Minimum && employees.Employees.Contains(leaver), "Minimum counteroffer should retain staff");
            RestoreReview(); EnterAmount((int)quoted.Current);
            float departureIntent = leaver.DepartureIntent;
            CounterButton().EmitSignal(BaseButton.SignalName.Pressed);
            Check(employees.Employees.Contains(leaver) && leaver.PendingRaise == null && leaver.DepartureIntent > departureIntent && !gm.Paused,
                "Rejected routine counteroffer should increase departure intent without pausing or immediately removing staff");
            GD.Print("SALES CASE salary inbox, founder morale, save/load, full raise, counteroffers and departure intent");
            gm.CloseAll();
            gm.GetNode<TutorialManager>("TutorialManager").PageGuidesEnabled = false;
            Call("QueueFanPetition", GameGenre.MMO, GameTheme.Cyberpunk);
            var petition = (StudioSocialPost)typeof(GameManager).GetProperty("ActiveFanPetition", flags).GetValue(gm);
            Check(petition is { Kind: SocialPostKind.Petition, Petition: PetitionState.Open }, "petition did not create an actionable social post");
            gm.GameMonth++;
            int socialMonth = gm.GameMonth;
            double buzzBefore = gm.SocialReachAt(socialMonth);
            int fansBefore = Services.FanManager.CasualFans;
            Check(gm.PublishRivalTaunt("Test Rival") && !gm.PublishRivalTaunt("Other Rival"), "rival taunt should publish once per month");
            Check(gm.SocialReachAt(socialMonth) > buzzBefore && gm.SocialReachAt(socialMonth + 2) == 1,
                "controversy must immediately bring visibility and then expire");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var rivalNotice = gm.UiLayer.GetNode("StudioDesk/StudioMessages").FindChildren("*", "Button", true, false)
                .OfType<Button>().Single(b => b.Text.Contains(Loc.TrF("social.rival_notice", "Test Rival")));
            rivalNotice.EmitSignal(BaseButton.SignalName.Pressed);
            EventDetail().FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == Loc.Tr("social.open_post"))
                .EmitSignal(BaseButton.SignalName.Pressed);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var social = gm.UiLayer.GetNode<DragPanel>("StudioSocialDesk");
            var reply = social.FindChildren("SocialReplyInput", "LineEdit", true, false).OfType<LineEdit>().Single();
            const string replyText = "谢谢提醒。玩家会用作品评价我们。 [b]plain[/b]";
            reply.Text = replyText;
            reply.EmitSignal(LineEdit.SignalName.TextSubmitted, replyText);
            Check(social.FindChildren("*", "Label", true, false).OfType<Label>().Any(label => label.Text == replyText) &&
                social.FindChildren("*", "Label", true, false).OfType<Label>().Any(label => label.Text == Loc.Tr("social.reply.Rival")),
                "actual typed reply or rival response missing from the thread");
            double afterReply = gm.SocialReachAt(socialMonth);
            Check(Services.FanManager.CasualFans > fansBefore, "first public reply did not bring casual followers");
            fansBefore = Services.FanManager.CasualFans;
            reply = social.FindChildren("SocialReplyInput", "LineEdit", true, false).OfType<LineEdit>().Single();
            reply.Text = "Second reply";
            reply.EmitSignal(LineEdit.SignalName.TextSubmitted, reply.Text);
            Check(Services.FanManager.CasualFans == fansBefore && gm.SocialReachAt(socialMonth) == afterReply, "repeated replies farmed engagement");
            gm.CloseManagementPanel(social);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Call("ShowStudioSocial", petition);
            social = gm.UiLayer.GetNode<DragPanel>("StudioSocialDesk");
            Check(social.FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.Text == Loc.Tr("social.petition_terms")), "Petition must explain outcomes before choices");
            social.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == Loc.Tr("social.petition_back"))
                .EmitSignal(BaseButton.SignalName.Pressed);
            Check(petition.Petition == PetitionState.Backed && petition.Replies.Any(r => r.Kind == SocialReplyKind.BackPetition), "backing a petition failed to post a public response");
            gm.CloseManagementPanel(social);
            var socialSave = Save();
            var audienceBefore = dev.AudienceProfile();
            Load(socialSave);
            Check(dev.AudienceProfile() == audienceBefore && gm.SocialReachAt(socialMonth) == afterReply &&
                System.Text.Json.Nodes.JsonNode.DeepEquals(Save()["studioSocial"], socialSave["studioSocial"]),
                "social posts, replies, or studio reputation changed on slot reload");
            var matching = new GameProject { Name = "Petition Match", Genre = GameGenre.MMO, Theme = GameTheme.Cyberpunk, Sales = 1000 };
            gm.CheckFanPetitionReward(matching);
            gm.CheckFanPetitionReward(matching);
            Check(matching.Sales == 1400 && Save()["studioSocial"].AsArray().Any(post =>
                (Guid)post["Id"] == petition.Id && (int)post["Petition"] == (int)PetitionState.Fulfilled), "loaded petitions must award and record fulfillment exactly once");
            Load(socialSave);
            int diehards = Services.FanManager.DiehardFans;
            float trust = dev.PlayerTrust;
            gm.GameMonth = petition.Deadline + 1;
            matching.Sales = 1000;
            gm.CheckFanPetitionReward(matching);
            Check(matching.Sales == 1000 && Services.FanManager.DiehardFans == diehards && dev.PlayerTrust == trust,
                "Expired backed petition must neither reward nor penalize");
            var preFeedSave = socialSave.DeepClone().AsObject();
            preFeedSave.Remove("studioSocial");
            Load(preFeedSave);
            Check(!Save()["studioSocial"].AsArray().Any() && dev.AudienceProfile() == audienceBefore, "old slot did not reconstruct reputation independently of feed history");
            GD.Print("SALES CASE rival notification, real reply, one-time engagement, backed petition, and old/new slot migration");
            CheckSalesAttention(gm, SalesPhase, Save, Load);
            GD.Print($"SALES PASS {_checks} checks"); GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr("SALES FAIL " + e); GetTree().Quit(1); }
    }
}
#endif
