using System;
using System.Linq;
using ResearchPortfolio;

public partial class GameManager
{
    private static IndustryCompetitorProject QuoteCompanyPortfolioProject(float cash, IndustryCompetitorProject project)
    {
        if (ProjectResearchDomain(project) is not {} domain || !ResearchRules.DomainIds.Contains(domain) || project.Budget < 1)
            return project;
        // Keep the signed cost within the approved quote and on the wallet's representable currency grid.
        double budget = ResearchFloatDebit(cash,SignedResearchMoney(project.Budget));
        return budget > 0 ? project with { Budget=budget, FundByPortfolio=true } : project;
    }

    private void CloseCompanyPortfolioTranche(IndustryRivalFirm firm, IndustryCompetitorDesk desk, AIStudio studio,
        IndustryCompetitorProject project, double quoted)
    {
        int id = CompetitorCompanyId(studio.Name);
        var domain = ProjectResearchDomain(project);
        if (id <= 0 || domain == null || !ResearchRules.DomainIds.Contains(domain)) {
            EndCompetitorProject(firm,desk,false);
            return;
        }
        long target = Math.Max(0,SignedResearchMoney(Math.Min(quoted,project.Budget-project.Spent)));
        long cash = Math.Max(0,SignedResearchMoney(CompetitorOperatingWallet(firm,studio)));
        var company = PopulationById(id);
        var department = RivalPaidResearchLead(company, domain);
        double staff = project.Move == "research" ? RivalPaidResearchStaff(company, studio, department) :
            Math.Max(0, department == null ? studio.EmployeeCount : Math.Min(studio.EmployeeCount, department.Staff));
        var (plan, input) = BuildCompanyPortfolioTranche(id, domain, target, cash, department, staff, studio);
        var quote = PortfolioMath.Quote(ResearchRules,plan,input);
        double before = studio.Money;
        double debit = ResearchFloatDebit(studio.Money,quote.Payable);
        if (debit > 0) PayCompanyProject(studio,project,debit);
        long posted = (long)(before-studio.Money);
        var result = PortfolioMath.Evaluate(ResearchRules,plan,input,posted,[]);
        double work = ResearchNumber(result.Domains.First(d=>d.DomainId==domain).EffectiveInvestment);
        bool paidForResearch = project.Move == "research" && posted > 0;
        if (paidForResearch || project.Move == "sdk")
            AttestRivalResearchers(studio, project.Move == "research" ? project.SignedPilotRoute : project.Target,
                work, result);
        desk.Project = project with {
            Spent = project.Spent + posted,
            PaidResearchCash = project.PaidResearchCash + (paidForResearch ? posted : 0),
            PaidResearchMonths = project.PaidResearchMonths + (paidForResearch ? 1 : 0),
            PortfolioEffectiveInvestment = project.PortfolioEffectiveInvestment + work
        };
        if (GameMonth < project.Due) return;
        // A paid research attempt closes with its research-specific success or failure outcome.
        if (desk.Project.Spent >= project.Budget && (project.Move == "research" ||
            desk.Project.PortfolioEffectiveInvestment + RivalPoachingResearchWork(studio, project) >= project.Budget))
            CompleteCompetitorProject(firm,desk,studio);
        else EndCompetitorProject(firm,desk,false);
    }

    private (ResearchPolicy Plan, CompanyMonth Input) BuildCompanyPortfolioTranche(int id, string domain,
        long budget, long cash, EmpireDivision department, double staff, AIStudio studio = null)
    {
        var policy = ReadAiResearchPolicy(id, studio);
        var assignment = policy.Assignments.FirstOrDefault(a => a.DomainId == domain);
        var company = PopulationById(id);
        if (assignment?.Lead.Kind == "division" && Enum.TryParse<EmpireKind>(assignment.Lead.Id, out var kind)) {
            var allocated = company?.Divisions.Find(d => d.Kind == kind && d.Staff > 0);
            if (allocated != department) {
                // The cooling order also reserves protected staff. A different or missing team
                // cannot inherit that signed headcount.
                staff = studio != null ? RivalPaidResearchStaff(company, studio, allocated) : 0;
                department = allocated;
            }
            if (allocated == null) staff = 0;
        } else if (assignment?.Lead.Kind == "company" && studio != null && staff > 0) {
            department = null;
            staff = studio.EmployeeCount;
        }
        // A signed tranche restricts the destination of its cash. The saved mix determines
        // which lead can work on the domain and how much of that lead's time is available.
        var plan = policy with { EffectiveCloseMonth = GameMonth, FixedBudget = budget,
            Domains = [..policy.Domains.Select(d => d with { Share = d.DomainId == domain ? Ratio.One : Ratio.Zero })],
            Assignments = assignment == null ? [] : [assignment] };
        if (studio != null) staff = Math.Max(0, staff - ReservedResearchCollaboration(TechParty(studio)) - ReservedOriginalProductStaff(studio.Name));
        if (assignment == null || staff <= 0)
            return (plan, new(id, GameMonth, null, 0, [], []));
        var lead = assignment.Lead;
        string pool = PortfolioPool(lead);
        var factors = new Ability(ResearchFraction(1 + (department?.Knowledge ?? 0)), ResearchFraction(1 + (department?.Labs ?? 0)),
            Ratio.One, ResearchFraction(department?.BudgetEfficiency ?? 1), ResearchRegionCapacity(department?.Hub ?? "NA"));
        var workers = NameRivalResearchWorkers(studio, pool, staff);
        var input = new CompanyMonth(id, GameMonth, null, cash, workers,
            [new(id, lead, [..workers.Select(w => w.Id)], factors)]);
        return (plan, input);
    }

    private CompanyResearchView ReadPlayerPortfolioView()
    {
        var raw=ReadCurrentPortfolio();
        var (active,preview)=PreviewResearchPortfolio();
        var shares=raw.Policy.Domains.ToDictionary(d=>d.DomainId,d=>d.Share,StringComparer.Ordinal);
        var rows=preview.Domains.Select(d=>{
            var activeDivision=active.Assignments.FirstOrDefault(a=>a.DomainId==d.DomainId && a.Lead.Kind=="division" &&
                Enum.TryParse<EmpireKind>(a.Lead.Id,out var kind) && Empire.Find(kind)!=null);
            CompanyDivisionRef division=null;
            if (activeDivision!=null && Enum.TryParse<EmpireKind>(activeDivision.Lead.Id,out var type))
                division=new(0,type,Empire.Find(type).Staff);
            return new CompanyDomainShare(d.DomainId,d.PortfolioPaid+ResearchNumber(d.GrantPaid),ResearchNumber(shares[d.DomainId]),
                division,activeDivision==null?0:ResearchNumber(activeDivision.TimeShare));
        }).ToArray();
        var last=raw.Closed.LastOrDefault(c=>c.CloseMonth==GameMonth);
        double? paid=last==null?null:last.PortfolioPaid+last.Domains.Sum(d=>ResearchNumber(d.GrantPaid));
        double? legacy = last == null && IndustryTech.LastSettledMonth == GameMonth && IndustryTech.RecentFunding.Any(r=>r.Month==GameMonth)
            ? IndustryTech.LastPortfolioCharge : null;
        return new(GameMonth,paid,legacy,preview.CloseMonth,preview.Quote.Target,rows,[]);
    }
}
