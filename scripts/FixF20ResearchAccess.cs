using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using ResearchPortfolio;

public partial class GameManager
{
    private static bool KnowsPoachingTechnology(Employee employee, string employer, string tech) =>
        employee.Hr.ResearchAccess?.Contains(new(employer, tech)) == true;

    private void AttestPortfolioResearchers(string technology, ResearchClose close, string domain)
    {
        if (Industry.Portfolio?.Labor is not {} labor || labor.CloseMonth != close.CloseMonth) return;
        var fundedLeads = close.Leads.Where(l => l.DomainId == domain && l.Available && l.Hours.Numerator.Sign > 0)
            .Select(l => l.Lead).ToHashSet();
        var contributed = labor.Leads.Where(l => fundedLeads.Contains(l.Lead)).SelectMany(l => l.Workers).ToHashSet();
        contributed.IntersectWith(close.Workers.Where(w => w.ResearchHours.Numerator.Sign > 0).Select(w => w.WorkerId));
        AttestPlayerResearchers(technology, _empMgr.Employees.Where(e => contributed.Contains(PortfolioWorker(e))));
    }

    private void AttestPlayerResearchers(string technology, IEnumerable<Employee> team)
    {
        foreach (var employee in team)
            (employee.Hr.ResearchAccess ??= new()).Add(new(PlayerTechCompany, technology));
    }

    internal void PublishTalentResearchCredits(string technology)
    {
        foreach (var employee in _empMgr.Employees.Where(e => KnowsPoachingTechnology(e, PlayerTechCompany, technology)))
            RecordTalentTechnologyCredit(technology, employee);
    }

    private static string RivalResearchWorker(long id) => "staff/" + id.ToString(CultureInfo.InvariantCulture);

    private ImmutableArray<Worker> NameRivalResearchWorkers(AIStudio studio, string pool, double staff)
    {
        var workers = ImmutableArray.CreateBuilder<Worker>();
        if (studio?.Payroll?.Contracts is {} payroll) {
            var contracts = payroll.Where(c => c.Department == IndustryDepartment.Research)
                .Select(c => c.Source).ToHashSet(StringComparer.Ordinal);
            foreach (var person in Recruitment.Roster(studio.Name).Where(p => p.Contract != null && contracts.Contains(p.Contract))
                         .OrderBy(p => p.Id)) {
                if (staff < 1) break;
                workers.Add(new(RivalResearchWorker(person.Id), ResearchRules.ReferenceHours));
                staff--;
            }
        }
        if (staff > 0) workers.Add(new(pool, ResearchFraction(staff) * ResearchRules.ReferenceHours));
        return workers.ToImmutable();
    }

    private void AttestRivalResearchers(AIStudio studio, string technology, double work, ResearchClose close)
    {
        if (string.IsNullOrEmpty(technology) || work <= 0) return;
        var participants = close.Workers.Where(w => w.ResearchHours.Numerator.Sign > 0).Select(w => w.WorkerId).ToHashSet(StringComparer.Ordinal);
        var access = new TalentResearchAccess(RivalTechCompany(studio.Name), technology);
        foreach (var employee in Recruitment.Roster(studio.Name).Where(p => participants.Contains(RivalResearchWorker(p.Id))).ToArray()) {
            if (employee.ResearchAccess?.Contains(access) == true) continue;
            Recruitment.UpdateIncumbent(studio.Name, employee with { ResearchAccess = [..employee.ResearchAccess ?? [], access] });
        }
    }

    private void RestoreDocumentedTalentResearch(Employee employee, TalentApplicant person)
    {
        if (person.ResearchAccess != null) (employee.Hr.ResearchAccess ??= new()).UnionWith(person.ResearchAccess);
        if (!HasIndustryCampaign || person.Origin != TalentMarket.Player || person.EmployeeSnapshot == null) return;
        // Legacy encyclopedia credits name a specific worker and technology. Skills alone cannot backfill access.
        var suffix = ":" + employee.Id;
        foreach (var credit in TalentCareerCredits().Where(c => c.Key == "talent_hr.technology_credit" &&
                     c.Id.EndsWith(suffix, StringComparison.Ordinal)))
            (employee.Hr.ResearchAccess ??= new()).Add(new(PlayerTechCompany, credit.Names[0]));
    }
}
