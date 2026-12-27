using System;
using System.Collections.Generic;
using System.Linq;

namespace WorldEconomy;

internal sealed record FixF21PolicyEra(int From, decimal Rate);

internal sealed record FixF21MonetaryRules(decimal InflationTarget, decimal InflationResponse, decimal PolicySpeed,
    decimal InflationSpeed, decimal MinimumRate, decimal MaximumRate, Dictionary<Area, FixF21PolicyEra[]> NeutralByArea)
{
    internal decimal Neutral(Area area, int year, decimal fallback) =>
        NeutralByArea.GetValueOrDefault(area)?.Where(era => era.From <= year).MaxBy(era => era.From)?.Rate ?? fallback;

    internal (decimal Policy, decimal ExpectedInflation) Step(Area area, int year, decimal fallback,
        decimal? priorRate, decimal? priorInflation, decimal? monthlyInflation)
    {
        decimal neutral = Neutral(area, year, fallback);
        decimal expected = priorInflation ?? InflationTarget;
        if (monthlyInflation is decimal observed)
            expected += InflationSpeed * (Math.Clamp(observed * 12, -.2m, .3m) - expected);
        decimal target = Math.Clamp(neutral + InflationResponse * (expected - InflationTarget), MinimumRate, MaximumRate);
        decimal opening = priorRate ?? neutral;
        return (Math.Round(opening + PolicySpeed * (target - opening), 6), expected);
    }
}
