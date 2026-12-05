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
internal sealed record GameSalesReceipt(int Month, int Age, double Share, double Reputation, double Season,
    int Rivals, double Competition, double Editions, double Promotion, double Generation, int Units, double Gross, float Net, string CompetingEdition, double PlatformOverlap, int Refunds = 0,
    double MarketIntent = 1, double StudioIntent = 1, double SocialReach = 1, double PurchasePrice = 0, double DeferredShare = 0);
internal sealed record GameSalesEdition(string Source, Platform SourcePlatform, double Unserved, double Ceiling);
internal sealed class GameSalesAccount
{
    public double Demand { get; set; } // Reference units over a neutral release window, before month-specific factors.
    public double UnitValue { get; set; }
    public double ReferencePrice { get; set; }
    public double BaseReferencePrice { get; set; }
    public double LaunchMarketFactor { get; set; } = 1;
    public double EventDemand { get; set; } = 1;
    public double Gross { get; set; }
    public int LastMonth { get; set; } = -1;
    public GameSalesEdition Edition { get; set; }
    public bool Legacy { get; set; }
    public List<GameSalesFactor> Factors { get; set; } = new();
    public List<GameSalesReceipt> Receipts { get; set; } = new();
}

public partial class GameDevManager
{
    internal static bool IsMarketEdition(GameProject p) => p.PostRelease is PostReleaseType.None or PostReleaseType.Sequel
        or PostReleaseType.Remaster or PostReleaseType.Port;

    internal static double StoreShare(Platform platform)
    {
        if (!GameplayInterceptors.Listening("game.store_share")) return BaseStoreShare(platform);
        return (double)GameplayInterceptors.Number("game.store_share", new() { ["platform"] = platform.ToString() },
            () => BaseStoreShare(platform), 0, 1);
    }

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
        if (p.PriceModel == PriceModel.Free) return 2.5 * (1 - .4 * Math.Clamp(p.AdIntensity, 0, 1));
        return PaidPriceConversion(p.SuggestedPrice, fairPrice);
    }

    internal static double PaidPriceConversion(double price, double fairPrice)
    {
        double ratio = Math.Max(0, price) / Math.Max(.01, fairPrice);
        return ratio <= 1 ? 1 + .6 * (1 - ratio) : 1 / (1 + 1.4 * Math.Pow(ratio - 1, 1.25));
    }

    private static double AudienceFit(GameProject p)
    {
        if (!GameplayInterceptors.Listening("game.audience_fit")) return BaseAudienceFit(p);
        return (double)GameplayInterceptors.Number("game.audience_fit", new() { ["p"] = p?.Name ?? "" },
            () => BaseAudienceFit(p), 0, 10);
    }

    private static double BaseAudienceFit(GameProject p)
    {
        // Mobile leans toward accessible visuals, consoles toward play and story. Social
        // features compete for attention only on a game that actually ships online services.
        double casual = p.Platform switch { Platform.Mobile => .60, Platform.Console => .25, _ => .35 };
        double story = p.Genre is GameGenre.RPG or GameGenre.AVG or GameGenre.VIS ? .30 : .12;
        double social = p.OnlineServices ? .16 : 0;
        double core = 1 - casual - story;
        double appeal = (1-social) * (core * (.7*p.EffectiveGameplayScore + .3*p.StabilityScore) +
            casual * (.6*p.GraphicsScore + .4*p.EffectiveGameplayScore) + story * (.7*p.StoryScore + .3*p.AudioScore)) + social*p.NetworkScore;
        double focus = p.DesignProfile?.Select(v => Math.Max(0, v - .45)).Sum() ?? 0;
        return Math.Clamp(.78 + appeal / 180 - .35 * focus, .6, 1.4);
    }

    private GameSalesAccount LaunchAudience(GameProject p, int noveltyFans, FanManager fans, MarketTrendManager trends, double referencePrice)
    {
        double score = p.ReleaseReviewScore;
        var studio = AudienceProfile();
        int month = _gm.GameMonth;
        double marketIntent = StudioAudience.MarketIntent(month);
        double willingness = referencePrice * StudioAudience.MarketPrice(month) * studio.PricePremium;
        var a = new GameSalesAccount { ReferencePrice = willingness, BaseReferencePrice = referencePrice,
            UnitValue = p.PriceModel == PriceModel.Free ? .30 + 2.70 * Math.Clamp(p.AdIntensity, 0, 1) : Math.Max(0, p.SuggestedPrice) };
        bool paid = p.PriceModel == PriceModel.BuyToPlay;
        // Storefront discovery uses the work players can see. The published, price-adjusted
        // review still drives the review factor, and willingness to pay drives checkout.
        double discovery = paid ? Math.Clamp(WeightedReviewScore(p), 0, GameProject.MaxScore) : score;
        double units = Math.Max(0, BalanceModDB.Get("sales.base_constant", 3000) + discovery * BalanceModDB.Get("sales.base_per_score", 350));
        if (paid)
        {
            // Discovery before conversion: word of mouth and an existing following open the storefront audience.
            double following = Math.Max(0, fans?.TotalFans ?? 0);
            double wordOfMouth = Math.Clamp((discovery - 65) / 35, 0, 1);
            units *= .04 + .26 * wordOfMouth * wordOfMouth + .70 * following / (following + 20_000);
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
        Multiply("audience", AudienceFit(p));
        // Some scripted projects declare a budget without funding it. Old slots have no spend ledger.
        double fundedBudget = Math.Min(p.MarketingBudget, p.TrackedMarketingSpend ?? p.MarketingBudget);
        double budget = Math.Max(0, fundedBudget) / 100000;
        double awareness = (1 + Math.Min(1.5, .45*Math.Log(1+budget))) * (1 + GameProject.LaunchHypeBonus(p.MarketingHype));
        if (discovery < p.Marketing.RiskThreshold()) awareness *= 1 - p.Marketing.RiskPenalty();
        Multiply("marketing", awareness);
        Multiply("saturation", GetRedOceanPenalty(p.Genre, p.Theme));
        var label = Labels.FirstOrDefault(l => l.Name == p.LabelName && !string.IsNullOrEmpty(p.LabelName));
        double labelBonus = label == null ? 0 : .004*label.AvgScore + (label.PreferredGenre == p.Genre ? .1 : 0) + (label.PreferredTheme == p.Theme ? .05 : 0);
        Multiply("brand", (1 + labelBonus) * (p.PredecessorScore > 0 ? 1.15 + .0035*p.PredecessorScore : 1));
        double debt = DebtMgr?.ComputeTotalDebt() ?? 0;
        Multiply("trust", (debt > 40 ? .65 : debt > 25 ? .8 : debt > 10 ? .92 : 1) *
            (p.DelayCount > 0 || p.ExpectedScore > 0 ? .3 + .007*PlayerTrust : 1));
        int extra = noveltyFans/2;
        double fanUnits = paid ? Math.Min(extra, units * .05) + (fans?.GetGuaranteedSales() ?? 0)
            : extra + (fans?.DiehardFans ?? 0)*5d;
        units += fanUnits;
        a.Factors.Add(new("fans", fanUnits));
        if (fans?.TotalFans > 0) Multiply("loyalty", 1 + .5*fans.GetFaithBonus() + .3*fans.DiehardFans/fans.TotalFans);
        Multiply("market_maturity", marketIntent);
        Multiply("studio_reputation", studio.PurchaseIntent);
        double priceConversion = PriceConversion(p, willingness);
        Multiply("price", priceConversion);
        a.LaunchMarketFactor = marketIntent * studio.PurchaseIntent * (p.PriceModel == PriceModel.Free ? 1 : priceConversion);
        double trend = trends == null ? 1 : trends.GetHypeForGenre(p.Genre).SalesBonus * trends.GetHypeForTheme(p.Theme).SalesBonus *
            (1 + trends.GetTrendSalesBonus(p.Genre, p.Theme));
        foreach (var bonus in _gm.ForecastBonuses(p)) trend *= 1 + bonus;
        Multiply("trend", trend);
        Multiply("playtest", p.Playtest is {} review ? PlaytestDemand(review.Choice) : 1);
        Multiply("hosting", 1 + (Services.ServerManager?.GetLaunchSalesBonus(p) ?? 0));
        double edition = EditionAudience(p, units, a);
        Multiply("edition", edition);
        a.Demand = Math.Clamp(units, 0, int.MaxValue);
        return a;
    }

    private double EditionAudience(GameProject p, double demand, GameSalesAccount account)
    {
        if (p.PostRelease is not (PostReleaseType.Port or PostReleaseType.Remaster)) return 1;
        var source = p.BaseProject;
        if (source == null) return .45;
        double unserved = 1 - AudienceOverlap(p.Platform, source.Platform);
        foreach (var sibling in CompletedProjects.Where(s => s.BaseProject == source && s.PostRelease == PostReleaseType.Port))
            unserved *= 1 - AudienceOverlap(p.Platform, sibling.Platform);
        bool port = p.PostRelease == PostReleaseType.Port;
        double share = port ? .55 * unserved : .35 + .30*unserved;
        double sourceReach = source.Market?.Demand ?? source.Sales;
        double ceiling = sourceReach * share;
        account.Edition = new(source.Name, source.Platform, unserved, ceiling);
        return Math.Min(port ? .65 * unserved : .72, ceiling / Math.Max(1, demand));
    }

    private bool SameSeries(GameProject a, GameProject b) => a.BaseProject == b || b.BaseProject == a ||
        (a.BaseProject != null && a.BaseProject == b.BaseProject) || (!string.IsNullOrWhiteSpace(a.IPName) && a.IPName == b.IPName);

    private (int rivals, double competition, double editions, string competingEdition, double overlap) Competition(GameProject p, int month, string corporateId)
    {
        int rivals = 0;
        // Subsidiaries supply their own accounts through this quote API. Keep their existing market rules.
        bool homeMarket = corporateId == null;
        const double launchWeight = .25;
        double bookedLaunchPressure = 0, pressure = 0, editions = 1, strongestLoss = 0, strongestOverlap = 0;
        string competingEdition = null;
        // AI and peer snapshots have no delisting date. Fade their launch visibility over
        // a year. AI snapshots also omit the platform, so use their existing broad exposure.
        void CountExternal(GameGenre genre, int releaseMonth, double score, double overlap)
        {
            int age = month - releaseMonth;
            if (genre != p.Genre || age < 0 || age >= (homeMarket ? 12 : 3)) return;
            double visibility = homeMarket ? 1 - age / 12d : 1;
            rivals++;
            pressure += (.06 + .0007 * score) * overlap * visibility / (age + 1);
        }
        foreach (var studio in _gm.GetNode<CompetitorAI>("CompetitorAI").Studios.Where(s => s.IsOperating))
            foreach (var rival in studio.Releases)
                CountExternal(rival.Genre, rival.ReleaseMonth, rival.Score, 1);
        if (StudioMultiplayer.Instance is { State.Phase: StudioMatchPhase.Office } room)
            foreach (var player in room.State.Players)
            {
                if (!player.Connected || player.Id == room.LocalId || player.Office == null) continue;
                foreach (var release in player.Office.Games)
                    CountExternal(release.Genre, release.Month, release.Score, AudienceOverlap(p.Platform, release.Platform));
            }
        foreach (var game in _gm.CorporateMarketRows(homeMarket ? 0 : month - 2))
        {
            int age = month - game["month"].AsInt32();
            if (age < 0 || game["genre"].AsInt32() != (int)p.Genre || game["key"].AsString() == corporateId) continue;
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
            int age = month - other.OriginalReleaseMonth;
            if (age < 0) continue;
            double overlap = AudienceOverlap(p.Platform, other.Platform);
            // The active catalogue is known when settling later months. At a live launch only
            // earlier launches have booked, and their cash and orders are already final.
            if (homeMarket && p.Genre == other.Genre)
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
            else if (!homeMarket && age <= 2 && p.Genre == other.Genre) { rivals++; pressure += .10 * overlap / (age + 1); }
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

    internal int OpenGameMarket(GameProject p, int novelty, FanManager fans, MarketTrendManager trends, double referencePrice)
    {
        p.OriginalReleaseMonth = _gm.GameMonth;
        var market = LaunchAudience(p, novelty, fans, trends, referencePrice);
        // The existing petition consumes a genre+theme match and awards fans. Apply it after
        // the port ceiling so the promised uplift survives, then price the rewarded units once.
        int before = (int)Math.Min(market.Demand, 1_500_000_000);
        p.Sales = before;
        _gm.CheckFanPetitionReward(p);
        market.Factors.Add(new("petition", before == 0 ? 1 : p.Sales / (double)before));
        market.Demand = p.Sales;
        p.SetBookedUnits(0);
        p.TotalLifetimeSales = (float)(market.Demand * market.UnitValue);
        p.Market = market;
        BookSalesMonth(p);
        // Curiosity becomes a following only after players actually find a paid title.
        return p.PriceModel == PriceModel.BuyToPlay ? Math.Min(novelty, p.Sales / 10) : novelty;
    }

    internal GameSalesReceipt QuoteSalesMonth(GameProject p, GameSalesAccount a, int age, int month, string corporateId = null)
    {
        double share = LifecycleShare(p, age);
        double reputation = age == 0 ? 1 : Math.Clamp(.62 + .006*p.FinalScore + .16*(p.FanSatisfaction-1), .5, 1.4);
        double season = _gm.GetNodeOrNull<ReleaseCalendar>("ReleaseCalendar")?.GetSlot(month).SalesMultiplier ?? 1;
        var (rivals, competition, editions, competingEdition, overlap) = Competition(p, month, corporateId);
        // A third of regular browsing displaced by genre competition returns next month.
        // A returning shopper has one more chance at that month's price and competition.
        double deferredShare = 0;
        if (corporateId == null)
        {
            if (age + 1 < p.SalesLifetimeMonths) deferredShare = share * (1 - competition) / 3;
            if (share > 0 && age > 0 && a.Receipts.LastOrDefault() is {} last && last.Month == month - 1)
                share += last.DeferredShare;
        }
        double generation = 1;
        if (p.Platform is Platform.All or Platform.Console && _gm.ConsoleSwitchMonth > 0)
            generation = p.OriginalReleaseMonth < _gm.ConsoleSwitchMonth ? .95 : month - _gm.ConsoleSwitchMonth <= 24 ? 1.1 : 1;
        double promotion = a.EventDemand * Math.Max(0, p.MonthlySalesBonus) * _gm.FranchiseMarketDemand(p, corporateId, age, month);
        double marketIntent = 1, studioIntent = 1, socialReach = 1, marketChange = 1, purchasePrice = 0;
        if (corporateId == null)
        {
            var studio = AudienceProfile();
            marketIntent = StudioAudience.MarketIntent(month);
            studioIntent = studio.PurchaseIntent;
            socialReach = _gm.SocialReachAt(month);
            double basePrice = a.BaseReferencePrice > 0 ? a.BaseReferencePrice : a.ReferencePrice;
            purchasePrice = basePrice * StudioAudience.MarketPrice(month) * studio.PricePremium;
            if (a.BaseReferencePrice > 0 && age > 0 && a.LaunchMarketFactor > 0)
            {
                double conversion = p.PriceModel == PriceModel.Free ? 1 : PaidPriceConversion(a.UnitValue, purchasePrice);
                marketChange = marketIntent * studioIntent * conversion / a.LaunchMarketFactor;
            }
            else if (a.BaseReferencePrice <= 0 && age > 0)
            {
                // Older accounts already embedded the launch price conversion, but no studio or market factor.
                double priceChange = p.PriceModel == PriceModel.Free || a.ReferencePrice <= 0 ? 1 :
                    PaidPriceConversion(a.UnitValue, purchasePrice) / PaidPriceConversion(a.UnitValue, a.ReferencePrice);
                marketChange = marketIntent * studioIntent * priceChange;
            }
        }
        double orders = a.Demand * share * reputation * season * competition * editions * generation * promotion * marketChange * socialReach;
        if (corporateId == null && GameplayInterceptors.Listening("game.monthly_demand"))
        {
            var args = ModBridge.MarketProject(p);
            args["age"] = age;
            args["month"] = month;
            orders *= GameplayInterceptors.Number("game.monthly_demand", args, () => 1, 0, 10);
        }
        int units = (int)Math.Clamp(Math.Round(orders), 0, int.MaxValue-p.Sales);
        int refunds = 0;
        if (corporateId == null && p.PriceModel != PriceModel.Free && units > 0 && GameplayInterceptors.Listening("game.refund_rate"))
        {
            var args = ModBridge.MarketProject(p);
            args["age"] = age;
            args["month"] = month;
            refunds = (int)Math.Round(units * GameplayInterceptors.Number("game.refund_rate", args, () => 0, 0, .95));
        }
        double gross = units * a.UnitValue;
        float net = (float)Math.Round((units - refunds) * a.UnitValue * StoreShare(p.Platform), MidpointRounding.AwayFromZero);
        return new GameSalesReceipt(month, age, share, reputation, season, rivals, competition, editions, promotion, generation, units - refunds, gross, net, competingEdition, overlap, refunds,
            marketIntent, studioIntent, socialReach, purchasePrice, deferredShare);
    }

    private void BookSalesMonth(GameProject p)
    {
        var a = p.Market;
        int month = _gm.GameMonth;
        var receipt = QuoteSalesMonth(p, a, p.MonthsOnMarket, month);
        var (units, gross, net) = (receipt.Units, receipt.Gross, receipt.Net);
        a.LastMonth = month;
        a.Receipts.Add(receipt);
        a.Gross += gross;
        p.SetBookedUnits(p.Sales + units);
        p.MonthlySalesHistory.Add(net);
        p.MonthsOnMarket++;
        if (net > 0)
        {
            int delay = GameplayInterceptors.Listening("game.sales_payout_delay")
                ? (int)GameplayInterceptors.Number("game.sales_payout_delay", ModBridge.MarketProject(p), () => 0, 0, 12) : 0;
            if (delay > 0) _gm.DeferGamePayout(p, month + delay, net);
            else { p.Revenue += net; _res.EarnMoney(net, "game_sales", p.Name); }
        }
        MonthlyRevenueLog.Add((month, p.Name, (long)net));
        TotalRevenue += (long)net;
        if (GameplayInterceptors.Listening("game.sales_booked"))
        {
            var args = ModBridge.MarketProject(p);
            args["age"] = receipt.Age;
            args["month"] = receipt.Month;
            args["net"] = receipt.Net;
            args["orders"] = receipt.Units + receipt.Refunds;
            args["refunds"] = receipt.Refunds;
            args["net_per_paid_copy"] = a.UnitValue * StoreShare(p.Platform);
            GameplayInterceptors.Notify("game.sales_booked", args);
        }
    }
}
