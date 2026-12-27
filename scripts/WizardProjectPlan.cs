#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record WizardProjectPlan
{
    public string LanguageId { get; init; } = "";
    public int F11LanguageMajor { get; init; } = 1;
    public string[] ReserveLanguageIds { get; init; } = Array.Empty<string>();
    public Dictionary<string, string> TargetLanguages { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> TargetLanguageMajors { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, string[]> TargetInstructionSets { get; init; } = new(StringComparer.Ordinal);
    // Null is the legacy unrestricted runtime contract. Never populate it while loading a save.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string[]>? TargetIsasBySystem { get; init; }
    public TechProjectMandate? TechnologyMandate { get; init; }
    public string? EngineId { get; init; }
    public string[] MiddlewareIds { get; init; } = Array.Empty<string>();
    public string[] SystemIds { get; init; } = Array.Empty<string>();
    public System.Collections.Generic.Dictionary<string, int>? SystemMajors { get; init; }
    public PlatformSdkTarget[]? PlatformSdkTargets { get; init; }
    public string[] RewriteSystemIds { get; init; } = Array.Empty<string>();
    public bool StaggeredRelease { get; init; }
    public bool RequireIsaExtensions { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IsaBuildProfile? SignedInstructionBuild { get; init; }
    public int ReleasedSystemCount { get; init; }
    public string TeamName { get; init; } = "";
    public string TeamId { get; init; } = "";
    public int BaseMonths { get; init; }
    public long Sequence { get; init; }
    public long MarketingBudget { get; init; }
    public int ScalePercent { get; init; }
    public string? IPName { get; init; }
    public DesignPhilosophy Philosophy { get; init; } = DesignPhilosophy.Balanced;
    public float[] DesignShares { get; init; } = ProjectAllocation.Design().Shares();
    public float[] ResourceShares { get; init; } = ProjectAllocation.Resources().Shares();

    public string LanguageForSystem(string systemId) =>
        !string.IsNullOrWhiteSpace(systemId) && TargetLanguages != null &&
        TargetLanguages.TryGetValue(systemId, out var language) && !string.IsNullOrWhiteSpace(language)
            ? language : LanguageId;

    public int LanguageMajorForSystem(string systemId) =>
        TargetLanguageMajors != null && TargetLanguageMajors.TryGetValue(LanguageForSystem(systemId), out int major) && major > 0
            ? major : F11LanguageMajor;

    internal static string[] NormalizeIsaIds(IEnumerable<string>? ids) => (ids ?? [])
        .Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => WizardTechnology.NormalizeInstructionSet(id) ?? id.Trim())
        .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    internal Dictionary<string, string[]>? CopyTargetIsas(IEnumerable<string> systems) => TargetIsasBySystem == null
        ? null : systems.Distinct(StringComparer.Ordinal).Where(TargetIsasBySystem.ContainsKey)
            .ToDictionary(id => id, id => NormalizeIsaIds(TargetIsasBySystem[id]), StringComparer.Ordinal);

    internal static bool SameTargetIsas(IReadOnlyDictionary<string, string[]>? left, IReadOnlyDictionary<string, string[]>? right) =>
        left == null || right == null ? left == right : left.Count == right.Count && left.All(pair =>
            right.TryGetValue(pair.Key, out var ids) && NormalizeIsaIds(pair.Value).SequenceEqual(NormalizeIsaIds(ids)));

    internal WizardProjectPlan Snapshot(Team team) => this with
    {
        ReserveLanguageIds = ReserveLanguageIds?.ToArray() ?? Array.Empty<string>(),
        TargetLanguages = TargetLanguages == null ? new(StringComparer.Ordinal) : new(TargetLanguages, StringComparer.Ordinal),
        TargetLanguageMajors = TargetLanguageMajors == null ? new(StringComparer.Ordinal) : new(TargetLanguageMajors, StringComparer.Ordinal),
        TargetInstructionSets = TargetInstructionSets?.ToDictionary(pair => pair.Key,
            pair => pair.Value?.ToArray() ?? Array.Empty<string>(), StringComparer.Ordinal) ?? new(StringComparer.Ordinal),
        TargetIsasBySystem = CopyTargetIsas(SystemIds),
        MiddlewareIds = MiddlewareIds?.ToArray() ?? Array.Empty<string>(),
        SystemIds = SystemIds.ToArray(), RewriteSystemIds = RewriteSystemIds.ToArray(),
        TeamName = team.Name, TeamId = team.DesktopId,
        DesignShares = DesignShares.ToArray(), ResourceShares = ResourceShares.ToArray()
    };
}

public readonly record struct WizardProjectQuote(long ContractValue, long SigningFee, long MarketingBudget,
    long CashDue, long EstimatedLaborCost, bool CanAfford)
{
    internal long B07DependencyCost { get; init; }
    internal decimal B07EstimatedRenewals { get; init; }
}
