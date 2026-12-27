using System.Collections.Generic;

public enum DmUnitRisk { Missing, Safe, Warning, Exhausted, Defaulted }
public enum DmUnitCoverage { Missing, Partial, Complete, Unauthorized }

// Counts in the distribution refer to households. Amounts use the indicated currency’s minor unit.
public sealed record DmUnitSpendingBand(long LowerMinor, long? UpperExclusiveMinor, long Count);

// The published annual calibration series is presentation context, separate from cleared market metrics.
public sealed record DmUnitCountryReference(int Year, long Population, long ComputerUsers, bool Estimated);

public sealed record DmUnitCountrySnapshot(string CountryCode, int? Month = null, string Currency = null,
    long? Population = null, long? ComputerUsers = null, long? Potential = null, long? Purchased = null,
    long? Blocked = null, IReadOnlyList<DmUnitSpendingBand> SpendingBands = null)
{
    public long? Stockout { get; init; }
    public DmUnitCountryReference Reference { get; init; }
    public string PopulationSource { get; init; }
    public DmUnitCoverage PopulationCoverage { get; init; }
    public DmUnitCoverage MarketCoverage { get; init; }
    public DmUnitCoverage SpendingCoverage { get; init; }
}

public sealed record DmUnitCompanySnapshot(string CompanyId, int? Month = null, string Currency = null,
    long? RevenueMinor = null, long? ProfitMinor = null, long? NetCashFlowMinor = null,
    DmUnitRisk Risk = DmUnitRisk.Missing, int? RunwayMonth = null)
{
    public int? NextDueMonth { get; init; }
    public bool? HasUpcomingDebt { get; init; }
    public DmUnitCoverage DebtCoverage { get; init; }
    public bool? HasOverdueDebt { get; init; }
    public int? NextBankOrBondDueMonth { get; init; }
}

public sealed record DmUnitRegionSnapshot(string RegionId, int? Month = null)
{
    public long? Population { get; init; }
    public long? ComputerUsers { get; init; }
    public int? CoveredEconomies { get; init; }
    public int TotalEconomies { get; init; }
    public decimal? CoveredPenetration { get; init; }
    public DmUnitCoverage PopulationCoverage { get; init; }
    public string Currency { get; init; }
    public long? HouseholdBudgetMinor { get; init; }
    public long? HouseholdSpentMinor { get; init; }
    public long? HardwareSavingsOpeningMinor { get; init; }
    public long? HardwareSavingsSpentMinor { get; init; }
    public long? HardwareSavingsDepositedMinor { get; init; }
    public long? HardwareSavingsClosingMinor { get; init; }
    public long? HardwareSavingsAvailableClosingMinor { get; init; }
    // Waiting at close includes deposits, pending refunds and deferred refunds.
    public long? HardwareSavingsPendingClosingMinor { get; init; }
    public long? HardwareSavingsRefundedMinor { get; init; }
    public long? HardwareSavingsPendingRefundMinor { get; init; }
    public long? HardwareSavingsDeferredRefundMinor { get; init; }
    public long? HardwareOrdinaryRefundMinor { get; init; }
    public DmUnitCoverage SavingsCoverage { get; init; }
}

// The market publisher must apply disclosure rules and remove small cells before submitting a row.
// This input is country-wide public data, never per-household records or a revocable private grant.
internal sealed record DmUnitCountryPublication(string CountryCode, int Month,
    DmUnitCoverage MarketCoverage, long? Purchased, long? Blocked, long? Stockout,
    DmUnitCoverage SpendingCoverage, string Currency, IReadOnlyList<DmUnitSpendingBand> SpendingBands);

// An already settled and authorized risk result for the player, including authoritative due coverage.
internal sealed record DmUnitPlayerRiskPublication(int Month, DmUnitRisk Risk, int? RunwayMonth,
    int? NextDueMonth, bool? HasUpcomingDebt);
