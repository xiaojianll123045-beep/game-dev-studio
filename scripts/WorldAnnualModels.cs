using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;

public enum WorldAnnualProductKind { Computer, Software, Game }
public enum WorldAnnualEventKind { Delivery, Payment, LoanPayment }
internal enum WorldAnnualStage { Environment, Decisions, Settlement, Closed, Validation, StartingWorker, ReadingResult }
internal sealed record WorldAnnualProgress(WorldAnnualStage Stage, int Year, int CompletedYears, int TotalYears);

internal sealed record WorldAnnualCandidate(DateOnly Cutoff, WorldAnnualSnapshot Snapshot, WorldAnnualYear[] Years,
    string RulesVersion, string DataFingerprint, string ModFingerprint, ulong WorldSeed, string GenerationId, string SnapshotHash)
{
    [JsonIgnore] public string[] YearHashes => Years.Select(year => year.Hash).ToArray();
}

public sealed record WorldAnnualSnapshot(DateOnly ClosedThrough, WorldAnnualRegion[] Regions, WorldAnnualFirm[] Firms,
    WorldAnnualProduct[] Products, WorldAnnualTechnology[] Technologies, WorldAnnualProject[] Projects,
    WorldAnnualContract[] Contracts, WorldAnnualEvent[] PendingEvents, WorldAnnualLoan[] Loans,
    WorldAnnualExternalAccount[] ExternalAccounts)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string RegistrationVersion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string RegistrationFingerprint { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorldAnnualServicePool[] ServicePools { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorldAnnualLanguage[] Languages { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorldAnnualLanguageStats LanguageStats { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnnualOperatingSystems OperatingSystems { get; init; }
}

public sealed record WorldAnnualServicePool(string RegionId, string EconomyId, long Count, long Staff, decimal Cash,
    int FirstYear, decimal Revenue);

public sealed record WorldAnnualYear(int Year, string Hash, WorldAnnualRegion[] Regions)
{
    public string ObservationHash { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorldAnnualQuarter[] Quarters { get; init; }
}
public sealed record WorldAnnualQuarter(int Quarter, WorldAnnualQuarterRegion[] Regions);
public sealed record WorldAnnualQuarterRegion(string RegionId, long HardwareSales, int GameReleases, long GameSales);

public sealed record WorldAnnualRegion(string RegionId, long Population, long OfflineComputerUsers, long ConnectedComputerUsers,
    long MobileOnlyUsers, long InstalledComputers, long HardwareSales, int GameReleases, long GameSales, int ActiveFirms,
    long InstitutionalComputers, long PopulationNetFlow, long LaborPool, long Employed, decimal IncomePerConsumer,
    decimal HouseholdSpending, decimal InstitutionalSpending, string MacroSource, string AdoptionMethod)
{
    [JsonIgnore] public long ComputerUsers => OfflineComputerUsers + ConnectedComputerUsers;
    [JsonIgnore] public long InternetUsers => ConnectedComputerUsers + MobileOnlyUsers;
}

public sealed record WorldAnnualFirm(string Id, string Name, string RegionId, DateOnly FoundedOn, DateOnly? ExitedOn,
    string Industry, decimal Cash, decimal RestrictedCash, decimal FixedAssets, decimal Receivables, decimal Payables,
    decimal Debt, decimal Equity, int Staff, decimal Reputation, decimal InventoryCost, decimal AccumulatedDepreciation,
    decimal PaidInCapital, decimal RetainedEarnings)
{
    [JsonIgnore] public bool Active => ExitedOn == null;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? BinaryNameId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string RegisteredEconomyId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string RegistrationSource { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string FoundingSource { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string FoundingParentId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal SubsidiaryInvestment { get; init; }
}

public sealed record WorldAnnualProduct(string Id, string CompanyId, WorldAnnualProductKind Kind, DateOnly ReleasedOn,
    string TechId, decimal UnitCost, decimal UnitPrice, WorldAnnualStock[] Stocks, string Name, DateOnly SupportEndsOn,
    string CompatibleProductId, long Produced, long Scrapped)
{
    public DateOnly? FirstDeliveredOn { get; init; }
    public DateOnly? FirstHouseholdDeliveryOn { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GameGenre? Genre { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GameTheme? Theme { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string ClassificationVersion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string InstructionSetId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string PreinstalledOsEvidenceTechId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string DevelopmentLanguageId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string DevelopmentEngineVersionId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnnualPlatformTarget PlatformTarget { get; init; }
}
public sealed record WorldAnnualStock(string RegionId, long OnHand, long Locked, long InTransit, long ActiveUnits,
    long RetiredUnits, long SoldToDate, long InstitutionalUnits, long InstitutionalRetired);
public sealed record WorldAnnualTechnology(string TechId, string CompanyId, DateOnly AcquiredOn, string EvidenceId,
    string[] Prerequisites, string Source, string Precision)
{
    public string SourceCompanyId { get; init; }
}
public sealed record WorldAnnualProject(string Id, string CompanyId, string TechId, decimal Progress, decimal Invested,
    int Staff, DateOnly NextMilestoneOn);
public sealed record WorldAnnualContract(string Id, string SellerId, string BuyerId, string ProductId, string RegionId,
    long Quantity, long Delivered, decimal Total, decimal Paid, DateOnly DeliverOn, DateOnly PayOn,
    string OriginRegionId, bool Institutional)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnnualPlatformTarget PreinstalledTarget { get; init; }
}
public sealed record WorldAnnualEvent(string Id, DateOnly DueOn, WorldAnnualEventKind Kind, string EntityId, string ContractId);
public sealed record WorldAnnualLoan(string Id, string CompanyId, string LenderId, decimal Principal, decimal AnnualRate, DateOnly DueOn);
public sealed record WorldAnnualExternalAccount(string Id, decimal NetCash, decimal Payables);

// Input collections are immutable so a prepared request can be cancelled and retried on any worker.
internal sealed record WorldAnnualRequest(int StartYear, ulong WorldSeed, string RulesVersion, string DataFingerprint,
    string ModFingerprint, WorldAnnualInputs Inputs)
{
    internal WorldAnnualRegistration Registration { get; init; }
}
internal sealed record WorldAnnualInputs(ImmutableArray<WorldAnnualEnvironment> Environments,
    ImmutableArray<WorldAnnualRoute> Routes, ImmutableArray<WorldAnnualTechRule> Technology,
    ImmutableArray<WorldAnnualBaselineTechnology> BaselineTechnology, ImmutableArray<WorldAnnualShock> Shocks);
internal sealed record WorldAnnualEnvironment(int Year, string RegionId, long Population, decimal IncomePerConsumer,
    decimal StartupAccess, decimal InvestmentAccess, decimal InstitutionalCapacity, decimal LaborCost, decimal GridCapacity,
    decimal SeedCapital, long ClosingPopulation);
internal sealed record WorldAnnualRoute(int Year, string Origin, string Destination, WorldAnnualProductKind Kind,
    decimal Access, decimal LandedCost);
internal sealed record WorldAnnualTechRule(string Id, string Domain, ImmutableArray<string> Requirements, int Complexity)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int EarliestResearchYear { get; init; }
}
internal sealed record WorldAnnualBaselineTechnology(string Id, DateOnly Date, string Source, string Precision);
internal sealed record WorldAnnualShock(string Id, DateOnly Effective, DateOnly Until, string Channel, decimal Impulse,
    ImmutableArray<decimal> Exposures, string Source);
