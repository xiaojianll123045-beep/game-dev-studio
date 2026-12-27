using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private Dictionary<AiResearchLine, double> FixF23ResearchSignals(AIStudio studio, int level)
    {
        var signals = new Dictionary<AiResearchLine, double>();
        var rules = AiDifficultyRules.For(GlobalSettings.AiDecisionDifficulty);
        if (rules.ProjectWindowLeadMonths <= 0) return signals;
        IEnumerable<string> issuers = new[] { RivalPlayer };
        if (level >= 5) issuers = issuers.Concat(_competitor.OperatingStudios.Where(s => s != studio).Select(s => s.Name));
        foreach (string issuer in issuers)
        {
            var belief = ObserveCompetitorIntelligence(studio.Name, issuer);
            if (belief?.Research is { } research && research.Available <= GameMonth &&
                GameMonth - research.Month <= rules.ProjectWindowLeadMonths)
                Add(research.Direction, research.DirectionConfidence);
            if (belief?.Expo is { } expo && expo.Available <= GameMonth && expo.LastLaunchMonth >= GameMonth &&
                expo.FirstLaunchMonth - GameMonth <= rules.ProjectWindowLeadMonths)
                Add("hardware", expo.PublisherCredibility);
            if (belief?.Recruitment is { } hiring && hiring.Available <= GameMonth &&
                GameMonth - hiring.Month <= rules.ProjectWindowLeadMonths)
                Add(hiring.Direction, IntelConfig.Value.PatentAccuracy / 2);
        }
        return signals;

        void Add(string direction, double confidence)
        {
            if (FixF23ResearchLine(direction) is not { } line || !(confidence > 0)) return;
            signals[line] = Math.Max(signals.GetValueOrDefault(line), confidence);
        }
    }

    private static AiResearchLine? FixF23ResearchLine(string direction) => direction?.ToLowerInvariant() switch
    {
        "compiler" or "language" or "languages" => AiResearchLine.Language,
        "os" or "systems" or "sdk" => AiResearchLine.OperatingSystem,
        "software" => AiResearchLine.Software,
        "hardware" or "fab" or "advancedpackaging" or "architecturelab" => AiResearchLine.Hardware,
        "games" => AiResearchLine.Game,
        _ => null
    };
}
