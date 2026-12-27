using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameDevManager
{
    internal static bool IsAiFeature(string tech) => tech?.StartsWith("ai_v", StringComparison.Ordinal) == true || tech == "ml_ai";

    internal static int MissingEngineFeatures(GameEngine engine, IEnumerable<GameComponent> components, bool online)
    {
        var required = components.Select(c => (c.RequiredTech, Physics: c.Id == "physics_play"));
        if (online) required = required.Append(("net_v1", false));
        return required.Count(r => !string.IsNullOrEmpty(r.RequiredTech) && !SupportsFeature(engine, r.RequiredTech) &&
            !(r.Physics && engine?.AppliedTechs.Contains("physics_v1") == true));
    }

    private static bool SupportsFeature(GameEngine engine, string tech)
    {
        if (engine == null) return false;
        if (engine.AppliedTechs.Contains(tech)) return true;
        int separator = tech.LastIndexOf("_v", StringComparison.Ordinal);
        return separator > 0 && int.TryParse(tech.AsSpan(separator + 2), out int level) &&
            engine.Capabilities.TryGetValue(tech[..separator], out int integrated) && integrated >= level;
    }

    internal static float EngineFitMultiplier(int missing)
    {
        var rules = ProjectReleaseRules.Settings;
        return Math.Max(rules.EngineMatchFloor, rules.EngineMatchBest - Math.Max(0, missing) * rules.EngineMissingFeaturePenalty);
    }
}
