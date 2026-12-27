using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal EngineExport B02RivalDesktopBuild(AIStudio studio, int engineSlot) =>
        B02RivalDesktopBuild(studio, engineSlot, new RivalResearchInstalledMarket(this, GameMonth), 1);

    internal Func<AIStudio, int, EngineExport> B02RivalDesktopPlanner()
    {
        var market = new RivalResearchInstalledMarket(this, GameMonth);
        return (studio, slot) => B02RivalDesktopBuild(studio, slot, market, 3);
    }

    private EngineExport B02RivalDesktopBuild(AIStudio studio, int engineSlot, RivalResearchInstalledMarket market, int count)
    {
        if (engineSlot >= Engines.Count) return null;
        var item = engineSlot >= 0 ? Engines[engineSlot] : null;
        var engine = item?.PublishedVersion(studio.License?.EngineSlot == engineSlot ? studio.License.Generation : 0)?.Technical;
        if (item != null && engine == null) return null;
        string company = RivalTechCompany(studio.Name);
        string owner = GameRegionRivalOwner(studio.Name);
        var regions = RegionalMarket.Regions.Where(region => GameRegionAccess(owner, region, GameMonth)).ToArray();
        if (regions.Length == 0) return null;
        var routes = market.DesktopRoutes(regions)
            .Where(row => engine == null || CanUseEngineExport(engine, row.Route.SystemId, row.Route.MajorVersion))
            .Select(row => (row.Route, row.Units, Score: row.Units * PlatformNetworkDeveloperMultiplier(row.Route.SystemId, company)))
            .OrderByDescending(row => row.Score).ThenBy(row => row.Route.SystemId, StringComparer.Ordinal)
            .ThenByDescending(row => row.Route.MajorVersion).Take(RivalTechnologyTargetLimit).ToArray();
        if (routes.Length == 0) return null;
        var systems = routes.GroupBy(row => row.Route.SystemId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        var tech = new WizardTechnology(this, company, previewDeployment: false);
        var read = tech.BuildSoftwareTargetReader(null);
        var languages = market.TechnologyLanguages.Where(id => F11LanguageEntitled(company, id)).Take(RivalTechnologyLanguageLimit).Append("ASM")
            .Concat(engine?.Exports.Select(engine.ImplementationLanguage) ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToArray();
        var usable = new Dictionary<(string Language, string System), SoftwareSystemSupport>();
        foreach (var language in languages)
        foreach (var (id, versions) in systems)
            foreach (var row in versions)
            {
                var route = row.Route;
                if (engine != null && EngineExportImplementation(engine, id, route.MajorVersion) != language) continue;
                if (!ProjectAdaptationRules.Classify(language, null, read(language, route)).CanSelect) continue;
                usable.Add((language, id), route);
                break;
            }
        if (usable.Count == 0) return null;
        var primary = routes.SelectMany(row => languages.Select(language => (language, row.Route)))
            .First(row => usable.GetValueOrDefault((row.language, row.Route.SystemId)) == row.Route).language;
        var assigned = TechCoverage.Assign(primary, languages, systems.Keys, (language, id) => usable.ContainsKey((language, id)),
            id => systems[id][0].Units);
        var builds = routes.Where(row => assigned.TryGetValue(row.Route.SystemId, out var language) &&
                usable.GetValueOrDefault((language, row.Route.SystemId)) == row.Route)
            .OrderByDescending(row => assigned[row.Route.SystemId] == primary)
            .Select(row => RivalDesktopExport(company, row.Route, assigned[row.Route.SystemId])).Take(count).ToArray();
        return builds.Length switch { 0 => null, 1 => builds[0], _ => builds[0] with { RivalAdditionalBuilds = builds[1..] } };
    }

    internal EngineExport B02LegacyDesktopBuild(int released)
    {
        string id = new[] { "WIN", "DOS", "CPM", "PDP" }.FirstOrDefault(system =>
            TechAvailability.IsOpeningSystemAvailable(system) && HistoricalConsoleLaunch(TechHistoryCatalog.Current.FindSystem(system)) <= released);
        return id == null ? null : new(id, 0);
    }

    private IEnumerable<(GameProject Game, string Owner, int First, int Lifetime)> B02OsGameCatalog()
    {
        foreach (var game in _devMgr.ReleasedGameSources())
            if (GameDevManager.IsMarketEdition(game) && ListedMonth(game) is int first)
                yield return (game, "0", first, game.SalesLifetimeMonths);
        foreach (var studio in _competitor.OperatingStudios)
        foreach (var release in studio.Releases)
        {
            if (release.MarketSales is not { Account: not null, AwaitingMarketOpen: false } terms) continue;
            var game = new StudioGameSeller(this, _competitor, studio, release).Product();
            yield return (game, F02Rival(studio), release.ReleaseMonth, terms.Lifetime);
        }
    }
}
