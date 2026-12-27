using System;

/// <summary>A level monthly cash-flow scenario in the campaign cash unit.</summary>
/// <remarks>
/// Capacities use the same reference units as the foundry settlement denominator.
/// Only supplier invoices from paid, share-eligible spot trades can support the cash flow.
/// A null invoice scenario means evidence is unavailable. Zero is an explicit assumption.
/// Costs cover the whole new business for a startup and only the increment for an incumbent.
/// </remarks>
internal readonly record struct EcoFoundryInvestmentScenario(
    int SiteCapacity, int OwnedCapacity, int AddedCapacity,
    decimal? MonthlyBaselineSpotInvoices, decimal? MonthlyIncrementalSpotInvoices,
    decimal LineCost, decimal MovingCost, decimal ConstructionOperatingCost,
    decimal MonthlyIncrementalOperatingCost, int OperatingMonths);

internal readonly record struct EcoFoundryOwnSettlementScenario(
    int SiteCapacity, int OwnedCapacity, int AddedCapacity, decimal? MonthlyReceivedOperatorShare,
    decimal LineCost, decimal MovingCost, decimal ConstructionOperatingCost,
    decimal MonthlyIncrementalOperatingCost, int OperatingMonths);

internal readonly record struct EcoFoundryInvestmentEstimate(
    decimal? MonthlyIncrementalShare, decimal? LifetimeIncrementalShare,
    decimal TotalCost, decimal? NetCashFlow)
{
    internal const int ConstructionMonths = 4;
    internal const int MaximumOperatingMonths = 96;
    internal bool PaysBack { get; private init; }

    /// <summary>Estimate undiscounted incremental cash flow from a supplied scenario.</summary>
    /// <remarks>
    /// ConstructionOperatingCost is the aggregate cost during all four months before commissioning.
    /// MonthlyIncrementalOperatingCost applies from commissioning through the selected horizon.
    /// Scenario amounts are rounded once per result. Real settlement floors each individual invoice share.
    /// </remarks>
    internal static EcoFoundryInvestmentEstimate Calculate(EcoFoundryInvestmentScenario scenario)
    {
        decimal totalCost = ValidateAndTotalCost(scenario);
        if (scenario.MonthlyBaselineSpotInvoices is not { } baseline ||
            scenario.MonthlyIncrementalSpotInvoices is not { } additional)
            return new(null, null, RoundCash(totalCost), null);

        decimal oldFraction = (decimal)scenario.OwnedCapacity / scenario.SiteCapacity;
        decimal newFraction = (scenario.OwnedCapacity + (decimal)scenario.AddedCapacity) /
            (scenario.SiteCapacity + (decimal)scenario.AddedCapacity);
        const decimal operatorShare = .25m;
        decimal monthlyShare = (baseline + additional) * (operatorShare * newFraction) -
            baseline * (operatorShare * oldFraction);
        return FromMonthlyShare(monthlyShare, totalCost, scenario.OperatingMonths);
    }

    /// <summary>Estimate the gain in the operator’s share using its own same-month receipts.</summary>
    internal static EcoFoundryInvestmentEstimate CalculateFromOwnSettlements(EcoFoundryOwnSettlementScenario scenario)
    {
        if (scenario.OwnedCapacity <= 0 || scenario.MonthlyReceivedOperatorShare is < 0m)
            throw new ArgumentOutOfRangeException(nameof(scenario), "Invalid own foundry settlement scenario");
        decimal totalCost = ValidateAndTotalCost(new(scenario.SiteCapacity, scenario.OwnedCapacity,
            scenario.AddedCapacity, null, null, scenario.LineCost, scenario.MovingCost,
            scenario.ConstructionOperatingCost, scenario.MonthlyIncrementalOperatingCost, scenario.OperatingMonths));
        if (scenario.MonthlyReceivedOperatorShare is not { } received)
            return new(null, null, RoundCash(totalCost), null);

        decimal shareGainRatio = scenario.AddedCapacity * (decimal)(scenario.SiteCapacity - scenario.OwnedCapacity) /
            (scenario.OwnedCapacity * (scenario.SiteCapacity + (decimal)scenario.AddedCapacity));
        return FromMonthlyShare(received * shareGainRatio, totalCost, scenario.OperatingMonths);
    }

    private static decimal ValidateAndTotalCost(EcoFoundryInvestmentScenario scenario)
    {
        if (scenario.SiteCapacity <= 0 || scenario.OwnedCapacity < 0 || scenario.OwnedCapacity > scenario.SiteCapacity ||
            scenario.AddedCapacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(scenario), "Invalid foundry capacity scenario");
        if (scenario.OperatingMonths is < 1 or > MaximumOperatingMonths)
            throw new ArgumentOutOfRangeException(nameof(scenario), "Operating horizon is outside the line lifetime");
        if (scenario.MonthlyBaselineSpotInvoices is < 0m || scenario.MonthlyIncrementalSpotInvoices is < 0m ||
            scenario.LineCost < 0m || scenario.MovingCost < 0m || scenario.ConstructionOperatingCost < 0m ||
            scenario.MonthlyIncrementalOperatingCost < 0m)
            throw new ArgumentOutOfRangeException(nameof(scenario), "Invoice and cost assumptions must be nonnegative");

        return scenario.LineCost + scenario.MovingCost + scenario.ConstructionOperatingCost +
            scenario.MonthlyIncrementalOperatingCost * scenario.OperatingMonths;
    }

    private static EcoFoundryInvestmentEstimate FromMonthlyShare(decimal monthlyShare, decimal totalCost, int operatingMonths)
    {
        decimal lifetimeShare = monthlyShare * operatingMonths;
        decimal netCashFlow = lifetimeShare - totalCost;
        return new(RoundCash(monthlyShare), RoundCash(lifetimeShare), RoundCash(totalCost),
            RoundCash(netCashFlow)) { PaysBack = netCashFlow >= 0m };
    }

    private static decimal RoundCash(decimal value) => decimal.Round(value, 2, MidpointRounding.ToEven);
}
