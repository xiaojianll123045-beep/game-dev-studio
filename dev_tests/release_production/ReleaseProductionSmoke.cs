#if DEBUG
using Godot;
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Text.Json;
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
        var point = button.GetGlobalTransformWithCanvas() * (button.Size / 2);
        viewport.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
        var hovered = viewport.GuiGetHoveredControl();
        Check(hovered == button || hovered != null && button.IsAncestorOf(hovered), $"button obscured: {button.Text} (hit {hovered?.GetPath()})");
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

    private static void CheckFollowupEligibility(GameDevManager dev, ResourceManager cash)
    {
        var source = new GameProject { Name = "Follow-up source", IsReleased = true, Phase = DevPhase.Released,
            DevelopmentCost = 100_000, EstimatedMonths = 10 };
        dev.CompletedProjects.Add(source);
        cash.Money = 500_000;
        int projects = dev.Projects.Count, receipts = cash.Cashbook.Count;
        foreach (var (type, score) in new[] { (PostReleaseType.SkinDLC, 49), (PostReleaseType.Expansion, 64),
            (PostReleaseType.None, 90), (PostReleaseType.ConsoleHardware, 90) })
        {
            source.FinalScore = score;
            Check(!GameDevManager.CanCreatePostRelease(type, source) && dev.CreatePostReleaseContent(source, type) == null &&
                dev.Projects.Count == projects && cash.Money == 500_000 && cash.Cashbook.Count == receipts,
                $"ineligible follow-up ordered or charged for {type}");
        }
        foreach (var (type, score) in new[] { (PostReleaseType.SkinDLC, 50), (PostReleaseType.Expansion, 65) })
        {
            source.FinalScore = score;
            long cost = GameDevManager.GetPostReleaseCost(type, source);
            float before = cash.Money;
            Check(cost > 0 && dev.CreatePostReleaseContent(source, type) is { } followup && followup.BaseProject == source &&
                cash.Money == before - cost && cash.Cashbook.Last().Amount == -cost, $"eligible follow-up failed for {type}");
        }
        GD.Print("RELEASE PRODUCTION CASE follow-up quotes enforce score and type before charging");
    }

    private static void CheckPublishingSigning(GameManager gm, GameDevManager dev, ResourceManager cash)
    {
        var offer = new GameDevManager.PublishedDeal { GameName = "Partner launch", StudioName = "Partner studio",
            MarketingCost = 12_000, RoyaltyRate = .2f, ExpectedScore = 75, MonthsRemaining = 2, EstReleaseMonths = 1 };
        dev.PublishedGameCount = 2;
        dev.AvailableDeals.Add(offer);
        int signed = dev.PublishedGameCount, receipts = cash.Cashbook.Count;
        cash.Money = 11_999;
        Check(!dev.AcceptPublishingDeal(offer) && dev.AvailableDeals.Contains(offer) && cash.Cashbook.Count == receipts,
            "unfunded publishing offer was consumed or charged");
        cash.Money = 30_000;
        Check(dev.AcceptPublishingDeal(offer), "funded publishing offer failed");
        Check(!dev.AcceptPublishingDeal(offer) && !dev.AvailableDeals.Contains(offer), "the same publishing offer could be signed twice");
        var partner = dev.PublishedProjects.Single(p => p.GameName == offer.GameName);
        Check(dev.PublishedGameCount == signed + 1 && cash.Money == 18_000 && cash.Cashbook.Count == receipts + 1 &&
            cash.Cashbook.Last().Amount == -12_000, "publishing marketing charge or signing count");
        gm.GameMonth++;
        dev.ProcessPublishingMonthly();
        Check(partner.IsReleased && partner.MonthlyRoyaltyHistory.Count == 1 && partner.TotalRoyaltyEarned > 0 &&
            cash.Cashbook.Count == receipts + 2 && cash.Cashbook.Last().Amount == partner.TotalRoyaltyEarned,
            "signed project did not release with exactly one launch royalty");
        GD.Print("RELEASE PRODUCTION CASE publishing offer consumed and settled once");
        var label = dev.Labels.Single(l => l.Name == GameDevManager.DefaultPublishingLabelId);
        Check(label.GameCount == 1 && label.TotalScore == partner.ActualScore && label.AvgScore == partner.ActualScore,
            "the launch that founded the label was missing from its count and average");
        GD.Print("RELEASE PRODUCTION CASE founding partner launch counted by its label");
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
            foreach (string tech in new[] { "network.fixed_broadband", "media.Digital" })
                if (!gm.WorldTechnology.IsAvailable(tech))
                    gm.WorldTechnology.Record(new(tech, null, WorldTechEvidenceKind.Snapshot, "release_production", 0, "release-production/" + tech));
            var dev = Services.GameDevManager;
            var cash = gm.ResMgr;
            var fans = Services.FanManager;
            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
            var inbox = (IList)typeof(GameManager).GetField("_studioEvents", hidden).GetValue(gm);
            var inboxButton = (Button)typeof(GameManager).GetField("_inboxButton", hidden).GetValue(gm);
            bool firstVisit = true;
            async Task<DragPanel> OpenInvitation(GameProject project, string id, string title)
            {
                // Redraw for each independent choice. Earlier draws may have left same-title invitations in the inbox.
                story.SetTriggeredEvents(new());
                string drawn;
                do { drawn = story.PickReleaseEvent(project, dev); } while (drawn != null && drawn != title);
                Check(drawn == title && story.GetTriggeredEvents().Contains(id), $"missing offer {id}");
                await Frames();
                Click(inboxButton);
                await Frames();
                var center = gm.UiLayer.GetNode<DragPanel>("DesktopInbox");
                var invitation = center.FindChildren("Summary", "Button", true, false).OfType<Button>().First(b => b.TooltipText == title);
                await ScrollToAnswer(center, invitation);
                Click(invitation);
                await Frames();
                var details = invitation.GetParent().GetNode<Control>("Detail").FindChildren("*", "Button", true, false).OfType<Button>().Single();
                await ScrollToAnswer(center, details);
                Click(details);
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
            const string millionAward = "ach_buy_bug_get_game";
            const string retiredAward = "million_seller";
            var achievements = Services.AchievementManager;
            Check(AchievementV231SteamIds.ApiName(millionAward) == "1003" && !AchievementV231Progress.IsKnown(retiredAward),
                "million-copy achievement mapping");
            Check(!AchievementV231Progress.IsUnlocked(millionAward), "million-copy fixture needs an unused profile");
            using var releaseRules = JsonDocument.Parse(FileAccess.GetFileAsString("res://scripts/story_events/release_events.json"));
            int reorderCopies = releaseRules.RootElement.GetProperty("Early").GetProperty("RetailOrderCopies").GetInt32();
            int bookedCopies = 1_000_000 - reorderCopies;
            // Seed an already-booked launch below the boundary, even though gross orders reached it before refunds.
            var launchReceipt = new GameSalesReceipt(gm.GameMonth, 0, 1, 1, 1, 0, 1, 1, 1, 1,
                bookedCopies, bookedCopies * 20d, bookedCopies * 14f, null, 0, Refunds: reorderCopies);
            var nearMillion = new GameProject { Name = "Million-copy event boundary", FinalScore = 65,
                IsReleased = true, Phase = DevPhase.Released, Platform = Platform.PC, PriceModel = PriceModel.BuyToPlay,
                BugCount = 39, StabilityScore = 39, ReleaseEvidence = new() { LaunchBugs = 40 }, MonthsOnMarket = 1,
                Market = new() { UnitValue = 20, Gross = launchReceipt.Gross, LastMonth = gm.GameMonth, Receipts = [launchReceipt] } };
            nearMillion.SetBookedUnits(bookedCopies);
            dev.CompletedProjects.Add(nearMillion);
            var openStudioEvent = typeof(GameManager).GetField("_openStudioEvent", hidden);
            GameManager.StudioEventOption[] CurrentOptions()
            {
                var offer = openStudioEvent.GetValue(gm);
                return (GameManager.StudioEventOption[])offer.GetType().GetProperty("Options").GetValue(offer);
            }

            inbox.Clear();
            cash.Money = 20_000;
            var protest = await OpenInvitation(nearMillion, "crunch_protest", Loc.Tr("sim.release.crunch_protest.title"));
            var boost = protest.FindChildren("*", "Button", true, false).OfType<Button>()
                .Single(b => b.Text == Loc.Tr("sim.release.crunch_protest.optC"));
            await ScrollToAnswer(protest, boost);
            var overtime = CurrentOptions()[2];
            cash.Money = 19_999;
            Check(!overtime.Apply(), "unfunded overtime awarded a sales boost");
            await Frames();
            Check(boost.Disabled && nearMillion.Sales == bookedCopies && nearMillion.DevLog.Count == 0 &&
                nearMillion.Market.EventDemand == 1 && !AchievementV231Progress.IsUnlocked(millionAward),
                "unfunded overtime changed the project");
            cash.Money = 20_000;
            await Frames();
            Click(boost);
            Check(cash.Money == 0 && !overtime.Apply(), "overtime should settle exactly once");
            Check(nearMillion.Market.EventDemand > 1 && nearMillion.Sales == bookedCopies &&
                nearMillion.Market.Receipts.Single() == launchReceipt && nearMillion.Market.RegionalReceipts.Count == 0 &&
                !AchievementV231Progress.IsUnlocked(millionAward), "unsettled demand should never unlock the sales achievement");
            GD.Print("RELEASE PRODUCTION CASE crunch_protest/C increased demand without awarding booked sales");

            nearMillion.SetBookedUnits(1_000_000);
            achievements.OnReleaseSalesChanged(nearMillion);
            Check(!AchievementV231Progress.IsUnlocked(millionAward), "raw totals and refunded orders should never certify sales");
            nearMillion.SetBookedUnits(bookedCopies);

            inbox.Clear();
            var retail = await OpenInvitation(nearMillion, "retail_reorder", Loc.Tr("story.release.retail_reorder.title"));
            var reorder = CurrentOptions()[0];
            var accept = retail.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == reorder.Label);
            await ScrollToAnswer(retail, accept);
            int priorCashbookCount = cash.Cashbook.Count;
            Check(!AchievementV231Progress.IsUnlocked(millionAward), "retail offer awarded before settlement");
            Click(accept);
            var order = nearMillion.Market.RegionalReceipts.Single();
            Check(nearMillion.Sales == 1_000_000 && order.Units == reorderCopies && order.Net > 0 &&
                nearMillion.Market.Receipts.Single() == launchReceipt && cash.Cashbook.Count == priorCashbookCount + 1 &&
                cash.Cashbook.Last().Amount == order.Net, "real retail receipt crosses the million-copy boundary");
            // Check in the same decision, before a frame or a monthly scan can mask a missing callback.
            Check(AchievementV231Progress.IsUnlocked(millionAward) && achievements.Unlocked.Contains(millionAward) &&
                !achievements.Unlocked.Contains(retiredAward), "mapped achievement unlocked at retail settlement");
            Check(!reorder.Apply() && nearMillion.Sales == 1_000_000 && cash.Cashbook.Count == priorCashbookCount + 1,
                "retail reorder should settle exactly once");
            Check(achievements.NewUnlocks.Count(id => id == millionAward) == 1, "sales achievement should publish exactly once");
            GD.Print("RELEASE PRODUCTION CASE retail_reorder/A unlocked ach_buy_bug_get_game (Steam 1003) at 1000000 booked copies");
            CheckPublishingSigning(gm, dev, cash);
            CheckFollowupEligibility(dev, cash);
            GD.Print("RELEASE PRODUCTION PASS");
            GetTree().Quit();
        }
        catch (Exception ex) { GD.PrintErr("RELEASE PRODUCTION FAIL " + ex); GetTree().Quit(1); }
    }
}
#endif
