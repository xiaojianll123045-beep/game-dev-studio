#if DEBUG
using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;

public partial class AtlasStudioEligibilityProbe : Node
{
    public override void _Ready()
    {
        try
        {
            var game = new GameManager();
            try { CompetitorAI.CheckAtlasStudioEligibility(game); }
            finally { AtlasDetachedGameCleanup.Free(game); }
            GD.Print("ATLAS_STUDIO_ELIGIBILITY PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"ATLAS_STUDIO_ELIGIBILITY FAIL {error}");
            GetTree().Quit(1);
        }
    }
}

internal static class AtlasDetachedGameCleanup
{
    internal static void Free(GameManager game)
    {
        try
        {
            // The detached fixture never runs either _Ready that would give these nodes a parent.
            var touch = game.TouchContext;
            var timerField = typeof(TouchContextInput).GetField("_timer", BindingFlags.Instance | BindingFlags.NonPublic);
            if (timerField?.GetValue(touch) is not Timer timer)
                throw new InvalidOperationException("Cannot locate the detached touch-context timer");
            timer.Free();
            touch.Free();
        }
        finally { game.Free(); }
    }
}

public partial class CompetitorAI
{
    internal static void CheckAtlasStudioEligibility(GameManager game)
    {
        using var proposalRandom = new RandomNumberGenerator { Seed = 1980 };
        ulong proposalStart = proposalRandom.State;
        var studio = new AIStudio { Name = "Atlas Studio", LastWorkSerial = 9 };
        var row = new StudioDecisionRow(1, studio.Name, AIStrategy.Balanced, AIStrategy.Balanced, null);
        var inputs = new StudioTitleInputs { Eligibility = new StudioTitleEligibility(game) };
        var candidate = default(StudioTitleCandidate) with { PlatformOffers = Array.Empty<GameManager.StudioPlatformOffer>() };
        FixF23Difficulty difficulty = FixF23DecisionRules.For(GlobalSettings.Difficulty.Normal);
        game.CheckAtlasDeferredProjectEntrypoints(studio);
        game.CheckAtlasFlagshipProposal(studio, "empty genre and theme", expected: false);
        if (PlanIndustryStudioTitle(row, candidate, 0, 1980, proposalRandom, inputs, difficulty) != null ||
            proposalRandom.State != proposalStart || inputs.ReservedTitles.Count != 0 || studio.LastWorkSerial != 9)
            throw new InvalidOperationException("Empty opening scheduled or reserved a rival title");

        var counts = new Dictionary<(GameGenre, GameTheme), int>();
        foreach (var strategy in Enum.GetValues<AIStrategy>())
            CheckAtlasConcept(new StudioTitleEligibility(game), strategy, counts, false);

        game.WorldTechnology.Record(new("genre_act", null, WorldTechEvidenceKind.Snapshot,
            "opening_snapshot", 0, "atlas/genre"));
        game.CheckAtlasFlagshipProposal(studio, "empty theme", expected: false);
        foreach (var strategy in Enum.GetValues<AIStrategy>())
            CheckAtlasConcept(new StudioTitleEligibility(game), strategy, counts, false);

        game.GameMonth = 1;
        game.WorldTechnology.Record(new("theme_modern", GameManager.PlayerTechCompany, WorldTechEvidenceKind.Actual,
            "ai_research", 1, "atlas/theme"));
        game.CheckAtlasFlagshipProposal(studio, "next month after unlock", expected: true);
        foreach (int month in new[] { 1, 241, 601, 1201 })
        {
            game.GameMonth = month;
            var available = game.EraGenres();
            if (available.Length != 1 || available[0] != GameGenre.ACT)
                throw new InvalidOperationException("Calendar alone changed genre eligibility");
            foreach (var strategy in Enum.GetValues<AIStrategy>())
                CheckAtlasConcept(new StudioTitleEligibility(game), strategy, counts, true);
        }
        game.GameMonth = 1;

        inputs.Eligibility = new StudioTitleEligibility(game);
        var resumed = PlanIndustryStudioTitle(row, candidate, 1, 1980, proposalRandom, inputs, difficulty);
        using var baselineRandom = new RandomNumberGenerator { Seed = 1980 };
        var baseline = PlanIndustryStudioTitle(row, candidate, 1, 1980, baselineRandom,
            new StudioTitleInputs { Eligibility = new StudioTitleEligibility(game) }, difficulty);
        if (resumed is not { Genre: GameGenre.ACT, Theme: GameTheme.Modern } || resumed != baseline ||
            proposalRandom.State != baselineRandom.State || inputs.ReservedTitles.Count != 1 || studio.LastWorkSerial != 9)
            throw new InvalidOperationException("The next month did not recover the first legal proposal");
    }

    private static void CheckAtlasConcept(StudioTitleEligibility eligibility, AIStrategy strategy,
        Dictionary<(GameGenre, GameTheme), int> counts, bool expected)
    {
        using var rng = new RandomNumberGenerator { Seed = 1980 };
        ulong initialState = rng.State;
        var release = new AIStudio.AIGameRelease { Genre = GameGenre.MMO, Theme = GameTheme.SciFi };
        int duration = 12;
        bool selected = eligibility.TrySelectConcept(rng, strategy, GameGenre.MMO, counts, ref release, ref duration, out _);
        if (selected != expected) throw new InvalidOperationException($"Unexpected concept eligibility for {strategy}");
        if (!selected && (rng.State != initialState || duration != 12 || release.Genre != GameGenre.MMO || release.Theme != GameTheme.SciFi))
            throw new InvalidOperationException($"An empty concept pool changed proposal state for {strategy}");
        if (selected && (rng.State == initialState || release.Genre != GameGenre.ACT || release.Theme != GameTheme.Modern))
            throw new InvalidOperationException($"The only legal zero-count combination was not selected for {strategy}");
    }
}

public partial class GameManager
{
    internal void CheckAtlasFlagshipProposal(AIStudio studio, string scenario, bool expected)
    {
        var firm = new IndustryRivalFirm { Name = studio.Name, Sdk = 1 };
        var board = new IndustryCompetitorGovernance { CompanyId = 1 };
        var choice = new IndustryCompetitorChoice("flagship", "", 3, 1, 0, false, 0);
        var originalChoice = choice;
        float cash = studio.Money;
        int reputation = studio.Reputation, staff = studio.EmployeeCount;
        long serial = studio.LastWorkSerial;
        var rival = new CompetitorAI();
        _competitor = rival;
        try
        {
            // Ensure the ordinary prototype-confidence gate passes once the market has a legal design.
            studio.Reputation = 100;
            studio.EmployeeCount = 1;
            var close = new CompetitorProjectClose();
            bool approved = ReadGovernedProjectPlan(board, firm, studio, ref choice, cash, out var plan, close: close);
            if (approved != expected || (close.Designs != null) != expected ||
                (expected ? plan?.GenreBucket != (int)GameGenre.ACT : plan != null) ||
                choice != originalChoice || studio.Money != cash || studio.LastWorkSerial != serial ||
                board.ModuleBucket != 0 || Industry.Competitors.Firms.Count != 0 || rival.UpcomingReleases.Count != 0)
                throw new InvalidOperationException($"Unexpected pre-signing flagship state: {scenario}");
        }
        finally
        {
            studio.Reputation = reputation;
            studio.EmployeeCount = staff;
            _competitor = null;
            rival.Free();
        }
    }

    internal void CheckAtlasDeferredProjectEntrypoints(AIStudio studio)
    {
        _calendar = new(0, 0, 1980, StudioScenarioKind.Industry);
        int delegatedYear = Gov.LastDelegationYear;
        if (QueueCompetitorFlagship(new IndustryRivalFirm { Name = studio.Name }, studio, 0) ||
            DeliverDelegatedGame(new EmpireFrame(), new EmpireDivision(), new EmpireDivisionDirection()) ||
            Gov.LastDelegationYear != delegatedYear || Gov.DelegatedProjects.Count != 0 || studio.LastWorkSerial != 9)
            throw new InvalidOperationException("Empty opening committed a flagship or delegated title");
    }
}
#endif
