using System;
using System.Collections.Immutable;
using System.Text.Json.Serialization;

[JsonConverter(typeof(JsonStringEnumConverter<TechnologyDiffusionStage>))]
public enum TechnologyDiffusionStage { Theory, Verification, Prototype, Engineering, CommercialDeployment, Adoption, Decline }

public sealed record TechnologyEngineeringOrder(int OrderedMonth, int LastWorkedMonth = -1,
    double Work = 0, int? QualifiedMonth = null, bool Paused = false, decimal Paid = 0);

// Units are non-unique product activations/transactions OR unique network accounts for a given technology,
// never a sum of both measures. The observation month is the date of the underlying market receipt.
public sealed record TechnologyMarketDiffusion(TechnologyDiffusionStage Stage, int FirstDeploymentMonth, int LastObservedMonth,
    double Usage, double PeakUsage, int LowObservations, int? FirstAdoptionMonth, double ReachAtDeployment);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TechnologyDiffusionBook([property: JsonRequired] int Version,
    [property: JsonRequired] ImmutableSortedDictionary<string, TechnologyEngineeringOrder> Engineering,
    [property: JsonRequired] ImmutableSortedDictionary<string, TechnologyMarketDiffusion> PublicMarkets)
{
    internal static TechnologyDiffusionBook Empty { get; } = new(1,
        ImmutableSortedDictionary.Create<string, TechnologyEngineeringOrder>(StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, TechnologyMarketDiffusion>(StringComparer.Ordinal));
}

public sealed record TechnologyDiffusionPreview(TechnologyDiffusionStage Stage, double Progress, double MonthlyProgress,
    long MonthlyCost, double ReachableDemand, string Blocker, bool Ordered, bool CanOrder, TechnologyDiffusionStage? CommercialStage);

internal static class TechnologyDiffusion
{
    // Integration test effort: 30% of research reference person-months, minimum two.
    internal static double RequiredWork(int researchWork) => Math.Max(2, .30 * researchWork);

    internal static TechnologyDiffusionStage ResearchStage(double fundedWork, double required, bool reusablePrototype) => reusablePrototype
        ? TechnologyDiffusionStage.Prototype
        : fundedWork >= required * .35 ? TechnologyDiffusionStage.Verification : TechnologyDiffusionStage.Theory;

    // Quote variable-cost qualification, not a time gate: at most 35% of the total effort per observed month.
    // Design personnel supervise an external validation lot; spending does not purchase progress without them.
    internal static (double Work, long Cost, string Blocker) Quote(double remaining, double required,
        double capability, double facilities, long unitCost, long available, bool licensed)
    {
        if (!licensed) return (0, 0, "license");
        if (remaining <= 0) return (0, 0, "none");
        if (capability <= 0) return (0, 0, "capability");
        if (facilities <= 0) return (0, 0, "facilities");
        double requested = Math.Min(remaining, Math.Min(.35 * required, capability * facilities));
        if (available <= 0) return (0, 0, "cost");
        long cost = (long)Math.Min(available, Math.Ceiling(requested * unitCost));
        return (Math.Min(requested, cost / (double)unitCost), cost, cost < requested * unitCost ? "cost" : "none");
    }

    internal static TechnologyMarketDiffusion Observe(TechnologyMarketDiffusion previous, int month, double measured,
        double reachable, bool accountCensus)
    {
        if (previous != null && previous.LastObservedMonth >= month) return previous;
        if (previous == null) return measured <= 0 ? null : new(TechnologyDiffusionStage.CommercialDeployment,
            month, month, measured, measured, 0, null, reachable);
        // Sales are a flow: track a smoothed demand proxy. Network observations already measure stock.
        // On skipped months we update once, not once for every unobserved month.
        double usage = accountCensus ? measured : .65 * previous.Usage + .35 * measured;
        double peak = Math.Max(previous.PeakUsage, usage);
        int low = usage <= peak * .20 ? Math.Min(3, previous.LowObservations + 1) : 0;
        double adoptionFloor = Math.Clamp(previous.ReachAtDeployment * .002, 10, 10_000);
        int? firstAdoption = previous.FirstAdoptionMonth;
        var stage = previous.Stage;
        if (low >= 3) stage = TechnologyDiffusionStage.Decline;
        else if (measured > 0 && usage >= adoptionFloor &&
            (stage != TechnologyDiffusionStage.Decline || usage >= .35 * peak))
        {
            stage = TechnologyDiffusionStage.Adoption;
            firstAdoption ??= month;
        }
        return previous with { Stage = stage, LastObservedMonth = month, Usage = usage, PeakUsage = peak,
            LowObservations = low, FirstAdoptionMonth = firstAdoption };
    }
}
