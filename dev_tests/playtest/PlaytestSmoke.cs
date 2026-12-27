#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using Godot;

// Run the Debug build with Godot .NET --headless res://dev_tests/playtest/PlaytestSmoke.tscn
public partial class PlaytestSmoke : Node
{
    private int _checks;
    private void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        _checks++;
    }

    public override async void _Ready()
    {
        string slot = Path.Combine(Path.GetTempPath(), $"playtest-{Guid.NewGuid():N}.json");
        try
        {
            GlobalSettings.EnsureLoaded();
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.AutoSaveEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated = true;
            gm.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            gm.GetNode<TutorialManager>("TutorialManager").LoadProgress(-1, completed: true);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var dev = Services.GameDevManager;
            var res = Services.ResourceManager;
            var teams = Services.TeamManager.Teams;
            Services.AchievementManager.Unlocked.UnionWith(Services.AchievementManager.AllAchievements.Select(a => a.Id));
            gm.GetNode<SoundManager>("SoundManager").StopBgm();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var build = typeof(GameManager).GetMethod("BuildSaveJson", flags);
            var load = typeof(GameManager).GetMethod("LoadGame", flags, new[] { typeof(string) });
            void Load(JsonObject doc)
            {
                File.WriteAllText(slot, doc.ToJsonString());
                Check((bool)load.Invoke(gm, new object[] { slot }), "fixture save did not load");
            }
            // The monitor's month-end test advances October into the November launch window.
            gm.GameMonth = 9;
            gm.MonthProgress = 0;
            // This older scenario needs online services and mobile ports at its original month indices.
            var legacyStudio = JsonNode.Parse((string)build.Invoke(gm, null)).AsObject();
            legacyStudio["meta"].AsObject().Remove("CampaignStartYear");
            legacyStudio.Remove("industryCampaign");
            legacyStudio.Remove("business");
            Load(legacyStudio);
            Check(!gm.HasIndustryCampaign && gm.EraOnline && gm.EraPlatform(Platform.Mobile), "legacy studio capabilities missing");
            // Exercise the same wizard entry the workbench opens, in both locales.
            for (int lang = 0; lang <= 1; lang++)
            {
                gm.Paused = lang == 1;
                Loc.SetLang(lang);
                var wizard = new GameDevPopup(gm);
                gm.SetDevPopup(wizard);
                wizard.Show();
                wizard.RenderStep0_SelectProject();
                var panel = gm.UiLayer.GetChildren().OfType<Panel>().Last();
                Button ButtonNamed(string title) => panel.FindChildren("*", "Button", true, false)
                    .OfType<Button>().Last(x => x.Text == title);
                ButtonNamed(GameInitialUnlocks.StartGenres[0].Name()).EmitSignal(BaseButton.SignalName.Pressed);
                ButtonNamed(GameInitialUnlocks.StartThemes[0].Name()).EmitSignal(BaseButton.SignalName.Pressed);
                ButtonNamed(Loc.Tr("dev.next_step")).EmitSignal(BaseButton.SignalName.Pressed);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var name = (LineEdit)panel.FindChild("ProjectName", true, false);
                var budget = (LineEdit)panel.FindChild("MarketingBudget", true, false);
                var online = (CheckBox)panel.FindChild("OnlineServices", true, false);
                Check(!online.ButtonPressed, "network services should be opt-in");
                var upfrontCost = panel.FindChild("ProjectUpfrontCost", true, false) as Label;
                Check(budget.Text == "0" && upfrontCost?.Text == PlaytestText.Get("plan.free", res.Money), "project should be free to start by default");
                online.ButtonPressed = lang == 1;
                var create = ButtonNamed(Loc.Tr("dev.create_assign"));
                var cards = panel.FindChild("PlanningColumns", true, false).GetChildren().OfType<PanelContainer>().ToArray();
                Check(cards.Length == 2 && cards[0].Size.X > 400 && cards[1].GlobalPosition.X >= cards[0].GetGlobalRect().End.X,
                    "planning columns: " + string.Join(", ", cards.Select(x => x.GetGlobalRect())) + " panel: " + panel.GetGlobalRect());
                Check(create.GetGlobalRect().End.Y <= panel.GetGlobalRect().End.Y && !string.IsNullOrWhiteSpace(name.Text) && name.Text == name.PlaceholderText,
                    "default title or pinned confirmation missing");
                string snapshotDir = OS.GetEnvironment("PLAYTEST_SCREENSHOTS");
                if (!string.IsNullOrEmpty(snapshotDir))
                {
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    GetViewport().GetTexture().GetImage().SavePng(Path.Combine(snapshotDir, $"planning-{lang}.png"));
                }
                int count = dev.Projects.Count;
                int entries = res.Cashbook.Count;
                res.Money = 10000;
                budget.Text = "15000"; budget.EmitSignal(LineEdit.SignalName.TextChanged, budget.Text);
                create.EmitSignal(BaseButton.SignalName.Pressed);
                Check(create.Disabled && count == dev.Projects.Count && res.Money == 10000 && res.Cashbook.Count == entries,
                    "broke wizard created a project, took money, or logged a rejected charge");
                int payment = lang == 0 ? 0 : 1000;
                budget.Text = payment.ToString(); budget.EmitSignal(LineEdit.SignalName.TextChanged, budget.Text);
                name.Text = lang == 1 ? "  Paper Harbour  " : "";
                string expectedName = lang == 1 ? "Paper Harbour" : name.PlaceholderText;
                create.EmitSignal(BaseButton.SignalName.Pressed);
                create.EmitSignal(BaseButton.SignalName.Pressed);
                var project = dev.Projects.Last();
                Check(dev.Projects.Count == count + 1 && project.Name == expectedName && res.Money == 10000 - payment && project.MarketingBudget == payment && project.OnlineServices == (lang == 1),
                    "wizard title / single marketing charge");
                Check(res.Cashbook.Count == entries + (payment > 0 ? 1 : 0), "free project or duplicate confirm added a transaction");
                if (payment > 0)
                {
                    var entry = res.Cashbook.Last();
                    Check(entry.Category == "project_marketing" && entry.Detail == project.Name && entry.Day == gm.BusinessDay &&
                        entry.Amount == -payment && entry.Balance == res.Money, "project payment cashbook details");
                    gm.Call("ShowFinancePanel");
                    var cashbook = gm.UiLayer.FindChild("Cashbook", true, false);
                    var rows = cashbook.FindChild("CashbookRows", true, false);
                    bool HasEntry() => rows.FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.Text.Contains(project.Name));
                    Check(HasEntry(), "project payment missing from displayed ledger");
                    var filter = cashbook.FindChild("CashbookFilter", true, false) as OptionButton;
                    filter.Select(2);
                    filter.EmitSignal(OptionButton.SignalName.ItemSelected, 2L);
                    Check(!HasEntry(), "expense showed under the income filter");
                    filter.Select(1);
                    filter.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
                    Check(HasEntry(), "expense missing under the expense filter");
                    gm.CloseManagementPanel((Panel)cashbook.GetParent().GetParent().GetParent());
                }
                ButtonNamed(Loc.Tr("dev.assign_dev")).EmitSignal(BaseButton.SignalName.Pressed);
                var assigned = teams.Single(t => t.CurrentProject == project);
                Check(assigned.Task == TeamTask.DevelopGame && project is { Phase: DevPhase.ConceptPlanning, StagePlan.Target: PlanTarget.Concept },
                    "team assignment did not open concept planning");
                var plan = project.StagePlan;
                if (plan.PlannerId > 0) ButtonNamed(Loc.Tr("stage_plan.reassign")).EmitSignal(BaseButton.SignalName.Pressed);
                var picker = (OptionButton)panel.FindChild("StagePlanner", true, false);
                int candidate = Enumerable.Range(1, picker.ItemCount - 1).FirstOrDefault(i => !picker.IsItemDisabled(i));
                Check(candidate > 0, "no eligible concept planner in the crew");
                picker.Select(candidate);
                picker.EmitSignal(OptionButton.SignalName.ItemSelected, candidate);
                var confirm = (Button)panel.FindChild("AssignStagePlan", true, false);
                Check(plan.PlannerId == 0 && !confirm.Disabled && project.DevProgress == 0,
                    "concept planning progressed before confirming a planner");
                confirm.EmitSignal(BaseButton.SignalName.Pressed);
                Check(assigned.Members.Any(member => member.Id == plan.PlannerId), "concept planning did not book a crew member");
                var clock = gm.UiLayer.GetNode<Button>("DesktopTaskbar/Clock/ToggleTime");
                Check(gm.Paused == (lang == 1), $"progress page ignored the clock state during concept planning: lang={lang} paused={gm.Paused} isModal={gm.IsAnyModalOpen}");
                if (gm.Paused) clock.EmitSignal(BaseButton.SignalName.Pressed);
                int planningStartDay = gm.SettledBusinessDays;
                float beforeTick = gm.MonthProgress;
                gm._Process(1);
                Check(!gm.Paused && gm.MonthProgress > beforeTick, "remaining on the progress page froze the calendar");
                clock.EmitSignal(BaseButton.SignalName.Pressed);
                float frozen = gm.MonthProgress;
                gm._Process(1);
                Check(gm.Paused && gm.MonthProgress == frozen, "pause in the monitor did not stop time");
                clock.EmitSignal(BaseButton.SignalName.Pressed);
                gm.Call("TogglePauseMenu");
                clock.EmitSignal(BaseButton.SignalName.Pressed);
                Check(gm.Paused, "clock button bypassed the pause menu");
                gm.Call("ClosePauseMenu");
                Check(!gm.Paused, "closing the pause menu changed the player's clock preference");
                for (int tick = 0; tick < 14 && project.Phase == DevPhase.ConceptPlanning; tick++)
                    gm._Process(1);
                Check(project.Phase == DevPhase.Developing && project.StagePlan == null && project.ConceptFunBonus > 0 &&
                    project.ConceptApprovedDay > planningStartDay && assigned.CurrentProject == project,
                    "completed concept planning did not start development with the assigned crew");
                if (lang == 0)
                {
                    // Continue a settled sprint so the next month runs ordinary production.
                    project.LastSprintMonth = project.MonthsSpent;
                    project.DirectionPrompted = true;
                    res.Money = 500000;
                    int month = gm.GameMonth;
                    gm.MonthProgress = 0.99f;
                    gm._Process(0.5);
                    Check(gm.GameMonth == month + 1 && project.DevProgress > 0 && panel.IsInsideTree(),
                        "an open monitor did not advance production at month-end");
                    panel.GetNode<Godot.Timer>("ProjectStatusRefresh").EmitSignal(Godot.Timer.SignalName.Timeout);
                    var date = gm.UiLayer.GetNode<Label>("DesktopTaskbar/Clock/StudioClockDate");
                    Check(date.Text == $"{gm.CalendarYearAt(gm.GameMonth):0000}/{gm.MonthInYear:00}/01",
                        "monitor failed to refresh the date at month-end");
                }
                assigned.CurrentProject = null; assigned.Task = TeamTask.None;
                dev.Projects.Remove(project);
                gm.CloseAll();
            }
            GameProject Candidate(DevPhase phase) => new() { Name = "Twin", Phase = phase, DevProgress = 0.5f,
                BugCount = 9, StabilityScore = 35, GameplayScore = 45, GraphicsScore = 40, Scale = 0.5f, SuggestedPrice = 20 };
            var a = Candidate(DevPhase.Developing);
            var b = Candidate(DevPhase.ReadyToRelease);
            var c = Candidate(DevPhase.Testing);
            dev.Projects.AddRange(new[] { a, b, c });
            a.DevProgress = 0.499f;
            Check(!GameDevManager.NeedsPlaytestReview(a), "premature checkpoint");
            a.DevProgress = 0.5f;
            Check(GameDevManager.NeedsPlaytestReview(a) && GameDevManager.NeedsPlaytestReview(b) && GameDevManager.NeedsPlaytestReview(c), "crossing / legacy candidates");
            c.PostRelease = PostReleaseType.Port;
            Check(!GameDevManager.NeedsPlaytestReview(c), "post-release content offered review");
            c.PostRelease = PostReleaseType.None;
            res.Money = 14999;
            Check(!dev.TryApplyPlaytest(a, PlaytestChoice.Rework) && a.Playtest == null && a.BugCount == 9 && res.Money == 14999, "failed payment mutated the project");
            res.Money = 50000;
            Check(dev.TryApplyPlaytest(a, PlaytestChoice.Trim) && Mathf.IsEqualApprox(a.DevProgress, 0.58f) && a.BugCount == 3 && res.Money == 50000, "trim effects");
            float expense = res.OutsourceExpense;
            Check(dev.TryApplyPlaytest(b, PlaytestChoice.Rework) && b.StabilityScore == 45 && b.BugCount == 5 && b.DevelopmentCost == 15000 && res.Money == 35000 && res.OutsourceExpense - expense == 15000, "paid final rework");
            Check(!dev.TryApplyPlaytest(b, PlaytestChoice.Rework) && !dev.CanReleaseNow(b), "repeat / same-month release");
            dev.ReleaseGameDirect(b);
            Check(!b.IsReleased && dev.CompletedProjects.Count == 0, "release bypassed validation hold");
            var early = Candidate(DevPhase.Developing);
            dev.Projects.Add(early);
            early.GraphicsScore = 12; early.BugCount = 0;
            Check(dev.TryApplyPlaytest(early, PlaytestChoice.Rework) && Mathf.IsEqualApprox(early.DevProgress, 0.42f) && early.GraphicsScore == 22, "early feature rework");
            teams.Add(new Team { Name = "QA Team", Task = TeamTask.DevelopGame, CurrentProject = a });

            // Real shortcut routes an undecided candidate to its own status panel. Click the actual button.
            Loc.SetLang(1);
            dev.ReleaseGameDirect(c);
            var keep = gm.UiLayer.FindChildren("*", "Button", true, false).OfType<Button>().First(x => x.Text == PlaytestText.Get("Keep"));
            keep.EmitSignal(BaseButton.SignalName.Pressed);
            Check(c.Playtest?.Choice == PlaytestChoice.Keep && c.BugCount == 9 && !c.IsReleased, "focused detail selected another project");
            gm.CloseAll();
            string report = dev.RunQATest(c);
            int bugs = c.BugCount;
            float stability = c.StabilityScore;
            Check(report.Contains("QA report") && report == dev.RunQATest(c) && bugs == c.BugCount && stability == c.StabilityScore, "repeat QA / English report");
            Loc.SetLang(0);
            Check(dev.GetQAReport(c).Contains("QA 报告") && PlaytestText.Get("Rework") == "定向返工", "Chinese report and decision labels");

            var data = JsonNode.Parse((string)build.Invoke(gm, null)).AsObject();
            Check(data["modData"]?["core.playtest.v1"] != null, "main save omitted the extension");
            Load(data);
            a = dev.Projects[0]; b = dev.Projects[1]; c = dev.Projects[2];
            Check(a.Playtest?.Choice == PlaytestChoice.Trim && b.Playtest?.Choice == PlaytestChoice.Rework && c.Playtest?.Choice == PlaytestChoice.Keep, "same-name receipts crossed");
            Check(teams.Last().CurrentProject == a && b.DevelopmentCost == 15000 && b.StabilityScore == 45 && res.Money == 20000, "identity / cost / double-applied effects after load");
            Check(!dev.CanReleaseNow(b) && dev.GetQAReport(c).Contains("QA 报告"), "QA snapshot or hold lost");
            gm.GameMonth++;
            Check(dev.CanReleaseNow(b), "calendar hold failed to expire");
            dev.ReleaseGameDirect(b);
            Check(b.IsReleased && b.Revenue > 0 && dev.CompletedProjects.Count == 1, "unassigned final candidate failed release");
            float afterRelease = res.Money;
            dev.ReleaseGameDirect(b);
            Check(res.Money == afterRelease && dev.CompletedProjects.Count == 1 && !GameDevManager.NeedsPlaytestReview(b), "duplicate settlement");
            data.Remove("modData");
            Load(data);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(dev.Projects.All(p => p.Playtest == null) && GameDevManager.NeedsPlaytestReview(dev.Projects[1]), "legacy slot inherited a choice");
            Check(teams.Last().CurrentProject == dev.Projects[0], "legacy team split from project list");
            // Ship a full game and then its actual port in the same holiday window. Verify the
            // cash ledger, previews and platform reservations through a real save/load round trip.
            var large = new GameProject { Name = "Launch balance", Genre = GameGenre.SIM, Platform = Platform.PC,
                Theme = GameTheme.Modern, Scale = 1, DevelopmentCost = 500000, SuggestedPrice = 40,
                GameplayScore = 80, GraphicsScore = 80, AudioScore = 80, StabilityScore = 80,
                NetworkScore = 80, StoryScore = 80, Phase = DevPhase.ReadyToRelease };
            large.FinalScore = 80;
            float reach = GameDevManager.ProductionReach(large);
            large.FinalScore = 30;
            Check(reach > 1.5f && GameDevManager.ProductionReach(large) == 1f, "investment rewarded without regard to quality");
            dev.Projects.Add(large);
            dev.TryApplyPlaytest(large, PlaytestChoice.Keep);
            dev.ReleaseGameDirect(large);
            Check(large.IsReleased && large.Sales > 0 && large.Revenue == large.Sales * 28f,
                "launch timing / actual unit count not reflected in original receipts");
            Check(dev.NextPortPlatform(large) == null, "port offered on original or locked platform");
            Check(Services.TechManager.UnlockModTechnology("cross_v1"), "console research fixture");
            long quote = GameDevManager.GetPostReleaseCost(PostReleaseType.Port, large);
            res.Money = quote - 1;
            Check(dev.CreatePostReleaseContent(large, PostReleaseType.Port) == null && res.Money == quote - 1, "failed port billed");
            res.Money = quote;
            var port = dev.CreatePostReleaseContent(large, PostReleaseType.Port);
            Check(port?.Platform == Platform.Console && res.Money == 0 && quote == 100000 && port.DevelopmentCost == quote,
                "port failed to reserve a new platform at quoted price");
            Check(dev.NextPortPlatform(large) == null && dev.CreatePostReleaseContent(large, PostReleaseType.Port) == null,
                "duplicate in-flight port");
            large.OnlineServices = true;
            Load(JsonNode.Parse((string)build.Invoke(gm, null)).AsObject());
            large = dev.CompletedProjects.Single(p => p.Name == "Launch balance");
            port = dev.Projects.Single(p => p.BaseProject == large && p.PostRelease == PostReleaseType.Port);
            Check(dev.NextPortPlatform(large) == null && port.DevelopmentCost == quote && large.OnlineServices && !port.OnlineServices, $"port reload next={dev.NextPortPlatform(large)}, cost={port.DevelopmentCost}/{quote}, online={large.OnlineServices}/{port.OnlineServices}, platform={large.Platform}/{port.Platform}");
            port.Phase = DevPhase.ReadyToRelease;
            dev.ReleaseGameDirect(port);
            Check(port.IsReleased && port.Sales > 0 && port.Sales <= large.Sales * 0.55 &&
                port.Revenue == (float)Math.Round(port.Sales * (double)port.SuggestedPrice * .65, MidpointRounding.AwayFromZero), "port audience or sales ledger wrong");
            Check(dev.NextPortPlatform(port) == null, "recursive port offered");
            Check(Services.TechManager.UnlockModTechnology("cross_v2"), "mobile research fixture");
            Check(dev.NextPortPlatform(large) == Platform.Mobile, "second distinct platform unavailable");
            Check(GameDevManager.GetPostReleaseCost(PostReleaseType.Port, new GameProject { Scale = 1 }) > 0,
                "legacy port with no cost history was free");
            GD.Print($"RELEASE BALANCE PASS | original {large.Sales} units / {large.Revenue:F0} first-month net | port {port.Sales} units / {port.Revenue:F0} first-month net");
            GD.Print($"PLAYTEST PASS ({_checks} checks)");
            gm.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr($"PLAYTEST FAIL: {e}"); GetTree().Quit(1); }
        finally { if (File.Exists(slot)) File.Delete(slot); }
    }
}
#endif
