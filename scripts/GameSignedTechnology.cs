using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameProject
{
    internal IEnumerable<string> F06MarketSystemIds
    {
        get
        {
            if (WizardPlan?.SystemIds is not { Length: > 0 } ids) return Array.Empty<string>();
            if (!WizardPlan.StaggeredRelease) return ids;
            return ids.Take(Math.Clamp(WizardPlan.ReleasedSystemCount, 1, ids.Length));
        }
    }
}

public partial class GameDevManager
{
    private static string[] OrderedReleaseSystems(WizardProjectPlan plan, AdaptationTargetResult[] included, out int firstBatchSize)
    {
        firstBatchSize = 0;
        if (!plan.StaggeredRelease) return plan.SystemIds.ToArray();
        var dependencies = included.ToDictionary(row => row.SystemId, row => row.ImplementationSystemIds, StringComparer.Ordinal);
        var result = new List<string> { plan.SystemIds[0] };
        var visiting = new HashSet<string>(StringComparer.Ordinal) { plan.SystemIds[0] };
        var resolved = new HashSet<string>(StringComparer.Ordinal);
        bool Visit(string id)
        {
            if (resolved.Contains(id)) return true;
            if (!visiting.Add(id) || !dependencies.TryGetValue(id, out var required)) return false;
            if (!required.All(Visit)) return false;
            visiting.Remove(id);
            resolved.Add(id);
            result.Add(id);
            return true;
        }
        if (!dependencies[plan.SystemIds[0]].All(Visit)) return null;
        resolved.Add(plan.SystemIds[0]);
        firstBatchSize = result.Count;
        return plan.SystemIds.Skip(1).All(Visit) ? result.ToArray() : null;
    }

    private Dictionary<string, string> ResolveSigningLanguages(WizardProjectPlan plan)
    {
        int seats = Services.TeamManager?.Teams.FirstOrDefault(team => team.DesktopId == plan.TeamId)?.Members.Count ?? 1;
        bool engineLicensed = !_gm.IsExternalEngineId(plan.EngineId) || _gm.PreviewEnginePurchase(plan.EngineId, seats).Allowed;
        var assignment = WizardGameCoverage.Assign(_gm, plan.LanguageId, plan.ReserveLanguageIds, plan.EngineId,
            plan.SystemIds, plan.TargetIsasBySystem, plan.SystemMajors, engineLicensed);
        if (assignment.Count != plan.SystemIds.Length) return null;
        if (plan.TargetLanguages is { Count: > 0 } supplied &&
            (supplied.Count != assignment.Count || assignment.Any(row => supplied.GetValueOrDefault(row.Key) != row.Value))) return null;
        if (plan.TargetLanguageMajors is { Count: > 0 } majors && assignment.Values.Distinct().Any(id =>
            majors.GetValueOrDefault(id) != _gm.F11CompanyMajor(TechAvailabilityState.PlayerCompanyId, id))) return null;
        return assignment;
    }

    private WizardProjectPlan InheritDeliveredBuild(GameProject source)
    {
        if (source.WizardPlan is not { } plan) return null;
        var ids = source.F06MarketSystemIds.ToArray();
        return plan with
        {
            SystemIds = ids, StaggeredRelease = false, ReleasedSystemCount = 0, MarketingBudget = 0,
            SystemMajors = plan.SystemMajors?.Where(row => ids.Contains(row.Key)).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal),
            TargetLanguages = plan.TargetLanguages?.Where(row => ids.Contains(row.Key)).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal) ?? new(StringComparer.Ordinal),
            TargetLanguageMajors = plan.TargetLanguageMajors?.Where(row => ids.Any(id => plan.LanguageForSystem(id) == row.Key))
                .ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal) ?? new(StringComparer.Ordinal),
            TargetInstructionSets = plan.TargetInstructionSets?.Where(row => ids.Contains(row.Key))
                .ToDictionary(row => row.Key, row => row.Value.ToArray(), StringComparer.Ordinal) ?? new(StringComparer.Ordinal),
            TargetIsasBySystem = plan.CopyTargetIsas(ids),
            PlatformSdkTargets = _gm.WizardSdkTargets(ids), RewriteSystemIds = [], TechnologyMandate = null
        };
    }

    private Dictionary<string, string[]> SigningInstructionSets(IEnumerable<string> systems, IReadOnlyDictionary<string, int> majors)
    {
        var technology = new WizardTechnology(_gm);
        return systems.ToDictionary(id => id, id => technology.InstructionSetsFor(id,
                majors.TryGetValue(id, out int major) ? major : null).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            StringComparer.Ordinal);
    }

    private bool SigningTechnologyStillValid(WizardProjectPlan plan)
    {
        var languages = ResolveSigningLanguages(plan);
        if (languages == null) return false;
        var majors = _gm.GameSystemMajors(plan.SystemIds);
        if (majors.Count != plan.SystemMajors.Count || majors.Any(row => plan.SystemMajors.GetValueOrDefault(row.Key) != row.Value)) return false;
        if (!SigningTargetIsasValid(plan, languages, majors)) return false;
        var instructionSets = SigningInstructionSets(plan.SystemIds, majors);
        return instructionSets.All(row => plan.TargetInstructionSets.TryGetValue(row.Key, out var signed) && row.Value.SequenceEqual(signed));
    }

    private bool SigningTargetIsasValid(WizardProjectPlan plan, IReadOnlyDictionary<string, string> languages,
        IReadOnlyDictionary<string, int> majors)
    {
        if (plan.TargetIsasBySystem is not { } selected) return true;
        if (selected.Count != plan.SystemIds.Length) return false;
        if (plan.SystemMajors is { } signedMajors && (signedMajors.Count != majors.Count ||
            majors.Any(row => signedMajors.GetValueOrDefault(row.Key) != row.Value))) return false;
        var technology = new WizardTechnology(_gm);
        return plan.SystemIds.All(id => selected.TryGetValue(id, out var isas) && isas is { Length: > 0 } &&
            WizardProjectPlan.NormalizeIsaIds(isas).Length > 0 && WizardProjectPlan.NormalizeIsaIds(isas).All(technology.EligibleInstructionSetsFor(languages[id], plan.EngineId, id,
                majors.TryGetValue(id, out int major) ? major : null).Contains));
    }

    internal string F06BuildTechnologyBlock(GameProject project, IEnumerable<string> systems)
    {
        if (project.WizardPlan is not { TargetLanguages.Count: > 0 } plan) return null;
        var technology = new WizardTechnology(_gm);
        string version = _gm.B07SignedGameEngineVersion(project);
        foreach (string id in systems)
        {
            if (!plan.TargetLanguages.TryGetValue(id, out string language) || string.IsNullOrWhiteSpace(language)) return "newgame.tech.unverified";
            int? major = plan.SystemMajors?.TryGetValue(id, out int signedMajor) == true ? signedMajor : null;
            if (!technology.System(language, plan.EngineId, id, major, version).Enabled) return "newgame.tech.unverified";
            if (plan.TargetIsasBySystem is { } signedIsas)
            {
                if (!signedIsas.TryGetValue(id, out var chosen) || chosen is not { Length: > 0 } ||
                    !chosen.All(technology.EligibleInstructionSetsFor(language, plan.EngineId, id, major, version).Contains))
                    return "newgame.tech.isa_backend";
                continue;
            }
            if (plan.TargetInstructionSets?.TryGetValue(id, out var signed) == true && signed is { Length: > 0 } &&
                !signed.All(technology.InstructionSetsFor(id, major).Contains)) return "newgame.tech.isa_backend";
        }
        return null;
    }

    private void AdvanceSignedReleaseBatch(GameProject project)
    {
        if (!project.IsReleased || !IsMarketEdition(project) || project.WizardPlan is not
            { StaggeredRelease: true, SystemIds.Length: > 1 } plan || project.OriginalReleaseMonth >= _gm.GameMonth) return;
        int released = Math.Max(1, plan.ReleasedSystemCount);
        if (released >= plan.SystemIds.Length || project.MonthsOnMarket >= project.SalesLifetimeMonths) return;
        string next = plan.SystemIds[released];
        if (F06BuildTechnologyBlock(project, [next]) != null) return;
        var batch = plan with { ReleasedSystemCount = released + 1 };
        project.WizardPlan = batch;
        // Use the original catalogue/build ID so already approved routes keep their receipts.
        bool approved = false;
        try { approved = _gm.FixF02PrepareGame(project) == null; }
        finally { if (!approved) project.WizardPlan = plan; }
        if (approved) _gm.RecordTechnicalAssetRelease(project, next);
    }
}
