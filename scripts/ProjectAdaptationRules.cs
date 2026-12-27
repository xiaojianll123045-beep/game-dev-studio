#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

public enum AdaptationProductKind { Game, Software }
public enum AdaptationStatus { LowMigration, LanguageUnsupported, EngineUnsupported, Rewrite, HardwareInsufficient, InvalidTechnology, UnknownSystem, InvalidSelection }

// Support flags are resolved for the selected language, engine VERSION, target and world state.
// EngineSupports is the verified export combination once the language binding is present.
public readonly record struct AdaptationTarget(
    string SystemId, bool LanguageSupports, bool EngineSupports, bool Selected = false,
    int IndependentTeamSize = 0, bool HardwareMeetsRequirements = true,
    bool EngineSupportsLanguage = true, bool IsMain = false, bool RequiresRewrite = false);

public enum AdaptationSupport { Unsupported, Supported, Unverified, Portable }

public readonly record struct AdaptationSelection(
    string SystemId, bool Selected = false, int IndependentTeamSize = 0, bool IsMain = false);

public readonly record struct AdaptationMatrixEdges(
    AdaptationSupport Language, AdaptationSupport EngineLanguage = AdaptationSupport.Unsupported,
    AdaptationSupport EngineExport = AdaptationSupport.Unsupported,
    AdaptationSupport Combination = AdaptationSupport.Unsupported, bool ProvidesLanguageRuntime = false,
    bool HardwareMeetsRequirements = true, bool RequiresRewrite = false);

// Bind to the current save, year, company licenses and selected target profile.
// Return null for unknown systems and one canonical ID for every recognized spelling.
// Query must report the exact version/language/system combination separately from its component edges.
public interface IAdaptationMatrix
{
    bool KnowsLanguage(string languageId);
    bool KnowsEngineVersion(string engineVersionId);
    string? CanonicalSystemId(string systemId);
    AdaptationMatrixEdges Query(string languageId, string? engineVersionId, string canonicalSystemId);
}

public readonly record struct AdaptationProjectSize(
    double BaseMonths, int TeamSize, AdaptationProductKind ProductKind = AdaptationProductKind.Game,
    bool BaseIncludesRouteMultiplier = false)
{
    public AdaptationOptionalModules Modules { get; init; }
}

[Flags]
public enum AdaptationOptionalModules { None = 0, Network = 1, Payments = 2 }

public enum AdaptationWorkModule
{
    Assets, Logic, Graphics, Audio, Levels, Network, Payments, Saves, Input, Build, QA
}

public sealed record AdaptationPlatformProfile(string? Family, IReadOnlyList<string> InstructionSets);
public sealed record AdaptationReleasedImplementation(string SystemId, string LanguageId, AdaptationPlatformProfile? Profile);

public sealed record AdaptationPortability(
    Func<string, AdaptationPlatformProfile?> Profile,
    Func<string, string, string, double>? Reuse = null);

public sealed record AdaptationIsaCore(string IsaId, string OwnerSystemId, double PersonMonths)
{
    public bool Reused => PersonMonths == 0;
}
public sealed record AdaptationIsaWork(IReadOnlyList<AdaptationIsaCore> AssemblyCores, double AssetAndLevelPersonMonths,
    double SystemIntegrationPersonMonths, double IsaVerificationPersonMonths);

public sealed record AdaptationTargetResult(
    string SystemId, AdaptationStatus Status, IReadOnlyList<string> ReasonKeys,
    bool IsMain = false, bool Included = false, double PersonMonths = 0, double IndependentMonths = 0)
{
    private static readonly IReadOnlyDictionary<AdaptationWorkModule, double> EmptyModules =
        new System.Collections.ObjectModel.ReadOnlyDictionary<AdaptationWorkModule, double>(new Dictionary<AdaptationWorkModule, double>());
    public bool CanSelect => Status is AdaptationStatus.LowMigration or AdaptationStatus.Rewrite;
    public string? LanguageId { get; init; }
    public IReadOnlyList<string> TargetIsaIds { get; init; } = Array.Empty<string>();
    // Within a main OS, the first architecture is part of the base implementation.
    public double AdditionalIsaPersonMonths { get; init; }
    public AdaptationIsaWork? IsaWork { get; init; }
    internal bool RequiresLocalRewrite { get; init; }
    public IReadOnlyList<string> ImplementationSystemIds { get; init; } = Array.Empty<string>();
    public IReadOnlyDictionary<AdaptationWorkModule, double> ModulePersonMonths { get; init; } = EmptyModules;
    // Requires a selected, supported extra target. Evaluate resolves the main target.
    public bool CanRewriteIndependently => Included && !IsMain && Status == AdaptationStatus.Rewrite;
}

public sealed record AdaptationEstimate(
    IReadOnlyList<AdaptationTargetResult> Targets, double BasePersonMonths, double RouteMultiplier,
    double LowMigrationPersonMonths, double SequentialRewritePersonMonths, double IndependentRewritePersonMonths,
    double MainSystemMonths, double LowMigrationMonths, double SequentialRewriteMonths,
    double MainProjectMonths, double TotalMonths, double TotalPersonMonths)
{
    // Relative to standard-route single-system labor cost. Multiply TotalPersonMonths by
    // the caller's loaded person-month rate, then add one-time costs (numeric §§0, 1.3).
    public double CostMultiplier => TotalPersonMonths / BasePersonMonths;
}

public sealed record AdaptationPostReleaseQuote(
    AdaptationTargetResult Target, double PersonMonths, double Months, decimal LaborCost,
    IReadOnlyList<string> BlockingReasonKeys)
{
    public bool CanStart => BlockingReasonKeys.Count == 0;
}

public static partial class ProjectAdaptationRules
{
    public const string LanguageUnsupportedKey = "development.adaptation.language_unsupported";
    public const string EngineUnsupportedKey = "development.adaptation.engine_unsupported";
    public const string EngineLanguageUnsupportedKey = "development.adaptation.engine_language_unsupported";
    public const string HardwareInsufficientKey = "development.adaptation.hardware_insufficient";
    public const string LowMigrationKey = "development.adaptation.low_migration";
    public const string RewriteKey = "development.adaptation.rewrite";
    public const string IndependentRewriteOptionKey = "development.adaptation.independent_rewrite_option";
    public const string IndependentRewriteKey = "development.adaptation.independent_rewrite";
    public const string UpdateSlotOccupiedKey = "development.adaptation.update_slot_occupied";

    public const string UnknownLanguageKey = "development.adaptation.unknown_language";
    public const string UnknownEngineKey = "development.adaptation.unknown_engine";
    public const string UnknownSystemKey = "development.adaptation.unknown_system";
    public const string UnverifiedLanguageKey = "development.adaptation.unverified_language";
    public const string UnverifiedEngineKey = "development.adaptation.unverified_engine";
    public const string UnverifiedBindingKey = "development.adaptation.unverified_binding";
    public const string UnverifiedCombinationKey = "development.adaptation.unverified_combination";
    public const string MissingCombinationKey = "development.adaptation.missing_combination";
    public const string NonCanonicalSystemKey = "development.adaptation.noncanonical_system";
    public const string DuplicateSystemKey = "development.adaptation.duplicate_system";
    public const string NoValidSystemKey = "development.adaptation.no_valid_system";
    public const string AlreadyAdaptedKey = "development.adaptation.already_adapted";

    // numeric/数值稿.md §§1.2–1.4 (first pass).
    private const decimal GameMigrationRate = 0.03m;
    private const decimal SoftwareMigrationRate = 0.02m;
    private const decimal MigrationDecay = 0.8m;
    private const decimal MigrationCap = 0.10m;
    private const decimal MigrationTeamShare = 0.25m;
    private const decimal FirstSequentialRewrite = 0.8m;
    private const decimal LaterSequentialRewrite = 0.7m;
    private const decimal IndependentRewrite = 0.9m;
    private const decimal NoEngineRoute = 1.25m;
    private const decimal AssemblyRoute = 1.6m;

    // lang-os §§3.2–3.3 and 6.3.3. Missing support takes precedence over rewrite.
    public static AdaptationTargetResult Classify(string languageId, string? engineId, AdaptationTarget target)
    {
        var (status, reasons) = ClassifyStatus(languageId, engineId, target);
        return new AdaptationTargetResult(target.SystemId, status, reasons) { RequiresLocalRewrite = target.RequiresRewrite };
    }

    private static readonly IReadOnlyList<string>[] SupportReasons = Enumerable.Range(0, 16).Select(mask =>
        (IReadOnlyList<string>)Array.AsReadOnly(new[] { LanguageUnsupportedKey, EngineLanguageUnsupportedKey,
            EngineUnsupportedKey, HardwareInsufficientKey }.Where((_, bit) => (mask & (1 << bit)) != 0).ToArray())).ToArray();

    internal static (AdaptationStatus Status, IReadOnlyList<string> Reasons) ClassifyStatus(string languageId, string? engineId, AdaptationTarget target)
    {
        bool hasEngine = engineId is not null;
        bool missingBinding = hasEngine && !target.EngineSupportsLanguage;
        bool missingExport = hasEngine && target.EngineSupportsLanguage && !target.EngineSupports;
        bool insufficientHardware = hasEngine && !target.HardwareMeetsRequirements;
        int mask = (target.LanguageSupports ? 0 : 1) | (missingBinding ? 2 : 0) |
            (missingExport ? 4 : 0) | (insufficientHardware ? 8 : 0);

        AdaptationStatus status;
        if (!target.LanguageSupports) status = AdaptationStatus.LanguageUnsupported;
        else if (missingBinding || missingExport) status = AdaptationStatus.EngineUnsupported;
        else if (insufficientHardware) status = AdaptationStatus.HardwareInsufficient;
        else if (!hasEngine || IsAssembly(languageId) || target.RequiresRewrite) status = AdaptationStatus.Rewrite;
        else status = AdaptationStatus.LowMigration;

        return (status, mask != 0 ? SupportReasons[mask] : status == AdaptationStatus.Rewrite ? RewriteReason : MigrationReason);
    }

    public static AdaptationTargetResult Classify(IAdaptationMatrix matrix, string languageId,
        string? engineVersionId, string systemId)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        return Resolve(matrix, languageId, engineVersionId, systemId, CanonicalSystemId(matrix, systemId));
    }

    private static string? CanonicalSystemId(IAdaptationMatrix matrix, string systemId) =>
        string.IsNullOrWhiteSpace(systemId) ? null : matrix.CanonicalSystemId(systemId);

    private static AdaptationTargetResult Resolve(IAdaptationMatrix matrix, string languageId,
        string? engineVersionId, string systemId, string? canonicalId)
    {
        var reasons = new List<string>();
        bool hasEngine = engineVersionId is not null;
        if (string.IsNullOrWhiteSpace(languageId) || !matrix.KnowsLanguage(languageId)) reasons.Add(UnknownLanguageKey);
        if (engineVersionId is not null && (string.IsNullOrWhiteSpace(engineVersionId) || !matrix.KnowsEngineVersion(engineVersionId)))
            reasons.Add(UnknownEngineKey);
        bool unknownTechnology = reasons.Count != 0;
        if (canonicalId is null) reasons.Add(UnknownSystemKey);
        if (reasons.Count != 0) return new(canonicalId ?? systemId,
            unknownTechnology ? AdaptationStatus.InvalidTechnology : AdaptationStatus.UnknownSystem, reasons.AsReadOnly());

        string targetId = canonicalId!;
        var edges = matrix.Query(languageId, engineVersionId, targetId);
        // A verified complete combination may supply its own runtime where no standalone edge exists.
        // An explicitly pending language edge remains blocked.
        bool suppliesRuntime = hasEngine && edges.ProvidesLanguageRuntime &&
            edges.Combination == AdaptationSupport.Supported && edges.Language == AdaptationSupport.Unsupported;
        bool languageSupported = edges.Language == AdaptationSupport.Supported || suppliesRuntime;
        if (!languageSupported) reasons.Add(edges.Language == AdaptationSupport.Unverified
            ? UnverifiedLanguageKey : LanguageUnsupportedKey);
        bool bindingSupported = !hasEngine || edges.EngineLanguage == AdaptationSupport.Supported;
        bool exportSupported = !hasEngine || edges.EngineExport == AdaptationSupport.Supported;
        bool combinationSupported = !hasEngine || edges.Combination == AdaptationSupport.Supported;
        if (!bindingSupported) reasons.Add(edges.EngineLanguage == AdaptationSupport.Unverified
            ? UnverifiedBindingKey : EngineLanguageUnsupportedKey);
        if (!exportSupported && (bindingSupported || edges.EngineExport == AdaptationSupport.Unverified))
            reasons.Add(edges.EngineExport == AdaptationSupport.Unverified ? UnverifiedEngineKey : EngineUnsupportedKey);
        if (hasEngine && (edges.Combination == AdaptationSupport.Unverified ||
            (!combinationSupported && bindingSupported && exportSupported)))
            reasons.Add(edges.Combination == AdaptationSupport.Unverified ? UnverifiedCombinationKey : MissingCombinationKey);
        bool meetsHardware = !hasEngine || edges.HardwareMeetsRequirements;
        if (!meetsHardware) reasons.Add(HardwareInsufficientKey);

        if (reasons.Count == 0)
            return Classify(languageId, engineVersionId, new(targetId, true, true, RequiresRewrite: edges.RequiresRewrite));

        var status = !languageSupported ? AdaptationStatus.LanguageUnsupported
            : !bindingSupported || !exportSupported || !combinationSupported ? AdaptationStatus.EngineUnsupported
            : AdaptationStatus.HardwareInsufficient;
        return new(targetId, status, reasons.AsReadOnly());
    }

    // Matrix-backed preview and submission share the same resolver. A selected blocked row
    // cannot silently disappear from a submitted project.
    public static AdaptationEstimate Evaluate(IAdaptationMatrix matrix, string languageId, string? engineVersionId,
        IReadOnlyList<AdaptationSelection> systems, AdaptationProjectSize size)
        => EvaluateMatrix(matrix, languageId, engineVersionId, systems, size, out _);

    public static AdaptationEstimate Evaluate(IAdaptationMatrix matrix, string primaryLanguageId, string? engineVersionId,
        IReadOnlyList<AdaptationSelection> systems, AdaptationProjectSize size,
        IReadOnlyDictionary<string, string> targetLanguages, AdaptationPortability? portability = null,
        IReadOnlyDictionary<string, string[]>? targetIsasBySystem = null)
        => EvaluateMatrix(matrix, primaryLanguageId, engineVersionId, systems, size, out _,
            targetLanguages ?? throw new ArgumentNullException(nameof(targetLanguages)), portability, targetIsasBySystem);

    public static bool TryEvaluateSubmission(IAdaptationMatrix matrix, string languageId, string? engineVersionId,
        IReadOnlyList<AdaptationSelection> systems, AdaptationProjectSize size,
        [NotNullWhen(true)] out AdaptationEstimate? estimate, out IReadOnlyList<string> reasonKeys,
        IReadOnlyDictionary<string, string>? targetLanguages = null, AdaptationPortability? portability = null,
        IReadOnlyDictionary<string, string[]>? targetIsasBySystem = null)
    {
        var preview = EvaluateMatrix(matrix, languageId, engineVersionId, systems, size, out bool hasDuplicate,
            targetLanguages, portability, targetIsasBySystem);
        var reasons = new List<string>();
        if (hasDuplicate) reasons.Add(DuplicateSystemKey);
        bool hasMain = false;
        for (int i = 0; i < systems.Count; i++)
        {
            if (preview.Targets[i].IsMain) hasMain = true;
            if (!systems[i].Selected) continue;
            if (preview.Targets[i].CanSelect)
            {
                if (!string.Equals(systems[i].SystemId, preview.Targets[i].SystemId, StringComparison.Ordinal) &&
                    !reasons.Contains(NonCanonicalSystemKey)) reasons.Add(NonCanonicalSystemKey);
                continue;
            }
            foreach (string reason in preview.Targets[i].ReasonKeys)
                if (!reasons.Contains(reason)) reasons.Add(reason);
        }
        if (!hasMain) reasons.Add(NoValidSystemKey);
        reasonKeys = reasons.AsReadOnly();
        estimate = reasons.Count == 0 ? preview : null;
        return estimate is not null;
    }

    private static AdaptationEstimate EvaluateMatrix(IAdaptationMatrix matrix, string languageId,
        string? engineVersionId, IReadOnlyList<AdaptationSelection> systems, AdaptationProjectSize size,
        out bool hasDuplicate, IReadOnlyDictionary<string, string>? targetLanguages = null, AdaptationPortability? portability = null,
        IReadOnlyDictionary<string, string[]>? targetIsasBySystem = null)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(systems);
        var targets = new AdaptationTargetResult[systems.Count];
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        hasDuplicate = false;
        for (int i = 0; i < targets.Length; i++)
        {
            string id = systems[i].SystemId;
            string? canonical = CanonicalSystemId(matrix, id);
            string? assigned = targetLanguages is null ? languageId : canonical is not null ? targetLanguages.GetValueOrDefault(canonical) : null;
            if (canonical is not null && targetLanguages is not null && string.IsNullOrWhiteSpace(assigned))
            {
                targets[i] = systems[i].Selected
                    ? new(canonical ?? id, AdaptationStatus.LanguageUnsupported, new[] { LanguageUnsupportedKey })
                    : Resolve(matrix, languageId, engineVersionId, id, canonical);
            }
            else targets[i] = Resolve(matrix, assigned ?? languageId, engineVersionId, id, canonical) with { LanguageId = assigned };
            if (systems[i].Selected && canonical is not null && targets[i].CanSelect &&
                targetIsasBySystem?.TryGetValue(canonical, out var isas) == true && !ValidIsaSelection(isas))
                targets[i] = new(canonical, AdaptationStatus.InvalidSelection, new[] { "newgame.tech.isa_backend" });
            if (unique.Add(canonical ?? id)) continue;
            hasDuplicate = true;
            targets[i] = new(canonical ?? id, AdaptationStatus.InvalidSelection, new[] { DuplicateSystemKey });
        }
        return targetLanguages is null && targetIsasBySystem is null
            ? Calculate(languageId, engineVersionId, systems, targets, size)
            : CalculateAssigned(languageId, engineVersionId, systems, targets, size, portability, targetIsasBySystem);
    }

    // Input order breaks ties for the main selection and sets the order of extra targets.
    // For an empty/invalid selection, return the route preview with no included target.
    public static AdaptationEstimate Evaluate(string languageId, string? engineId,
        IReadOnlyList<AdaptationTarget> systems, AdaptationProjectSize size,
        IReadOnlyDictionary<string, string>? targetLanguages = null, AdaptationPortability? portability = null,
        IReadOnlyDictionary<string, string[]>? targetIsasBySystem = null)
    {
        ArgumentNullException.ThrowIfNull(systems);
        var targets = new AdaptationTargetResult[systems.Count];
        var selections = new AdaptationSelection[systems.Count];
        var systemIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < targets.Length; i++)
        {
            var target = systems[i];
            if (string.IsNullOrWhiteSpace(target.SystemId) || !systemIds.Add(target.SystemId))
                throw new ArgumentException("Target IDs must be nonempty and unique.", nameof(systems));
            // For prevalidated rows the support flags belong to the assigned language.
            string? assigned = targetLanguages is null ? languageId : targetLanguages.GetValueOrDefault(target.SystemId);
            targets[i] = targetLanguages is not null && target.Selected && string.IsNullOrWhiteSpace(assigned)
                ? new(target.SystemId, AdaptationStatus.LanguageUnsupported, new[] { LanguageUnsupportedKey })
                : Classify(assigned ?? languageId, engineId, target) with { LanguageId = assigned };
            if (target.Selected && targets[i].CanSelect &&
                targetIsasBySystem?.TryGetValue(target.SystemId, out var isas) == true && !ValidIsaSelection(isas))
                targets[i] = new(target.SystemId, AdaptationStatus.InvalidSelection, new[] { "newgame.tech.isa_backend" });
            selections[i] = new(target.SystemId, target.Selected, target.IndependentTeamSize, target.IsMain);
        }
        return targetLanguages is null && targetIsasBySystem is null
            ? Calculate(languageId, engineId, selections, targets, size)
            : CalculateAssigned(languageId, engineId, selections, targets, size, portability, targetIsasBySystem);
    }

    private static AdaptationEstimate Calculate(string languageId, string? engineId,
        IReadOnlyList<AdaptationSelection> systems, AdaptationTargetResult[] targets, AdaptationProjectSize size)
    {
        if (!double.IsFinite(size.BaseMonths) || size.BaseMonths <= 0 || size.TeamSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(size), "Base months and team size must be positive.");
        int mainIndex = -1;
        for (int i = 0; i < targets.Length; i++)
        {
            var target = systems[i];
            if (target.IndependentTeamSize < 0)
                throw new ArgumentOutOfRangeException(nameof(systems), "Independent team size cannot be negative.");
            if (!target.Selected || !targets[i].CanSelect) continue;
            if (mainIndex < 0 || (target.IsMain && !systems[mainIndex].IsMain)) mainIndex = i;
        }

        decimal route = IsAssembly(languageId) ? AssemblyRoute : engineId is null ? NoEngineRoute : 1m;
        decimal mainWork = (decimal)size.BaseMonths * size.TeamSize;
        decimal baseWork = size.BaseIncludesRouteMultiplier ? mainWork / route : mainWork;
        if (!size.BaseIncludesRouteMultiplier) mainWork *= route;
        if (baseWork <= 0) throw new ArgumentOutOfRangeException(nameof(size));
        decimal mainMonths = mainWork / size.TeamSize;
        decimal nextLowWork = baseWork * (size.ProductKind == AdaptationProductKind.Software
            ? SoftwareMigrationRate : GameMigrationRate);
        decimal lowWork = 0, sequentialWork = 0, independentWork = 0, longestIndependent = 0;
        int extraOrdinal = 0;

        for (int i = 0; i < targets.Length; i++)
        {
            var target = systems[i];
            var result = targets[i];
            if (!target.Selected || !result.CanSelect) continue;
            if (i == mainIndex)
            {
                targets[i] = result with { IsMain = true, Included = true, PersonMonths = (double)mainWork };
                continue;
            }

            extraOrdinal++;
            decimal work;
            decimal independentMonths = 0;
            if (result.Status == AdaptationStatus.LowMigration)
            {
                work = Math.Min(nextLowWork, baseWork * MigrationCap - lowWork);
                nextLowWork *= MigrationDecay;
                lowWork += work;
            }
            else
            {
                if (target.IndependentTeamSize > 0)
                {
                    work = baseWork * IndependentRewrite;
                    independentMonths = Math.Ceiling(work / target.IndependentTeamSize);
                    independentWork += work;
                    longestIndependent = Math.Max(longestIndependent, independentMonths);
                }
                else
                {
                    work = baseWork * (extraOrdinal == 1 ? FirstSequentialRewrite : LaterSequentialRewrite);
                    sequentialWork += work;
                }
            }

            targets[i] = result with
            {
                Included = true,
                PersonMonths = (double)work,
                IndependentMonths = (double)independentMonths
            };
        }

        // numeric §1.2 rounds team share at half-up ties and duration up to a half-month.
        decimal portTeam = Math.Max(1m, Math.Round(size.TeamSize * MigrationTeamShare, MidpointRounding.AwayFromZero));
        decimal lowMonths = Math.Ceiling(2m * lowWork / portTeam) / 2m;
        decimal sequentialMonths = Math.Ceiling(sequentialWork / size.TeamSize);
        decimal mainWithMigration = mainMonths + lowMonths;
        return new AdaptationEstimate(Array.AsReadOnly(targets), (double)baseWork, (double)route,
            (double)lowWork, (double)sequentialWork, (double)independentWork,
            (double)mainMonths, (double)lowMonths, (double)sequentialMonths,
            (double)(mainWithMigration + sequentialMonths),
            (double)(Math.Max(mainWithMigration, longestIndependent) + sequentialMonths),
            (double)(mainWork + lowWork + sequentialWork + independentWork));
    }

    private readonly record struct WorkShare(AdaptationWorkModule Module, double Game, double Software,
        double Rewrite, double Platform, double Isa, string Asset);

    // Shares describe the base implementation, not an additional bill. Rates describe
    // the fraction of each module still needed for a new implementation or integration.
    private static readonly WorkShare[] ModuleShares =
    {
        new(AdaptationWorkModule.Assets,   .13, .08, .00, .01, .00, "assets"),
        new(AdaptationWorkModule.Logic,    .25, .41, .72, .01, .04, "portability"),
        new(AdaptationWorkModule.Graphics, .14, .12, .35, .15, .05, "rendering"),
        new(AdaptationWorkModule.Audio,    .07, .03, .25, .12, .03, "audio"),
        new(AdaptationWorkModule.Levels,   .13, .00, .02, .01, .00, "assets"),
        new(AdaptationWorkModule.Network,  .05, .07, .48, .08, .03, "network"),
        new(AdaptationWorkModule.Payments, .03, .04, .35, .16, .00, "portability"),
        new(AdaptationWorkModule.Saves,    .05, .10, .29, .11, .03, "assets"),
        new(AdaptationWorkModule.Input,    .04, .05, .28, .18, .02, "input"),
        new(AdaptationWorkModule.Build,    .04, .05, .35, .18, .16, "build"),
        new(AdaptationWorkModule.QA,       .07, .05, .31, .11, .14, "testing")
    };

    private readonly record struct ImplementationKey(string Language, string? Isa);
    private sealed class ReusableRoutes
    {
        public readonly HashSet<string> Systems = new(StringComparer.Ordinal);
        public readonly HashSet<string> Families = new(StringComparer.Ordinal);
        public readonly HashSet<string> InstructionSets = new(StringComparer.OrdinalIgnoreCase);

        public void Add(ImplementationTarget target)
        {
            Systems.Add(target.Id);
            if (target.Profile?.Family is { Length: > 0 } family) Families.Add(family);
            if (target.Profile?.InstructionSets is { } isas) InstructionSets.UnionWith(isas);
        }
    }
    private sealed record ImplementationTarget(string Id, string Language, AdaptationPlatformProfile? Profile,
        IReadOnlyList<string>? ExactIsaIds = null)
    {
        public IEnumerable<ImplementationKey> Groups()
        {
            if (!IsAssembly(Language)) { yield return new(Language.ToUpperInvariant(), null); yield break; }
            // Unknown does not prove a matching assembler ABI. Keep it target-local.
            if (Profile?.InstructionSets is not { Count: > 0 } isas)
            {
                yield return new("ASM", "?" + Id);
                yield break;
            }
            foreach (var isa in isas.Distinct(StringComparer.OrdinalIgnoreCase))
                yield return new("ASM", isa.ToUpperInvariant());
        }
    }

    private static ImplementationTarget Implementation(string id, string language, AdaptationPortability? portability) =>
        new(id, language, portability?.Profile(id));

    private static bool ValidIsaSelection(IReadOnlyList<string>? ids) => ids is { Count: > 0 } &&
        !ids.Any(string.IsNullOrWhiteSpace) && ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() == ids.Count;

    private static ImplementationTarget Implementation(string id, string language, AdaptationPortability? portability,
        IReadOnlyList<string>? exactIsaIds)
    {
        var profile = portability?.Profile(id);
        if (exactIsaIds == null) return new(id, language, profile);
        var signed = Array.AsReadOnly(exactIsaIds.OrderBy(isa => isa, StringComparer.Ordinal).ToArray());
        return new(id, language, new(profile?.Family, signed), signed);
    }

    private static AdaptationTargetResult RouteStatus(AdaptationTargetResult row, bool rewrite) => row with
    {
        Status = rewrite ? AdaptationStatus.Rewrite : AdaptationStatus.LowMigration,
        ReasonKeys = rewrite ? RewriteReason : MigrationReason
    };

    private static readonly IReadOnlyList<string> RewriteReason = Array.AsReadOnly(new[] { RewriteKey });
    private static readonly IReadOnlyList<string> MigrationReason = Array.AsReadOnly(new[] { LowMigrationKey });

    // Classification uses the selected main target, not the mere absence of an engine.
    public static AdaptationTargetResult ClassifyAssigned(string languageId, string? engineId, AdaptationTarget target,
        string primaryLanguageId, string? primarySystemId, AdaptationPortability? portability = null)
    {
        var (status, reasons) = BuildAssignedClassifier(engineId, primaryLanguageId, primarySystemId, portability)(languageId, target);
        return new(target.SystemId, status, reasons) { LanguageId = languageId, RequiresLocalRewrite = target.RequiresRewrite };
    }

    internal static Func<string, AdaptationTarget, (AdaptationStatus Status, IReadOnlyList<string> Reasons)> BuildAssignedClassifier(
        string? engineId, string primaryLanguageId, string? primarySystemId, AdaptationPortability? portability = null)
    {
        HashSet<ImplementationKey>? assemblyMainGroups = null;
        string? mainLanguageKey = null;
        bool mainAssembly = IsAssembly(primaryLanguageId);
        return (languageId, target) =>
        {
            var result = ClassifyStatus(languageId, engineId, target);
            if (result.Status is not (AdaptationStatus.Rewrite or AdaptationStatus.LowMigration)) return result;
            bool rewrite = false;
            if (!target.IsMain && primarySystemId != target.SystemId)
            {
                bool targetAssembly = IsAssembly(languageId);
                rewrite = target.RequiresRewrite || targetAssembly != mainAssembly || (targetAssembly
                    ? Implementation(target.SystemId, languageId, portability).Groups().Any(group =>
                        !(assemblyMainGroups ??= Implementation(primarySystemId ?? string.Empty, primaryLanguageId, portability)
                            .Groups().ToHashSet()).Contains(group))
                    : !string.Equals(languageId.ToUpperInvariant(), mainLanguageKey ??= primaryLanguageId.ToUpperInvariant(), StringComparison.Ordinal));
            }
            return rewrite ? (AdaptationStatus.Rewrite, RewriteReason) : (AdaptationStatus.LowMigration, MigrationReason);
        };
    }

    private static double AssignedRoute(string language, string? engine) =>
        (double)(IsAssembly(language) ? AssemblyRoute : engine is null ? NoEngineRoute : 1m);

    internal static double DevelopmentRouteEfficiency(string language, string? engine) => 1 / AssignedRoute(language, engine);

    private static double CheckedBaseWork(AdaptationProjectSize size, double route)
    {
        double work = size.BaseMonths * size.TeamSize / (size.BaseIncludesRouteMultiplier ? route : 1);
        if (!double.IsFinite(work) || work <= 0 || size.TeamSize < 1)
            throw new ArgumentOutOfRangeException(nameof(size), "Base work and team size must be positive and finite.");
        return work;
    }

    private static double ReuseAt(AdaptationPortability? portability, ImplementationTarget target, string asset)
    {
        double reuse = portability?.Reuse?.Invoke(asset, target.Language, target.Id) ?? 0;
        return double.IsFinite(reuse) ? Math.Clamp(reuse, 0, 1) : 0;
    }

    private static IReadOnlyDictionary<AdaptationWorkModule, double> PriceModules(double baseWork,
        AdaptationProjectSize size, string? engineId, ImplementationTarget target,
        int newGroupCount, bool localRewrite, out AdaptationIsaWork? isaWork, ReusableRoutes? sources = null,
        bool main = false, AdaptationPortability? portability = null, int architecturePasses = 0)
    {
        bool software = size.ProductKind == AdaptationProductKind.Software;
        var modules = ModuleShares.Where(share => (software ? share.Software : share.Game) > 0 &&
            (share.Module != AdaptationWorkModule.Network || (size.Modules & AdaptationOptionalModules.Network) != 0) &&
            (share.Module != AdaptationWorkModule.Payments || (size.Modules & AdaptationOptionalModules.Payments) != 0)).ToArray();
        double weight = modules.Sum(share => software ? share.Software : share.Game);
        bool backedByEngine = engineId is not null && !IsAssembly(target.Language);
        var profile = target.Profile;
        string? family = profile?.Family;
        // Unknown and disjoint ISA/ABI are different from verified reuse. One familiar ISA
        // does not make the entire multi-ISA target cheap.
        double isaDifference = profile?.InstructionSets is { Count: > 0 } targetIsas
            ? (double)targetIsas.Count(isa => sources?.InstructionSets.Contains(isa) != true) / targetIsas.Count : 1;
        double platformDifference = sources?.Systems.Contains(target.Id) == true ? .22
            : family is not null && sources?.Families.Contains(family) == true ? .55 : 1;
        double teamReuse = main ? 0 : ReuseAt(portability, target, "portability");
        double route = AssignedRoute(target.Language, engineId);
        bool exact = target.ExactIsaIds != null;
        bool assembly = IsAssembly(target.Language);
        double core = 0, assets = 0, integration = 0, verification = 0;
        var priced = new Dictionary<AdaptationWorkModule, double>();
        foreach (var share in modules)
        {
            double moduleBase = baseWork * (software ? share.Software : share.Game) / weight;
            // Additional ASM cores repeat code work at the base ASM route rate.
            // HLL shares source and pays the existing ISA verification rates.
            bool content = share.Module is AdaptationWorkModule.Assets or AdaptationWorkModule.Levels;
            double architectureWork = architecturePasses * (assembly ? (content ? 0 : route) : share.Isa);
            if (exact && assembly && !content) core += moduleBase * route;
            if (exact && !assembly) verification += moduleBase * architectureWork;
            if (main)
            {
                if (exact && content) assets += moduleBase * route;
                priced.Add(share.Module, moduleBase * (route + architectureWork));
                continue;
            }
            double reuse = share.Asset == "portability" ? teamReuse : ReuseAt(portability, target, share.Asset);
            double engineReuse = backedByEngine && share.Module is (AdaptationWorkModule.Graphics or AdaptationWorkModule.Audio or
                AdaptationWorkModule.Input or AdaptationWorkModule.Build) ? .40 : 1;
            double groupWork = exact && assembly ? 0 : newGroupCount * share.Rewrite * (1 - .50 * reuse);
            // A route-specific rewrite is an integration replacement, not another copy of its common code.
            double localWork = (share.Platform * platformDifference + (exact ? 0 : share.Isa * isaDifference) +
                (localRewrite ? .65 * share.Platform : 0)) * (1 - .40 * reuse) * (1 - .20 * teamReuse);
            if (exact) integration += moduleBase * engineReuse * localWork;
            priced.Add(share.Module, moduleBase * (architectureWork + engineReuse * (groupWork * route + localWork)));
        }
        isaWork = exact ? new(assembly ? Array.AsReadOnly(target.ExactIsaIds!.Select(isa => new AdaptationIsaCore(isa, target.Id, core)).ToArray())
            : Array.Empty<AdaptationIsaCore>(), assets, integration, verification) : null;
        return new System.Collections.ObjectModel.ReadOnlyDictionary<AdaptationWorkModule, double>(priced);
    }

    private static AdaptationEstimate CalculateAssigned(string primaryLanguage, string? engineId,
        IReadOnlyList<AdaptationSelection> selections, AdaptationTargetResult[] rows, AdaptationProjectSize size,
        AdaptationPortability? portability, IReadOnlyDictionary<string, string[]>? targetIsasBySystem)
    {
        int main = -1;
        for (int i = 0; i < rows.Length; i++)
        {
            if (selections[i].IndependentTeamSize < 0) throw new ArgumentOutOfRangeException(nameof(selections));
            if (!selections[i].Selected || !rows[i].CanSelect) continue;
            if (main < 0 || (selections[i].IsMain && !selections[main].IsMain)) main = i;
        }
        double route = AssignedRoute(main >= 0 ? rows[main].LanguageId ?? primaryLanguage : primaryLanguage, engineId);
        double baseWork = CheckedBaseWork(size, route);
        double mainWork = baseWork * route;
        double mainMonths = mainWork / size.TeamSize;
        if (main < 0) return new(Array.AsReadOnly(rows), baseWork, route, 0, 0, 0, mainMonths, 0, 0, mainMonths, mainMonths, mainWork);
        var targets = new ImplementationTarget?[rows.Length];
        for (int i = 0; i < rows.Length; i++)
            if (selections[i].Selected && rows[i].CanSelect)
                targets[i] = Implementation(rows[i].SystemId, rows[i].LanguageId ?? primaryLanguage, portability,
                    targetIsasBySystem?.GetValueOrDefault(rows[i].SystemId));
        var mainTarget = targets[main]!;
        var mainGroups = mainTarget.Groups().ToHashSet();
        var groupOwners = mainGroups.ToDictionary(group => group, _ => main);
        // One owner per implementation, even when multiple independent crews are assigned.
        // Prefer the original team, otherwise the largest independent crew, with stable ID ties.
        var eligible = Enumerable.Range(0, rows.Length).Where(i => i != main && selections[i].Selected && rows[i].CanSelect)
            .OrderBy(i => selections[i].IndependentTeamSize > 0).ThenByDescending(i => selections[i].IndependentTeamSize)
            .ThenBy(i => rows[i].SystemId, StringComparer.Ordinal).ToArray();
        foreach (int i in eligible)
            foreach (var group in targets[i]!.Groups()) groupOwners.TryAdd(group, i);

        var mainModules = PriceModules(baseWork, size, engineId, mainTarget, 0, false, out var mainIsaWork, main: true,
            architecturePasses: Math.Max(0, (mainTarget.ExactIsaIds?.Count ?? 0) - 1));
        double initialWork = mainWork;
        if (mainTarget.ExactIsaIds is { Count: > 1 }) mainWork = mainModules.Values.Sum();
        mainMonths = mainWork / size.TeamSize;
        rows[main] = RouteStatus(rows[main], false) with
        {
            IsMain = true, Included = true, PersonMonths = mainWork,
            TargetIsaIds = mainTarget.ExactIsaIds ?? Array.Empty<string>(),
            AdditionalIsaPersonMonths = Math.Max(0, mainWork - initialWork), ModulePersonMonths = mainModules, IsaWork = mainIsaWork
        };
        double lowWork = 0, sequential = 0, independent = 0, longestIndependent = 0;
        var prior = new Dictionary<string, ReusableRoutes>(StringComparer.OrdinalIgnoreCase) { [mainTarget.Language] = new() };
        prior[mainTarget.Language].Add(mainTarget);
        foreach (int i in eligible)
        {
            var row = rows[i];
            var target = targets[i]!;
            var groups = target.Groups().ToArray();
            int sharedGroupCount = groups.Count(mainGroups.Contains);
            int ownedGroups = groups.Count(g => groupOwners[g] == i);
            bool exactAssembly = target.ExactIsaIds != null && IsAssembly(target.Language);
            bool rewrite = row.RequiresLocalRewrite || (exactAssembly ? ownedGroups > 0 : sharedGroupCount != groups.Length);
            rows[i] = RouteStatus(row, rewrite);
            if (!prior.TryGetValue(target.Language, out var sources)) prior.Add(target.Language, sources = new());
            int architecturePasses = exactAssembly ? ownedGroups : NewArchitecturePasses(target, sources, ownedGroups);
            var modules = PriceModules(baseWork, size, engineId, target, ownedGroups, row.RequiresLocalRewrite, out var isaWork,
                sources, portability: portability, architecturePasses: architecturePasses);
            if (isaWork is not null && exactAssembly)
                isaWork = WithReusedCores(isaWork, key => groupOwners[key] == i ? null : rows[groupOwners[key]].SystemId);
            sources.Add(target);
            double work = modules.Values.Sum();
            double independentMonths = 0;
            int staff = selections[i].IndependentTeamSize;
            if (rewrite && staff > 0)
            {
                independent += work;
                independentMonths = Math.Ceiling(work / staff);
                longestIndependent = Math.Max(longestIndependent, independentMonths);
            }
            else if (rewrite) sequential += work;
            else lowWork += work;
            rows[i] = rows[i] with
            {
                Included = true, PersonMonths = work, IndependentMonths = independentMonths, ModulePersonMonths = modules,
                TargetIsaIds = target.ExactIsaIds ?? Array.Empty<string>(),
                IsaWork = isaWork,
                ImplementationSystemIds = Array.AsReadOnly(groups.Select(g => groupOwners[g]).Where(owner => owner != i)
                    .Distinct().Select(owner => rows[owner].SystemId).ToArray())
            };
        }
        double portTeam = Math.Max(1, Math.Round(size.TeamSize * (double)MigrationTeamShare, MidpointRounding.AwayFromZero));
        double lowMonths = Math.Ceiling(2 * lowWork / portTeam) / 2;
        double sequentialMonths = Math.Ceiling(sequential / size.TeamSize);
        double mainProject = mainMonths + lowMonths + sequentialMonths;
        // Independent work can run from kickoff; it only delays a synchronized launch
        // when its own path finishes after work on the original crew.
        return new(Array.AsReadOnly(rows), baseWork, route, lowWork, sequential, independent,
            mainMonths, lowMonths, sequentialMonths, mainProject, Math.Max(mainProject, longestIndependent),
            mainWork + lowWork + sequential + independent);
    }

    private static AdaptationIsaWork WithReusedCores(AdaptationIsaWork work, Func<ImplementationKey, string?> owner) =>
        work with { AssemblyCores = Array.AsReadOnly(work.AssemblyCores.Select(core =>
            owner(new("ASM", core.IsaId.ToUpperInvariant())) is { } id
                ? core with { OwnerSystemId = id, PersonMonths = 0 } : core).ToArray()) };

    // A new HLL implementation covers its first architecture in its core work.
    private static int NewArchitecturePasses(ImplementationTarget target, ReusableRoutes sources, int newGroups) =>
        target.ExactIsaIds is { } isas ? Math.Max(0, isas.Count(isa => !sources.InstructionSets.Contains(isa)) - newGroups) : 0;

    private static AdaptationPostReleaseQuote QuoteAssignedPort(IAdaptationMatrix matrix, string language, string? engineId,
        AdaptationTargetResult row, IReadOnlyDictionary<string, string>? existingLanguages, AdaptationProjectSize size,
        decimal personMonthRate, int independentTeamSize, AdaptationPortability? portability,
        IReadOnlyList<AdaptationReleasedImplementation>? signedImplementations, IReadOnlyList<string>? targetIsaIds)
    {
        if (independentTeamSize < 0) throw new ArgumentOutOfRangeException(nameof(independentTeamSize));
        var target = Implementation(row.SystemId, language, portability, targetIsaIds);
        // An exact signed major version is stronger evidence than a current-world profile.
        // A released implementation still exists when its original platform is no longer on sale.
        IEnumerable<ImplementationTarget> prior = signedImplementations is not null
            ? signedImplementations.Select(source => new ImplementationTarget(
                CanonicalSystemId(matrix, source.SystemId) ?? source.SystemId, source.LanguageId, source.Profile))
            : existingLanguages?.Select(pair => Implementation(CanonicalSystemId(matrix, pair.Key) ?? pair.Key, pair.Value, portability))
                ?? Enumerable.Empty<ImplementationTarget>();
        var sources = new ReusableRoutes();
        var priorOwners = new Dictionary<ImplementationKey, string>();
        foreach (var source in prior.Where(t => string.Equals(t.Language, language, StringComparison.OrdinalIgnoreCase)))
        {
            sources.Add(source);
            foreach (var group in source.Groups()) priorOwners.TryAdd(group, source.Id);
        }
        int newGroups = target.Groups().Count(g => !priorOwners.ContainsKey(g));
        bool rewrite = newGroups > 0 || row.RequiresLocalRewrite;
        // The current target may use a different language than the released source.
        // Port callers normally supply a route-neutral base size, so the source route is not applied again.
        double baseWork = CheckedBaseWork(size, AssignedRoute(language, engineId));
        int architecturePasses = targetIsaIds != null && IsAssembly(language) ? newGroups : NewArchitecturePasses(target, sources, newGroups);
        var modules = PriceModules(baseWork, size, engineId, target, newGroups, row.RequiresLocalRewrite, out var isaWork, sources,
            portability: portability, architecturePasses: architecturePasses);
        if (isaWork is not null && IsAssembly(language))
            isaWork = WithReusedCores(isaWork, key => priorOwners.GetValueOrDefault(key));
        double work = modules.Values.Sum();
        double independent = independentTeamSize > 0 && rewrite ? Math.Ceiling(work / independentTeamSize) : 0;
        double months = independent > 0 ? independent : rewrite ? Math.Ceiling(work / size.TeamSize)
            : Math.Ceiling(2 * work / Math.Max(1, Math.Round(size.TeamSize * (double)MigrationTeamShare, MidpointRounding.AwayFromZero))) / 2;
        return new(RouteStatus(row, rewrite) with
        {
            LanguageId = language, Included = true, PersonMonths = work, IndependentMonths = independent, ModulePersonMonths = modules,
            TargetIsaIds = target.ExactIsaIds ?? Array.Empty<string>(), IsaWork = isaWork
        }, work, months, (decimal)work * personMonthRate, Array.Empty<string>());
    }

    public static AdaptationPostReleaseQuote QuotePostReleaseAdaptation(IAdaptationMatrix matrix, string languageId,
        string? engineVersionId, string targetSystemId, IReadOnlyCollection<string> alreadyAdaptedSystemIds,
        AdaptationProjectSize size, decimal personMonthRate, int independentTeamSize = 0,
        IReadOnlyDictionary<string, string>? existingTargetLanguages = null, AdaptationPortability? portability = null,
        IReadOnlyList<AdaptationReleasedImplementation>? signedImplementations = null, IReadOnlyList<string>? targetIsaIds = null)
    {
        ArgumentNullException.ThrowIfNull(alreadyAdaptedSystemIds);
        if (personMonthRate < 0) throw new ArgumentOutOfRangeException(nameof(personMonthRate));
        var target = Classify(matrix, languageId, engineVersionId, targetSystemId);
        if (!target.CanSelect) return new(target, 0, 0, 0, target.ReasonKeys);
        if (targetIsaIds != null && !ValidIsaSelection(targetIsaIds))
            return new(target, 0, 0, 0, new[] { "newgame.tech.isa_backend" });
        // The exact-ISA caller checks the released (system, major, ISA) keys.
        if (targetIsaIds == null)
            foreach (string id in alreadyAdaptedSystemIds)
                if (string.Equals(CanonicalSystemId(matrix, id) ?? id, target.SystemId, StringComparison.OrdinalIgnoreCase))
                    return new(target, 0, 0, 0, new[] { AlreadyAdaptedKey });
        if (!string.Equals(targetSystemId, target.SystemId, StringComparison.Ordinal))
            return new(target, 0, 0, 0, new[] { NonCanonicalSystemKey });
        if (existingTargetLanguages is not null || signedImplementations is not null || targetIsaIds != null)
            return QuoteAssignedPort(matrix, languageId, engineVersionId, target, existingTargetLanguages,
                size, personMonthRate, independentTeamSize, portability, signedImplementations, targetIsaIds);

        // A released product already has a main version. Apply the first-extra-target
        // formula to this job and charge only its added labor and time.
        var selections = new[] { new AdaptationSelection(string.Empty, Selected: true, IsMain: true),
            new AdaptationSelection(target.SystemId, Selected: true, IndependentTeamSize: independentTeamSize) };
        var current = new AdaptationTargetResult(string.Empty, AdaptationStatus.LowMigration, Array.Empty<string>());
        var estimate = Calculate(languageId, engineVersionId, selections, new[] { current, target }, size);
        var row = estimate.Targets[1];
        double months = estimate.LowMigrationMonths + estimate.SequentialRewriteMonths + row.IndependentMonths;
        return new(row, row.PersonMonths, months, (decimal)row.PersonMonths * personMonthRate, Array.Empty<string>());
    }

    // 负责人决定第一轮第 7 条、第二轮第 4 条：仅发售后适配共用更新名额。
    // Pass the product's shared update-slot occupancy, including an active port.
    public static bool CanStartPostReleaseAdaptation(AdaptationTargetResult target, bool updateSlotOccupied)
        => target.CanSelect && !updateSlotOccupied;

    private static bool IsAssembly(string languageId) => string.Equals(languageId, "asm", StringComparison.OrdinalIgnoreCase);
}

public enum AdaptationUpdateKind { Update, Adaptation }

// Release uses the reservation instance, so a stale completion cannot clear a later job.
public sealed class AdaptationUpdateReservation
{
    public AdaptationUpdateKind Kind { get; }
    public AdaptationPostReleaseQuote? Quote { get; }

    internal AdaptationUpdateReservation(AdaptationUpdateKind kind, AdaptationPostReleaseQuote? quote = null)
    {
        Kind = kind;
        Quote = quote;
    }
}

// One instance per update scope. Share it between ordinary updates and post-release adaptation.
public sealed class AdaptationUpdateSlot
{
    private readonly object _gate = new();
    private AdaptationUpdateReservation? _active;

    public AdaptationUpdateReservation? Query()
    {
        lock (_gate) return _active;
    }

    public bool TryReserveUpdate([NotNullWhen(true)] out AdaptationUpdateReservation? reservation)
    {
        lock (_gate)
        {
            reservation = null;
            if (_active is not null) return false;
            reservation = _active = new(AdaptationUpdateKind.Update);
            return true;
        }
    }

    public bool TryReserveAdaptation(IAdaptationMatrix matrix, string languageId, string? engineVersionId,
        string targetSystemId, IReadOnlyCollection<string> alreadyAdaptedSystemIds, AdaptationProjectSize size,
        decimal personMonthRate, [NotNullWhen(true)] out AdaptationUpdateReservation? reservation, out AdaptationPostReleaseQuote quote,
        int independentTeamSize = 0)
    {
        lock (_gate)
        {
            reservation = null;
            quote = ProjectAdaptationRules.QuotePostReleaseAdaptation(matrix, languageId, engineVersionId,
                targetSystemId, alreadyAdaptedSystemIds, size, personMonthRate, independentTeamSize);
            if (_active is not null)
            {
                var reasons = new List<string>(quote.BlockingReasonKeys) { ProjectAdaptationRules.UpdateSlotOccupiedKey };
                quote = quote with { BlockingReasonKeys = reasons.AsReadOnly() };
            }
            if (!quote.CanStart) return false;
            reservation = _active = new(AdaptationUpdateKind.Adaptation, quote);
            return true;
        }
    }

    public bool Release(AdaptationUpdateReservation reservation)
    {
        lock (_gate)
        {
            if (_active is null || !ReferenceEquals(_active, reservation)) return false;
            _active = null;
            return true;
        }
    }
}
