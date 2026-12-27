using System;
using System.Linq;

public partial class GameManager
{
    private static int F19RivalManagementAbility(TalentApplicant person) => F19Work(person).ManagementAbility >= 0
        ? F19Work(person).ManagementAbility : Math.Clamp(12 + (int)((ulong)person.Id % 9) +
            3 * (person.Rank / 3) + Math.Min(15, person.F19ResearchProjects), 0, 100);

    private static TalentApplicant F19ChooseRivalSupervisor(AIStudio studio, TalentApplicant[] crew, int reports) =>
        studio.EmployeeCount < 40 || reports < 2 ? null : crew.Where(person => F19Work(person).Course == null)
            .OrderByDescending(F19RivalManagementAbility).ThenBy(person => person.Id).FirstOrDefault();

    private (TalentApplicant Supervisor, TalentApplicant[] Reports, double Factor) F19RivalResearchManagement(
        AIStudio studio, RivalProductResearchProject project, TalentApplicant[] crew)
    {
        var specialists = crew.Where(p => MarketEmployee(p).Talent.HasDomain((TalentDomain)DomainFor(project.Kind))).ToArray();
        var mentors = specialists.Where(p => F19RivalAbility(p, project.Kind) >= F19Payroll.Rules.RotationMentorLevel).ToArray();
        var candidates = specialists;
        if (specialists.Length < crew.Length && mentors.Length == 1)
            candidates = specialists.Where(p => p.Id != mentors[0].Id).ToArray();
        var supervisor = F19ChooseRivalSupervisor(studio, candidates, crew.Length - 1);
        var reports = supervisor == null ? crew : crew.Where(p => p.Id != supervisor.Id).ToArray();
        return (supervisor, reports, F19RivalManagementFactor(studio, reports.Length, supervisor));
    }

    private static double F19RivalManagementFactor(AIStudio studio, int reports, TalentApplicant supervisor)
    {
        if (studio.EmployeeCount < 40) return 1;
        int span = supervisor == null ? 8 : TalentHrRules.Span(F19RivalManagementAbility(supervisor));
        double friction = TalentHrRules.ExcessSpanFriction(reports, span);
        return (1 - Math.Min(.65, friction)) * TalentHrRules.ScaleEfficiency(studio.EmployeeCount);
    }

    private void F19PracticeRivalManagement(AIStudio studio, TalentApplicant supervisor, bool research = false)
    {
        if (supervisor == null) return;
        var incumbent = Recruitment.Roster(studio.Name).FirstOrDefault(p => p.Id == supervisor.Id);
        if (incumbent == null) return;
        var work = F19Work(incumbent);
        if (work.ManagementMonth == GameMonth) return;
        Recruitment.UpdateIncumbent(studio.Name, incumbent with { F19Work = work with
        {
            ManagementMonth = GameMonth,
            ResearchMonth = research ? GameMonth : work.ResearchMonth,
            ManagementAbility = Math.Min(100, F19RivalManagementAbility(incumbent) + F19Payroll.Rules.ManagementGain)
        } });
    }

    internal double F19RivalGameDelivery(AIStudio studio, int titleIndex, int titleCount)
    {
        if (ControlsCorporateStudio(studio)) return 1;
        var roster = F19GameRoster(studio);
        var gameStaff = roster.Where(p => p.Domain == TalentMarketDomain.Games).ToArray();
        int anonymous = Math.Max(0, studio.EmployeeCount - roster.Length);
        int anonymousSeats = anonymous / titleCount + (titleIndex < anonymous % titleCount ? 1 : 0);
        var team = gameStaff.Where((_, seat) => seat % titleCount == titleIndex).ToArray();
        var present = team.Where(p => F19Work(p).Course == null && F19Work(p).ResearchMonth != GameMonth).ToArray();
        int teamSize = anonymousSeats + team.Length;
        // Titles without individually allocated seats keep the studio's existing abstract capacity.
        if (teamSize == 0 || team.Length == 0) return 1;
        var supervisor = F19ChooseRivalSupervisor(studio, present, anonymousSeats + present.Length - 1);
        int reports = anonymousSeats + present.Length - (supervisor == null ? 0 : 1);
        double capacity = F19RivalManagementFactor(studio, reports, supervisor) *
            (anonymousSeats + present.Length) / teamSize;
        if (capacity > 0) {
            F19PracticeRivalManagement(studio, supervisor);
            foreach (var person in present) Recruitment.UpdateIncumbent(studio.Name, RecordRivalCareerWork(studio, person, 1, person.Ability));
        }
        return capacity;
    }
}
