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
            var deliver = panel.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == Loc.Tr("proj.btn_release"));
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
            var console = dev.CreateProject("Console campaign", GameGenre.FPS, GameTheme.War, Platform.Console, 12, MarketingStrategy.LowKey, 0);
            crew = Services.TeamManager.Teams.First(dev.CanTakeProject);
            Check(dev.StartDevelopment(console, crew), "assign original console game");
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
            plannerButton.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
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
            Near(breakdown.Fee, 120500, "quote must include debt above the risk cap");
            cash.Money = 120499;
            Check(!debt.TryCommissionCleanup(breakdown.Fee) && cash.Money == 120499 && debt.GetBreakdown() == breakdown, "underfunded order mutated debt or cash");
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
                Check(!cleanup.Disabled && cleanup.Text == Loc.TrF("debt.order", breakdown.Fee) && !cleanup.Text.Contains("debt.order"), "localized desk quote");
                if (language == 0) continue;
                active.TechDebt += 1;
                cleanup.EmitSignal(BaseButton.SignalName.Pressed);
                Check(cash.Money == 200000 && active.TechDebt == 33.5f && cleanup.Text == Loc.TrF("debt.order", 121500), "stale button must requote before charging");
                cleanup.EmitSignal(BaseButton.SignalName.Pressed);
                Check(cleanup.Disabled && debt.ComputeTotalDebt() == 0 && cash.Money == 78500 && !debt.HasCrashed && debt.CrashRecoveryMonths == 0,
                    "studio cleanup must clear the complete balance and end crash recovery");
                Check(crew.Task == TeamTask.DevelopGame && crew.CurrentProject == active, "cleanup lost the interrupted assignment");
                cleanup.EmitSignal(BaseButton.SignalName.Pressed);
                Check(cash.Money == 78500 && cash.Cashbook.Count(e => e.Category == "debt_cleanup" && e.Amount == -121500) == 1,
                    "cleanup must book one charge across repeated clicks");
            }
            Load(Save());
            Check(debt.GetBreakdown().Total == 0 && cash.Money == 78500 && cash.Cashbook.Any(e => e.Category == "debt_cleanup"),
                "cleared debt, cash and ledger must survive save/load");
            GD.Print("SALES CASE studio cleanup from localized desk button, uncapped quote, crash crew recovery and save/load");
            gm.Paused = false;
            gm.ShowImportantEvent("Departure A", "Left", Colors.Orange);
            gm.ShowImportantEvent("Departure B", "Left", Colors.Orange);
            Check(gm.Paused, "important events must pause immediately");
            Panel EventDetail() => gm.UiLayer.GetChildren().OfType<Panel>().Last(w => w.Name.ToString().StartsWith("StudioEventDetail") && !w.IsQueuedForDeletion());
            foreach (string title in new[] { "Departure A", "Departure B" })
            {
                Call("RefreshStudioInboxBadge");
                var detail = EventDetail();
                Check(detail.GetMeta("desk_page_title").AsString() == title, "urgent FIFO popup");
                gm.SetStudioClockPaused(false);
                Check(gm.Paused, "clock resumed behind urgent event");
                detail.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == Loc.Tr("ui.got_it")).EmitSignal(BaseButton.SignalName.Pressed);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            gm.SetStudioClockPaused(false);
            Check(!gm.Paused, "clock did not unlock after all urgent notices were read");
            gm.Paused = true;
            gm.ShowPopup("Expiry report", "Expires", Colors.White);
            gm.QueueStudioEvent("timeless", () => true, "Still actionable", "Decision", Colors.White, GameManager.StudioOption("Choose", () => {}));
            var inboxSave = Save();
            Check(inboxSave["studioInbox"].AsArray().Any(e => (string)e["Title"] == "Expiry report"), "recent report missing from save");
            gm.GameMonth += 2;
            Call("RefreshStudioInboxBadge");
            Call("RenderStudioMessages");
            Check(!Save()["studioInbox"].AsArray().Any(e => (string)e["Title"] == "Expiry report") &&
                !gm.UiLayer.FindChildren("*", "Button", true, false).OfType<Button>().Any(b => b.Text.Contains("Still actionable")), "old entries still on the sidebar");
            Call("ShowStudioTasks");
            Check(gm.UiLayer.FindChildren("*", "Label", true, false).OfType<Label>().Any(label => label.Text.Contains("Still actionable")),
                "valid decision must still be reachable from Task guide");
            GD.Print("SALES CASE urgent popup queue pauses clock, resolved notices leave immediately, reports expire");
            var employees = Services.EmployeeManager;
            var leaver = employees.Employees.FirstOrDefault(e => e.CanLeaveVoluntarily);
            if (leaver == null) { leaver = employees.GenerateRecruit(); employees.Employees.Add(leaver); }
            int leaverId = leaver.Id;
            gm.Paused = false;
            gm.OfferStaffRetention(leaver);
            var retaining = Save();
            Load(retaining);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Call("RefreshStudioInboxBadge");
            Button Answer(string key) => EventDetail().FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == Loc.Tr(key));
            Check(gm.Paused && EventDetail().GetMeta("desk_page_title").AsString() == Loc.Tr("evt.resign_title"), "saved resignation offer missing");
            cash.Money = 14000;
            Call("RefreshStudioInboxBadge");
            Check(Answer("evt.resign_retain").Disabled, "unfunded retention offered");
            cash.Money = 16000;
            Call("RefreshStudioInboxBadge");
            var retain = Answer("evt.resign_retain");
            retain.EmitSignal(BaseButton.SignalName.Pressed); retain.EmitSignal(BaseButton.SignalName.Pressed);
            Check(cash.Money == 1000 && employees.Employees.Any(e => e.Id == leaverId), "retaining did not keep employee for one fee");
            Load(retaining);
            Call("RefreshStudioInboxBadge");
            Answer("evt.resign_letgo").EmitSignal(BaseButton.SignalName.Pressed);
            Call("RefreshStudioInboxBadge");
            Check(!employees.Employees.Any(e => e.Id == leaverId) && gm.Paused && EventDetail().GetMeta("desk_page_title").AsString() == Loc.Tr("evt.resign_gone"),
                "departure did not show the follow-up while paused");
            GD.Print("SALES CASE saved resignation decision, retain once or announce an actual departure");
            GD.Print($"SALES PASS {_checks} checks"); GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr("SALES FAIL " + e); GetTree().Quit(1); }
    }
}
#endif
