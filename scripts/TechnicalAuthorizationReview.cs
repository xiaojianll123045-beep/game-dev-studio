using System;
using System.Collections.Generic;
using System.Linq;

public static class TechnicalAuthorization
{
    public static TechAuthorizationPolicy Policy(GameManager game) => game?.GroupPolicy.Technology ?? new();
    public static TechAuthorizationPolicy ProjectPolicy(GameProject project) => project?.WizardPlan?.TechnologyMandate?.Policy ?? new();
    public static bool SetPolicy(GameManager game, TechAuthorizationPolicy policy) => game != null &&
        policy is { Valid: true } && game.TrySetExecutivePolicy(game.GroupPolicy with { Technology = policy }, out _);

    internal static Employee[] TeamLeaders(GameManager game, Team team) => team?.Members
        .Where(e => e.Id > 0 && ProjectLeads.Present(e) && game?.IsActiveTalentSupervisor(e) != true)
        .OrderByDescending(Ability).ThenByDescending(e => e.ProjectsCompleted).ThenBy(e => e.Id).ToArray() ?? Array.Empty<Employee>();

    public static IReadOnlyList<Employee> Leaders(GameProject project) =>
        project == null ? Array.Empty<Employee>() : TeamLeaders(Services.GameManager, AssignedTeam(project));

    private static Team AssignedTeam(GameProject project) => GameDevManager.ProductionTeam(project) ??
        Services.TeamManager?.Teams.FirstOrDefault(team => team.DesktopId == project.WizardPlan?.TeamId &&
            (team.CurrentProject == null || team.CurrentProject == project));

    internal static double Ability(Employee employee) => employee == null ? 0 :
        Math.Clamp((.6 * ProjectLeads.Raw(employee, 0, false) + .4 * ProjectLeads.Raw(employee, 4, false)) *
            ProjectLeads.Energy(employee) / 10, 0, 1);

    internal static double Risk(Employee leader, int rewrites, int languages, int systems, bool vendor) =>
        Math.Clamp(.5 * (1 - Ability(leader)) + .25 * Math.Min(1, rewrites / (double)Math.Max(1, systems)) +
            .15 * Math.Min(1, (languages - 1) / (double)Math.Max(1, systems)) + (vendor ? .1 : 0), 0, 1);

    internal static decimal Payroll(GameManager game, Team team) => team?.Members.Sum(member =>
        (decimal)Math.Max(0, game?.IndustryPayrollCost(member) ?? 0)) ?? 0;

    internal static TechProposalMetrics Metrics(decimal cost, double months, double coverage, decimal portCost, int languages, double risk)
    {
        // A sensitivity band based on owner capability and integration exposure. It is not a statistical confidence interval.
        double uncertainty = .05 + risk * .35;
        return new(cost, months, coverage, portCost, languages, risk,
            decimal.Floor(cost * (1 - (decimal)uncertainty * .5m)), decimal.Ceiling(cost * (1 + (decimal)uncertainty)),
            Math.Max(0, months * (1 - uncertainty * .5)), months * (1 + uncertainty));
    }

    internal static double Coverage(GameManager game, IEnumerable<string> systems, IReadOnlyDictionary<string, int> majors = null,
        IReadOnlyDictionary<string, string[]> targetIsasBySystem = null)
    {
        IEnumerable<TechMarketTarget> Targets(string id)
        {
            int? major = majors != null && majors.TryGetValue(id, out int value) && value > 0 ? value : null;
            if (targetIsasBySystem != null)
            {
                foreach (string isa in WizardProjectPlan.NormalizeIsaIds(targetIsasBySystem.GetValueOrDefault(id)))
                    yield return new(SystemId: id, IsaId: isa, MajorVersion: major);
            }
            else yield return new(SystemId: id, MajorVersion: major);
        }
        var targets = systems.SelectMany(Targets);
        return TechMarket.CaptureAudience(game).Coverage(targets, forms: [MarketDeviceForm.Computer, MarketDeviceForm.Console,
            MarketDeviceForm.Handheld, MarketDeviceForm.Mobile, MarketDeviceForm.Arcade]).Share;
    }

    internal static NewGameIssue Issue(TechReviewReason reason) => reason == TechReviewReason.None ? null : new("technology", Message(reason));

    internal static string Message(TechReviewReason reason)
    {
        var labels = new List<string>();
        void Add(TechReviewReason flag, string zh, string en) { if ((reason & flag) != 0) labels.Add(Loc.UiText(zh, en)); }
        Add(TechReviewReason.LeaderUnavailable, "技术负责人不可用", "Technical lead unavailable");
        Add(TechReviewReason.Budget, "超出授权预算", "Exceeds authorized budget");
        Add(TechReviewReason.Deadline, "超出授权工期", "Exceeds authorized schedule");
        Add(TechReviewReason.Coverage, "低于最低市场覆盖率", "Below minimum market coverage");
        Add(TechReviewReason.Languages, "超出语言数量上限", "Exceeds language limit");
        Add(TechReviewReason.PortCost, "超出移植费用上限", "Exceeds porting budget");
        Add(TechReviewReason.Risk, "超出授权风险上限", "Exceeds authorized risk");
        Add(TechReviewReason.Technology, "签约技术条件变化", "Signed technology conditions changed");
        Add(TechReviewReason.RequirementsChanged, "项目预估出现重大变化，请复核", "The project forecast changed materially. Review the mandate.");
        return string.Join(" · ", labels);
    }

    public static TechMandateReview Review(GameManager game, GameProject project)
    {
        if (game == null || project?.WizardPlan?.TechnologyMandate is not { } mandate || project.IsReleased || project.IsCancelledAfterProto)
            return new(TechMandateState.Inactive, TechReviewReason.None, 0, 0);
        if (mandate.Direct) return new(TechMandateState.Direct, TechReviewReason.None, 0, 0);
        var (metrics, reason) = Current(game, project, mandate);
        if (metrics != null && mandate.Metrics is { } baseline && (metrics.Months > baseline.MonthsHigh ||
            metrics.TotalCost > baseline.CostHigh || baseline.Coverage - metrics.Coverage >= .1 ||
            metrics.Risk - baseline.Risk >= .15)) reason |= TechReviewReason.RequirementsChanged;
        return new(reason == TechReviewReason.None ? TechMandateState.Active : TechMandateState.ReviewRequired,
            reason, mandate.LeaderId, metrics?.Months ?? 0);
    }

    private static (TechProposalMetrics Metrics, TechReviewReason Reason) Current(GameManager game, GameProject project, TechProjectMandate mandate)
    {
        var plan = project.WizardPlan;
        var dev = game.GetNodeOrNull<GameDevManager>("GameDevManager");
        var team = AssignedTeam(project);
        var leader = TeamLeaders(game, team).FirstOrDefault(e => e.Id == mandate.LeaderId);
        var reason = leader == null ? TechReviewReason.LeaderUnavailable : TechReviewReason.None;
        if (mandate.Metrics == null || mandate.Policy is not { Valid: true } || dev == null || plan.SystemIds is not { Length: > 0 })
            return (null, reason | TechReviewReason.Technology);
        var renewal = game.B07PreviewGameEngineRenewal(project);
        if (dev.F06BuildTechnologyBlock(project, plan.SystemIds) != null || !renewal.Allowed)
            reason |= TechReviewReason.Technology;
        if (team != null && game.IndustryTeamOnAuditContract(team)) reason |= TechReviewReason.LeaderUnavailable;
        var baseline = mandate.Metrics;
        double elapsed = Math.Max(0, game.GameMonth - mandate.ApprovedMonth);
        var forecast = team == null ? null : dev.ForecastRemainingMonths(project, team);
        double months = forecast.HasValue ? elapsed + forecast.Value : Math.Max(elapsed, baseline.Months);
        decimal spent = Math.Max(0, project.DevelopmentCost) + (decimal)plan.MarketingBudget + (project.Producer?.Spent ?? 0);
        decimal payRate = Payroll(game, team);
        // Reprice the approved labor at today's staffing and pace. Calendar time includes gates during which full payroll is not charged to this project.
        decimal payrollRatio = mandate.SignedCrewPayroll > 0 && payRate > 0 ? payRate / mandate.SignedCrewPayroll : 1;
        decimal scheduleRatio = mandate.SignedMonths > 0 ? (decimal)(months / mandate.SignedMonths) : 1;
        decimal projected = Math.Max(mandate.SignedCost - mandate.SignedLabor +
            mandate.SignedLabor * payrollRatio * scheduleRatio + (project.Producer?.Spent ?? 0), spent);
        if (project.Blueprint?.Prototype is { } prototype)
            projected = Math.Max(projected, spent + Math.Max(0, prototype.Remainder - prototype.ProductionPaid) + renewal.Due);
        // Project accounting has no separate actual port ledger. Reprice the signed adaptation work by current payroll.
        decimal portCost = mandate.PortPersonMonths > 0 && team?.Members.Count > 0
            ? mandate.PortPersonMonths * payRate / team.Members.Count : baseline.PortCost;
        double risk = Math.Clamp(baseline.Risk + (mandate.LeaderAbility - Ability(leader)) * .5, 0, 1);
        var metrics = Metrics(projected, months, Coverage(game, plan.SystemIds, plan.SystemMajors, plan.TargetIsasBySystem),
            portCost, baseline.LanguageCount, risk);
        return (metrics, reason | mandate.Policy.Check(metrics));
    }

    private static bool CanChange(GameManager game, GameProject project) => game != null && !game.ModDecisionReadOnly &&
        project is { IsReleased: false, IsCancelledAfterProto: false } && game.TechnicalDecisionAvailable(project);

    public static bool ReplaceLeader(GameManager game, GameProject project, int employeeId)
    {
        if (!CanChange(game, project) || project.WizardPlan?.TechnologyMandate is not { Direct: false } mandate ||
            TeamLeaders(game, AssignedTeam(project)).FirstOrDefault(e => e.Id == employeeId) is not { } employee) return false;
        SetMandate(project, mandate with { LeaderId = employeeId });
        Appoint(project, employee);
        game.RefreshTechnicalMandate();
        return true;
    }

    public static bool Reapprove(GameManager game, GameProject project, TechAuthorizationPolicy policy)
    {
        if (!CanChange(game, project) || policy is not { Valid: true } ||
            project.WizardPlan?.TechnologyMandate is not { Direct: false } mandate) return false;
        var updated = mandate with { Policy = policy };
        var (metrics, reason) = Current(game, project, updated);
        if (metrics == null || reason != TechReviewReason.None) return false;
        SetMandate(project, updated with { Metrics = metrics, LeaderAbility = Ability(Leaders(project).First(e => e.Id == mandate.LeaderId)) });
        game.RefreshTechnicalMandate();
        return true;
    }

    public static bool TakeOver(GameManager game, GameProject project)
    {
        if (!CanChange(game, project) || project.WizardPlan?.TechnologyMandate is not { Direct: false } mandate) return false;
        SetMandate(project, mandate with { Direct = true, LeaderId = 0 });
        game.SetProducer(project, 0);
        game.RefreshTechnicalMandate();
        return true;
    }

    private static void SetMandate(GameProject project, TechProjectMandate mandate) =>
        project.WizardPlan = project.WizardPlan with { TechnologyMandate = mandate };

    internal static void ApplySigned(GameManager game, GameProject project, Team team)
    {
        if (project.WizardPlan?.TechnologyMandate is not { Direct: false } mandate ||
            TeamLeaders(game, team).FirstOrDefault(e => e.Id == mandate.LeaderId) is not { } employee) return;
        Appoint(project, employee);
    }

    internal static bool AllowsAdditionalSpend(GameManager game, GameProject project, long price)
    {
        if (price <= 0 || project.WizardPlan?.TechnologyMandate is not { Direct: false, Policy.MaxBudget: > 0 } mandate) return true;
        var (metrics, _) = Current(game, project, mandate);
        return metrics != null && metrics.TotalCost + price <= mandate.Policy.MaxBudget;
    }

    private static void Appoint(GameProject project, Employee employee)
    {
        project.ModuleLeads ??= new();
        // Core engineering is axis zero in the existing production model.
        project.ModuleLeads.Owners[0] = employee.Id;
        project.ModuleLeads.Locked |= 1;
    }
}

public partial class GameManager
{
    internal bool TechnicalDecisionAvailable(GameProject project) => ProducerAvailable && !_gameOver && !_closingMonth &&
        _devMgr.Projects.Contains(project);
    internal void RefreshTechnicalMandate() => MarkHUDDirty();
}
