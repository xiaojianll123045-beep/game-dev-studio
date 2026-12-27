using System;

// numeric/数值稿.md §§4.5, 4.6, 4.8, 4.9.
internal static class TalentHrRules
{
    internal const int ConsiderAt = 50;
    internal const int ResignAt = 70;
    internal const int DecisionMonths = 3;
    internal const int EquityVestingMonths = 48;
    internal const int OptimalTeamSize = 8;

    internal static int PayPressure(double wage, double marketPay) => marketPay <= 0 ? 0 :
        2 * (int)Math.Floor(20 * Math.Max(0, (marketPay - wage) / marketPay) + 1e-9);

    internal static double ResignationChance(double intent) => intent < ResignAt ? 0 :
        Math.Clamp((intent - 60) / 100, .10, .40);

    internal static double AiPoachingChance(int level) => Math.Clamp(level, 1, 5) switch
    {
        1 => 0, 2 => .08, 3 => .15, 4 => .22, _ => .30
    };

    internal static double OfferPremium(int level) => .05 * (Math.Clamp(level, 1, 5) - 1);
    internal static double Deposit(double offer) => .10 * offer;
    internal static double PoachingChance(double offer, double marketPay, double intent, bool protectedByRaise) =>
        Math.Clamp(.30 + (offer / marketPay - 1) * 2 + intent / 200 - (protectedByRaise ? .20 : 0), .05, .90);

    internal static double NonCompetePenalty(double salary) => 6 * salary;
    internal static int EquityRelief(double ambition) => ambition >= 70 ? 40 : 30;
    internal static double DiffusionIncrement(int contributors, double alreadyCredited) =>
        Math.Max(0, Math.Min(contributors == 0 ? .25 : .10, .60 - alreadyCredited));

    internal static int Span(int ability) => 8 + Math.Clamp(ability, 0, 100) / 5;
    internal static double ExcessSpanFriction(int reports, int span) =>
        .02 * Math.Max(0, (reports - span) / (double)span) / .10;
    internal static double MarginalOutput(int position) => Math.Max(.4, 1 - .03 * Math.Max(0, position - OptimalTeamSize));
    internal static double Coordination(int headcount) => 1 / (1 + .02 * Math.Max(0, headcount - OptimalTeamSize));
    internal static double ScaleEfficiency(int headcount) => headcount <= 200 ? 1 :
        Math.Max(0, 1 - .05 * Math.Log2(headcount / 200d));
}
