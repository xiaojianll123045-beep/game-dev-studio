using System;
using System.Collections.Generic;
using System.Linq;

public enum TechProposalKind { Conservative, Balanced, Aggressive }
public enum TechMandateState { Inactive, Active, ReviewRequired, Direct }

[Flags]
public enum TechReviewReason
{
    None = 0, LeaderUnavailable = 1, Budget = 2, Deadline = 4, Coverage = 8, Languages = 16,
    PortCost = 32, Risk = 64, Technology = 128, RequirementsChanged = 256
}

public sealed record TechAuthorizationPolicy
{
    public long MaxBudget { get; init; }
    public int MaxMonths { get; init; }
    public double MinCoverage { get; init; }
    public int MaxLanguages { get; init; }
    public long MaxPortCost { get; init; }
    public double MaxRisk { get; init; } = 1;

    internal bool Valid => MaxBudget >= 0 && MaxMonths >= 0 && MinCoverage is >= 0 and <= 1 &&
        MaxLanguages >= 0 && MaxPortCost >= 0 && MaxRisk is >= 0 and <= 1;

    internal TechReviewReason Check(TechProposalMetrics metrics)
    {
        var reason = TechReviewReason.None;
        if (MaxBudget > 0 && metrics.TotalCost > MaxBudget) reason |= TechReviewReason.Budget;
        if (MaxMonths > 0 && metrics.Months > MaxMonths) reason |= TechReviewReason.Deadline;
        if (metrics.Coverage < MinCoverage) reason |= TechReviewReason.Coverage;
        if (MaxLanguages > 0 && metrics.LanguageCount > MaxLanguages) reason |= TechReviewReason.Languages;
        if (MaxPortCost > 0 && metrics.PortCost > MaxPortCost) reason |= TechReviewReason.PortCost;
        if (metrics.Risk > MaxRisk) reason |= TechReviewReason.Risk;
        return reason;
    }
}

public sealed partial record ExecutivePolicy
{
    public TechAuthorizationPolicy Technology { get; init; } = new();
}

public sealed record TechProposalMetrics(decimal TotalCost, double Months, double Coverage, decimal PortCost, int LanguageCount,
    double Risk, decimal CostLow, decimal CostHigh, double MonthsLow, double MonthsHigh);

internal sealed record TechAuthorizationProposal(TechProposalKind Kind, TechProposalMetrics Metrics, string PrimaryLanguage,
    IReadOnlyList<string> ReserveLanguages, IReadOnlyDictionary<string, string> TargetLanguages, string TeamId,
    int LeaderId, string LeaderName, TechAuthorizationPolicy Policy, NewGameIssue Issue, decimal PortPersonMonths = 0,
    double LeaderAbility = 0, long SignedLabor = 0, decimal SignedCrewPayroll = 0,
    IsaBuildProfile? InstructionBuild = null)
{
    internal IReadOnlyDictionary<string, string[]> TargetIsasBySystem { get; init; }
    internal IReadOnlyDictionary<string, int> SystemMajors { get; init; }
}

public sealed record TechProjectMandate(TechProposalKind Kind, TechProposalMetrics Metrics, TechAuthorizationPolicy Policy,
    int LeaderId, int ApprovedMonth, bool Direct = false)
{
    public decimal PortPersonMonths { get; init; }
    public double LeaderAbility { get; init; }
    public long SignedLabor { get; init; }
    public decimal SignedCrewPayroll { get; init; }
    public decimal SignedCost { get; init; }
    public double SignedMonths { get; init; }
}

public sealed record TechMandateReview(TechMandateState State, TechReviewReason Reason, int LeaderId, double EstimatedMonths);

internal sealed class TechAuthorizationSession
{
    private readonly Func<NewGameDraft, TechProposalKind, TechAuthorizationPolicy, TechAuthorizationProposal> quote;
    private readonly Dictionary<TechAuthorizationProposal, NewGameDraft> candidates = new(ReferenceEqualityComparer.Instance);
    private NewGameDraft reviewed;
    private readonly Func<bool> requiresApproval;
    internal bool IsDirect { get; private set; }
    internal TechAuthorizationProposal Approved { get; private set; }
    private readonly GameManager game;

    internal TechAuthorizationSession(GameManager game,
        Func<NewGameDraft, TechProposalKind, TechAuthorizationPolicy, TechAuthorizationProposal> quote,
        Func<NewGameDraft, IReadOnlyList<NewGameSystem>> quoteTargets, Func<bool> requiresApproval)
    {
        this.game = game;
        this.quote = quote;
        this.quoteTargets = quoteTargets;
        this.requiresApproval = requiresApproval;
    }

    internal IReadOnlyList<TechAuthorizationProposal> Propose(NewGameDraft draft, TechAuthorizationPolicy policy)
    {
        Reset();
        if (draft == null || policy is not { Valid: true }) return Array.Empty<TechAuthorizationProposal>();
        using var preview = game.BeginGameWizardPreview();
        var available = quoteTargets(draft);
        var ordered = available.Where(row => row.LockedReason == null && !row.Target.IsMain)
            .OrderByDescending(row => row.ActiveUnits).ThenBy(row => row.Target.SystemId, StringComparer.Ordinal).ToArray();
        var result = new List<TechAuthorizationProposal>(3);
        foreach (var kind in Enum.GetValues<TechProposalKind>())
        {
            var candidate = Copy(draft);
            if (candidate.SystemIds.Count > 0 && kind == TechProposalKind.Conservative)
            {
                string main = candidate.SystemIds[0];
                var lowMigration = ordered.Where(row => row.Adaptation?.Status == AdaptationStatus.LowMigration)
                    .Select(row => row.Target.SystemId).ToHashSet(StringComparer.Ordinal);
                candidate.SystemIds = candidate.SystemIds.Where(id => id == main || lowMigration.Contains(id)).ToList();
                candidate.RewriteIds.IntersectWith(candidate.SystemIds);
            }
            var proposal = quote(candidate, kind, policy);
            if (kind == TechProposalKind.Conservative && proposal.Issue != null && !candidate.SystemIds.SequenceEqual(draft.SystemIds))
            {
                candidate = Copy(draft);
                proposal = quote(candidate, kind, policy);
            }
            if (kind == TechProposalKind.Aggressive && candidate.SystemIds.Count > 0)
            {
                var expansionPolicy = policy with { MinCoverage = 0 };
                var current = quote(candidate, kind, expansionPolicy);
                foreach (var row in ordered.Where(row => row.ActiveUnits > 0 && !draft.SystemIds.Contains(row.Target.SystemId)).Take(8))
                {
                    var expanded = Copy(candidate);
                    expanded.SystemIds.Add(row.Target.SystemId);
                    var option = quote(expanded, kind, expansionPolicy);
                    if (option.Issue != null || current.Metrics != null && option.Metrics.Coverage <= current.Metrics.Coverage) continue;
                    candidate = expanded;
                    current = option;
                }
                proposal = quote(candidate, kind, policy);
            }
            candidates.Add(proposal, candidate);
            result.Add(proposal);
        }
        source = Copy(draft);
        return result;
    }

    private NewGameDraft source;
    private readonly Func<NewGameDraft, IReadOnlyList<NewGameSystem>> quoteTargets;

    internal bool Approve(TechAuthorizationProposal proposal, NewGameDraft draft, out NewGameIssue issue)
    {
        issue = Changed();
        if (proposal == null || !candidates.TryGetValue(proposal, out var template) || !Same(source, draft)) return false;
        using var preview = game.BeginGameWizardPreview();
        var current = quote(template, proposal.Kind, proposal.Policy);
        if (current.Issue != null || !EqualQuote(proposal, current)) { issue = current.Issue ?? issue; return false; }
        draft.SystemIds = template.SystemIds.ToList();
        draft.RewriteIds = new(template.RewriteIds, StringComparer.Ordinal);
        draft.TargetIsasBySystem = CopyIsaSelections(template);
        reviewed = Copy(draft);
        Approved = current;
        IsDirect = false;
        candidates.Clear();
        issue = null;
        return true;
    }

    internal bool TakeOver()
    {
        Reset();
        IsDirect = true;
        return true;
    }

    internal void Reset()
    {
        Approved = null;
        reviewed = null;
        source = null;
        IsDirect = false;
        candidates.Clear();
    }

    internal NewGameIssue ValidateApproved(NewGameDraft draft)
    {
        if (IsDirect || !requiresApproval()) return null;
        if (Approved == null) return new("technology", Loc.UiText("请先采纳技术方案，或选择亲自接管技术。",
            "Apply a technology proposal or take direct control of technology."));
        if (!Same(reviewed, draft)) return Changed();
        var current = quote(draft, Approved.Kind, Approved.Policy);
        return current.Issue ?? (EqualQuote(Approved, current) ? null : Changed());
    }

    internal TechProjectMandate SignedMandate(NewGameDraft draft) => IsDirect && requiresApproval()
        ? new(TechProposalKind.Balanced, null, TechnicalAuthorization.Policy(game), 0, game.GameMonth, Direct: true)
        : requiresApproval() && Approved != null && Same(reviewed, draft)
        ? new(Approved.Kind, Approved.Metrics, Approved.Policy, Approved.LeaderId, game.GameMonth)
            { PortPersonMonths = Approved.PortPersonMonths, LeaderAbility = Approved.LeaderAbility,
                SignedLabor = Approved.SignedLabor, SignedCrewPayroll = Approved.SignedCrewPayroll,
                SignedCost = Approved.Metrics.TotalCost, SignedMonths = Approved.Metrics.Months } : null;

    private static NewGameIssue Changed() => new("technology", Loc.Tr("newgame.flow.recheck"));
    private static bool EqualQuote(TechAuthorizationProposal a, TechAuthorizationProposal b) => a.Metrics == b.Metrics &&
        a.PortPersonMonths == b.PortPersonMonths && a.LeaderAbility == b.LeaderAbility &&
        a.SignedLabor == b.SignedLabor && a.SignedCrewPayroll == b.SignedCrewPayroll &&
        a.InstructionBuild == b.InstructionBuild &&
        WizardProjectPlan.SameTargetIsas(a.TargetIsasBySystem, b.TargetIsasBySystem) &&
        SameMajors(a.SystemMajors, b.SystemMajors) &&
        a.LeaderId == b.LeaderId && a.TargetLanguages.Count == b.TargetLanguages.Count &&
        a.TargetLanguages.All(pair => b.TargetLanguages.TryGetValue(pair.Key, out var language) && language == pair.Value);

    private static bool Same(NewGameDraft a, NewGameDraft b) => a != null && b != null && a.Name == b.Name && a.Genre == b.Genre &&
        a.Theme == b.Theme && a.Philosophy == b.Philosophy && a.IPName == b.IPName && a.LanguageId == b.LanguageId &&
        a.EngineId == b.EngineId && a.TeamId == b.TeamId && a.BaseMonths == b.BaseMonths && a.Scale == b.Scale &&
        a.MarketingBudget == b.MarketingBudget && a.StaggeredRelease == b.StaggeredRelease && a.RequireIsaExtensions == b.RequireIsaExtensions &&
        a.SystemIds.SequenceEqual(b.SystemIds) && a.MiddlewareIds.SequenceEqual(b.MiddlewareIds) &&
        a.TargetIsasBySystem.Count == b.TargetIsasBySystem.Count && a.TargetIsasBySystem.All(pair =>
            b.TargetIsasBySystem.TryGetValue(pair.Key, out var ids) && pair.Value.SetEquals(ids)) &&
        a.ReserveLanguageIds.SequenceEqual(b.ReserveLanguageIds) && a.RewriteIds.SetEquals(b.RewriteIds) &&
        a.Design.Shares().SequenceEqual(b.Design.Shares()) && a.Resources.Shares().SequenceEqual(b.Resources.Shares());

    private static bool SameMajors(IReadOnlyDictionary<string, int> a, IReadOnlyDictionary<string, int> b) =>
        a == null || b == null ? a == b : a.Count == b.Count && a.All(pair =>
            b.TryGetValue(pair.Key, out int major) && major == pair.Value);

    private static Dictionary<string, HashSet<string>> CopyIsaSelections(NewGameDraft draft) =>
        draft.TargetIsasBySystem.ToDictionary(pair => pair.Key,
            pair => new HashSet<string>(pair.Value, StringComparer.Ordinal), StringComparer.Ordinal);

    private static NewGameDraft Copy(NewGameDraft draft)
    {
        var result = new NewGameDraft
        {
            Name = draft.Name, Genre = draft.Genre, Theme = draft.Theme, Philosophy = draft.Philosophy, IPName = draft.IPName,
            LanguageId = draft.LanguageId, EngineId = draft.EngineId, TeamId = draft.TeamId, BaseMonths = draft.BaseMonths,
            Scale = draft.Scale, MarketingBudget = draft.MarketingBudget, StaggeredRelease = draft.StaggeredRelease,
            RequireIsaExtensions = draft.RequireIsaExtensions,
            SystemIds = draft.SystemIds.ToList(), MiddlewareIds = draft.MiddlewareIds.ToList(),
            TargetIsasBySystem = CopyIsaSelections(draft),
            ReserveLanguageIds = draft.ReserveLanguageIds.ToList(), RewriteIds = new(draft.RewriteIds, StringComparer.Ordinal)
        };
        result.Design.RestoreShares(draft.Design.Shares());
        result.Resources.RestoreShares(draft.Resources.Shares());
        return result;
    }
}

internal sealed partial class NewGameWorkflow
{
    private TechAuthorizationSession authorization;
    internal TechAuthorizationSession TechnologyMandate => authorization ??= new(game, QuoteTechnology, Systems,
        () => Leadership.Delegated && game.ProducerChoiceAvailable);

    private TechAuthorizationProposal QuoteTechnology(NewGameDraft draft, TechProposalKind kind, TechAuthorizationPolicy policy)
    {
        var team = FindTeam(draft);
        var leader = TechnicalAuthorization.TeamLeaders(game, team).FirstOrDefault();
        var mapped = GetTargetLanguages(draft);
        var issue = Validate(draft, 1) ?? ValidateTechnology(draft, mapped) ?? Validate(draft, 4);
        var estimate = issue == null ? ConfirmedEstimate(draft, mapped) : null;
        TechProposalMetrics metrics = null;
        IsaBuildProfile? instructionBuild = null;
        WizardProjectPlan plan = null;
        double portWork = 0;
        long labor = 0;
        if (estimate != null)
        {
            plan = Plan(draft, mapped);
            instructionBuild = plan.SignedInstructionBuild;
            var model = technology.SignedModel(draft.SystemIds[0]);
            var contract = development.PreviewWizardProject(plan, estimate, model);
            var months = development.ForecastWizardMonths(draft, team, technology.ResolveEngine(draft.EngineId),
                technology.PlatformFor(draft.SystemIds[0]), plan, estimate, model);
            if (!contract.CanAfford || contract.EstimatedLaborCost == long.MaxValue)
                issue = new("budget", Loc.Tr("newgame.flow.budget"));
            else if (months is not > 0 || !float.IsFinite(months.Value))
                issue = new("months", Loc.Tr("newgame.flow.months"));
            else
            {
                decimal cost = (decimal)contract.ContractValue + contract.EstimatedLaborCost + contract.MarketingBudget +
                    contract.B07DependencyCost + contract.B07EstimatedRenewals;
                labor = contract.EstimatedLaborCost;
                portWork = estimate.Targets.Where(target => target.Included)
                    .Sum(target => target.IsMain ? target.AdditionalIsaPersonMonths : target.PersonMonths);
                decimal portCost = (decimal)Math.Clamp(portWork / estimate.TotalPersonMonths, 0, 1) * contract.EstimatedLaborCost;
                int languages = mapped.Values.Append(draft.LanguageId).Distinct(StringComparer.Ordinal).Count();
                double risk = TechnicalAuthorization.Risk(leader, estimate.Targets.Count(t => t.Included && t.Status == AdaptationStatus.Rewrite),
                    languages, draft.SystemIds.Count, WizardTechnology.UsesProjectEngine(draft.EngineId, mapped.Values) &&
                    game.IsExternalEngineId(draft.EngineId));
                metrics = TechnicalAuthorization.Metrics(cost, months.Value, TechnicalAuthorization.Coverage(game, draft.SystemIds,
                    plan.SystemMajors, plan.TargetIsasBySystem),
                    portCost, languages, risk);
                issue = TechnicalAuthorization.Issue(policy.Check(metrics));
            }
        }
        if (issue == null && (leader == null || metrics == null))
            issue = new("technology", Loc.Tr(leader == null ? "dev.no_idle_team" : "newgame.flow.systems"));
        return new(kind, metrics, draft.LanguageId, Array.AsReadOnly(draft.ReserveLanguageIds.ToArray()),
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(mapped), draft.TeamId, leader?.Id ?? 0,
            leader?.DisplayName ?? "", policy, issue, (decimal)portWork, TechnicalAuthorization.Ability(leader), labor,
            TechnicalAuthorization.Payroll(game, team), instructionBuild)
        {
            TargetIsasBySystem = plan?.CopyTargetIsas(plan.SystemIds),
            SystemMajors = plan?.SystemMajors?.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
        };
    }
}
