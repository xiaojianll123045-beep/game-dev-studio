using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record F19RotationQuote(string Project, TalentDomain Domain, TalentAbility Ability, int? Mentor,
    int CompletedMonths, int RequiredMonths, int Level, int RequiredLevel, string Reason)
{
    internal bool Available => Reason == null;
}

internal sealed record F19CrewMember(Employee Employee, TalentAbility Role, double Attendance, decimal Work, decimal Payroll);
internal sealed record F19CrewQuote(F19CrewMember[] Crew, decimal Work, decimal Wage, decimal Payroll)
{
    internal int Staff => Crew.Length;
    internal decimal Capacity => Work * LanguageResearchNumbers.Coordination(Staff);
    internal decimal UsedFraction(decimal work) => Capacity > 0 ? Math.Clamp(work / Capacity, 0, 1) : 0;
    internal decimal IncrementalCost(decimal loaded, decimal work) => Math.Max(0, loaded - Payroll * UsedFraction(work));
    internal decimal AffordableWork(decimal budget, decimal loadedRate)
    {
        if (Capacity <= 0) return 0;
        decimal netRate = IncrementalCost(loadedRate * Capacity, Capacity) / Capacity;
        return netRate <= 0 ? Capacity : Math.Min(Capacity, budget / netRate);
    }
}

public partial class GameManager
{
    private static int F19RotationLevel => F19Payroll.Rules.RotationLevel;
    private static TalentDomain F19Domain(string id) => F19ProductKind(id) switch
    {
        "software" => TalentDomain.Software, "language" => TalentDomain.Language, "system" or "system-maintenance" => TalentDomain.System,
        "chip" or "board" => TalentDomain.Hardware, _ => TalentDomain.None
    };

    private static string F19ProductKind(string id)
    {
        int separator = id.IndexOf('/');
        return separator < 0 ? id : id[..separator];
    }

    private static StudioLegacy.Branch? F19StudioBranch(string id) => F19ProductKind(id) switch
    {
        "chip" => StudioLegacy.Branch.ChipDesign,
        "board" => StudioLegacy.Branch.HardwareSystem,
        "system" or "system-maintenance" => StudioLegacy.Branch.OperatingSystem,
        _ => null
    };

    private Employee F19FindMentor(Employee employee, string projectId, TalentAbility ability) => _empMgr.Employees
        .Where(e => e != employee && ProductAssignment(e) == projectId && CanJoinProductCrew(e) &&
            GameDevManager.WorkingThisMonth(e) && e.SickDays == 0 &&
            e.Talent.HasDomain(F19Domain(projectId)) && ProductSkill(e, ability) >= F19Payroll.Rules.RotationMentorLevel)
        .OrderByDescending(e => ProductSkill(e, ability)).ThenBy(e => e.Id).FirstOrDefault();

    internal F19RotationQuote PreviewProductRotation(Employee employee, string projectId, TalentAbility ability)
    {
        var demand = ProductCrewDemands().FirstOrDefault(d => d.Id == projectId);
        var domain = projectId == null ? TalentDomain.None : F19Domain(projectId);
        bool eligible = employee != null && _empMgr.Employees.Contains(employee) && CanJoinProductCrew(employee) &&
            !_closingMonth && !_gameOver && !ModDecisionReadOnly && !Automation.Pins.ContainsKey(employee.Id) && demand?.Roles.Contains(ability) == true &&
            domain != TalentDomain.None && !employee.Talent.HasDomain(domain) && employee.Talent.SecondaryDomain2 == TalentDomain.None;
        var mentor = eligible ? F19FindMentor(employee, projectId, ability) : null;
        return new(projectId, domain, ability, mentor?.Id, employee?.Hr.F19RotationProgress.GetValueOrDefault((int)domain)?.Months ?? 0,
            F19Payroll.Rules.RotationMonths, employee?.Talent.Ability(ability).Level ?? 0, F19RotationLevel,
            !eligible ? Loc.Tr("fix.f19.rotation_unavailable") : mentor == null ? Loc.Tr("fix.f19.rotation_mentor") : null);
    }

    internal bool TryStartProductRotation(Employee employee, string projectId, TalentAbility ability)
    {
        var quote = PreviewProductRotation(employee, projectId, ability);
        if (!quote.Available) return false;
        Automation.ProductCrew.Remove(employee.Id);
        Automation.ProductPins[employee.Id] = projectId;
        employee.Hr.F19RotationProject = projectId;
        employee.Hr.F19RotationAbility = (int)ability;
        return true;
    }

    private F19CrewQuote F19QuoteProductCrew(string id, IEnumerable<(Employee Employee, double Attendance)> assignments,
        TalentAbility[] roles, bool direct, IReadOnlyDictionary<int, TalentAbility> b11Duties = null)
    {
        var sources = assignments.Where(row => row.Attendance > 0 && !IsActiveTalentSupervisor(row.Employee)).ToArray();
        bool specialty = roles.All(role => role is >= TalentAbility.LanguageDesign and <= TalentAbility.Protocols);
        bool specialistMentor = specialty && sources.Any(row => roles.Max(role => ProductSkill(row.Employee, role)) >= FixF11Balance.Current.MentorLevel);
        int month = _closingMonth ? Math.Max(0, GameMonth - 1) : GameMonth;
        var people = new List<F19CrewMember>();
        foreach (var (employee, attendance) in sources)
        {
            var role = b11Duties != null && b11Duties.TryGetValue(employee.Id, out var duty) ? duty : roles.MaxBy(r => ProductSkill(employee, r));
            bool trainee = direct && employee.Hr.F19RotationProject == id && employee.Hr.F19RotationAbility is int target &&
                roles.Contains((TalentAbility)target) && !employee.Talent.HasDomain(F19Domain(id));
            if (trainee) role = (TalentAbility)employee.Hr.F19RotationAbility.Value;
            int level = ProductSkill(employee, role);
            if (trainee && !sources.Any(m => m.Employee != employee && m.Employee.Talent.HasDomain(F19Domain(id)) &&
                    ProductSkill(m.Employee, role) >= F19Payroll.Rules.RotationMentorLevel)) continue;
            if (level == 0 && !trainee && !specialistMentor) continue;
            if (direct) TrackProductWork(employee.Id, id, month);
            double share = direct ? ProductWorkShare(employee.Id, id, month) : 1;
            double effort = trainee ? TalentProgression.EffectivePersonMonths(0, level, attendance, 1) :
                specialty ? FixF11Research.SpecialistWork(employee.Talent.Rank, level, attendance, specialistMentor) :
                employee.Talent.EffectivePersonMonths(role, attendance, 1);
            decimal work = (decimal)(effort * share);
            decimal payroll = (decimal)(Math.Clamp(attendance, 0, 1) * (IndustryPayrollCost(employee) + F19EmployeeSocialInsurance(employee)));
            people.Add(new(employee, role, attendance, work, payroll));
        }
        decimal time = people.Sum(p => (decimal)p.Attendance);
        decimal payrollTotal = people.Sum(p => p.Payroll);
        decimal management = (decimal)F19RAndDManagement(people.Select(p => p.Employee), direct ? id : null);
        double studioBonus = HasIndustryCampaign ? F19StudioBranch(id) switch
        {
            StudioLegacy.Branch.ChipDesign => LegacyTalents.GetChipDesignBonus(),
            StudioLegacy.Branch.HardwareSystem => LegacyTalents.GetHardwareSystemBonus(),
            StudioLegacy.Branch.OperatingSystem => LegacyTalents.GetOperatingSystemBonus(),
            _ => 0
        } : 0;
        return new(people.ToArray(), people.Sum(p => p.Work) * management * (1m + (decimal)studioBonus),
            time == 0 ? PlayerResearchWage() : Math.Max(1, people.Sum(p => (decimal)(p.Attendance * IndustryPayrollCost(p.Employee))) / time), payrollTotal);
    }

    private void F19RecordCrewWork(string id, F19CrewQuote quote, decimal applied, bool maintenance = false)
    {
        double fraction = (double)quote.UsedFraction(applied);
        if (fraction <= 0) return;
        if (F19StudioBranch(id) is { } branch)
            RecordStudioPractice(branch, quote.Crew.Sum(row => row.Attendance) * fraction);
        foreach (var row in quote.Crew)
            F19RecordResearchWork(id, row.Employee, row.Role, row.Attendance * fraction, maintenance);
    }

    private void F19RecordResearchWork(string id, Employee employee, TalentAbility role, double months, bool maintenance = false,
        int? workMonth = null)
    {
        if (!_empMgr.Employees.Contains(employee) || months <= 0) return;
        if (!maintenance)
        {
            TalentHr.F19Contributions ??= new();
            if (!TalentHr.F19Contributions.TryGetValue(id, out var contributors))
                TalentHr.F19Contributions[id] = contributors = new();
            contributors[employee.Id] = contributors.GetValueOrDefault(employee.Id) + months;
        }
        if (HasIndustryCampaign) RecordPlayerCareerWork(employee, months, employee.Talent.Ability(role).Level);
        var domain = F19Domain(id);
        bool mentor = employee.Hr.F19RotationProject == id && F19FindMentor(employee, id, role) != null;
        F19PracticeSpecialty(employee, domain, role, months, mentor, GameMonth, workMonth ?? GameMonth - 1);
    }

    private static void F19PracticeSpecialty(Employee employee, TalentDomain domain, TalentAbility role, double months,
        bool mentor, int month, int? founderWorkMonth = null)
    {
        if (employee.IsFounder)
        {
            if (founderWorkMonth is int practicedMonth && domain != TalentDomain.None)
                employee.RecordFounderPractice(role, practicedMonth, months);
            if (mentor && (employee.Talent.HasDomain(domain) || employee.Talent.Ability(role).Level >= 20 &&
                TalentProgression.Abilities(domain).Contains(role))) employee.Hr.F19RotationProject = null;
            return;
        }
        employee.GrowTalent(role, months, 1, mentor);
        if (!mentor || domain == TalentDomain.None || employee.Talent.HasDomain(domain) || employee.Talent.SecondaryDomain2 != TalentDomain.None) return;
        var rotations = employee.Hr.F19RotationProgress;
        if (!rotations.TryGetValue((int)domain, out var progress)) rotations[(int)domain] = progress = new();
        if (progress.LastMonth != month)
        {
            progress.LastMonth = month;
            progress.WorkThisMonth = 0;
        }
        double before = progress.WorkThisMonth;
        progress.WorkThisMonth += months;
        double threshold = F19Payroll.Rules.MinimumContribution;
        if (before < threshold && progress.WorkThisMonth >= threshold) progress.Months++;
        if (progress.Months < F19Payroll.Rules.RotationMonths || employee.Talent.Ability(role).Level < F19RotationLevel) return;
        if (employee.Talent.SecondaryDomain1 == TalentDomain.None) employee.Talent.SecondaryDomain1 = domain;
        else employee.Talent.SecondaryDomain2 = domain;
        employee.Hr.F19RotationProject = null;
    }

    private void F19CompleteResearch(string id, string title, bool industryAchievement)
    {
        if (TalentHr.F19Contributions?.Remove(id, out var contributors) != true || contributors == null) return;
        foreach (var employee in _empMgr.Employees.Where(e => contributors.GetValueOrDefault(e.Id) >= F19Payroll.Rules.MinimumContribution))
        {
            if (employee.ProjectsCompleted < int.MaxValue) employee.ProjectsCompleted++;
            if (industryAchievement && employee.Talent.IndustryAchievements < int.MaxValue) employee.Talent.IndustryAchievements++;
            if (HasIndustryCampaign) RecordTalentTechnologyCredit(title, employee);
        }
    }

    private static void F19RecordRivalResearch(RivalProductResearchProject project, TalentApplicant[] crew, decimal previous)
    {
        decimal work = project.CompletedPersonMonths - previous;
        if (work <= 0 || crew.Length == 0) return;
        foreach (var employee in crew)
            project.F19Contributors[employee.Id] = project.F19Contributors.GetValueOrDefault(employee.Id) + work / crew.Length;
    }

    private void F19CompleteRivalResearch(AIStudio studio, RivalProductResearchProject project)
    {
        if (project.CompletedPersonMonths < project.RequiredPersonMonths) return;
        bool major = project.Kind != RivalProductKind.Driver && (project.Kind != RivalProductKind.Software ||
            SoftwareMarket.Rating(project.Software) >= F19Payroll.Rules.SoftwareAchievementRating);
        foreach (var employee in Recruitment.Roster(studio.Name).Where(e =>
            project.F19Contributors.GetValueOrDefault(e.Id) >= (decimal)F19Payroll.Rules.MinimumContribution).ToArray())
            Recruitment.UpdateIncumbent(studio.Name, employee with {
                F19ResearchProjects = (int)Math.Min(int.MaxValue, (long)employee.F19ResearchProjects + 1),
                F19ResearchAchievements = (int)Math.Min(int.MaxValue, (long)employee.F19ResearchAchievements + (major ? 1 : 0))
            });
    }

}
