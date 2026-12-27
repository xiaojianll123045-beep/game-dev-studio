#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

public partial class SprintSmoke : Node
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    public override async void _Ready()
    {
        try
        {
            GlobalSettings.TutorialCompleted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gm.GetNode<TutorialManager>("TutorialManager").SkipAll();
            gm.FindChildren("FounderStart", "Button", true, false).OfType<Button>().FirstOrDefault()?.EmitSignal(BaseButton.SignalName.Pressed);
            gm.CloseAll();
            gm.Paused = true;
            gm.GetNode<SoundManager>("SoundManager").StopBgm();
            var sprint = gm.GetNode<SprintSystem>("SprintSystem");
            var dev = Services.GameDevManager;
            var team = new Team { Task = TeamTask.DevelopGame, Members = new() { new Employee() } };
            Services.TeamManager.Teams.Add(team);
            GameProject Fresh() => team.CurrentProject = new GameProject { Name = "Sprint", Phase = DevPhase.Developing };
            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
            const BindingFlags saved = BindingFlags.NonPublic | BindingFlags.Static;
            var stack = (Stack<Panel>)typeof(GameManager).GetField("_openPanels", hidden).GetValue(gm);
            void Offer() => typeof(GameManager).GetMethod("QueueSprintPlanning", hidden).Invoke(gm, new object[] { team });
            void Answer(int index)
            {
                var events = (System.Collections.IEnumerable)typeof(GameManager).GetField("_studioEvents", hidden).GetValue(gm);
                var message = events.Cast<object>().Last(e => (string)e.GetType().GetProperty("Key").GetValue(e) == $"sprint:{team.GetHashCode()}");
                var options = (GameManager.StudioEventOption[])message.GetType().GetProperty("Options").GetValue(message);
                typeof(GameManager).GetMethod("OpenStudioEventDetail", hidden).Invoke(gm, new[] { message });
                Check(typeof(GameManager).GetField("_openStudioEvent", hidden).GetValue(gm) == message, $"could not open inbox invitation, modal={gm.IsAnyModalOpen}, windows={stack.Count}");
                typeof(GameManager).GetMethod("ApplyStudioEventOption", hidden).Invoke(gm, new object[] { message, options[index] });
            }
            void Open() => Answer(0);
            JsonObject Save(GameProject p) => JsonNode.Parse((string)typeof(GameManager).GetMethod("SerializeProj", saved).Invoke(null, new object[] { p })).AsObject();
            GameProject Load(JsonObject json) => (GameProject)typeof(GameManager).GetMethod("DeserializeProj", saved).Invoke(null, new object[] { JsonSerializer.SerializeToElement(json) });
            static Button ButtonOn(Panel panel, string key) => panel.GetChildren().OfType<Button>().Single(b => b.Text == Loc.Tr(key));
            static void Press(Button button) => button.EmitSignal(BaseButton.SignalName.Pressed);

            var lower = new Panel();
            gm.PushPanel(lower);
            int depth = stack.Count;
            bool modal = gm.IsAnyModalOpen;
            var p = Fresh();
            Check(sprint.ShouldPlanSprint(team) && Load(Save(p)).CanAskDirection, "fresh project lost its offer");
            Offer(); Open();
            typeof(GameManager).GetMethod("ShowSprintPlanning", hidden).Invoke(gm, new object[] { team });
            var panel = stack.Peek();
            Check(stack.Count == depth + 1 && panel != lower && gm.IsAnyModalOpen == modal, "opening changed the lower stack or opened twice");
            var pending = Load(Save(p));
            Check(!pending.CanAskDirection && !pending.SprintPanelOpen && pending.LastSprintMonth < 0, "save while choosing restored an offer or a settlement");
            var boxes = panel.FindChildren("*", "CheckBox", true, false).OfType<CheckBox>().ToArray();
            CheckBox Box(string key) => boxes[SprintDefinitions.AllTasks.FindIndex(t => t.Key == key)];
            var combat = Box("core_combat"); var levels = Box("core_levels");
            var confirm = ButtonOn(panel, "sprint.confirm");
            bool Points(int n) => panel.GetChildren().OfType<Label>().Any(l => l.Text == Loc.TrF("sprint.points", $"{n}/4", 0));
            Check(Points(4) && confirm.Disabled, "initial budget");
            combat.ButtonPressed = true;
            for (int i = 0; i < 5; i++) levels.ButtonPressed = true; // rejected 3-point task with only one point left
            combat.EmitSignal(BaseButton.SignalName.Toggled, true);
            Check(!levels.ButtonPressed && Points(1), "rejected or duplicate toggle credited points");
            combat.ButtonPressed = false;
            combat.EmitSignal(BaseButton.SignalName.Toggled, false);
            Check(Points(4) && confirm.Disabled, "unchecking refunded twice");
            combat.ButtonPressed = true;
            Box("content_music").ButtonPressed = true;
            Check(Points(0) && !confirm.Disabled, "exact budget");
            int before = 0, after = 0;
            var task = SprintDefinitions.AllTasks.First(t => t.Key == "core_combat");
            ModAPI.RegisterActionHook(ModAPI.GameHook.BeforeSprint, () => { if (++before == 1) sprint.ExecuteSprint(team, new() { task }); });
            ModAPI.RegisterActionHook(ModAPI.GameHook.AfterSprint, () => after++);
            Press(confirm); Press(confirm);
            sprint.ExecuteSprint(team, new() { task });
            Check(stack.Count == depth && stack.Peek() == lower && gm.IsAnyModalOpen == modal, "confirm popped the lower panel");
            Check(before == 1 && after == 1 && p.MonthsSpent == 3 && p.LastSprintMonth == 3 && p.DevLog.Single() == Loc.TrF("sim.sprint.record", 2, p.DevProgress) &&
                Mathf.IsEqualApprox(p.DevProgress, 0.10f) && p.GameplayScore == 4 && p.AudioScore == 2.5f && p.BugCount == 3, "duplicate or incorrect settlement");
            p.MonthsSpent += 6;
            Check(!sprint.ShouldPlanSprint(team) && !Load(Save(p)).CanAskDirection, "later month or reload offered sprint again");

            foreach (bool escape in new[] { false, true })
            {
                p = Fresh(); Offer(); Open(); panel = stack.Peek();
                if (escape) gm._Input(new InputEventKey { Pressed = true, Keycode = Key.Escape });
                else Press(ButtonOn(panel, "ui.close"));
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Check(p.SprintPlanningPending, "closing the panel lost the inbox invitation");
                Answer(1);
                Offer();
                Check(!p.SprintPlanningPending && stack.Count == depth && stack.Peek() == lower && !lower.IsQueuedForDeletion() &&
                    gm.IsAnyModalOpen == modal && p.MonthsSpent == 0 && !Load(Save(p)).CanAskDirection, "dismissal lost lower panel, settled, or offered again");
            }
            p = Fresh(); Offer(); Open(); panel = stack.Peek();
            panel.FindChildren("*", "CheckBox", true, false).OfType<CheckBox>().First().ButtonPressed = true;
            var replacement = Fresh();
            Press(ButtonOn(panel, "sprint.confirm"));
            Check(p.LastSprintMonth < 0 && replacement.CanAskDirection && before == 1, "stale confirmation crossed projects");
            var music = SprintDefinitions.AllTasks.First(t => t.Key == "content_music");
            sprint.ExecuteSprint(team, new() { music, music });
            sprint.ExecuteSprint(team, new() { task, SprintDefinitions.AllTasks.First(t => t.Key == "core_levels") });
            Check(replacement.CanAskDirection && before == 1, "invalid plan consumed an offer");

            // Restrict standup to the two direction choices, making the random pick deterministic in kind.
            Services.ResourceManager.Inspiration = 0;
            gm.GameMonth += 6;
            typeof(GameDevManager).GetMethod("TriggerMonthlyStandup", hidden).Invoke(dev, new object[] { replacement, team });
            Check(replacement.DirectionPrompted && !sprint.ShouldPlanSprint(team), "standup and sprint did not share the offer");
            p = Fresh();
            typeof(GameDevManager).GetMethod("TriggerMidDevDecision", hidden).Invoke(dev, new object[] { p, "early" });
            Check(p.DirectionPrompted && !Load(Save(p)).CanAskDirection, "mid-development offer was not claimed before queuing");
            var legacy = Save(p);
            legacy.Remove("directionPrompted"); legacy.Remove("lastSprint");
            Check(!Load(legacy).CanAskDirection, "ambiguous in-flight legacy project re-prompted");
            legacy["phase"] = (int)DevPhase.Planning;
            var planned = Load(legacy); planned.Phase = DevPhase.Developing;
            Check(planned.CanAskDirection, "unstarted legacy project lost offer");
            legacy["phase"] = (int)DevPhase.Developing; legacy["lastSprint"] = 0; legacy["directionPrompted"] = false;
            Check(!Load(legacy).CanAskDirection, "legacy settlement ignored");
            GD.Print("SPRINT PASS");
            gm.GetNode<SoundManager>("SoundManager").StopBgm();
            gm.QueueFree();
            await ToSignal(GetTree().CreateTimer(.5), SceneTreeTimer.SignalName.Timeout);
            GetTree().Quit();
        }
        catch (Exception ex) { GD.PrintErr($"SPRINT FAIL: {ex}"); GetTree().Quit(1); }
    }
}
#endif
