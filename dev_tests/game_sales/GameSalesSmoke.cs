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
            GlobalSettings.TutorialCompleted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gm.Paused = true;
            gm.GetNode<SoundManager>("SoundManager").StopBgm();
            Services.AchievementManager.Unlocked.UnionWith(Services.AchievementManager.AllAchievements.Select(a => a.Id));
            var dev = Services.GameDevManager;
            var cash = gm.ResMgr;
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            object Call(string method, params object[] args) => typeof(GameManager).GetMethods(flags)
                .Single(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(gm, args);
            void SalesPhase() => Call("MonthEndPhase_MonthlySales");
            JsonObject Save() => JsonNode.Parse((string)Call("BuildSaveJson")).AsObject();
            void Load(JsonObject save)
            {
                const string path = "user://sales-smoke.json";
                using (var f = FileAccess.Open(path, FileAccess.ModeFlags.Write)) f.StoreString(save.ToJsonString());
                Check((bool)Call("LoadGame", path), "actual slot load failed");
            }
            void VerifyReceipt(GameProject p)
            {
                var a = p.Market;
                var r = a.Receipts.Last();
                Near(r.Units, Math.Round(a.Demand*r.Share*r.Reputation*r.Season*r.Competition*r.Editions*r.Promotion*r.Generation), "computed units");
                Near(r.Gross, r.Units*a.UnitValue, "record gross");
                Near(r.Net, Math.Round(r.Gross*GameDevManager.StoreShare(p.Platform), MidpointRounding.AwayFromZero), "store remittance");
                Near(p.Sales, a.Receipts.Sum(x => x.Units), "cumulative sold");
                Near(a.Gross, a.Receipts.Sum(x => x.Gross), "cumulative gross");
                Near(p.Revenue, p.MonthlySalesHistory.Sum(x => (double)x), "cumulative receipts", 2);
                Near(dev.MonthlyRevenueLog.Last(x => x.gameName == p.Name).revenue, r.Net, "monthly log");
            }
            // Fixed reviews isolate investment/price/platform effects from the stochastic press score.
            var quoteMethod = typeof(GameDevManager).GetMethod("LaunchAudience", flags);
            GameSalesAccount Quote(GameProject p) => (GameSalesAccount)quoteMethod.Invoke(dev, new object[] { p, 0, null, null });
            int scenarios = 0;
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
                Check(full.Market.Demand > q.Demand && FullContribution(full, full.Market) > FullContribution(edition, q), "controlled large vs port");
                full.DevelopmentCost = 0;
                Check(Quote(full).Demand < full.Market.Demand, "paid team expands reach at equal review and scope");
                edition.Platform = platform;
                Near(Quote(edition).Demand, 0, "already served storefront");
                scenarios++;
            }
            GD.Print($"SALES CASE {scenarios} controlled price/review/platform scenarios");
            var tech = Services.TechManager.ResearchedTech;
            tech["cross_v1"] = tech["cross_v2"] = true;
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
            Near(Factor(original, "petition"), 1, "genre mismatch excluded");
            prior = cash.Money;
            dev.ReleaseGameDirect(original);
            SalesPhase();
            Near(cash.Money, prior, "launch/month end duplicate");
            Check(original.MonthsOnMarket == 1 && original.Market.Receipts.Count == 1, "launch only once");
            var port = dev.CreatePostReleaseContent(original, PostReleaseType.Port);
            Check(port?.Platform == Platform.Console && dev.NextPortPlatform(original) == Platform.Mobile, "different hardware reserved");
            gm.GameMonth++;
            Services.FanManager.DiehardFans = 1000;
            Call("QueueFanPetition", port.Genre, port.Theme);
            port.Phase = DevPhase.ReadyToRelease;
            prior = cash.Money;
            dev.ReleaseGameDirect(port);
            VerifyReceipt(port);
            Near(cash.Money - prior, port.Revenue, "port cash", 1);
            Near(Factor(port, "petition"), 1.4, "matching petition including after port ceiling", .001);
            Check(Services.FanManager.DiehardFans >= 1200 && typeof(GameManager).GetField("_petitionGenre", flags).GetValue(gm) == null, "petition rewarded and consumed");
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
            Check(original.Revenue-original.DevelopmentCost > port.Revenue-port.DevelopmentCost, "large production lifetime contribution exceeds port");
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
            GD.Print($"SALES PASS {_checks} checks"); GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr("SALES FAIL " + e); GetTree().Quit(1); }
    }
}
#endif
