using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record GameRegionalAdPlan(int Month, double Budget, GameAdAudience Audience = GameAdAudience.Automatic);
internal sealed record GameRegionOrder(string Region, Platform Platform, double Units, double Price)
{
    internal ConsumerAward ConsumerAwardSource { get; init; }
    internal string DmOfferKey { get; init; }
    public double Gross { get; init; } = Units * Price;
    public string ImportSource { get; init; }
    public double ImportPrice { get; init; }
    public double Imported { get; init; }
    public string Variant { get; init; }
    internal string B01System { get; init; }
    public int B01SystemMajor { get; init; }
    public string B01Hardware { get; init; }
}
internal sealed record GameRegionTrade(string Region, Platform Platform, int Units, double Gross, double Pirated, double StoreNet, string ImportSource = null, double Imported = 0)
{
    public double SettledGross { get; init; }
    public decimal RetailTax { get; init; }
    public decimal PlatformRemittance { get; init; }
    public string B02ModelId { get; init; }
}

public partial class GameManager
{
    partial void ReadGameRegionAccess(string owner, string region, int month, ref bool open);

    internal bool GameRegionAccess(string owner, string region, int month)
    {
        bool open = true; // Existing publishing paths without a regional contract retain access.
        ReadGameRegionAccess(owner, region, month, ref open);
        return open;
    }

    internal double GameRegionEconomy(string region) => HasIndustryCampaign ? EconomyDemand(region) : 1;

    internal string GameSellerEconomy(string owner) => F02ChannelStudio(owner) is { } studio
        ? EconomicRegionCatalog.DefaultEconomy(F02StudioHome(studio)) : HomeEconomy;

    // Cross-region sales require the product language to be understood locally or
    // adapted by an existing F04/F17 service, a saved translation owner, or staff
    // with the destination language. Missing language metadata keeps legacy saves.
    internal bool CanAdapt(GameProject game, string owner, string region, int month)
    {
        if (!HasIndustryCampaign || game == null) return true;
        // Game offers carry F02 publisher IDs, not market-lifecycle owner IDs.
        string home = F02ChannelStudio(owner) is { } studio ? F02StudioHome(studio) : HomeRegion;
        if (string.Equals(home, region, StringComparison.Ordinal)) return true;
        var targets = GameLocalizationLanguages(region);
        string original = GameLocalizationLanguages(home).FirstOrDefault();
        return (original != null && targets.Contains(original, StringComparer.Ordinal)) || EcoHasDeliveredLanguage(game, region);
    }

    internal string GameRegionRivalOwner(string name) => HasIndustryCampaign && RivalStudio(name) is { } studio
        ? F02Rival(studio) : "rival/" + name;

    internal string ConsumerCompany(string studioName)
    {
        if (studioName == null) return PlayerGamePayee;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        string controller = studioName;
        while (visited.Add(controller))
        {
            if (controller == RivalPlayer || RivalStudio(controller) is { } studio && ControlsCorporateStudio(studio))
                return PlayerGamePayee;
            if (FindRivalFirm(controller)?.Parent is not { Length: > 0 } parent) return controller;
            controller = parent;
        }
        return studioName;
    }
}

public partial class GameDevManager
{
    // Numeric v1 §5.1. Console/mobile use the same cohort mix normalized by the sum of the PC player ratios.
    private static readonly (MarketBuyer Buyer, double Ratio)[] GameBuyerMix =
        [(MarketBuyer.CorePlayer, .06), (MarketBuyer.CasualPlayer, .14), (MarketBuyer.NarrativePlayer, .05), (MarketBuyer.SocialPlayer, .04)];
    private const double TotalGameBuyerRatio = .29;
    private sealed record RegionalTitle(GameProject Game, GameSalesAccount Account, string Id, string Owner,
        IndustryPlatformTarget Target, int Age, double ReachFactor, string Company = null, bool Exclusive = false, bool BoundToModel = false);

    private List<RegionalTitle> ReadRegionalGameShelf(GameProject current, GameSalesAccount account, int age, int month,
        double currentExposure, StudioGameSeller seller, OfficeFirm office, bool genericStudioMarket)
    {
        var shelf = new List<RegionalTitle>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(GameProject game, GameSalesAccount book, int listingAge, string owner, IndustryPlatformTarget target, bool quoted)
        {
            if (book == null || game.Genre != current.Genre || listingAge < 0 || !quoted && listingAge >= game.SalesLifetimeMonths) return;
            string id = game.DesktopId;
            if (string.IsNullOrEmpty(id) || !seen.Add(id)) return;
            double factor = quoted ? currentExposure : book.EventDemand * GameManager.GameSalesExposure(game);
            shelf.Add(new(game, book, id, owner, target, listingAge, factor));
        }

        string currentOwner = office?.Id ?? (seller == null ? "0" : _gm.GameRegionRivalOwner(seller.Owner.Name));
        Add(current, account, age, currentOwner, genericStudioMarket ? null : current.PlatformTarget ?? seller?.Game.MarketSales?.Target, true);
        foreach (var game in CompletedProjects)
        {
            if (!game.IsReleased || !IsMarketEdition(game) || _gm.ListedMonth(game) is not int first) continue;
            Add(game, game.Market, month - first, "0", game.PlatformTarget, false);
        }
        if (_gm.GetNodeOrNull<CompetitorAI>("CompetitorAI") is { } ai)
            foreach (var studio in ai.OperatingStudios)
                foreach (var game in studio.Releases)
                {
                    int listingAge = month - game.ReleaseMonth;
                    if (game.MarketSales?.Account == null || game.MarketSales.AwaitingMarketOpen || game.Genre != current.Genre || listingAge < 0 ||
                        listingAge >= game.MarketSales.Lifetime) continue;
                    var rival = new StudioGameSeller(_gm, ai, studio, game).Product();
                    Add(rival, rival.Market, listingAge, _gm.GameRegionRivalOwner(studio.Name), game.MarketSales.Target, false);
                }
        return shelf;
    }

    private RegionalMarketOffer GameOffer(RegionalTitle title, string region, Platform platform, MarketBuyer buyer, int month,
        double addressableDemand, string variant, double pastUnits, double unservedShare)
    {
        double access = _gm.B02GameCohortReach(title.Game, title.Owner, region, platform, month,
            _gm.GameOrderTarget(title.Game, title.Target, platform, variant));
        return GameOffer(title, region, buyer, month, addressableDemand, access, pastUnits, unservedShare);
    }

    private RegionalMarketOffer GameOffer(RegionalTitle title, string region, MarketBuyer buyer, int month,
        double addressableDemand, double access, double pastUnits, double unservedShare)
    {
        var p = title.Game;
        var a = title.Account;
        string id = title.Id;
        string owner = title.Owner;
        int age = title.Age;
        double modifiers = title.ReachFactor;
        access *= _gm.CanAdapt(p, owner, region, month)
            ? AtlasSales.Coverage(_gm.GameSellerEconomy(owner), region, _gm.CalendarYearAt(month), a.AtlasMarkets, month % 12 + 1) : 0;
        var pricing = GameReleasePricing.At(p, a, month);
        double fair = a.BaseReferencePrice > 0 ? a.BaseReferencePrice : FairPrice(p, p.ReleaseReviewScore);
        double score = Math.Clamp(p.FinalScore + pricing.ReviewImpact, 0, GameProject.MaxScore);
        double skill = buyer switch
        {
            MarketBuyer.CorePlayer => .7 * p.EffectiveGameplayScore + .3 * p.StabilityScore,
            MarketBuyer.CasualPlayer => .6 * p.GraphicsScore + .4 * p.EffectiveGameplayScore,
            MarketBuyer.NarrativePlayer => .7 * p.StoryScore + .3 * p.AudioScore,
            _ => p.NetworkScore
        };
        double feedback = Math.Clamp(score + 50 * (p.FanSatisfaction - 1), 0, 100);
        double lifecycle = LifecycleShare(p, age);
        // DiscoveryDemand already includes the launch market Reachable() factor.
        // Applying Reachable/Potential here diluted every regional offer a second time.
        // The compatible regional pools below still determine the reachable audience.
        double organic = a.DiscoveryDemand ?? a.Demand;
        if (age == 0 && a.DiscoveryDemand.HasValue)
            organic *= 1 + GameProject.LaunchHypeBonus(p.MarketingHype);
        double reach = Math.Min(1, organic * lifecycle * modifiers / Math.Max(1, addressableDemand));
        var campaign = a.RegionAdPlans.LastOrDefault(plan => plan.Month <= month &&
            month - plan.Month < FixF04MarketRules.Value("regionalAdDurationMonths"));
        double budget = campaign?.Budget ?? (age == 0 ? a.LaunchAdBudget : 0);
        int adMonths = budget <= 0 ? 0 : campaign == null ? 1 : month - campaign.Month + 1;
        return new(id, Math.Max(.01, skill / 50), pricing.Model == PriceModel.BuyToPlay ? pricing.SalePrice : 0,
            Math.Max(.01, fair), 0, p.ReleaseReviewScore, feedback, feedback, age)
        {
            Reach = Math.Clamp(access * reach * unservedShare, 0, 1), ReachLimit = access * unservedShare,
            AdBudget = budget, AdMonths = adMonths,
            AdMatch = FixF04GamePromotion.Match(campaign?.Audience ?? p.F04AdAudience, p.Genre, buyer),
            Conversion = _gm.LocalizedGameConversion(p, owner, region),
            FreeDiscovery = pricing.Model == PriceModel.Free ? GameReleasePricing.FreeConversion(pricing.MonetizationIntensity) : 1,
            HighAdTier = budget > 0 && p.Marketing != MarketingStrategy.LowKey,
            PriceTier = a.RegionPriceTiers.GetValueOrDefault(region, RegionalPriceTier.Parity),
            Installed = pastUnits
        };
    }

    private sealed record ConsumerGameRoute(Platform Form, string Variant, string System, int Major, string Hardware,
        bool Generic, double Devices, double Reach);

    private sealed class ConsumerGameFrame(ConsumerChoiceState state, int month)
    {
        internal ConsumerChoiceState State { get; } = state;
        internal int Month { get; } = month;
        internal Dictionary<(string Title, string Region), List<ConsumerGameRoute>> Routes { get; } = new();
    }

    private ConsumerChoiceState _consumerCatalogState;
    private List<string> _consumerCatalogSource;
    private HashSet<string> _consumerCatalogIds;

    internal void InvalidateConsumerGameFrame()
    {
        _consumerCatalogState = null;
        _consumerCatalogSource = null;
        _consumerCatalogIds = null;
    }

    private IReadOnlySet<string> ConsumerCatalogIds(ConsumerChoiceState state)
    {
        if (!ReferenceEquals(_consumerCatalogState, state) || !ReferenceEquals(_consumerCatalogSource, state.Catalog))
        {
            _consumerCatalogState = state;
            _consumerCatalogSource = state.Catalog;
            _consumerCatalogIds = state.Catalog.ToHashSet(StringComparer.Ordinal);
        }
        return _consumerCatalogIds;
    }

    private RegionalTitle[] ConsumerGameShelf(GameProject current, GameSalesAccount account, int age, int month,
        StudioGameSeller seller, OfficeFirm office, ConsumerChoiceState state)
    {
        var titles = new SortedDictionary<string, RegionalTitle>(StringComparer.Ordinal);
        var settled = state.LastMonth == month ? state.CheckedOut.ToHashSet(StringComparer.Ordinal) : null;
        double season = _gm.GetNodeOrNull<ReleaseCalendar>("ReleaseCalendar")?.GetSlot(month).SalesMultiplier ?? 1;
        void List(GameProject game, GameSalesAccount book, int listingAge, string owner, string company, IndustryPlatformTarget target,
            bool exclusive = false, bool boundToModel = false, StudioGameSeller rival = null, bool own = false)
        {
            string id = game.ExistingDesktopId;
            if (book == null || string.IsNullOrEmpty(id) || listingAge < 0 || listingAge >= game.SalesLifetimeMonths ||
                settled?.Contains(id) == true || book.LastMonth >= month || titles.ContainsKey(id)) return;
            double exposure = season * book.EventDemand * GameManager.GameSalesExposure(game) * _gm.ConsoleCatalogueDemand(game, month);
            if (game.PlatformTarget != null && _gm.TargetLaunchWindow(game, month)) exposure *= 1.35;
            exposure *= _gm.IndustryCrisisDemandFactor;
            if (ModAPI.IsFeatureEnabled("feature.blackswan")) exposure *= BlackSwanManager.GetSalesModifier(game);
            if (own) exposure *= _gm.FranchiseMarketDemand(game, null, listingAge, month) * _gm.SocialReachAt(month);
            var price = GameReleasePricing.At(game, book, month);
            if (GameplayInterceptors.Listening("game.monthly_demand"))
            {
                if (!state.MonthlyModifiers.TryGetValue(id, out double modifier))
                {
                    var args = ModBridge.MarketProject(game);
                    args["price"] = price.SalePrice;
                    args["paid"] = price.Model == PriceModel.BuyToPlay;
                    args["age"] = listingAge;
                    args["month"] = month;
                    state.MonthlyModifiers[id] = modifier = GameplayInterceptors.Number("game.monthly_demand", args, () => 1, 0, 10);
                }
                exposure *= modifier;
            }
            var commerce = new List<GameSalesFactor>();
            _gm.IndustryCommerceSalesFactor(game, commerce, rival, price.Model, price.SalePrice, month);
            foreach (var factor in commerce.Where(factor => factor.Key is "retail" or "response")) exposure *= factor.Value;
            if (game.Blueprint is { ModuleMask: not 0 } blueprint &&
                _gm.GetNodeOrNull<CompetitorAI>("CompetitorAI")?.QuoteCultureMarket(game.Genre, blueprint.ModuleMask, month, blueprint.Engineering) is { } culture)
                exposure *= culture.Factor;
            titles.TryAdd(id, new(game, book, id, owner, target, listingAge, exposure, company, exclusive, boundToModel));
        }

        string playerOwner = "0";
        List(current, account, age, office?.Id ?? (seller == null ? playerOwner : _gm.GameRegionRivalOwner(seller.Owner.Name)),
            office?.Id ?? _gm.ConsumerCompany(seller?.Owner.Name), current.PlatformTarget ?? seller?.Game.MarketSales?.Target,
            seller?.ExclusiveIn(month) == true, seller?.Game.Distribution?.Model != null, seller, office == null && seller == null);
        foreach (var game in CompletedProjects)
        {
            if (!game.IsReleased || !IsMarketEdition(game) || _gm.ListedMonth(game) is not int first ||
                game.MonthsOnMarket >= game.SalesLifetimeMonths) continue;
            List(game, game.Market, month - first, playerOwner, GameManager.PlayerGamePayee, game.PlatformTarget, own: true);
        }
        if (_gm.GetNodeOrNull<CompetitorAI>("CompetitorAI") is { } ai)
            foreach (var studio in ai.OperatingStudios)
            {
                if (_gm.CourtFrozen(studio.Name)) continue;
                string owner = _gm.GameRegionRivalOwner(studio.Name);
                string company = _gm.ConsumerCompany(studio.Name);
                foreach (var release in studio.Releases)
                {
                    int listingAge = month - release.ReleaseMonth;
                    if (release.MarketSales?.Account == null || release.MarketSales.AwaitingMarketOpen ||
                        listingAge < 0 || listingAge >= release.MarketSales.Lifetime) continue;
                    var rival = new StudioGameSeller(_gm, ai, studio, release);
                    var listing = rival.Product();
                    List(listing, listing.Market, listingAge, owner, company, release.MarketSales.Target,
                        rival.ExclusiveIn(month), release.Distribution?.Model != null, rival);
                }
            }
        foreach (var firm in _gm.OfficeLedger?.Firms.Values.AsEnumerable() ?? [])
            foreach (var project in firm.Projects?.Values.AsEnumerable() ?? [])
            {
                if (project.Released is not int published || project.Market == null || published > month) continue;
                List(OfficeGameProduct(project), project.Market, month - published, firm.Id, firm.Id, null);
            }
        return titles.Values.ToArray();
    }

    private ConsumerChoiceState OpenConsumerGameFrame(GameProject current, GameSalesAccount account, int age, int month,
        StudioGameSeller seller, OfficeFirm office)
    {
        var state = _gm.GameConsumers;
        if (month < state.LastMonth) return null;
        string id = current.DesktopId;
        if (state.LastMonth == month && (ConsumerCatalogIds(state).Contains(id) || state.CheckedOut.Contains(id) ||
            state.Regions.ContainsKey(EconomicRegionCatalog.LegacyEmergingId))) return state;
        if (month > state.LastMonth) state.MonthlyModifiers.Clear();
        var frame = new ConsumerGameFrame(state, month);
        var titles = ConsumerGameShelf(current, account, age, month, seller, office, state);
#if DEBUG
        foreach (int priorMonth in _ecoFrameDevices.Keys.Where(m => m < month - 1 || m > month + 1).ToArray())
            _ecoFrameDevices.Remove(priorMonth);
        _ecoFrameDevices[month] = 0;
        bool traceRegions = SteamManager.QaIsolationActive &&
            Environment.GetEnvironmentVariable("GDT_QA_ECO_SALES_REGIONS") == "1";
        foreach (var title in titles)
        {
            var row = EcoShelf(month, title.Id);
            row.Listed = true;
            row.Seller = title.Company;
            row.Archived = title.Id == id && seller?.Owner.HistoricalSalesBeneficiary == true;
            row.Compatible = row.Reachable = false;
            row.CompatibleDevices = 0;
            row.ReachableHouseholds = row.ReachableOpportunities = row.OrganicImpressions = 0;
            row.RegionalFunnel = traceRegions ? new(StringComparer.Ordinal) : null;
            row.ReferenceDemand = title.Account.DiscoveryDemand ?? title.Account.Demand;
            row.Award = row.Orders = 0;
        }
#endif
        OpenDmCohortFunding(month);
        foreach (string region in RegionalMarket.Regions)
            ReadConsumerGameRoutes(frame, region, titles, ConsumerGameCensus(region, month).Cohorts);
        state.Catalog = titles.Select(title => title.Id).ToList();
#if DEBUG
        var bench = !_consumerAllocateBenchSampled && SteamManager.QaIsolationActive &&
            Environment.GetEnvironmentVariable("GDT_QA_CONSUMER_ALLOCATE_BENCH") == "1" &&
            int.TryParse(Environment.GetEnvironmentVariable("GDT_QA_CONSUMER_ALLOCATE_BENCH_MONTH"), out int targetMonth) &&
            month == targetMonth && _gm.ReplayStreams != null
            ? new ConsumerAllocateBench() : null;
#endif
        foreach (var (region, market) in state.Regions)
            AllocateConsumerGameRegion(frame, titles, region, market
#if DEBUG
                , bench
#endif
            );
#if DEBUG
        if (bench != null) _pendingConsumerAllocateBench = bench;
#endif
        return state;
    }

    private (double Households, double Opportunities, double MobileShare, (Platform Form, GameDeviceCohort Cohort)[] Cohorts)
        ConsumerGameCensus(string region, int month)
    {
        Platform[] forms = [Platform.PC, Platform.Console, Platform.Mobile];
        var cohorts = forms.SelectMany(form => _gm.GameDeviceCohorts(region, form, month).Select(device => (Form: form, Cohort: device)))
            .Where(row => row.Cohort.Units > 0).OrderBy(row => row.Form).ThenBy(row => row.Cohort.Hardware, StringComparer.Ordinal)
            .ThenBy(row => row.Cohort.System, StringComparer.Ordinal).ThenBy(row => row.Cohort.Major).ThenBy(row => row.Cohort.LaunchMonth).ToArray();
        var active = new double[forms.Length];
        double opportunities = 0;
        int year = _gm.CalendarYearAt(month);
        foreach (var (form, cohort) in cohorts)
        {
            active[(int)form] += cohort.Units;
            var pool = form switch
            {
                Platform.Console => RegionalMarketPool.ConsoleGame, Platform.Mobile => RegionalMarketPool.Mobile,
                _ => RegionalMarketPool.ComputerGame
            };
            opportunities += FixF04MarketRules.GameMonthlyPurchases(pool, region, year, month % 12 + 1,
                cohort.Units, _gm.CalendarYearAt(cohort.LaunchMonth), (cohort.LaunchMonth % 12 + 12) % 12 + 1);
        }
        double devices = active.Sum();
        double households = ConsumerChoice.DistinctHouseholds(active[(int)Platform.PC], active[(int)Platform.Console], active[(int)Platform.Mobile]);
        double mobileShare = devices > 0 ? active[(int)Platform.Mobile] / devices : 0;
        return (households, devices > 0 ? opportunities * households / devices : 0, mobileShare, cohorts);
    }

    private void ReadConsumerGameRoutes(ConsumerGameFrame frame, string region, RegionalTitle[] titles,
        (Platform Form, GameDeviceCohort Cohort)[] cohorts)
    {
#if DEBUG
        _ecoFrameDevices[frame.Month] += cohorts.Sum(row => (double)row.Cohort.Units);
#endif
        foreach (var title in titles)
        {
            var routes = new List<ConsumerGameRoute>();
            foreach (var (form, cohort) in cohorts)
            {
                double runtimeWeight = _gm.GameRuntimeMarketWeight(title.Game, title.Target, form, cohort, frame.Month);
                if (runtimeWeight <= 0) continue;
#if DEBUG
                var observed = EcoShelf(frame.Month, title.Id);
                observed.Compatible = true;
                observed.CompatibleDevices += cohort.Units;
#endif
                string variant = cohort.Hardware ?? cohort.System;
                var target = _gm.GameOrderTarget(title.Game, title.Target, form, variant);
                double reach = _gm.B02GameCohortReach(title.Game, title.Owner, region, form, frame.Month, target);
                if (reach <= 0) continue;
                bool generic = title.BoundToModel && title.Target is { } signed && target?.SameModel(signed) != true;
                if (generic && title.Exclusive) continue;
                string orderVariant = form == Platform.Console || target != null ? variant :
                    title.Game.WizardPlan != null || cohort.Major > 0 ? cohort.System : null;
                string system = form == Platform.Console ? null : cohort.System;
                routes.Add(new(form, orderVariant, system, system == null ? 0 : cohort.Major, cohort.Hardware, generic, cohort.Units, reach * runtimeWeight));
            }
            if (routes.Count > 0) frame.Routes.Add((title.Id, region), routes);
        }
    }

#if DEBUG
    private bool _consumerAllocateBenchSampled;
    private ConsumerAllocateBench _pendingConsumerAllocateBench;
    internal void ReportConsumerAllocateBenchmark(int month)
    {
        var bench = _pendingConsumerAllocateBench;
        if (bench == null) return;
        _pendingConsumerAllocateBench = null;
        if (!bench.ShouldReport) return;
        bench.Report(_gm, month);
        _consumerAllocateBenchSampled = true;
    }
#endif

    private void AllocateConsumerGameRegion(ConsumerGameFrame frame, RegionalTitle[] titles, string region, ConsumerRegionDemand market
#if DEBUG
        , ConsumerAllocateBench bench
#endif
    )
    {
        int month = frame.Month;
        double population = market.Population.Sum();
        double[] holdings = ConsumerChoice.RecoverHoldings(frame.State.Holdings.GetValueOrDefault(region), month);
        var remaining = new Dictionary<string, double>(StringComparer.Ordinal);
        var capacities = new Dictionary<string, double[]>(StringComparer.Ordinal);
        var listings = new List<ConsumerListing>();
        foreach (var title in titles)
        {
#if DEBUG
            var regionalTrace = EcoShelf(month, title.Id).RegionalFunnel;
            if (regionalTrace != null)
                ObserveEcoSalesRegion(regionalTrace, title, region, month, market, population,
                    frame.Routes.GetValueOrDefault((title.Id, region)));
#endif
            if (!frame.Routes.TryGetValue((title.Id, region), out var routes)) continue;
            double coverage = title.Account.AtlasMarkets == null ? 1 : AtlasSales.Coverage(_gm.GameSellerEconomy(title.Owner),
                region, _gm.CalendarYearAt(month), title.Account.AtlasMarkets, month % 12 + 1);
            double[] devices = new double[3];
            foreach (var route in routes) devices[(int)route.Form] += route.Devices * coverage;
            var held = EcoOwnership(title.Game, title.Account, region);
            double installed = Math.Min(population, ConsumerChoice.DistinctHouseholds(devices[0], devices[1], devices[2]));
            if (installed <= 0) continue;
#if DEBUG
            EcoShelf(month, title.Id).Reachable = true;
#endif
            double customers = EcoGameSales.Users(held);
            for (int i = 0; i < devices.Length; i++) devices[i] = Math.Max(0, devices[i] - held[i]);
            capacities[title.Id] = devices;
            remaining[title.Id] = devices.Sum();
            double audience = Math.Clamp(remaining[title.Id] / Math.Max(installed, remaining[title.Id] + held.Sum()), 0, 1);
            double access = Math.Min(1, routes.Sum(route => route.Devices * route.Reach) / Math.Max(1, population));
            double addressable = RegionalMarket.Regions.Where(area => frame.Routes.ContainsKey((title.Id, area)))
                .Sum(area => frame.State.Regions[area].Opening.Sum());
            var offers = ConsumerChoice.Tastes.Select(taste => GameOffer(title, region, taste, month,
                addressable, access, customers, 1)).ToArray();
            var offer = offers[0];
#if DEBUG
            var exposureTrace = EcoShelf(month, title.Id);
            exposureTrace.ReachableHouseholds += Math.Min(installed, offer.ReachLimit * population);
            exposureTrace.ReachableOpportunities += offer.ReachLimit * market.Opening.Sum();
            exposureTrace.OrganicImpressions += offer.Reach * market.Opening.Sum();
            if (regionalTrace != null)
            {
                var traced = regionalTrace[region];
                var affordable = new double[ConsumerChoice.IncomeBands];
                double price = RegionalMarket.RegionalPrice(offer.Price, offer.PriceTier);
                for (int i = 0; i < market.Funds.Length; i++)
                    if (market.Funds[i] >= price)
                        affordable[i / ConsumerChoice.Tastes.Count] += EcoSalesActive(market, i);
                regionalTrace[region] = traced with
                {
                    InstalledHouseholds = installed, RawAccess = access, ReachLimit = offer.ReachLimit,
                    OrganicReach = offer.Reach, Price = price, AffordableByIncome = affordable
                };
            }
#endif
            listings.Add(new(title.Id, title.Company, title.Game.Genre, title.Game.Theme,
                RegionalMarket.RegionalPrice(offer.Price, offer.PriceTier), 1 - audience, offers));
        }
        int year = _gm.CalendarYearAt(month);
        double income = _gm.RegionalNominalPurchasingPower(region);
#if DEBUG
        if (bench != null)
            bench.CaptureInputs(region, year, income, market, listings, holdings,
                () => listings.Sum(listing => frame.Routes[(listing.Id, region)].Count));
#endif
        ConsumerChoice.Allocate(market, region, year, income, listings, holdings);
#if DEBUG
        bench?.CaptureOriginal(region, market);
#endif
        foreach (var (id, award) in market.Awards)
        {
            var routes = frame.Routes[(id, region)].GroupBy(route => (route.Form, route.Variant, route.System, route.Major, route.Hardware, route.Generic)).ToArray();
            int units = (int)Math.Min(int.MaxValue, Math.Floor(Math.Min(award.Units, remaining[id])));
            var counts = GameTradeMath.Split(units,
                routes.Select(group => group.Sum(route => route.Devices * route.Reach)).ToArray());
            for (int i = 0; i < counts.Length; i++)
            {
                ref double capacity = ref capacities[id][(int)routes[i].Key.Form];
                counts[i] = (int)Math.Min(counts[i], Math.Floor(capacity));
                capacity -= counts[i];
            }
            award.Routes = routes.Select((route, i) => new ConsumerRouteShare(route.Key.Form, route.Key.Variant,
                route.Key.System, route.Key.Major, route.Key.Hardware, route.Key.Generic, counts[i])).Where(route => route.Units > 0).ToArray();
#if DEBUG
            var observed = EcoShelf(month, id);
            observed.Award += award.Units;
            observed.Orders += counts.Sum();
            if (observed.RegionalFunnel is { } regions && regions.TryGetValue(region, out var traced))
                regions[region] = traced with { Award = award.Units, Orders = counts.Sum() };
#endif
        }
#if DEBUG
        if (SteamManager.QaIsolationActive && _gm.ReplayStreams is { } replay &&
            Environment.GetEnvironmentVariable("GDT_QA_SMALL_MARKET_ROUNDING") == "1")
        {
            var availableRoutes = new Dictionary<string, ConsumerGameRoute>(StringComparer.Ordinal);
            var baseline = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (id, award) in market.Awards)
            {
                int units = award.Routes.Sum(route => route.Units);
                if (units > 0) baseline.Add(id, units);
                else if (award.Units is > 0 and < 1)
                {
                    var route = frame.Routes[(id, region)].Where(route => capacities[id][(int)route.Form] >= 1 &&
                        route.Devices * route.Reach > 0).OrderByDescending(route => route.Devices * route.Reach).FirstOrDefault();
                    if (route == null) continue;
                    baseline.Add(id, 0);
                    availableRoutes.Add(id, route);
                }
            }
            var additions = ApportionSmallMarket(market, replay.Seed, month, region, baseline, id =>
            {
                if (!availableRoutes.TryGetValue(id, out var route)) return false;
                market.Awards[id].Routes = [new(route.Form, route.Variant, route.System, route.Major, route.Hardware, route.Generic, 1)];
                capacities[id][(int)route.Form]--;
                return true;
            });
            foreach (var id in additions.Keys)
            {
                var observed = EcoShelf(month, id);
                observed.Orders++;
                if (observed.RegionalFunnel is { } regions && regions.TryGetValue(region, out var traced))
                    regions[region] = traced with { Orders = traced.Orders + 1 };
            }
        }
#endif
    }

#if DEBUG
    // Round only unserved sub-unit titles, pooling fresh demand within one exact cohort.
    internal static Dictionary<string, int> ApportionSmallMarket(ConsumerRegionDemand market, ulong seed, int month,
        string region, IReadOnlyDictionary<string, int> baseline, Func<string, bool> tryAddRoute)
    {
        var added = new Dictionary<string, int>(StringComparer.Ordinal);
        var candidates = market.Awards.Where(row => baseline.TryGetValue(row.Key, out int units) && units == 0 &&
            row.Value.Units is > 0 and < 1 && row.Value.OpeningCohorts != null)
            .OrderBy(row => row.Key, StringComparer.Ordinal).ToArray();
        for (int cohort = 0; cohort < ConsumerChoice.CohortCount; cohort++)
        {
            int slot = cohort;
            var ranked = candidates.Where(row => !added.ContainsKey(row.Key) && row.Value.Price <= market.Funds[slot] &&
                row.Value.OpeningCohorts[slot] > 0).Select(row => (row.Key, Award: row.Value,
                    Rank: SmallMarketRank(seed, month, region, slot, row.Key) / row.Value.OpeningCohorts[slot]))
                .OrderBy(row => row.Rank).ThenBy(row => row.Key, StringComparer.Ordinal).ToArray();
            // Draw the remainder from the least competitive tranches first. Preserve the other
            // contenders' weight until it is needed to complete one whole order.
            double available = ranked.Sum(row => row.Award.OpeningCohorts[slot]);
            int ceiling = (int)Math.Floor(available);
            int allocated = 0;
            foreach (var winner in ranked)
            {
                if (allocated == ceiling) break;
                double own = winner.Award.OpeningCohorts[slot];
                if (own <= 0 || !tryAddRoute(winner.Key)) continue;
                double needed = 1 - own;
                for (int i = ranked.Length - 1; i >= 0 && needed > 0; i--)
                {
                    var donor = ranked[i];
                    if (donor.Key == winner.Key || added.ContainsKey(donor.Key)) continue;
                    double take = Math.Min(needed, donor.Award.OpeningCohorts[slot]);
                    donor.Award.OpeningCohorts[slot] -= take;
                    donor.Award.Cohorts[slot] -= take;
                    needed -= take;
                }
                double returning = winner.Award.Cohorts[slot] - own;
                winner.Award.OpeningCohorts[slot] = 1;
                winner.Award.Cohorts[slot] = 1 + returning;
                added.Add(winner.Key, slot);
                allocated++;
            }
        }
        return added;
    }

    private static double SmallMarketRank(ulong seed, int month, string region, int cohort, string work)
    {
        unchecked
        {
            ulong hash = 14695981039346656037UL ^ seed;
            hash = (hash ^ (uint)month) * 1099511628211UL;
            hash = (hash ^ (uint)cohort) * 1099511628211UL;
            foreach (char ch in region) hash = (hash ^ ch) * 1099511628211UL;
            hash = (hash ^ 0UL) * 1099511628211UL;
            foreach (char ch in work) hash = (hash ^ ch) * 1099511628211UL;
            hash = (hash ^ (hash >> 30)) * 0xbf58476d1ce4e5b9UL;
            hash = (hash ^ (hash >> 27)) * 0x94d049bb133111ebUL;
            hash ^= hash >> 31;
            return -Math.Log(((hash >> 12) + .5) / 4503599627370496d);
        }
    }

    private static double EcoSalesActive(ConsumerRegionDemand market, int i) =>
        Math.Max(0, market.Opening[i] + market.Returning[i] - market.Used[i]);

    private void ObserveEcoSalesRegion(Dictionary<string, EcoSalesRegion> trace, RegionalTitle title, string region,
        int month, ConsumerRegionDemand market, double population, List<ConsumerGameRoute> routes)
    {
        string economy = _gm.GameSellerEconomy(title.Owner);
        double coverage = AtlasSales.Coverage(economy, region, _gm.CalendarYearAt(month),
            title.Account.AtlasMarkets, month % 12 + 1);
        var active = new double[ConsumerChoice.IncomeBands];
        for (int i = 0; i < market.Opening.Length; i++)
            active[i / ConsumerChoice.Tastes.Count] += EcoSalesActive(market, i);
        trace[region] = new(economy, routes != null, routes?.Sum(route => route.Devices) ?? 0, population,
            market.Opening.Sum(), coverage, _gm.CanAdapt(title.Game, title.Owner, region, month),
            0, 0, 0, 0, 0, (double[])market.Funds.Clone(), active, null);
    }
#endif

    private List<GameRegionOrder> QuoteConsumerGameOrders(GameProject game, GameSalesAccount account, int age, int month,
        StudioGameSeller seller, OfficeFirm office, bool generic)
    {
        var state = OpenConsumerGameFrame(game, account, age, month, seller, office);
        var orders = new List<GameRegionOrder>();
        if (state == null) return orders;
        var pricing = GameReleasePricing.At(game, account, month);
        string owner = office?.Id ?? (seller == null ? "0" : _gm.GameRegionRivalOwner(seller.Owner.Name));
        foreach (var (region, market) in state.Regions)
        {
            if (office == null && pricing.Model == PriceModel.BuyToPlay)
                orders.AddRange(DmRetailGameOrders(game.DesktopId, region, generic));
            if (!market.Awards.TryGetValue(game.DesktopId, out var award)) continue;
            if (account.AtlasMarkets != null && AtlasSales.Coverage(_gm.GameSellerEconomy(owner), region, _gm.CalendarYearAt(month), account.AtlasMarkets, month % 12 + 1) <= 0) continue;
            foreach (var route in award.Routes)
            {
                if (route.Generic != generic) continue;
                int legacyUnits = route.Units;
                if (office == null && pricing.Model == PriceModel.BuyToPlay && _gm.DmRetailManaged(region, game.DesktopId))
                    legacyUnits = (int)Math.Min(legacyUnits, _gm.DmRetailLegacyGameUnits(region, route.Form.ToString(),
                        route.System ?? (route.Hardware == null ? route.Variant : null), route.Hardware, route.Major));
                if (legacyUnits <= 0) continue;
#if DEBUG
                if (office == null && pricing.Model == PriceModel.BuyToPlay)
                    _gm.ObserveDmRetailLegacy(DmExposureProductKind.Content, legacyUnits, null);
#endif
                orders.Add(new(region, route.Form, legacyUnits, pricing.Model == PriceModel.Free ? pricing.UnitValue : award.Price)
                { Variant = route.Variant, B01System = route.System, B01SystemMajor = route.Major, B01Hardware = route.Hardware, ConsumerAwardSource = award });
            }
        }
        if (pricing.Model == PriceModel.BuyToPlay && seller?.Game.Distribution?.Model == null)
        {
            var legacy = orders.Where(order => order.DmOfferKey == null).ToList();
            _gm.ApplyGameImports(game, account, month, seller, legacy);
            orders.RemoveAll(order => order.DmOfferKey == null);
            orders.AddRange(legacy);
        }
        return orders;
    }

    private void SettleConsumerGameCheckout(GameProject game, GameSalesReceipt receipt)
    {
        var state = _gm.GameConsumers;
        if (state.LastMonth != receipt.Month || !ConsumerCatalogIds(state).Contains(game.DesktopId) || state.CheckedOut.Contains(game.DesktopId)) return;
        state.CheckedOut.Add(game.DesktopId);
        var trades = receipt.Trade.Lines.ToLookup(line => line.Region, StringComparer.Ordinal);
        foreach (var (region, market) in state.Regions)
        {
            double walkUp = trades[region].Sum(line => ConsumerChoice.AcquiredCopies(line).WalkUp);
            double preordered = trades[region].Sum(line => ConsumerChoice.AcquiredCopies(line).Preordered);
            bool awarded = market.Awards.Remove(game.DesktopId, out var award);
            if (!awarded && preordered <= 0) continue;
            var memory = state.Holdings.GetValueOrDefault(region);
            double[] holdings = memory?.Month == receipt.Month ? memory.Units : ConsumerChoice.RecoverHoldings(memory, receipt.Month);
            if (awarded)
            {
                var funded = trades[region].Where(line => line.ConsumerAuthorizations is { Length: > 0 }).ToArray();
                ConsumerChoice.Checkout(market, award, walkUp, holdings, game.Genre,
                    region == _gm.HomeRegion ? receipt.ConsumerPreorderOverlap : 0, funded);
            }
            if (preordered > 0) ConsumerChoice.RecordPreorderPossession(market, game.Genre, receipt.Pricing.SalePrice, preordered, holdings);
            if (walkUp + preordered > 0) state.Holdings[region] = new(receipt.Month, holdings);
        }
    }

    private List<GameRegionOrder> QuoteGameRegions(GameProject p, GameSalesAccount account, int age, int month,
        double exposure, StudioGameSeller seller, OfficeFirm office) =>
        QuoteGameRegionChannel(p, account, age, month, exposure, seller, office, genericStudioMarket: false);

    private List<GameRegionOrder> QuoteGameRegionChannel(GameProject p, GameSalesAccount account, int age, int month,
        double exposure, StudioGameSeller seller, OfficeFirm office, bool genericStudioMarket)
    {
        if (_gm.HasIndustryCampaign) return QuoteConsumerGameOrders(p, account, age, month, seller, office, genericStudioMarket);
        var result = new List<GameRegionOrder>();
        var shelf = ReadRegionalGameShelf(p, account, age, month, exposure, seller, office, genericStudioMarket);
        if (shelf.Count == 0) return result;
        var current = shelf[0];
        int year = _gm.CalendarYearAt(month);
        int monthOfYear = month % 12 + 1;
        Platform[] forms = [Platform.PC, Platform.Console, Platform.Mobile];
        var markets = new List<(string Region, Platform Form, string Variant, string CohortVariant, string B01System, int B01SystemMajor, string B01Hardware, string Key, double Demand, double Devices, (RegionalTitle Title, double RuntimeWeight)[] Titles)>();
        var priorSales = shelf.ToDictionary(t => t.Id, t => t.Account.Receipts.Where(r => r.Month < month)
            .SelectMany(r => r.RegionalTrades ?? []).GroupBy(r => (r.Region, r.Platform))
            .ToDictionary(group => group.Key, group => group.Sum(r => (double)r.Units)), StringComparer.Ordinal);
        var installed = new Dictionary<(string Title, string Region, Platform Form), double>();
        var addressable = shelf.ToDictionary(t => t.Id, _ => 0d, StringComparer.Ordinal);
        foreach (string region in RegionalMarket.Regions)
        {
            double economy = _gm.GameRegionEconomy(region);
            foreach (Platform platform in forms)
                AddPlatform(region, platform, economy);
        }
        void AddPlatform(string region, Platform platform, double economy)
        {
            var pool = platform switch
            {
                Platform.PC => RegionalMarketPool.ComputerGame,
                Platform.Mobile => RegionalMarketPool.Mobile,
                _ => RegionalMarketPool.ConsoleGame
            };
            foreach (var cohort in _gm.GameDeviceCohorts(region, platform, month))
            {
                string variant = cohort.Hardware ?? cohort.System;
                var compatible = shelf.Select(title => (Title: title, RuntimeWeight: _gm.GameRuntimeMarketWeight(
                        title.Game, title.Target, platform, cohort, month)))
                    .Where(row => row.RuntimeWeight > 0 && _gm.B02GameCohortReach(row.Title.Game, row.Title.Owner, region, platform, month,
                        _gm.GameOrderTarget(row.Title.Game, row.Title.Target, platform, variant)) > 0).ToArray();
                if (compatible.Length == 0) continue;
                int firstMonthOfYear = (cohort.LaunchMonth % 12 + 12) % 12 + 1;
                double platformPurchases = economy * FixF04MarketRules.GameMonthlyPurchases(pool, region, year, monthOfYear,
                    cohort.Units, _gm.CalendarYearAt(cohort.LaunchMonth), firstMonthOfYear);
                double demand = FixF04MarketRules.GameGenreBudget(p.Genre, Math.Clamp(platformPurchases, 0, cohort.Units));
                if (demand <= 0) continue;
                foreach (var (title, _) in compatible)
                {
                    addressable[title.Id] += demand;
                    var key = (title.Id, region, platform);
                    installed[key] = installed.GetValueOrDefault(key) + cohort.Units;
                }
                bool selectedMarket = seller?.Game.MarketSales?.Target is not { } signed ||
                    (_gm.GameOrderTarget(p, signed, platform, variant)?.SameModel(signed) == true) != genericStudioMarket;
                if (compatible.Any(row => row.Title == current) && selectedMarket)
                {
                    var orderTarget = _gm.GameOrderTarget(p, current.Target, platform, variant);
                    string orderVariant = platform == Platform.Console || orderTarget != null ? variant :
                        p.WizardPlan != null || cohort.Major > 0 ? cohort.System : null;
                    string system = platform == Platform.Console ? null : cohort.System;
                    int systemMajor = system == null ? 0 : cohort.Major;
                    markets.Add((region, platform, orderVariant, variant, system, systemMajor, cohort.Hardware,
                        $"{cohort.Hardware}/{cohort.System}/{cohort.Major}", demand, cohort.Units, compatible));
                }
            }
        }
        var pricing = GameReleasePricing.At(p, account, month);
        foreach (var market in markets.GroupBy(m => (m.Region, m.Form, m.Variant, m.B01System, m.B01SystemMajor, m.B01Hardware)))
        {
            var (region, platform, variant, system, systemMajor, hardware) = market.Key;
            double units = 0;
            foreach (var cohort in market)
            foreach (var (buyer, ratio) in GameBuyerMix)
            {
                double demand = cohort.Demand * ratio / TotalGameBuyerRatio;
                var offers = cohort.Titles.Select(row =>
                {
                    var title = row.Title;
                    var offer = GameOffer(title, region, platform, buyer, month, addressable[title.Id], cohort.CohortVariant,
                        priorSales[title.Id].GetValueOrDefault((region, platform)), RemainingShare(title, region, platform));
                    return offer with { Reach = offer.Reach * row.RuntimeWeight };
                }).ToArray();
                string key = (genericStudioMarket ? "generic/" : "") + $"{region}/{(int)platform}/{(int)buyer}/{cohort.Key}";
                var saved = account.RegionWaiting.GetValueOrDefault(key);
                RegionalMarketWaitState state = saved?.LastMonth >= month ? null : new()
                {
                    LastMonth = saved?.LastMonth,
                    Stockout = saved?.Stockout ?? 0,
                    Products = saved == null ? new(StringComparer.Ordinal) : new(saved.Products, StringComparer.Ordinal)
                };
                var order = RegionalMarket.SettleGame(region, year, month, buyer, demand, offers, state, current.Id).Orders[current.Id];
                if (state != null)
                {
                    foreach (string id in state.Products.Keys.Where(id => id != current.Id).ToArray()) state.Products.Remove(id);
                    account.RegionWaiting[key] = state;
                }
                units += order.Units;
            }
            // Use the aggregate prior sales as an ownership proxy, since older saves have no per-device ownership IDs.
            // A model route and its generic fallback cover disjoint cohorts, each with its own share of this cap.
            units = Math.Min(units, Math.Floor(market.Sum(cohort => cohort.Devices) * RemainingShare(current, region, platform)));
            if (account.AtlasMarkets != null)
                units = Math.Min(units, Math.Floor(market.Sum(c => c.Devices) * AtlasSales.Coverage(_gm.GameSellerEconomy(current.Owner), region, year, account.AtlasMarkets, monthOfYear)));
            result.Add(new(region, platform, units, pricing.Model == PriceModel.Free ? pricing.UnitValue :
                RegionalMarket.RegionalPrice(pricing.SalePrice, account.RegionPriceTiers.GetValueOrDefault(region, RegionalPriceTier.Parity)))
                { Variant = variant, B01System = system, B01SystemMajor = systemMajor, B01Hardware = hardware });
        }
        double RemainingShare(RegionalTitle title, string region, Platform platform)
        {
            double devices = installed.GetValueOrDefault((title.Id, region, platform));
            double sold = priorSales[title.Id].GetValueOrDefault((region, platform));
            return devices > 0 ? Math.Clamp(1 - sold / devices, 0, 1) : 0;
        }

        if (pricing.Model == PriceModel.BuyToPlay && seller?.Game.Distribution?.Model == null)
            _gm.ApplyGameImports(p, account, month, seller, result);
        return result;
    }
}
