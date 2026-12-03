#if DEBUG
using Godot;
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

public partial class ReleaseProductionSmoke : Node
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private async Task Frames(int count = 2)
    {
        while (count-- > 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static void Click(Button button)
    {
        var viewport = button.GetViewport();
        var point = button.GetGlobalRect().GetCenter();
        viewport.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
        var hovered = viewport.GuiGetHoveredControl();
        Check(hovered == button || hovered != null && button.IsAncestorOf(hovered), $"button obscured: {button.Text}");
        foreach (bool pressed in new[] { true, false })
            viewport.PushInput(new InputEventMouseButton { Position = point, GlobalPosition = point,
                ButtonIndex = MouseButton.Left, Pressed = pressed, ButtonMask = pressed ? MouseButtonMask.Left : 0 }, true);
    }

    private async Task ScrollToAnswer(DragPanel detail, Button answer)
    {
        var choices = detail.FindChildren("*", "ScrollContainer", true, false).OfType<ScrollContainer>().Single();
        choices.EnsureControlVisible(answer);
        await Frames();
    }

    public override async void _Ready()
    {
        try
        {
            GlobalSettings.EnsureLoaded();
            GlobalSettings.SoundEnabled = false;
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gm.Paused = true;
            await Frames();
            var decline = gm.GetNode<Control>("TutorialLayer/TutorialOffer").FindChild("DeclineTutorial", true, false) as Button;
            Check(decline.IsVisibleInTree(), "new studio tutorial invitation");
            decline.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames();
            gm.GetNode<SoundManager>("SoundManager").StopBgm();

            var story = Services.StoryEvents;
            var dev = Services.GameDevManager;
            var cash = gm.ResMgr;
            var fans = Services.FanManager;
            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
            var inbox = (IList)typeof(GameManager).GetField("_studioEvents", hidden).GetValue(gm);
            var scroll = gm.UiLayer.GetNode<ScrollContainer>("StudioDesk/StudioMessages/MessageScroll");
            var rows = scroll.GetNode<VBoxContainer>("MessageRows");
            bool firstVisit = true;
            async Task<DragPanel> OpenInvitation(GameProject project, string id, string title)
            {
                // Redraw for each independent choice. Earlier draws may have left same-title invitations in the inbox.
                story.SetTriggeredEvents(new());
                var priorRows = rows.GetChildren().OfType<Button>().ToHashSet();
                string drawn;
                do { drawn = story.PickReleaseEvent(project, dev); } while (drawn != null && drawn != title);
                Check(drawn == title && story.GetTriggeredEvents().Contains(id), $"missing offer {id}");
                await Frames();
                var invitation = rows.GetChildren().OfType<Button>().Single(b => !priorRows.Contains(b) && b.TooltipText == title);
                scroll.EnsureControlVisible(invitation);
                await Frames();
                Click(invitation);
                await Frames();
                var detail = gm.UiLayer.GetNode<DragPanel>("StudioEventDetail");
                Check(gm.IsTopManagementPanel(detail) && detail.GetNode<Label>("WindowTitle").Text == title, $"{id} detail active");
                if (firstVisit)
                {
                    var guide = (AcceptDialog)detail.FindChild("PageTutorialPopup", true, false);
                    Check(guide.Visible && guide.GetMeta("guide_topic").AsString() == "inbox", "first inbox guide");
                    guide.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed);
                    await Frames();
                    firstVisit = false;
                }
                return detail;
            }

            foreach (var (id, cost) in new[] { ("ost_req", 15_000), ("collector_edition", 100_000) })
            {
                foreach (char choice in "ABC")
                {
                    var project = new GameProject { Name = $"作品 {{{id}-{choice}}}", Sales = 60_000,
                        FinalScore = 65, IsReleased = true, Phase = DevPhase.Released, Platform = Platform.All };
                    dev.CompletedProjects.Add(project);
                    cash.Money = cost;
                    var detail = await OpenInvitation(project, id, Loc.Tr($"evt.{id}.title"));
                    var offer = typeof(GameManager).GetField("_openStudioEvent", hidden).GetValue(gm);
                    var options = (GameManager.StudioEventOption[])offer.GetType().GetProperty("Options").GetValue(offer);
                    Button Answer(char letter) => detail.FindChildren("*", "Button", true, false).OfType<Button>()
                        .Single(b => b.Text == Loc.Tr($"evt.{id}.opt{letter}"));
                    var paid = Answer('A');
                    Check(!paid.Disabled, $"{id} exact funds should enable production");
                    float income = cash.MonthlyIncome, expense = cash.MonthlyExpense;
                    int entryCount = cash.Cashbook.Count, diehard = fans.DiehardFans, casual = fans.CasualFans;

                    // Lose one yuan after opening. Check both a stale UI click and the settlement callback itself.
                    cash.Money = cost - 1;
                    paid.EmitSignal(BaseButton.SignalName.Pressed);
                    Check(!options[0].Apply(), $"{id} accepted an unfunded payment");
                    await Frames();
                    Check(inbox.Contains(offer) && paid.Disabled && !Answer('B').Disabled && !Answer('C').Disabled,
                        $"{id} choices after failed payment");
                    Check(cash.Money == cost - 1 && cash.Cashbook.Count == entryCount && cash.MonthlyIncome == income &&
                        cash.MonthlyExpense == expense && fans.DiehardFans == diehard && fans.CasualFans == casual &&
                        project.DevLog.Count == 0 && project.Sales == 60_000, $"{id} failure changed state");

                    if (choice == 'A') cash.Money = cost;
                    await Frames();
                    var answer = Answer(choice);
                    Check(!answer.Disabled, $"{id}/{choice} unavailable");
                    await ScrollToAnswer(detail, answer);
                    float before = cash.Money;
                    Click(answer);
                    answer.EmitSignal(BaseButton.SignalName.Pressed);
                    Check(!inbox.Contains(offer) && options.All(option => !option.Apply()), $"{id}/{choice} settled more than once");

                    bool ost = id == "ost_req";
                    int spent = choice == 'A' ? cost : 0;
                    var (received, category) = (id, choice) switch {
                        ("ost_req", 'A') => (50_000, "ost"), ("collector_edition", 'A') => (300_000, "collector"),
                        ("collector_edition", 'B') => (80_000, "deluxe"), _ => (0, "")
                    };
                    var entries = cash.Cashbook.Skip(entryCount).ToArray();
                    Check(entries.Length == (spent > 0 ? 1 : 0) + (received > 0 ? 1 : 0) &&
                        entries.All(e => e.Detail == project.Name), $"{id}/{choice} cashbook count or project name");
                    if (spent > 0) Check(entries[0].Category == "event_production" && entries[0].Amount == -spent,
                        $"{id} production expense");
                    if (received > 0) Check(entries[^1].Category == category && entries[^1].Amount == received,
                        $"{id}/{choice} sales receipt");
                    Check(cash.Money == before - spent + received && cash.MonthlyExpense == expense + spent &&
                        cash.MonthlyIncome == income + received, $"{id}/{choice} balance or monthly totals");
                    int gainedFans = (ost && choice == 'B') ? 150 : (!ost && choice == 'A') ? 200 : 0;
                    Check(fans.DiehardFans == diehard + gainedFans && fans.CasualFans == casual &&
                        project.Sales == (ost && choice == 'C' ? 58_200 : 60_000) &&
                        project.DevLog.Single() == Loc.Tr($"sim.release.{id}.log{choice}"), $"{id}/{choice} outcome");
                    await Frames();
                    GD.Print($"RELEASE PRODUCTION CASE {id}/{choice} passed");
                }
            }
            var nearMillion = new GameProject { Name = "Million-copy event boundary", Sales = 975_000,
                FinalScore = 65, IsReleased = true, Phase = DevPhase.Released, Platform = Platform.All };
            dev.CompletedProjects.Add(nearMillion);
            cash.Money = 20_000;
            var protest = await OpenInvitation(nearMillion, "crunch_protest", Loc.Tr("sim.release.crunch_protest.title"));
            var boost = protest.FindChildren("*", "Button", true, false).OfType<Button>()
                .Single(b => b.Text == Loc.Tr("sim.release.crunch_protest.optC"));
            await ScrollToAnswer(protest, boost);
            var awards = Services.AchievementManager.Unlocked;
            Check(!awards.Contains("million_seller") && nearMillion.Sales == 975_000, "million before the event choice");
            Click(boost);
            // Check immediately so a later monthly or history scan cannot mask a missing event callback.
            Check(nearMillion.Sales == 1_004_250 && awards.Contains("million_seller"), "million at event settlement");
            GD.Print("RELEASE PRODUCTION CASE crunch_protest/C unlocked million_seller at 1004250 copies");
            GD.Print("RELEASE PRODUCTION PASS");
            GetTree().Quit();
        }
        catch (Exception ex) { GD.PrintErr("RELEASE PRODUCTION FAIL " + ex); GetTree().Quit(1); }
    }
}
#endif
