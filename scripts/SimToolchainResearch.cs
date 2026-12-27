using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private bool CanResearchCompiler(AIStudio studio) => TechParty(studio) is { } owner &&
        !WorldTechnology.CanUse(owner, "compiler") &&
        WorldTechCatalog.PrerequisitesFor("compiler") is { } prerequisites && prerequisites.All(WorldTechnology.IsAvailable);

    internal bool CanDevelopCatalogLanguage(string company, string language)
    {
        if (!HasIndustryCampaign || !IsHistoricalOpening || !TechAvailabilityState.ValidId(language)) return false;
        string owner = company == ProductResearchCompany ? PlayerTechCompany : F11Studio(company) is { } studio ? TechParty(studio) : null;
        var prerequisites = WorldTechCatalog.PrerequisitesFor(WorldTechCatalog.LanguageTechnologyId(language));
        return owner != null && prerequisites != null && prerequisites.All(tech =>
            WorldTechnology.IsAvailable(tech) && WorldTechnology.CanUseAt(owner, tech, GameMonth));
    }

    private IEnumerable<string> CareerLanguageNames() => LanguageResearch.Projects
        .Where(project => project.Plan != null).Select(project => project.Plan.Name.Trim());

    private string RivalFictionalLanguageName(string companyId, string direction, int year, LanguageOrientation orientation)
    {
        ulong seed = AnnualHistory?.WorldSeed ?? Industry.Replay?.Seed ?? 0UL;
        string key = FormattableString.Invariant($"career/{companyId}/{direction}/{GameMonth}");
        return FictionalLanguageNames.Create(seed, key, year, orientation,
            new HashSet<string>(CareerLanguageNames(), StringComparer.OrdinalIgnoreCase));
    }

    internal LanguageResearchPlan CatalogLanguagePlan(TechHistoryLanguage language, TalentApplicant[] crew = null)
    {
        var orientation = language.Orientation switch
        {
            "teaching" => LanguageOrientation.Teaching,
            "business" => LanguageOrientation.Business,
            "object_oriented" => LanguageOrientation.ObjectOriented,
            "scripting" => LanguageOrientation.Scripting,
            "functional" => LanguageOrientation.Functional,
            "memory_safety" => LanguageOrientation.MemorySafe,
            _ => LanguageOrientation.System
        };
        var plan = new LanguageResearchPlan { HistoricalLanguageId = language.Id, Name = Loc.Tr(language.NameKey), Primary = orientation };
        if (crew == null || crew.Length == 0) return plan;
        // Estimate the design target from the actual specialists' language-design achievement;
        // requesting the improvement raises the work quote under the same rules as the player.
        var basis = B06LanguageQuality.B06Design(plan, CalendarYearAt(GameMonth)).Quality;
        int skill = crew.Max(person => F19RivalAbility(person, RivalProductKind.Language));
        decimal skillSignal = skill / (skill + (decimal)Math.Max(1, FixF11Balance.Current.MentorLevel));
        return plan with { Quality = basis with { Performance = basis.Performance + (100m - basis.Performance) * skillSignal } };
    }

    public decimal? LanguageRuntimeBenchmark(string id) => TechAvailability.IsLanguageAvailable(id)
        ? LanguageResearch.Supplement.RuntimeBenchmark(TechHistoryCatalog.Current.FindLanguage(id.ToUpperInvariant())?.Id ?? id,
            TechAvailability.CalendarYear)
        : null;

    // Effective output per staffed month is normalized to a reference employee (1). No historical cap.
    private decimal EngineResearchBenchmark(string language, decimal effectiveWork, int staff) =>
        (LanguageRuntimeBenchmark(language) ?? 100m) * (1m + effectiveWork / (effectiveWork + Math.Max(1, staff))) / 1.5m;

    private EngineTechnicalRelease PublishedEngineTechnical(string version) => version == null ? null :
        ExternalEngineOffers().FirstOrDefault(offer => offer.Version == version)?.Technical ??
        Engines.SelectMany(engine => engine.PriorVersions.Append(engine.CapturePublishedVersion()))
            .FirstOrDefault(release => release.Generation > 0 && release.VersionId == version)?.Technical;

    private bool ReleasedEngineSupports(string company, string language, string version, string system)
    {
        if (!TechAvailability.IsSystemAvailable(system)) return false;
        string profile = LanguageResearchSupplement.SystemProfile(language);
        if (PublishedEngineTechnical(version) is { } technical)
            return (EngineExportImplementation(technical, system, EngineSystemMajor(system)) == language || F11HasBinding(company, language, version, system)) &&
                CanUseEngineExport(technical, system, EngineSystemMajor(system)) &&
                LanguageResearch.Supplement.QueryLanguageSystem(language, system, TechAvailability.CalendarYear, profile) == TechSupportStatus.Supported;
        return TechAvailability.IsOpeningEngineVersionAvailable(version) &&
            (F11HasBinding(company, language, version, system) ||
                TechHistoryCatalog.Current.QueryRuntimeSupport(language, version, system, profile) == TechSupportStatus.Supported);
    }

    internal decimal? EngineRuntimeBenchmark(string version) => version == null ? null :
        ExternalEngineOffers().FirstOrDefault(offer => offer.Version == version)?.Benchmark ??
        (TechAvailability.IsOpeningEngineVersionAvailable(version) ? 100m :
            Engines.SelectMany(engine => engine.PriorVersions.Append(engine.CapturePublishedVersion()))
                .Where(release => release.Generation > 0 && release.VersionId == version)
                .Select(release => (decimal?)release.Performance).FirstOrDefault());
}
