using System;
using System.Collections.Generic;
using System.Linq;

internal enum RegionalMarketPool { ComputerSoftware, ComputerGame, ConsoleGame, NetworkSoftware, Mobile, Language, OperatingSystem, Hardware }
internal enum RegionalPriceTier { Low, Parity, High }
internal enum MarketBuyer
{
    CorePlayer, CasualPlayer, NarrativePlayer, SocialPlayer, SoftwarePersonal, SmallBusiness, LargeBusiness,
    Institution, Developer, Manufacturer, HardwarePerformance, HardwareValue, HardwareExperience
}

internal sealed record RegionalMarketOffer(string Id, double PerformanceRatio, double Price, double FairPrice,
    double Catalog, double ExpertRating, double PlayerRating, double PeerRating, int AgeMonths)
{
    // A zero-reach offer is unavailable. Ratings are on the 0–100 scale.
    // Optional expected total consumer spend. The actual invoice still uses the ticket price.
    public double? ComparablePrice { get; init; }
    public double Reach { get; init; } = 1;
    public double ReachLimit { get; init; } = 1;
    public double Fatigue { get; init; }
    public double SwitchingCost { get; init; }
    public double Support { get; init; }
    public double VendorSurvival { get; init; }
    public double Installed { get; init; }
    public double AdBudget { get; init; }
    public int AdMonths { get; init; }
    public double AdMatch { get; init; } = 1;
    public RegionalPriceTier PriceTier { get; init; } = RegionalPriceTier.Parity;
    public bool MajorVersion { get; init; }
    public bool Piratable { get; init; }
    public double Capacity { get; init; } = double.PositiveInfinity;
    public double FreeDiscovery { get; init; } = 1;
    public bool ZeroPriceUtility { get; init; }
    public double Conversion { get; init; } = 1;
    public bool HighAdTier { get; init; }
}

internal sealed record RegionalMarketOrder(double Units, double PaidUnits, double PiratedUnits,
    double Gross, double Price, double Share);
internal sealed record RegionalMarketResult(IReadOnlyDictionary<string, RegionalMarketOrder> Orders,
    double OfferedDemand, double Unbought, double Returned, double Waitlisted);

// One instance per region × category/form × buyer cohort, persisted by the market owner.
public sealed class RegionalMarketWaitState
{
    public int? LastMonth { get; set; }
    public Dictionary<string, RegionalMarketWaitEntry> Products { get; set; } = new(StringComparer.Ordinal);
    public double Stockout { get; set; }
}

public sealed record RegionalMarketWaitEntry(double Units, double Price, double PlayerRating);

internal static class RegionalMarket
{
    private readonly record struct Buyer(double Performance, double Price, double Catalog, double Reputation, double Outside);
    private readonly record struct Region(double Power, double Piracy);
    private readonly record struct Choice(RegionalMarketOffer Offer, double Reach, double Score, double Price, double Ratio);
    internal static IReadOnlyList<string> Regions => EconomicRegionCatalog.ActiveIds;

    // Numeric v1 §5.1 / §5.5 / §5.7, EmpireScenario's region profiles.
    private static Region Profile(string region) => EconomicRegionCatalog.LegacyId(region) switch
    {
        "NA" or "AU" => new(1.15, .12), "EU" => new(1.02, .19), "EA" => new(.92, .28), "EM" => new(.56, .48),
        _ => throw new ArgumentOutOfRangeException(nameof(region))
    };

    // Ceiling is the monthly opportunity at full category adoption.
    internal static double PoolSize(RegionalMarketPool pool, string region, int year, int monthOfYear,
        double ceiling, int launchYear = 0, int launchMonthOfYear = 1)
    {
        _ = Profile(region);
        if (monthOfYear is < 1 or > 12 || launchMonthOfYear is < 1 or > 12 || !double.IsFinite(ceiling) || ceiling < 0)
            throw new ArgumentOutOfRangeException(nameof(ceiling), "Invalid market size or month");
        return ceiling * FixF04MarketRules.Adoption(pool, region, year, monthOfYear, launchYear, launchMonthOfYear);
    }

    // Numeric v1 §5.2. For OS use Manufacturer, SoftwarePersonal and LargeBusiness.
    private static Buyer Weights(MarketBuyer buyer) => buyer switch
    {
        MarketBuyer.CorePlayer => new(1, .8, .6, 1.2, 1),
        MarketBuyer.CasualPlayer => new(.5, 1.3, .8, 1, 1.5),
        MarketBuyer.NarrativePlayer => new(.4, 1, 1, 1.4, 1),
        MarketBuyer.SocialPlayer => new(.5, 1, 1.2, .8, 1),
        MarketBuyer.SoftwarePersonal => new(.5, 1.3, .7, 1.1, 2),
        MarketBuyer.SmallBusiness => new(.7, 1, .6, 1, 2),
        MarketBuyer.LargeBusiness => new(.8, .4, .5, .8, 3),
        MarketBuyer.Institution => new(.3, 1.2, .5, .7, 3),
        MarketBuyer.Developer => new(1.2, .5, 1.2, .8, 1.5),
        MarketBuyer.Manufacturer => new(.9, .8, .8, .5, 1.5),
        MarketBuyer.HardwarePerformance => new(1.3, .6, .4, .9, 1),
        MarketBuyer.HardwareValue => new(.9, 1.4, .5, .9, 1),
        MarketBuyer.HardwareExperience => new(.6, .9, 1.2, 1.2, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(buyer))
    };

    internal static double Temperature(string region, int year) =>
        (year < 1980 ? 1.2 : year < 1990 ? 1 : year < 2000 ? .9 : year < 2010 ? .8 : .7) *
        (EconomicRegionCatalog.LegacyId(region) == "EM" ? 1.2 : region == "NA" ? .95 : 1);

    // Numeric v1 §5.3. The signed adjustment lets poor word-of-mouth grow with install base too.
    internal static double Reputation(double expert, double player, double peer, int age, double installed, double median)
    {
        double t = Math.Clamp(age / 6d, 0, 1);
        double peerAmplification = median > 0 ? 1 + Math.Clamp(installed / median, 0, 2) : 1;
        double Center(double rating) => (Math.Clamp(rating, 0, 100) - 50) / 50;
        return (.60 - .45 * t) * Center(expert) + (.30 + .15 * t) * Center(player) +
            (.10 + .30 * t) * Center(peer) * peerAmplification;
    }

    // Numeric v1 §5.4 and §5.8. Zero spend leaves organic visibility untouched.
    internal static double AdDiscovery(double budget, int months, double match) => budget <= 0 || months <= 0 ? 1 :
        1 + Math.Min(1.5, .45 * Math.Log(1 + budget)) * Math.Max(.4, Math.Pow(.9, months - 1)) * match;

    internal static double RegionalPrice(double price, RegionalPriceTier tier) => price * (tier switch
    {
        RegionalPriceTier.Low => .85, RegionalPriceTier.Parity => 1, RegionalPriceTier.High => 1.15,
        _ => throw new ArgumentOutOfRangeException(nameof(tier))
    });

    // Numeric v1 §5.5. 1 / PriceCoefficient is the effective ratio in the logit.
    internal static double PriceCoefficient(double ratio) => ratio <= 1 ? 1 + .6 * (1 - ratio) :
        1 / (1 + 1.4 * Math.Pow(ratio - 1, 1.25));

    internal static double PurchasingPower(string region) => Profile(region).Power;

    internal static double PurchasingPower(string region, int year) =>
        PurchasingPower(region) * EmpireRegionalEconomyData.IncomeFactor(region, year);

    // Numeric v1 §5.7. Join the linear eras at 2000 (1), 2009 (.7) and 2019 (.5).
    internal static double PiracyRate(string region, int year) => Profile(region).Piracy *
        (year <= 2000 ? 1 : year <= 2009 ? 1 - .3 * (year - 2000) / 9 : Math.Max(.5, .7 - .2 * (year - 2009) / 10));

    // The same normalizer is used by the existing hardware/OS kernel. Last slot is the outside option.
    internal static void Normalize(Span<double> logWeights)
    {
        double max = double.NegativeInfinity;
        foreach (double value in logWeights) max = Math.Max(max, value);
        double sum = 0;
        for (int i = 0; i < logWeights.Length; ++i) sum += logWeights[i] = Math.Exp(logWeights[i] - max);
        for (int i = 0; i < logWeights.Length; ++i) logWeights[i] /= sum;
    }

    private static Choice MakeChoice(RegionalMarketOffer offer, Buyer weights, Region region, double median, double temperature,
        bool enterprise)
    {
        double price = RegionalPrice(offer.Price, offer.PriceTier);
        double comparison = offer.ComparablePrice is double equivalent ? RegionalPrice(equivalent, offer.PriceTier) : price;
        double ratio = comparison > 0 ? comparison / (offer.FairPrice * region.Power) : 0;
        double priceUtility = price > 0 || offer.ZeroPriceUtility
            ? weights.Price * Math.Log(Math.Max(1e-300, PriceCoefficient(ratio))) : 0;
        double rep = Reputation(offer.ExpertRating, offer.PlayerRating, offer.PeerRating, offer.AgeMonths, offer.Installed, median);
        double score = weights.Performance * Math.Log(offer.PerformanceRatio) + priceUtility + weights.Catalog * offer.Catalog +
            weights.Reputation * rep - offer.Fatigue - offer.SwitchingCost;
        if (enterprise) score += .8 * offer.Support + .8 * offer.VendorSurvival;
        double launch = 2 - Math.Clamp(offer.AgeMonths / 12d, 0, 1);
        double reach = Math.Clamp(offer.Reach * launch * offer.FreeDiscovery * AdDiscovery(offer.AdBudget, offer.AdMonths, offer.AdMatch), 0, offer.ReachLimit);
        // Numeric v1 §5.3. Negative credibility modifier, never an ad conversion bonus.
        double distrust = offer.HighAdTier && offer.PlayerRating < 60 ? Math.Log(.75) : 0;
        return new(offer, reach, score / temperature + distrust + Math.Log(offer.Conversion), price, ratio);
    }

    private static void CheckOffer(RegionalMarketOffer offer)
    {
        double[] inputs = [offer.PerformanceRatio, offer.Price, offer.FairPrice, offer.Catalog, offer.ExpertRating,
            offer.PlayerRating, offer.PeerRating, offer.Reach, offer.ReachLimit, offer.Fatigue, offer.SwitchingCost, offer.Support,
            offer.VendorSurvival, offer.Installed, offer.AdBudget, offer.AdMatch, offer.FreeDiscovery, offer.Conversion];
        if (string.IsNullOrWhiteSpace(offer.Id) || inputs.Any(x => !double.IsFinite(x)) || offer.PerformanceRatio <= 0 ||
            offer.ComparablePrice is double comparison && (!double.IsFinite(comparison) || comparison < 0 || comparison > 0 && offer.FairPrice <= 0) ||
            offer.ReachLimit is < 0 or > 1 || offer.Conversion <= 0 || offer.Price < 0 || offer.Price > 0 && offer.FairPrice <= 0 || offer.Capacity < 0 || double.IsNaN(offer.Capacity))
            throw new ArgumentException("Invalid regional market offer");
    }

    // Numeric v1 §5.6. Offers share a regional cohort; prospects are counted at most once even when several listings are seen.
    internal static RegionalMarketResult Settle(string region, int year, int serialMonth, MarketBuyer buyer,
        double demand, IReadOnlyList<RegionalMarketOffer> offers, RegionalMarketWaitState wait = null) =>
        SettleCore(region, year, serialMonth, buyer, demand, offers, wait, null);

    internal static RegionalMarketResult SettleGame(string region, int year, int serialMonth, MarketBuyer buyer,
        double demand, IReadOnlyList<RegionalMarketOffer> offers, RegionalMarketWaitState wait, string titleId) =>
        SettleCore(region, year, serialMonth, buyer, demand, offers, wait, titleId);

    private static RegionalMarketResult SettleCore(string region, int year, int serialMonth, MarketBuyer buyer,
        double demand, IReadOnlyList<RegionalMarketOffer> offers, RegionalMarketWaitState wait, string stockoutTitle)
    {
        if (!double.IsFinite(demand) || demand < 0) throw new ArgumentOutOfRangeException(nameof(demand));
        if (wait?.LastMonth is int last && serialMonth <= last)
            throw new InvalidOperationException("Regional buyer cohort already settled through this month");
        var profile = Profile(region);
        profile = profile with { Power = profile.Power * EmpireRegionalEconomyData.IncomeFactor(region, year) };
        var weights = Weights(buyer);
        double temperature = Temperature(region, year);
        var installed = offers.Where(o => o.Reach > 0).Select(o => o.Installed).OrderBy(x => x).ToArray();
        double median = installed.Length == 0 ? 0 : (installed[(installed.Length - 1) / 2] + installed[installed.Length / 2]) / 2;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var choices = new List<Choice>(offers.Count);
        foreach (var offer in offers)
        {
            CheckOffer(offer);
            if (!seen.Add(offer.Id)) throw new ArgumentException("Duplicate regional market offer ID");
            choices.Add(MakeChoice(offer, weights, profile, median, temperature, buyer == MarketBuyer.LargeBusiness));
        }
        var shelf = choices.OrderByDescending(c => c.Reach).ThenBy(c => c.Offer.Id, StringComparer.Ordinal).ToArray();
        double decay = wait?.LastMonth is int prior ? Math.Pow(.85, serialMonth - (double)prior) : 0;
        // Shared stockout demand can discover competing listings the following month.
        int retry = stockoutTitle == null ? -1 : Array.FindIndex(shelf, c => c.Offer.Id == stockoutTitle && c.Reach > 0);
        bool open = stockoutTitle == null ? shelf.Length > 0 && shelf[0].Reach > 0 : retry >= 0;
        double stockout = (wait?.Stockout ?? 0) * decay;
        double returned = open ? stockout : 0;
        var pending = new Dictionary<string, RegionalMarketWaitEntry>(StringComparer.Ordinal);
        foreach (var c in shelf)
        {
            if (wait == null || !wait.Products.TryGetValue(c.Offer.Id, out var previous)) continue;
            double fraction = 0;
            if (c.Reach > 0)
            {
                if (c.Price < previous.Price) fraction += Math.Min(.6, Math.Floor(Math.Max(0, 1 - c.Ratio) * 10 + 1e-9) * .15);
                if (c.Offer.PlayerRating - previous.PlayerRating >= 5) fraction += .20;
                if (c.Offer.MajorVersion && c.Offer.PlayerRating >= previous.PlayerRating) fraction += .25;
            }
            double remaining = previous.Units * decay;
            double back = remaining * Math.Min(.6, fraction);
            returned += back;
            pending.Add(c.Offer.Id, new(remaining - back, c.Price, c.Offer.PlayerRating));
        }

        double total = demand + returned;
        double rememberedOrders = retry >= 0 ? stockout : 0;
        double discoveryPool = total - rememberedOrders;
        var ordered = new double[shelf.Length];
        double noticedNonbuyers = 0;
        double waitWeight = Math.Log(weights.Outside);
        // Audience tiers expose nested subsets, since only marginal reach is supplied by adapters.
        // Remove the undiscovered tail before applying conditional logit within each visible shelf.
        var logWeights = new double[shelf.Length + 1];
        for (int end = 1; end <= shelf.Length; ++end)
        {
            double next = end < shelf.Length ? shelf[end].Reach : 0;
            double segment = discoveryPool * (shelf[end - 1].Reach - next);
            if (segment <= 0) continue;
            for (int j = 0; j < end; ++j) logWeights[j] = shelf[j].Score;
            logWeights[end] = waitWeight;
            Normalize(logWeights.AsSpan(0, end + 1));
            for (int j = 0; j < end; ++j) ordered[j] += segment * logWeights[j];
            // Split attributed waiting prospects across visible offers, with no duplicate entrants.
            double nonbuyers = segment * logWeights[end];
            noticedNonbuyers += nonbuyers;
            if (wait != null)
                for (int j = 0; j < end; ++j)
                {
                    var c = shelf[j];
                    double existing = pending.TryGetValue(c.Offer.Id, out var row) ? row.Units : 0;
                    pending[c.Offer.Id] = new(existing + .5 * nonbuyers / end, c.Price, c.Offer.PlayerRating);
                }
        }

        // The game ledger owns these failed checkouts. Retry its still-open listing directly.
        if (rememberedOrders > 0) ordered[retry] += rememberedOrders;

        double piracy = PiracyRate(region, year);
        double newStockout = 0, sold = 0;
        var orders = new Dictionary<string, RegionalMarketOrder>(StringComparer.Ordinal);
        for (int i = 0; i < shelf.Length; ++i)
        {
            var c = shelf[i];
            double units = Math.Min(ordered[i], c.Offer.Capacity);
            newStockout += ordered[i] - units;
            sold += units;
            double pirated = c.Offer.Piratable && c.Price > 0 ? units * piracy : 0;
            double paid = c.Price > 0 ? units - pirated : 0;
            orders.Add(c.Offer.Id, new(units, paid, pirated, paid * c.Price, c.Price, total > 0 ? units / total : 0));
        }
        if (wait != null)
        {
            wait.Products = pending;
            wait.Stockout = (open ? 0 : stockout) + newStockout;
            wait.LastMonth = serialMonth;
        }
        return new(orders, total, Math.Max(0, total - sold), returned, .5 * noticedNonbuyers + newStockout);
    }
}
