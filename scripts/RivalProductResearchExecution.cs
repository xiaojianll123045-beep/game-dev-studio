using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private Dictionary<long, double> RivalProductWorkShares(RivalProductResearchProject project, TalentApplicant[] team)
    {
        string id = $"{project.CompanyId}/{project.Kind}/{project.Id}";
        int month = Math.Max(0, GameMonth - 1);
        var history = _rivalProductResearch.Handovers;
        return team.ToDictionary(person => person.Id, person =>
        {
            var entry = ProductStaffingRules.Transfer(history.GetValueOrDefault(person.Id), id, month);
            history[person.Id] = entry;
            return ProductStaffingRules.WorkShare(entry, month);
        });
    }

    private bool AdvanceRivalProject(AIStudio studio, RivalProductResearchProject project, TalentApplicant[] team,
        double management, out double softwareAttendance, out Dictionary<long, double> shares)
    {
#if DEBUG
        using var projectTiming = new RivalCloseMeasurement("Rival.Research.Project", GameMonth);
#endif
        softwareAttendance = 0;
        decimal wages = team.Sum(person => (decimal)person.Salary);
        int count = team.Length;
        decimal average = count == 0 ? 0m : wages / count;
        // Numeric §§4.3, 4.9: shared talent output, then shared team coordination.
        shares = project.Kind == RivalProductKind.Chip && HardwareDevelopment.Chips.Any(chip =>
            chip.Id == project.Id && chip.TapeoutDueMonth.HasValue) ? null : RivalProductWorkShares(project, team);
        if (project.Kind == RivalProductKind.Chip) return B11AdvanceRivalChip(studio, project, team, management, shares);
        decimal effective = F19RivalTeamWork(project.Kind, team, shares) * (decimal)management;
        var input = new LanguageResearchMonth { EffectivePersonMonths = effective, TeamSize = count, WeightedMonthlyWage = average };
        bool PayLabor(decimal cost, decimal work) => TryAttributeRivalResearchLabor(studio, cost, Math.Min(wages, work * average), project.Id);

        switch (project.Kind)
        {
            case RivalProductKind.Compiler:
                string researcher = TechParty(studio);
                if (WorldTechnology.CanUse(researcher, project.Id)) return true;
                if (!CanResearchCompiler(studio)) return false;
                decimal compilerWork = LanguageResearchNumbers.MonthlyWork(input, project.RequiredPersonMonths - project.CompletedPersonMonths);
                decimal compilerCharge = compilerWork * LanguageResearchNumbers.PersonMonthCost(average);
                if (compilerWork > 0m && PayLabor(compilerCharge, compilerWork))
                {
                    project.CompletedPersonMonths += compilerWork;
                    F21AttributeDevelopment(studio, "toolchain/compiler", StudioPostingMonth, (double)compilerCharge);
                }
                if (project.CompletedPersonMonths < project.RequiredPersonMonths) return false;
                WorldTechnology.Record(new(project.Id, researcher, WorldTechEvidenceKind.Actual, "ai_research", GameMonth,
                    $"toolchain/compiler/{researcher}/{project.StartedMonth}"));
                return true;

            case RivalProductKind.HistoricalLanguage:
                // Compatibility for saved pre-portfolio projects; no new project uses this kind.
                if (TechAvailability.IsLanguageAvailable(project.Id)) return true;
                if (!CanDevelopCatalogLanguage(project.CompanyId, project.Id)) return false;
                var work = LanguageResearchNumbers.MonthlyWork(input, project.RequiredPersonMonths - project.CompletedPersonMonths);
                if (work > 0m && PayLabor(work * LanguageResearchNumbers.PersonMonthCost(average), work))
                    project.CompletedPersonMonths += work;
                return project.CompletedPersonMonths >= project.RequiredPersonMonths &&
                    B06PublishResearchedLanguage(project.CompanyId, project.Id);

            case RivalProductKind.Language:
                decimal remaining = project.RequiredPersonMonths - project.CompletedPersonMonths;
                decimal applicable = LanguageResearchNumbers.MonthlyWork(input, remaining);
                var result = LanguageResearch.AdvanceMonth(project.Id, CalendarYearAt(GameMonth), GameMonth % 12 + 1,
                    input, (_, cost) => {
                        if (!PayLabor(cost, applicable)) return false;
                        F21AttributeDevelopment(studio, "language/" + project.Id, StudioPostingMonth, (double)cost);
                        return true;
                    });
                if (result.Project == null) return true;
                project.CompletedPersonMonths = Math.Min(project.RequiredPersonMonths, result.Project.CompletedPersonMonths);
                return !result.Project.IsActive;

            case RivalProductKind.Software:
                return AdvanceRivalSoftware(studio, project, team, average, shares, management, out softwareAttendance);

            default:
                throw new ArgumentOutOfRangeException(nameof(project.Kind));
        }
    }

    private void AdvanceRivalOperatingSystems(string companyId, AIStudio studio, RivalProductResearchProject[] projects, TalentApplicant[][] crews, TalentApplicant[] roster)
    {
        var allocations = new Dictionary<string, (decimal Wage, decimal Years, decimal Payroll, double RosterShare, Dictionary<long, double> Shares, (TalentApplicant Supervisor, TalentApplicant[] Reports, double Factor) Crew)>(StringComparer.Ordinal);
        for (int i = 0; i < projects.Length; i++)
        {
            var crew = F19RivalResearchManagement(studio, projects[i], crews[i]);
            var team = crew.Reports;
            decimal wage = team.Length > 0 ? team.Average(person => (decimal)person.Salary) : 0m;
            var shares = RivalProductWorkShares(projects[i], team);
            decimal work = F19RivalTeamWork(projects[i].Kind, team, shares) * (decimal)crew.Factor;
            double rosterShare = roster.Length == 0 ? 0 : (double)crews[i].Length / roster.Length;
            allocations.Add(projects[i].Id, (wage, work * LanguageResearchNumbers.Coordination(team.Length) / 12m, wage * team.Length, rosterShare, shares, crew));
        }
        double capacity = RivalOsCapacity(roster);
        decimal payroll = roster.Sum(person => (decimal)person.Salary);
        double remaining = 1;
        double maintenanceShare = 0;
        bool majorAllowed = EcoCanResearch(studio, EmpireKind.OS);
        AdvanceOsCompanyMonth(companyId, GameMonth,
            request =>
            {
                if (!majorAllowed && request.Kind == OsWorkKind.MajorVersion) return 0;
                if (request.Kind is OsWorkKind.InitialRelease or OsWorkKind.Driver || allocations.ContainsKey(request.WorkId))
                    return allocations.TryGetValue(request.WorkId, out var quote) && quote.RosterShare > 0
                        ? (double)quote.Years * Math.Min(1 - maintenanceShare, remaining / quote.RosterShare) : 0;
                return capacity * remaining;
            },
            (request, years) =>
            {
                double used;
                decimal loaded;
                if (request.Kind is OsWorkKind.InitialRelease or OsWorkKind.Driver || allocations.ContainsKey(request.WorkId))
                {
                    var quote = allocations[request.WorkId];
                    loaded = (decimal)years * 12m * LanguageResearchNumbers.PersonMonthCost(quote.Wage);
                    if (!TryAttributeRivalResearchLabor(studio, loaded,
                        Math.Min(quote.Payroll, (decimal)years * 12m * quote.Wage), request.WorkId)) return false;
                    used = years / (double)quote.Years * quote.RosterShare;
                }
                else
                {
                    used = years / capacity;
                    loaded = (decimal)(years * request.CostPerPersonYear);
                    if (!TryAttributeRivalResearchLabor(studio, loaded,
                        payroll * (decimal)used, request.WorkId)) return false;
                    if (request.Kind == OsWorkKind.Maintenance) maintenanceShare += used;
                }
                F21AttributeDevelopment(studio, F21OsDevelopmentId(request), StudioPostingMonth, (double)loaded);
                remaining = Math.Max(0, remaining - used);
                return true;
            });
        foreach (var project in projects)
        {
            decimal previous = project.CompletedPersonMonths;
            var allocation = allocations[project.Id];
            var crew = allocation.Crew;
            void Record() => F19RecordRivalWork(studio, project, crew, previous,
                F19RivalResearchAttendance(project, crew.Reports, crew.Factor, previous, allocation.Shares));
            if (project.Kind is RivalProductKind.Driver or RivalProductKind.OsMajor)
            {
                var driver = OsProjects.FollowUps.Find(work => work.CompanyId == companyId && work.Id == project.Id);
                if (driver != null)
                {
                    project.CompletedPersonMonths = Math.Min(project.RequiredPersonMonths, (decimal)driver.CompletedPersonYears * 12m);
                    Record();
                    continue;
                }
                if (OsProjects.Products.Any(product => product.Versions.Any(version => project.Kind == RivalProductKind.OsMajor
                    ? product.CompanyId == companyId && project.Id == FormattableString.Invariant($"os/major/{product.Id}/{version.Major}")
                    : version.Drivers.Any(entry => entry.CompanyId == companyId && project.Id == DriverResearchId(product.Id, version.Major, entry.HardwareId)))))
                    project.CompletedPersonMonths = project.RequiredPersonMonths;
                Record();
                F19CompleteRivalResearch(studio, project);
                FinishRivalResearch(project);
                continue;
            }
            var os = OsProjects.Projects.Find(row => row.CompanyId == companyId && row.Id == project.Id);
            if (os?.Status == OsProjectStatus.InDevelopment)
            {
                project.CompletedPersonMonths = Math.Min(project.RequiredPersonMonths, (decimal)os.CompletedPersonYears * 12m);
                Record();
                continue;
            }
            if (os?.Status == OsProjectStatus.Published)
            {
                TechAvailability.RecordSystemDeployment(companyId, project.Id);
                project.CompletedPersonMonths = project.RequiredPersonMonths;
            }
            Record();
            F19CompleteRivalResearch(studio, project);
            FinishRivalResearch(project);
        }
    }
    private bool AdvanceRivalSoftware(AIStudio studio, RivalProductResearchProject project, TalentApplicant[] team, decimal wage,
        IReadOnlyDictionary<long, double> shares, double management, out double attendance)
    {
        attendance = 0;
        var plan = project.Software;
        if (plan.F09CustomOrder is { Status: SoftwareCustomStatus.InProgress } order && GameMonth > order.Tender.DueMonth)
        {
            order.Status = SoftwareCustomStatus.Breached;
            return true;
        }
        if (!SoftwareDevelopmentEntitled(plan.ProductLine, plan.ProductLine.Targets, project.CompanyId) ||
            plan.ProductLine.Targets.Any(target => !B06SoftwareCanUse(project.CompanyId, target.SystemId,
                    SoftwareProductLine.DevelopmentLanguage(plan.ProductLine, target), target.MajorVersion) ||
                FixF10OsPermission(target) < plan.ProductLine.RequiredSystemPermission ||
                !HasSoftwarePlatformSdk(project.CompanyId, target) &&
                !(plan.Progress < 100 ? EnsureStudioPlatformSdk(studio, SystemSdkTarget(target.SystemId, target.MajorVersion)) :
                    HasSoftwarePlatformSdk(RivalTechCompany(studio.Name), target)))) return false;
        attendance = AdvanceRivalSoftwarePlan(studio, project.Id, plan, team, wage, shares, management);
        project.CompletedPersonMonths = project.RequiredPersonMonths * (decimal)(plan.Progress / 100);
        if (plan.F09CustomOrder is { } custom)
        {
            FixF09SoftwareBusiness.AdvanceCustomOrder(plan, GameMonth,
                amount => TrySpendRivalResearch(studio, amount, custom.Tender.Id),
                (milestone, amount) => CreditRivalResearch(studio, amount, custom.Tender.Id, milestone));
            return custom.Status != SoftwareCustomStatus.InProgress;
        }
        if (plan.Progress < 100 || !plan.HasValidPrices || !EraSoftwareMode(plan.Mode) ||
            !B07EnsureSoftwareEngine(plan, GameMonth, team.Length, studio)) return false;
        if (SoftwareProductLine.CreateRelease(plan, BusinessDay, SoftwareMarket.Rating(plan), GameMonth) is not { } release) return false;
        string owner = MarketOwner(studio.Name);
        var quote = PreviewRivalSoftwareLaunch(studio, release, owner);
        if (quote.NeedsSubmission) return FixF02PrepareSoftware(plan, studio, quote);
        if (!CommitSoftwareLaunch(release, quote, owner)) return false;
        _rivalProductResearch.SoftwareLibrary.Add(new(project.CompanyId, release));
        return true;
    }
    private double AdvanceRivalSoftwarePlan(AIStudio studio, string id, SoftwareProject plan, TalentApplicant[] team, decimal wage,
        IReadOnlyDictionary<long, double> shares = null, double management = 1)
    {
        double attendance = 0;
        string company = CompetitorAI.IndustryStudioId(studio);
        var toolchain = F11SoftwareBenefits(plan, company);
        double training = plan.ProductLine is not { } line ? 1 : line.Targets
            .Select(target => SoftwareProductLine.DevelopmentLanguage(line, target)).Distinct(StringComparer.Ordinal)
            .Select(language => B06LanguageTraining(company, language, GameMonth - 1)).DefaultIfEmpty(1).Average();
        if (team.Length > 0 && plan.Progress < 100 && B07EnsureSoftwareEngine(plan, GameMonth, team.Length, studio))
        {
            var lead = team.Where(person => MarketEmployee(person).Talent.HasDomain(TalentDomain.Software))
                .OrderByDescending(person => F19RivalAbility(person, RivalProductKind.Software)).ThenBy(person => person.Id).FirstOrDefault();
            if (lead == null) return 0;
            double skill = 35 + Math.Clamp(F19RivalAbility(lead, RivalProductKind.Software) / 10, 0, 10) * 6;
            double leadShare = F19RivalEffort(lead, RivalProductKind.Software) * (shares?.GetValueOrDefault(lead.Id) ?? 1);
            double helpers = team.Where(person => person.Id != lead.Id).Sum(person =>
                F19RivalEffort(person, RivalProductKind.Software) * (shares?.GetValueOrDefault(person.Id) ?? 1));
            int days = _calendar.MonthLength(GameMonth - 1);
            double left = days;
            while (left > 1e-8 && plan.Progress < 100)
            {
                int stage = plan.Stage;
                double capacity = SoftwareProductLine.ProjectCapacity(skill, leadShare, helpers, SoftwareKnows("multithread"), false);
                double rate = 100 * capacity * toolchain.Work * training * management /
                    (SoftwareProductLine.BaseProjectDays(plan, stage) * (plan.ProductLine?.MainProjectWorkMultiplier ?? 1));
                if (!(rate > 0)) break;
                double boundary = (stage + 1) * 100d / 3;
                double points = Math.Min(left * rate, boundary - plan.Progress);
                if (!(points > 0)) break;
                double time = points / rate;
                decimal assigned = team.Length * (decimal)(time / days);
                if (!TryAttributeRivalResearchLabor(studio, assigned * LanguageResearchNumbers.PersonMonthCost(wage), assigned * wage, id)) break;
                F21AttributeSoftware(plan, stage, StudioPostingMonth, (double)(assigned * LanguageResearchNumbers.PersonMonthCost(wage)), studio);
                var metrics = Enumerable.Range(0, 4).Select(axis => SoftwareProductLine.ProjectMetricGain(plan, stage, axis, skill,
                    points, rate, time, false)).ToArray();
                double defects = SoftwareProductLine.ProjectDefectDelta(plan, stage, skill, points, time, false,
                    leadShare, helpers, SoftwareKnows("memory_v1")) * TalentProgression.DefectMultiplier(lead.Rank);
                metrics[0] *= toolchain.Performance;
                SoftwareProductLine.AdvanceProject(plan, points, metrics, toolchain.Defects(defects));
                left -= time;
                attendance += time / days;
            }
        }
        return attendance;
    }

    private void CancelRivalChipResearch(RivalProductResearchProject project) =>
        HardwareDevelopment.Chips.RemoveAll(chip => chip.Id == project.Id && !chip.PublishedMonth.HasValue);
}
