using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private const string DmFirmDemandMetric = "dm.survey.metric.demand";
    private bool DmFirmClosedObservation() => GameMonth > 0 && Kernel.Month >= GameMonth - 1;

    // The world accounts already publish this domestic application expenditure total. Use only complete,
    // multi-title cells and conservatively round down. Raw receipts and the unallocated overseas column
    // are never passed into a decision. Unpublished or sparse cells remain unknown.
    private double? DmFirmPublishedSpend(string region, int observed, SoftwareMode mode)
    {
        if (Industry.Economy?.Published is not { SoftwareExpenditure: { Complete: true } publication } close ||
            close.Next.Closed != observed || publication.DomesticArea != EconomyArea(region)) return null;
        var rows = publication.Receipts.Where(row => row.BuyerArea == publication.DomesticArea).Select(row => mode == SoftwareMode.Subscription
            ? (decimal)row.Payments.Subscription : row.Payments.BuyoutGross - (decimal)row.Payments.BuyoutRefunds).ToArray();
        return rows.Count(spend => spend > 0) >= 3 ? (double)(Math.Max(0, decimal.Floor(rows.Sum() / 100m)) * 100m) : null;
    }

    private IEnumerable<DmSurveyReportView> DmFirmDemandReports(string company, int observed, int visible) =>
        GetDmSurveyReportsFor(company, null, visible).Where(report => report.ObserveThrough >= observed - 1 &&
            report.ObserveFrom >= observed - 1 && report.ObserveThrough <= observed && report.Scope.Metric == DmFirmDemandMetric &&
            report.Confidence != DmSurveyConfidence.Unknown && report.Estimate is >= 0 and <= 1);

    private static bool DmFirmReportRegion(DmSurveyReportView report, string region) =>
        report.Scope.Economies.All(economy => EconomicRegionCatalog.ForEconomy(economy) == region) &&
        report.CoveredEconomies.Any(economy => EconomicRegionCatalog.ForEconomy(economy) == region);

    private double? DmFirmVentureSignal(string region, int observed, DmSurveyReportView[] reports,
        IReadOnlyDictionary<string, int> publicOrders, HashSet<string> observedSoftwareShelves)
    {
        if (publicOrders.TryGetValue(region, out int pending)) return pending / (pending + 1d);
        var published = reports.Where(report => DmFirmReportRegion(report, region) && report.EffectiveSamples >= 12 &&
            (report.Scope.Category == "software" || Enum.TryParse<SoftwareCategory>(report.Scope.Category, out var category) &&
                report.Scope.Category == category.ToString() && SoftwareCategoryReady(category))).ToArray();
        if (published.Any(report => report.Estimate > 0)) return .25;
        bool observedZero = published.Any(report => report.Confidence == DmSurveyConfidence.Representative && report.Upper == 0);
        if (!observedSoftwareShelves.Contains(region)) return observedZero ? 0 : null;
        double? buyout = DmFirmPublishedSpend(region, observed, SoftwareMode.Buyout);
        double? subscription = DmFirmPublishedSpend(region, observed, SoftwareMode.Subscription);
        if (buyout is > 0 || subscription is > 0) return .20;
        return observedZero || buyout == 0 && subscription == 0 ? 0 : null;
    }

    private Dictionary<string, int> DmFirmPublicOrderRegions(int observed) => OutsourceTaskPool
        .Where(task => !task.Accepted && task.Reward > 0 && task.F17OfferMonth == observed && task.F17Client != null &&
            Industry.EcoProductJobs.TryGetValue(task.F17Work, out var job) && job.Kind == EmpireKind.Software &&
            job.Buyer == task.F17Client && !job.Signed && !job.Delivered)
        .Select(task => StudioOfficeRegion(RivalStudio(task.F17Client)))
        .Where(EconomicRegionCatalog.IsActive).GroupBy(region => region, StringComparer.Ordinal)
        .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

    private sealed record DmFirmShelf(SoftwareRelease Release, string Owner, string Home);

    private DmFirmShelf[] DmFirmPublicShelves(int observed) => SoftwareMarketCatalog()
        .Where(row => row.Release.Plan.LaunchDay <= _calendar.Start(observed) &&
            !row.Release.ProductLine.Retired && !row.Release.F09ServiceEnded)
        .Select(row => new DmFirmShelf(row.Release, row.OwnerId, row.OwnerId == SoftwarePlayerOwner ? HomeRegion :
            StudioOfficeRegion(RivalSoftwareOwner(row.Release)) ?? HomeRegion)).ToArray();

    private bool DmFirmHasShelf(DmFirmShelf shelf, string region, int month) =>
        MarketChannelOpen(shelf.Owner, MarketChannelKind.Software, region, month, shelf.Home) &&
        (shelf.Release.ProductLine.DistributionContract?.Terms is not { Deal: SoftwareDeal.Sponsored } terms || terms.Region == region ||
            _calendar.Start(month) - shelf.Release.Plan.LaunchDay + 1 > terms.Days);

    private sealed record DmFirmMarketSlice(double? BuyoutSpend, double? SubscriptionSpend, double CompatibleDevices,
        int Competitors, double[] BuyoutPrices, double[] SubscriptionPrices)
    {
        private int[] _buyoutTickets, _subscriptionTickets;
        internal DmFirmChannelQuotes ChannelQuotes;
        internal bool HasSpend => BuyoutSpend is > 0 || SubscriptionSpend is > 0;
        internal int[] Tickets(SoftwareMode mode) => mode == SoftwareMode.Subscription
            ? _subscriptionTickets ??= DmFirmCandidatePrices(SubscriptionPrices)
            : _buyoutTickets ??= DmFirmCandidatePrices(BuyoutPrices);
    }

    private DmFirmMarketSlice DmFirmObserve(string region, SoftwareSystemSupport target,
        SoftwareCategory category, RivalResearchInstalledMarket market, DmFirmShelf[] shelves, DmSurveyReportView[] reports,
        SoftwareRelease existing = null, string ownSeller = null, DmFirmShelf[] publicComparables = null)
    {
        int observed = GameMonth - 1;
        var comparable = (publicComparables ?? DmFirmComparableShelves(shelves, region, observed, target, category))
            .Where(shelf => shelf.Release != existing).Select(shelf => shelf.Release.Plan).ToArray();
        string categoryId = category.ToString();
        string form = null;
        var demand = Array.Find(reports, report => report.Scope.Category == categoryId &&
            report.Scope.Audience is ("household" or "personal") && report.EffectiveSamples >= 12 &&
            report.Confidence == DmSurveyConfidence.Representative && !report.RespondentsOnly && DmFirmReportRegion(report, region) &&
            (report.Scope.Platform == null || report.Scope.Platform == target.SystemId ||
                report.Scope.Platform == (form ??= MarketSystemForm(target.SystemId, MarketDeviceForm.Computer).ToString())));
        var buyouts = Prices(SoftwareMode.Buyout);
        var subscriptions = Prices(SoftwareMode.Subscription);
        if (existing != null && ownSeller != null)
        {
            double ownPrice = RegionalMarket.RegionalPrice(existing.Plan.Mode == SoftwareMode.Subscription ?
                existing.Plan.MonthlyPrice : existing.Plan.Price, existing.Plan.ProductLine.RegionalPrice);
            if (ownPrice > 0 && existing.Plan.Mode == SoftwareMode.Buyout && buyouts.Length == 0) buyouts = [ownPrice];
            if (ownPrice > 0 && existing.Plan.Mode == SoftwareMode.Subscription && subscriptions.Length == 0) subscriptions = [ownPrice];
        }
        // An application-wide public expenditure cell cannot establish demand for a category. A matching
        // representative report can corroborate a paid shelf and provide a conservative interest factor.
        double? Support(SoftwareMode mode, double[] prices)
        {
            if (demand?.Upper == 0) return 0;
            double? own = existing?.Plan.Mode == mode && ownSeller != null ?
                DmFirmOwnFirstPurchase(existing, ownSeller, region, observed) : null;
            double? corroborated = demand?.Lower is > 0 and <= 1 && prices.Length > 0 ?
                demand.Lower * DmFirmPublishedSpend(region, observed, mode) : null;
            return own is double realized ? Math.Max(realized, corroborated ?? 0) : corroborated;
        }
        return new(Support(SoftwareMode.Buyout, buyouts), Support(SoftwareMode.Subscription, subscriptions),
            market.Read(region, target).Active, comparable.Length, buyouts, subscriptions);

        double[] Prices(SoftwareMode mode) => comparable.Where(plan => plan.Mode == mode)
            .Select(plan => RegionalMarket.RegionalPrice(mode == SoftwareMode.Subscription ? plan.MonthlyPrice : plan.Price,
                plan.ProductLine.RegionalPrice)).Where(price => price > 0 && double.IsFinite(price)).Order().ToArray();
    }

    private DmFirmShelf[] DmFirmComparableShelves(DmFirmShelf[] shelves, string region, int observed,
        SoftwareSystemSupport target, SoftwareCategory category) => shelves.Where(shelf =>
        shelf.Release.Plan.Genre == (int)category && DmFirmHasShelf(shelf, region, observed) &&
        SoftwareCanRunOn(shelf.Release, target)).ToArray();

    private double? DmFirmOwnFirstPurchase(SoftwareRelease release, string seller, string region, int observed)
    {
        if (RivalSoftwareOwner(release) is not { } owner || MarketOwner(owner.Name) != seller) return null;
        if (release.ProductLine.Regions.GetValueOrDefault(region)?.LastMonth != observed) return null;
        // Use the seller’s own closed regional retail postings. Subscriptions combine starts and renewals
        // on this ledger, so use those only through the separate renewal forecast.
        if (release.Plan.Mode != SoftwareMode.Buyout) return null;
        return release.ProductLine.Regions[region].Systems.Where(row => row.Account.LastMonth == observed)
            .SelectMany(row => row.Account.LastChannelPostings).Where(post => post.Month == observed &&
                post.Kind is (SoftwareChannelKind.Boxed or SoftwareChannelKind.Store or SoftwareChannelKind.Direct or SoftwareChannelKind.Hosted))
            .Sum(post => (double)post.Gross);
    }

    private static int[] DmFirmCandidatePrices(double[] observed)
    {
        if (observed.Length == 0) return [];
        // DmFirmObserve already sorts the comparable prices for this market.
        double median = observed[observed.Length / 2];
        int low = Ticket(.85), middle = Ticket(1), high = Ticket(1.15);
        if (low == high) return [low];
        if (low == middle || middle == high) return [low, high];
        return [low, middle, high];

        int Ticket(double factor) => (int)Math.Clamp(Math.Round(median * factor), 1, ProductPricing.Max);
    }

    private double DmFirmForecastHouseholds(DmFirmMarketSlice market, SoftwareProject plan, int months)
    {
        double? spending = plan.Mode == SoftwareMode.Subscription ? market.SubscriptionSpend : market.BuyoutSpend;
        if (spending is not > 0 || market.CompatibleDevices <= 0 || months <= 0) return 0;
        double ticket = RegionalMarket.RegionalPrice(plan.Mode == SoftwareMode.Subscription ? plan.MonthlyPrice : plan.Price,
            plan.ProductLine.RegionalPrice);
        var prices = plan.Mode == SoftwareMode.Subscription ? market.SubscriptionPrices : market.BuyoutPrices;
        if (ticket <= 0 || prices.Length == 0) return 0;
        double priceFit = Math.Min(1d, RegionalMarket.PriceCoefficient(ticket / prices[prices.Length / 2]));
        double spendShare = .15 / (market.Competitors + 1);
        return Math.Min(market.CompatibleDevices, spending.Value * months * spendShare * priceFit / ticket);
    }

    private double DmFirmChannelValue(AIStudio studio, SoftwareProject plan, SoftwareSystemSupport target,
        int year, SoftwareChannelChoice choice, DmFirmMarketSlice market, string region, decimal cost, decimal cash,
        SoftwareRelease existing = null)
    {
        var quote = B03QuoteRivalSoftwareChannel(studio, plan, target, year, choice, MarketOwner(studio.Name), region, existing);
        if (quote.Reach <= 0 || cost + quote.Cost > cash) return double.NegativeInfinity;
        double households = DmFirmForecastHouseholds(market, plan, FixF23DecisionRules.Current.SoftwareSubscriptionMonths);
        return DmFirmChannelValue(plan, quote, households, region, cost);
    }

    private double DmFirmChannelValue(SoftwareProject plan, B03RivalSoftwareChannel quote,
        double households, string region, decimal cost)
    {
        double customers = households * Math.Clamp(quote.Reach, 0, 1);
        if (customers < 1) return double.NegativeInfinity;
        double ticket = RegionalMarket.RegionalPrice(plan.Mode == SoftwareMode.Subscription ? plan.MonthlyPrice : plan.Price,
            plan.ProductLine.RegionalPrice);
        double gross = customers * ticket;
        // Count at most one paid period per newly forecast household. Actual renewal is separately observed.
        double net = (gross - (double)F21RetailTax(region, GameMonth, gross)) * quote.FirstShare;
        double days = customers * 30;
        return net - SoftwareMarket.ServiceCost(plan, days, (long)customers) -
            days * FixF09SoftwareBusiness.HostingWeight(plan) * FixF09SoftwareBusiness.Rules.HostedUserDay - (double)(cost + quote.Cost);
    }

    private static readonly SoftwareMode[] DmFirmPaidModes = [SoftwareMode.Buyout, SoftwareMode.Subscription];
    private static readonly SoftwareChannelChoice[] DmFirmChannelChoices = Enum.GetValues<SoftwareChannelChoice>();

    private double DmFirmChooseChannels(AIStudio studio, SoftwareProject plan, SoftwareSystemSupport system, int year,
        DmFirmMarketSlice market, string region, decimal cost, decimal cash, SoftwareMode? onlyMode = null,
        DmFirmChannelQuotes channelQuotes = null)
    {
        double best = 0;
        SoftwareMode bestMode = plan.Mode;
        int bestTicket = 0;
        SoftwareChannelChoice bestChoice = default;
        string owner = MarketOwner(studio.Name);
        if (channelQuotes == null && ReuseSoftwareQuoteSetup() && !UseRivalToolPlanReference)
            channelQuotes = market.ChannelQuotes ??= new(this, owner, region);
        foreach (var mode in DmFirmPaidModes)
        {
            if (onlyMode.HasValue && mode != onlyMode.Value || !EraSoftwareMode(mode)) continue;
            foreach (int price in market.Tickets(mode))
            {
                plan.Mode = mode;
                DmFirmSetTicket(plan, price);
                double? households = null;
                foreach (var choice in DmFirmChannelChoices)
                {
                    var quote = channelQuotes?.Quote(studio, plan, system, year, choice) ??
                        B03QuoteRivalSoftwareChannel(studio, plan, system, year, choice, owner, region);
                    if (quote.Reach <= 0 || cost + quote.Cost > cash) continue;
                    households ??= DmFirmForecastHouseholds(market, plan, FixF23DecisionRules.Current.SoftwareSubscriptionMonths);
                    double net = DmFirmChannelValue(plan, quote, households.Value, region, cost);
                    if (net <= best) continue;
                    best = net;
                    bestMode = mode;
                    bestTicket = price;
                    bestChoice = choice;
                }
            }
        }
        if (bestTicket == 0) return double.NegativeInfinity;
        plan.Mode = bestMode;
        DmFirmSetTicket(plan, bestTicket);
        plan.ProductLine.ChannelChoice = bestChoice;
        if (plan.Genre == (int)SoftwareCategory.BusinessManagement) plan.ProductLine.ComplianceRegions.Add(region);
        return best;
    }

    private static void DmFirmSetTicket(SoftwareProject plan, int ticket)
    {
        if (plan.Mode == SoftwareMode.Subscription) plan.MonthlyPrice = ticket;
        else plan.Price = ticket;
    }

    // Scoped to one company's option enumeration, before any selected option starts.
    private sealed class DmFirmToolMarket(GameManager game, AIStudio studio)
    {
        private DmFirmShelf[] _shelves;
        private DmSurveyReportView[] _reports;
        private decimal? _wageCost, _payroll, _cash;
        private double? _baseMonths;
        private Func<string, SoftwareSystemSupport, AdaptationTarget> _readTarget;
        private DmFirmChannelQuotes _channelQuotes;
        private readonly Dictionary<(string Home, SoftwareSystemSupport Target, SoftwareCategory Category), DmFirmMarketSlice> _slices = new();
        private readonly Dictionary<(string Company, SoftwareSystemSupport Target, decimal Cash), ProductToolchainDeploymentQuote> _deployments = new();
        private readonly Dictionary<(SoftwareSystemSupport Target, string Language, int Genre, int Permission), double?> _adaptations = new();

        internal DmFirmMarketSlice Observe(string company, string home, SoftwareSystemSupport target, SoftwareCategory category,
            RivalResearchInstalledMarket installed)
        {
            var key = (home, target, category);
            if (!_slices.TryGetValue(key, out var market))
            {
                var shared = installed.Software;
                _shelves ??= shared?.Shelves() ?? game.DmFirmPublicShelves(game.GameMonth - 1);
                _reports ??= game.DmFirmDemandReports(company, game.GameMonth - 1, game.GameMonth).ToArray();
                _slices.Add(key, market = game.DmFirmObserve(home, target, category, installed, _shelves, _reports,
                    publicComparables: shared?.Comparables(home, target, category)));
            }
            return market;
        }

        internal decimal Cash() => _cash ??= game.RivalResearchAvailableCash(studio);
        internal decimal WageCost() => _wageCost ??= LanguageResearchNumbers.PersonMonthCost(game.DmFirmToolWage(studio));
        internal DmFirmChannelQuotes Channels(string home) => _channelQuotes ??= new(game, game.MarketOwner(studio.Name), home);

        internal ProductToolchainDeploymentQuote Deployment(string company, SoftwareSystemSupport target, decimal cash)
        {
            var key = (company, target, cash);
            if (!_deployments.TryGetValue(key, out var quote))
                _deployments.Add(key, quote = game.B05PreviewSoftwareDeployment(company, target,
                    _payroll ??= game.SoftwareTrainingPayroll(studio), cash, studio));
            return quote;
        }

        // All tool candidates have the same size and default effort; only the route adaptation varies.
        internal double BaseMonths(SoftwareProject plan) => _baseMonths ??=
            Enumerable.Range(0, 3).Average(stage => SoftwareProductLine.BaseProjectDays(plan, stage)) / game._calendar.MonthLength(game.GameMonth);

        internal double? Adaptation(string company, SoftwareProject plan, SoftwareSystemSupport target)
        {
            var line = plan.ProductLine;
            if (line.EngineId != null) return game.DmFirmToolAdaptation(company, plan, target);
            var key = (target, line.LanguageId, plan.Genre, line.RequiredSystemPermission);
            if (!_adaptations.TryGetValue(key, out var multiplier))
            {
                _readTarget ??= new WizardTechnology(game, company, previewDeployment: true).BuildSoftwareTargetReader(null);
                var route = _readTarget(line.LanguageId, target);
                _adaptations.Add(key, multiplier = game.DmFirmToolAdaptation(company, plan, target, route));
            }
            return multiplier;
        }
    }

    private double? DmFirmToolAdaptation(string company, SoftwareProject plan, SoftwareSystemSupport target, AdaptationTarget? route = null)
    {
        var resolved = route ?? new WizardTechnology(this, company, previewDeployment: true)
            .EcosystemSoftwareTarget(plan.ProductLine.LanguageId, plan.ProductLine.EngineId, target);
        var adaptation = new SoftwareAdaptationTarget(resolved with { Selected = true, IsMain = true }, target.MajorVersion, FixF10OsPermission(target));
        return EstimateRivalMainAdaptation(plan, adaptation);
    }

    private decimal DmFirmToolWage(AIStudio studio) => RivalResearchRoster(studio, TalentMarketDomain.Software)
        .Select(person => (decimal)person.Salary).DefaultIfEmpty((decimal)RivalRegionalStartingPay(studio)).Average();

    private double DmFirmChooseToolChannels(AIStudio studio, SoftwareProject plan, SoftwareSystemSupport target, string home,
        int year, RivalResearchInstalledMarket installed, DmFirmToolMarket toolMarket = null)
    {
        if (!DmFirmClosedObservation()) return double.NegativeInfinity;
        installed ??= new RivalResearchInstalledMarket(this, GameMonth);
        var shelves = toolMarket == null ? DmFirmPublicShelves(GameMonth - 1) : null;
        var company = RivalTechCompany(studio.Name);
        var market = toolMarket?.Observe(company, home, target, (SoftwareCategory)plan.Genre, installed) ??
            DmFirmObserve(home, target, (SoftwareCategory)plan.Genre, installed, shelves,
                DmFirmDemandReports(company, GameMonth - 1, GameMonth).ToArray());
        decimal cash = toolMarket?.Cash() ?? RivalResearchAvailableCash(studio);
        decimal wageCost = toolMarket?.WageCost() ?? LanguageResearchNumbers.PersonMonthCost(DmFirmToolWage(studio));
        var adaptation = toolMarket == null ? DmFirmToolAdaptation(company, plan, target) : toolMarket.Adaptation(company, plan, target);
        if (adaptation is not double multiplier) return double.NegativeInfinity;
        double baseMonths = toolMarket?.BaseMonths(plan) ?? Enumerable.Range(0, 3).Average(stage => SoftwareProductLine.BaseProjectDays(plan, stage)) /
            _calendar.MonthLength(GameMonth);
        decimal work = (decimal)(baseMonths * multiplier);
        var deployment = toolMarket?.Deployment(company, target, cash) ??
            B05PreviewSoftwareDeployment(company, target, SoftwareTrainingPayroll(studio), cash, studio);
        var tools = F11SoftwareToolQuote(company, plan.ProductLine);
        if (!deployment.CanDeploy || !tools.Allowed) return double.NegativeInfinity;
        return DmFirmChooseChannels(studio, plan, target, year, market, home,
            work * wageCost + deployment.Cost + tools.Cost, cash, channelQuotes: toolMarket?.Channels(home));
    }

    private Func<SoftwareRelease, string, double> DmFirmExpansionEstimator(AIStudio studio, string owner)
    {
        if (!DmFirmClosedObservation()) return (_, _) => 0;
        var installed = new RivalResearchInstalledMarket(this, GameMonth);
        var shelves = DmFirmPublicShelves(GameMonth - 1);
        string company = RivalTechCompany(studio.Name);
        var reports = DmFirmDemandReports(company, GameMonth - 1, GameMonth).ToArray();
        // Existing contracts stay on the procurement ledger. They are not a household channel margin,
        // and do not justify another acquisition forecast or a second collection.
        return (release, region) => DmFirmExpansionMargin(studio, release, owner, region, installed, shelves, reports);
    }

    private double DmFirmExpansionMargin(AIStudio studio, SoftwareRelease release, string owner, string region,
        RivalResearchInstalledMarket installed, DmFirmShelf[] shelves, DmSurveyReportView[] reports,
        Func<SoftwareSystemSupport, SoftwareCategory, DmFirmShelf[]> publicComparables = null)
    {
        var plan = release.Plan;
        if (plan.Mode is not (SoftwareMode.Buyout or SoftwareMode.Subscription) ||
            release.ProductLine.DistributionContract?.Terms is { Deal: SoftwareDeal.Sponsored } terms && terms.Region != region &&
            _calendar.Start(GameMonth) - plan.LaunchDay + 1 <= terms.Days) return 0;
        var values = new List<double>();
        var account = release.ProductLine.Regions.GetValueOrDefault(region);
        int salesMonth = Math.Max(0, GameMonth - 1);
        foreach (var system in SoftwareRuntimeTargets(release).Distinct())
        {
            var category = (SoftwareCategory)plan.Genre;
            var slice = DmFirmObserve(region, system, category, installed, shelves, reports, release, owner,
                publicComparables?.Invoke(system, category));
            var channels = SettlementSoftwareChannels(release, system, region, salesMonth, owner, null);
            if (!FixF02SoftwareOrders(release, studio)) channels = channels.Where(channel => channel.Kind == SoftwareChannelKind.Boxed).ToArray();
            double reach = Math.Clamp(channels.Sum(channel => channel.Share * channel.ReachMultiplier *
                (1 - (channel.Recipient == owner ? 0 : channel.Rate))), 0, 1);
            if (reach <= 0) continue;
            double renewals = plan.Mode == SoftwareMode.Subscription && account?.LastMonth == salesMonth ? account.Systems
                .Where(row => row.System == system).Sum(row => (double)row.Account.Subscribers) *
                (1 - SoftwareMarket.SubscriptionCancelRate(release, SoftwareMarket.CustomerApproval(release))) : 0;
            double paying = renewals + DmFirmForecastHouseholds(slice, plan, 1);
            if (paying <= 0) continue;
            double price = RegionalMarket.RegionalPrice(plan.Mode == SoftwareMode.Subscription ? plan.MonthlyPrice : plan.Price,
                plan.ProductLine.RegionalPrice);
            double gross = paying * price;
            double days = paying * 30;
            values.Add((gross - (double)F21RetailTax(region, GameMonth, gross)) * reach -
                SoftwareMarket.ServiceCost(plan, days, (long)paying) -
                days * FixF09SoftwareBusiness.HostingWeight(plan) * FixF09SoftwareBusiness.Rules.HostedUserDay);
        }
        // Runtime routes share the regional spending ceiling, so select one conservative route estimate.
        return values.DefaultIfEmpty().Max();
    }
}
