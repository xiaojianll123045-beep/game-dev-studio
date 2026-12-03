#if DEBUG
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;

internal static class MarketWitness
{
    internal static async Task Run(GameManager game)
    {
        if (SteamManager.Initialized) throw new Exception("Expected offline fixture");
        var dev = Services.GameDevManager;
        var fans = Services.FanManager;
        var ach = Services.AchievementManager;
        if (fans.TotalFans != 0) throw new Exception("Expected fresh studio with zero fans");
        var petition = typeof(GameManager).GetMethod("QueueFanPetition", BindingFlags.Instance | BindingFlags.NonPublic);
        game.Paused = true;
        GlobalSettings.AutoSaveEnabled = GlobalSettings.MusicEnabled = false;
        async Task<GameProject> Release(int titleNumber, float quality, int bugs)
        {
            var project = dev.CreateProject(true, "Market witness " + titleNumber, GameGenre.RPG, GameTheme.Modern,
                Platform.PC, 8, MarketingStrategy.LowKey, 0, scale: 1, priceModel: PriceModel.Free);
            if (project == null) throw new Exception("Plan failed");
            // The production stage is a fixture input. Review, demand, fans, sales, receipts and unlocks are live.
            project.GameplayScore = project.GraphicsScore = project.StoryScore = project.AudioScore = project.StabilityScore = project.NetworkScore = quality;
            project.BugCount = bugs;
            project.DevProgress = 1;
            project.Phase = DevPhase.Polishing;
            if (GameDevManager.NeedsPlaytestReview(project) && !dev.TryApplyPlaytest(project, PlaytestChoice.Keep)) throw new Exception("Playtest failed");
            var reason = dev.TryLaunchProject(project);
            if (reason != null || !project.IsReleased) throw new Exception("Release blocked " + reason);
            var overlay = game.UiLayer.FindChildren("*", "Button", true, false).OfType<Button>().Last(b => b.Name == "CloseReleaseReview");
            overlay.EmitSignal(BaseButton.SignalName.Pressed);
            await game.ToSignal(game.GetTree(), SceneTree.SignalName.ProcessFrame);
            return project;
        }
        int titleCount = 0;
        var first = await Release(++titleCount, 93, 51);
        GD.Print($"MARKET first title review={first.ReleaseReviewScore} bugs={first.ReleaseEvidence.LaunchBugs} fans={fans.DiehardFans} launch={first.Sales}");
        if (fans.CanHoldFanEvent(50_000)) fans.HoldFanEvent(50_000);
        while (fans.DiehardFans < 15_000_000 && titleCount < 125)
        {
            for (int month = 0; month < 6; month++)
            {
                game.GameMonth++;
                fans.MonthlyUpdate();
                dev.ProcessMonthlySales();
            }
            if (fans.CanHoldFanEvent(50_000)) fans.HoldFanEvent(50_000);
            // Stage a valid random offer. Its reward is still earned by shipping the requested game.
            if (fans.DiehardFans >= 30) petition.Invoke(game, new object[] { GameGenre.RPG, GameTheme.Modern });
            var high = await Release(++titleCount, 93, 0);
            if (titleCount % 10 == 0)
                GD.Print($"MARKET title={titleCount} review={high.ReleaseReviewScore} diehards={fans.DiehardFans} launch={high.Sales}");
        }
        int fansBeforeLaunch = fans.DiehardFans;
        var low = await Release(++titleCount, 8, 0);
        for (int age = 1; age < low.SalesLifetimeMonths; age++)
        {
            game.GameMonth++;
            dev.ProcessMonthlySales();
        }
        int best = dev.CompletedProjects.Max(project => project.Sales);
        GD.Print($"MARKET low review={low.ReleaseReviewScore} lifetime={low.Sales} price={low.PriceModel} paid_marketing={low.ReleaseEvidence.PaidMarketing} prior_fans={fansBeforeLaunch} best={best} titles={titleCount} months={low.MonthsOnMarket}");
        if (low.ReleaseReviewScore >= 30 || low.Sales <= 1_000_000 || best < 100_000_000 || low.ReleaseEvidence.PaidMarketing != false)
            throw new Exception("Expected an unpromoted low-scoring million seller and a 100-million-copy title");
        foreach (string id in new[] { "easter_regardless", "easter_crocodile_tears", "easter_free_game", "ten_million", "challenge_no_marketing", "easter_god_like", "score_95" })
            if (!ach.Unlocked.Contains(id)) throw new Exception("Expected earned achievement " + id);
        game.Endings.CheckMilestones();
        var hitEnding = VictoryManager.Endings.Single(ending => ending.Id == "ending_100m_copies");
        if (!game.Endings.Ready(hitEnding)) throw new Exception("100 million copies did not offer the ending");
    }
}
#endif
