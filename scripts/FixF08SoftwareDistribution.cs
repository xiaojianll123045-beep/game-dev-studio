using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private const string SoftwarePlayerOwner = "0";

    private string SoftwareSystemOwner(string system) => MarketTechOwner(OsProjects.FindProduct(system)?.CompanyId ??
        TechAvailability.GetSystemPublisher(system));

    private AIStudio SoftwareTradingStudio(string owner, bool includeClosed = false) => string.IsNullOrEmpty(owner) || owner == SoftwarePlayerOwner ? null :
        _competitor.Studios.FirstOrDefault(studio => (studio.IsOperating || includeClosed) && MarketOwner(studio.Name) == owner);

    private decimal SoftwareTradingCash(string owner) => owner == SoftwarePlayerOwner ? (decimal)Math.Max(0, _res.Money) :
        SoftwareTradingStudio(owner) is { } studio ? studio.Wallet.Available - (decimal)studio.SeniorPayrollDue : 0;

    private bool SpendSoftwareTradingCash(string owner, long amount, string source, string detail) => amount == 0 ||
        (owner == SoftwarePlayerOwner ? _res.SpendMoney(amount, source, detail, "fix.f08.cost") :
            SoftwareTradingStudio(owner) is { } studio && TrySpendRivalResearch(studio, amount, source + "/" + detail));

    private void CreditSoftwareTradingCash(string owner, long amount, string source, string title)
    {
        if (amount <= 0) return;
        if (owner == SoftwarePlayerOwner) _res.EarnMoney(amount, source, title, "fix.f08.income", enjoinableShare: 1);
        else if (SoftwareTradingStudio(owner, includeClosed: true) is { } studio) ReceiveStudioRevenue(studio, amount, StudioCashKind.Royalty, source + "/" + title);
    }

    private bool SoftwarePlatformAvailable(SoftwareProject plan, int platform) => plan.ProductLine != null && platform == 3
        ? WorldTechnology.IsAvailable("device.Home") || WorldTechnology.IsAvailable("device.Handheld")
        : EraSoftwarePlatform(platform);

    private int? DigitalDistributionSince(int month)
    {
        int since = 0;
        string[] requirements = HasIndustryCampaign ? ["media.Digital"] : [FixedBroadbandTech, "media.Digital", "commerce.digital_payments"];
        foreach (string id in requirements)
        {
            if (!WorldTechnology.IsAvailable(id) || WorldTechnology.FirstEvidence(id) is not { } evidence || evidence.Month > month) return null;
            since = Math.Max(since, evidence.Month ?? 0);
        }
        return since;
    }

    private bool OpeningBrowserTarget(string id) => TechAvailability.IsOpeningSystemAvailable(id) &&
        FixF08SoftwareTerms.Balance.BrowserYears.TryGetValue(id, out int year) && HistoricalOpening.Contains(CampaignStartYear, year);

    private bool OpeningSoftwareStore(string id) => TechAvailability.IsOpeningSystemAvailable(id) &&
        FixF08SoftwareTerms.Balance.StoreYears.TryGetValue(id, out int year) && HistoricalOpening.Contains(CampaignStartYear, year);

    internal IReadOnlyList<SoftwareChannel> PreviewSoftwareChannels(SoftwareProject plan, SoftwareSystemSupport system,
        string region, int year, string owner, SoftwareChannelChoice? choice = null, int? platform = null, MarketDeviceForm? installedForm = null, int? salesMonth = null, bool allowOsStore = true)
    {
        var balance = FixF08SoftwareTerms.Balance;
        int selectedPlatform = platform ?? plan.Platform;
        var product = OsProjects.FindProduct(system.SystemId);
        var version = product?.FindVersion(system.MajorVersion);
        var historical = TechHistoryCatalog.Current.FindSystem(system.SystemId);
        var annual = product == null ? FindAnnualPlatform(system.SystemId, system.MajorVersion) : null;
        if (product != null && version == null || product == null && annual == null &&
            (!TechAvailability.IsSystemAvailable(system.SystemId) || historical == null)) return [];
        var forms = version?.Hardware.Select(target => target.Kind switch
        {
            OsHardwareKind.Console => MarketDeviceForm.Console,
            OsHardwareKind.Handheld => MarketDeviceForm.Handheld,
            OsHardwareKind.Phone => MarketDeviceForm.Mobile,
            _ => MarketDeviceForm.Computer
        }).Distinct().ToArray();
        if (forms == null || forms.Length == 0) forms = [annual?.DeviceForm ?? MarketSystemForm(system.SystemId, MarketDeviceForm.Computer)];
        if (installedForm is { } formAtSale) forms = forms.Where(form => form == formAtSale).ToArray();
        int monthAtSale = salesMonth ?? GameMonth;
        int? digitalSince = DigitalDistributionSince(monthAtSale);
        bool browser = balance.BrowserLanguages.Contains(plan.ProductLine is { } tech ? SoftwareProductLine.DevelopmentLanguage(tech, system) : null, StringComparer.OrdinalIgnoreCase) &&
            EraSoftwarePlatform(2) && (WorldTechnology.FirstEvidence("browser")?.Month ?? 0) <= monthAtSale &&
            (version?.Quality?.Compatibility > 0 || OpeningBrowserTarget(system.SystemId));
        if (!SoftwarePlatformAvailable(plan, selectedPlatform)) return [];
        if (!forms.Any(form => FixF08SoftwareTerms.Matches(selectedPlatform, form, browser))) return [];
        forms = forms.Where(form => FixF08SoftwareTerms.Matches(selectedPlatform, form, browser)).ToArray();
        bool computer = forms.Contains(MarketDeviceForm.Computer);
        bool console = forms.Any(form => form is MarketDeviceForm.Console or MarketDeviceForm.Handheld);
        var selected = choice ?? plan.ProductLine?.ChannelChoice ?? SoftwareChannelChoice.Automatic;
        bool web = selectedPlatform == 2;
        bool allowBox = !web && selectedPlatform != 1 && (computer || console) && plan.Mode == SoftwareMode.Buyout;
        string storeOwner = SoftwareSystemOwner(system.SystemId);
        int? storeSince = product?.SoftwareStoreOpenedMonth ?? (OpeningSoftwareStore(system.SystemId) ? 0 : (int?)null);
        bool hasStore = !web && digitalSince.HasValue && storeSince <= monthAtSale;
        if (storeOwner != null && storeOwner != SoftwarePlayerOwner && SoftwareTradingStudio(storeOwner) == null) hasStore = false;
        var terms = version is { SupportEndedMonth: null } &&
            (version.StoreTermsEffectiveMonth == null || version.StoreTermsEffectiveMonth <= (salesMonth ?? GameMonth)) ? version.StoreTerms : null;
        if (terms != null && (product.SoftwareStoreOpenedMonth ?? GameMonth) <= (salesMonth ?? GameMonth))
            hasStore = !web && digitalSince.HasValue && storeSince <= monthAtSale && (storeOwner == SoftwarePlayerOwner || SoftwareTradingStudio(storeOwner) != null);
        if (!allowOsStore || version?.U05StoreClosed == true || version?.SupportEndedMonth <= (salesMonth ?? GameMonth)) hasStore = false;
        double rate = balance.StoreRate, renewalRate = balance.RenewalRate;
        double? networkCommission = hasStore ? PlatformNetworkCommission(system.SystemId, product?.CompanyId, monthAtSale) : null;
        double? commission = networkCommission ?? terms?.Commission;
        string company = owner == SoftwarePlayerOwner ? TechAvailabilityState.PlayerCompanyId :
            SoftwareTradingStudio(owner) is { } studio ? CompetitorAI.IndustryStudioId(studio) : null;
        if (!web && product != null && company != null && storeOwner != owner)
        {
            int month = salesMonth ?? GameMonth;
            var market = new PressureMarketKey(region, forms[0].ToString(), "system");
            var effects = B09LicenseEffects(B06OsPressureProduct(product, version), PressureRecipient(company, PressureProductKind.System), month, market);
            if (!effects.CanLicense || effects.ApprovalMonth != null) return [];
            rate = effects.RoyaltyPercent((commission ?? rate) * 100) / 100;
            renewalRate = effects.RoyaltyPercent((commission ?? renewalRate) * 100) / 100;
        }
        else if (commission.HasValue) rate = renewalRate = commission.Value;
        // Third-party mobile and console storefronts are the distribution gate for their native packages.
        bool allowDirect = web || (computer && selectedPlatform is 0 or 4 && (digitalSince.HasValue || plan.Mode == SoftwareMode.Free));
        if (selected == SoftwareChannelChoice.Boxed) { hasStore = false; allowDirect = false; }
        if (selected == SoftwareChannelChoice.Store) { allowBox = false; allowDirect = false; }
        if (selected == SoftwareChannelChoice.Direct) { allowBox = false; hasStore = false; }
        int? channelSince = allowDirect ? digitalSince : hasStore ? Math.Max(digitalSince.Value, storeSince.Value) : null;
        double box = !allowBox ? 0 : channelSince is int first
            ? Math.Clamp(1 - (monthAtSale - first) / (12d * Math.Max(1, balance.DigitalTransitionYears)), 0, 1) : 1;
        var channels = new List<SoftwareChannel>();
        if (box > 0)
        {
            var area = OpeningRegionalRules.Regions.FirstOrDefault(r => r.Id == region);
            var dealer = area == null || !HasIndustryCampaign ? null : ActiveRegionalPublisher(area);
            var award = HasIndustryCampaign ? ActiveSoftwareShelf(owner, plan.DesktopId, region, salesMonth ?? GameMonth) : null;
            string recipient = award?.Dealer ?? (dealer == null ? null : MarketOwner(dealer.Name));
            channels.Add(new(SoftwareChannelKind.Boxed, recipient, recipient == null ? "retail/" + region : null,
                balance.BoxRate, balance.BoxRate, box, IndustryDistributionState.DealerTerm(region), balance.BoxLaunch,
                award == null ? 1 : 1 + balance.ShelfReachBonus));
        }
        double share = box < 1 && hasStore ? (1 - box) * (terms?.Reach ?? 1) : 0;
        if (share > 0)
        {
            bool own = storeOwner != null && storeOwner == owner;
            channels.Add(new(SoftwareChannelKind.Store, storeOwner, storeOwner == null ? balance.StoreVendors.GetValueOrDefault(system.SystemId) : null,
                own ? 0 : rate, own ? 0 : renewalRate, share, 0,
                own ? 0 : balance.StoreLaunch, VersionStore: terms != null || networkCommission.HasValue)
                { B03SystemId = system.SystemId, B03Platform = selectedPlatform });
        }
        if (box + share < 1 && allowDirect)
            channels.Add(new(SoftwareChannelKind.Direct, null, "payments/" + region, balance.DirectRate, balance.DirectRate, 1 - box - share, 0, balance.DirectLaunch));
        if (!HasIndustryCampaign) return channels;
        // Product capability and platform approval are still checked above. This caps the buyers actually
        // reachable by each route; boxed copies remain usable offline unless the product is a web service.
        int networkMonth = salesMonth.HasValue ? monthAtSale + 1 : monthAtSale;
        InternetUse use = web ? InternetUse.Web : InternetUse.Download;
        var network = _closingMonth ? DmFirmSoftwareChannelNetwork(region, networkMonth, use) : InternetProductReach(region, networkMonth, use);
        double digitalReach = plan.Mode == SoftwareMode.Ads || plan.Mode == SoftwareMode.Free
            ? network.ConnectedDeviceShare : network.PaidDeviceShare;
        double preferredDigital = channels.Where(c => c.Kind != SoftwareChannelKind.Boxed).Sum(c => c.Share);
        double deliveredDigital = Math.Min(preferredDigital, digitalReach);
        double scale = preferredDigital > 0 ? deliveredDigital / preferredDigital : 0;
        return channels.Select(c => c.Kind == SoftwareChannelKind.Boxed
                ? c with { Share = selected == SoftwareChannelChoice.Automatic ? Math.Max(c.Share, 1 - deliveredDigital) : c.Share }
                : c with { Share = c.Share * scale }).Where(c => c.Share > 0).ToArray();
    }

    private IReadOnlyList<SoftwareChannel> SettlementSoftwareChannels(SoftwareRelease release, SoftwareSystemSupport system,
        string region, int salesMonth, string owner, MarketDeviceForm? form, SoftwareChannelChoice? choice = null)
    {
        int year = CalendarYearAt(salesMonth);
        var channels = PreviewSoftwareChannels(release.Plan, system, region, year, owner, choice, installedForm: form, salesMonth: salesMonth, allowOsStore: release.ProductLine.AllowOsStore != false);
        if (channels.Count > 0 || release.ProductLine.LaunchCost > 0 || choice != null || release.Plan.Platform == 2 ||
            release.Plan.ProductLine?.ChannelChoice is SoftwareChannelChoice.Store or SoftwareChannelChoice.Direct) return channels;
        // Earlier releases had only a project platform label. Recover a feasible route from the actual target.
        foreach (int platform in new[] { 0, 1, 3, 4 })
        {
            if (platform == release.Plan.Platform) continue;
            channels = PreviewSoftwareChannels(release.Plan, system, region, year, owner, SoftwareChannelChoice.Automatic,
                platform, form, salesMonth, release.ProductLine.AllowOsStore != false);
            if (channels.Count > 0) return channels;
        }
        return [];
    }

    internal (long Cost, string Block) PreviewSoftwareStore(string systemId) =>
        PreviewSoftwareStoreFor(OsProjects.FindProduct(systemId), SoftwarePlayerOwner);

    private (long Cost, string Block) PreviewSoftwareStoreFor(OsProduct product, string owner)
    {
        long cost = FixF08SoftwareTerms.Balance.StoreSetup;
        if (product?.LatestVersion is not { SupportEndedMonth: null } || SoftwareSystemOwner(product.Id) != owner || !DigitalStoreAvailable ||
            product.SoftwareStoreOpenedMonth != null || OpeningSoftwareStore(product.Id))
            return (cost, Loc.Tr("fix.f08.channel"));
        return (cost, SoftwareTradingCash(owner) >= cost ? "" : Loc.Tr("fix.f08.funds"));
    }

    internal bool TryOpenSoftwareStore(string systemId) => OpenSoftwareStoreFor(OsProjects.FindProduct(systemId), SoftwarePlayerOwner);

    private bool OpenSoftwareStoreFor(OsProduct product, string owner)
    {
        var quote = PreviewSoftwareStoreFor(product, owner);
        if (ModDecisionReadOnly || quote.Block.Length != 0 ||
            !SpendSoftwareTradingCash(owner, quote.Cost, "software_store", product.Name)) return false;
        product.SoftwareStoreOpenedMonth = GameMonth;
        return true;
    }

    private void OpenRivalSoftwareStores(int month)
    {
        if (!DigitalStoreAvailable) return;
        foreach (var product in OsProjects.Products.Where(p => p.SoftwareStoreOpenedMonth == null && p.LatestVersion != null))
        {
            string owner = SoftwareSystemOwner(product.Id);
            if (SoftwareTradingStudio(owner) == null) continue;
            var quote = PreviewSoftwareStoreFor(product, owner);
            if (quote.Block.Length != 0) continue;
            double devices = RegionalMarket.Regions.Sum(region => ReadHardwareSystemMarket(product.Id, null, region, month).ActiveUnits);
            var balance = FixF08SoftwareTerms.Balance;
            if (devices * balance.StoreSetupExpectedSpend * balance.StoreRate >= quote.Cost) OpenSoftwareStoreFor(product, owner);
        }
    }

    internal string SoftwareChannelBlock(SoftwareProject plan, SoftwareChannelChoice? choice = null, int? platform = null)
    {
        if (plan.ProductLine == null) return "";
        return plan.ProductLine.Targets.Count > 0 && plan.ProductLine.Targets.All(target =>
            PreviewSoftwareChannels(plan, target, HomeRegion, SoftwareYear, SoftwarePlayerOwner, choice, platform).Count > 0)
            ? "" : Loc.Tr("fix.f08.channel");
    }

    internal bool TrySetSoftwareChannels(SoftwareProject plan, int platform, SoftwareChannelChoice choice)
    {
        if (ModDecisionReadOnly || plan?.ProductLine == null || !Enum.IsDefined(choice) ||
            (plan != _software.Draft && !SoftwareCanConfigureRelease(plan)) ||
            SoftwareChannelBlock(plan, choice, platform).Length > 0) return false;
        plan.Platform = platform;
        plan.ProductLine.ChannelChoice = choice;
        return true;
    }

    private double ChooseRivalSoftwareChannels(AIStudio studio, SoftwareProject plan, int year,
        RivalResearchInstalledMarket installedMarket)
    {
        string owner = MarketOwner(studio.Name);
        if (owner == null) return double.NegativeInfinity;
        string home = StudioOfficeRegion(studio) ?? HomeRegion;
        var target = plan.ProductLine.Targets[0];
        if (IsSoftwareSpecialist(studio)) return DmFirmChooseToolChannels(studio, plan, target, home, year, installedMarket);
        var install = installedMarket?.Read(home, target) ?? ReadInstalledMarket();
        var rules = FixF08SoftwareTerms.Balance;
        double visits = Math.Max(1, install.Active / 54 + install.New);

        (double Active, long New) ReadInstalledMarket()
        {
            var market = ReadHardwareSystemMarket(target.SystemId, target.MajorVersion, home, GameMonth);
            return (market.ActiveUnits, market.NewUnits);
        }
        decimal cash = SoftwareTradingCash(owner);
        var modes = new[] { SoftwareMode.Buyout, SoftwareMode.Subscription }.Where(EraSoftwareMode);
        var choices = from mode in modes
                      let commercial = plan.LaunchPreview(plan.LaunchDay)
                      let modePlan = SetMode(commercial, mode)
                      from platform in Enumerable.Range(0, 5)
                      from choice in Enum.GetValues<SoftwareChannelChoice>()
                      let routes = PreviewSoftwareChannels(modePlan, target, home, year, owner, choice, platform)
                      where routes.Count > 0
                      let cost = B03SoftwareDistributionCost(routes, platform, year, studio)
                      where cost <= cash
                      let expected = visits * B03SoftwareChannelProceeds(modePlan, routes, owner, rules.AiSubscriptionCycles) - cost
                      orderby expected descending, platform, choice
                      select new { Platform = platform, Choice = choice, Mode = mode, Net = expected };
        var best = choices.FirstOrDefault();
        if (best == null) return double.NegativeInfinity;
        plan.Platform = best.Platform;
        plan.Mode = best.Mode;
        plan.ProductLine.ChannelChoice = best.Choice;
        if (plan.Genre == (int)SoftwareCategory.BusinessManagement) plan.ProductLine.ComplianceRegions.Add(home);
        return best.Net;

        static SoftwareProject SetMode(SoftwareProject plan, SoftwareMode mode)
        {
            plan.Mode = mode;
            return plan;
        }
    }

    private SoftwareLaunchQuote PreviewRivalSoftwareLaunch(AIStudio studio, SoftwareRelease release, string owner)
    {
        string home = StudioOfficeRegion(studio) ?? HomeRegion;
        var plan = release.Plan;
        plan.Deal = SoftwareDeal.Self;
        var self = PreviewSoftwareLaunchFor(plan, owner, home, release.Rating, studio: studio);
        if (!self.Allowed || RegionalMarket.Regions.Any(region => region != home &&
            MarketChannelOpen(owner, MarketChannelKind.Software, region, GameMonth, home))) return self;
        var rules = FixF08SoftwareTerms.Balance;
        double audience = plan.ProductLine.Targets.Sum(system =>
            ReadHardwareSystemMarket(system.SystemId, system.MajorVersion, home, GameMonth).ActiveUnits);
        var category = (SoftwareCategory)plan.Genre;
        double adoption = B04SoftwareAdoption(category, home, GameMonth, release.Rating) *
            (category == SoftwareCategory.Communications ? FixF10ConnectedShare(home, GameMonth) : 1);
        if (audience * adoption * rules.SponsorDays / (54 * 30) < rules.SponsorUsers * rules.AiSponsorConfidence) return self;
        plan.Deal = SoftwareDeal.Sponsored;
        var sponsored = PreviewSoftwareLaunchFor(plan, owner, home, release.Rating, studio: studio);
        if (sponsored.Allowed) return sponsored;
        plan.Deal = SoftwareDeal.Self;
        return self;
    }

    private void MaintainRivalSoftwareCompliance(SoftwareRelease release, string owner, string home, int month)
    {
        var plan = release.Plan.ProductLine;
        foreach (string region in RegionalMarket.Regions.Where(region => region != home))
        {
            if (plan.ComplianceProjects.TryGetValue(region, out var review) && review.PaidThroughMonth > month + 1) continue;
            var quote = PreviewSoftwareComplianceFor(release, region, owner, home, month);
            if (!quote.Allowed) continue;
            double devices = release.ProductLine.SupportedSystems.Sum(system =>
                ReadHardwareSystemMarket(system.SystemId, system.MajorVersion, region, month).ActiveUnits);
            double sales = devices * B04SoftwareAdoption(SoftwareCategory.BusinessManagement, region, month, release.Rating) / 54;
            if (sales * (release.Plan.Mode == SoftwareMode.Subscription ? release.Plan.MonthlyPrice : release.Plan.Price / 12d) *
                FixF08SoftwareTerms.Balance.ComplianceAuditMonths >= quote.Cost)
                FundSoftwareCompliance(release, region, owner, home, month);
        }
    }

    internal IReadOnlyList<SoftwareDealTerms> PreviewSoftwareDeals(SoftwareProject plan) =>
        SoftwareDealsFor(plan, SoftwarePlayerOwner, HomeRegion, SoftwareMarket.Rating(plan)).ToArray();

    private IEnumerable<SoftwareDealTerms> SoftwareDealsFor(SoftwareProject plan, string owner, string region, int rating)
    {
        if (plan.Deal == SoftwareDeal.Self || plan.ProductLine == null) return [];
        var rules = FixF08SoftwareTerms.Balance;
        bool sponsor = plan.Deal == SoftwareDeal.Sponsored;
        if (sponsor && rating < rules.SponsorRating) return [];
        long advance = sponsor ? rules.SponsorAmount : plan.Deal == SoftwareDeal.Guarantee ? rules.GuaranteeAmount : 0;
        return _competitor.Studios.Where(s => s.IsOperating && (StudioOfficeRegion(s) ?? HomeRegion) == region)
            .Select(s => (Studio: s, Owner: MarketOwner(s.Name)))
            .Where(s => s.Owner != null && s.Owner != owner &&
                SoftwareTradingCash(s.Owner) * (sponsor ? rules.SponsorCashFraction : 1) >= advance)
            .OrderByDescending(s => s.Studio.Reputation).ThenBy(s => s.Owner, StringComparer.Ordinal)
            .Select(s => plan.Deal switch
            {
                SoftwareDeal.Sponsored => new SoftwareDealTerms(plan.Deal, s.Owner, s.Studio.Name, region, advance, 0, 0, rules.SponsorDays, rules.SponsorUsers),
                SoftwareDeal.Guarantee => new(plan.Deal, s.Owner, s.Studio.Name, region, advance, rules.GuaranteeRate, rules.GuaranteeReach, rules.GuaranteeDays, 0),
                _ => new(plan.Deal, s.Owner, s.Studio.Name, region, 0, rules.JointRate, rules.JointReach, rules.JointDays, 0)
            });
    }

    internal SoftwareLaunchQuote PreviewSoftwareLaunch(SoftwareProject plan, string sponsor = null) =>
        PreviewSoftwareLaunchFor(plan, SoftwarePlayerOwner, HomeRegion, SoftwareMarket.Rating(plan), sponsor ?? plan.SoftwareLaunchPartner);

    private SoftwareLaunchQuote PreviewSoftwareLaunchFor(SoftwareProject plan, string owner, string home, int rating, string partner = null, AIStudio studio = null, bool remediation = false, bool skipReview = false)
    {
        var channels = plan.ProductLine?.Targets.Select(target => PreviewSoftwareChannels(plan, target, home, SoftwareYear, owner)).ToArray();
        if (channels != null && (channels.Length == 0 || channels.Any(options => options.Count == 0)))
            return new(0, null, [], Loc.Tr("fix.f08.channel"));
        var distinct = channels?.SelectMany(options => options).DistinctBy(B03SoftwareChannelKey).ToArray() ?? [];
        long cost = distinct.Sum(c => (long)c.LaunchCost);
        var terms = SoftwareDealsFor(plan, owner, home, rating).FirstOrDefault(offer => partner == null || partner == offer.Partner);
        if (plan.Deal != SoftwareDeal.Self && terms == null && (plan.ProductLine != null || plan.Deal == SoftwareDeal.Sponsored))
            return new(cost, null, distinct, Loc.Tr("fix.f08.deal"));
        if (terms?.Deal == SoftwareDeal.Sponsored) cost += FixF08SoftwareTerms.Balance.SponsorActivationCost;
        var reviews = skipReview ? [] : B03SoftwareLaunchReviews(plan, distinct, remediation, studio);
        var enrollments = reviews.Select(B03SoftwareRenewal).OfType<FixF02Enrollment>().ToArray();
        var quote = new SoftwareLaunchQuote(cost, terms, distinct, "")
        {
            B03Reviews = reviews, ReviewMonth = GameMonth, B03LegacyScheduled = skipReview, Renewal = enrollments.Sum(F02Annual)
        };
        string blocked = reviews.FirstOrDefault(review => review.Status != FixF02ReviewStatus.Pending && review.BlockKey != null)?.BlockKey;
        if (blocked == null && quote.NeedsSubmission && !quote.B03Submissions.Any()) blocked = FixF02Text.Key("pending");
        if (blocked == null && enrollments.Any(account => !account.AutoRenew)) blocked = FixF02Text.Key("required");
        if (blocked != null) return quote with { Block = Loc.Tr(blocked) };
        decimal cash = studio != null || owner == SoftwarePlayerOwner
            ? Math.Min(SoftwareTradingCash(owner), F02Cash(studio)) : SoftwareTradingCash(owner);
        return cash >= quote.OperationCost ? quote : quote with { Block = Loc.Tr("fix.f08.funds") };
    }

    private bool CommitSoftwareLaunch(SoftwareRelease release, SoftwareLaunchQuote quote, string owner)
    {
        if (!quote.Allowed || quote.NeedsSubmission || ModDecisionReadOnly || quote.B03Reviews.Any(review => review.FindingKey != null) ||
            SoftwareTradingCash(owner) < quote.PublishCost) return false;
        var terms = quote.Deal;
        string id = release.Plan.DesktopId;
        bool advanced = terms is { Advance: > 0 };
        if (advanced && (terms.Partner == owner || SoftwareTradingCash(terms.Partner) < terms.Advance)) return false;
        if (advanced && !SpendSoftwareTradingCash(terms.Partner, terms.Advance, "software_deal", id)) return false;
        if (!SpendSoftwareTradingCash(owner, quote.PublishCost, "software_launch", release.Plan.Name))
        {
            if (advanced) CreditSoftwareTradingCash(terms.Partner, terms.Advance, "software_deal_return", id);
            return false;
        }
        B03CommitSoftwareLaunchReviews(release, quote);
        foreach (var channel in quote.Channels.Where(channel => channel.Kind == SoftwareChannelKind.Store))
            CreditSoftwareTradingCash(channel.Recipient, channel.LaunchCost, "software_channel", release.Plan.Name);
        if (release.ProductLine == null) return true;
        release.ProductLine.LaunchCost = quote.Cost;
        release.Guarantee = 0;
        if (terms != null) release.ProductLine.DistributionContract = new() { Terms = terms };
        if (terms?.Deal == SoftwareDeal.Guarantee) release.Guarantee = terms.Advance;
        return true;
    }

    private SoftwareDealTerms SoftwareRegionalDeal(SoftwareRelease release)
    {
        if (release.ProductLine.DistributionContract is { } signed) return signed.Terms;
        var rules = FixF08SoftwareTerms.Balance;
        return release.Plan.Deal switch
        {
            SoftwareDeal.Guarantee => new(SoftwareDeal.Guarantee, null, null, null, 0, rules.GuaranteeRate, rules.GuaranteeReach, rules.GuaranteeDays, 0),
            SoftwareDeal.Joint => new(SoftwareDeal.Joint, null, null, null, 0, rules.JointRate, rules.JointReach, rules.JointDays, 0),
            _ => null
        };
    }

    private long CloseSoftwareSponsorship(SoftwareRelease release, int closeDay, int age, int days, long qualified)
    {
        if (release.ProductLine.DistributionContract is not { Closed: false, Terms.Deal: SoftwareDeal.Sponsored } contract) return 0;
        var terms = contract.Terms;
        contract.QualifiedUsers += (long)Math.Floor(qualified * (double)FixF08SoftwareTerms.ContractDays(age, days, terms.Days) / days);
        if (contract.QualifiedUsers >= terms.RequiredUsers)
        {
            contract.Closed = true;
            release.Guarantee = terms.Advance;
            return terms.Advance;
        }
        if (closeDay - release.Plan.LaunchDay + 1 >= terms.Days || release.ProductLine.Retired)
            CancelSoftwareSponsorship(release);
        return 0;
    }

    private void CancelSoftwareSponsorship(SoftwareRelease release)
    {
        if (release.ProductLine?.DistributionContract is not { Closed: false, Terms.Deal: SoftwareDeal.Sponsored } contract) return;
        contract.Closed = true;
        CreditSoftwareTradingCash(contract.Terms.Partner, contract.Terms.Advance, "software_deal_return", release.Plan.DesktopId);
    }

    internal SoftwareComplianceQuote PreviewSoftwareCompliance(SoftwareRelease release, string region) =>
        PreviewSoftwareComplianceFor(release, region, SoftwarePlayerOwner, HomeRegion, GameMonth);

    private SoftwareComplianceQuote PreviewSoftwareComplianceFor(SoftwareRelease release, string region, string owner, string home, int month)
    {
        var rules = FixF08SoftwareTerms.Balance;
        if (release?.ProductLine == null || release.Plan.Genre != (int)SoftwareCategory.BusinessManagement || region == home ||
            release.ProductLine.Retired || !RegionalMarket.Regions.Contains(region) ||
            !MarketChannelOpen(owner, MarketChannelKind.Software, region, month, home))
            return new(0, 0, 0, 0, Loc.Tr("fix.f08.compliance"));
        bool exists = release.Plan.ProductLine.ComplianceProjects.TryGetValue(region, out var prior);
        if (exists && prior.PaidThroughMonth >= month + rules.ComplianceAuditMonths)
            return new(0, prior.ReadyMonth, rules.ComplianceMaintenance, prior.PaidThroughMonth, Loc.Tr("fix.f08.compliance"));
        int ready = exists ? prior.ReadyMonth : month + rules.ComplianceMonths;
        int paidThrough = Math.Max(ready, month) + rules.ComplianceAuditMonths - 1;
        int unpaidMonths = paidThrough - Math.Max(Math.Max(ready, month) - 1, prior?.PaidThroughMonth ?? -1);
        long cost = (exists ? 0 : rules.ComplianceSetup) + (long)rules.ComplianceMaintenance * unpaidMonths;
        return new(cost, ready, rules.ComplianceMaintenance, paidThrough,
            SoftwareTradingCash(owner) >= cost ? "" : Loc.Tr("fix.f08.funds"));
    }

    internal bool TryStartSoftwareCompliance(SoftwareRelease release, string region) => !ModDecisionReadOnly &&
        _software.Library.Contains(release) && FundSoftwareCompliance(release, region, SoftwarePlayerOwner, HomeRegion, GameMonth);

    private bool FundSoftwareCompliance(SoftwareRelease release, string region, string owner, string home, int month)
    {
        var quote = PreviewSoftwareComplianceFor(release, region, owner, home, month);
        if (!quote.Allowed || quote.Cost <= 0 || !SpendSoftwareTradingCash(owner, quote.Cost, "software_compliance", release.Plan.Name)) return false;
        release.Plan.ProductLine.ComplianceProjects[region] = new(quote.ReadyMonth, quote.PaidThroughMonth);
        release.ProductLine.ComplianceCost += quote.Cost;
        return true;
    }
}
