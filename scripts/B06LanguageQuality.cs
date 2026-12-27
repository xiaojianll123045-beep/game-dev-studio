#nullable enable
using System;
using System.Collections.Generic;

public sealed record B06LanguageResearchQuote(LanguageResearchQuality? Quality, LanguageResearchEstimate? Estimate,
    string? ReasonKey)
{
    public bool Allowed => ReasonKey == null;
    public string? DisabledReason => Allowed ? null : Loc.Tr(ReasonKey!);
}

internal sealed record B06LanguageBalance(Dictionary<LanguageOrientation, LanguageResearchQuality> Orientations,
    decimal SecondaryWeight, decimal PersonYearsPerQualityPoint, double EaseWork, double ToolingWork,
    double ReliabilityDefects, double ToolingRecovery);

internal static class B06LanguageQuality
{
    internal static bool B06ValidPlan(LanguageResearchPlan? plan) => plan != null && !string.IsNullOrWhiteSpace(plan.Name) &&
        Enum.IsDefined(plan.Tier) && Enum.IsDefined(plan.Primary) &&
        (plan.Secondary is not { } secondary || Enum.IsDefined(secondary) && secondary != plan.Primary) &&
        (plan.Quality is not { } quality || B06ValidAxis(quality.Performance) && B06ValidAxis(quality.EaseOfUse) &&
            B06ValidAxis(quality.Reliability) && B06ValidAxis(quality.Tooling));

    private static bool B06ValidAxis(decimal value) => value is >= 0m and <= 100m;

    internal static (LanguageResearchQuality Quality, decimal Work) B06Design(LanguageResearchPlan plan, int year)
    {
        var rules = FixF11Balance.Current.B06Quality;
        var primary = rules.Orientations[plan.Primary];
        var secondary = plan.Secondary is { } orientation ? rules.Orientations[orientation] : primary;
        var targets = plan.Quality ?? new(0, 0, 0, 0);
        decimal extra = 0;
        decimal Axis(decimal main, decimal additional, decimal target)
        {
            decimal baseline = decimal.Round(main + (additional - main) * rules.SecondaryWeight, 2);
            decimal result = Math.Max(target, baseline);
            extra += result - baseline;
            return result;
        }
        var quality = new LanguageResearchQuality(Axis(primary.Performance, secondary.Performance, targets.Performance),
            Axis(primary.EaseOfUse, secondary.EaseOfUse, targets.EaseOfUse),
            Axis(primary.Reliability, secondary.Reliability, targets.Reliability),
            Axis(primary.Tooling, secondary.Tooling, targets.Tooling));
        decimal work = LanguageResearchNumbers.PersonYears(plan.Tier, plan.Primary, plan.Secondary, year);
        return (quality, work * (1 + extra * rules.PersonYearsPerQualityPoint));
    }

    internal static double B06Axis(decimal? value) => (double)Math.Clamp(((value ?? 50m) - 50m) / 50m, -1m, 1m);
}
