using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed class DmCohortState
{
    internal const int OpeningHouseholdsCurrentVersion = 1;
    public int LastOpenedMonth { get; set; } = -1;
    public int OpeningHouseholdsVersion { get; set; }
    public int OpeningDevicesAsOfMonth { get; set; } = -1;
    public Dictionary<string, DmCohortOpeningAllocation> OpeningAllocations { get; set; } = new(StringComparer.Ordinal);
    public List<DmCohortGroup> Groups { get; set; } = new();
    public Dictionary<string, DmCohortCapacityReport> Capacity { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<DmCohortDeviceCoverage>> OpeningDeviceCoverage { get; set; } = new(StringComparer.Ordinal);
}

// During market work Layers are authoritative. Between markets SavingsBuckets own the same households.
public sealed class DmCohortGroup
{
    public string Id { get; set; } = "";
    public string EconomyId { get; set; } = "";
    public string ClassId { get; set; } = "";
    public string PurposeId { get; set; } = "";
    public string ContactTierId { get; set; } = "";
    public string CurrencyId { get; set; } = "";
    // Stable policy/consumer stratum key, e.g. age, residency or payment restrictions.
    public string HardConstraintId { get; set; } = "";
    public List<DmCohortLayer> Layers { get; set; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DmSavingsBucket> SavingsBuckets { get; set; }
    public List<string> SourceGroupIds { get; set; } = new();
    [JsonIgnore] public long Count => SavingsBuckets == null ? Layers.Sum(layer => layer.Count) :
        SavingsBuckets.Sum(bucket => bucket.Cells.Sum(cell => cell.Runs.Sum(run => run.Count)));
}

// A materialized run has one exact unit ledger and one joint profile.
public sealed class DmCohortLayer
{
    public string Id { get; set; } = "";
    public string ParentId { get; set; } = "";
    public string RootId { get; set; } = "";
    public long Count { get; set; }
    public long WalletMinor { get; set; }
    public long LockedMinor { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DmUnitCashWallet? CashByUse { get; set; }
    // Ordinary refunds owed to this household at the next opening, outside its live wallet.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DmUnitCashWallet? OrdinaryRefundCarry { get; set; }
    public long HardwareSavingsMinor { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long HardwareSavingsPendingMinor { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long HardwareSavingsDeferredRefundMinor { get; set; }
    public List<DmCountryHouseholdSpan> HouseholdSpans { get; set; } = new();
    public long HardwareSavingRoomMinor { get; set; }
    public int HardwareSavingIntentMonth { get; set; } = -1;
    public string HardwareSavingTargetId { get; set; }
    public int TimeMinutes { get; set; }
    public int Attention { get; set; }
    private Dictionary<string, DmCohortDevice> _Devices;
    public Dictionary<string, DmCohortDevice> Devices { get => _Devices ??= new(StringComparer.Ordinal); set => _Devices = value ?? throw new System.Text.Json.JsonException("Null Devices"); }
    public bool DevicesComplete { get; set; } = true;
    private Dictionary<string, DmCohortEntitlement> _Entitlements;
    public Dictionary<string, DmCohortEntitlement> Entitlements { get => _Entitlements ??= new(StringComparer.Ordinal); set => _Entitlements = value ?? throw new System.Text.Json.JsonException("Null Entitlements"); }
    public bool RightsComplete { get; set; } = true;
    private HashSet<string> _UnverifiedLicenseIds;
    public HashSet<string> UnverifiedLicenseIds { get => _UnverifiedLicenseIds ??= new(StringComparer.Ordinal); set => _UnverifiedLicenseIds = value ?? throw new System.Text.Json.JsonException("Null UnverifiedLicenseIds"); }
    private Dictionary<string, DmCohortCategoryMemory> _Categories;
    public Dictionary<string, DmCohortCategoryMemory> Categories { get => _Categories ??= new(StringComparer.Ordinal); set => _Categories = value ?? throw new System.Text.Json.JsonException("Null Categories"); }
    private Dictionary<string, DmCohortProductMemory> _Products;
    public Dictionary<string, DmCohortProductMemory> Products { get => _Products ??= new(StringComparer.Ordinal); set => _Products = value ?? throw new System.Text.Json.JsonException("Null Products"); }
    private List<DmCohortMemorySummary> _MemorySummaries;
    public List<DmCohortMemorySummary> MemorySummaries { get => _MemorySummaries ??= new(); set => _MemorySummaries = value ?? throw new System.Text.Json.JsonException("Null MemorySummaries"); }
    private Dictionary<string, long> _History;
    public Dictionary<string, long> History { get => _History ??= new(StringComparer.Ordinal); set => _History = value ?? throw new System.Text.Json.JsonException("Null History"); }
    private List<DmCohortHistoryCluster> _HistoryClusters;
    public List<DmCohortHistoryCluster> HistoryClusters { get => _HistoryClusters ??= new(); set => _HistoryClusters = value ?? throw new System.Text.Json.JsonException("Null HistoryClusters"); }
    internal bool HasDevices => _Devices is { Count: > 0 };
    internal bool HasEntitlements => _Entitlements is { Count: > 0 };
    internal bool HasUnverifiedLicenseIds => _UnverifiedLicenseIds is { Count: > 0 };
    internal bool HasCategories => _Categories is { Count: > 0 };
    internal bool HasProducts => _Products is { Count: > 0 };
    internal bool HasMemorySummaries => _MemorySummaries is { Count: > 0 };
    internal bool HasHistory => _History is { Count: > 0 };
    internal bool HasHistoryClusters => _HistoryClusters is { Count: > 0 };
    [JsonIgnore] public long AvailableMinor => WalletMinor - LockedMinor;
    [JsonIgnore] public long HardwareAvailableMinor => checked(AvailableMinor + HardwareSavingsMinor);
}

public sealed record DmCohortDevice(string Id, string PlatformId, string SystemId = "", string HardwareId = "", int SystemMajor = 0)
{
    public string OpeningSourceId { get; init; }
    public int? OpeningPurchaseMonth { get; init; }
    public bool BallyBasicReady { get; init; }
}

// Opening installed-unit evidence. Rows can overlap at the household level.
public sealed record DmCohortDeviceCoverage(string PlatformId, string SystemId, string HardwareId, int SystemMajor, long Units,
    bool BallyBasicReady = false, string OpeningSourceId = null);
public sealed record DmCohortOpeningAllocation(long SourceUnits, long AssignedUnits);

// LicenseId is the exact catalog scope. A shared license can deliberately cover multiple platforms.
public sealed record DmCohortEntitlement(string Id, string LicenseId, string SeatId, string OrderId, int StartMonth,
    int? EndMonthExclusive = null, string BoundDeviceId = "", string BaseLicenseId = "", int? RevokedMonth = null)
{
    public int? InitialEndMonthExclusive { get; init; }
    public Dictionary<string, int> RenewalTerms { get; init; } = new(StringComparer.Ordinal);
}

public enum DmCohortEligibility { Unknown, No, Yes }
public enum DmCohortMemoryStage { Active, Cooling, LongTerm, Dormant }

public sealed record DmCohortCategoryMemory
{
    public double Exposure { get; set; }
    public double Liking { get; set; }
    public double Fatigue { get; set; }
    public double Seeking { get; set; }
    public double Recommendation { get; set; }
    public int WaitMonths { get; set; }
    public int LastMeaningfulMonth { get; set; }
    public int LastAgedMonth { get; set; } = -1;
    public DmCohortMemoryStage Stage { get; set; }
}

public sealed record DmCohortProductMemory
{
    public string CategoryId { get; set; } = "";
    public string SeriesId { get; set; } = "";
    public long UseMinutes { get; set; }
    public int LastUseMonth { get; set; } = -1;
    public double? Satisfaction { get; set; }
    public string ReviewId { get; set; } = "";
    public string SupportId { get; set; } = "";
    public int LastMeaningfulMonth { get; set; }
    public DmCohortMemoryStage Stage { get; set; }
}

public sealed record DmCohortMemorySummary(string CategoryId, string SeriesId, int LastMeaningfulMonth, double Recall);

// Sparse joint partition within one related SKU cluster. Empty ownership is implicit.
public sealed record DmCohortHistoryCluster(string Id, List<DmCohortHistoryBucket> Buckets);
public sealed record DmCohortHistoryBucket(string Id, long Count, List<string> SkuIds);

// Evidence is a verified/countable fact supplied by the caller, in priority order.
public enum DmCohortHistoryEvidenceKind { Related, ExactAssociation, ExplicitEligibility }
public sealed record DmCohortHistoryEvidence(long Count, DmCohortHistoryEvidenceKind Kind);
public sealed class DmCohortSplitEvidence
{
    public Dictionary<string, DmCohortHistoryEvidence> BySku { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, Dictionary<string, DmCohortHistoryEvidence>> ByCluster { get; init; } = new(StringComparer.Ordinal);
}

public sealed record DmCohortMemoryPolicy(int ActiveMonths = 6, int CoolingMonths = 24, int LongTermMonths = 60,
    double MonthlyFatigueRetention = 0.85, double MonthlyInterestRetention = 0.97, int FatigueMinutes = 240,
    int MaxSummaries = 24);

// Capacity is supplied per economy by the caller from population, resources and pressure tier.
public sealed record DmCohortCapacityPolicy(int GroupLimit, int WorkLimit, int ReservedBranches = 8,
    int SmallGroupLimit = 100, DmCohortMemoryPolicy Memory = null);

[Flags]
public enum DmCohortCapacityReason { None = 0, GroupLimit = 1, BranchReserve = 2, Batched = 4, OptionalDeferred = 8 }

public sealed record DmCohortCapacityReport(int Month, int GroupsBefore, int GroupsAfter, int ExactLayers,
    int PeakGroups, int PeakWork, long DeferredOptional, DmCohortCapacityReason Reason);

public sealed record DmCohortAction(long PriceMinor, int TimeMinutes,
    string RequiredPlatformId = "", string RequiredSystemId = "", string RequiredLicenseId = "",
    string SeatId = "", DmCohortEntitlement Grant = null, DmCohortDevice AddDevice = null, string RemoveDeviceId = "", int Attention = 0,
    bool UseHardwareSavings = false, DmUnitCashUse? CashUse = null);

// Unselected is the part reserved for other actions. Blocked keeps the original unit ledger.
public sealed record DmCohortFulfilment(DmCohortLayer Delivered, DmCohortLayer Blocked, DmCohortLayer Unselected,
    long Units, long TotalPaidMinor);

public sealed record DmCohortMonthlyResources(long IncomeMinor, int TimeMinutes, int Attention, long SavingsLimitMinor = long.MaxValue);

public sealed record DmCohortWorkBatch(DmCohortLayer[] Layers, bool AllowOptional);
