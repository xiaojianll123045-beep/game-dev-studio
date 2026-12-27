using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static readonly string[] B08HistoricalSystems = ["PDP", "IBM704", "RCA501", "CPM"];
    private sealed record B08IsaTarget(string Id, string Name, int PublicationMonth, string Owner, decimal Difference);

    private IEnumerable<B08IsaTarget> B08IsaTargets()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var standard in AvailableChipInstructionSets())
        {
            seen.Add(standard.Id);
            yield return new(standard.Id, standard.Name, 0, null, .2m);
        }
        foreach (var chip in PublishedNewInstructionSets()) {
            string id = chip.Spec.InstructionSet.Id;
            if (seen.Add(id)) yield return new(id, chip.Spec.Name, chip.PublishedMonth.Value, chip.Spec.OwnerId, IsaBackendDifference(chip));
        }
        foreach (string system in B08HistoricalSystems)
            if (TechAvailability.IsSystemAvailable(system) && HistoricalSystemIsa(system) is { } isa && seen.Add(isa))
                yield return new(isa, isa, 0, null, .6m);
        if (AnnualHistory is { } history && WorldAnnualOsQueries.For(history.Snapshot) is { } annualOs)
        {
            foreach (var isa in annualOs.Isas)
                if (seen.Add(isa.IsaId))
                    yield return new(isa.IsaId, isa.Name, AnnualHandoffMonth(history.StartYear, isa.AvailableOn),
                        isa.PublicStandard ? null : isa.PublisherId, .6m);
        }
        else
            foreach (var platform in AnnualTechnology?.OrderedPlatforms ?? Array.Empty<WorldAnnualPlatform>())
                if (TechAvailability.IsSystemAvailable(platform.Id) && !string.IsNullOrWhiteSpace(platform.IsaId) && seen.Add(platform.IsaId))
                    yield return new(platform.IsaId, platform.Name, 0, platform.CompanyId, .6m);
        for (int generation = 1; generation <= QualifiedHardwareGeneration; generation++)
        {
            string id = BuiltinIsa(generation, false);
            if (seen.Add(id)) yield return new(id, id, 0, null, .6m);
            if (WorldTechnology.IsAvailable("risc")) {
                id = BuiltinIsa(generation, true);
                if (seen.Add(id)) yield return new(id, id, 0, null, .6m);
            }
        }
    }

    private static string BuiltinIsa(int architecture, bool risc) => FormattableString.Invariant($"builtin/{architecture}/{risc}");
    internal string IsaForBlueprint(IndustryHardwareBlueprint board) => board == null ? null : board.ChipId == null
        ? BuiltinIsa(board.Architecture, board.Risc)
        : HardwareDevelopment.Chips.Find(chip => chip.Id == board.ChipId)?.Spec?.InstructionSet?.Id;

    internal IReadOnlyList<string> AvailableIsaIds() => B08IsaTargets().Select(target => target.Id)
        .Order(StringComparer.Ordinal).ToArray();

    private bool BuiltinIsaReady(string isa) => isa != null && isa.StartsWith("builtin/", StringComparison.Ordinal) &&
        isa.Split('/') is ["builtin", var raw, var risc] && int.TryParse(raw, out int generation) &&
        (risc == "False" || risc == "True" && WorldTechnology.IsAvailable("risc")) &&
        generation >= 1 && generation <= QualifiedHardwareGeneration && isa == BuiltinIsa(generation, risc == "True");

    private bool PublicIsaToolchainReady(string isa, string language = null) =>
        F15ChipRules.PublicIsa(isa) is { } standard && HistoricalOpening.Contains(CampaignStartYear, standard.FirstYear) &&
        (language == null ? standard.B08NativeBackends.Values.Any(y => HistoricalOpening.Contains(CampaignStartYear, y)) :
            standard.B08NativeBackends.TryGetValue(language, out int year) && HistoricalOpening.Contains(CampaignStartYear, year));

    internal bool IsaLanguageReady(string languageId, string isaId)
    {
        if (string.IsNullOrWhiteSpace(languageId) || string.IsNullOrWhiteSpace(isaId) ||
            !TechAvailability.IsLanguageAvailable(languageId)) return false;
        if (AnnualIsaLanguageReady(languageId, isaId)) return true;
        int year = CalendarYearAt(GameMonth), month = GameMonth % 12 + 1;
        var supplement = LanguageResearch.Supplement;
        bool historical = B08HistoricalSystems.Any(system => HistoricalSystemIsa(system) == isaId &&
            TechAvailability.IsSystemAvailable(system) && supplement.QueryLanguageSystem(languageId, system, year,
                TechHistoryCatalog.NativeProfile) == TechSupportStatus.Supported);
        if (historical) return true;
        if (languageId == "ASM") return BuiltinIsaReady(isaId) || PublicIsaToolchainReady(isaId) ||
            supplement.HasCompletedIsaTool(languageId, isaId, IsaToolComponent.Documentation, year, month) &&
            supplement.HasCompletedIsaTool(languageId, isaId, IsaToolComponent.Assembler, year, month);
        return PublicIsaToolchainReady(isaId, languageId) ||
            (BuiltinIsaReady(isaId) && PublishedCompilerAvailable && languageId is "C" or "CPP") ||
            supplement.HasCompletedIsaBackend(languageId, isaId, year, month);
    }

    internal double IsaTeamWorkMultiplier(IEnumerable<Employee> team, string languageId, string isaId)
    {
        if (string.IsNullOrWhiteSpace(isaId)) return 1;
        return team?.Where(person => person != null).DistinctBy(person => person.Id)
            .Select(person => TechIsaRules.ExperienceWork(person.IsaExperience(isaId), languageId == "ASM"))
            .DefaultIfEmpty(TechIsaRules.ExperienceWork(0, languageId == "ASM")).Average() ??
            TechIsaRules.ExperienceWork(0, languageId == "ASM");
    }

    internal string HistoricalSystemIsa(string system) => system switch
    {
        "PDP" => FixF23DecisionRules.Current.HistoricalTimeSharingTarget.CpuFamily ?? "historical/pdp-1",
        "IBM704" => "historical/ibm-704",
        "RCA501" => "historical/rca-501",
        "CPM" => "historical/8080",
        _ => null // Multi-architecture systems need a concrete model; do not guess a native ISA.
    };

    internal IsaExtension IsaExtensionsForBlueprint(IndustryHardwareBlueprint board) => board?.ChipId is { } chipId
        ? HardwareDevelopment.Chips.Find(chip => chip.Id == chipId && chip.PublishedMonth <= GameMonth)?.Spec.InstructionSet.Extensions ?? IsaExtension.None
        : IsaExtension.None;

    internal bool TryQuoteIsaBuild(IndustryHardwareBlueprint board, string languageId, IsaExtension required,
        IsaExtension accelerated, out IsaBuildProfile profile)
    {
        profile = default;
        string isa = IsaForBlueprint(board);
        var present = IsaExtensionsForBlueprint(board);
        if (isa == null || !IsaLanguageReady(languageId, isa) || !TechIsaRules.ValidExtensions(required | accelerated) ||
            ((required | accelerated) & ~present) != 0) return false;
        int year = CalendarYearAt(GameMonth), month = GameMonth % 12 + 1;
        foreach (var extension in Enum.GetValues<IsaExtension>())
            if (extension != IsaExtension.None && ((required | accelerated) & extension) != 0 &&
                !LanguageResearch.Supplement.HasCompletedIsaTool(languageId, isa, IsaToolComponent.ExtensionBackend, year, month, extension))
                return false;
        profile = new(isa, required, accelerated | required, TechIsaRules.Speedup(accelerated | required));
        return true;
    }

    internal double IsaRuntimeMultiplier(IsaBuildProfile build, IndustryHardwareBlueprint board) =>
        TechIsaRules.RuntimeMultiplier(build, IsaForBlueprint(board), IsaExtensionsForBlueprint(board));

    internal IsaExtension IsaAvailableBuildExtensions(IndustryHardwareBlueprint board, string language)
    {
        var present = IsaExtensionsForBlueprint(board);
        if (present == IsaExtension.None || string.IsNullOrWhiteSpace(language)) return IsaExtension.None;
        int year = CalendarYearAt(GameMonth), month = GameMonth % 12 + 1;
        string isa = IsaForBlueprint(board);
        return Enum.GetValues<IsaExtension>().Where(extension => extension != IsaExtension.None && (present & extension) != 0 &&
            LanguageResearch.Supplement.HasCompletedIsaTool(language, isa, IsaToolComponent.ExtensionBackend, year, month, extension))
            .Aggregate(IsaExtension.None, (approved, extension) => approved | extension);
    }

    internal IsaBuildProfile? QuoteGameInstructionBuild(IndustryPlatformTarget target, string language, bool requireExtensions)
    {
        var board = target?.Specification;
        var accelerated = IsaAvailableBuildExtensions(board, language);
        if (accelerated == IsaExtension.None) return null;
        var required = requireExtensions ? accelerated : IsaExtension.None;
        return TryQuoteIsaBuild(board, language, required, accelerated, out var build) ? build : null;
    }

    internal bool IsaOptimizedBuildAvailable(IndustryPlatformTarget target, string language) =>
        QuoteGameInstructionBuild(target, language, requireExtensions: true).HasValue;
}
