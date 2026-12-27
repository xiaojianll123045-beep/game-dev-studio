using System;
using System.Numerics;
using System.Collections.Generic;

internal static class SoftwareMarket
{
    [GameplayTable(0, 10000000)]
    private static readonly int[,] Pool = {{340000,1300000},{1100000,3700000},{650000,3150000},{25000,220000},{710000,1900000}};
    [GameplayTable(0, 10000000)]
    private static readonly int[,] PriorPool = {{300000,1150000},{930000,2850000},{520000,2500000},{14000,175000}};
    [GameplayTable(0, 100)]
    private static readonly int[] Interest = {67,61,47,8,64};
    [GameplayTable(0, 100)]
    private static readonly int[,] Mix = {{39,20,18,23},{32,26,28,14},{33,18,35,14},{23,8,23,46},{35,21,22,22}};
    [GameplayTable(0, 100)]
    internal static readonly int[,] Weights = {{55,16,19,10},{67,17,8,8},{50,22,18,10},{46,28,14,12}};
    [GameplayTable(1, 1000)]
    private static readonly int[] Reach = {85,120,90,105,140};
    [GameplayTable(0, 10)]
    private static readonly double[] BuyFit = {.96,.57,.57,.97,.76};
    [GameplayTable(0, 100)]
    private static readonly int[] AdFriction = {23,3,7,29,9}, PurchaseFriction = {24,4,17,15,8};
    [GameplayTable(0, 1)]
    private static readonly double[] Keep = {.70,.70,.85,.70,.75};
    internal static int Count(int bits) => BitOperations.PopCount((uint)bits);
    internal const long MaxAudience = 1_000_000_000_000;
    internal static long Audience(SoftwareProject p, int year, IndustryMarketPeriod? period = null)
    {
        int platform = p.Platform, region = p.Overseas ? 1 : 0;
        long pool = Pool[platform,region] * 1000L;
        if (period is { } era) pool = (long)Math.Round(pool * era.Potential / era.Rules.TargetScale);
        else if (year <= 2025 && platform < 4) pool -= (pool - PriorPool[platform,region] * 1000L) / 6;
        else if (year > 2026) pool += pool * Math.Min(30, year - 2026) / 100;
        long baseline = Math.Min(MaxAudience, pool * Interest[platform] * Mix[platform,Math.Min(p.Genre, Mix.GetLength(1) - 1)] / 10000);
        return !GameplayInterceptors.Listening(GameplayInterceptors.SoftwareAudience) ? baseline : (long)GameplayInterceptors.Number(
            GameplayInterceptors.SoftwareAudience, new() { ["platform"] = platform, ["genre"] = p.Genre, ["year"] = year, ["overseas"] = p.Overseas }, () => baseline, 0, MaxAudience);
    }
    private static double PaidFit(SoftwareProject p)
    {
        if (!GameplayInterceptors.Listening("software.paid_fit")) return BasePaidFit(p);
        return (double)GameplayInterceptors.Number("software.paid_fit", new() { ["p"] = p?.Name ?? "" },
            () => BasePaidFit(p), 0, 10);
    }

    private static double BasePaidFit(SoftwareProject p) => p.Mode switch
    {
        SoftwareMode.Buyout => BuyFit[p.Platform] * 44 / (44 + p.Price) * 180 / (180 + Math.Max(0,p.Price-100)),
        SoftwareMode.Subscription => BuyFit[p.Platform] * 20 / (20 + p.MonthlyPrice) * 90 / (90 + Math.Max(0,p.MonthlyPrice-36)),
        _ => 1
    };
    private static int AdPenalty(SoftwareProject p)
    {
        if (!GameplayInterceptors.Listening("software.ad_penalty")) return BaseAdPenalty(p);
        return (int)GameplayInterceptors.Number("software.ad_penalty", new() { ["p"] = p?.Name ?? "" },
            () => BaseAdPenalty(p), 0, 100);
    }

    private static int BaseAdPenalty(SoftwareProject p) => p.HasAds && p.Ads > 0 ? AdFriction[p.Platform] + p.Ads * (3 + 4 * p.AdStrength) : 0;
    private static int PurchasePenalty(SoftwareProject p)
    {
        if (!GameplayInterceptors.Listening("software.purchase_penalty")) return BasePurchasePenalty(p);
        return (int)GameplayInterceptors.Number("software.purchase_penalty", new() { ["p"] = p?.Name ?? "" },
            () => BasePurchasePenalty(p), 0, 100);
    }

    private static int BasePurchasePenalty(SoftwareProject p) => p.HasPurchases && p.Purchases > 0 ? PurchaseFriction[p.Platform] + p.Purchases * (3 + 3 * p.PurchaseStrength) : 0;
    internal static int Rating(SoftwareProject p)
    {
        double score = 0;
        for (int i = 0; i < 4; i++) score += p.Metrics[i] * (p.ProductLine == null ? Weights[p.Genre,i] : SoftwareProductLine.Weight((SoftwareCategory)p.Genre, i)) / 100;
        int rating = Math.Clamp((int)Math.Round(score - p.Bugs - Math.Max(0,p.Bugs-5) - Math.Ceiling(p.Ai/10d) -
            (AdPenalty(p)+2)/3 - (PurchasePenalty(p)+2)/3 - (1-PaidFit(p))*12),0,100);
        return !GameplayInterceptors.Listening(GameplayInterceptors.SoftwareRating) ? rating : (int)GameplayInterceptors.Number(
            GameplayInterceptors.SoftwareRating, new() { ["platform"] = p.Platform, ["genre"] = p.Genre, ["name"] = p.Name ?? "" }, () => rating, 0, 100);
    }
    internal static SoftwareRelease Forecast(SoftwareProject p, int year, int fans, IndustryMarketPeriod? period = null, double payroll = 0)
    {
        long audience = Audience(p, year, period);
        double baseAudience = audience / (period?.Potential ?? 1);
        double capacity = period?.Rules.SoftwareCapacity(p.MaterialsPaid, fans, payroll + p.MaterialsPaid) ?? 0;
        int preferred = p.Overseas ? 6 : 5;
        double demand = 12 + 12 * Math.Log10(1 + baseAudience/10000d) + (period == null && year >= 2026 ? 10 : 8) + p.Quality/2 + (p.Platform == 1 ? 12 : 0) +
            (p.Scope-1)*8 + Count(p.Features)*4 + Count(p.Features & preferred)*6 + Math.Min(30,fans/12);
        demand *= Reach[p.Platform]/100d * (p.Overseas ? .95 : 1) * (p.Mode == SoftwareMode.Buyout ? 1 : p.Mode == SoftwareMode.Subscription ? 1.4 : period == null && year >= 2026 ? 12 : 9);
        demand *= (1-AdPenalty(p)/100d) * (1-PurchasePenalty(p)/100d) * PaidFit(p) * (1-.65*Math.Pow(p.Ai/100d,1.3));
        demand *= p.Deal switch { SoftwareDeal.Guarantee => 1.09, SoftwareDeal.Joint => 1.32, _ => 1 };
        return new SoftwareRelease {Plan=p, Audience=audience, BaseAudience=baseAudience, DistributionCapacity=capacity, Demand=demand, Bugs=p.Bugs, Rating=Rating(p),
            Guarantee=0};
    }
    private static long Whole(double amount, out double carry)
    {
        long value = (long)Math.Floor(amount);
        carry = amount - value;
        return value;
    }
    // Every title sees the same opening market, independent of library iteration order.
    // A rival's launch attracts more attention than its back catalog in the same segment.
    internal sealed class MarketDay
    {
        private readonly Dictionary<(int, int, bool), double> _supply = new();
        private readonly int _day;
        private readonly int _month;
        internal IndustryMarketPeriod? Period { get; }
        internal double YearFraction { get; }
        internal MarketDay(int day, IEnumerable<SoftwareRelease> library, StudioCalendar calendar = default, IndustryMarketPeriod? period = null)
        {
            Period = period;
            _day = day;
            _month = calendar.MonthOf(day);
            int yearStart = _month / 12 * 12;
            int firstDay = calendar.Start(yearStart);
            YearFraction = (day - 1d - firstDay) / Math.Max(1, calendar.Start(yearStart + 12) - firstDay);
            foreach (var release in library)
            {
                var p = release.Plan;
                var key = (p.Genre, p.Platform, p.Overseas);
                _supply[key] = _supply.GetValueOrDefault(key) + Weight(p);
            }
        }
        private double Weight(SoftwareProject p) => .23 / (1 + Math.Max(0, _day - p.LaunchDay) / 35d);
        internal double Pressure(SoftwareProject p, bool listed)
        {
            double rivals = _supply.GetValueOrDefault((p.Genre, p.Platform, p.Overseas)) - (listed ? Weight(p) : 0);
            // Competing store launches rotate by region and category every month.
            double outside = .10 + .045 * ((_month % 5 + p.Genre + 2 * p.Platform + (p.Overseas ? 2 : 0)) % 5);
            double supply = outside + Math.Max(0, rivals);
            return supply / (1 + supply);
        }
    }
    internal static int Phase(int age) => age < 7 ? 0 : age < 30 ? 1 : age < 90 ? 2 : 3;
    private static double Exposure(SoftwareRelease r, int day, int age)
    {
        double discovery = .84 * Math.Exp(-age / 9d) + .16 / Math.Pow(1 + age / 45d, 1.3);
        int since = day - r.UpdatedDay;
        return discovery + (r.LastUpdate switch
        {
            SoftwareUpdate.Compatibility => .07 * Math.Exp(-since / 30d),
            SoftwareUpdate.Content => .14 * Math.Exp(-since / 15d),
            _ => 0
        });
    }
    private static int PaymentPressure(SoftwareProject p) =>
        (p.HasAds ? p.Ads * (1 + p.AdStrength) : 0) + (p.HasPurchases ? p.Purchases * (1 + p.PurchaseStrength) : 0);

    private static double PositiveRate(SoftwareRelease r) => Math.Clamp(21 + r.Rating * .8 - r.Bugs * 2 - PaymentPressure(r.Plan), 5, 98) / 100;
    internal static double B04ExpectedApproval(SoftwareRelease release) => PositiveRate(release);
    internal static double CustomerApproval(SoftwareRelease r) => r.Reviews == 0 ? PositiveRate(r) : (double)r.Positive / r.Reviews;
    internal static double RefundRate(SoftwareRelease r, double approval) => Math.Min(.65, .02 + Math.Min(.23, .02 * r.Bugs) + Math.Max(0, .8 - approval) * .5);
    internal static double SubscriptionCancelRate(SoftwareRelease r, double approval) =>
        SubscriptionCancelRate(PaidFit(r.Plan), r.Competition, approval);
    internal static double SubscriptionCancelRate(SoftwareProject plan, double competition, double approval) =>
        SubscriptionCancelRate(PaidFit(plan), competition, approval);
    private static double SubscriptionCancelRate(double paidFit, double competition, double approval) =>
        Math.Clamp(.08 + .35 * (1 - approval) + .20 * (1 - paidFit) + .12 * competition, .08, .8);
    // Compare consumer offers by expected total payments over the same observation window.
    // A common neutral retention prior prevents expensive plans from looking cheaper just because more users quit.
    private static readonly Lazy<double> ComparableSubscriptionPeriods = new(() =>
    {
        int periods = FixF23DecisionRules.Current.SoftwareSubscriptionMonths;
        double neutralRetention = 1 - SubscriptionCancelRate(paidFit: .5, competition: 0, approval: .5);
        return (1 - Math.Pow(neutralRetention, periods)) / (1 - neutralRetention);
    });
    internal static double ComparableCustomerPrice(SoftwareMode mode, double ticket) =>
        mode == SoftwareMode.Subscription ? ticket * ComparableSubscriptionPeriods.Value : ticket;

    internal static double DailyChurn(SoftwareRelease r, double approval) => DailyChurn(r.Plan, r.Competition, approval);
    internal static double DailyChurn(SoftwareProject plan, double competition, double approval) =>
        .009 + (1 - approval) * .026 + PaymentPressure(plan) * .0007 + competition * .012;
    internal static double AdYield(SoftwareProject p) => p.HasAds && p.Ads > 0 ? .09 * (1 + .16 * (p.Ads - 1)) * (.8 + .2 * p.AdStrength) : 0;
    internal static double PurchaseConversion(SoftwareProject p, double approval) => p.HasPurchases && p.Purchases > 0
        ? (.013 + .012 * approval) * (1 + .14 * (p.Purchases - 1)) * (.8 + .2 * p.PurchaseStrength) * (p.HasAds && p.Ads > 0 ? .80 : 1) : 0;
    internal static double ChannelFee(SoftwareProject p, long charges, long ads) => charges * (1 - Keep[p.Platform]) + ads * .30;
    internal static double PublisherShare(SoftwareProject p, int age) => p.Deal == SoftwareDeal.Guarantee && age < 45 ? .34 : p.Deal == SoftwareDeal.Joint && age < 30 ? .16 : 0;
    internal static double ServiceCost(SoftwareProject p, double userDays, long entrants) => userDays * (.012 + .003 * p.Scope) + entrants * .025;

    private static long BillSubscriptions(SoftwareRelease r, int day, long entrants, double approval, int billingMonth, out long lost)
    {
        var p = r.Plan;
        r.RenewalBuckets ??= new long[30];
        int bucket = (day - 1) % r.RenewalBuckets.Length;
        long due = r.RenewalBuckets[bucket];
        double hike = r.F09PriceChangedMonth == billingMonth && r.F09PreviousMonthlyPrice > 0 ?
            Math.Max(0, (double)p.MonthlyPrice / r.F09PreviousMonthlyPrice - 1) : 0;
        double slaLoss = FixF09SoftwareBusiness.Service(r, r.F09Support, r.Active, entrants, 0, 0, 1).SlaLoss;
        double cancelRate = FixF09SoftwareBusiness.CancelRate(r, approval, hike, slaLoss, 0, false, 1);
        lost = Whole(r.LossCarry + due * cancelRate, out double carry);
        r.LossCarry = carry;
        long renewed = due - lost;
        r.Period.Renewals += renewed;
        r.RenewalBuckets[bucket] = renewed + entrants;
        return (renewed + entrants) * p.MonthlyPrice;
    }
    internal static long Trade(SoftwareRelease r, int day, MarketDay market, bool listed, bool acceptOrders = true, int billingMonth = -1)
    {
        var p = r.Plan;
        if (day < p.LaunchDay || day <= r.LastTradeDay) return 0;
        int age = day - p.LaunchDay;
        r.Competition = market.Pressure(p, listed);
        r.SeasonalDemand = 1 + .14 * Math.Cos(2 * Math.PI * (market.YearFraction - p.Genre / 4d));
        double positive = PositiveRate(r);
        double approval = CustomerApproval(r);
        double reachable = 1;
        if (market.Period is { } era && r.DistributionCapacity > 0)
        {
            r.Audience = Math.Max(Math.Max(r.Users, r.Orders), (long)Math.Min(MaxAudience, Math.Round(r.BaseAudience * era.Potential)));
            reachable = era.Reachable(r.DistributionCapacity);
        }
        double visits = r.Demand * reachable * Exposure(r, day, age) * (1 - r.Competition) * r.SeasonalDemand *
            Math.Max(.35, 1 - .04 * r.Bugs) * (.75 + .5 * approval);
        double hostingCapacity = FixF09SoftwareBusiness.HostingWeight(p) > 0 ? r.B05HostingCapacity : 1;
        long remaining = acceptOrders && hostingCapacity > 0 ? Math.Max(0, r.Audience - Math.Max(r.Users, r.Orders)) : 0;
        long entrants = Math.Min(remaining, Whole(r.TrafficCarry + visits, out double carry));
        r.TrafficCarry = entrants < remaining ? carry : 0;

        long receipts = 0, ads = 0, lost;
        if (p.Mode == SoftwareMode.Buyout)
        {
            r.Orders += entrants;
            r.SalesIncome += entrants * p.Price;
            double rate = RefundRate(r, approval);
            long refunds = Whole(r.RefundCarry + entrants * rate, out carry);
            r.RefundCarry = carry;
            r.Refunds += refunds;
            r.RefundAmount += refunds * p.Price;
            entrants -= refunds;
            receipts = entrants * p.Price;
        }
        if (p.Mode == SoftwareMode.Subscription)
        {
            receipts = Whole(BillSubscriptions(r, day, entrants, approval, billingMonth, out lost) * hostingCapacity, out _);
            r.SubscriptionIncome += receipts;
        }
        else
        {
            double churn = DailyChurn(r, approval);
            lost = Whole(r.LossCarry + r.Active * churn, out carry);
            r.LossCarry = carry;
        }
        r.Users += entrants;
        r.Active += entrants - lost;
        r.Period.NewUsers += entrants;
        r.Period.Lost += lost;

        // Advertising is billed per impression and purchases per conversion. Free installs never generate a sale.
        if (p.HasAds && p.Ads > 0)
        {
            double adYield = AdYield(p);
            ads = Whole(r.AdCarry + r.Active * hostingCapacity * adYield, out carry);
            r.AdCarry = carry;
            r.AdIncome += ads;
        }
        if (p.HasPurchases && p.Purchases > 0)
        {
            double conversion = PurchaseConversion(p, approval);
            long purchases = Whole(r.PurchaseCarry + r.Active * hostingCapacity * conversion, out carry);
            r.PurchaseCarry = carry;
            long amount = purchases * 9;
            r.PurchaseIncome += amount;
            receipts += amount;
        }
        long platformFee = Whole(r.PlatformCarry + ChannelFee(p, receipts, ads), out carry);
        r.PlatformCarry = carry;
        r.PlatformFees += platformFee;
        long afterPlatform = receipts + ads - platformFee;
        double share = PublisherShare(p, age);
        long publisherFee = Whole(r.PublisherCarry + afterPlatform * share, out carry);
        r.PublisherCarry = carry;
        r.PublisherFees += publisherFee;
        double supportCarry = r.ServiceCarry;
        long service = r.B05RecordServiceBill(FixF09SoftwareBusiness.Service(r, r.F09Support, r.Active, entrants, 0, 0, 1), ref supportCarry);
        r.ServiceCarry = supportCarry;
        r.ServiceCosts += service;
        r.Period.Service += service;
        r.Period.Receipts = r.Pending;

        long reviews = Whole(r.ReviewCarry + entrants * .075, out carry);
        r.ReviewCarry = carry;
        r.Reviews += reviews;
        r.Positive += Whole(r.PositiveCarry + reviews * positive, out carry);
        r.PositiveCarry = carry;
        r.LastTradeDay = day;
        return entrants;
    }
}
