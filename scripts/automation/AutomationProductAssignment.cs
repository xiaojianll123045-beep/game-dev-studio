using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static string SoftwareCrewId(SoftwareProject project) => "software/" + project.DesktopId;
    private static string ChipCrewId(IndustryChipProject project) => "chip/" + project.Id;
    private static string BoardCrewId(IndustrySystemDesignProject project) => "board/" + project.Id;
    private static string LanguageCrewId(string id) => "language/" + id;
    private static string SystemCrewId(string id) => "system/" + id;
    private static string SystemMaintenanceCrewId(string id, int major) => FormattableString.Invariant($"system-maintenance/{id}/{major}");

    private IEnumerable<ProductCrewDemand> ProductCrewDemands(string overrideId = null, int? target = null)
    {
        if (_software.Current is { LaunchDay: 0 } software && (software.Progress < 100 || software.Focus != 0))
        {
            string id = SoftwareCrewId(software);
            var roles = new[] { TalentAbility.SoftwareArchitecture, TalentAbility.Interaction, TalentAbility.AI, TalentAbility.Audio };
            double work = SoftwareProductLine.BaseProjectDays(software, software.Stage) *
                (software.ProductLine?.MainProjectWorkMultiplier ?? 1) / WorkMonthDays;
            var slots = ProductSlots(id, overrideId, target, roles.Select((role, index) =>
                (role, work * software.Allocation[index] / 100d)).Append((TalentAbility.Program, work)).ToArray());
            yield return new(id, software.Name, TalentMarketDomain.Software, slots, Invested: software.MaterialsPaid);
        }
        foreach (var release in _software.Library.Where(r => r.MaintenanceDue > 0))
        {
            string id = SoftwareCrewId(release.Plan);
            yield return new(id, release.Plan.Name, TalentMarketDomain.Software,
                ProductSlots(id, overrideId, target, (TalentAbility.Program, 1)), Maintenance: true);
        }
        if (!HasIndustryCampaign) yield break;
        foreach (var project in HardwareDevelopment.Chips.Where(p => p.Spec.OwnerId == PlayerTechCompany && p.RemainingPersonYears > 0))
        {
            string id = ChipCrewId(project);
            yield return new(id, project.Spec.Name, TalentMarketDomain.Hardware, ProductSlots(id, overrideId, target,
                (TalentAbility.Microarchitecture, (project.ArchitecturePersonYears - project.ArchitectureWork) * 12),
                (TalentAbility.InstructionSet, (project.InstructionSetPersonYears - project.InstructionSetWork) * 12)),
                Invested: (decimal)project.MaskSpent);
        }
        foreach (var project in HardwareDevelopment.Systems.Where(p => p.OwnerId == PlayerTechCompany && p.RemainingPersonYears > 0))
        {
            string id = BoardCrewId(project);
            yield return new(id, project.Name, TalentMarketDomain.Hardware, ProductSlots(id, overrideId, target,
                (TalentAbility.BoardSystems, project.RemainingPersonYears * 6), (TalentAbility.HardwareValidation, project.RemainingPersonYears * 6)));
        }
        foreach (var project in LanguageResearch.Projects.Where(p => p.CompanyId == ProductResearchCompany && p.IsActive))
        {
            string id = LanguageCrewId(project.Id);
            double remaining = (double)(project.RequiredPersonMonths - project.CompletedPersonMonths);
            yield return new(id, LanguageResearchTitle(project), TalentMarketDomain.Languages, ProductSlots(id, overrideId, target,
                (TalentAbility.LanguageDesign, project.Plan == null ? 0 : remaining / 2),
                (TalentAbility.Compiler, project.Plan == null ? remaining : remaining / 2)), Invested: project.Spent);
        }
        foreach (var project in OsProjects.Projects.Where(p => p.CompanyId == ProductResearchCompany && p.Status == OsProjectStatus.InDevelopment))
        {
            string id = SystemCrewId(project.Id);
            double remaining = (project.RequiredPersonYears - project.CompletedPersonYears) * 12;
            yield return new(id, project.Name, TalentMarketDomain.Systems, ProductSlots(id, overrideId, target,
                (TalentAbility.Kernel, remaining / 2), (TalentAbility.DriverFirmware, remaining / 2)),
                Invested: (decimal)(project.CompletedPersonYears * project.CostPerPersonYear));
        }
        foreach (var project in OsProjects.FollowUps.Where(p => p.CompanyId == ProductResearchCompany))
        {
            string id = SystemCrewId(project.Id);
            yield return new(id, OsProjects.FindProduct(project.ProductId)?.Name ?? project.ProductId, TalentMarketDomain.Systems,
                ProductSlots(id, overrideId, target, (OsWorkAbility(project.Kind), (project.RequiredPersonYears - project.CompletedPersonYears) * 12)),
                Invested: (decimal)(project.CompletedPersonYears * project.CostPerPersonYear));
        }
        foreach (var product in OsProjects.Products.Where(p => p.CompanyId == ProductResearchCompany))
            foreach (var version in product.Versions.Where(v => !v.SupportEndedMonth.HasValue && v.Maintenance != null))
            {
                string id = SystemMaintenanceCrewId(product.Id, version.Major);
                var slots = overrideId == id && target != null || Automation.ProductStaffTargets.ContainsKey(id) && overrideId != id
                    ? ProductSlots(id, overrideId, target, (TalentAbility.Kernel, version.Maintenance.MonthlyPersonYears * 12))
                    : Enumerable.Repeat(TalentAbility.Kernel, Math.Max(1, (int)Math.Min(_empMgr.Employees.Count,
                        Math.Ceiling(version.Maintenance.MonthlyPersonYears * 12)))).ToArray();
                yield return new(id, product.Name, TalentMarketDomain.Systems, slots, Maintenance: true);
            }
    }

    private static TalentAbility OsWorkAbility(OsWorkKind kind) => kind == OsWorkKind.Driver ? TalentAbility.DriverFirmware : TalentAbility.Kernel;
    private bool CanJoinProductCrew(Employee e) => !IsActiveTalentSupervisor(e) &&
        _teamMgr.TeamOf(e)?.Task is null or TeamTask.None;
    private static int ProductSkill(Employee e, TalentAbility skill) => e.Talent.Ability(skill).Level;
    private string ProductAssignment(Employee e) => Automation.ProductPins.GetValueOrDefault(e.Id) ??
        Automation.ProductCrew.GetValueOrDefault(e.Id);

    private bool InSoftwareProductionCrew(Employee e)
    {
        string assignment = ProductAssignment(e);
        if (assignment != null && e.Hr.F19RotationProject == assignment && e.Hr.F19RotationAbility is int role &&
            F19FindMentor(e, assignment, (TalentAbility)role) == null) return false;
        if (e.IsFounder) return assignment == null || (_software.Current is { } current && assignment == SoftwareCrewId(current));
        if (_software.Current is not { } software) return assignment == null ||
            _software.Library.Any(r => r.MaintenanceDue > 0 && SoftwareCrewId(r.Plan) == assignment);
        string id = SoftwareCrewId(software);
        return assignment == id || assignment == null && !Automation.ProductStaffTargets.ContainsKey(id);
    }

    private bool PinProductCrew(Employee employee, string projectId)
    {
        if (PreviewProductPin(employee, projectId) != null) return false;
        if (projectId != employee.Hr.F19RotationProject) employee.Hr.F19RotationProject = null;
        if (projectId == null) { Automation.ProductPins.Remove(employee.Id); return true; }
        Automation.ProductCrew.Remove(employee.Id);
        Automation.ProductPins[employee.Id] = projectId;
        return true;
    }

    private void RecoverProductAssignments(IReadOnlyDictionary<int, Employee> staff)
    {
        var demands = ProductCrewDemands().ToDictionary(d => d.Id, StringComparer.Ordinal);
        foreach (var (id, project) in Automation.ProductPins.ToArray())
            if (!staff.TryGetValue(id, out var employee) || !employee.IsFounder && !CanJoinProductCrew(employee) || !demands.ContainsKey(project))
                Automation.ProductPins.Remove(id);
        foreach (var (id, project) in Automation.ProductCrew.ToArray())
            if (!staff.TryGetValue(id, out var employee) || employee.IsFounder || !CanJoinProductCrew(employee) || !demands.ContainsKey(project))
                Automation.ProductCrew.Remove(id);
        foreach (string id in Automation.ProductStaffTargets.Keys.Where(id => !demands.ContainsKey(id)).ToArray())
            Automation.ProductStaffTargets.Remove(id);
        foreach (int id in Automation.ProductHandovers.Keys.Where(id => !staff.ContainsKey(id)).ToArray())
            Automation.ProductHandovers.Remove(id);
    }

    private ProductCrewCandidate[] ProductCrewCandidates() => _empMgr.Employees
        .Where(e => CanJoinProductCrew(e) && (!e.IsFounder || Automation.ProductPins.ContainsKey(e.Id)))
        .Select(e => new ProductCrewCandidate(e.Id, AvailableForAutomation(e),
            !e.IsFounder && _teamMgr.TeamOf(e) == null && !HasAutomationPin(e.Id) && ResearchEmployeeReserved(e) < 1,
            e.ProjectsCompleted, e.Fatigue, role => ProductSkill(e, role))).ToArray();

    private void RunProductAssignments()
    {
        var a = Automation;
        if (!a.AssignEnabled) return;
        var summary = a.BeginMonth(GameMonth);
        var demands = ProductCrewDemands().ToArray();
        var previous = a.ProductCrew;
        a.ProductCrew = ProductCrewDispatch.Assign(demands, ProductCrewCandidates(), a.ProductPins, previous, a.AssignEnabled, B11ProductDispatchShare);
        foreach (var group in previous.Where(p => a.ProductCrew.GetValueOrDefault(p.Key) != p.Value).GroupBy(p => p.Value))
            AutomationAction("recover", ProductCrewName(group.Key, demands), group.Count());
        foreach (var group in a.ProductCrew.Where(p => previous.GetValueOrDefault(p.Key) != p.Value).GroupBy(p => p.Value))
        {
            summary.Assignments += group.Count();
            AutomationAction("assign", ProductCrewName(group.Key, demands), group.Count());
        }
        if (_software.Current is { } software)
            software.ModuleLeads.Owners = software.ModuleLeads.Recommend(SoftwareLeadRoster().ToArray(), ProjectLeads.SoftwareMask(software), true);
    }

    private string ProductCrewName(string id, IReadOnlyList<ProductCrewDemand> demands) => demands.FirstOrDefault(d => d.Id == id)?.Name ??
        _software.Library.FirstOrDefault(r => SoftwareCrewId(r.Plan) == id)?.Plan.Name ??
        (HasIndustryCampaign ? HardwareDevelopment.Chips.FirstOrDefault(p => ChipCrewId(p) == id)?.Spec.Name ??
            HardwareDevelopment.Systems.FirstOrDefault(p => BoardCrewId(p) == id)?.Name ??
            LanguageResearch.Projects.FirstOrDefault(p => LanguageCrewId(p.Id) == id)?.Plan?.Name ??
            OsProjects.FindProduct(id.StartsWith("system/", StringComparison.Ordinal) ? id[7..] : id)?.Name : null) ?? id;

    private F19CrewQuote ProductCrewEffort(string id, params TalentAbility[] roles)
    {
        var assignments = _empMgr.Employees.Where(e => CanJoinProductCrew(e) && ProductAssignment(e) == id &&
            (!e.IsFounder || Automation.ProductPins.GetValueOrDefault(e.Id) == id) &&
            GameDevManager.WorkingThisMonth(e) && e.SickDays <= 0).Select(e =>
        {
            int days = Math.Max(1, WorkMonthDays);
            double leave = Math.Clamp(1 - (double)e.PersonalLeaveWorkdays / days, 0, 1);
            var team = _teamMgr.TeamOf(e);
            double attendance = (team == null ? leave : team.MonthlyWorkShare(days) * team.ProductionAttendance(e, days)) *
                LeadershipMonthlyDeliveryShare(e) * (1 - LeadershipParallelFraction(e));
            int month = _closingMonth ? Math.Max(0, GameMonth - 1) : GameMonth;
            attendance -= SoftwareTimeAlreadyUsed(e.Id, month, days);
            return (e, attendance);
        });
        var roster = assignments.ToArray();
        var duties = id.StartsWith("chip/", StringComparison.Ordinal) ? B11ChipDuties(id, roster, roles) : null;
        return F19QuoteProductCrew(id, roster, roles, direct: true, duties);
    }

    private long AdvanceAssignedPlayerResearch(string fundedLanguage = null, string fundedSystem = null,
        F19CrewQuote fundedCrew = null, long fundedBudget = 0)
    {
        foreach (var project in LanguageResearch.Projects.Where(p => p.CompanyId == ProductResearchCompany && p.IsActive && p.Id != fundedLanguage).ToArray())
        {
            var quote = ProductCrewEffort(LanguageCrewId(project.Id), project.Plan == null ? [TalentAbility.Compiler] :
                [TalentAbility.LanguageDesign, TalentAbility.Compiler]);
            F19AdvanceLanguage(project, quote, null);
        }

        long paid = 0;
        var quotes = new Dictionary<string, F19CrewQuote>(StringComparer.Ordinal);
        var ongoing = OsProjects.Projects.Where(p => p.CompanyId == ProductResearchCompany && p.Status == OsProjectStatus.InDevelopment).ToArray();
        var followUps = OsProjects.FollowUps.Where(p => p.CompanyId == ProductResearchCompany).ToArray();
        string CrewFor(OsWorkRequest request) => request.Kind == OsWorkKind.Maintenance
            ? "system-maintenance/" + request.ProductId + "/" + request.WorkId : SystemCrewId(request.WorkId);
        bool AlreadyFunded(OsWorkRequest request) => request.Kind != OsWorkKind.Maintenance && request.WorkId == fundedSystem;
        AdvancePlayerOsMonth(GameMonth, request =>
        {
            var roles = request.Kind == OsWorkKind.InitialRelease ? new[] { TalentAbility.Kernel, TalentAbility.DriverFirmware } : [OsWorkAbility(request.Kind)];
            var quote = AlreadyFunded(request) ? fundedCrew : ProductCrewEffort(CrewFor(request), roles);
            quotes[CrewFor(request)] = quote;
            return (double)((AlreadyFunded(request) ? quote.AffordableWork(fundedBudget, (decimal)request.CostPerPersonYear / 12m) : quote.Capacity) / 12m);
        }, (request, work) =>
        {
            string id = CrewFor(request);
            var quote = quotes[id];
            decimal months = (decimal)work * 12m;
            string title = OsProjects.FindProduct(request.ProductId)?.Name ?? request.ProductId;
            decimal loaded = (decimal)(work * request.CostPerPersonYear);
            decimal cost = quote.IncrementalCost(loaded, months);
            if (AlreadyFunded(request))
            {
                if (!F19PayPortfolioWork(cost, fundedBudget, out paid)) return false;
            }
            else if (!F19PayPortfolioWork(cost, long.MaxValue, out _, title)) return false;
            if (request.Kind != OsWorkKind.Maintenance) F21RecordResearch(null, request.WorkId, loaded);
            F21AttributeDevelopment(null, F21OsDevelopmentId(request), KernelNextBookMonth, (double)loaded);
            F19RecordCrewWork(id, quote, months, request.Kind == OsWorkKind.Maintenance);
            return true;
        });
        foreach (var project in ongoing.Where(p => p.Status == OsProjectStatus.Published))
            F19CompleteResearch(SystemCrewId(project.Id), project.Name, industryAchievement: true);
        foreach (var work in followUps.Where(p => !OsProjects.FollowUps.Contains(p)))
            F19CompleteResearch(SystemCrewId(work.Id), OsProjects.FindProduct(work.ProductId)?.Name ?? work.ProductId,
                industryAchievement: work.Kind == OsWorkKind.MajorVersion);
        return paid;
    }

    private bool PayProductCrewOverhead(decimal loaded, decimal payroll, string title, string projectId, string developmentId = null)
    {
        if (!F19PayPortfolioWork(Math.Max(0m, loaded - payroll), long.MaxValue, out _, title)) return false;
        F21RecordResearch(null, projectId, loaded);
        F21AttributeDevelopment(null, developmentId, KernelNextBookMonth, (double)loaded);
        return true;
    }

    private void AdvancePlayerHardwareCrew()
    {
        if (!HasIndustryCampaign) return;
        foreach (var project in HardwareDevelopment.Chips.Where(p => p.Spec.OwnerId == PlayerTechCompany && p.RemainingPersonYears > 0))
        {
            var roles = project.ArchitectureWork == project.ArchitecturePersonYears ? new[] { TalentAbility.InstructionSet } :
                project.InstructionSetWork == project.InstructionSetPersonYears ? [TalentAbility.Microarchitecture] : [TalentAbility.InstructionSet, TalentAbility.Microarchitecture];
            var quote = ProductCrewEffort(ChipCrewId(project), roles);
            B11Staffing.B11SettleChip(project, quote,
                (loaded, payroll) => PayProductCrewOverhead(loaded, payroll, project.Spec.Name, project.Id),
                (track, work) => F19RecordCrewWork(ChipCrewId(project), track, work));
        }
        foreach (var project in HardwareDevelopment.Systems.Where(p => p.OwnerId == PlayerTechCompany && p.RemainingPersonYears > 0))
        {
            var quote = ProductCrewEffort(BoardCrewId(project), TalentAbility.BoardSystems, TalentAbility.HardwareValidation);
            decimal work = Math.Min((decimal)project.RemainingPersonYears * 12, quote.Capacity);
            decimal loaded = work * LanguageResearchNumbers.PersonMonthCost(quote.Wage);
            if (work > 0 && PayProductCrewOverhead(loaded, loaded - quote.IncrementalCost(loaded, work), project.Name, project.Id, "board/" + project.Id))
            {
                project.AdvanceDesign((double)(work / 12));
                F19RecordCrewWork(BoardCrewId(project), quote, work);
            }
        }
    }
}
