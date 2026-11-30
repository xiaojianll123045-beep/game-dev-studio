#if DEBUG
using System;
using System.Linq;
using Godot;

// Godot .NET --headless res://dev_tests/marketing/MarketingSmoke.tscn
public partial class MarketingSmoke : Node
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    public override async void _Ready()
    {
        try
        {
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.AutoSaveEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gm.Paused = true;
            gm.GameMonth = 10;
            var dev = Services.GameDevManager;
            var cash = Services.ResourceManager;
            var team = new Team { Task = TeamTask.DevelopGame };
            Services.TeamManager.Teams.Add(team);
            GameProject Project() => new() { Name = "Campaign", Phase = DevPhase.Marketing,
                MarketingStartMonth = gm.GameMonth, MarketingSprintStarted = true, MarketingSprintMonths = 5 };
            var project = team.CurrentProject = Project();
            dev.Projects.Add(project);
            Button[] Offers()
            {
                gm.Call("RenderStudioMessages");
                return gm.UiLayer.GetNode<Panel>("StudioDesk/StudioMessages")
                    .FindChildren("*", "Button", true, false).OfType<Button>()
                    .Where(b => b.Text.StartsWith("◆  ")).ToArray();
            }
            Button[] Buttons()
            {
                string title = Loc.TrF("dev.marketing_title", project.MarketingSprintMonths - project.MarketingSprintSpent);
                Press(Offers().Single(b => b.Text == "◆  " + title));
                var detail = gm.UiLayer.GetChildren().OfType<DragPanel>()
                    .Single(p => p.Visible && !p.IsQueuedForDeletion() && p.Name == "StudioEventDetail");
                var all = detail.FindChildren("*", "Button", true, false).OfType<Button>().ToArray();
                return MarketingAction.Choices.Select(choice => all.Single(button => button.Text == choice.Label)).ToArray();
            }
            static void Press(Button b) => b.EmitSignal(BaseButton.SignalName.Pressed);
            async System.Threading.Tasks.Task NextMonth()
            {
                gm.GameMonth++;
                dev.ProcessMonthlyDev(team);
                // Let a panel queued for deletion leave the tree and the next offer appear.
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                dev._Process(0);
            }
            cash.Money = cash.MonthlyExpense = cash.MarketingExpense = 0;
            dev._Process(0);
            Check(!gm.UiLayer.HasNode("StudioEventDetail"), "Marketing opened a window by itself");
            var first = Offers().Single();
            dev.ProcessMonthlyDev(team); dev._Process(0);
            Check(Offers().Single() == first, "duplicate offer in one project month");
            var buttons = Buttons();
            Check(buttons.Length == 4 && buttons[0].Disabled && buttons[1].Disabled && !buttons[2].Disabled && !buttons[3].Disabled, "zero-cash choices");
            Press(buttons[0]);
            Check(project.MonthsSpent == 0 && cash.Money == 0 && project.MarketingHype == 0, "unaffordable press consumed month");
            Press(buttons[2]); Press(buttons[2]);
            Check(project.MonthsSpent == 1 && project.MarketingHype >= 8 && cash.MonthlyExpense == 0 && cash.MarketingExpense == 0, "demo settlement");
            await NextMonth();
            float before = project.MarketingHype;
            Press(Buttons()[3]);
            Check(project.MonthsSpent == 2 && project.MarketingHype == before + 14 && cash.Money == 0 && cash.MarketingExpense == 0, "devlog settlement");
            await NextMonth();
            buttons = Buttons();
            cash.Money = 80000;
            gm.Call("RefreshStudioInboxBadge");
            Check(!buttons[0].Disabled && buttons[1].Disabled, "live affordability");
            cash.Money--;
            Press(buttons[0]);
            Check(project.MonthsSpent == 2 && cash.Money == 79999, "balance changed before press");
            cash.Money++;
            Press(buttons[0]); Press(buttons[0]);
            Check(project.MonthsSpent == 3 && cash.Money == 0 && cash.MonthlyExpense == 80000 && cash.MarketingExpense == 80000, "duplicate ad charge");
            await NextMonth();
            cash.Money = 120000;
            var expired = Buttons()[1];
            gm.GameMonth++;
            Press(expired);
            Check(project.MarketingSprintSpent == 3 && cash.Money == 120000, "stale month callback");
            dev.ProcessMonthlyDev(team);
            gm.Call("RefreshStudioInboxBadge");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            dev._Process(0);
            buttons = Buttons();
            var other = Project();
            dev.Projects.Add(other);
            team.CurrentProject = other;
            Press(buttons[1]);
            Check(project.MarketingSprintSpent == 4 && other.MarketingSprintSpent == 0 && cash.Money == 120000, "old button affected replacement project");
            team.CurrentProject = project;
            Press(buttons[1]); Press(buttons[1]);
            Check(project.Phase == DevPhase.Marketing && project.StagePlan?.Target == PlanTarget.FinalDevelopment && project.MonthsSpent == 5 && cash.Money == 0 && cash.MonthlyExpense == 200000 && cash.MarketingExpense == 200000, "final convention settlement");
            GD.Print("MARKETING PASS");
            GetTree().Quit();
        }
        catch (Exception ex) { GD.PrintErr($"MARKETING FAIL: {ex}"); GetTree().Quit(1); }
    }
}
#endif
