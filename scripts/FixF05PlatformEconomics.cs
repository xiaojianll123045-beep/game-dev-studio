using System;
using System.Text.Json;

internal sealed record F05PlatformSettings(double ClosedAccessFloor, double MarketDepthWeight, double MinimumClosedSdk,
    double EngineeringMonths, double LaunchSellThrough, double LaunchCatalogueWeight, double LaunchCancellationShare, int LaunchGraceMonths, int ExitReviewMonths,
    double MonthlySupportCost, double OsPortPremium, double MinimumOsPortDeposit, double OsSponsorBudgetShare);

internal static class F05PlatformEconomics
{
    internal const int MaximumEngineeringMonths = 12;

    internal static F05PlatformSettings Load(string json) => JsonSerializer.Deserialize<F05PlatformSettings>(json,
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new JsonException("Missing platform ecology rules");

    internal static double HardwareThreshold(double regionalInstalled) => Math.Max(2_000, .005 * regionalInstalled);

    internal static double Willingness(F05PlatformSettings rules, long units, double regionalInstalled, double openness,
        double royaltyRate, double tools, double compiler, int exclusives, double pressure)
    {
        double threshold = HardwareThreshold(regionalInstalled);
        double scale = Math.Max(0, (units - threshold) / (20 * threshold));
        double reach = 1 - Math.Exp(-scale) + rules.MarketDepthWeight * Math.Log(1 + scale);
        double access = Math.Clamp(openness, rules.ClosedAccessFloor, 1);
        return 100 * reach * access * (1 - Math.Clamp(royaltyRate, 0, 1)) * Math.Clamp((tools + compiler) / 100, 0, 2) *
            Math.Max(.6, Math.Pow(.92, Math.Max(0, exclusives))) * Math.Clamp(pressure, 0, 1);
    }

    internal static int EngineeringDelay(F05PlatformSettings rules, double portCost) =>
        (int)Math.Clamp(Math.Ceiling(rules.EngineeringMonths * portCost), 1, MaximumEngineeringMonths);

    internal static long LaunchAudience(F05PlatformSettings rules, long production) =>
        (long)Math.Floor(Math.Max(0, production) * rules.LaunchSellThrough);

    internal static bool TryOsPortTerms(F05PlatformSettings rules, long labor, out long cost, out long deposit)
    {
        cost = deposit = 0;
        decimal total = Math.Ceiling(labor * (1 + (decimal)rules.OsPortPremium));
        if (total <= 0 || total > long.MaxValue) return false;
        cost = (long)total;
        deposit = (long)Math.Ceiling(total * (decimal)rules.MinimumOsPortDeposit);
        return true;
    }

    internal static bool CanExit(int month, int release, bool exclusive, int until, int committedThrough, int samples,
        double contribution, F05PlatformSettings rules) => month - release >= rules.ExitReviewMonths &&
        (month - release) % rules.ExitReviewMonths == 0 && samples >= rules.ExitReviewMonths &&
        month > committedThrough && (!exclusive || until >= 0 && month > until) &&
        contribution < rules.MonthlySupportCost * rules.ExitReviewMonths;
}
