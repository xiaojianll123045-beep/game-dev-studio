using System;
using System.Linq;

public partial class GameManager
{
    // The report date is an observation of the initiative. It supplies neither a live work meter nor a completion receipt.
    internal static CompetitorIntelRange? EstimateRivalResearchProgress(int now, int reportMonth, double plannedMonths, double confidence)
    {
        if (plannedMonths <= 0 || confidence <= 0 || now < reportMonth) return null;
        double elapsed = now - reportMonth;
        if (elapsed >= 2 * plannedMonths) return null;
        double error = Math.Clamp(1 - confidence, .15, 1);
        double estimate = Math.Min(.99, elapsed / plannedMonths);
        double band = Math.Min(1, error * (1 + elapsed / plannedMonths));
        return new(Math.Floor(Math.Clamp(estimate - band, 0, .99) * 10) * 10,
            Math.Ceiling(Math.Clamp(estimate + band, 0, 1) * 10) * 10);
    }

    private static TechRoute RivalReportedRoute(string subject) => subject.StartsWith(RivalArchitectureTargetPrefix, StringComparison.Ordinal)
        ? TechRoadmap.Route(subject[RivalArchitectureTargetPrefix.Length..]) : TechRoadmap.Route(subject);

    private string DescribeRivalResearchProgress(CompetitorResearchObservation observation)
    {
        var route = RivalReportedRoute(observation.Direction);
        var wall = TechRoadmap.Walls.Concat(TechRoadmap.Reviews).FirstOrDefault(w => w.Id == observation.Direction);
        double? planned = route?.Months ?? (double?)wall?.Routes.Average(r => r.Months);
        if (planned == null && WorldTechCatalog.BuiltIn.Find(observation.Direction) != null)
            planned = Math.Max(1, EstimatedDevelopmentCost(observation.Direction) / TechRoadmap.Balance.BudgetUnit);
        var range = EstimateRivalResearchProgress(GameMonth, observation.Month, planned ?? 0, observation.DirectionConfidence);
        return range is { } progress ? Loc.TrF("research_portfolio.rival_progress", progress.Minimum, progress.Maximum) :
            Loc.Tr("research_portfolio.rival_progress_unknown");
    }
}
