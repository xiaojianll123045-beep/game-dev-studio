using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

public sealed partial class DesignBlueprint
{
    // Zero is the original API/save format. Only a new campaign wizard opts in.
    public int CreativeRulesVersion { get; set; }
    public const int PrecisionTrials = 64;
    internal const int StarterPair = PrecisionTrials | Permadeath;
    internal bool Creative => CreativeRulesVersion == 1;
    internal int FeatureCount => BitOperations.PopCount((uint)ModuleMask);
    internal bool ValidFeatureCount => FeatureCount is >= 2 and <= 4;

    // Each bit represents a distinct play style. These authored pairings supplement the
    // same-tag component bonuses already booked by GameComponentDB.ComputeSynergies.
    internal sealed record Pair(int Features, int Innovation, int Fun, string TesterKey);
    private static readonly Pair[] Pairs = {
        new(Permadeath | EnvironmentalNarrative, 10, 6, "clues"),
        new(LocalCoop | Permadeath, -8, -10, "spectator"),
        new(PrecisionTrials | PhysicsShortcuts, -6, -8, "collision"),
        new(LargeMaps | EnvironmentalNarrative, 6, 5, "landmarks"),
        new(PrecisionTrials | Permadeath, 4, 3, "retry"),
        new(GarageScrolling | PrecisionTrials, 5, 4, "scroll")
    };
    internal IEnumerable<Pair> Reactions => Creative ? Pairs.Where(pair => Has(pair.Features)) : Array.Empty<Pair>();
    internal int Innovation => Reactions.Sum(pair => pair.Innovation);
    internal int CombinationFun => Reactions.Sum(pair => pair.Fun);
    internal int ReviewAdjustment => Engineering == null ? Innovation / 2 : -MarketFatigue;

    internal string Testimony() => string.Join("\n", Reactions.OrderByDescending(pair => Math.Abs(pair.Fun)).Take(2)
        .Select(pair => Loc.Tr("creative.test." + pair.TesterKey)));
    internal string ReviewText()
    {
        if (Engineering != null) return EngineeringText.Get("market", MarketFatigue, SignedComplexity, SignedComplexityCap);
        if (!Reactions.Any()) return "";
        var pairNames = Reactions.Select(pair => string.Join(" × ", IndustryInfluence.Modules
            .Where(bit => (pair.Features & bit) != 0).Select(GameManager.InfluenceModule)));
        return string.Join(" · ", pairNames) + "\n" + Loc.TrF("creative.review", Innovation, CombinationFun, ReviewAdjustment);
    }

    // Use the same quote as the meters and acceptance. Prefer a complementary pair
    // without compression; if the equipped components consume the budget, offer no false fix.
    internal DesignBlueprint RecommendPair(Func<DesignBlueprint, DesignBudget> quote, bool garageUnlocked)
    {
        var pairs = Pairs.Where(p => p.Fun > 0).OrderByDescending(p => p.Fun).Select(p => p.Features)
            .Append(Permadeath | PhysicsShortcuts); // Last resort for very small machines.
        foreach (int compression in new[] { 0, 1 })
            foreach (int features in pairs)
            {
                if (!garageUnlocked && (features & GarageScrolling) != 0) continue;
                var draft = ForTarget(Target);
                draft.ModuleMask = features;
                draft.Compression = compression;
                if (quote(draft).Fits) return draft;
            }
        return null;
    }

    // Earned on a production tick by an assigned narrative or online lead doing real work.
    // Keep the credit with the shipped title when the team moves on to its next project.
    public int CommunityLeadId { get; set; }
    public string CommunityLeadName { get; set; }
    internal double ModerateReputation(double factor) => (Creative || Engineering != null) && CommunityLeadId > 0 && factor < 1 ? (1 + factor) / 2 : factor;
}

internal static class CreativeProjectLeads
{
    internal static Employee Owner(GameProject project, Team team, int axis, EmployeeTrait trait)
    {
        if (project?.Blueprint is not ({ Creative: true } or { Engineering: not null }) || team?.CurrentProject != project || team.OnTeamVacation ||
            (ProjectLeads.GameMask(project) & (1 << axis)) == 0) return null;
        int owner = project.ModuleLeads.Owners[axis];
        return owner > 0 ? team.Members.Find(e => e.Id == owner && e.Trait == trait && ProjectLeads.Present(e)) : null;
    }

    internal static float CreepChance(GameProject project, Team team, float chance) =>
        Owner(project, team, 0, EmployeeTrait.Genius) == null ? chance : Math.Min(1, chance * 1.5f);

    internal static Employee EngineLead(Team team, bool monthly = false) =>
        team?.Captain is { Trait: EmployeeTrait.Genius } captain && team.Members.Contains(captain) &&
        (monthly ? GameDevManager.WorkingThisMonth(captain) : !team.OnTeamVacation && ProjectLeads.Present(captain)) ? captain : null;

    internal static void CreditCommunityWork(GameProject project, Team team)
    {
        if (project.Blueprint is not { CommunityLeadId: 0 } design || !design.Creative && design.Engineering == null) return;
        var employee = Owner(project, team, 3, EmployeeTrait.Social) ?? Owner(project, team, 5, EmployeeTrait.Social);
        if (employee == null) return;
        design.CommunityLeadId = employee.Id;
        design.CommunityLeadName = employee.DisplayName;
        project.DevLog.Add(Loc.TrF("creative.social.credit", employee.DisplayName));
    }
}
