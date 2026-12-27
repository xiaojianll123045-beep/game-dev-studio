using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameProject
{
    public string F06SignedEngineVersion { get; set; }
    public int F06BaseGameTeamSize { get; set; }
    public double F06BaseGamePersonMonths { get; set; }
    public float F06MinimumFollowupMonths { get; set; }
}

public sealed partial class WizardTechnology
{
    internal IAdaptationMatrix ReleasedGameMatrix(WizardProjectPlan plan, string version, IReadOnlyDictionary<string, int> majors) =>
        new Matrix(this, plan.EngineId, version, majors);

    internal IReadOnlyList<Option> ReleasedGameSystems(WizardProjectPlan plan, string version) =>
        Systems(plan.LanguageId, plan.EngineId, new Matrix(this, plan.EngineId, version));
}

public partial class GameDevManager
{
    internal sealed record GameSystemPortPreview(string SystemId, string Label, Platform Platform,
        AdaptationPostReleaseQuote Engineering, long Fee, int Months, string BlockedReason, string LanguageId = null,
        int Major = 0, string[] TargetIsaIds = null)
    {
        internal string IsaId => TargetIsaIds?.SingleOrDefault();
    }

    internal IReadOnlyList<GameSystemPortPreview> PreviewGameSystemPorts(GameProject source, Team crew)
    {
        if (source?.WizardPlan is not { SystemIds.Length: > 0 } plan || !IsMarketEdition(source) || !source.IsReleased ||
            !Projects.Contains(source) && !CompletedProjects.Contains(source) || !_gm.HasFranchiseGameRights(source) ||
            !_gm.EraFollowup(PostReleaseType.Port)) return Array.Empty<GameSystemPortPreview>();
        var tech = new WizardTechnology(_gm);
        string engineVersion = _gm.B07SignedGameEngineVersion(source);
        var systems = tech.ReleasedGameSystems(plan, engineVersion);
        var lineage = new EditionLineage();
        var root = lineage.Root(source);
        var editions = Projects.Concat(CompletedProjects).Distinct().Where(p => (p.IsReleased || !p.IsCancelledAfterProto) &&
            p.WizardPlan != null && lineage.Root(p) == root).ToArray();
        var existing = editions.SelectMany(p => p.WizardPlan.SystemIds).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unrestricted = editions.Where(p => p.WizardPlan.TargetIsasBySystem == null)
            .SelectMany(p => p.WizardPlan.SystemIds).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var occupied = editions.Where(p => p.WizardPlan.TargetIsasBySystem != null).SelectMany(p =>
            p.WizardPlan.SystemIds.SelectMany(id => (p.WizardPlan.TargetIsasBySystem.GetValueOrDefault(id) ?? []).Select(isa =>
                (SystemId: id, Major: p.WizardPlan.SystemMajors?.GetValueOrDefault(id) ?? 0, IsaId: isa)))).ToHashSet();
        var delivered = editions.Where(p => p.IsReleased).Prepend(source).Distinct()
            .Where(p => p.WizardPlan.EngineId == plan.EngineId && _gm.B07SignedGameEngineVersion(p) == engineVersion)
            .SelectMany(p => p.F06MarketSystemIds.Select(id => (Id: id, Language: p.WizardPlan.LanguageForSystem(id),
                Major: p.WizardPlan.SystemMajors?.GetValueOrDefault(id) ?? 0,
                Isas: p.WizardPlan.TargetIsasBySystem?.GetValueOrDefault(id),
                LegacyIsas: p.WizardPlan.TargetInstructionSets?.GetValueOrDefault(id))))
            .Where(route => !string.IsNullOrWhiteSpace(route.Language))
            .DistinctBy(route => $"{route.Id}\u001f{route.Major}\u001f{string.Join(",", WizardProjectPlan.NormalizeIsaIds(route.Isas ?? route.LegacyIsas))}")
            .ToArray();
        // Legacy plans keep the historical system-level exclusion. Explicit ISA maps may port an
        // already released system when the requested (system, major, ISA) triple differs.
        var candidates = systems.Where(row => !(plan.TargetIsasBySystem == null ? existing : unrestricted).Contains(row.Id)).ToArray();
        var candidateIds = candidates.Select(row => row.Id).ToArray();
        var majors = _gm.GameSystemMajors(candidateIds);
        foreach (var route in delivered) if (route.Major > 0) majors.TryAdd(route.Id, route.Major);
        int? Major(string id) => majors.TryGetValue(id, out int major) ? major : null;
        var matrix = tech.ReleasedGameMatrix(plan, engineVersion, majors);
        var market = new Lazy<TechMarketSnapshot>(() => TechMarket.Capture(_gm));
        var assignment = TechCoverage.Assign(plan.LanguageId, plan.ReserveLanguageIds ?? Array.Empty<string>(), candidateIds,
            (language, id) => tech.System(language, plan.EngineId, id, Major(id), engineVersion).Enabled,
            id => market.Value.SystemUnits(id));
        var portability = ProjectAdaptationRules.Portability(_gm, systemMajors: majors);
        var signedImplementations = delivered.Select(route =>
        {
            var profile = portability.Profile(route.Id);
            var isas = route.Isas ?? route.LegacyIsas;
            return new AdaptationReleasedImplementation(route.Id, route.Language, isas == null ? profile :
                new AdaptationPlatformProfile(profile?.Family, isas));
        }).ToArray();
        int baseStaff = Math.Max(1, source.F06BaseGameTeamSize);
        double baseMonths = source.F06BaseGamePersonMonths > 0 ? source.F06BaseGamePersonMonths / baseStaff :
            ProjectScopeRules.Settings.NominalMonths(Math.Max(1, plan.BaseMonths), source.Scale);
        var size = new AdaptationProjectSize(baseMonths, baseStaff)
        {
            Modules = source.OnlineServices ? AdaptationOptionalModules.Network : AdaptationOptionalModules.None
        };
        bool hasCrew = CanTakeProject(crew);
        var rate = hasCrew ? crew.Members.Average(e => (decimal)Math.Max(0, _gm.IndustryPayrollCost(e))) : 0;
        bool reserved = GameUpdateReserved(source);
        var result = new List<GameSystemPortPreview>();
        foreach (var row in candidates)
        {
            if (!assignment.TryGetValue(row.Id, out string language))
            {
                result.Add(new(row.Id, row.Label, source.Platform, null, 0, 0, row.Reason ?? Loc.Tr("fix.f06.port_unavailable")));
                continue;
            }
            int major = Major(row.Id) ?? 0;
            // Null retains the legacy unrestricted quote. Explicit maps use the exact modern ISA contract.
            var candidateIsas = plan.TargetIsasBySystem == null ? new string[] { null } :
                WizardProjectPlan.NormalizeIsaIds(tech.EligibleInstructionSetsFor(language, plan.EngineId, row.Id, Major(row.Id), engineVersion))
                    .Where(isa => !occupied.Contains((row.Id, major, isa))).ToArray();
            foreach (string isa in candidateIsas)
            {
                string[] targetIsas = isa == null ? null : [isa];
                var quote = ProjectAdaptationRules.QuotePostReleaseAdaptation(matrix, language,
                    engineVersion, row.Id, existing, size, rate, portability: portability,
                    signedImplementations: signedImplementations, targetIsaIds: targetIsas);
                if (!quote.CanStart || quote.LaborCost > long.MaxValue || quote.Months > int.MaxValue)
                {
                    result.Add(new(row.Id, row.Label, source.Platform, quote, 0, 0,
                        Loc.Tr(quote.BlockingReasonKeys.FirstOrDefault() ?? "fix.f06.port_unavailable"), language, major, targetIsas));
                    continue;
                }
                int months = Math.Max(1, (int)Math.Ceiling(Math.Max(quote.Months, quote.PersonMonths / Math.Max(1, crew?.Members.Count ?? 1))));
                string blocked = reserved ? Loc.Tr("fix.f06.update_busy") : !hasCrew ? Loc.Tr("devmenu.no_team") :
                    quote.LaborCost > (decimal)Math.Clamp((double)_res.Money, 0, long.MaxValue) ? Loc.Tr("ui.insufficient_funds") : null;
                result.Add(new(row.Id, row.Label, tech.PlatformFor(row.Id), quote, 0, months, blocked, language, major, targetIsas));
            }
        }
        return result;
    }

    internal GameProject CreateGameSystemPort(GameProject source, string systemId, Team crew)
        => CreateGameSystemPort(source, systemId, null, null, crew);

    internal GameProject CreateGameSystemPort(GameProject source, string systemId, int? major, string isaId, Team crew)
    {
        if (PreviewGameSystemPorts(source, crew).FirstOrDefault(row => row.SystemId == systemId &&
            (!major.HasValue || row.Major == major.Value && row.IsaId == isaId)) is not { BlockedReason: null } preview)
            return null;
        var tech = new WizardTechnology(_gm);
        return CreateFollowup(source, PostReleaseType.Port, PostReleaseStrategy.Balanced, false,
            portMachine: tech.SignedModel(systemId), systemPort: preview, systemPortCrew: crew);
    }
}
