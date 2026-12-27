using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

public sealed record DmSavingsRun(string LayerId, string ParentId, string RootId, List<DmCountryHouseholdSpan> Households)
{
    [JsonIgnore] public long Count
    {
        get
        {
            ArgumentNullException.ThrowIfNull(Households);
            if (Households.Count == 1) return Households[0].Count;
            long total = 0;
            foreach (var span in Households) total = checked(total + span.Count);
            return total;
        }
    }
}

// Exact support point of the joint balance distribution. A run stores only identity and multiplicity.
public sealed record DmSavingsCell(long WalletMinor, long LockedMinor, long SavingsMinor, long PendingMinor,
    long DeferredRefundMinor, long SavingRoomMinor, DmUnitCashWallet? CashByUse, List<DmSavingsRun> Runs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DmUnitCashWallet? OrdinaryRefundCarry = null);

// Economy, currency, class, purpose, contact tier, and hard policy are supplied by the owning group.
public sealed record DmSavingsBucket(DmSavingsProfile Profile, List<DmSavingsCell> Cells);

public sealed class DmSavingsProfile
{
    public int TimeMinutes { get; init; }
    public int Attention { get; init; }
    public int SavingIntentMonth { get; init; } = -1;
    public string SavingTargetId { get; init; }
    public bool DevicesComplete { get; init; } = true;
    public bool RightsComplete { get; init; } = true;
    public Dictionary<string, DmCohortDevice> Devices { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmCohortEntitlement> Entitlements { get; init; } = new(StringComparer.Ordinal);
    public List<string> UnverifiedLicenseIds { get; init; } = new();
    public Dictionary<string, DmCohortCategoryMemory> Categories { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmCohortProductMemory> Products { get; init; } = new(StringComparer.Ordinal);
    public List<DmCohortMemorySummary> MemorySummaries { get; init; } = new();
    public Dictionary<string, long> History { get; init; } = new(StringComparer.Ordinal);
    public List<DmCohortHistoryCluster> HistoryClusters { get; init; } = new();
}

// Derived data only. The open high boundary can be one more than Int64.MaxValue.
public sealed record DmSavingsBand(long LowerMinor, Int128 UpperExclusiveMinor, long Households, Int128 SavingsMinor);
