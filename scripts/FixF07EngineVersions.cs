using System;
using System.Collections.Generic;
using System.Linq;

internal enum EngineRuntimePort { Automatic, Native, SystemRuntime, BundledRuntime }

internal sealed partial record EngineExport(string SystemId, int SystemMajor)
{
    public string ImplementationLanguageId { get; init; }
    public EngineRuntimePort Runtime { get; init; }
    public string[] LibraryIds { get; init; }
}

internal sealed record EngineTechnicalRelease(string LanguageId, List<EngineExport> Exports)
{
    public string[] ReserveLanguageIds { get; init; }

    internal string ImplementationLanguage(EngineExport export) => export?.ImplementationLanguageId ?? (export == null ? null : LanguageId);
    internal EngineExport FindExport(string system, int major) => Exports?.Find(row => row.SystemId == system && row.SystemMajor == major);
    internal bool HasExport(string system, int major) => FindExport(system, major) != null;
    internal bool SupportsImplementation(string language) => !string.IsNullOrWhiteSpace(language) &&
        Exports?.Any(export => ImplementationLanguage(export) == language) == true;
    internal bool UsesImplementation(string language, string system, int major) => !string.IsNullOrWhiteSpace(language) &&
        ImplementationLanguage(FindExport(system, major)) == language;
}
internal sealed record EnginePublishedVersion(int Generation, string VersionTag, string VersionId,
    EngineTechnicalRelease Technical, string[] Modules, float Quality, float Stability, float Performance,
    float DevEfficiency, bool OpenSource);

public partial class GameEngine
{
    internal EngineTechnicalRelease TechnicalRelease { get; set; }
    internal EngineExport PendingExport { get; set; }
    internal EngineTechnicalRelease PendingTechnical { get; set; }
    internal List<EnginePublishedVersion> PriorVersions { get; set; } = new();
    internal bool ReleasedOpenSource { get; set; }
    internal int? SupportEndsMonth { get; set; }
    internal bool HasPublishedVersion => Generation > 0;
    internal bool AvailableForNewProjects => HasPublishedVersion && !IsDeprecated;

    internal EnginePublishedVersion CapturePublishedVersion() => new(Generation, VersionTag, TechHistoryVersionId,
        TechnicalRelease, AppliedTechs.ToArray(), QualityScore, Stability, Performance, DevEfficiency,
        ReleasedOpenSource || BizModel == EngineBizModel.OpenSource);

    internal EnginePublishedVersion PublishedVersion(int generation) => !HasPublishedVersion ? null :
        generation == Generation || generation == 0 ? CapturePublishedVersion() : PriorVersions.Find(version => version.Generation == generation);
}

public partial class GameManager
{
    internal sealed record EngineWorkQuote(string BlockKey, int WorkMonths = 0, int CalendarMonths = 0, int? SupportEnds = null,
        long MonthlySavings = 0, long Upfront = 0, EngineTechnicalRelease Technical = null)
    {
        public bool CanStart => BlockKey == null;
        public string Reason => BlockKey == null ? null : Loc.Tr(BlockKey);
    }

    private const string F07OwnEngine = "f07/engine/";

    internal void RegisterEngineTechnicalRelease(GameEngine engine, int slot, bool newGeneration = false)
    {
        if (!engine.HasPublishedVersion) return;
        if (newGeneration)
        {
            if (engine.PendingTechnical is { } delivery) engine.TechnicalRelease = delivery;
            else if (engine.PendingExport is { } export && engine.TechnicalRelease is { } legacy)
                engine.TechnicalRelease = legacy with { Exports = new(legacy.Exports) { export } };
            engine.PendingTechnical = null;
            engine.PendingExport = null;
        }
        if (engine.TechnicalRelease == null && !string.IsNullOrEmpty(engine.TechHistoryVersionId) && engine.TechHistoryVersionId != "asm_direct" &&
            TechHistoryCatalog.Current.FindEngineVersion(engine.TechHistoryVersionId) != null) return;
        engine.TechnicalRelease ??= DefaultEngineTechnicalRelease(PlayerTechCompany);
        if (engine.TechnicalRelease == null) return;
        if (newGeneration || engine.TechHistoryVersionId?.StartsWith(F07OwnEngine, StringComparison.Ordinal) != true)
        {
            var rewrites = engine.TechHistoryRewriteSystemIds;
            engine.TechHistoryVersionId = FormattableString.Invariant($"{F07OwnEngine}{slot}/{engine.Generation}");
            engine.TechHistoryRewriteSystemIds = rewrites;
        }
    }

    private EngineTechnicalRelease DefaultEngineTechnicalRelease(string company)
    {
        // Ship one native backend against desktop tools the studio already has.
        var state = TechAvailability;
        var nativeLanguages = state.AvailableLanguageIds.Where(id =>
                LanguageResearchSupplement.SystemProfile(id) == TechHistoryCatalog.NativeProfile &&
                state.IsLanguageDeployedBy(company, id))
            .OrderBy(id => id == "ASM").ThenByDescending(id => LanguageRuntimeBenchmark(id)).ThenBy(id => id, StringComparer.Ordinal).ToArray();
        var native = (from id in state.AvailableSystemIds.OrderBy(id => id, StringComparer.Ordinal)
                      let system = FindResearchSystem(id)
                      where system != null && system.Architecture is not ("cartridge" or "console_runtime" or "console_system") &&
                          id is not ("IOS" or "AND")
                      from language in nativeLanguages
                      where CanBuildEngineExport(language, id, company)
                      select (Language: language, System: id)).FirstOrDefault();
        return native.Language == null ? null : new(native.Language, new() { new(native.System, EngineSystemMajor(native.System)) });
    }

    internal int EngineSystemMajor(string systemId) =>
        string.IsNullOrWhiteSpace(systemId) ? -1 :
        OsProjects.FindProduct(systemId)?.LatestVersion is { } release ? (release.SupportEndedMonth <= GameMonth ? -1 : release.Major) :
        FindAnnualPlatform(systemId)?.Major ?? (TechHistoryCatalog.Current.FindSystem(systemId) != null ? 0 : -1);

    internal bool CanBuildEngineExport(string languageId, string systemId, string company)
    {
        if (string.IsNullOrWhiteSpace(languageId) || string.IsNullOrWhiteSpace(systemId)) return false;
        int major = EngineSystemMajor(systemId);
        return major >= 0 && IsLanguageTargetLicensed(company, languageId, systemId) &&
            new WizardTechnology(this, company, false).System(languageId, null, systemId, major).Enabled;
    }

    private EngineExport CompatibleEngineExport(EngineTechnicalRelease technical, string systemId, int major)
    {
        if (technical == null || major < 0) return null;
        var direct = technical.FindExport(systemId, major);
        if (direct != null) return direct;
        if (OsProjects.FindProduct(systemId) is { } product)
            return product.AbiVersions(major).Select(version => technical.FindExport(systemId, version.Major))
                .FirstOrDefault(export => export != null);
        // Older saves used zero for catalogue releases of the same historical system.
        return major == FindAnnualPlatform(systemId)?.Major && TechHistoryCatalog.Current.FindSystem(systemId) != null
            ? technical.FindExport(systemId, 0) : null;
    }

    internal bool CanUseEngineExport(EngineTechnicalRelease technical, string systemId, int major) =>
        CompatibleEngineExport(technical, systemId, major) != null;

    internal string EngineExportImplementation(EngineTechnicalRelease technical, string systemId, int major) =>
        technical?.ImplementationLanguage(CompatibleEngineExport(technical, systemId, major));

    internal EngineWorkQuote PreviewEngineExport(GameEngine engine, string systemId) =>
        PreviewEngineExport(engine, new EngineExportPlan(systemId)) with { Technical = null };

    internal EngineWorkQuote PreviewEngineExport(GameEngine engine, EngineExportPlan plan) =>
        QuoteEngineExport(engine, plan, out _);

    private EngineWorkQuote QuoteEngineExport(GameEngine engine, EngineExportPlan plan, out F07MiddlewareOffer[] libraries)
    {
        libraries = [];
        if (plan == null || engine == null || ModDecisionReadOnly || !Engines.Contains(engine) ||
            !engine.AvailableForNewProjects || engine.IsDeveloping || engine.TechnicalRelease is not { } technical)
            return new("fix.f07.engine_unavailable");
        if (technical.HasExport(plan.SystemId, EngineSystemMajor(plan.SystemId))) return new("fix.f07.export_exists");
        var team = _teamMgr.Teams.Find(CanAssignEngineTeam);
        if (team == null) return new("dev.no_idle_team");
        var selectedLibraries = plan.LibraryIds ?? CompatibleEngineExport(technical, plan.SystemId, EngineSystemMajor(plan.SystemId))?.LibraryIds;
        var additions = PlanEngineExports(technical.LanguageId, plan.ReserveLanguageIds ?? technical.ReserveLanguageIds,
            [plan.SystemId], selectedLibraries, plan.Runtime, out libraries);
        if (additions == null) return new("fix.f07.engine_unavailable");
        var export = additions.Exports[0];
        var previous = CompatibleEngineExport(technical, export.SystemId, export.SystemMajor);
        var addedLibraries = libraries.Where(library => previous?.LibraryIds?.Contains(library.Id) != true).ToArray();
        int portWork = FixF07Economy.Rules.PortWorkMonths(engine.AppliedTechs, technical.Exports, export.SystemId);
        int work = EngineIntegrationWork(portWork, export, previous?.Runtime ?? EngineRuntimePort.Automatic,
            technical.SupportsImplementation(export.ImplementationLanguageId) ? 1 : 1.8, libraries);
        long price = EngineIntegrationPrice(addedLibraries, [export], previous);
        libraries = addedLibraries;
        var delivery = technical with
        {
            Exports = [.. technical.Exports, export],
            ReserveLanguageIds = additions.ReserveLanguageIds
        };
        return new(_res.Money < price ? "fix.f07.insufficient_funds" : null, work,
            GameEngine.EstimateDuration(work, GameEngine.WorkPerMonth(team, WorkMonthDays)), Upfront: price, Technical: delivery);
    }

    internal bool TryStartEngineExport(GameEngine engine, string systemId) => TryStartEngineExport(engine, new EngineExportPlan(systemId));

    internal bool TryStartEngineExport(GameEngine engine, EngineExportPlan plan)
    {
        var quote = QuoteEngineExport(engine, plan, out var libraries);
        if (!quote.CanStart || quote.Upfront > 0 && !_res.SpendMoney(quote.Upfront, "engine_license", engine.Name)) return false;
        var team = _teamMgr.Teams.Find(CanAssignEngineTeam);
        if (libraries.Length > 0) CreditMiddlewareVendors(libraries.Select(library => library.Id), engine.Name);
        engine.PendingTechnical = quote.Technical;
        engine.IsDeveloping = true;
        engine.DevMonthsRemaining = quote.WorkMonths;
        engine.WorkCredit = 0;
        engine.DevTeam = team;
        engine.DevPhaseName = Loc.Tr("devmenu.dev_phase");
        team.Task = TeamTask.DevelopEngine;
        return true;
    }

    internal EngineWorkQuote PreviewEngineRetirement(GameEngine engine)
    {
        if (engine == null || ModDecisionReadOnly || !Engines.Contains(engine) || !engine.AvailableForNewProjects || engine.IsDeveloping)
            return new("fix.f07.engine_unavailable");
        return new(null, SupportEnds: GameMonth + FixF07Economy.Rules.SupportNoticeMonths,
            MonthlySavings: (long)engine.AppliedTechs.Count * 2000);
    }

    internal bool TryRetireEngine(GameEngine engine)
    {
        var quote = PreviewEngineRetirement(engine);
        if (!quote.CanStart) return false;
        engine.IsDeprecated = true;
        engine.SupportEndsMonth = quote.SupportEnds;
        return true;
    }

    internal EngineWorkQuote PreviewEngineMigration(GameProject project, GameEngine engine)
    {
        if (ModDecisionReadOnly || project == null || engine == null || !_devMgr.Projects.Contains(project) ||
            project.IsReleased || project.Phase is not (DevPhase.Planning or DevPhase.ConceptPlanning or DevPhase.Developing) ||
            project.WizardPlan is not { } plan || project.ExternalEngine != null || engine.Name != project.EngineName ||
            !engine.AvailableForNewProjects || !Engines.Contains(engine) || project.EngineGeneration <= 0 ||
            engine.Generation <= project.EngineGeneration || engine.PublishedVersion(project.EngineGeneration) is not { } previous)
            return new("fix.f07.engine_unavailable");
        var technology = new WizardTechnology(this);
        var row = technology.Engines(plan.LanguageId).FirstOrDefault(r => technology.ResolveEngine(r.Id) == engine);
        if (row == null || plan.SystemIds.Any(system => !technology.System(plan.LanguageForSystem(system), row.Id, system,
            plan.SystemMajors != null && plan.SystemMajors.TryGetValue(system, out int major) ? major : null).Enabled))
            return new("fix.f07.engine_unavailable");
        int modules = engine.AppliedTechs.Except(previous.Modules).Count() + previous.Modules.Except(engine.AppliedTechs).Count();
        int changedExports = plan.SystemIds.Count(system =>
        {
            int major = plan.SystemMajors != null && plan.SystemMajors.TryGetValue(system, out int signed) ? signed : EngineSystemMajor(system);
            return !ExportCompatible(previous.Technical, engine.TechnicalRelease, system, major);
        });
        var rules = FixF07Economy.Rules;
        double share = rules.MigrationValidationShare + (modules + changedExports) * rules.MigrationChangedModuleShare;
        int months = Math.Max(1, (int)Math.Ceiling(project.EstimatedMonths * share));
        return new(null, months, months);
    }

    internal bool TryMigrateProjectEngine(GameProject project, GameEngine engine)
    {
        var quote = PreviewEngineMigration(project, engine);
        if (!quote.CanStart) return false;
        var technology = new WizardTechnology(this);
        string id = technology.Engines(project.WizardPlan.LanguageId).First(r => technology.ResolveEngine(r.Id) == engine).Id;
        project.EngineGeneration = engine.Generation;
        project.WizardPlan = project.WizardPlan with { EngineId = id };
        project.F06SignedEngineVersion = technology.SoftwareEngineVersion(id);
        // Rebase percentage progress onto the larger estimate to preserve work already completed.
        float previousMonths = project.EstimatedMonths;
        project.EstimatedMonths += quote.WorkMonths;
        if (project.DevProgress > 0 && previousMonths > 0)
            project.DevProgress *= previousMonths / project.EstimatedMonths;
        project.MissingFeatures = GameDevManager.MissingEngineFeatures(EngineForSignedDependencies(null, engine, project.MiddlewareIds),
            GameComponentDB.GetAllWithMods().Where(component => project.EquippedComponents?.Contains(component.Id) == true), project.OnlineServices);
        return true;
    }

    internal bool ExportCompatible(EngineTechnicalRelease previous, EngineTechnicalRelease next, string system, int major)
    {
        if (previous == null || next == null) return previous == null && next == null;
        var from = CompatibleEngineExport(previous, system, major);
        var to = CompatibleEngineExport(next, system, major);
        return from != null && to != null && previous.ImplementationLanguage(from) == next.ImplementationLanguage(to) &&
            RuntimeBuildEquivalent(from.Runtime, to.Runtime) &&
            (from.LibraryIds ?? []).SequenceEqual(to.LibraryIds ?? [], StringComparer.Ordinal);
    }

    private static bool RuntimeBuildEquivalent(EngineRuntimePort first, EngineRuntimePort second) =>
        first == second || (first is EngineRuntimePort.Automatic or EngineRuntimePort.Native &&
            second is EngineRuntimePort.Automatic or EngineRuntimePort.Native);

    internal long EngineMaintenance(GameEngine engine) => !engine.IsDeprecated || GameMonth < engine.SupportEndsMonth
        ? (long)engine.AppliedTechs.Count * 2000 : 0;
}
