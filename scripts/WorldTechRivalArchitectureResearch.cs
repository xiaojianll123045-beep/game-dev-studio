using System;
using System.Linq;

public partial class GameManager
{
    private const string RivalArchitectureTargetPrefix = "industry.route:";

    private static TechRoute RivalArchitectureRoute(IndustryCompetitorProject project) =>
        project.Move == "research" && project.Target?.StartsWith(RivalArchitectureTargetPrefix, StringComparison.Ordinal) == true &&
        TechRoadmap.Route(project.Target[RivalArchitectureTargetPrefix.Length..]) is {} route &&
        TechRoadmap.WallIds.Contains(TechRoadmap.ByRoute[route.Id].Id) ? route : null;

    private double RivalArchitectureWork(TechRoute route, int signedMonth) => route.Months * TechRoadmap.Balance.BudgetUnit *
        IndustryFrontierResearch.ArchitectureWallDifficulty(WorldTechnology, TechRoadmap.ByRoute[route.Id], signedMonth);

    private TechProposal ReadyRivalArchitectureWall(IndustryRivalFirm firm, AIStudio studio)
    {
        var wall = TechRoadmap.Walls.FirstOrDefault(w => !WorldTechnology.IsAvailable("industry.wall." + w.Id));
        if (wall == null || WorldTechCatalog.BuiltIn.Find("industry.wall." + wall.Id)?.Domain != CpuDomain ||
            firm.Performance < IndustryTechnologyState.CeilingFor(wall.Stage) * wall.Threshold) return null;
        var company = PopulationCompany(firm.Name);
        return RivalPaidResearchStaff(company, studio, RivalPaidResearchLead(company, CpuDomain)) > 0 ? wall : null;
    }

    internal static double RivalArchitectureRouteUtility(TechRoute route, double budget, double wallet, double[] dna, double timeDiscount)
    {
        double risk = dna?[0] ?? .5, performance = dna?[1] ?? .5, ecosystem = dna?[4] ?? .5;
        double result = 1;
        foreach (var effect in route.Effects) {
            double weight = effect.Metric switch {
                TechMetric.Compute or TechMetric.Memory or TechMetric.Bandwidth => .5 + performance,
                TechMetric.Sdk or TechMetric.Retention or TechMetric.Port or TechMetric.Bugs or TechMetric.Speed => .5 + ecosystem,
                _ => 1.5 - risk
            };
            double direction = effect.Metric is TechMetric.Bom or TechMetric.Heat or TechMetric.Complexity or TechMetric.Port or TechMetric.Bugs ? -1 : 1;
            result += direction * weight * effect.Percent / 100d;
        }
        return result / (1 + timeDiscount * route.Months) - budget / Math.Max(1, wallet) * (1.5 - risk);
    }

    private bool TryQuoteRivalArchitectureResearch(IndustryRivalFirm firm, AIStudio studio, double wallet,
        ref IndustryCompetitorChoice choice, double[] strategy = null)
    {
        if (ReadyRivalArchitectureWall(firm, studio) is not {} wall) return false;
        var dna = strategy ?? BoardFor(CompetitorCompanyId(firm.Name))?.Dna;
        var selected = wall.Routes.Where(IndustryTech.RoutePrerequisitesAvailable)
            .Select(route => (Route: route, Budget: route.Cost + Math.Ceiling(RivalArchitectureWork(route, GameMonth))))
            .Where(option => option.Budget <= wallet)
            .OrderByDescending(option => RivalArchitectureRouteUtility(option.Route, option.Budget, wallet, dna,
                ResearchDecisions.Value.RivalRouteTimeDiscount))
            .ThenBy(option => option.Route.Id, StringComparer.Ordinal).FirstOrDefault();
        if (selected.Route == null) return false;
        choice = choice with { Target = RivalArchitectureTargetPrefix + selected.Route.Id, Months = selected.Route.Months, Cost = selected.Budget };
        return true;
    }

    private bool CloseRivalArchitectureResearch(IndustryRivalFirm firm, IndustryCompetitorProject order, TechRoute route)
    {
        if (!order.FundByPortfolio || order.PaidResearchCash < order.Budget || order.PaidResearchMonths <= 0 ||
            !IndustryTech.RoutePrerequisitesAvailable(route)) return false;
        var wall = TechRoadmap.ByRoute[route.Id];
        string company = RivalTechCompany(firm.Name);
        string wallId = "industry.wall." + wall.Id;
        string techId = TechRoadmap.DisplayRoute(route.Id);
        double required = RivalArchitectureWork(route, order.SignedMonth);
        double work = order.PortfolioEffectiveInvestment - route.Cost + required * PoachingResearchProgress(company, techId);
        if (!IndustryPaidResearch.Qualifies(work, required, 1) || WorldTechnology.CanUse(company, techId)) return false;

        string receipt = FormattableString.Invariant($"research/architecture/{company}/{order.SignedMonth}/{route.Id}");
        RecordIndustryEvidence(WorldTechnology, [
            new(wallId, company, WorldTechEvidenceKind.Actual, "ai_research", GameMonth, receipt),
            new(techId, company, WorldTechEvidenceKind.Actual, "ai_research", GameMonth, receipt)
        ]);
        CreditRivalPaidResearch(firm.Name, PortfolioRouteDomain(route), order.PaidResearchCash, work);
        return true;
    }
}
