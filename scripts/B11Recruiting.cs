using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private IEnumerable<TalentApplicant> B11RecruitCandidates(int month, int minRank, int maxRank) =>
        Recruitment.Applicants.Where(p => p.Rank >= minRank && p.Rank <= maxRank && p.Arrival <= month &&
            Recruitment.CanJoin(p, TalentMarket.Player, p.Domain, month));

    private TalentMarketDomain[] B11RecruitmentDomains(int gap)
    {
        var automation = Automation;
        var employees = _empMgr.Employees.Where(employee => !employee.IsFounder).ToArray();
        int vacancies = AutomationProjects().Where(project => automation.Demands.ContainsKey(project.Project.DesktopId))
            .Sum(project => AutomationMissingRoles(project.Team, automation.Demands[project.Project.DesktopId]).Take(gap).Count());
        var demands = ProductCrewDemands().ToArray();
        var available = ProductCrewCandidates();
        var expected = ProductCrewDispatch.Assign(demands, available, automation.ProductPins, automation.ProductCrew, true, B11ProductDispatchShare);
        int Unfilled(ProductCrewDemand demand) => Math.Max(0, demand.Roles.Length - expected.Count(row => row.Value == demand.Id) -
            available.Count(person => person.Available && automation.ProductPins.GetValueOrDefault(person.Id) == demand.Id));
        var shortage = demands.GroupBy(demand => demand.Domain).ToDictionary(group => group.Key, group => group.Sum(Unfilled));
        return Enum.GetValues<TalentMarketDomain>()
            .OrderByDescending(domain => domain == TalentMarketDomain.Games ? vacancies : shortage.GetValueOrDefault(domain))
            .ThenByDescending(domain => employees.Count(employee => AutomationTalentDomain(employee) == domain)).ThenBy(domain => domain).ToArray();
    }

    private bool B11PoachingBudgetBlocked(TalentRivalOffer offer, TalentApplicant target)
    {
        var state = Automation;
        state.BeginMonth(GameMonth);
        double tail = (double)TalentMarket.SuccessFee(offer.SearchReferenceWage) + TalentReleaseFee(target, offer.Company, TalentMarket.Player);
        return tail > AutomationState.Limit(state.Recruitment.Budget) - state.HiringCost;
    }

    internal double B11OutstandingPoachingFees() => InFlightAutomaticTalentOffers().Sum(offer =>
        (double)TalentMarket.SuccessFee(offer.SearchReferenceWage) + offer.ReleaseFeeCap);
}
