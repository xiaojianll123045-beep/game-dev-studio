using System;
using System.Collections.Generic;
using System.Linq;

internal sealed partial class AutomationState
{
    internal bool B11TrySpendHiring(int month, double cost, Func<bool> pay)
    {
        BeginMonth(month);
        if (!double.IsFinite(cost) || cost < 0 || cost > Limit(Recruitment.Budget) - HiringCost || !pay()) return false;
        HiringCost += cost;
        return true;
    }
}

internal static class B11HiringRules
{
    internal static int B11PreviewRecruitCount(int vacancies, double budget, IEnumerable<(int Candidates, int Seats)> domains)
    {
        int count = 0;
        foreach (var (candidates, seats) in domains)
        {
            double affordable = Math.Max(0, Math.Floor((budget - TalentMarket.PostingFee) / TalentMarket.OfferFee));
            int take = (int)Math.Min(affordable, Math.Min(vacancies - count, Math.Min(candidates, seats)));
            if (take <= 0) continue;
            budget -= TalentMarket.PostingFee + (double)take * TalentMarket.OfferFee;
            count += take;
        }
        return count;
    }
}
