using System;

public partial class GameManager
{
    // B05 valuation snapshot. Resolve all catalog, rule and project reads on the main thread.
    private readonly record struct EcoChannelInput(double Buyers, double Demand, double Discovery, double Price,
        double Capture, double Fee, double Ticket, bool Subscription, double Retention, int Months, double Purchase,
        double Ads, double AdRate, double Hosting, double DayCost, double Service, double FreeValue,
        double Reach = 0, double First = 0, double Renewal = 0, double Cost = 0)
    {
        internal double Value()
        {
            if (Reach <= 0) return double.NegativeInfinity;
            double customers = Math.Min(Buyers, Demand * Reach * Discovery * Price * Capture / (1 + Fee / 44));
            int periods = Subscription ? Months : Months * 30;
            double duration = Retention >= 1 ? periods : (1 - Math.Pow(Retention, periods)) / (1 - Retention);
            double days = customers * (Subscription ? duration * 30 : duration);
            double charges = Subscription ? customers * Ticket * (First + (duration - 1) * Renewal) :
                (customers * Ticket + days * 9 * Purchase) * First;
            double support = days * Service + (long)customers * .025;
            return charges + days * Ads * (1 - AdRate) - days * Hosting * DayCost - support - Cost + customers * FreeValue;
        }
    }

    private static EcoChannelInput EcoChannelBasis(SoftwareProject plan, double buyers, int competitors, double trust, double fee)
    {
        var rules = FixF23DecisionRules.Current;
        bool sub = plan.Mode == SoftwareMode.Subscription;
        double ticket = sub ? plan.MonthlyPrice : B05SoftwareMonetization.B05ZeroPrice(plan.Mode) ? 0 : plan.Price;
        double competition = competitors / (competitors + 1d);
        return new(buyers, buyers / (competitors + 1) * (1 + plan.Scope * rules.SoftwareScopeReach) * (1 + trust * rules.SoftwareTrustReach),
            B05SoftwareMonetization.B05Discovery(plan.Mode), RegionalMarket.PriceCoefficient(SoftwareMarket.ComparableCustomerPrice(plan.Mode, ticket) / 44),
            rules.SoftwareCaptureShare, fee, ticket, sub, sub ? 1 - SoftwareMarket.SubscriptionCancelRate(plan, competition, .5) :
            1 - SoftwareMarket.DailyChurn(plan, competition, .5), rules.SoftwareSubscriptionMonths, SoftwareMarket.PurchaseConversion(plan, .5),
            SoftwareMarket.AdYield(plan), FixF08SoftwareTerms.Balance.AdRate, FixF09SoftwareBusiness.HostingWeight(plan),
            FixF09SoftwareBusiness.Rules.HostedUserDay, .012 + .003 * plan.Scope, plan.Mode == SoftwareMode.Free ? rules.B05FreeAccountValue : 0);
    }
}
