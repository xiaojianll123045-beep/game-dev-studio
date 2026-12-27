using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed class RivalToolPlanLookups(GameManager game, AIStudio studio, string company, int year)
    {
        // Created after the main quote and discarded before any returned option can start.
        // SDK and policy reads are stable only within this company's materialization pass.
        private (SoftwareSystemSupport Route, PlatformSdkQuote Quote)[] _routes;
        private string[] _languages;
        private PressureMarketKey _market;
        private SoftwareQuoteLookups _quoteLookups;
        private readonly Dictionary<SoftwareSystemSupport, bool> _systems = new();
        private readonly Dictionary<string, bool> _languageRights = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _languageMajors = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Language, string System), AdaptationTarget> _targets = new();
        private readonly Dictionary<SoftwareSystemSupport, int> _permissions = new();
        private readonly Dictionary<(string Language, string Engine, SoftwareAdaptationTarget Target, bool NoEngineAllowed, bool PermissionBlocked), double?> _adaptations = new();

        internal IEnumerable<(SoftwareSystemSupport Route, PlatformSdkQuote Quote)> Routes(RivalResearchInstalledMarket market, RivalToolPlanTiming timing)
        {
            if (_routes != null) return _routes;
            return Read();

            IEnumerable<(SoftwareSystemSupport Route, PlatformSdkQuote Quote)> Read()
            {
                var rows = new List<(SoftwareSystemSupport, PlatformSdkQuote)>();
                if (market?.Software is { } shared) _quoteLookups ??= new(game, shared);
                foreach (var route in market?.ToolRoutes(studio, timing) ?? game.RivalToolRoutes(timing))
                {
                    PlatformSdkQuote quote;
                    using (new RivalToolPlanTimer(timing, "SDK"))
                        quote = game.SoftwareSdkQuote(company, route, studio, _quoteLookups);
                    if (!quote.HasAccess && !quote.CanBuy) continue;
                    rows.Add((route, quote));
                    yield return (route, quote);
                }
                _routes = rows.ToArray();
            }
        }

        internal string[] Languages() => _languages ??= game.TechAvailability.AvailableLanguageIds
            .Where(id => game.F11LanguageEntitled(company, id)).OrderByDescending(id => game.ReadLanguageFit(id, year).Score(SoftwareCategory.DeveloperTools))
            .ThenBy(id => id, StringComparer.Ordinal).ToArray();

        internal bool CanUse(SoftwareSystemSupport route, string language)
        {
            if (!game.TechAvailability.IsSystemAvailable(route.SystemId) || !game.TechAvailability.IsLanguageAvailable(language)) return false;
            if (!_systems.TryGetValue(route, out bool systemAllowed))
                _systems.Add(route, systemAllowed = game.RivalToolSystemAllowed(company, route.SystemId, route.MajorVersion,
                    _market ??= game.RivalToolSystemMarket(company), _quoteLookups));
            if (!systemAllowed) return false;
            if (!_languageRights.TryGetValue(language, out bool languageAllowed))
                _languageRights.Add(language, languageAllowed = game.F11LanguageAllowed(company, language));
            return languageAllowed;
        }

        internal int LanguageMajor(string language)
        {
            if (!_languageMajors.TryGetValue(language, out int major))
                _languageMajors.Add(language, major = game.F11CompanyMajor(company, language));
            return major;
        }

        internal AdaptationTarget Target(string system, string language)
        {
            var key = (language, system);
            if (!_targets.TryGetValue(key, out var target))
                _targets.Add(key, target = game.RivalToolAdaptationTarget(system, language, year));
            return target;
        }

        internal double? Adaptation(SoftwareProject plan, SoftwareSystemSupport route, AdaptationTarget target)
        {
            if (!_permissions.TryGetValue(route, out int permission))
                _permissions.Add(route, permission = game.FixF10OsPermission(route));
            var input = new SoftwareAdaptationTarget(target, route.MajorVersion, permission);
            var key = (plan.ProductLine.LanguageId, plan.ProductLine.EngineId, input,
                SoftwareProductLine.AllowsNoEngine((SoftwareCategory)plan.Genre), SoftwareProductLine.PermissionBlockKey(plan, input) != null);
            if (!_adaptations.TryGetValue(key, out double? work))
                _adaptations.Add(key, work = RivalToolAdaptationMonths(plan, input));
            return work;
        }
    }

    private PressureMarketKey RivalToolSystemMarket(string company) =>
        new(StudioOfficeRegion(PressureStudio(company)) ?? HomeRegion, MarketDeviceForm.Computer.ToString(), "system");

    private bool RivalToolSystemAllowed(string company, string system, int? major, PressureMarketKey market, SoftwareQuoteLookups lookups = null)
    {
        var product = lookups == null ? OsProjects.FindProduct(system) : lookups.Product(system);
        if (product != null) return B06OsLicenseAllowed(product, product.FindVersion(major), company, GameMonth, market, lookups);
        string owner = TechAvailability.GetSystemPublisher(system);
        if (owner == null || owner == company) return true;
        var rights = new PressureProduct(owner, PressureProductKind.System, system);
        return Pressure.B09GetEffects(rights, company, GameMonth, market, null, orderedRules: lookups?.Rules(rights, company)).CanLicense;
    }

    private AdaptationTarget RivalToolAdaptationTarget(string system, string language, int year) => new(system,
        LanguageResearch.Supplement.QueryLanguageSystem(language, system, year) == TechSupportStatus.Supported,
        false, Selected: true, IsMain: true);

    private static double? RivalToolAdaptationMonths(SoftwareProject plan, SoftwareAdaptationTarget input)
    {
        var quote = SoftwareProductLine.EstimateAdaptation(plan, new[] { input }, new AdaptationProjectSize(1, 1));
        return quote?.Targets.Any(result => result.IsMain && result.Included) == true ? quote.MainProjectMonths : null;
    }
}
