using System;
using System.Collections.Generic;

public sealed class DmRetailState
{
    public Dictionary<string, DmRetailReceipt> Receipts { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmRetailRefundEntry> Refunds { get; set; } = new(StringComparer.Ordinal);
}

public sealed record DmRetailReceipt(string Id, string ProductId, string CategoryId, int Month, long Units, long UnitMinor)
{
    public long RefundedMinor { get; set; }
    public string Source { get; init; }
    public long RevocableMinor { get; set; }
    public long RevokedUnits { get; set; }
    public bool Content { get; init; }
    public string VendorId { get; init; }
    public List<DmRetailAudience> Audiences { get; init; } = new();
    public int TermMonths { get; init; }
    public string HardwareId { get; init; }
    public string RenewalLicenseId { get; init; }
    public DmRetailUseProfile UseProfile { get; init; }
    public string Region { get; init; }
    public string RegionalPaymentId { get; init; }
    public DmUnitCashUse? CashUse { get; init; }
    public string QuoteFingerprint { get; init; }
    public List<DmRetailPayerSlice> Payers { get; init; } = new();
}

public sealed record DmRetailPayerSlice(string EconomyId, string CurrencyId, DmCountryHouseholdSpan Household,
    long OrdinaryMinorPerUnit, long SavingsMinorPerUnit);

public sealed record DmRetailUseProfile(string ProductId, string CategoryId, string LicenseId, string SeriesId, string VendorId,
    string StudioId, string PlatformId, string SystemId, int SystemMajor, string RequiredDeviceId, double ActualQuality);

public sealed record DmRetailAudience(string EconomyId, string ClassId, long Units);

internal sealed record DmRetailLegacyBuyer(ConsumerPurchaseKey Purchase, string GroupId, string LayerId, string DeviceId);

public sealed record DmRetailRefundEntry(string ReceiptId, long Minor, bool Revokes, int Month);

internal sealed record DmRetailOffer(string Region, string ProductId, string CategoryId, DmExposureProductKind Kind, long UnitMinor)
{
    internal string PlatformId { get; init; }
    internal string SystemId { get; init; }
    internal int SystemMajor { get; init; }
    internal string VendorId { get; init; }
    internal string StudioId { get; init; }
    internal string LicenseId { get; init; }
    internal string BaseLicenseId { get; init; }
    internal string DeviceId { get; init; }
    internal string RequiredDeviceId { get; init; }
    internal string InstalledSystemId { get; init; }
    internal int InstalledSystemMajor { get; init; }
    internal bool PlatformShelf { get; init; }
    internal bool PublicShelf { get; init; } = true;
    internal bool GenericGameRoute { get; init; }
    internal GameProject Game { get; init; }
    internal IndustryPlatformTarget GameTarget { get; init; }
    internal string GameVariant { get; init; }
    internal string SeriesId { get; init; }
    internal int TermMonths { get; init; }
    internal double? ActualQuality { get; init; }
    internal double? PublicReview { get; init; }
    internal double Coverage { get; init; } = .25;
    internal bool OnSale { get; init; } = true;
    internal bool HouseholdRetail { get; init; } = true;
    internal string License => LicenseId ?? ProductId;
    internal string Key => DmExposurePools.Key(Region, ProductId, PlatformId, SystemId, RequiredDeviceId,
        DmExposurePools.Number(SystemMajor), DmExposurePools.Number(UnitMinor), License, Kind.ToString());
}

internal sealed class DmRetailLayer(DmCohortGroup group, DmCohortLayer layer)
{
    internal DmCohortGroup Group { get; } = group;
    internal DmCohortLayer Layer { get; set; } = layer;
}

internal sealed class DmRetailIntent(DmRetailLayer buyer, DmRetailOffer offer, long count, int round)
{
    internal DmRetailLayer Buyer { get; } = buyer;
    internal DmRetailOffer Offer { get; } = offer;
    internal long Remaining { get; set; } = count;
    internal int Round { get; } = round;
}

internal sealed class DmRetailMonth
{
    internal DmExposurePools Pools { get; init; }
    internal Dictionary<string, DmRetailOffer> Offers { get; init; }
    internal HashSet<(string Region, string Product)> Managed { get; } = new();
    internal Dictionary<(string Region, string Product), List<DmRetailIntent>> Intents { get; } = new();
    internal Dictionary<(string Region, string Product), DmRetailHardwareCheckout> HardwareCheckouts { get; } = new();
    internal Dictionary<(string Region, string Platform, string System, string Hardware, int Major, bool? BallyBasicReady), long> LegacyDeviceUnits { get; } = new();
    internal HashSet<(string Economy, string Class, string Root, string Product)> ShelfSamples { get; } = new();
    internal HashSet<string> ClosedGames { get; } = new(StringComparer.Ordinal);
    internal Dictionary<(string Region, string Product), DmRetailOffer> PublicListings { get; } = new();
    internal List<DmGenreExperience> Experiences { get; } = new();
    internal List<DmGenreTrade> Trades { get; } = new();
    internal List<(DmTrustEvidence Evidence, DmTrustRoute Route)> Feedback { get; } = new();
    internal long RepresentativeSplits { get; set; }
    internal long RepresentativeInactiveLayers { get; set; }
    internal long RepresentativeDecisions { get; set; }
    internal bool Closed { get; set; }
#if DEBUG
    internal DmRetailDiagnostics Diagnostics { get; init; }
#endif
}
