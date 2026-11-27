using System;
using System.Numerics;

internal static class SoftwareMarket
{
    internal static readonly int[] Minimum = {20,36,16,43,46};
    internal static readonly int[] ReviewDays = {0,2,0,2,2};
    internal static readonly int[] PrepDays = {0,5,7,14};
    private static readonly int[] LaunchFees = {820,1350,240,2200,2800};
    private static readonly int[] PriorFees = {680,1100,180,1700};
    private static readonly int[,] Pool = {{340000,1300000},{1100000,3700000},{650000,3150000},{25000,220000},{710000,1900000}};
    private static readonly int[,] PriorPool = {{300000,1150000},{930000,2850000},{520000,2500000},{14000,175000}};
    private static readonly int[] Interest = {67,61,47,8,64};
    private static readonly int[,] Mix = {{39,20,18,23},{32,26,28,14},{33,18,35,14},{23,8,23,46},{35,21,22,22}};
    internal static readonly int[,] Weights = {{55,16,19,10},{67,17,8,8},{50,22,18,10},{46,28,14,12}};
    private static readonly int[] Reach = {85,120,90,105,140};
    private static readonly double[] BuyFit = {.96,.57,.57,.97,.76};
    private static readonly int[] AdFriction = {23,3,7,29,9}, PurchaseFriction = {24,4,17,15,8};
    private static readonly double[] Keep = {.70,.70,.85,.70,.75};
    internal static int Count(int bits) => BitOperations.PopCount((uint)bits);
    internal static int Fee(SoftwareProject p, int year) => p.Platform == 4 || year >= 2026 ? LaunchFees[p.Platform] : (PriorFees[p.Platform] + 5 * LaunchFees[p.Platform]) / 6;
    internal static bool Supports(SoftwareProject p) => !p.HasAds || p.Platform is 1 or 2 or 4;
    internal static int BugLimit(SoftwareProject p) => ReviewDays[p.Platform] == 0 ? 13 : 10;
    internal static int LaunchIn(SoftwareProject p) => Math.Max(ReviewDays[p.Platform] + p.Delay, PrepDays[(int)p.Deal]);
    internal static long Audience(SoftwareProject p, int year)
    {
        int platform = p.Platform, region = p.Overseas ? 1 : 0;
        long pool = Pool[platform,region] * 1000L;
        if (year == 2025 && platform < 4) pool -= (pool - PriorPool[platform,region] * 1000L) / 6;
        if (year > 2026) pool += pool * Math.Min(30, year - 2026) / 100;
        return pool * Interest[platform] * Mix[platform,p.Genre] / 10000;
    }
    private static double PaidFit(SoftwareProject p) => p.Mode != SoftwareMode.Buyout ? 1 : BuyFit[p.Platform] * 44 / (44 + p.Price) * 180 / (180 + Math.Max(0,p.Price-100));
    private static int AdPenalty(SoftwareProject p) => p.HasAds && p.Ads > 0 ? AdFriction[p.Platform] + p.Ads * (3 + 4 * p.AdStrength) : 0;
    private static int PurchasePenalty(SoftwareProject p) => p.HasPurchases && p.Purchases > 0 ? PurchaseFriction[p.Platform] + p.Purchases * (3 + 3 * p.PurchaseStrength) : 0;
    internal static int Rating(SoftwareProject p)
    {
        double score = 0;
        for (int i = 0; i < 4; i++) score += p.Metrics[i] * Weights[p.Genre,i] / 100;
        return Math.Clamp((int)Math.Round(score - p.Bugs - Math.Max(0,p.Bugs-5) - Math.Ceiling(p.Ai/10d) -
            (AdPenalty(p)+2)/3 - (PurchasePenalty(p)+2)/3 - (1-PaidFit(p))*12),0,100);
    }
    internal static SoftwareRelease Forecast(SoftwareProject p, int year, int fans)
    {
        long audience = Audience(p,year);
        int preferred = p.Overseas ? 6 : 5;
        double demand = 12 + 12 * Math.Log10(1 + audience/10000d) + (p.Year >= 2026 ? 10 : 8) + p.Quality/2 + (p.Platform == 1 ? 12 : 0) +
            (p.Scope-1)*8 + Count(p.Features)*4 + Count(p.Features & preferred)*6 + Math.Min(30,fans/12);
        demand *= Reach[p.Platform]/100d * (p.Overseas ? .95 : 1) * (p.Mode == SoftwareMode.Buyout ? 1 : p.Year >= 2026 ? 12 : 9);
        demand *= (1-AdPenalty(p)/100d) * (1-PurchasePenalty(p)/100d) * PaidFit(p) * (1-.65*Math.Pow(p.Ai/100d,1.3));
        demand *= p.Deal switch { SoftwareDeal.Guarantee => 1.09, SoftwareDeal.Joint => 1.32, SoftwareDeal.Sponsored => 1.12, _ => 1 };
        return new SoftwareRelease {Plan=p, Audience=audience, Demand=demand, Bugs=p.Bugs, Rating=Rating(p),
            Guarantee=p.Deal switch {SoftwareDeal.Guarantee => 6000, SoftwareDeal.Sponsored => 3000, _ => 0}};
    }
    private static long Whole(double amount, out double carry)
    {
        long value = (long)Math.Floor(amount);
        carry = amount - value;
        return value;
    }
    internal static long Trade(SoftwareRelease r, int day)
    {
        var p = r.Plan;
        bool paid = p.Mode == SoftwareMode.Buyout;
        int age = Math.Max(0,day-p.LaunchDay);
        double discovery = .84*Math.Exp(-age/6d) + .16/Math.Pow(1+age/38d,1.42);
        int since = day-r.UpdatedDay;
        discovery += r.LastUpdate switch {SoftwareUpdate.Compatibility => .07*Math.Exp(-since/30d), SoftwareUpdate.Content => .14*Math.Exp(-since/15d), _ => 0};
        int pressure = (p.HasAds ? p.Ads*(1+p.AdStrength) : 0) + (p.HasPurchases ? p.Purchases*(1+p.PurchaseStrength) : 0);
        double positive = Math.Clamp(21 + r.Rating*4/5 - r.Bugs*2 - pressure,5,98)/100d;
        double approval = r.Reviews == 0 ? positive : (double)r.Positive/r.Reviews;
        double visits = r.Demand * discovery * Math.Max(.35,1-.04*r.Bugs) * (r.Reviews == 0 ? 1 : .75+.5*approval);
        long traffic = Whole(r.TrafficCarry + visits, out double carry);
        long room = Math.Max(0, r.Audience - Math.Max(r.Users,r.Orders));
        r.TrafficCarry = traffic < room ? carry : 0;
        traffic = Math.Min(room,traffic);
        double keep = p.Deal == SoftwareDeal.Guarantee && age < 45 ? .66 : p.Deal == SoftwareDeal.Joint && age < 30 ? .84 : 1;
        if (paid)
        {
            r.Orders += traffic;
            long refunds = Whole(r.RefundCarry + traffic*Math.Min(.65,.02+Math.Min(.23,.02*r.Bugs)+Math.Max(0,.8-approval)*.5),out carry);
            r.RefundCarry = carry;
            r.Refunds += refunds;
            traffic -= refunds;
            r.SalesIncome += (long)Math.Round(traffic*p.Price*Keep[p.Platform]*keep);
        }
        else
        {
            r.Active = r.Active * (.970+.018*approval) + traffic;
            double ads = p.HasAds && p.Ads > 0 ? .40*.7*(1+.12*(p.Ads-1))*(.8+.2*p.AdStrength) : 0;
            double iap = p.HasPurchases && p.Purchases > 0 ? .90*Keep[p.Platform]*(1+.12*(p.Purchases-1))*(.8+.2*p.PurchaseStrength) : 0;
            double overlap = ads*iap > 0 ? Math.Sqrt(ads*ads+iap*iap)/(ads+iap) : 1;
            r.AdIncome += Whole(r.AdCarry+r.Active*ads*overlap*keep*.45,out carry);
            r.AdCarry = carry;
            r.PurchaseIncome += Whole(r.PurchaseCarry+r.Active*iap*overlap*keep*(.16+.14*approval),out carry);
            r.PurchaseCarry = carry;
        }
        r.Users += traffic;
        long reviews = Whole(r.ReviewCarry+traffic*.075,out carry);
        r.ReviewCarry = carry;
        r.Reviews += reviews;
        r.Positive += Whole(r.PositiveCarry+reviews*positive,out carry);
        r.PositiveCarry = carry;
        return traffic;
    }
}
