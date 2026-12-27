using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private void RegisterPlayerFundingProject(string id, SubsidizedProjectKind kind, decimal personMonths,
        decimal? laborBudget = null)
    {
        int team = Math.Clamp(_empMgr.Employees.Count, 1, 8);
        RegisterFundingEstimate(id, 0, kind, GameMonth, personMonths, team, PlayerResearchWage(), laborBudget);
    }

    private void RestoreUnquotedLanguageFundingProjects()
    {
        var terms = OperatingCompany.Funding.ProjectTerms;
        foreach (var project in LanguageResearch.Projects.Where(p => p.CompanyId == ProductResearchCompany &&
            p.Plan != null && p.IsActive && !terms.ContainsKey(p.Id)))
        {
            int start = (project.RaisedYear - CampaignStartYear) * 12 + project.RaisedMonth - 1;
            RegisterFundingEstimate(project.Id, 0, SubsidizedProjectKind.Language, start, project.RequiredPersonMonths,
                Math.Clamp(_empMgr.Employees.Count, 1, 8), PlayerResearchWage());
        }
    }

    private void RegisterRivalFundingProject(AIStudio studio, RivalProductResearchProject project)
    {
        SubsidizedProjectKind? kind = project.Kind switch
        {
            RivalProductKind.Language or RivalProductKind.HistoricalLanguage => SubsidizedProjectKind.Language,
            RivalProductKind.OperatingSystem => SubsidizedProjectKind.OperatingSystem,
            RivalProductKind.Chip => SubsidizedProjectKind.Chip,
            _ => null
        };
        if (!kind.HasValue) return;
        var roster = RivalResearchRoster(studio, DomainFor(project.Kind));
        decimal wage = roster.Select(p => (decimal)p.Salary).DefaultIfEmpty((decimal)RivalRegionalStartingPay(studio)).Average();
        RegisterFundingEstimate(project.Id, CompetitorCompanyId(studio.Name), kind.Value, project.StartedMonth,
            project.RequiredPersonMonths, Math.Max(1, roster.Length), wage);
    }

    private void RegisterFundingEstimate(string id, int owner, SubsidizedProjectKind kind, int month,
        decimal personMonths, int team, decimal wage, decimal? laborBudget = null)
    {
        var estimate = LanguageResearchNumbers.Estimate(personMonths, team, wage);
        int months = (int)Math.Clamp(decimal.Ceiling(estimate.CalendarMonths), 1, int.MaxValue / 2);
        RegisterCompanySubsidyProject(new(id, owner, kind, month, months, laborBudget ?? estimate.Cost));
    }

    private static readonly IReadOnlyDictionary<string, SubsidizedProjectKind> FundingPolicyFocus =
        new Dictionary<string, SubsidizedProjectKind>(StringComparer.Ordinal)
        {
            ["NA"] = SubsidizedProjectKind.OperatingSystem, ["EU"] = SubsidizedProjectKind.Language,
            ["EA"] = SubsidizedProjectKind.Chip, ["EM"] = SubsidizedProjectKind.Language,
            ["AU"] = SubsidizedProjectKind.OperatingSystem
        };

    private string FundingHomeRegion(AIStudio studio) => studio == null ? HomeRegion : StudioOfficeRegion(studio);

    private decimal? FundingPolicyPriority(AIStudio studio, string region, CompanyFundingProject project)
    {
        if (EconomicRegionCatalog.LegacyId(region) is not { } profile || !FundingPolicyFocus.TryGetValue(profile, out var focus)) return null;
        decimal reputation = (decimal)Math.Clamp(studio?.Reputation ?? _economySys?.IndustryReputation ?? 0, 0, 100);
        return reputation == 0 ? null : reputation + (project?.Kind == focus ? 25m : 0m);
    }

    private int RegionalFundingJobs(AIStudio studio, string region)
    {
        if (studio != null) return OfficeRoster(studio).GetValueOrDefault(region ?? "");
        int jobs = EcoOfficeEmployment().Where(x => x.Region == region).Sum(x => x.Count);
        return Math.Max(0, jobs - _empMgr.Employees.Count(e => e.IsFounder && PlayerFundingWorkRegion(e.Id) == region));
    }

    private string PlayerFundingWorkRegion(int employeeId)
    {
        if (EcoOfficeEmployeeRegion(employeeId) is {} area) return area;
        foreach (var (seat, occupant) in _workOccupants)
            if (occupant == employeeId && _workSeats.TryGetValue(seat, out var location)) return location.Region;
        return HomeRegion;
    }

    // A retail pool needs a product on sale. Household allocations exist before supply,
    // so a missing catalogue must not erase the market signal or create a cash receipt.
    internal static double FundingDemand(ConsumerDemandRegion row)
    {
        var games = row?.Parts?.FirstOrDefault(part => part?.Use == HouseholdUse.Games);
        return Math.Max(0L, games?.BudgetCents ?? row?.BudgetCents ?? 0L) / 100d;
    }

    private decimal FundingMarketScale(int month)
    {
        int observed = Math.Min(month, GameMonth - 1);
        double year = _calendar.StartYear + Math.Max(0, observed) / 12.0;
        double market = OpeningRegionalRules.Regions.Sum(region => EmpireState.Tam(region, year));
        double reference = OpeningRegionalRules.Regions.Sum(region => EmpireState.Tam(region, 1980));
        double budget = observed < 0 ? 0 : RegionalMarket.Regions.Sum(r => FundingDemand(ClosedConsumerDemand(r, observed)));
        return EcoCapitalWindow.Scale(market, reference, budget);
    }

    private IEnumerable<CompanyFundingApplication> PlanRivalFundingApplications(int month)
    {
        var terms = OperatingCompany.Funding.ProjectTerms;
        foreach (var project in _rivalProductResearch.Active.Where(project => !terms.ContainsKey(project.Id)))
        {
            var studio = _competitor.Studios.FirstOrDefault(s => CompetitorAI.IndustryStudioId(s) == project.CompanyId);
            if (IndependentFundingRival(studio)) RegisterRivalFundingProject(studio, project);
        }
        var byOwner = terms.Values.ToLookup(t => t.OwnerId);
        foreach (var studio in _competitor.Studios.Where(IndependentFundingRival).OrderBy(s => s.Name, StringComparer.Ordinal))
        {
            int id = CompetitorCompanyId(studio.Name);
            if (id <= 0 || CourtFrozen(id) || OperatingCompany.Funding.Awards.ContainsKey(id) ||
                OperatingCompany.Funding.BarsUntil.GetValueOrDefault(id) > month) continue;
            string region = FundingHomeRegion(studio);
            var candidates = byOwner[id].Select(t => new CompanyFundingApplication(id, CompanyFundingKind.IndustrySubsidy, t.Id, 0, 0)).ToList();
            if (RivalCompanyScale(studio) >= CompanyScale.Company) {
                var fund = new CompanyFundingApplication(id, CompanyFundingKind.GovernmentFund, null, 0.10m, 0) { RegionId = region };
                var quote = PreviewGovernmentFund(fund);
                if (quote.MinimumJobs > 0 && quote.MinimumJobs <= studio.EmployeeCount)
                    candidates.Add(fund with { MetricTarget = quote.MinimumJobs });
            }
            var quotes = candidates.Select(a => (Application: a, Quote: CompanyFundingBook.CreateAward(month, a, CompanyFundingSnapshot(a))))
                .Where(row => row.Quote != null).Select(row => (row.Application, row.Quote.Amount));
            var personality = BoardFor(id) is { } board ? IndustryAiBrain.PersonalityFor(board.Species) : AiCompanyPersonality.Content;
            var application = IndustryAiBrain.ChoosePublicFunding((int)GlobalSettings.AiDecisionDifficulty,
                personality, RivalResearchAvailableCash(studio), quotes);
            if (application != null) yield return application;
        }
    }
}
