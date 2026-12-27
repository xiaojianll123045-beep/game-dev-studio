using System;

public partial class GameProject
{
    internal double DefectCredit { get; set; }

    internal void AccrueDefects(double amount)
    {
        double total = DefectCredit + Math.Max(0, amount);
        int whole = (int)Math.Floor(total);
        BugCount += whole;
        DefectCredit = total - whole;
    }
}

public partial class GameDevManager
{
    internal static double ProductionDefects(float scope, int people, float before, float after, float newWorkShare)
    {
        if (after <= before) return 0;
        var rules = ProjectReleaseRules.Settings;
        double scopeDefects = rules.DefectsAtMinimumScale + rules.DefectsPerScale * scope;
        double crewFactor = 1 + Math.Min(rules.MaxExtraDeveloperDefectFactor, Math.Max(0, people - 1) * rules.DefectsPerExtraDeveloper);
        double phaseFactor = 1 + (((double)before + after) / 2 - .5) * rules.DefectProgressSlope;
        double newWorkFactor = 1 + newWorkShare * rules.DefectNewWorkFactor;
        return (after - before) * scopeDefects * crewFactor * phaseFactor * newWorkFactor;
    }
}
