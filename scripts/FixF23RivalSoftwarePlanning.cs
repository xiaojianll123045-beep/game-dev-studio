using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record RivalSoftwareQuote(SoftwareProject Plan, decimal Work, decimal DeploymentCost, double NetValue);
#if DEBUG
    private static readonly bool SoftwareCandidateReference = Environment.GetEnvironmentVariable("ECO_SOFTWARE_CANDIDATE_REFERENCE") == "1";
    private static readonly bool SoftwareAdaptationOpt = Environment.GetEnvironmentVariable("ECO_SOFTWARE_ADAPTATION_OPT") == "1";
    internal static Action<FormattableString> SoftwareCandidateSample;
#endif

    private sealed class RivalResearchInstalledMarket(GameManager game, int month, bool shareSoftwareSetup = false)
    {
        private Dictionary<string, List<string>> _developerCompanies;
        internal List<string> DeveloperCompanies(string region)
        {
            if (!shareSoftwareSetup || region == null) return null;
            _developerCompanies ??= new(StringComparer.Ordinal);
            if (!_developerCompanies.TryGetValue(region, out var ids))
                _developerCompanies.Add(region, ids = game.DeveloperCompaniesInRegion(region));
            return ids;
        }

        private readonly Dictionary<string, SoftwareQuoteDevices> _regions = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Region, SoftwareSystemSupport Route), (double Active, long New)> _audiences = new();
        private readonly Dictionary<string, HashSet<SoftwareSystemSupport>> _installedRoutes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SoftwareSystemSupport[]> _routesByRegion = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SoftwareSystemSupport[]> _toolRoutesByRegion = new(StringComparer.Ordinal);
        private readonly Dictionary<ulong, SoftwareSystemSupport[]> _routesByReach = new();
        private SoftwareSystemSupport[] _toolRoutes;
        private string[] _technologyLanguages;
        private readonly Dictionary<string, (SoftwareSystemSupport Route, double Units)[]> _desktopsByReach = new(StringComparer.Ordinal);
        internal string[] TechnologyLanguages => _technologyLanguages ??= game.TechAvailability.AvailableLanguageIds
            .OrderByDescending(id => game.ReadLanguageFit(id, game.CalendarYearAt(month)).Score(SoftwareCategory.Media))
            .ThenBy(id => id, StringComparer.Ordinal).ToArray();

        internal (SoftwareSystemSupport Route, double Units)[] DesktopRoutes(string[] regions)
        {
            string reach = string.Join("/", regions);
            if (!_desktopsByReach.TryGetValue(reach, out var rows))
            {
                rows = game.TechAvailability.AvailableSystemIds.SelectMany(id => game.EcosystemDevelopmentRoutes(id, month))
                    .Where(route => MarketSystemForm(route.SystemId, MarketDeviceForm.Computer) == MarketDeviceForm.Computer)
                    .Select(route => (Route: route, Units: regions.Sum(region => Read(region, route).Active)))
                    .Where(row => row.Units > 0).ToArray();
                _desktopsByReach.Add(reach, rows);
            }
            return rows;
        }
        private SoftwareQuoteCatalog _software;
        internal SoftwareQuoteCatalog Software => shareSoftwareSetup && game.ReuseSoftwareQuoteSetup()
            ? _software ??= new(game, month) : null;

        private HashSet<SoftwareSystemSupport> InstalledRoutes(string region)
        {
            if (!_installedRoutes.TryGetValue(region, out var routes))
            {
                routes = Software.Routes.Where(route => Read(region, route).Active > 0).ToHashSet();
                _installedRoutes.Add(region, routes);
            }
            return routes;
        }

        internal SoftwareSystemSupport[] ReachableRoutes(bool specialist, string home, string[] regions)
        {
            if (specialist)
            {
                if (!_routesByRegion.TryGetValue(home, out var local))
                    _routesByRegion.Add(home, local = Software.Routes.Where(InstalledRoutes(home).Contains).ToArray());
                return local;
            }
            if (regions.Length == 0) return [];

            var marketRegions = RegionalMarket.Regions;
            // The normal open-channel lists are subsets of the same ordered region list.
            // Fall back to a direct union if a mod exposes more than 64 regions.
            if (marketRegions.Count > 64) return Build();
            ulong mask = 0;
            for (int i = 0; i < marketRegions.Count; i++)
                if (Array.IndexOf(regions, marketRegions[i]) >= 0) mask |= 1UL << i;
            if (!_routesByReach.TryGetValue(mask, out var reachable))
                _routesByReach.Add(mask, reachable = Build());
            return reachable;

            SoftwareSystemSupport[] Build()
            {
                var installed = new HashSet<SoftwareSystemSupport>();
                foreach (string region in regions) installed.UnionWith(InstalledRoutes(region));
                // Published versions can attract buyers through future hardware. Retain them
                // even without installs and check their forecast and authorization live below.
                return Software.Routes.Where(route => installed.Contains(route) || game.HasIndustryCampaign &&
                    Software.PublishedOs.ContainsKey(route.SystemId)).ToArray();
            }
        }

        internal IEnumerable<SoftwareSystemSupport> ToolRoutes(AIStudio studio, RivalToolPlanTiming timing)
        {
            if (Software == null || timing != null) return game.RivalToolRoutes(timing);
            if (game.IsSoftwareSpecialist(studio))
            {
                // This channel requires observed household demand and a compatible installed base.
                if (!game.DmFirmClosedObservation()) return [];
                string home = game.StudioOfficeRegion(studio) ?? game.HomeRegion;
                if (!_toolRoutesByRegion.TryGetValue(home, out var local))
                    _toolRoutesByRegion.Add(home, local = ReachableRoutes(true, home, []).Where(HasToolListing).ToArray());
                return local;
            }
            // Full operators retain the legacy one-visit floor even with zero installs.
            return _toolRoutes ??= Software.Routes.Where(HasToolListing).ToArray();
        }

        private bool HasToolListing(SoftwareSystemSupport route)
        {
            var history = TechHistoryCatalog.Current;
            var historical = history.FindSystem(route.SystemId);
            string sdkId = history.FindSystem(route.SystemId.ToUpperInvariant())?.Id ?? route.SystemId;
            return !HistoricalConsoleSdk(historical) && (Software.PublishedOs.ContainsKey(route.SystemId) ||
                Software.PublishedOs.ContainsKey(sdkId) || route.MajorVersion == 0 && history.FindSystem(sdkId) != null);
        }

        internal (double Active, long New) Read(string region, SoftwareSystemSupport route)
        {
            var key = (region, route);
            if (_audiences.TryGetValue(key, out var audience)) return audience;
            if (!_regions.TryGetValue(region, out var devices))
            {
#if DEBUG
                using var measurement = new RivalCloseMeasurement("SoftwareQuote.Setup.DeviceCohorts", month);
#endif
                var rows = game.B04RegionalSoftwareDevices(region, month, readMemory: false)
                    .Where(row => row.B04Active > 0 && row.B04System.SystemId != null)
                    .GroupBy(row => (row.B04System, row.B06HardwareId)).Select(group => group.First() with
                    { B04Active = group.Sum(row => row.B04Active), B04New = group.Sum(row => row.B04New) }).ToArray();
                devices = new SoftwareQuoteDevices(rows, Software?.PublishedOs);
                _regions.Add(region, devices);
            }
            double active = 0;
            long added = 0;
            foreach (var device in devices.PossibleMatches(route))
            {
                double reach = game.EcosystemDevelopmentReach(route, device, month);
                active += device.B04Active * reach;
                if (reach == 1) added += device.B04New;
            }
            audience = (active, added);
            _audiences.Add(key, audience);
            return audience;
        }
    }

    private RivalSoftwareQuote QuoteRivalSoftware(AIStudio studio, string companyId, int year, decimal cash,
        RivalResearchInstalledMarket installedMarket)
    {
#if DEBUG
        using var boundary = new SoftwareQuoteBoundary("Rival.Research.SoftwareQuote", GameMonth);
#endif
        return QuoteRivalSoftwareCore(studio, companyId, year, cash, installedMarket ?? new(this, GameMonth));
    }

    private RivalSoftwareQuote QuoteRivalSoftwareCore(AIStudio studio, string companyId, int year, decimal cash,
        RivalResearchInstalledMarket installedMarket)
    {
#if DEBUG
        using var measurement = new RivalCloseMeasurement("Rival.Research.SoftwareQuote", GameMonth);
        using var diagnostics = new SoftwareQuoteDiagnostics(companyId, GameMonth);
        var setupMeasurement = new RivalCloseMeasurement("SoftwareQuote.Setup", GameMonth);
        var catalogMeasurement = new RivalCloseMeasurement("SoftwareQuote.Setup.Catalog", GameMonth);
#endif
        var shared = installedMarket.Software;
        bool reuseCandidateInputs = ReuseSoftwareQuoteSetup();
        var categories = Enum.GetValues<SoftwareCategory>();
        var enabledModes = reuseCandidateInputs ? EligibleSoftwareModes(companyId, categories) : null;
        if (enabledModes != null)
        {
            categories = categories.Where(enabledModes.ContainsKey).ToArray();
            if (categories.Length == 0)
            {
#if DEBUG
                catalogMeasurement.Dispose();
                setupMeasurement.Dispose();
                diagnostics.Count("no_eligible_category");
                diagnostics.SkipRoutes();
                diagnostics.Sample($"winner|{companyId}|none");
#endif
                return null;
            }
        }
        var tech = new WizardTechnology(this, companyId, previewDeployment: true);
        var roster = RivalResearchRoster(studio, TalentMarketDomain.Software);
        decimal wage = roster.Length == 0 ? (decimal)RivalRegionalStartingPay(studio) : roster.Average(p => (decimal)p.Salary);
        decimal payroll = roster.Sum(p => (decimal)p.Salary);
        var catalog = shared?.Releases ?? SoftwareMarketCatalog().Select(item => item.Release).Where(r => !r.ProductLine.Retired).ToArray();
        var regions = RivalSoftwareRegions(studio);
        bool specialist = IsSoftwareSpecialist(studio);
        if (specialist && !DmFirmClosedObservation()) {
#if DEBUG
            catalogMeasurement.Dispose();
            setupMeasurement.Dispose();
            diagnostics.Count("observation_unavailable");
            diagnostics.Sample($"winner|{companyId}|none");
#endif
            return null;
        }
        var firmShelves = specialist ? shared?.Shelves() ?? DmFirmPublicShelves(GameMonth - 1) : null;
        var firmReports = specialist ? DmFirmDemandReports(RivalTechCompany(studio.Name), GameMonth - 1, GameMonth).ToArray() : null;
        string home = StudioOfficeRegion(studio) ?? HomeRegion;
#if DEBUG
        catalogMeasurement.Dispose();
        using var routeBoundary = new SoftwareQuoteBoundary("SoftwareQuote.Setup.Routes", GameMonth);
        var routeMeasurement = new RivalCloseMeasurement("SoftwareQuote.Setup.Routes", GameMonth);
#endif
        SoftwareSystemSupport[] routes;
#if DEBUG
        using (diagnostics.Measure("SoftwareQuote.Setup.RouteEnumeration"))
#endif
            routes = shared?.Routes ?? TechAvailability.AvailableSystemIds.OrderBy(id => id, StringComparer.Ordinal)
                .SelectMany(id => EcosystemDevelopmentRoutes(id, GameMonth)).ToArray();
        var lookups = shared == null ? null : new SoftwareQuoteLookups(this, shared);
        if (lookups != null)
        {
#if DEBUG
            using var audienceGateTiming = diagnostics.Measure("SoftwareQuote.Setup.AudiencePrefilter");
#endif
            var reachable = installedMarket.ReachableRoutes(specialist, home, regions);
            // Preserve published OS routes. Sample only the remaining long tail before expensive deployment previews.
            if (reachable.Length > 8 && DmExposureDecision.Pool is { } pick && !TechReferencePath
#if DEBUG
                && Environment.GetEnvironmentVariable("GDT_FULL_ROUTES") != "1"
#endif
                )
            {
                Span<int> indices = stackalloc int[8];
                int n = pick(Industry.Replay.DomainSeed($"software-routes/{GameMonth}/{companyId}"), reachable.Length + 1, reachable.Length, ref indices[0], indices.Length);
                if (n != indices.Length) throw new InvalidOperationException("Invalid route pool");
                var selected = new List<SoftwareSystemSupport>(n);
                for (int k=0;k<reachable.Length;++k)
                    if (indices.Contains(k) || shared.PublishedOs.ContainsKey(reachable[k].SystemId)) selected.Add(reachable[k]);
                reachable = selected.ToArray();
            }
            routes = specialist ? reachable : reachable.Where(support =>
            {
                var product = lookups.Product(support.SystemId);
                return product == null || !NoRivalSoftwareAudience(support, installedMarket, lookups, false, home, regions);
            }).ToArray();
        }
        var systems = routes.Select(support =>
            {
                ProductToolchainDeploymentQuote deployment;
                PlatformSdkQuote sdk = null;
#if DEBUG
                using (diagnostics.Measure("SoftwareQuote.Setup.DeploymentSdk"))
#endif
                    deployment = shared == null
                        ? B05PreviewSoftwareDeployment(companyId, support, payroll, cash, studio)
                        : PreviewRivalSoftwareDeployment(studio, companyId, support, payroll, cash, lookups, out sdk
#if DEBUG
                            , diagnostics
#endif
                        );
                (string region, double units)[] installs = [];
                if (deployment.CanDeploy)
                {
                    if (specialist)
                    {
#if DEBUG
                        using var installedTiming = diagnostics.Measure("SoftwareQuote.Setup.InstalledAudience");
#endif
                        installs = [(home, installedMarket.Read(home, support).Active)];
                    }
                    else installs = F05RivalSoftwareAudience(studio, companyId, support, regions, installedMarket, sdk, lookups
#if DEBUG
                        , diagnostics
#endif
                    );
                }
#if DEBUG
                if (sdk != null) diagnostics.Count("deployment_full_sdk_quote");
                if (!deployment.CanDeploy) diagnostics.Count("deployment/" + deployment.DisabledReasonKey);
                else if (!installs.Any(row => row.units > 0)) diagnostics.Count("no_installed_or_forecast_audience");
                else diagnostics.Count("reachable_route");
#endif
                return (support, deployment, installs);
            }).Where(s => s.deployment.CanDeploy && s.installs.Any(r => r.units > 0)).ToArray();
#if DEBUG
        routeBoundary.Dispose();
        routeMeasurement.Dispose();
        setupMeasurement.Dispose();
        if (SoftwareCandidateSample != null)
            foreach (var system in systems)
                foreach (var installed in system.installs)
                    diagnostics.Sample($"system|{companyId}|{system.support.SystemId}|{system.support.MajorVersion}|{system.deployment.Cost:G29}|{system.deployment.ReadyMonth}|{installed.region}|{installed.units:R}");
#endif
        if (systems.Length == 0) {
#if DEBUG
            diagnostics.Sample($"winner|{companyId}|none");
#endif
            return null;
        }

#if DEBUG
        using var candidateBoundary = new SoftwareQuoteBoundary("SoftwareQuote.Candidates", GameMonth);
        var candidatesMeasurement = new RivalCloseMeasurement("SoftwareQuote.Candidates", GameMonth);
#endif
        RivalSoftwareQuote best = null;
        var snapshots = new List<EcoChannelInput>();
        var pendingPlans = new List<(SoftwareProject Plan, decimal Work, decimal Switching, double Factor, int First)>();
        bool batched = !TechReferencePath;
#if DEBUG
        batched &= !MonthTiming.UseBaseline;
#endif
        string owner = MarketOwner(studio.Name);
        var ecosystem = systems.Select(row => row.support.SystemId).Distinct(StringComparer.Ordinal)
            .ToDictionary(id => id, id => PlatformNetworkDeveloperMultiplier(id, companyId), StringComparer.Ordinal);
        // A shelf award consults the individual work ID. In that case use the original per-candidate lookup.
        bool hasShelfAwards = _software.RegionalMarket.ShelfAwards.Any(award => award.Bid.Owner == owner &&
            award.Bid.Region == home && GameMonth >= award.Bid.Quarter && GameMonth < award.Bid.Quarter + 3);
        var channelQuotes = new Dictionary<(string Language, SoftwareSystemSupport System, int Platform, SoftwareMode Mode,
            SoftwareChannelChoice Choice), B03RivalSoftwareChannel>();
        var channelChoices = Enum.GetValues<SoftwareChannelChoice>();
        var names = new Dictionary<SoftwareCategory, string>();
        var demographics = new Dictionary<(SoftwareSystemSupport, SoftwareCategory, string), (double Buyers, int Competition)>();
        var firmMarkets = new Dictionary<(SoftwareSystemSupport, SoftwareCategory), DmFirmMarketSlice>();
        var developerMix = new Dictionary<(string Region, string System), (B04ToolLanguage Language, double Share)[]>();
        var directCategories = enabledModes == null ? categories : categories.Where(SoftwareProductLine.AllowsNoEngine).ToArray();
#if DEBUG
        if (directCategories.Length == 0) diagnostics.Count("no_category_for_direct_engine");
#endif
        var systemLicenses = reuseCandidateInputs ? new Dictionary<SoftwareSystemSupport, bool>() : null;
        var targetReaders = reuseCandidateInputs ? new Dictionary<(string EngineId, bool Direct),
            Func<string, SoftwareSystemSupport, AdaptationTarget>>() : null;
        var engineVersions = reuseCandidateInputs ? new Dictionary<(string EngineId, int Marker), string>() : null;
        var platformFees = reuseCandidateInputs ? new Dictionary<SoftwareSystemSupport, (int Platform, double Trust, double UnitFee)>() : null;
        var projectDays = reuseCandidateInputs ? new Dictionary<(int Platform, int Scope), double>() : null;
        int monthDays = _calendar.MonthLength(GameMonth);
        decimal wageCost = LanguageResearchNumbers.PersonMonthCost(wage);
        (B04ToolLanguage Language, double Share)[] DeveloperMix(string region, string system)
        {
            if (!developerMix.TryGetValue((region, system), out var mix))
                developerMix.Add((region, system), mix = B04DeveloperLanguages(region, system, year,
                    TechReferencePath ? null : installedMarket.DeveloperCompanies(region)));
            return mix;
        }

        foreach (string language in TechAvailability.AvailableLanguageIds.OrderBy(id => id, StringComparer.Ordinal))
        {
            var training = PreviewLanguageDeployment(companyId, language, cash);
            if (!training.CanDeploy && training.DisabledReasonKey != "newgame.tech.training")
            {
#if DEBUG
                diagnostics.Count("language/" + training.DisabledReasonKey);
#endif
                continue;
            }
            var fit = ReadLanguageFit(language, year);
            int? languageMajor = null;
            bool? languageAllowed = null;
            double delay = 1 / (1 + Math.Max(0, training.ReadyMonth - GameMonth) /
                (double)FixF23DecisionRules.Current.SoftwareSubscriptionMonths);
            // Historical engine catalog entries are the publicly available middleware. A proprietary engine needs its own signed license.
            var engines = tech.SoftwareEngines(language).Where(row => row.Enabled &&
                (row.Id == null || row.Id.StartsWith("history/", StringComparison.Ordinal)));
            foreach (var engine in engines.Where(row => row.Id != null || directCategories.Length > 0))
            foreach (var system in systems)
            {
                var support = system.support;
                string id = support.SystemId;
                bool allowed;
                if (!reuseCandidateInputs) allowed = B06SoftwareCanUse(companyId, id, language, support.MajorVersion);
                else
                {
                    bool systemAllowed = false;
                    if (TechAvailability.IsSystemAvailable(id) && TechAvailability.IsLanguageAvailable(language) &&
                        !systemLicenses.TryGetValue(support, out systemAllowed))
                    {
#if DEBUG
                        using var timing = diagnostics.Measure("SoftwareQuote.Candidates.SystemLicense");
#endif
                        systemAllowed = CandidateSystemLicense(companyId, support, lookups);
                        systemLicenses.Add(support, systemAllowed);
                    }
                    if (systemAllowed && !languageAllowed.HasValue)
#if DEBUG
                        using (diagnostics.Measure("SoftwareQuote.Candidates.LanguageLicense"))
#endif
                            languageAllowed = F11LanguageAllowed(companyId, language);
                    allowed = systemAllowed && languageAllowed == true;
                }
                if (!allowed)
                {
#if DEBUG
                    diagnostics.Count("system_or_language_denied");
#endif
                    continue;
                }
                AdaptationTarget route;
                if (!reuseCandidateInputs) route = tech.EcosystemSoftwareTarget(language, engine.Id, support);
                else
                {
                    var readerKey = (engine.Id, engine.Id == null);
                    if (!targetReaders.TryGetValue(readerKey, out var readTarget))
                    {
#if DEBUG
                        using var timing = diagnostics.Measure("SoftwareQuote.Candidates.MatrixBuild");
#endif
                        readTarget = tech.BuildSoftwareTargetReader(engine.Id);
                        targetReaders.Add(readerKey, readTarget);
                    }
#if DEBUG
                    using (diagnostics.Measure("SoftwareQuote.Candidates.MatrixRead"))
#endif
                        route = readTarget(language, support);
                }
                bool selectable;
#if DEBUG
                using (diagnostics.Measure("SoftwareQuote.Candidates.Classify"))
#endif
                    selectable = ProjectAdaptationRules.Classify(language, engine.Id, route).CanSelect;
                if (!selectable)
                {
#if DEBUG
                    diagnostics.Count("technical_route");
#endif
                    continue;
                }
                if (!reuseCandidateInputs || !platformFees.TryGetValue(support, out var platformData))
                {
                    int routePlatform = tech.PlatformFor(id) switch { Platform.Mobile => 1, Platform.Console => 3, _ => 0 };
                    if (!EraSoftwarePlatform(routePlatform))
                    {
#if DEBUG
                        diagnostics.Count("platform_era");
#endif
                        continue;
                    }
                    var product = OsProjects.FindProduct(id);
                    double routeTrust = product == null ? 0 : DipPair(studio.Name, RivalSoftwarePublisherName(product.CompanyId))?.Trust ?? 0;
                    platformData = (routePlatform, routeTrust, EcosystemOsAcquisitionPrice(product, support.MajorVersion));
                    if (platformFees != null) platformFees[support] = platformData;
                }
                var (platform, trust, unitFee) = platformData;
                decimal switching = training.Cost + system.deployment.Cost;
#if DEBUG
                // These slots belong to this language, engine and concrete target in this quote.
                (SoftwareAdaptationTarget Target, double? Months)? permittedAdaptation = null, blockedAdaptation = null;
#endif
                foreach (var category in engine.Id == null ? directCategories : categories)
                {
                    double timingFactor = (1 + fit.Score(category) / 100) * delay;
                    if ((!reuseCandidateInputs && !SoftwareCategoryReady(category)) ||
                        engine.Id == null && !SoftwareProductLine.AllowsNoEngine(category))
                    {
#if DEBUG
                        diagnostics.Count("category_or_direct_engine");
#endif
                        continue;
                    }
                    bool sameLine = enabledModes == null && _rivalProductResearch.SoftwareLibrary.Any(r =>
                        r.CompanyId == companyId && !r.Release.ProductLine.Retired && r.Release.Plan.Genre == (int)category);
                    if (sameLine)
                    {
#if DEBUG
                        diagnostics.Count("existing_category");
#endif
                        continue;
                    }
                    DmFirmMarketSlice firmMarket = null;
                    if (specialist)
                    {
                        if (!firmMarkets.TryGetValue((support, category), out firmMarket))
                            firmMarkets[(support, category)] = firmMarket = DmFirmObserve(home, support, category, installedMarket, firmShelves, firmReports,
                                publicComparables: shared?.Comparables(home, support, category));
                        if (!firmMarket.HasSpend)
                        {
#if DEBUG
                            diagnostics.Count("specialist_no_spend");
#endif
                            continue;
                        }
                    }
                    var audienceKey = (support, category, category == SoftwareCategory.DeveloperTools ? language : null);
                    (double Buyers, int Competition) demand = default;
                    if (!specialist && (!demographics.TryGetValue(audienceKey, out demand) || TechReferencePath))
                    {
                        double potential = system.installs.Sum(x => x.units * B04SoftwareAdoption(category, x.region, GameMonth, 50) *
                        (category == SoftwareCategory.Communications ? FixF10ConnectedShare(x.region, GameMonth) : 1) *
                        (category != SoftwareCategory.DeveloperTools ? 1 : DeveloperMix(x.region, id)
                            .Where(group => group.Language == new B04ToolLanguage(language, F11CompanyMajor(companyId, language))).Sum(group => group.Share)));
                        int rivals = shared?.Competitors(support, category) ??
                            catalog.Count(r => r.Plan.Genre == (int)category && SoftwareCanRunOn(r, support));
                        demographics[audienceKey] = demand = (potential, rivals);
                    }
                    var (buyers, competitors) = demand;
                    buyers *= ecosystem[id];
                    // All variants in this route/category share the same adaptation inputs. Estimate only
                    // after the first valid plan, before any channel preview can evaluate its work ID.
                    bool estimated = false;
                    bool? validPlan = null;
                    double? adaptationMonths = null;
                    SoftwareProject scratch = null;
                    foreach (var mode in enabledModes == null ? RivalSoftwareModes(category).Where(EraSoftwareMode) : enabledModes[category])
                    for (int scope = 0; scope <= 2; scope++)
                    {
                        var plan = scratch ??= new SoftwareProject
                        {
                            Genre = (int)category, Year = year, Platform = platform,
                            ProductLine = new SoftwareLinePlan { LanguageId = language, EngineId = engine.Id,
                                Tool = category == SoftwareCategory.DeveloperTools ? SoftwareTool.BuildTool : SoftwareTool.None,
                                Targets = new() { support } }
                        };
                        // Each candidate starts without an ID. Let the same channel preview allocate it
                        // on first use, even for a losing candidate, to preserve the replay stream.
                        plan.DesktopId = null;
                        if (!names.TryGetValue(category, out string title) || TechReferencePath)
                            names[category] = title = GameTitles.LimitName(RivalProductName(studio, Loc.Tr(SoftwareProductLine.CategoryKey(category))));
                        plan.Name = title;
                        plan.Mode = mode;
                        plan.Scope = scope;
                        plan.Features = (1 << scope) - 1;
                        var line = plan.ProductLine;
                        line.F11LanguageMajor = reuseCandidateInputs ? (languageMajor ??= F11CompanyMajor(companyId, language)) : F11CompanyMajor(companyId, language);
                        line.RequiredSystemPermission = category == SoftwareCategory.SystemTools ? FixF10SoftwareBalance.Current.DefaultSystemPermission : 0;
                        var engineKey = (engine.Id, 0); // The tuple also admits the no-engine null ID.
                        if (!reuseCandidateInputs || !engineVersions.TryGetValue(engineKey, out string engineVersion))
                        {
                            engineVersion = tech.SoftwareEngineVersion(engine.Id);
                            if (engineVersions != null) engineVersions[engineKey] = engineVersion;
                        }
                        line.EngineVersionId = engineVersion;
                        line.MainProjectWorkMultiplier = 1;
                        line.ChannelChoice = SoftwareChannelChoice.Automatic;
                        // The validator reads the fixed route/category fields and default prices.
                        if (!reuseCandidateInputs || validPlan == null) validPlan = SoftwareProductLine.ValidatePlan(plan, year) == null;
                        if (validPlan == false)
                        {
#if DEBUG
                            diagnostics.Count("invalid_plan");
#endif
                            continue;
                        }
                        if (!estimated)
                        {
                            var target = new SoftwareAdaptationTarget(route with { Selected = true, IsMain = true },
                                support.MajorVersion, FixF10OsPermission(support));
#if DEBUG
                            if (SoftwareAdaptationOpt && reuseCandidateInputs)
                            {
                                bool permitted = SoftwareProductLine.PermissionBlockKey(plan, target) == null;
                                ref var cached = ref (permitted ? ref permittedAdaptation : ref blockedAdaptation);
                                if (cached is not { } prior || !Equals(prior.Target, target))
                                    cached = (target, EstimateRivalMainAdaptation(plan, target));
                                adaptationMonths = cached.Value.Months;
                            }
                            else
#endif
                                adaptationMonths = EstimateRivalMainAdaptation(plan, target);
                            estimated = true;
                        }
                        if (adaptationMonths is not double mainMonths)
                        {
#if DEBUG
                            diagnostics.Count("adaptation_unavailable");
#endif
                            continue;
                        }
                        plan.ProductLine.MainProjectWorkMultiplier = mainMonths;
                        var costKey = (platform, scope);
                        if (!reuseCandidateInputs || !projectDays.TryGetValue(costKey, out double baseDays))
                        {
                            // Scope determines Features. All quote plans use the same Effort and Ai defaults.
                            baseDays = Enumerable.Range(0, 3).Average(stage => SoftwareProductLine.BaseProjectDays(plan, stage));
                            if (projectDays != null) projectDays[costKey] = baseDays;
                        }
                        decimal work = (decimal)(baseDays / (reuseCandidateInputs ? monthDays : _calendar.MonthLength(GameMonth)) * mainMonths);
                        decimal budget = work * (reuseCandidateInputs ? wageCost : LanguageResearchNumbers.PersonMonthCost(wage)) + switching;
#if DEBUG
                        if (SoftwareCandidateSample != null)
                            diagnostics.Sample($"candidate|{companyId}|{language}|{engine.Id}|{engineVersion}|{id}|{support.MajorVersion}|{category}|{mode}|{scope}|{buyers:R}|{competitors}|{trust:R}|{unitFee:R}|{work:G29}|{switching:G29}|{budget:G29}|{cash:G29}");
#endif
                        if (budget > cash)
                        {
#if DEBUG
                            diagnostics.Count("budget");
#endif
                            continue;
                        }
                        if (specialist)
                        {
                            double firmValue = DmFirmChooseChannels(studio, plan, support, year, firmMarket, home, budget, cash, mode);
#if DEBUG
                            if (SoftwareCandidateSample != null)
                                diagnostics.Sample($"specialist|{plan.Mode}|{plan.Price}|{plan.MonthlyPrice}|{plan.ProductLine.ChannelChoice}|{firmValue:R}");
#endif
                            if (firmValue > 0 && (best == null || firmValue > best.NetValue))
                            {
                                best = new(plan, work, switching, firmValue);
                                scratch = null;
                            }
                            continue;
                        }
                        double net = double.NegativeInfinity;
                        int firstChannel = snapshots.Count;
                        EcoChannelInput? basis = null;
                        foreach (var choice in channelChoices)
                        {
                            double value;
#if DEBUG
                            if (MonthTiming.UseBaseline)
                                value = B03RivalSoftwareNetValue(studio, plan, support, year, choice, buyers, competitors, trust, unitFee, budget, cash);
                            else
#endif
                            {
                                var key = (language, support, platform, mode, choice);
                                B03RivalSoftwareChannel quote;
                                if (hasShelfAwards) quote = B03QuoteRivalSoftwareChannel(studio, plan, support, year, choice, owner, home);
                                else if (!channelQuotes.TryGetValue(key, out quote))
                                {
                                    quote = B03QuoteRivalSoftwareChannel(studio, plan, support, year, choice, owner, home);
                                    channelQuotes.Add(key, quote);
                                }
                                else if (quote.ReadsWorkId) _ = plan.DesktopId;
#if DEBUG
                                if (SoftwareCandidateSample != null)
                                    diagnostics.Sample($"quote|{choice}|{quote.Cost}|{quote.Reach:R}|{quote.FirstShare:R}|{quote.RenewalShare:R}");
#endif
                                if (batched)
                                {
                                    if (quote.Reach <= 0 || budget + quote.Cost > cash) snapshots.Add(default);
                                    else
                                    {
                                        basis ??= EcoChannelBasis(plan, buyers, competitors, trust, unitFee);
                                        snapshots.Add(basis.Value with { Reach = quote.Reach, First = quote.FirstShare,
                                            Renewal = quote.RenewalShare, Cost = (double)(budget + quote.Cost) });
                                    }
                                    continue;
                                }
                                value = quote.Value(plan, buyers, competitors, trust, unitFee, budget, cash);
                            }
                            if (value <= net) continue;
                            net = value;
                            plan.ProductLine.ChannelChoice = choice;
                        }
                        if (batched)
                        {
                            pendingPlans.Add((plan, work, switching, timingFactor, firstChannel));
                            scratch = null;
                            continue;
                        }
                        net *= timingFactor;
                        if (net > 0 && (best == null || net > best.NetValue))
                        {
                            best = new(plan, work, switching, net);
                            scratch = null; // The winning plan and its mutable collections must not be reused.
                        }
                    }
                }
            }
        }
#if DEBUG
        candidateBoundary.Dispose();
        candidatesMeasurement.Dispose();
#endif
        if (snapshots.Count > 0)
        {
            double[] values;
#if DEBUG
            using (new SoftwareQuoteBoundary("SoftwareQuote.Batch", GameMonth))
            using (new RivalCloseMeasurement("SoftwareQuote.Batch", GameMonth))
#endif
            values = EcoMonthBatch.Map("research.software", snapshots.ToArray(), static input => input.Value());
#if DEBUG
            using var selectionBoundary = new SoftwareQuoteBoundary("SoftwareQuote.Selection", GameMonth);
            using var selectionMeasurement = new RivalCloseMeasurement("SoftwareQuote.Selection", GameMonth);
#endif
            foreach (var row in pendingPlans)
            {
                double value = double.NegativeInfinity;
                for (int i = 0; i < channelChoices.Length; i++)
                {
                    double current = values[row.First + i];
                    if (current <= value) continue;
                    value = current;
                    row.Plan.ProductLine.ChannelChoice = channelChoices[i];
                }
                value *= row.Factor;
                if (value > 0 && (best == null || value > best.NetValue)) best = new(row.Plan, row.Work, row.Switching, value);
            }
        }
#if DEBUG
        if (best == null)
            diagnostics.Sample($"winner|{companyId}|none");
        else
            diagnostics.Sample($"winner|{companyId}|{best.Plan.ProductLine.LanguageId}|{best.Plan.ProductLine.EngineId}|{best.Plan.ProductLine.Targets[0].SystemId}|{best.Plan.ProductLine.Targets[0].MajorVersion}|{best.Plan.Genre}|{best.Plan.Mode}|{best.Plan.Scope}|{best.Plan.ProductLine.ChannelChoice}|{best.Work:G29}|{best.DeploymentCost:G29}|{best.NetValue:R}|{best.Plan.Price}|{best.Plan.MonthlyPrice}");
#endif
        if (best == null) return null;
        var selectedLine = best.Plan.ProductLine;
        var primary = selectedLine.Targets[0];
        selectedLine.Targets[0] = primary with { DevelopmentLanguageId = selectedLine.LanguageId, DevelopmentLanguageMajor = selectedLine.F11LanguageMajor };
        // Custom tooling relies on client language/version and specialist intelligence is local.
        if (specialist || (SoftwareCategory)best.Plan.Genre is SoftwareCategory.SystemTools or SoftwareCategory.DeveloperTools) return best;
        return ExpandRivalSoftwareCoverage(studio, companyId, year, cash, wageCost, roster.Length, best, tech,
            systems, installedMarket.TechnologyLanguages, ecosystem);
    }

    private Dictionary<SoftwareCategory, SoftwareMode[]> EligibleSoftwareModes(string companyId, SoftwareCategory[] categories)
    {
        var existing = _rivalProductResearch.SoftwareLibrary.Where(row => row.CompanyId == companyId && !row.Release.ProductLine.Retired)
            .Select(row => row.Release.Plan.Genre).ToHashSet();
        var eligible = new Dictionary<SoftwareCategory, SoftwareMode[]>();
        foreach (var category in categories)
        {
            if (!SoftwareCategoryReady(category) || existing.Contains((int)category)) continue;
            var modes = RivalSoftwareModes(category).Where(EraSoftwareMode).ToArray();
            if (modes.Length > 0) eligible.Add(category, modes);
        }
        return eligible;
    }

    private static double? EstimateRivalMainAdaptation(SoftwareProject plan, SoftwareAdaptationTarget target)
    {
        var estimate = SoftwareProductLine.EstimateAdaptation(plan, new[] { target }, new AdaptationProjectSize(1, 1));
        return estimate?.Targets.Any(result => result.IsMain && result.Included) == true ? estimate.MainProjectMonths : null;
    }

    private bool CandidateSystemLicense(string company, SoftwareSystemSupport route, SoftwareQuoteLookups lookups)
    {
        var product = lookups == null ? OsProjects.FindProduct(route.SystemId) : lookups.Product(route.SystemId);
        if (lookups == null)
            return product == null
                ? RivalResearchLicenseAllowed(TechAvailability.GetSystemPublisher(route.SystemId), PressureProductKind.System, route.SystemId, company)
                : B06OsLicenseAllowed(product, product.FindVersion(route.MajorVersion), company, GameMonth,
                    new(StudioOfficeRegion(PressureStudio(company)) ?? HomeRegion, MarketDeviceForm.Computer.ToString(), "system"));
        if (product != null)
            return B06OsLicenseAllowed(product, product.FindVersion(route.MajorVersion), company, GameMonth,
                lookups.HistoricalSystemMarket(company), lookups);
        string publisher = TechAvailability.GetSystemPublisher(route.SystemId);
        if (publisher == null || publisher == company) return true;
        var rights = new PressureProduct(publisher, PressureProductKind.System, route.SystemId);
        return Pressure.B09GetEffects(rights, company, GameMonth, lookups.HistoricalSystemMarket(company), null,
            orderedRules: lookups.Rules(rights, company)).CanLicense;
    }

    private string[] RivalSoftwareRegions(AIStudio studio)
    {
        string home = StudioOfficeRegion(studio) ?? HomeRegion;
        string owner = B04SoftwareChannelOwner(studio);
        return RegionalMarket.Regions.Where(region => MarketChannelOpen(owner, MarketChannelKind.Software, region, GameMonth, home)).ToArray();
    }

    private ProductToolchainDeploymentQuote PreviewRivalSoftwareDeployment(AIStudio studio, string companyId,
        SoftwareSystemSupport route, decimal payroll, decimal cash, SoftwareQuoteLookups lookups, out PlatformSdkQuote sdk
#if DEBUG
        , SoftwareQuoteDiagnostics diagnostics
#endif
        )
    {
        sdk = null;
        var deployment = PreviewVersionedSystemDeployment(companyId, route.SystemId, payroll, cash, route.MajorVersion, lookups
#if DEBUG
            , diagnostics
#endif
        );
        if (!deployment.CanDeploy || !lookups.NeedsSdk(route.SystemId)) return deployment;
        bool hasSdk;
#if DEBUG
        using (diagnostics.Measure("SoftwareQuote.Setup.SdkAccess"))
#endif
            hasSdk = HasPlatformSdk(companyId, SystemSdkTarget(route.SystemId, route.MajorVersion, lookups), lookups);
        if (hasSdk) return deployment;
#if DEBUG
        using (diagnostics.Measure("SoftwareQuote.Setup.SdkFullQuote"))
#endif
            sdk = SoftwareSdkQuote(companyId, route, studio, lookups);
        decimal total = deployment.Cost + sdk.Due;
        return deployment with { Cost = total, DisabledReasonKey = !sdk.CanBuy ? SdkRequired :
            total > cash ? "ui.insufficient_funds" : null };
    }

    private bool NoRivalSoftwareAudience(SoftwareSystemSupport route, RivalResearchInstalledMarket installedMarket,
        SoftwareQuoteLookups lookups, bool specialist, string home, string[] regions)
    {
        if (specialist) return !(installedMarket.Read(home, route).Active > 0);
        if (regions.Length > 0 && HasIndustryCampaign && F05ForecastVersion(lookups.Product(route.SystemId), route) != null) return false;
        return !regions.Any(region => installedMarket.Read(region, route).Active > 0);
    }

    private OsVersion F05ForecastVersion(OsProduct system, SoftwareSystemSupport route) =>
        system?.FindVersion(route.MajorVersion) is { SupportEndedMonth: null } version && version.ReleasedMonth <= GameMonth
            ? version : null;

    private (string region, double units)[] F05RivalSoftwareAudience(AIStudio studio, string companyId,
        SoftwareSystemSupport route, string[] regions, RivalResearchInstalledMarket installedMarket = null,
        PlatformSdkQuote sdk = null, SoftwareQuoteLookups lookups = null
#if DEBUG
        , SoftwareQuoteDiagnostics diagnostics = null
#endif
        )
    {
        installedMarket ??= new RivalResearchInstalledMarket(this, GameMonth);
        (string region, double units)[] installs;
#if DEBUG
        using (diagnostics?.Measure("SoftwareQuote.Setup.InstalledAudience") ?? default)
#endif
            installs = regions.Select(region => (region, units: installedMarket.Read(region, route).Active)).ToArray();
        var system = lookups == null ? OsProjects.FindProduct(route.SystemId) : lookups.Product(route.SystemId);
        if (F05ForecastVersion(system, route) is not { } version ||
            installs.Sum(row => row.units) >= F05PlatformEconomics.HardwareThreshold(0) * RegionalMarket.Regions.Count) return installs;
        double trust = DipPair(studio.Name, RivalSoftwarePublisherName(system.CompanyId))?.Trust ?? 0;
        if (trust < -.5) return installs;
        if (sdk == null)
        {
#if DEBUG
            using var sdkTiming = diagnostics?.Measure("SoftwareQuote.Setup.DeploymentSdk") ?? default;
            using var sdkQuoteTiming = diagnostics?.Measure("SoftwareQuote.Setup.SdkFullQuote") ?? default;
            diagnostics?.Count("forecast_sdk_quote");
#endif
            sdk = SoftwareSdkQuote(companyId, route, studio, lookups);
        }
#if DEBUG
        else diagnostics?.Count("forecast_sdk_reused");
#endif
        if (!sdk.HasAccess && !sdk.CanBuy) return installs;
        bool sponsored = F05PaidSoftwareLaunchPort(system, route.MajorVersion, companyId);
        long standardFee = Math.Max(1, FixF01SdkBalance.Settings.OperatingSystem.Total);
        if (sdk.Due > standardFee && !sponsored && !system.OfferFor(version).OpenSource) return installs;
        Dictionary<string, double> forecast;
#if DEBUG
        diagnostics?.Count("launch_forecast_built");
        using (diagnostics?.Measure("SoftwareQuote.Setup.LaunchForecast") ?? default)
#endif
            forecast = F05SoftwareLaunchAudience(system, route.MajorVersion);
        if (forecast.Count == 0) return installs;
        // Forecast only buyers the vendor can reach. Only the signed vendor earns a subsidy.
        double confidence = (studio.Strategy == AIStrategy.NicheHunter ? .85 : .60) * (.75 + .25 * trust);
        if (sponsored) confidence = Math.Min(1, confidence + .15);
        return installs.Select(row => (row.region, row.units + forecast.GetValueOrDefault(row.region) * confidence)).ToArray();
    }

    private double RivalSoftwareRouteValue(AIStudio studio, SoftwareRelease release, string system, int major, int year,
        SoftwareRelease[] catalog, decimal budget)
    {
        var plan = release.Plan;
        var os = OsProjects.FindProduct(system);
        double trust = os == null ? 0 : DipPair(studio.Name, RivalSoftwarePublisherName(os.CompanyId))?.Trust ?? 0;
        var route = new SoftwareSystemSupport(system, major);
        var category = (SoftwareCategory)plan.Genre;
        if (IsSoftwareSpecialist(studio))
        {
            if (!DmFirmClosedObservation()) return double.NegativeInfinity;
            var installed = new RivalResearchInstalledMarket(this, GameMonth);
            var shelves = DmFirmPublicShelves(GameMonth - 1);
            var reports = DmFirmDemandReports(RivalTechCompany(studio.Name), GameMonth - 1, GameMonth).ToArray();
            string home = StudioOfficeRegion(studio) ?? HomeRegion;
            var evidence = DmFirmObserve(home, route, category, installed, shelves, reports, release, MarketOwner(studio.Name));
            return DmFirmChannelValue(studio, plan, route, year, plan.ProductLine.ChannelChoice, evidence, home,
                budget, RivalResearchAvailableCash(studio), release);
        }
        double buyers = F05RivalSoftwareAudience(studio, RivalTechCompany(studio.Name), route, RivalSoftwareRegions(studio))
            .Sum(row => row.units * B04SoftwareAdoption(category, row.region, GameMonth, 50) *
                (category == SoftwareCategory.Communications ? FixF10ConnectedShare(row.region, GameMonth) : 1));
        int competitors = catalog.Count(r => r.Plan.Genre == plan.Genre && SoftwareCanRunOn(r, route));
        return B03RivalSoftwareNetValue(studio, plan, new(system, major), year, plan.ProductLine.ChannelChoice,
            buyers, competitors, trust, EcosystemOsAcquisitionPrice(os, major), budget, RivalResearchAvailableCash(studio), release);
    }

    private string RivalSoftwarePublisherName(string companyId) => companyId == ProductResearchCompany ? RivalPlayer :
        F05SoftwareSponsor(companyId)?.Name;

    private static IEnumerable<SoftwareMode> RivalSoftwareModes(SoftwareCategory category)
    {
        yield return SoftwareMode.Buyout;
        yield return SoftwareMode.Free;
        yield return SoftwareMode.Ads;
        yield return SoftwareMode.Purchases;
        yield return SoftwareMode.Combined;
        if (category is SoftwareCategory.Office or SoftwareCategory.BusinessManagement or SoftwareCategory.Communications or SoftwareCategory.Media)
            yield return SoftwareMode.Subscription;
    }

    private bool PrepareRivalSoftware(AIStudio studio, string companyId, SoftwareProject plan)
    {
        var line = plan.ProductLine;
        var read = new WizardTechnology(this, companyId, previewDeployment: true).BuildSoftwareTargetReader(line.EngineId);
        decimal payroll = SoftwareTrainingPayroll(studio);
        decimal cash = RivalResearchAvailableCash(studio);
        var pending = new List<(SoftwareSystemSupport Route, ProductToolchainDeploymentQuote Deployment, PlatformSdkQuote Sdk)>();
        decimal total = 0;
        foreach (var route in line.Targets)
        {
            string language = SoftwareProductLine.DevelopmentLanguage(line, route);
            string system = route.SystemId;
            if (!B06SoftwareCanUse(companyId, system, language, route.MajorVersion) ||
                !ProjectAdaptationRules.Classify(language, line.EngineId, read(language, route)).CanSelect ||
                FixF10OsPermission(route) < line.RequiredSystemPermission) return false;
            if (!F11LanguageEntitled(companyId, language))
            {
                if (line.Targets.Count == 1 && PreviewLanguageDeployment(companyId, language, cash).CanDeploy) F11Deploy(companyId, language);
                return false;
            }
            if (route.DevelopmentLanguageId != null && SoftwareProductLine.DevelopmentLanguageMajor(line, route) != F11CompanyMajor(companyId, language)) return false;
            if (!B05PreviewSoftwareDeployment(companyId, route, payroll, cash, studio).CanDeploy) return false;
            var deployment = PreviewVersionedSystemDeployment(companyId, system, payroll, cash, route.MajorVersion);
            var sdk = HasSoftwarePlatformSdk(companyId, route) ? null : SoftwareSdkQuote(companyId, route, studio);
            if (!deployment.CanDeploy || sdk != null && !sdk.HasAccess && !sdk.CanBuy) return false;
            total += deployment.Cost + (sdk?.Due ?? 0);
            pending.Add((route, deployment, sdk));
        }
        if (total > cash) return false;
        foreach (var (route, deployment, sdk) in pending)
        {
            if (sdk != null && !sdk.HasAccess && !TryBuyPlatformSdk(sdk, studio)) return false;
            if (!DeploySoftwareSystem(companyId, route.SystemId, deployment, fee => TrySpendRivalResearch(studio, fee, "system-deployment/" + route.SystemId))) return false;
        }
        return pending.Count != 0;
    }
}
