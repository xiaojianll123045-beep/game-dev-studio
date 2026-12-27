using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameProject
{
    internal GameSalesAccount Market { get; set; }
    private int _sold;
    public int Sales
    {
        get => _sold;
        set
        {
            // Older events and mods express demand changes as Sales *= multiplier. A decision
            // made after settlement changes future orders, never a receipt already in the bank.
            if (Market == null) _sold = Math.Max(0, value);
            else if (_sold > 0) Market.EventDemand = Math.Clamp(Market.EventDemand * Math.Max(0, value) / _sold, 0, 10);
        }
    }
    internal void SetBookedUnits(int units) => _sold = units;
}

internal sealed record GameSalesFactor(string Key, double Value);
internal sealed partial record GameSalesReceipt(int Month, int Age, double Share, double Reputation, double Season,
    int Rivals, double Competition, double Editions, double Promotion, double Generation, int Units, double Gross, float Net, string CompetingEdition, double PlatformOverlap, int Refunds = 0,
    double MarketIntent = 1, double StudioIntent = 1, double SocialReach = 1, double PurchasePrice = 0, double DeferredShare = 0, IndustryReceiptAudit Audit = null, IndustryTargetReceipt Target = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StudioChannelOrder StudioChannel { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GameReleasePriceTerms Pricing { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int PreorderUnits { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal int ConsumerPreorderOverlap { get; init; }
    public List<GameRegionTrade> RegionalTrades { get; init; }
}
internal sealed record RegionalGameSalesReceipt(int Month, int Units, double Gross, float Net);
internal sealed record GameSalesEdition(string Source, Platform SourcePlatform, double Unserved, double Ceiling);
internal sealed partial class GameSalesAccount
{
    public double Demand { get; set; } // Reference units over a neutral release window, before month-specific factors.
    public double? DiscoveryDemand { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool F04PortAudience { get; set; }
    public double LaunchAdBudget { get; set; }
    public List<GameRegionalAdPlan> RegionAdPlans { get; set; } = new();
    public Dictionary<string, RegionalPriceTier> RegionPriceTiers { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, RegionalMarketWaitState> RegionWaiting { get; set; } = new(StringComparer.Ordinal);
    public double UnitValue { get; set; } // Launch terms used as the conversion and legacy-save baseline.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ReviewBeforePrice { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<GameReleasePricePlan> PricePlans { get; set; }
    public double ReferencePrice { get; set; }
    public double BaseReferencePrice { get; set; }
    public double DistributionCapacity { get; set; }
    public double LaunchMarketFactor { get; set; } = 1;
    public IndustrySalesCash Posted { get; set; }
    public double EventDemand { get; set; } = 1;
    public double Gross { get; set; }
    public int LastMonth { get; set; } = -1;
    public GameSalesEdition Edition { get; set; }
    public bool Legacy { get; set; }
    public List<GameSalesFactor> Factors { get; set; } = new();
    public List<GameSalesReceipt> Receipts { get; set; } = new();
    public List<RegionalGameSalesReceipt> RegionalReceipts { get; set; } = new();
}

public partial class GameDevManager
{
    internal static bool IsMarketEdition(GameProject p) => p.PostRelease is PostReleaseType.None or PostReleaseType.Sequel
        or PostReleaseType.Remaster or PostReleaseType.Port or PostReleaseType.GameOfTheYear;

    internal static double StoreShare(Platform platform)
    {
        return QuoteStoreShare(platform, BaseStoreShare(platform));
    }

    private static double QuoteStoreShare(Platform platform, double retained) =>
        GameplayInterceptors.Listening("game.store_share")
            ? GameplayInterceptors.Number("game.store_share", new() { ["platform"] = platform.ToString() }, () => retained, 0, 1)
            : retained;

    private static double BaseStoreShare(Platform platform) => platform switch
    {
        Platform.Console => .65, Platform.Mobile => .60, Platform.All => .55, _ => .70
    };

    // Fraction of the target storefront's customers who also shop on the other platform.
    internal static double AudienceOverlap(Platform target, Platform other) => (target, other) switch
    {
        (_, Platform.All) => 1, _ when target == other => 1,
        (Platform.All, Platform.PC) => .45, (Platform.All, Platform.Console) => .50, (Platform.All, _) => .55,
        (Platform.PC, Platform.Console) or (Platform.Console, Platform.PC) => .45,
        _ => .22
    };

    internal static double FairPrice(GameProject p, double score)
    {
        if (!GameplayInterceptors.Listening("game.fair_price")) return BaseFairPrice(p, score);
        return (double)GameplayInterceptors.Number("game.fair_price", new() { ["p"] = p?.Name ?? "", ["score"] = score },
            () => BaseFairPrice(p, score), 0.01, 1000000);
    }

    private static double BaseFairPrice(GameProject p, double score) =>
        (15 + 25 * Math.Clamp((score - 20) / 60, 0, 1) + 20 * p.Scale) * (p.Platform == Platform.Mobile ? .65 : 1);

    internal static int PriceReviewAdjustment(int score, double price, double referencePrice)
    {
        const int maxPercent = 58;
        double difference = (referencePrice - price) / (referencePrice + price);
        // A bargain can recover only part of the headroom to 100. A poor game still needs quality.
        int room = difference > 0 ? Math.Min(score, GameProject.MaxScore - score) : score;
        int maxPoints = room * maxPercent / 100;
        int points = (int)Math.Round(difference * room * maxPercent / 100, MidpointRounding.AwayFromZero);
        return Math.Clamp(points, -maxPoints, maxPoints);
    }

    internal static double PriceConversion(GameProject p, double fairPrice)
    {
        if (p.PriceModel == PriceModel.Free) return GameReleasePricing.FreeConversion(p.AdIntensity);
        return PaidPriceConversion(p.OriginalListPrice, fairPrice);
    }

    internal static double PaidPriceConversion(double price, double fairPrice)
    {
        double ratio = Math.Max(0, price) / Math.Max(.01, fairPrice);
        return RegionalMarket.PriceCoefficient(ratio);
    }

    private static double AudienceFit(GameProject p, GameGenre? genre)
    {
        if (!GameplayInterceptors.Listening("game.audience_fit")) return BaseAudienceFit(p, genre);
        return (double)GameplayInterceptors.Number("game.audience_fit", new() { ["p"] = p?.Name ?? "" },
            () => BaseAudienceFit(p, genre), 0, 10);
    }

    private static double BaseAudienceFit(GameProject p, GameGenre? genre)
    {
        // Mobile leans toward accessible visuals, consoles toward play and story. Social
        // features compete for attention only on a game that actually ships online services.
        double casual = p.Platform switch { Platform.Mobile => .60, Platform.Console => .25, _ => .35 };
        double story = genre is GameGenre.RPG or GameGenre.AVG or GameGenre.VIS ? .30 : .12;
        double social = p.OnlineServices ? .16 : 0;
        double core = 1 - casual - story;
        double appeal = (1-social) * (core * (.7*p.EffectiveGameplayScore + .3*p.StabilityScore) +
            casual * (.6*p.GraphicsScore + .4*p.EffectiveGameplayScore) + story * (.7*p.StoryScore + .3*p.AudioScore)) + social*p.NetworkScore;
        double focus = (p.F06DeliveredDesign ?? p.DesignProfile)?.Select(v => Math.Max(0, v - .45)).Sum() ?? 0;
        return Math.Clamp(.78 + appeal / 180 - .35 * focus, .6, 1.4);
    }

    internal static double PaidDiscoveryShare(double discovery, double following)
    {
        double wordOfMouth = Math.Clamp((discovery - 65) / 35, 0, 1);
        double fanShare = Math.Max(0, following) / (Math.Max(0, following) + 20_000);
        // The new floor fades out for famous studios and for maximum word of mouth.
        double buzz = wordOfMouth * wordOfMouth;
        return .04 + .26 * buzz + .70 * fanShare + .10 * (1 - buzz) * (1 - fanShare);
    }

    private GameSalesAccount LaunchAudience(GameProject p, int noveltyFans, FanManager fans, MarketTrendManager trends, double referencePrice, StudioGameSeller seller, OfficeFirm office = null) =>
        BuildLaunchAudience(p, noveltyFans, fans, trends, referencePrice, seller, office);

    private GameSalesAccount BuildLaunchAudience(GameProject p, int noveltyFans, FanManager fans, MarketTrendManager trends,
        double referencePrice, StudioGameSeller seller, OfficeFirm office = null, double? previewReview = null)
    {
        int TotalFans() => office?.OfficeFans() ?? seller?.Owner.Fans ?? fans?.TotalFans ?? 0;
        var classification = seller?.Classification ?? new WorldAnnualGameClassification(p.Genre, p.Theme, null);
        double score = previewReview ?? p.ReleaseReviewScore;
        var studio = office?.OfficeAudience() ?? seller?.Audience() ?? AudienceProfile();
        int month = _gm.GameMonth;
        var period = _gm.MarketPeriodAt(month);
        long outsidePromotion = seller?.Promotion ?? _gm.F17PlayerPromotion(p);
        double fundedBudget = Math.Min(p.PlannedMarketingBudget, p.TrackedMarketingSpend ?? p.PlannedMarketingBudget) + outsidePromotion;
        double capacity = period?.Rules.SoftwareCapacity((p.TrackedMarketingSpend ?? 0) + outsidePromotion + p.GaragePublisherPromotion, TotalFans(), p.DevelopmentCost + p.GaragePublisherPromotion) ?? 0;
        double marketIntent = period?.Reachable(capacity) ?? StudioAudience.MarketIntent(month);
        double willingness = referencePrice * _gm.MarketPriceAt(month) * studio.PricePremium;
        var a = new GameSalesAccount { DistributionCapacity = capacity, ReferencePrice = willingness, BaseReferencePrice = referencePrice,
            UnitValue = p.PriceModel == PriceModel.Free ? GameReleasePricing.FreeUnitValue(p.AdIntensity) : Math.Max(0, p.OriginalListPrice) };
        bool paid = p.PriceModel == PriceModel.BuyToPlay;
        // Storefront discovery uses the work players can see. The published, price-adjusted
        // review still drives the review factor, and willingness to pay drives checkout.
        double discovery = paid ? Math.Clamp(WeightedReviewScore(p), 0, GameProject.MaxScore) : score;
        double units = Math.Max(0, BalanceModDB.Get("sales.base_constant", 3000) + discovery * BalanceModDB.Get("sales.base_per_score", 350));
        if (paid)
        {
            // Discovery before conversion: word of mouth and an existing following open the storefront audience.
            double following = Math.Max(0, TotalFans());
            units *= PaidDiscoveryShare(discovery, following);
        }
        a.Factors.Add(new("base", units));
        void Multiply(string key, double factor)
        {
            if (GameplayInterceptors.Listening(GameplayInterceptors.Sales))
                factor = GameplayInterceptors.Number(GameplayInterceptors.Sales, new() { ["factor"] = key, ["score"] = score,
                    ["name"] = p.Name ?? "", ["platform"] = p.Platform.ToString() }, () => factor, 0, 1000);
            units *= factor;
            a.Factors.Add(new(key, factor));
        }
        Multiply("platform", p.Platform.SalesBase());
        Multiply("production", (.5 + 1.5*p.Scale) * ProductionReach(p));
        double quality = score >= 95 ? BalanceModDB.Get("sales.multiplier.95", 1.5f) : score >= 80 ? .9 + (score-80)*.04
            : score >= 60 ? .5 + (score-60)*.02 : .3 + score/300;
        if (score < 95) {
            string band = score >= 90 ? "90" : score >= 80 ? "80" : score >= 70 ? "70" : score >= 60 ? "60" : "below60";
            if (BalanceModDB.Overrides.TryGetValue("sales.multiplier." + band, out var multiplier)) quality = Math.Max(0, multiplier);
        }
        Multiply("review", quality);
        Multiply("audience", AudienceFit(p, classification.Genre));
        // Some scripted projects declare a budget without funding it. Old slots have no spend ledger.
        double budget = (Math.Max(0, fundedBudget) + p.GaragePublisherPromotion) / 100000;
        double awareness = (1 + Math.Min(1.5, .45*Math.Log(1+budget))) * (1 + GameProject.LaunchHypeBonus(p.MarketingHype));
        if (discovery < p.Marketing.RiskThreshold()) awareness *= 1 - p.Marketing.RiskPenalty();
        Multiply("marketing", awareness);
        Multiply("saturation", classification.Genre is GameGenre genre && classification.Theme is GameTheme theme
            ? SalesSaturation(genre, theme, () => office?.OfficeGenreUses(p, month) ?? seller?.RecentGenreUses(month) ??
                CountRecentGenreThemeUses(genre, theme, p)) : 1);
        var label = seller == null && office == null ? Labels.FirstOrDefault(l => l.Name == p.LabelName && !string.IsNullOrEmpty(p.LabelName)) : null;
        double labelBonus = label == null ? 0 : .004*label.AvgScore + (label.PreferredGenre == p.Genre ? .1 : 0) + (label.PreferredTheme == p.Theme ? .05 : 0);
        double franchise = seller == null && office == null ? SeriesDiscovery(p) : 1;
        Multiply("brand", (1 + labelBonus) * franchise * (p.PredecessorScore > 0 ? 1.15 + .0035*p.PredecessorScore : 1));
        if (seller == null && office == null && _gm.GetNodeOrNull<BrandSystem>("BrandSystem") is { } brand)
            Multiply("studio_brand_expectation", 1 + brand.GetCoherencePenalty(p));
        double debt = seller == null && office == null ? DebtMgr?.ComputeTotalDebt() ?? 0 : 0;
        Multiply("trust", (debt > 40 ? .65 : debt > 25 ? .8 : debt > 10 ? .92 : 1) *
            (p.DelayCount > 0 || p.ExpectedScore > 0 ? .3 + .007*PlayerTrust : 1));
        int extra = noveltyFans/2;
        double fanUnits = paid ? Math.Min(extra, units * .05) + (fans?.GetGuaranteedSales() ?? 0)
            : extra + (fans?.DiehardFans ?? 0)*5d;
        units += fanUnits;
        a.Factors.Add(new("fans", fanUnits));
        if (fans?.TotalFans > 0) Multiply("loyalty", 1 + .5*fans.GetFaithBonus() + .3*fans.DiehardFans/fans.TotalFans);
        if (paid && seller == null && office == null && p.Preorder == null && _gm.GetNodeOrNull<StoryEvents>("StoryEvents") is { } story)
            Multiply("presale_trust", story.TrustCollapseLaunchFactor(p));
        Multiply("market_maturity", marketIntent);
        Multiply("studio_reputation", studio.PurchaseIntent);
        double priceConversion = PriceConversion(p, willingness);
        Multiply("price", priceConversion);
        a.LaunchMarketFactor = marketIntent * studio.PurchaseIntent * (p.PriceModel == PriceModel.Free ? 1 : priceConversion);
        double trend = 1;
        if (trends != null && classification.Genre is GameGenre trendGenre && classification.Theme is GameTheme trendTheme)
            trend = trends.GetHypeForGenre(trendGenre).SalesBonus * trends.GetHypeForTheme(trendTheme).SalesBonus *
                (1 + trends.GetTrendSalesBonus(trendGenre, trendTheme));
        else if (trends != null)
        {
            if (classification.Genre is GameGenre genreOnly) trend = trends.GetHypeForGenre(genreOnly).SalesBonus;
            else if (classification.Theme is GameTheme themeOnly) trend = trends.GetHypeForTheme(themeOnly).SalesBonus;
        }
        if (seller == null && office == null) foreach (var bonus in _gm.ForecastBonuses(p)) trend *= 1 + bonus;
        Multiply("trend", trend);
        Multiply("playtest", p.Playtest is {} review ? PlaytestDemand(review.Choice) : 1);
        Multiply("hosting", 1 + (seller == null && office == null ? Services.ServerManager?.GetLaunchSalesBonus(p) ?? 0 : 0));
        double edition = EditionAudience(p, units, a);
        Multiply("edition", edition);
        a.Demand = Math.Clamp(units, 0, int.MaxValue);
        a.DiscoveryDemand = a.Demand / Math.Max(.0001, awareness * priceConversion);
        double launchPremium = _gm.GetNodeOrNull<ReleaseCalendar>("ReleaseCalendar")?.GetSlot(month).MarketingCostMultiplier ?? 1;
        a.LaunchAdBudget = seller?.Game.MarketSales?.F04Launch?.AdBudget ?? budget / launchPremium;
        return a;
    }

    private double EditionAudience(GameProject p, double demand, GameSalesAccount account)
    {
        if (p.PostRelease is not (PostReleaseType.Port or PostReleaseType.Remaster or PostReleaseType.GameOfTheYear)) return 1;
        var source = p.BaseProject;
        if (source == null) return .45;
        if (p.PostRelease == PostReleaseType.Port)
        {
            double targetShare = PortUnserved(p, source);
            account.Edition = new(source.Name, source.Platform, targetShare, demand * targetShare);
            account.F04PortAudience = true;
            return targetShare;
        }
        double unserved = 1 - EditionOverlap(p, source);
        foreach (var sibling in CompletedProjects.Where(s => s.BaseProject == source && s.PostRelease == PostReleaseType.Port))
            unserved *= 1 - EditionOverlap(p, sibling);
        double sourceReach = source.Market?.Demand ?? source.Sales;
        double sourceCeiling = sourceReach * (.35 + .30 * unserved);
        account.Edition = new(source.Name, source.Platform, unserved, sourceCeiling);
        return Math.Min(.72, sourceCeiling / Math.Max(1, demand));
    }

    private bool SameSeries(GameProject a, GameProject b) => a.BaseProject == b || b.BaseProject == a ||
        (a.BaseProject != null && a.BaseProject == b.BaseProject) || (!string.IsNullOrWhiteSpace(a.IPName) && a.IPName == b.IPName);

    private (int rivals, double competition, double editions, string competingEdition, double overlap) Competition(GameProject p, int month, string corporateId, StudioGameSeller seller)
    {
        int rivals = 0;
        // Subsidiaries supply their own accounts through this quote API. Keep their existing market rules.
        bool homeMarket = corporateId == null;
        GameGenre? targetGenre = seller == null ? p.Genre : seller.Classification.Genre;
        const double launchWeight = .25;
        double bookedLaunchPressure = 0, pressure = 0, editions = 1, strongestLoss = 0, strongestOverlap = 0;
        string competingEdition = null;
        // AI and peer snapshots have no delisting date. Fade their launch visibility over
        // a year. AI snapshots also omit the platform, so use their existing broad exposure.
        void CountExternal(GameGenre? genre, long releaseMonth, double score, double overlap)
        {
            long age = month - releaseMonth;
            if (!targetGenre.HasValue || genre != targetGenre || age < 0 || age >= (homeMarket ? 12 : 3)) return;
            double visibility = homeMarket ? 1 - age / 12d : 1;
            rivals++;
            pressure += CompetitorAI.RivalVisibility(score) * overlap * visibility / (age + 1);
        }
        if (targetGenre is GameGenre knownGenre && seller?.Shelf is {} shelf)
        {
            foreach (var entry in shelf[knownGenre])
                if (entry.Owner != seller.Owner || entry.Serial != seller.Game.WorkSerial)
                    CountExternal(entry.Genre, entry.Month, entry.Score, 1);
        }
        else if (targetGenre.HasValue)
        {
            foreach (var studio in _gm.GetNode<CompetitorAI>("CompetitorAI").Studios.Where(s => s.IsOperating))
                foreach (var rival in studio.Releases)
                    if ((long)month - rival.ReleaseMonth is >= 0 and < 12 &&
                        (seller == null || studio != seller.Owner || rival.WorkSerial != seller.Game.WorkSerial))
                        CountExternal(_gm.ResolveGameClassification(studio, rival).Genre, rival.ReleaseMonth, rival.Score, 1);
        }
        foreach (var game in _gm.OfficeMarketTitles())
            if (game.MarketId != p.DesktopId) CountExternal(game.Plan.Genre,game.Released.Value,game.Score,AudienceOverlap(p.Platform,Platform.PC));
        foreach (var game in _gm.CorporateMarketRows(homeMarket ? 0 : month - 2))
        {
            int age = month - game["month"].AsInt32();
            if (age < 0 || !targetGenre.HasValue || game["genre"].AsInt32() != (int)targetGenre.Value || game["key"].AsString() == corporateId) continue;
            rivals++;
            pressure += .10 * AudienceOverlap(p.Platform, Platform.PC) / (age + 1);
        }
        var lineage = new EditionLineage();
        var work = lineage.Root(p);
        foreach (var other in CompletedProjects)
        {
            if (p == other || !IsMarketEdition(other) || (homeMarket && !other.IsReleased)) continue;
            // Keep its last month visible to all peers regardless of monthly settlement order.
            if (other.MonthsOnMarket >= other.SalesLifetimeMonths && other.Market?.LastMonth != month) continue;
            if (_gm.ListedMonth(other) is not int listed) continue;
            int age = month - listed;
            if (age < 0) continue;
            double overlap = EditionOverlap(p, other);
            if (overlap == 0) continue;
            // The active catalogue is known when settling later months. At a live launch only
            // earlier launches have booked, and their cash and orders are already final.
            if (homeMarket && targetGenre == other.Genre)
            {
                rivals++;
                double weight = launchWeight * overlap / (1d + age);
                pressure += weight;
                if (age == 0 && p.OriginalReleaseMonth == month) bookedLaunchPressure += weight;
            }
            if (SameSeries(p, other) || lineage.Root(other) == work)
            {
                // An older edition competes for launch buyers. Its successor draws more of the old edition's remaining customers.
                bool successor = other.BaseProject == p || (p.BaseProject != other && other.OriginalReleaseMonth > p.OriginalReleaseMonth);
                double loss = overlap * (successor ? .45 : .22) / (1 + age*.10);
                editions *= 1 - loss;
                if (loss > strongestLoss)
                {
                    strongestLoss = loss;
                    strongestOverlap = overlap;
                    competingEdition = other.Name;
                }
            }
            else if (!homeMarket && age <= 2 && targetGenre == other.Genre) { rivals++; pressure += .10 * overlap / (age + 1); }
        }
        double competition = homeMarket ? 1 / (1 + pressure) : 1 / (1 + Math.Min(1, pressure));
        // Marginal share of n * (1 + w) / (1 + w * n). For identical sequential launches
        // the shares telescope to a finite total, even if the next release was unannounced.
        competition *= (1 + launchWeight) / (1 + launchWeight + bookedLaunchPressure);
        return (rivals, competition, Math.Max(.35, editions), competingEdition, strongestOverlap);
    }

    internal static double LifecycleShare(GameProject p, int age)
    {
        if (!GameplayInterceptors.Listening("game.lifecycle_share")) return BaseLifecycleShare(p, age);
        return (double)GameplayInterceptors.Number("game.lifecycle_share", new() { ["p"] = p?.Name ?? "", ["age"] = age },
            () => BaseLifecycleShare(p, age), 0, 1);
    }

    private static double BaseLifecycleShare(GameProject p, int age)
    {
        if (age == 0) return .18;
        // Smooth normalized tail. A mod kit adds a slower tail without replaying the launch.
        double exponent = (p.PriceModel == PriceModel.Free ? 1.70 : 1.50) - (p.IsLongTail ? .35 : 0);
        double sum = 0;
        for (int i = 1; i < p.SalesLifetimeMonths; i++) sum += Math.Pow(i+3, -exponent);
        return .82 * Math.Pow(age+3, -exponent) / sum;
    }

    internal int OpenGameMarket(GameProject p, int novelty, FanManager fans, MarketTrendManager trends, double referencePrice, StudioGameSeller seller = null, int? reviewBeforePrice = null)
    {
        p.OriginalReleaseMonth = _gm.GameMonth;
        var market = LaunchAudience(p, novelty, fans, trends, referencePrice, seller);
        if (seller == null) market.AtlasMarkets = AtlasSales.Selection(p.AtlasMarkets,
            p.Preorder?.Outstanding > 0 ? WorldAtlas.MarketOf(_gm.HomeEconomy) : null);
        market.ReviewBeforePrice = reviewBeforePrice;
        // The existing petition consumes a genre+theme match and awards fans. Apply it after
        // the port ceiling so the promised uplift survives, then price the rewarded units once.
        int before = (int)Math.Min(market.Demand, 1_500_000_000);
        p.Sales = before;
        if (seller == null)
        {
            if (p.PostRelease is PostReleaseType.None or PostReleaseType.Sequel) _gm.CheckFanPetitionReward(p);
        }
        else seller.ApplyLaunchDecision(p);
        market.Factors.Add(new(seller == null ? "petition" : "studio_release", before == 0 ? 1 : p.Sales / (double)before));
        if (market.DiscoveryDemand is double discovery && before > 0) market.DiscoveryDemand = discovery * p.Sales / before;
        market.Demand = p.Sales;
        p.SetBookedUnits(0);
        p.TotalLifetimeSales = (float)(market.Demand * market.UnitValue);
        market.TradeInventory = p.TradeInventoryBeforeRelease;
        p.TradeInventoryBeforeRelease = null;
        p.Market = market;
        BookSalesMonth(p, seller);
        // Curiosity becomes a following only after players actually find a paid title.
        return p.PriceModel == PriceModel.BuyToPlay ? Math.Min(novelty, p.Sales / 10) : novelty;
    }

    internal GameSalesReceipt QuoteSalesMonth(GameProject p, GameSalesAccount a, int age, int month, string corporateId = null, StudioGameSeller seller = null, OfficeFirm office = null)
    {
        var pricing = GameReleasePricing.At(p, a, month);
        double share = seller != null && age >= p.SalesLifetimeMonths ? 0 : LifecycleShare(p, age);
        double review = Math.Clamp(p.FinalScore + pricing.ReviewImpact, 0, GameProject.MaxScore);
        double reputation = age == 0 ? 1 : Math.Clamp(.62 + .006*review + .16*(p.FanSatisfaction-1), .5, 1.4);
        reputation = p.Blueprint?.ModerateReputation(reputation) ?? reputation;
        double season = _gm.GetNodeOrNull<ReleaseCalendar>("ReleaseCalendar")?.GetSlot(month).SalesMultiplier ?? 1;
        var (rivals, competition, editions, competingEdition, overlap) = Competition(p, month, corporateId, seller);
        // A third of regular browsing displaced by genre competition returns next month.
        // A returning shopper has one more chance at that month's price and competition.
        double deferredShare = 0;
        bool regionalMarket = corporateId == null && IsMarketEdition(p);
        if (!regionalMarket && corporateId == null)
        {
            if (age + 1 < p.SalesLifetimeMonths) deferredShare = share * (1 - competition) / 3;
            if (share > 0 && age > 0 && a.Receipts.LastOrDefault() is {} last && last.Month == month - 1)
                share += last.DeferredShare;
        }
        double generation = _gm.ConsoleCatalogueDemand(p, month);
        if (p.PlatformTarget != null && _gm.TargetLaunchWindow(p, month)) generation *= 1.35;
        double promotion = a.EventDemand * GameManager.GameSalesExposure(p) * (seller == null && office == null ? _gm.FranchiseMarketDemand(p, corporateId, age, month) : 1);
        double marketIntent = 1, studioIntent = 1, socialReach = 1, marketChange = 1, purchasePrice = 0;
        if (corporateId == null)
        {
            var studio = office?.OfficeAudience() ?? seller?.Audience() ?? AudienceProfile();
            marketIntent = _gm.MarketPeriodAt(month)?.Reachable(a.DistributionCapacity) ?? StudioAudience.MarketIntent(month);
            studioIntent = studio.PurchaseIntent;
            socialReach = seller == null && office == null ? _gm.SocialReachAt(month) : 1;
            double basePrice = a.BaseReferencePrice > 0 ? a.BaseReferencePrice : a.ReferencePrice;
            purchasePrice = basePrice * _gm.MarketPriceAt(month) * studio.PricePremium;
            if (age > 0)
            {
                double conversion = pricing.Model == PriceModel.BuyToPlay ? PaidPriceConversion(pricing.SalePrice, purchasePrice)
                    : p.PriceModel == PriceModel.Free ? GameReleasePricing.FreeConversion(pricing.MonetizationIntensity) /
                        GameReleasePricing.FreeConversion(p.AdIntensity) : GameReleasePricing.FreeConversion(pricing.MonetizationIntensity);
                if (a.BaseReferencePrice > 0 && a.LaunchMarketFactor > 0)
                    marketChange = marketIntent * studioIntent * conversion / a.LaunchMarketFactor;
                else if (a.BaseReferencePrice <= 0)
                {
                    // Older accounts embedded the launch conversion, but no studio or market factor.
                    double launchConversion = p.PriceModel == PriceModel.Free || a.ReferencePrice <= 0 ? 1 :
                        PaidPriceConversion(a.UnitValue, a.ReferencePrice);
                    double priceChange = a.ReferencePrice <= 0 && pricing.Model == PriceModel.BuyToPlay ? 1 : conversion / launchConversion;
                    marketChange = marketIntent * studioIntent * priceChange;
                }
            }
        }
        double orders = a.Demand * share * reputation * season * competition * editions * generation * promotion * marketChange * socialReach;
        var industryFactors = new List<GameSalesFactor>();
        if (corporateId == null && _gm.HasIndustryCampaign)
        {
            double crisis = _gm.IndustryCrisisDemandFactor;
            if (crisis != 1) industryFactors.Add(new("industry_crisis", crisis));
            double regionalDemand = _gm.RegionalGameDemandFactor(p.Platform, month);
            if (regionalDemand != 1) industryFactors.Add(new("regional_demand", regionalDemand));
            orders *= crisis * regionalDemand * _gm.IndustryCommerceSalesFactor(p, industryFactors, seller, pricing.Model, pricing.SalePrice, month);
        }
        if (corporateId == null && IsMarketEdition(p) && ModAPI.IsFeatureEnabled("feature.blackswan"))
        {
            double eventSales = BlackSwanManager.GetSalesModifier(p);
            if (eventSales != 1)
            {
                industryFactors.Add(new("black_swan", eventSales));
                orders *= eventSales;
            }
        }
        IndustryCultureQuote cultureMarket = null;
        GameGenre? cultureGenre = seller == null ? p.Genre : seller.Classification.Genre;
        if (cultureGenre is GameGenre genre && corporateId == null && IsMarketEdition(p) && p.Blueprint is { ModuleMask: not 0 } blueprint)
        {
            var quote = _gm.GetNodeOrNull<CompetitorAI>("CompetitorAI")?.QuoteCultureMarket(genre, blueprint.ModuleMask, month, blueprint.Engineering);
            if (quote is { Sources.Length: > 0 })
            {
                cultureMarket = quote;
                industryFactors.Add(new("culture_market", quote.Factor));
                orders *= quote.Factor;
            }
        }
        double monthlyModifier = 1;
        if (corporateId == null && (!regionalMarket || !_gm.HasIndustryCampaign) && GameplayInterceptors.Listening("game.monthly_demand"))
        {
            var args = ModBridge.MarketProject(p);
            args["price"] = pricing.SalePrice;
            args["paid"] = pricing.Model == PriceModel.BuyToPlay;
            args["age"] = age;
            args["month"] = month;
            monthlyModifier = GameplayInterceptors.Number("game.monthly_demand", args, () => 1, 0, 10);
            orders *= monthlyModifier;
        }
        List<GameRegionOrder> regionOrders = null, genericOrders = null;
        bool splitStudioMarket = regionalMarket && seller?.Game.Distribution?.Model != null;
        if (regionalMarket)
        {
            double commerce = industryFactors.Where(f => f.Key is "retail" or "response").Aggregate(1d, (v, f) => v * f.Value);
            if (!_gm.HasIndustryCampaign && pricing.Model == PriceModel.BuyToPlay && p.CopyProtection == "drm") commerce *= .85;
            double effects = industryFactors.Where(f => f.Key is "industry_crisis" or "black_swan" or "culture_market")
                .Aggregate(1d, (v, f) => v * f.Value);
            double exposure = season * editions * generation * promotion * socialReach * commerce * effects * monthlyModifier;
            regionOrders = QuoteGameRegions(p, a, age, month, exposure, seller, office);
            orders = regionOrders.Sum(r => r.Units);
            if (_gm.HasIndustryCampaign) monthlyModifier = _gm.GameConsumers.MonthlyModifiers.GetValueOrDefault(p.DesktopId, 1);
            if (splitStudioMarket && !seller.ExclusiveIn(month))
                genericOrders = QuoteGameRegionChannel(p, a, age, month, exposure, seller, office, genericStudioMarket: true);
        }
        int filledPreorders = a.TradeInventory?.PreordersFilled ?? (age > 0 ? a.Receipts.Sum(r => r.PreorderUnits) : 0);
        int preorderUnits = regionalMarket && seller == null && office == null && p.F05Certificate == null && pricing.Model == PriceModel.BuyToPlay
            ? Math.Min(Math.Max(0, (p.Preorder?.Outstanding ?? 0) - filledPreorders), int.MaxValue - p.Sales) : 0;
        int preorderOverlap = 0;
        if (_gm.HasIndustryCampaign && preorderUnits > 0)
            preorderUnits = EcoGameSales.Affordable(preorderUnits, pricing.UnitValue,
                _gm.HouseholdAvailableCents(_gm.HomeRegion, month, HouseholdUse.Games));
        if (preorderUnits > 0)
        {
            if (_gm.HasIndustryCampaign && age == 0)
            {
                preorderOverlap = ConsumerChoice.ApplyPreorderOverlap(regionOrders, _gm.HomeRegion, preorderUnits, Preorders.Settings.WalkUpOverlap);
                orders = preorderUnits + regionOrders.Sum(row => row.Units);
            }
            else
                orders = preorderUnits + Math.Max(0, orders - (age == 0 ? preorderUnits * Preorders.Settings.WalkUpOverlap : 0));
        }
        int units = (int)Math.Clamp(Math.Round(orders), 0, int.MaxValue-p.Sales);
        IndustryTargetReceipt targetReceipt = null;
        if (corporateId == null && p.PlatformTarget != null && p.WizardPlan?.SystemIds.Length is not > 1)
        {
            targetReceipt = _gm.TargetReach(p, a, month);
            // Confirmed orders take priority over demand estimated from installed hardware.
            long limit = regionalMarket ? targetReceipt.Installed - targetReceipt.Gifts : targetReceipt.Reachable;
            long exactOrders = regionOrders?.Where(row => row.DmOfferKey != null).Sum(row => (long)row.Units) ?? 0;
            units = (int)Math.Min(units, Math.Max(exactOrders + preorderUnits, limit - p.Sales));
        }
        int genericUnits = (int)Math.Clamp(Math.Round(genericOrders?.Sum(r => r.Units) ?? 0), 0, int.MaxValue - p.Sales);
        StudioChannelOrder channel = splitStudioMarket ? seller.QuoteChannel(units, genericUnits, month) : null;
        if (channel != null)
        {
            if (_gm.HasIndustryCampaign)
                channel = channel with { Generic = Math.Min(channel.Generic, genericUnits),
                    Deferred = 0 };
            units = channel.Model + channel.Generic;
        }
        int refunds = 0;
        if (corporateId == null && pricing.Model == PriceModel.BuyToPlay && units > 0 && GameplayInterceptors.Listening("game.refund_rate"))
        {
            var args = ModBridge.MarketProject(p);
            args["price"] = pricing.SalePrice;
            args["age"] = age;
            args["month"] = month;
            refunds = (int)Math.Round(units * GameplayInterceptors.Number("game.refund_rate", args, () => 0, 0, .95));
        }
        if (regionalMarket)
        {
            var (trade, inventory, denied) = QuoteGameTradeWithDenials(p, a, regionOrders, genericOrders, channel, units, refunds, preorderUnits,
                pricing, month, seller, office);
            var lines = trade.Lines;
            double tradedGross = lines.Sum(l => l.Gross);
            float tradedNet = (float)trade.Net;
            int bookedUnits = lines.Sum(l => l.Units);
            int bookedRefunds = lines.Sum(l => l.Refunds);
            var trades = lines.Where(l => l.Units > 0 || l.Refunds > 0).GroupBy(l => (l.Region, l.Sku.Form, l.ImportSource, l.Sku.ModelId))
                .Select(g => new GameRegionTrade(g.Key.Region, g.Key.Form, g.Sum(l => l.Units), g.Sum(l => l.Gross),
                    g.Sum(l => l.Pirated), g.Sum(l => l.Net), g.Key.ImportSource, g.Key.ImportSource == null ? 0 : g.Sum(l => l.Paid)) {
                    SettledGross = pricing.Model == PriceModel.Free || office != null ? 0 : g.Sum(l => l.Paid * l.Price),
                    RetailTax = g.Sum(l => l.RetailTax),
                    B02ModelId = g.Key.ModelId,
                    PlatformRemittance = g.Where(l => l.Route is GameTradeRoute.DigitalStore or GameTradeRoute.Retail).Sum(l => l.RetailTax)
                }).ToList();
            double afterRefunds = lines.Sum(l => l.Paid * l.Price);
            double storefront = afterRefunds > 0 ? Math.Clamp(1 - lines.Sum(l => l.ChannelFee) / afterRefunds, 0, 1) : 1;
            double retained = afterRefunds > 0 ? Math.Clamp(tradedNet / afterRefunds, 0, 1) : 1;
            var tradeAudit = new IndustryReceiptAudit(pricing.UnitValue, marketChange, monthlyModifier, orders, retained,
                tradedNet, industryFactors.ToArray(), 0, storefront, cultureMarket);
            if (channel != null)
                channel = channel with { Model = lines.Where(l => l.Sku.Model).Sum(l => l.Units),
                    Generic = lines.Where(l => !l.Sku.Model).Sum(l => l.Units), Fee = (float)lines.Where(l => l.Sku.Model && !l.B01SystemRoyalty).Sum(l => l.PlatformFee) };
            return new GameSalesReceipt(month, age, share, reputation, season, rivals, competition, editions, promotion, generation,
                bookedUnits, tradedGross, tradedNet, competingEdition, overlap, bookedRefunds, marketIntent, studioIntent, socialReach,
                purchasePrice, deferredShare, tradeAudit, targetReceipt)
            {
                StudioChannel = channel, Pricing = pricing, PreorderUnits = lines.Sum(l => l.Preorders), RegionalTrades = trades,
                AtlasTrades = seller == null && office == null
                    ? AtlasSales.Attribute(_gm.HomeEconomy, _gm.CalendarYearAt(month), a.AtlasMarkets, lines, trades, month % 12 + 1) : null,
                Trade = trade, NextTradeInventory = inventory, ConsumerPreorderOverlap = preorderOverlap,
                EcoDenied = denied,
                EcoAudience = _gm.HasIndustryCampaign ? EcoAudienceDelta(p, a, lines, pricing.Model) : null
            };
        }
        double storefrontShare = StoreShare(p.Platform);
        double storeShare = storefrontShare * p.GarageStudioRevenueShare;
        double gross = units * pricing.UnitValue;
        float net = (float)Math.Round((units - refunds) * pricing.UnitValue * storeShare, MidpointRounding.AwayFromZero);
        float mediaCost = corporateId == null && pricing.Model == PriceModel.BuyToPlay ? _gm.IndustryPhysicalCopyCost(p, units) : 0;
        var audit = corporateId == null ? new IndustryReceiptAudit(pricing.UnitValue, marketChange, monthlyModifier, orders, storeShare, net, industryFactors.ToArray(), mediaCost, storefrontShare, cultureMarket) : null;
        return new GameSalesReceipt(month, age, share, reputation, season, rivals, competition, editions, promotion, generation, units - refunds,
            gross, Math.Max(0, net - mediaCost), competingEdition, overlap, refunds, marketIntent, studioIntent, socialReach,
            purchasePrice, deferredShare, audit, targetReceipt) { Pricing = pricing };
    }

    internal void RecordRegionalGameSales(GameProject p, int month, int units, double gross, float net)
    {
        var account = p.Market;
        bool repeat = AppendRegionalReceipt(account, month, units, gross, net);
        p.SetBookedUnits(p.Sales + units);
        RecordMonthlySales(p, net, repeat || account.LastMonth == month);
        MonthlyRevenueLog.Add((month, p.Name, (long)net));
        TotalRevenue += (long)net;
    }

    internal static bool AppendRegionalReceipt(GameSalesAccount account, int month, int units, double gross, float net)
    {
        var rows = account.RegionalReceipts;
        bool repeat = rows.LastOrDefault() is { } last && last.Month == month;
        if (repeat)
        {
            var previous = rows[^1];
            rows[^1] = new(month, previous.Units + units, previous.Gross + gross, previous.Net + net);
        }
        else rows.Add(new(month, units, gross, net));
        account.Gross += gross;
        return repeat;
    }

    private static void RecordMonthlySales(GameProject p, float net, bool sameMonth)
    {
        if (sameMonth && p.MonthlySalesHistory.Count > 0) p.MonthlySalesHistory[^1] += net;
        else p.MonthlySalesHistory.Add(net);
    }

    internal void BookSalesMonth(GameProject p, StudioGameSeller seller = null)
    {
        var a = p.Market;
        int month = _gm.GameMonth;
        if (a.LastMonth >= month) return;
        if (p.PlatformTarget is { } t && (_gm.ActualTargetLaunch(t) is not int first || month < first)) return;
        if (seller == null ? !_gm.B07EnsureGameEngine(p) : !seller.B07EnsureSellingEngine(month))
        {
            _gm.SettleGameDealerBalances(p, a.TradeInventory, 0, seller);
            return;
        }
        UpdateLegacyPortAudience(p, a);
        if (seller == null) _gm.OpenIndustrySalesCash(p);
        var receipt = QuoteSalesMonth(p, a, p.MonthsOnMarket, month, seller: seller);
        CommitGameTrade(p, receipt, seller);
        if (receipt.Audit is { } audit && audit.PhysicalCopyCost > audit.QuotedNet)
        {
            float shortfall = audit.PhysicalCopyCost - audit.QuotedNet;
            if (seller == null) _gm.BookIndustryMediaShortfall(p, shortfall);
            else seller.Owner.PostCash(-shortfall, StudioCashKind.Expense, p.DesktopId);
        }
        if (seller == null) receipt = receipt with { Net = _gm.SettleIndustryGameReceipt(p, receipt.Net) };
        else seller.BookChannel(receipt);
        if (p.F05Certificate != null) receipt = receipt with { Net = _gm.SettleF05PublisherFees(p, receipt) };
        var (units, gross, net) = (receipt.Units, receipt.Gross, receipt.Net);
        a.LastMonth = month;
        a.Receipts.Add(receipt);
#if DEBUG
        if (receipt.Trade is { } closedTrade)
        {
            var observed = EcoShelf(month, p.DesktopId);
            observed.Archived = seller?.Owner.HistoricalSalesBeneficiary == true;
            observed.CheckedOut = true;
            observed.WorkSerial = seller?.Game.WorkSerial ?? 0;
            observed.ReleaseMonth = p.OriginalReleaseMonth;
            observed.Platform = p.Platform.ToString();
            observed.ProductionCost = seller?.Game.ProductionCost ?? p.DevelopmentCost;
            observed.SalePrice = receipt.Pricing.SalePrice;
            observed.ConsolePaid = closedTrade.Lines.Where(l => l.Sku.Form == Platform.Console).Sum(l => (long)l.Paid);
            observed.Stockout = closedTrade.Lines.Sum(l => (long)l.Stockout);
            observed.Pirated = closedTrade.Lines.Sum(l => (long)l.Pirated);
            observed.Used = closedTrade.Lines.Sum(l => (long)l.Used);
            observed.Refunds = closedTrade.Lines.Sum(l => (long)l.Refunds);
            observed.PaymentShortfall = closedTrade.Lines.Sum(l => (long)l.ConsumerPaymentShortfall);
            observed.HouseholdDenied = receipt.EcoDenied?.Values.Sum(v => (long)v) ?? 0;
            observed.PhysicalPaid = closedTrade.Lines.Where(l => l.Sku.Medium != IndustryMedium.Digital).Sum(l => (long)l.Paid);
            if (a.TradeInventory is { } shelf)
            {
                foreach (var batch in shelf.Orders)
                {
                    if (batch.Ordered < p.OriginalReleaseMonth)
                    {
                        observed.LaunchOrdered += batch.Units;
                        observed.LaunchMediaCost += batch.Manufacturing + batch.License;
                    }
                    if (batch.Ordered == month)
                    {
                        observed.Reordered += batch.Units;
                        observed.ReorderCost += batch.Manufacturing + batch.License;
                    }
                    if (batch.Arrives > month) observed.InTransit += batch.Units;
                    else if (batch.Arrives == month || receipt.Age == 0) observed.Arrived += batch.Units;
                }
                observed.OnHand = shelf.Stock.Sum(s => (long)s.Units);
                observed.DealerStock = shelf.Dealers.Sum(s => (long)s.Units);
            }
            if (seller != null && _gm.EcoOriginalOrder(seller.Owner.Name, seller.Game.WorkSerial) is { } original)
            {
                observed.Agreement = original.Agreement.ToString();
                observed.Producer = original.Producer;
                observed.Contractor = original.Contractor;
            }
            observed.Paid = closedTrade.Lines.Sum(l => (long)l.Paid);
            observed.Gross = gross;
            observed.Net = net;
        }
#endif
        _gm.BookEconomicGameReceipt(p, receipt, seller?.Owner);
        _gm.AttachDmRetailLegacyGame(p, receipt);
        a.Gross += gross;
        p.SetBookedUnits(p.Sales + units);
        RecordMonthlySales(p, net, a.RegionalReceipts.LastOrDefault()?.Month == month);
        p.MonthsOnMarket++;
        if (net > 0)
        {
            int delay = GameplayInterceptors.Listening("game.sales_payout_delay")
                ? (int)GameplayInterceptors.Number("game.sales_payout_delay", ModBridge.MarketProject(p), () => 0, 0, 12) : 0;
            if (seller != null)
            {
#if DEBUG
                double priorPaid = seller.Game.MarketSales.Paid;
#endif
                seller.SchedulePayout(month, month + delay, net);
#if DEBUG
                var payout = EcoShelf(month, p.DesktopId);
                payout.ImmediateDeveloperCash = seller.Game.MarketSales.Paid - priorPaid;
                if (delay > 0) payout.DeferredNet = net;
#endif
            }
            else if (delay > 0) _gm.DeferGamePayout(p, month + delay, net);
            else _gm.PostIndustryGameCash(p, p.Name, net);
        }
#if DEBUG
        if (seller != null) EcoShelf(month, p.DesktopId).CumulativeDeveloperCash = seller.Game.MarketSales.Paid;
#endif
        if (seller == null)
        {
            if (receipt.Age == 0) _gm.RecordIndustryArchiveSettlement(p, receipt);
            MonthlyRevenueLog.Add((month, p.Name, (long)net));
            TotalRevenue += (long)net;
            if (p.IsReleased) _gm.GetNodeOrNull<StoryEvents>("StoryEvents")?.ProcessReleaseFollowup(p, this);
        }
        if (GameplayInterceptors.Listening("game.sales_booked"))
        {
            var args = ModBridge.MarketProject(p);
            args["age"] = receipt.Age;
            args["month"] = receipt.Month;
            args["net"] = receipt.Net;
            args["orders"] = receipt.Units + receipt.Refunds;
            args["refunds"] = receipt.Refunds;
            args["price"] = receipt.Pricing.SalePrice;
            args["paid"] = receipt.Pricing.Model == PriceModel.BuyToPlay;
            args["net_per_paid_copy"] = receipt.Trade is { } trade
                ? trade.Net / Math.Max(1, trade.Lines.Sum(l => l.Paid))
                : receipt.Pricing.UnitValue * StoreShare(p.Platform) * p.GarageStudioRevenueShare;
            GameplayInterceptors.Notify("game.sales_booked", args);
        }
    }
}
