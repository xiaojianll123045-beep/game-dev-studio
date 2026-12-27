using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

internal sealed record AppliedResearchView(AppliedResearchDefinition Definition, bool WorldAvailable, bool CompanyUsable,
    bool IndependentlyDeveloped, WorldTechEvidence FirstEvidence, ImmutableArray<string> MissingPrerequisites,
    double PersonMonths, int RequiredPersonMonths, bool Prioritized, string ActiveTeamId,
    ImmutableArray<string> EligibleTeamIds, bool CanPrioritize);

public partial class GameManager
{
    internal bool HasAppliedResearch(string id) => AppliedResearchCatalog.Find(id) != null &&
        WorldTechnology.IsAvailable(id) && WorldTechnology.CanUse(PlayerTechCompany, id);

    private bool CanUseAppliedPrerequisite(string id) => WorldTechnology.IsAvailable(id) && WorldTechnology.CanUse(PlayerTechCompany, id);
    internal bool IsAppliedResearchPriority(string domain, string id) => ResearchPriority(domain) == id;
    private bool CanChangeAppliedResearch => !_closingMonth && !_gameOver && !ModDecisionReadOnly;

    internal IReadOnlyList<AppliedResearchView> GetAppliedResearch() =>
        AppliedResearchCatalog.Definitions.Select(BuildAppliedResearchView).ToImmutableArray();

    internal AppliedResearchView GetAppliedResearch(string id) =>
        AppliedResearchCatalog.Find(id) is { } definition ? BuildAppliedResearchView(definition) : null;

    private AppliedResearchView BuildAppliedResearchView(AppliedResearchDefinition definition)
    {
        string id = definition.Id;
        var missing = definition.Prerequisites.Where(tech => !CanUseAppliedPrerequisite(tech)).ToImmutableArray();
        var own = WorldTechnology.Receipt(id, "player/research/" + id);
        bool independentlyDeveloped = own is { CompanyId: PlayerTechCompany, Kind: WorldTechEvidenceKind.Actual,
            Source: "player_research" } && own.Month <= GameMonth;
        bool usable = HasAppliedResearch(id);
        bool priority = HasIndustryCampaign && ResearchPriority(definition.Domain) == id;
        string team = HasIndustryCampaign ? null : _techMgr.TeamResearchOrders.FirstOrDefault(o => o.TechId == id)?.TeamId;
        var eligible = HasIndustryCampaign || usable || !missing.IsEmpty || team != null
            ? ImmutableArray<string>.Empty
            : _teamMgr.Teams.Where(t => _techMgr.CanResearch(id, t)).Select(t => t.DesktopId)
                .Order(StringComparer.Ordinal).ToImmutableArray();
        return new(definition, WorldTechnology.IsAvailable(id), usable, independentlyDeveloped, WorldTechnology.FirstEvidence(id), missing,
            independentlyDeveloped ? definition.Info.RequiredManMonths : _techMgr.ResearchProgress.GetValueOrDefault(id),
            definition.Info.RequiredManMonths, priority, team, eligible,
            HasIndustryCampaign && CanChangeAppliedResearch && !usable && missing.IsEmpty);
    }

    // Priority is only a target selection. Payroll, reserved worker-hours, public grants,
    // domain shares and actual debits remain the portfolio's responsibility.
    internal bool TryPrioritizeAppliedResearch(string id, int quotedMonth)
    {
        if (!HasIndustryCampaign || !CanChangeAppliedResearch || quotedMonth != GameMonth ||
            AppliedResearchCatalog.Find(id) is not { } node || HasAppliedResearch(id) ||
            !node.Prerequisites.All(CanUseAppliedPrerequisite)) return false;
        var excluded = Industry.Portfolio?.Targets?.GetValueOrDefault(node.Domain)?.Excluded ??
            ImmutableSortedSet.Create<string>(StringComparer.Ordinal);
        SetResearchTargets(node.Domain, id, excluded.Remove(id), quotedMonth, IndustryTech);
        return ResearchPriority(node.Domain) == id;
    }

    internal bool TryStartAppliedResearch(string id, string teamId, long monthlyBudget, int quotedMonth) =>
        quotedMonth == GameMonth && AppliedResearchCatalog.Find(id) != null && FindResearchTeam(teamId) is { } team &&
        _techMgr.StartResearch(id, team, monthlyBudget);

    internal bool TryCancelAppliedResearch(string id, int quotedMonth)
    {
        if (!CanChangeAppliedResearch || quotedMonth != GameMonth || AppliedResearchCatalog.Find(id) is not { } node) return false;
        if (!HasIndustryCampaign)
        {
            if (!_techMgr.TeamResearchOrders.Any(order => order.TechId == id)) return false;
            _techMgr.CancelResearch(id);
            return true;
        }
        var choice = Industry.Portfolio?.Targets?.GetValueOrDefault(node.Domain);
        if (choice?.Priority != id) return false;
        SetResearchTargets(node.Domain, null, choice.Excluded, quotedMonth, IndustryTech);
        return true;
    }

    // Each effect independently consumes a documented, currently usable implementation.
    // Purchased licenses and reverse-engineered implementations retain their actual grades.
    internal bool CanDocumentAppliedImplementation(string id) =>
        AppliedResearchCatalog.Find(id) is { } node && node.Prerequisites.All(WorldTechnology.IsAvailable);

    internal double AppliedResearchFactor(AppliedResearchMetric metric, Func<AppliedResearchContext, bool> applies,
        GameProject shipment = null)
    {
        double factor = 1;
        foreach (var node in AppliedResearchCatalog.Definitions)
        {
            var effect = node.Effect;
            if (effect.Metric != metric || !applies(effect.Context) || !CanDeployAppliedTechnology(node.Id)) continue;
            double grade = shipment != null && CanDocumentAppliedImplementation(node.Id) ? PlayerSoftwareTechnologyGrade(shipment, node.Id) :
                WorldTechnology.UsableRestorationGrade(PlayerTechCompany, node.Id);
            factor *= 1 + effect.Percent * Math.Clamp(grade, 0, 1) / 100d;
        }
        return factor;
    }

    internal static bool AppliedHasCategory(IEnumerable<string> ids, ComponentCategory category)
    {
        if (ids == null) return false;
        var selected = ids as HashSet<string> ?? ids.ToHashSet(StringComparer.Ordinal);
        return selected.Count != 0 && GameComponentDB.GetAllWithMods().Any(c => c.Category == category && selected.Contains(c.Id));
    }

    internal bool AppliedNonAssembly(GameProject project) =>
        (project.WizardPlan?.LanguageId ?? project.BaseProject?.WizardPlan?.LanguageId) is { Length: > 0 } language
            ? !string.Equals(language, "ASM", StringComparison.OrdinalIgnoreCase)
            : CanDeployAppliedTechnology("applied.compiler.ir");

    internal IndustryBuildProfile ApplyResearchToBuild(GameProject project, IndustryBuildProfile profile)
    {
        bool Applies(AppliedResearchContext context) => context switch
        {
            AppliedResearchContext.NonAssembly => profile.AssemblyPercent < 100 && AppliedNonAssembly(project),
            AppliedResearchContext.Port => project.PostRelease == PostReleaseType.Port,
            AppliedResearchContext.OwnEngine => profile.OwnToolchain == true,
            AppliedResearchContext.FullProduction => GameDevManager.UsesFullProduction(project),
            _ => false
        };
        // Compiler, SDK and regression effects are build-side tooling, not a patent assertion that
        // the resulting executable itself implements a compiler or test framework.
        return profile with
        {
            Speed = profile.Speed * AppliedResearchFactor(AppliedResearchMetric.BuildSpeed, Applies),
            PortLabor = profile.PortLabor * AppliedResearchFactor(AppliedResearchMetric.PortLabor, Applies),
            BugRate = profile.BugRate * AppliedResearchFactor(AppliedResearchMetric.Defects, Applies)
        };
    }

    internal (double Bandwidth, double FrameSpeed) AppliedRuntimeBenefits(GameProject project, double bandwidth, double frameSpeed)
    {
        bool Applies(AppliedResearchContext context) => context switch
        {
            AppliedResearchContext.NonAssembly => AppliedNonAssembly(project),
            AppliedResearchContext.LargeGame => project.Scale >= .7f,
            AppliedResearchContext.LargeMap => project.Blueprint?.Has(DesignBlueprint.LargeMaps) == true || project.EquippedComponents.Contains("open_world"),
            AppliedResearchContext.Visual => AppliedHasCategory(project.EquippedComponents, ComponentCategory.Visual),
            _ => false
        };
        return (bandwidth * AppliedResearchFactor(AppliedResearchMetric.StreamingBandwidth, Applies, project),
            frameSpeed * AppliedResearchFactor(AppliedResearchMetric.FrameSpeed, Applies, project));
    }

    internal (int Compute, int Storage) AppliedBlueprintLoad(int compute, int storage, bool compressed, IEnumerable<string> components, GameProject shipment = null)
    {
        bool Applies(AppliedResearchContext context) => context switch
        {
            AppliedResearchContext.Compression => compressed,
            AppliedResearchContext.Visual => AppliedHasCategory(components, ComponentCategory.Visual),
            AppliedResearchContext.Audio => AppliedHasCategory(components, ComponentCategory.Audio),
            _ => false
        };
        // Budgets bill whole units. A realized fractional saving grants one unit at minimum,
        // while the simulation baseline can never be driven below one.
        static int Load(int units, double factor) => units <= 1 || factor == 1 ? units :
            Math.Clamp((int)Math.Floor(units * factor), 1, units);
        return (Load(compute, AppliedResearchFactor(AppliedResearchMetric.RuntimeCompute, Applies, shipment)),
            Load(storage, AppliedResearchFactor(AppliedResearchMetric.PackedStorage, Applies, shipment)));
    }

    internal IndustryHardwareLimits ApplyResearchToHardware(IndustryHardwareLimits limits, bool ownSilicon) => limits with
    {
        YieldFactor = limits.YieldFactor * (ownSilicon ? AppliedResearchFactor(AppliedResearchMetric.ManufacturingYield,
            c => c == AppliedResearchContext.Hardware) : 1),
        BomFactor = limits.BomFactor * AppliedResearchFactor(AppliedResearchMetric.BoardBom, c => c == AppliedResearchContext.Hardware)
    };
}
