using System;
using System.Linq;

public partial class EmployeeManager
{
    private bool HasTalentMentor(Employee employee, Team team, SkillType skill)
    {
        var mentor = employee.MentorId is int id ? Employees.Find(person => person.Id == id) : team.Captain;
        return mentor != null && mentor != employee && mentor.CanMentor && mentor.Talent.HasDomain(TalentDomain.Game) &&
            mentor.Talent.Ability((TalentAbility)skill).Level > employee.Talent.Ability((TalentAbility)skill).Level &&
            team.Members.Contains(mentor) && team.ProductionAttendance(mentor, _gm.WorkMonthDays) > 0;
    }

    internal void EvaluateMonthlyTalentRanks()
    {
        int year = _gm.CalendarYearAt(_gm.GameMonth);
        var roster = Employees.OrderByDescending(person => person.Talent.Grade)
            .ThenByDescending(person => person.Talent.PrimaryLevel)
            .ThenByDescending(person => person.Talent.IndustryAchievements)
            .ThenByDescending(person => person.MonthsEmployed).ThenBy(person => person.Id).ToArray();

        var counts = new int[5, 7];
        foreach (var domain in Enum.GetValues<TalentMarketDomain>())
            for (int grade = 5; grade <= 6; grade++)
                counts[(int)domain, grade] = _gm.Recruitment.Stock(domain, grade);
        foreach (var employee in roster.Where(e => e.IsZeroTalent || e.Talent.Grade >= 5))
            counts[(int)GameManager.AutomationTalentDomain(employee), employee.IsZeroTalent ? 6 : employee.Talent.Grade]++;
        foreach (var employee in roster)
        {
            var profile = employee.Talent;
            int domain = (int)GameManager.AutomationTalentDomain(employee);
            int previous = profile.Grade;
            if (employee.IsZeroTalent) {
                profile.EvaluateRank();
                employee.SyncGameSkills();
                continue;
            }
            if (previous >= 5) counts[domain, previous]--;
            profile.EvaluateRank();
            while (profile.Grade >= 5 && profile.Grade != previous &&
                counts[domain, profile.Grade] >= TalentProgression.StockLimit(profile.Grade, year))
                profile.EvaluateRank(profile.Grade * 3 - 1);
            counts[domain, profile.Grade]++;
            employee.SyncGameSkills();
        }
    }
}
