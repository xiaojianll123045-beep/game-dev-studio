using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private static TalentAbility F19RivalRole(RivalProductKind kind) => kind switch
    {
        RivalProductKind.HistoricalLanguage or RivalProductKind.Language => TalentAbility.LanguageDesign,
        RivalProductKind.Compiler => TalentAbility.Compiler,
        RivalProductKind.OperatingSystem or RivalProductKind.OsMajor => TalentAbility.Kernel,
        RivalProductKind.Driver => TalentAbility.DriverFirmware,
        RivalProductKind.Software => TalentAbility.SoftwareArchitecture,
        RivalProductKind.Chip => TalentAbility.Microarchitecture,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static F19RivalTalentWork F19Work(TalentApplicant person) => person.F19Work ?? new();

    private static void F19RestoreRivalWork(Employee employee, F19RivalTalentWork work)
    {
        if (work.Profile != null)
        {
            using var profile = JsonDocument.Parse(work.Profile);
            employee.RestoreTalentProfile(profile.RootElement);
        }
        if (work.Rotation != null)
            employee.Hr.F19RotationProgress = work.Rotation.ToDictionary(p => p.Key, p => new F19RotationProgress
            {
                Months = p.Value.Months, LastMonth = p.Value.LastMonth, WorkThisMonth = p.Value.WorkThisMonth
            });
        if (work.ManagementAbility >= 0)
        {
            employee.Hr.ManagementAbility = work.ManagementAbility;
            employee.Hr.F19ManagementAssessed = true;
        }
        if (work.TrainedMonth >= 0)
            employee.LastTrainAbsoluteMonth = work.TrainedMonth + 12 * (work.TrainedMonth / 12 + 1);
    }

    private TalentApplicant[] F19SignedRivalRoster(AIStudio studio)
    {
        var contracts = studio.Payroll?.Contracts.Where(row => row.Count > 0)
            .Select(row => row.Source).ToHashSet(StringComparer.Ordinal);
        return Recruitment.Roster(studio.Name).Where(p => contracts?.Contains(p.Contract ?? MarketContract(p.Id)) == true)
            .OrderBy(p => p.Id).ToArray();
    }

    private TalentApplicant[] F19GameRoster(AIStudio studio) => F19SignedRivalRoster(studio)
        .Concat(Recruitment.Roster(studio.Name).Where(p => p.Contract == null && p.Domain == TalentMarketDomain.Games))
        .DistinctBy(p => p.Id).OrderBy(p => p.Id).ToArray();

    internal TalentApplicant[] F19RivalTrainees(AIStudio studio) => Recruitment.Roster(studio.Name).Any(p => p.F19Work?.Course != null)
        ? F19GameRoster(studio).Where(p => F19Work(p).Course != null).ToArray() : [];

    private void F19SettleRivalTraining(AIStudio studio)
    {
        foreach (var person in F19RivalTrainees(studio))
        {
            var work = F19Work(person);
            // This close accounts for the month ending now. The trainee comes back after its work is settled.
            if (work.Course is not int course || work.ReturnMonth > GameMonth) continue;
            var employee = BuildMarketEmployee(person, includeResearchAwards: false);
            ResourceManager.F19ApplyTraining(employee, (TalentAbility)course, work.TrainingRoll);
            F19SaveRivalProfile(studio, person, employee, work with { Course = null, ReturnMonth = -1 });
        }
    }

    private void F19SaveRivalProfile(AIStudio studio, TalentApplicant person, Employee employee, F19RivalTalentWork work)
    {
        Recruitment.UpdateIncumbent(studio.Name, person with
        {
            Ability = employee.Talent.PrimaryLevel,
            Rank = TalentProgression.Evaluate(employee.Talent.PrimaryLevel, (int)Math.Min(int.MaxValue,
                (long)employee.Talent.IndustryAchievements + person.F19ResearchAchievements)).Rank,
            F19Work = work with { Profile = employee.Talent.Save(), Rotation = employee.Hr.F19RotationProgress }
        });
    }

    private bool F19TryTrainRival(AIStudio studio, TalentApplicant person, TalentAbility role)
    {
        person = F19GameRoster(studio).FirstOrDefault(p => p.Id == person.Id);
        if (person == null) return false;
        var work = F19Work(person);
        if (work.Course != null || !Enum.IsDefined(role)) return false;
        var employee = BuildMarketEmployee(person, includeResearchAwards: false);
        if (!employee.CanTrain(GameMonth) || employee.PersonalLeaveDays > 0 || employee.TrainingCompensation(GameMonth) > 0 ||
            employee.Talent.Ability(role).Level >= employee.Talent.F19AbilityLimit(role)) return false;
        if (RivalResearchAvailableCash(studio) < ResourceManager.TrainingFee) return false;
        studio.OpenOperatingBooks(StudioPostingMonth);
        studio.PostCash(-ResourceManager.TrainingFee, StudioCashKind.Expense, "training", exact: -ResourceManager.TrainingFee);
        employee.Fatigue = Math.Max(0, employee.Fatigue - 10);
        employee.Satisfaction = Math.Min(100, person.Satisfaction + 5);
        var course = work with { Course = (int)role, TrainedMonth = GameMonth, ReturnMonth = GameMonth + 1,
            TrainingRoll = IndustryReplay.For("training").Next(int.MinValue, int.MaxValue) };
        F19SaveRivalProfile(studio, person with { Satisfaction = employee.Satisfaction }, employee, course);
        return true;
    }

    private void F19PlanRivalTraining(AIStudio studio, RivalProductResearchProject[] projects)
    {
        // Only train a member when the active discipline can spare another productive employee.
        if (RivalResearchAvailableCash(studio) < ResourceManager.TrainingFee) return;
        var roster = F19SignedRivalRoster(studio);
        foreach (var project in projects.Where(p => p.CompletedPersonMonths < p.RequiredPersonMonths))
        {
            var domain = (TalentDomain)DomainFor(project.Kind);
            var role = F19RivalRole(project.Kind);
#if DEBUG
            if (!F19ReferenceWork)
#endif
            {
                var ranked = roster.Where(p => p.F19Work?.Course == null)
                    .Select(p => (Person: p, Profile: MarketEmployee(p).Talent))
                    .Where(row => row.Profile.HasDomain(domain))
                    .Select(row => (row.Person, Level: F19ProfileAbility(row.Person, project.Kind, row.Profile)))
                    .OrderBy(row => row.Level).ThenBy(row => row.Person.Id).ToArray();
                if (ranked.Length < 2) continue;
                foreach (var row in ranked)
                {
                    int threshold = Math.Min(F19Payroll.Rules.RotationMentorLevel, row.Level);
                    if (ranked.Any(other => other.Person.Id != row.Person.Id && other.Level >= threshold) &&
                        F19TryTrainRival(studio, row.Person, role)) return;
                }
                continue;
            }
#if DEBUG
            var staff = roster.Where(p => F19Work(p).Course == null && MarketEmployee(p).Talent.HasDomain(domain)).ToArray();
            if (staff.Length < 2) continue;
            foreach (var person in staff.OrderBy(p => F19RivalAbility(p, project.Kind)).ThenBy(p => p.Id))
            {
                if (!staff.Any(other => other.Id != person.Id && F19RivalAbility(other, project.Kind) >=
                    Math.Min(F19Payroll.Rules.RotationMentorLevel, F19RivalAbility(person, project.Kind)))) continue;
                if (F19TryTrainRival(studio, person, role)) return;
            }
#endif
        }
        if (!_competitor.UpcomingReleases.Any(title => title.studio == studio)) return;
        var gameStaff = F19GameRoster(studio).Where(p => p.Domain == TalentMarketDomain.Games && F19Work(p).Course == null).ToArray();
        if (gameStaff.Length < 2) return;
        foreach (var person in gameStaff.OrderBy(p => p.Ability).ThenBy(p => p.Id))
            if (F19TryTrainRival(studio, person, ResourceManager.OwnTrainingAbility(MarketEmployee(person)))) return;
    }

    private TalentApplicant[] F19RivalProjectCrew(AIStudio studio, RivalProductResearchProject project,
        TalentApplicant[] assigned, HashSet<long> used, bool assignRotation)
    {
        var role = F19RivalRole(project.Kind);
        var domain = (TalentDomain)DomainFor(project.Kind);
        var team = assigned.Where(p => F19Work(p).Course == null).ToList();
        bool mentor = team.Any(p => MarketEmployee(p).Talent.Ability(role).Level >= F19Payroll.Rules.RotationMentorLevel);
        if (!mentor || project.CompletedPersonMonths >= project.RequiredPersonMonths) return team.ToArray();
        var trainee = F19SignedRivalRoster(studio).Where(p => !used.Contains(p.Id) && F19Work(p).Course == null)
            .Select(p => (Person: p, Profile: MarketEmployee(p).Talent))
            .Where(row => !row.Profile.HasDomain(domain) && row.Profile.SecondaryDomain2 == TalentDomain.None)
            .OrderByDescending(row => F19Work(row.Person).RotationProject == project.Id)
            .ThenByDescending(row => row.Profile.Ability(role).Level).ThenBy(row => row.Person.Id)
            .Select(row => row.Person).FirstOrDefault();
        if (trainee == null) return team.ToArray();
        var selected = trainee with { F19Work = F19Work(trainee) with { RotationProject = project.Id } };
        if (assignRotation) Recruitment.UpdateIncumbent(studio.Name, selected);
        used.Add(trainee.Id);
        team.Add(selected);
        return team.ToArray();
    }

    private void F19RecordRivalWork(AIStudio studio, RivalProductResearchProject project,
        (TalentApplicant Supervisor, TalentApplicant[] Reports, double Factor) crew, decimal previous, double attendance)
    {
        if (project.CompletedPersonMonths <= previous || attendance <= 0) return;
        F19PracticeRivalManagement(studio, crew.Supervisor, research: true);
        F19RecordRivalResearch(project, crew.Reports, previous);
        F19PracticeRivalCrew(studio, project, crew.Reports, Math.Min(1, attendance));
    }

    private double F19RivalResearchAttendance(RivalProductResearchProject project, TalentApplicant[] reports,
        double factor, decimal previous, IReadOnlyDictionary<long, double> shares)
    {
        double capacity = (double)(F19RivalTeamWork(project.Kind, reports, shares) *
            LanguageResearchNumbers.Coordination(reports.Length)) * factor;
        return capacity > 0 ? (double)(project.CompletedPersonMonths - previous) / capacity : 0;
    }

#if DEBUG
    private static readonly bool F19ReferenceWork = Environment.GetEnvironmentVariable("ECO_REFERENCE_PATH") == "1";
#endif

    private readonly record struct F19Input(int Rank, TalentDomain Domain, int Specialty, int Ability, string Profile, RivalProductKind Kind);
    private readonly record struct F19Output(int Level, double Effort, bool Apprentice);
    private Dictionary<(long, RivalProductKind), (TalentApplicant Person, F19Output Value)> _f19Work;

    private sealed class F19Scope(GameManager owner) : IDisposable
    {
        public void Dispose() => owner._f19Work = null;
    }

    private IDisposable PrepareF19Work(IEnumerable<AIStudio> studios)
    {
#if DEBUG
        if (F19ReferenceWork) return null;
        using var timer = new RivalCloseMeasurement("ResearchProgress.F19Batch", GameMonth);
#endif
        var active = _rivalProductResearch.Active.Where(p => p.StartedMonth < GameMonth).ToLookup(p => p.CompanyId);
        var people = new List<TalentApplicant>();
        var inputs = new List<F19Input>();
        foreach (var studio in studios) {
            var projects = active[CompetitorAI.IndustryStudioId(studio)];
            if (!projects.Any() || !studio.IsOperating) continue;
            var signed = F19SignedRivalRoster(studio);
            foreach (var kind in projects.Select(p => p.Kind).Distinct())
                foreach (var person in signed) {
                    if (person.F19Work?.Course != null || person.EmployeeSnapshot != null || person.Domain != DomainFor(kind)) continue;
                    people.Add(person);
                    inputs.Add(new(person.Rank, (TalentDomain)person.Domain, person.Specialty, person.Ability, person.F19Work?.Profile, kind));
                }
        }
        var outputs = EcoMonthBatch.Map("F19Work", inputs.ToArray(), static input => {
            var profile = new TalentProfile { PrimaryDomain = input.Domain };
            if (input.Profile != null) {
                using var profileDoc = JsonDocument.Parse(input.Profile);
                profile.Restore(profileDoc.RootElement);
            } else {
                var abilities = TalentProgression.Abilities(input.Domain);
                profile.SetAbility(abilities[Math.Min(input.Specialty, abilities.Count - 1)], input.Ability);
            }
            int raw = profile.Ability(F19RivalRole(input.Kind)).Level;
            int level = input.Kind is RivalProductKind.Language or RivalProductKind.HistoricalLanguage
                ? Math.Max(raw, profile.Ability(TalentAbility.Program).Level) : raw;
            bool qualified = profile.HasDomain(input.Domain);
            bool specialist = qualified && input.Domain is TalentDomain.Language or TalentDomain.System;
            int rank = qualified ? input.Rank : 0;
            if (specialist) rank = Math.Min(rank, TalentProgression.Evaluate(level, 0).Rank);
            return new F19Output(level, TalentProgression.EffectivePersonMonths(rank, specialist ? level : raw, 1, 1), specialist && level <= 0);
        });
        var cache = new Dictionary<(long, RivalProductKind), (TalentApplicant, F19Output)>(outputs.Length);
        for (int i = 0; i < outputs.Length; i++) cache[(people[i].Id, inputs[i].Kind)] = (people[i], outputs[i]);
        _f19Work = cache;
        return new F19Scope(this);
    }

    private bool F19Prepared(TalentApplicant person, RivalProductKind kind, out F19Output value)
    {
        value = default;
        if (_f19Work == null || !_f19Work.TryGetValue((person.Id, kind), out var entry) || !ReferenceEquals(entry.Person, person)) return false;
        value = entry.Value;
        return true;
    }

    private int F19RivalAbility(TalentApplicant employee, RivalProductKind kind) =>
        F19Prepared(employee, kind, out var value) ? value.Level : F19ProfileAbility(employee, kind, MarketEmployee(employee).Talent);

    private static int F19ProfileAbility(TalentApplicant employee, RivalProductKind kind, TalentProfile profile)
    {
        int level = profile.Ability(F19RivalRole(kind)).Level;
        // Older language rosters include general programmers as signed language specialists.
        if (kind is RivalProductKind.Language or RivalProductKind.HistoricalLanguage && employee.Domain == TalentMarketDomain.Languages)
            level = Math.Max(level, profile.Ability(TalentAbility.Program).Level);
        return level;
    }

    private decimal F19RivalTeamWork(RivalProductKind kind, TalentApplicant[] team, IReadOnlyDictionary<long, double> shares)
    {
        bool specialty = DomainFor(kind) is TalentMarketDomain.Languages or TalentMarketDomain.Systems;
#if DEBUG
        if (F19ReferenceWork)
        {
            bool originalMentor = specialty && team.Any(p => F19RivalAbility(p, kind) >= FixF11Balance.Current.MentorLevel);
            return team.Sum(p =>
            {
                double effort = specialty && MarketEmployee(p).Talent.HasDomain((TalentDomain)DomainFor(kind))
                    ? FixF11Research.SpecialistWork(p.Rank, F19RivalAbility(p, kind), 1, originalMentor)
                    : F19RivalEffort(p, kind);
                return (decimal)(effort * (shares?.GetValueOrDefault(p.Id, 1) ?? 1));
            });
        }
#endif
        if (!specialty) return team.Sum(p => (decimal)(F19RivalEffort(p, kind) * (shares?.GetValueOrDefault(p.Id, 1) ?? 1)));
        // This team snapshot is valid only for this work calculation, before any practice updates.
        Span<(int Level, int Raw, bool Qualified)> skills = team.Length <= 64
            ? stackalloc (int, int, bool)[team.Length] : new (int, int, bool)[team.Length];
        bool mentor = false;
        var domain = (TalentDomain)DomainFor(kind);
        for (int i = 0; i < team.Length; i++)
        {
            if (F19Prepared(team[i], kind, out var prepared)) {
                skills[i] = (prepared.Level, -1, false);
                mentor |= prepared.Level >= FixF11Balance.Current.MentorLevel;
                continue;
            }
            var profile = MarketEmployee(team[i]).Talent;
            int level = F19ProfileAbility(team[i], kind, profile);
            skills[i] = (level, profile.Ability(F19RivalRole(kind)).Level, profile.HasDomain(domain));
            mentor |= level >= FixF11Balance.Current.MentorLevel;
        }
        decimal result = 0;
        for (int i = 0; i < team.Length; i++)
        {
            var p = team[i];
            var skill = skills[i];
            if (skill.Raw == -1 && F19Prepared(p, kind, out var prepared)) {
                double output = prepared.Apprentice ? (mentor ? FixF11Balance.Current.ApprenticeWork : 0) : prepared.Effort;
                result += (decimal)(output * (shares?.GetValueOrDefault(p.Id, 1) ?? 1));
                continue;
            }
            double effort = skill.Qualified
                ? FixF11Research.SpecialistWork(p.Rank, skill.Level, 1, mentor)
                : TalentProgression.EffectivePersonMonths(0, skill.Raw, 1, 1);
            result += (decimal)(effort * (shares?.GetValueOrDefault(p.Id, 1) ?? 1));
        }
        return result;
    }

    private double F19RivalEffort(TalentApplicant employee, RivalProductKind kind)
    {
        if (kind is RivalProductKind.Software or RivalProductKind.Chip && F19Prepared(employee, kind, out var prepared)) return prepared.Effort;
        var profile = MarketEmployee(employee).Talent;
        var role = F19RivalRole(kind);
        if (!profile.HasDomain((TalentDomain)DomainFor(kind)))
            return TalentProgression.EffectivePersonMonths(0, profile.Ability(role).Level, 1, 1);
        return TalentProgression.EffectivePersonMonths(employee.Rank, profile.Ability(role).Level, 1, 1);
    }

    private void F19PracticeRivalCrew(AIStudio studio, RivalProductResearchProject project, TalentApplicant[] crew,
        double attendance)
    {
        if (attendance <= 0 || crew.Length == 0) return;
        var role = F19RivalRole(project.Kind);
        var domain = (TalentDomain)DomainFor(project.Kind);
        bool mentor = crew.Any(p => MarketEmployee(p).Talent.HasDomain(domain) &&
            F19RivalAbility(p, project.Kind) >= F19Payroll.Rules.RotationMentorLevel);
        foreach (var person in crew)
        {
            var current = Recruitment.Roster(studio.Name).FirstOrDefault(p => p.Id == person.Id) ?? person;
            var work = F19Work(current) with { ResearchMonth = GameMonth };
            var employee = BuildMarketEmployee(current, includeResearchAwards: false);
            bool rotation = mentor && work.RotationProject == project.Id && !employee.Talent.HasDomain(domain);
            if (!rotation && !employee.Talent.HasDomain(domain)) continue;
            current = RecordRivalCareerWork(studio, current, attendance, employee.Talent.Ability(role).Level);
            F19PracticeSpecialty(employee, domain, role, attendance, rotation, GameMonth);
            if (employee.Talent.HasDomain(domain)) work = work with { RotationProject = null };
            F19SaveRivalProfile(studio, current, employee, work);
        }
    }
}
