using System;
using System.Collections.Generic;
using System.Linq;

internal sealed partial class NewGameWorkflow
{
    public string ResolveSystemName(string systemId) => string.IsNullOrWhiteSpace(systemId) ? "—" : technology.MarketLabel(systemId);
    public string ResolvePublisherName(string publisherId) => game.ResolvePublisherName(publisherId);
    public string ResolveIsaName(string isaId) => game.WizardInstructionSetName(isaId);

    private IReadOnlyList<string> EligibleIsas(NewGameDraft draft, string systemId, string languageId, int? major) =>
        IsaRoute(draft.EngineId, languageId, systemId, major).Isas;

    private (WizardTechnology.Option Row, IReadOnlyList<string> Isas) IsaRoute(string engine, string language, string id, int? major, bool technical = false) =>
        ReadPreview("isaRoute", (engine, language, id, major, technical), () =>
            ReadPreview("isaRouteReader", (engine, technical), () => technology.BuildIsaRouteReader(engine, technical))(language, id, major));

    private IReadOnlyList<string> PhysicalIsas(string id, int? major) => ReadPreview("physicalIsas", (id, major),
        () => technology.InstructionSetsFor(id, major));

    private string[] DesiredIsas(NewGameDraft draft, string id, int? major) =>
        WizardProjectPlan.NormalizeIsaIds(draft.TargetIsasBySystem.TryGetValue(id, out var explicitIsas)
            ? explicitIsas : PhysicalIsas(id, major));

    private static bool AllIsasSupported(IReadOnlyList<string> desired, IReadOnlyList<string> eligible) =>
        desired.Count > 0 && desired.All(isa => eligible.Contains(isa, StringComparer.Ordinal));

    internal Dictionary<string, string[]> GetTargetIsas(NewGameDraft draft) =>
        ReadTargetIsas(draft, game.GameSystemMajors(draft.SystemIds));

    private Dictionary<string, string[]> ReadTargetIsas(NewGameDraft draft, IReadOnlyDictionary<string, int> majors) =>
        draft.SystemIds.Distinct(StringComparer.Ordinal).ToDictionary(id => id,
            id => DesiredIsas(draft, id, TargetMajor(majors, id)),
            StringComparer.Ordinal);

    private static int? TargetMajor(IReadOnlyDictionary<string, int> majors, string id) =>
        majors.TryGetValue(id, out int major) ? major : null;

    private AdaptationPortability SelectedIsaPortability(IReadOnlyDictionary<string, string[]> selected)
    {
        var portability = ReadPortability();
        return portability with { Profile = id =>
        {
            var profile = portability.Profile(id);
            return selected.TryGetValue(id, out var isas) ? new AdaptationPlatformProfile(profile?.Family, isas) : profile;
        } };
    }

    private static string LastIsaReason => WizardIsaText.Current.LastIsa;
    private static string MissingIsaReason => WizardIsaText.Current.NoNativeBuild;

    private NewGameIssue ValidateTargetIsas(NewGameDraft draft, IReadOnlyDictionary<string, string> assigned,
        IReadOnlyDictionary<string, int> majors, IReadOnlyDictionary<string, string[]> selections)
    {
        foreach (var (id, selected) in selections)
        {
            string language = assigned.GetValueOrDefault(id) ?? draft.LanguageId;
            var issue = TargetIsaIssue(draft, id, language, TargetMajor(majors, id), selected);
            if (issue != null) return issue;
        }
        return null;
    }

    private NewGameIssue TargetIsaIssue(NewGameDraft draft, string id, string language, int? major, string[] selected)
    {
        var (eligible, reason) = EligibilityForTarget(draft, id, language, major);
        if (selected.Length == 0) return new("systems", $"{ResolveSystemName(id)} · {reason ?? MissingIsaReason}");
        foreach (string isa in selected)
            if (!eligible.Contains(isa, StringComparer.Ordinal))
                return new("systems", $"{ResolveSystemName(id)} · {ResolveIsaName(isa)} · {reason ?? MissingIsaReason}");
        return null;
    }

    private (IReadOnlyList<string> Isas, string Reason) EligibilityForTarget(NewGameDraft draft, string id, string language, int? major)
    {
        var (row, isas) = IsaRoute(draft.EngineId, language, id, major);
        string engineLock = language == "ASM" ? null : EngineRouteLock(draft);
        return engineLock == null ? (isas, row.Reason) : (Array.Empty<string>(), row.Reason ?? engineLock);
    }

    public NewGameTargetArchitectures ReadTargetArchitectures(NewGameDraft draft, string systemId)
    {
        if (string.IsNullOrWhiteSpace(systemId)) return null;
        using var scope = BeginPreview();
        if (!technology.GameTargetIds(new HashSet<string>(StringComparer.Ordinal) { systemId }).Contains(systemId)) return null;
        int? major = TargetMajor(game.GameSystemMajors([systemId]), systemId);
        string[] selected = DesiredIsas(draft, systemId, major);
        string language = draft.SystemIds.Contains(systemId, StringComparer.Ordinal) ? ReadAssignments(draft).GetValueOrDefault(systemId) :
            CandidateLanguage(draft, systemId, major, selected);
        language ??= draft.LanguageId;
        var annual = game.FindAnnualPlatform(systemId);
        string publisher = game.OsProjects.FindProduct(systemId)?.CompanyId ?? annual?.CompanyId ?? technology.SignedModel(systemId)?.Maker;
        var physical = PhysicalIsas(systemId, major);
        var units = TargetDeviceUnits(systemId, major ?? 0);
        double total = units.Values.Sum();
        var isas = WizardProjectPlan.NormalizeIsaIds(physical.Concat(selected).Concat(units.Keys));
        var architectures = isas.Select(isa =>
        {
            bool canSelect = physical.Contains(isa, StringComparer.Ordinal);
            double active = units.GetValueOrDefault(isa);
            return new NewGameArchitecture(isa, ResolveIsaName(isa), selected.Contains(isa, StringComparer.Ordinal),
                canSelect, canSelect ? null : MissingIsaReason, active, total > 0 ? active / total : 0);
        }).ToArray();
        string route = language == "ASM" ? "asm_direct" : draft.EngineId;
        string routeName = language == "ASM" ? WizardIsaText.Current.DirectAsm :
            route == null ? Loc.Tr("newgame.ui.noEngine") : technology.Engines(language).FirstOrDefault(row => row.Id == route)?.Label;
        return new(systemId, ResolveSystemName(systemId), publisher, ResolvePublisherName(publisher), major ?? 0,
            language, game.ResolveLanguageName(language), route, routeName, Array.AsReadOnly(architectures),
            annual?.BareMetal == true || technology.SignedModel(systemId) != null);
    }

    public NewGameIssue SetTargetIsaSelected(NewGameDraft draft, string systemId, string isaId, bool selected)
    {
        var target = ReadTargetArchitectures(draft, systemId);
        isaId = WizardTechnology.NormalizeInstructionSet(isaId) ?? isaId?.Trim();
        var row = target?.Architectures.FirstOrDefault(item => item.IsaId == isaId);
        if (row == null) return new("systems", MissingIsaReason);
        if (selected && !row.CanSelect) return new("systems", row.DisabledReason);
        if (row.Selected == selected) return null;
        var current = target.Architectures.Where(item => item.Selected).Select(item => item.IsaId).ToHashSet(StringComparer.Ordinal);
        if (selected) current.Add(isaId);
        else if (current.Count == 1) return new("systems", LastIsaReason);
        else current.Remove(isaId);
        draft.TargetIsasBySystem[systemId] = current;
        return null;
    }

    public void EnsureDefaultTargetIsas(NewGameDraft draft, string systemId)
    {
        if (draft.TargetIsasBySystem.ContainsKey(systemId)) return;
        using var scope = BeginPreview();
        var isas = PhysicalIsas(systemId, TargetMajor(game.GameSystemMajors([systemId]), systemId));
        if (isas.Count > 0) draft.TargetIsasBySystem[systemId] = isas.ToHashSet(StringComparer.Ordinal);
    }

    public IReadOnlyList<WizardTargetReachDelta> ReadTargetReach(NewGameDraft draft, string systemId, string isaId = null)
    {
        using var scope = BeginPreview();
        var target = ReadTargetArchitectures(draft, systemId);
        if (target == null) return [];
        var eligible = EligibleIsas(draft, systemId, target.LanguageId, target.Major);
        if (!AllIsasSupported(target.Architectures.Where(row => row.Selected).Select(row => row.IsaId).ToArray(), eligible)) return [];
        var usable = target.Architectures.Where(row => row.CanSelect && eligible.Contains(row.IsaId, StringComparer.Ordinal)).ToArray();
        if (isaId != null)
        {
            isaId = WizardTechnology.NormalizeInstructionSet(isaId);
            if (!usable.Any(row => row.IsaId == isaId)) return [];
        }
        else if (!usable.Any(row => row.Selected)) return [];

        var targetIds = draft.SystemIds.Contains(systemId, StringComparer.Ordinal) ? draft.SystemIds.ToArray() :
            draft.SystemIds.Append(systemId).ToArray();
        var majors = game.GameSystemMajors(targetIds);
        var assignments = new Dictionary<string, string>(ReadAssignments(draft), StringComparer.Ordinal);
        assignments[systemId] = target.LanguageId;
        var selected = ReadTargetIsas(draft, majors);
        selected[systemId] = usable.Where(row => row.Selected || row.IsaId == isaId).Select(row => row.IsaId).ToArray();
        var plan = new WizardProjectPlan
        {
            LanguageId = draft.LanguageId, TargetLanguages = assignments, EngineId = draft.EngineId,
            SystemIds = targetIds, SystemMajors = majors, TargetIsasBySystem = selected,
            SignedInstructionBuild = IsaBuild(draft, assignments)
        };
        return game.PreviewWizardReachDelta(plan, systemId, isaId, technology.PlatformFor(systemId), game.GameMonth);
    }
}
