using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed class CompetitorProjectClose
    {
        internal CompetitorFrontierClose Frontier;
        internal CompetitorAI.CompetitorDesignClose Designs;
        internal Dictionary<AIStudio, int> AnnouncedTitles;
    }

    private readonly record struct CompetitorFlagshipClose(int Month, ulong Seed, double Sdk, int Reputation,
        CompetitorAI.CompetitorDesignClose Designs);

    private readonly record struct CompetitorResearchClose(CompetitorFrontierClose Frontier, string Firm,
        string PublicLead, CompetitorWallKnowledge Knowledge, int Staff, double Cash);

    private CompetitorResearchClose ReadCompetitorResearchClose(IndustryCompetitorGovernance board,
        AIStudio studio, string firm, CompetitorProjectClose close, string publicLead)
    {
        var frontier = close.Frontier ??= ReadCompetitorFrontierClose();
        if (!frontier.Enabled || board.WallPhase != 0) return new(frontier, firm, null, default, 0, 0);
        return new(frontier, firm, publicLead, board.PilotWall.Length == 0 ? ReadCompetitorWallKnowledge(firm) : default,
            studio.EmployeeCount, studio.Money);
    }

    private CompetitorFlagshipClose ReadCompetitorFlagshipClose(AIStudio studio, double sdk, CompetitorProjectClose close)
    {
        if (close.AnnouncedTitles == null) {
            close.AnnouncedTitles = new();
            foreach (var (publisher, _, _) in _competitor.UpcomingReleases)
                close.AnnouncedTitles[publisher] = close.AnnouncedTitles.GetValueOrDefault(publisher) + 1;
        }
        if (close.AnnouncedTitles.GetValueOrDefault(studio) >= CompetitorGameStaff(studio)) return default;
        return new(GameMonth, BoardSeed, sdk, studio.Reputation,
            close.Designs ??= _competitor.ReadCompetitorDesignClose(EraGenres(), GameMonth));
    }

    private sealed class CompetitorFrontierClose
    {
        private readonly HashSet<string> _shipped;
        private readonly string[] _racing;
        private readonly Dictionary<string, double> _wallDifficulty;
        internal readonly int Month;
        internal readonly ulong Seed;
        internal readonly bool Enabled;

        internal CompetitorFrontierClose(int month, ulong seed, bool enabled, HashSet<string> shipped, string[] racing, Dictionary<string, double> wallDifficulty)
        {
            Month = month;
            Seed = seed;
            Enabled = enabled;
            _shipped = shipped;
            _racing = racing;
            _wallDifficulty = wallDifficulty;
        }

        internal double WallDifficulty(string wall) => _wallDifficulty.GetValueOrDefault(wall, 1);
        internal bool Shipped(string wall) => _shipped.Contains(wall);
        internal bool RacingAgainst(int wall, string firm) => _racing[wall] is {} racer && racer != firm;
    }

    private readonly record struct CompetitorWallKnowledge(double Fab, double Hardware, double System, double Games)
    {
        internal double At(int index) => index switch { 0 => Fab, 1 => Hardware, 2 => System, _ => Games };
    }

    private CompetitorFrontierClose ReadCompetitorFrontierClose()
    {
        var names = BoardConfig.Value.WallNames;
        var shipped = new HashSet<string>(StringComparer.Ordinal);
        var racing = new string[names.Length];
        foreach (var (wall, project) in Frontiers.Projects)
            if (project.Stage == IndustryFrontierStage.Shipped) shipped.Add(wall);
        foreach (var race in Frontiers.Races) {
            if (race.Beaten) continue;
            int index = Array.IndexOf(names, race.Wall);
            if (index < 0) continue;
            // Empty string is reserved for races with multiple owners and blocks every company.
            racing[index] = racing[index] == null || racing[index] == race.Studio ? race.Studio : "";
        }
        bool enabled = IndustryEndlessRuleEnabled("rivals");
        var difficulty = new Dictionary<string, double>(StringComparer.Ordinal);
        if (enabled) foreach (string wall in names)
            difficulty.Add(wall, IndustryFrontierResearch.FrontierWallDifficulty(WorldTechnology, wall, GameMonth));
        return new(GameMonth, BoardSeed, enabled, shipped, racing, difficulty);
    }

    private CompetitorWallKnowledge ReadCompetitorWallKnowledge(string name)
    {
        var divisions = PopulationCompany(name)?.Divisions;
        if (divisions == null) return default;
        return new(divisions.Find(static d => d.Kind == EmpireKind.Fab)?.Knowledge ?? 0,
            divisions.Find(static d => d.Kind == EmpireKind.Hardware)?.Knowledge ?? 0,
            divisions.Find(static d => d.Kind == EmpireKind.OS)?.Knowledge ?? 0,
            divisions.Find(static d => d.Kind == EmpireKind.Games)?.Knowledge ?? 0);
    }

    private static readonly Lazy<Dictionary<string, KeyValuePair<string, FrontierRoute>[]>> CompetitorWallRoutes = new(() =>
        FrontierConfig.Routes.OrderBy(static p => p.Key, StringComparer.Ordinal).GroupBy(static p => p.Value.Wall)
            .ToDictionary(static g => g.Key, static g => g.ToArray(), StringComparer.Ordinal));
}
