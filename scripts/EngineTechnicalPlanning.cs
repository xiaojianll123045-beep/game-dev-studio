using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record EngineCreationPlan(string LanguageId, string[] ReserveLanguageIds, string[] SystemIds,
    string[] LibraryIds = null, EngineRuntimePort Runtime = EngineRuntimePort.Automatic);

internal sealed record EngineExportPlan(string SystemId, string[] ReserveLanguageIds = null,
    string[] LibraryIds = null, EngineRuntimePort Runtime = EngineRuntimePort.Automatic);

public partial class GameManager
{
    internal IReadOnlyList<F07MiddlewareOffer> EngineLibraryOptions(IEnumerable<string> systems)
    {
        var targets = systems?.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
        return targets is { Length: > 0 }
            ? MiddlewareOffers().Where(offer => targets.All(system => MiddlewareSupports(offer, system))).ToArray()
            : [];
    }

    internal EngineWorkQuote PreviewEngineCreation(EngineCreationPlan plan, IEnumerable<string> modules, Team team)
    {
        if (plan == null || ModDecisionReadOnly || !ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem))
            return new("fix.f07.engine_unavailable");
        if (team == null || !CanAssignEngineTeam(team)) return new("dev.no_idle_team");

        var technical = PlanEngineExports(plan.LanguageId, plan.ReserveLanguageIds, plan.SystemIds, plan.LibraryIds, plan.Runtime, out var libraries);
        if (technical == null) return new("fix.f07.engine_unavailable");
        var techIds = (modules ?? []).Distinct(StringComparer.Ordinal).Where(TechTreeData.AllTech.ContainsKey).ToArray();
        var implemented = new HashSet<string>(StringComparer.Ordinal);
        var exports = new List<EngineExport>();
        int extra = 0;
        foreach (var export in technical.Exports)
        {
            var language = technical.ImplementationLanguage(export);
            bool first = exports.Count == 0;
            double work = first ? 0 : FixF07Economy.Rules.PortWorkMonths(techIds, exports, export.SystemId);
            double rewrite = implemented.Add(language) && !first ? 1.8 : 1;
            extra += EngineIntegrationWork(work, export, EngineRuntimePort.Automatic, rewrite, libraries);
            exports.Add(export);
        }
        double researchWork = techIds.Sum(id => (double)Math.Max(0, TechTreeData.AllTech[id].RequiredManMonths));
        int months = GameEngine.EstimateDuration(GameEngine.DevelopmentMonths(researchWork, upgrade: false) + extra,
            GameEngine.WorkPerMonth(team, WorkMonthDays));
        long price = EngineIntegrationPrice(libraries, exports);
        return new(_res.Money < price ? "fix.f07.insufficient_funds" : null, extra, months, Upfront: price, Technical: technical);
    }

    private EngineTechnicalRelease PlanEngineExports(string primary, IEnumerable<string> reserves, IEnumerable<string> systems,
        IEnumerable<string> libraryIds, EngineRuntimePort runtime, out F07MiddlewareOffer[] libraries)
    {
        libraries = [];
        if (string.IsNullOrWhiteSpace(primary) || !F11LanguageEntitled(PlayerTechCompany, primary)) return null;
        var targets = (systems ?? []).Distinct(StringComparer.Ordinal).ToArray();
        if (targets.Length == 0 || targets.Any(string.IsNullOrWhiteSpace)) return null;
        var alternatives = (reserves ?? []).Where(id => !string.IsNullOrWhiteSpace(id) && id != primary)
            .Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        var chosen = (libraryIds ?? []).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        if (chosen.Any(string.IsNullOrWhiteSpace)) return null;
        if (chosen.Length > 0)
        {
            libraries = EngineLibraryOptions(targets).Where(library => chosen.Contains(library.Id)).ToArray();
            if (libraries.Length != chosen.Length || libraries.DistinctBy(library => library.Capability).Count() != libraries.Length)
                return null;
        }
        var market = new Lazy<TechMarketSnapshot>(() => TechMarket.Capture(this));
        var assignments = TechCoverage.Assign(primary, alternatives, targets,
            (language, system) => CanBuildEngineExport(language, system, PlayerTechCompany) && ResolveEngineRuntime(language, system, runtime) != null,
            system => market.Value.SystemUnits(system));
        if (assignments.Count != targets.Length) return null;
        var exports = targets.Select(system => new EngineExport(system, EngineSystemMajor(system))
        {
            ImplementationLanguageId = assignments[system],
            Runtime = ResolveEngineRuntime(assignments[system], system, runtime).Value,
            LibraryIds = chosen.Length == 0 ? null : chosen
        }).OrderBy(export => export.ImplementationLanguageId != primary)
            .ThenBy(export => export.SystemId, StringComparer.Ordinal).ToList();
        return new(primary, exports) { ReserveLanguageIds = alternatives };
    }

    private EngineRuntimePort? ResolveEngineRuntime(string language, string system, EngineRuntimePort wanted)
    {
        string profile = LanguageResearchSupplement.SystemProfile(language);
        bool requiresRuntime = profile != TechHistoryCatalog.NativeProfile || language is "CS" or "JAVA";
        if (!requiresRuntime) return wanted is EngineRuntimePort.Automatic or EngineRuntimePort.Native ? EngineRuntimePort.Native : null;
        if (wanted == EngineRuntimePort.BundledRuntime)
        {
            // A redistributable interpreter is available for Lua and a redistributable VM for Java and C#.
            // Verify the host toolchain separately before authorizing packaging.
            bool canPackage = language is "LUA" or "JAVA" or "CS" &&
                CanBuildEngineExport("C", system, PlayerTechCompany) &&
                !HistoricalConsoleSdk(TechHistoryCatalog.Current.FindSystem(system)) && system is not ("IOS" or "AND");
            return canPackage ? EngineRuntimePort.BundledRuntime : null;
        }
        return wanted is EngineRuntimePort.Automatic or EngineRuntimePort.SystemRuntime ? EngineRuntimePort.SystemRuntime : null;
    }

    private static int EngineIntegrationWork(double portWork, EngineExport export, EngineRuntimePort previous,
        double languageFactor, IReadOnlyList<F07MiddlewareOffer> libraries)
    {
        double runtime = previous == export.Runtime ? 0 : export.Runtime switch
        {
            EngineRuntimePort.SystemRuntime => 1,
            EngineRuntimePort.BundledRuntime => 3,
            _ => 0
        };
        double reuse = libraries.Aggregate(1d, (ratio, library) => ratio * (1 - library.WorkReduction));
        return (int)Math.Ceiling(portWork * languageFactor * reuse + runtime + libraries.Count * .25);
    }

    private long EngineIntegrationPrice(IEnumerable<F07MiddlewareOffer> libraries, IEnumerable<EngineExport> exports, EngineExport previous = null)
    {
        long licenses = libraries.Where(library => library.Seller != PlayerTechCompany).Sum(library => library.Price);
        int packages = exports.Count(export => export.Runtime == EngineRuntimePort.BundledRuntime && previous?.Runtime != export.Runtime);
        // Packaging adds build, signing and distribution expense in addition to integration labor.
        return licenses + (long)Math.Ceiling(packages * PlayerResearchWage());
    }
}
