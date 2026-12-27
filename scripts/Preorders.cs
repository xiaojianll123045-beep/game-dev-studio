using System;
using System.Text.Json;

internal static class Preorders
{
    internal sealed record Rules(double LaunchDiscoveryAudience, double ScaleDiscoveryAudience,
        double AudiencePerMarketingBudget, double MaxMarketingAudience, double InitialOrderRate,
        double MonthlyOrderRate, int GrowthMonths, double MinimumTrustConversion, double BaseCancellationRate,
        double LowTrustCancellationWeight, double TrustLossCancellationWeight, double MaxCancellationRate, double WalkUpOverlap);

    internal static Rules Settings => Data.Value;
    private static readonly Lazy<Rules> Data = new(() => JsonSerializer.Deserialize<Rules>(
        FileAccess.GetFileAsString("res://scripts/story_events/preorder_rules.json")));

    internal static float TrustLevel(float trust) => float.IsFinite(trust) ? Math.Clamp(trust, 0, 100) : 0;

    internal static int NewOrders(double audience, double rate, float trust) => (int)Math.Clamp(
        Math.Round(audience * rate * (Settings.MinimumTrustConversion + (1 - Settings.MinimumTrustConversion) * TrustLevel(trust) / 100)),
        0, int.MaxValue);

    internal static double CancellationRate(float openingTrust, float lowestTrust, bool collapse)
    {
        var rules = Settings;
        double loss = Math.Max(0, openingTrust - lowestTrust) / 100;
        double crisis = collapse ? 1 - StoryEventBalance.Config.Trust.PresaleMultiplier : 0;
        return Math.Clamp(rules.BaseCancellationRate + (1 - lowestTrust / 100) * rules.LowTrustCancellationWeight +
            loss * rules.TrustLossCancellationWeight + crisis, 0, rules.MaxCancellationRate);
    }
}
