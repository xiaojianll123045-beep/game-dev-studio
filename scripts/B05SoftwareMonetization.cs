using System;

internal static class B05SoftwareMonetization
{
    internal static bool B05ZeroPrice(SoftwareMode mode) =>
        mode is SoftwareMode.Free or SoftwareMode.Ads or SoftwareMode.Purchases or SoftwareMode.Combined;

    internal static double B05Discovery(SoftwareMode mode) => B05ZeroPrice(mode)
        ? FixF04MarketRules.Value("freeSoftwareDiscovery") *
            (mode is SoftwareMode.Ads or SoftwareMode.Combined ? FixF04MarketRules.Value("freeSoftwareAdReach") : 1) *
            (mode is SoftwareMode.Purchases or SoftwareMode.Combined ? FixF04MarketRules.Value("freeSoftwareIapReach") : 1)
        : 1;

    internal static double B05ExpectedValue(SoftwareProject plan, double buyers, int competitors, double trust, double unitFee, decimal budget) =>
        B05ChannelValue(plan, buyers, competitors, trust, unitFee, budget, 1,
            1 - FixF08SoftwareTerms.Balance.DirectRate, 1 - FixF08SoftwareTerms.Balance.DirectRate);

    internal static double B05ChannelValue(SoftwareProject plan, double buyers, int competitors, double trust, double unitFee,
        decimal budget, double reach, double firstShare, double renewalShare)
    {
        var terms = FixF08SoftwareTerms.Balance;
        var rules = FixF23DecisionRules.Current;
        double ticket = plan.Mode == SoftwareMode.Subscription ? plan.MonthlyPrice : B05ZeroPrice(plan.Mode) ? 0 : plan.Price;
        const double fairPrice = 44;
        double comparablePrice = SoftwareMarket.ComparableCustomerPrice(plan.Mode, ticket);
        double demand = buyers / (competitors + 1) * (1 + plan.Scope * rules.SoftwareScopeReach) * (1 + trust * rules.SoftwareTrustReach);
        // Use the same zero-price utility and discovery parameters as the regional sales market.
        double customers = Math.Min(buyers, demand * reach * B05Discovery(plan.Mode) * RegionalMarket.PriceCoefficient(comparablePrice / fairPrice) *
            rules.SoftwareCaptureShare / (1 + unitFee / fairPrice));
        // Forecast one acquisition cohort. Renewal and monetizable activity decay under the actual market's churn rules.
        const double approval = .5;
        double competition = competitors / (competitors + 1d);
        int months = rules.SoftwareSubscriptionMonths;
        bool subscription = plan.Mode == SoftwareMode.Subscription;
        double retention = subscription ? 1 - SoftwareMarket.SubscriptionCancelRate(plan, competition, approval) :
            1 - SoftwareMarket.DailyChurn(plan, competition, approval);
        double billedMonths = subscription ? B05RetainedPeriods(retention, months) : 0;
        double userDays = customers * (subscription ? billedMonths * 30 : B05RetainedPeriods(retention, months * 30));
        double charges = subscription ? customers * ticket * (firstShare + (billedMonths - 1) * renewalShare) :
            (customers * ticket + userDays * 9 * SoftwareMarket.PurchaseConversion(plan, approval)) * firstShare;
        double ads = userDays * SoftwareMarket.AdYield(plan) * (1 - terms.AdRate);
        var business = FixF09SoftwareBusiness.Rules;
        double hosting = userDays * FixF09SoftwareBusiness.HostingWeight(plan) * business.HostedUserDay;
        double support = SoftwareMarket.ServiceCost(plan, userDays, (long)customers);
        double discoveryValue = plan.Mode == SoftwareMode.Free ? customers * rules.B05FreeAccountValue : 0;
        return charges + ads - hosting - support - (double)budget + discoveryValue;
    }

    private static double B05RetainedPeriods(double retention, int periods) => retention >= 1 ? periods :
        (1 - Math.Pow(retention, periods)) / (1 - retention);
}

internal sealed partial record FixF23DecisionRules
{
    public double B05FreeAccountValue { get; init; } = 3;
}
