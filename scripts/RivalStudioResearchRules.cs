using System;

// NPC studio accounting only; player research has no assistant inventory.
internal static class RivalStudioResearchRules
{
    internal static int AiDrawPrice => !GameplayInterceptors.Listening(GameplayInterceptors.AiPrice) ? 3000 : (int)GameplayInterceptors.Number(
        GameplayInterceptors.AiPrice, new(), () => 3000, 0, 1000000000);
    internal const int MaxAiLevel = 5, AiTokenReward = 12;
    internal const int InventoryLimit = 1_000_000_000;

    internal static int AiSpecialist(SkillType skill) => skill switch {
        SkillType.Program or SkillType.Network => 0,
        SkillType.Art or SkillType.Audio => 1,
        _ => 2
    };

    internal static float ResearchProgressFraction(TechInfo tech, float progress) =>
        Math.Clamp(progress / Math.Max(1, tech.RequiredManMonths), 0f, 1f);

    internal static int ResearchTokenQuote(TechInfo tech, int rank, int assistant, float credit, int discountPercent)
    {
        int cost = 3 + Math.Clamp(tech.Level, 0, 8) + rank * 2;
        int baseCost = Math.Max(1, (int)Math.Ceiling(cost * (1d - credit)));
        // Preserve historical NPC quote rounding and the minimum one-token charge.
        int discount = (baseCost * discountPercent + 99) / 100;
        return !GameplayInterceptors.Listening(GameplayInterceptors.AiCost) ? Math.Max(1, baseCost - discount) : (int)GameplayInterceptors.Number(
            GameplayInterceptors.AiCost, new() { ["tech"] = tech.Id, ["rank"] = rank, ["assistant"] = assistant }, () => Math.Max(1, baseCost - discount), 1, InventoryLimit);
    }

    internal static int ResearchRollChance(TechInfo tech, int rank, int assistant, int level)
    {
        int specialty = AiSpecialist(tech.PrimarySkill) == assistant ? 8 : 0;
        int BaseChance() => Math.Clamp(82 - 4 * Math.Clamp(tech.Level, 0, 8) - 9 * rank + 5 * (level - 1) + specialty, 20, 95);
        return !GameplayInterceptors.Listening(GameplayInterceptors.AiChance) ? BaseChance() : (int)GameplayInterceptors.Number(
            GameplayInterceptors.AiChance, new() { ["tech"] = tech.Id, ["assistant"] = assistant }, () => BaseChance(), 0, 100);
    }

    internal static bool ResearchRoll(Random random, Func<int> chance) => random.Next(100) < chance();

    internal static int DrawAssistantReward(Random random)
    {
        int roll = random.Next(100);
        return roll < 96 ? roll / 32 : roll < 98 ? 3 : 4;
    }
}
