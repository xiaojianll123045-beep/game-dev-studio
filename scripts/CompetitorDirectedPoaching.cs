using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private enum TalentLeadSource { Outreach, PublicCredit, Headhunter, PublicTechnologyCredit }
    private readonly record struct TalentPoachingLead(Employee Person, TalentLeadSource Source, int ReferenceWage)
    {
        internal int OutreachFee => Source == TalentLeadSource.Outreach ? TalentMarket.PostingFee : 0;
    }

    internal IEnumerable<Employee> RankedPoachingTargets(IEnumerable<Employee> employees, string bidder, int month) =>
        PoolBarsDirectedSolicitation(bidder, TalentMarket.Player) ? [] : ReadTalentPoachingLeads(employees, bidder, month).Select(l => l.Person);

    private IEnumerable<TalentPoachingLead> ReadTalentPoachingLeads(IEnumerable<Employee> employees, string bidder, int month)
    {
        var leads = Recruitment.Searches.Where(s => s.Company == bidder && s.Due <= month && s.Results != null)
            .OrderBy(s => s.Id).SelectMany(s => s.Results.Where(id => id < 0).Select(id => (id, s.ReferenceWage)))
            .GroupBy(l => l.id).ToDictionary(g => g.Key, g => g.First().ReferenceWage);
        var credits = HasIndustryCampaign ? TalentCareerCredits().Where(c => c.Month <= month).ToArray() : [];
        var publicNames = credits.Where(c => c.Key == "talent_hr.release_credit").Select(c => c.Names[1]).ToHashSet(StringComparer.Ordinal);
        var publicTechnologies = credits.Where(c => c.Key == "talent_hr.technology_credit" &&
            WorldTechnology.IsAvailable(c.Names[0]) && !WorldTechnology.CanUseAt(RivalTechCompany(bidder), c.Names[0], month))
            .Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        return employees.Where(e => e.CanReceivePoachingOffer(month)).Select(e => {
                int reference = leads.GetValueOrDefault(-(long)e.Id);
                var source = publicTechnologies.Any(id => id.EndsWith(":" + e.Id, StringComparison.Ordinal)) ? TalentLeadSource.PublicTechnologyCredit :
                    reference > 0 ? TalentLeadSource.Headhunter : publicNames.Contains(e.DisplayName) ||
                    !HasIndustryCampaign && e.ProjectsCompleted > 0 ? TalentLeadSource.PublicCredit : TalentLeadSource.Outreach;
                return new TalentPoachingLead(e, source, reference);
            }).Where(l => l.ReferenceWage > 0 || month >= 4 && l.Person.MonthsEmployed >= 3 && l.Source != TalentLeadSource.Outreach)
            .OrderByDescending(l => l.Source)
            .ThenBy(l => RivalDraw(HasIndustryCampaign ? MarketRivals.Seed : CampaignStartYear, month, bidder + "/headhunt/" + l.Person.Id, int.MaxValue))
            .ThenBy(l => l.Person.Id);
    }
}
