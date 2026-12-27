using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private double B11ProductDispatchShare(int person, string project) => ProductWorkShare(person, project, GameMonth);

    private static Dictionary<int, TalentAbility> B11ChipDutySlots(TalentAbility[] slots, Employee[] employees)
    {
        var occupied = B11Staffing.B11Match(slots, role => Enumerable.Range(0, employees.Length)
            .Where(index => ProductSkill(employees[index], role) > 0).OrderByDescending(index => ProductSkill(employees[index], role)), _ => []);
        return occupied.ToDictionary(row => row.Key, row => slots[row.Value]);
    }

    private Dictionary<int, TalentAbility> B11ChipDuties(string id, (Employee Employee, double Attendance)[] sources, TalentAbility[] roles)
    {
        var slots = ProductCrewDemands().FirstOrDefault(demand => demand.Id == id)?.Roles ?? roles;
        var current = sources.Where(row => row.Attendance > 0 && row.Employee.Hr.F19RotationProject != id).Select(row => row.Employee).ToArray();
        return B11ChipDutySlots(slots, current).ToDictionary(row => current[row.Key].Id, row => row.Value);
    }

    private bool B11AdvanceRivalChip(AIStudio studio, RivalProductResearchProject project, TalentApplicant[] team,
        double management, IReadOnlyDictionary<long, double> shares)
    {
        var chip = HardwareDevelopment.Chips.Find(row => row.Id == project.Id);
        if (chip == null || chip.PublishedMonth.HasValue) return true;
        if (chip.TapeoutDueMonth.HasValue)
        {
            F21AdvanceChipTapeout(chip, studio);
            return chip.PublishedMonth.HasValue;
        }

        var profiles = team.ToDictionary(person => BuildMarketEmployee(person, includeResearchAwards: false), person => person);
        var work = new[] {
            (TalentAbility.Microarchitecture, (chip.ArchitecturePersonYears - chip.ArchitectureWork) * 12),
            (TalentAbility.InstructionSet, (chip.InstructionSetPersonYears - chip.InstructionSetWork) * 12)
        };
        var slots = ProductStaffingRules.Slots(work, profiles.Count, profiles.Count);
        var roles = work.Where(track => track.Item2 > 0).Select(track => track.Item1).ToArray();
        if (roles.Length > 0 && profiles.Count > 0)
        {
            var members = profiles.Keys.ToArray();
            var duties = B11ChipDutySlots(slots, members);
            var rows = new List<F19CrewMember>();
            for (int index = 0; index < members.Length; index++)
            {
                var employee = members[index];
                var person = profiles[employee];
                var role = duties.TryGetValue(index, out var slot) ? slot : roles.MaxBy(role => ProductSkill(employee, role));
                int level = ProductSkill(employee, role);
                if (level <= 0) continue;
                double effort = employee.Talent.EffectivePersonMonths(role, 1, 1);
                double insured = F19SocialInsurance(person.Salary, StudioOfficeRegion(studio) ?? HomeRegion, ClosingPostingMonth ?? GameMonth);
                rows.Add(new(employee, role, 1, (decimal)(effort * (shares?.GetValueOrDefault(person.Id, 1) ?? 1)), (decimal)(person.Salary + insured)));
            }
            var quote = new F19CrewQuote(rows.ToArray(), rows.Sum(row => row.Work) * (decimal)management,
                (decimal)team.Average(person => (double)person.Salary), rows.Sum(row => row.Payroll));
            B11Staffing.B11SettleChip(chip, quote, (loaded, payroll) => TryAttributeRivalResearchLabor(studio, loaded, payroll, project.Id),
                (track, applied) => B11RecordRivalChipWork(studio, project, track, applied, profiles));
        }
        project.CompletedPersonMonths = chip.RemainingPersonYears == 0 ? project.RequiredPersonMonths :
            Math.Min(project.RequiredPersonMonths, (decimal)(chip.DesignPersonYears - chip.RemainingPersonYears) * 12m);
        if (chip.RemainingPersonYears == 0 && FindRivalFirm(studio.Name) is { } firm)
        {
            TryBuyRivalChipEda(studio, firm, chip);
            TryRivalChipTapeout(chip, firm, cost => (decimal)cost <= RivalResearchAvailableCash(studio) && F21PayRivalMask(studio, chip, cost));
        }
        return false;
    }

    private void B11RecordRivalChipWork(AIStudio studio, RivalProductResearchProject project, F19CrewQuote track, decimal applied,
        IReadOnlyDictionary<Employee, TalentApplicant> profiles)
    {
        double fraction = (double)track.UsedFraction(applied);
        decimal effort = track.Crew.Sum(row => row.Work);
        if (fraction <= 0 || effort <= 0) return;
        foreach (var row in track.Crew)
        {
            var person = profiles[row.Employee];
            project.F19Contributors[person.Id] = project.F19Contributors.GetValueOrDefault(person.Id) + applied * row.Work / effort;
            var work = F19Work(person) with { ResearchMonth = GameMonth };
            bool specialist = row.Employee.Talent.HasDomain(TalentDomain.Hardware);
            bool rotation = !specialist && work.RotationProject == project.Id && track.Crew.Any(other => other.Employee != row.Employee &&
                other.Employee.Talent.HasDomain(TalentDomain.Hardware) && ProductSkill(other.Employee, row.Role) >= F19Payroll.Rules.RotationMentorLevel);
            if (!specialist && !rotation) continue;
            person = RecordRivalCareerWork(studio, person, fraction, row.Employee.Talent.Ability(row.Role).Level);
            F19PracticeSpecialty(row.Employee, TalentDomain.Hardware, row.Role, fraction, rotation, GameMonth);
            if (row.Employee.Talent.HasDomain(TalentDomain.Hardware)) work = work with { RotationProject = null };
            F19SaveRivalProfile(studio, person, row.Employee, work);
        }
    }

    private double B11RegularEmployeeCost(Employee employee)
    {
        double wage = IndustryPayrollCost(employee);
        string region = HasIndustryCampaign ? PlayerFundingWorkRegion(employee.Id) : null;
        return wage + F19SocialInsurance(wage, region, GameMonth);
    }
}
