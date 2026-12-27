using System;
using System.Collections.Generic;

public enum DmExposureSource
{
    Following, Preference, Advertisement, Media, Social, Exhibition, PhysicalShelf,
    PlatformStore, PlatformChart, PlatformRecommendation, Exploration
}

public enum DmExposureProductKind { Content, Software, OperatingSystem, Hardware, Expansion, Renewal, Service }
public enum DmExposureActionKind { Purchase, Bundle, Use, OtherActivity, Wait, Save, NoConsumption }

[Flags]
public enum DmExposureBlock
{
    None = 0, NotForSale = 1, Channel = 2, Incompatible = 4, Stock = 8,
    Wallet = 16, Time = 32, AlreadyOwned = 64, Prerequisite = 128, Unavailable = 256
}

// ScopeId identifies the granted legal range, even when delivery for one range is offered on several platforms.
// Per-seat quantities are evaluated against a single precise consumer tier at a time.
public readonly record struct DmExposureTarget(string ScopeId, string SeatId);

public sealed record DmExposureOffer(string OfferId, string ProductId, string LicenseScopeId, string CategoryId,
    long PriceMinor, DmExposureProductKind Kind = DmExposureProductKind.Content)
{
    public string PlatformId { get; init; }
    public string SystemId { get; init; }
    public string HardwareId { get; init; }
    public int SystemMajor { get; init; }
    public string SeriesId { get; init; }
    // Alternative works targeting the same audience can share this key across different series.
    public string AudienceOverlapId { get; init; }
    public int UseMinutes { get; init; }
    public double ExpectedValue { get; init; } = 0.5;
    public double TrustMultiplier { get; init; } = 1;
    public double ReachAppeal { get; init; } = 0.75;
    public bool OnSale { get; init; } = true;
    // Expansion, renewal, upgrade and physical purchase requirements are also checked by liveCheck.
    public bool BlocksDuplicate { get; init; } = true;
}

// One row can enter its normal pool and, optionally, the exploration pool in the same view only.
// Listing availability and coverage describe public evidence, independently of transactional legality.
public sealed record DmExposureListing(DmExposureOffer Offer, string EconomyId, DmExposureSource Source, string ViewPlatformId = null)
{
    public string MatchKey { get; init; }
    public int VisibleFromMonth { get; init; }
    public int VisibleThroughMonth { get; init; } = int.MaxValue;
    public bool LegalToExpose { get; init; } = true;
    public double Coverage { get; init; } = 1;
    public double Priority { get; init; } = 1;
    public bool Explore { get; init; } = true;
}

public sealed record DmExposureBuyer(string StableId, string EconomyId, long Count, long WalletMinor, int Minutes)
{
    public long HardwareSavingsMinor { get; init; }
    public string SeatId { get; init; } = "primary";
    public IReadOnlyList<string> AccessiblePlatforms { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> FollowKeys { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> PreferenceKeys { get; init; } = Array.Empty<string>();
    public Func<DmExposureTarget, bool> Owns { get; init; }
    // True only for an eligible due term at this seat. Permanent rights never qualify.
    public Func<DmExposureTarget, bool> CanRenew { get; init; }
    public Func<string, bool> KnowsProduct { get; init; }
    public Func<string, bool> HasUsableDevice { get; init; }
    public Func<DmExposureOffer, bool> HasCompatibleDevice { get; init; }
    public Func<DmExposureOffer, double> Fit { get; init; }
    public Func<DmExposureOffer, double> Fatigue { get; init; }
    public Func<DmExposureOffer, double> DeviceNeed { get; init; }
    public double Attention { get; init; } = 1;
}

// Block flags carry the current blockers. An eligible quote is still subject to atomic settlement.
public readonly record struct DmExposureEligibility(DmExposureBlock Block)
{
    public bool Eligible => Block == DmExposureBlock.None;
    public static DmExposureEligibility Allowed => new(DmExposureBlock.None);
}

// Caller supplies a bounded recent-use index and other activities. Their costs share this round's wallet and time.
public sealed record DmExposureAlternative(string Id, DmExposureActionKind Kind, double Weight,
    int Minutes = 0, long PriceMinor = 0, DmExposureOffer OwnedOffer = null);

public sealed record DmExposureOrderOption(DmExposureOffer Offer, DmExposureOffer IncludedOffer = null)
{
    public long PriceMinor => checked(Offer.PriceMinor + (IncludedOffer?.PriceMinor ?? 0));
    public int Minutes => checked(Offer.UseMinutes + (IncludedOffer?.UseMinutes ?? 0));
}

public sealed record DmExposureAction(string Id, DmExposureActionKind Kind, long Count, double Probability,
    DmExposureTarget? Target, IReadOnlyList<DmExposureOrderOption> Options, DmExposureAlternative Alternative)
{
    // Frozen quote key for the hardware this Save branch actually reached, if any.
    public string SaveTargetOfferId { get; init; }
}

// Denominator is precise-tier members who could enter this round. Selection is intent, which settlement resolves.
public sealed record DmExposureObservation(DmExposureTarget Target, string ProductId, long Denominator, long Reached,
    long Aware, long Considered, long Eligible, long Selected, DmExposureBlock Block, bool PublicReach, long BundleSelected);

public sealed record DmExposureResult(IReadOnlyList<DmExposureAction> Actions, IReadOnlyList<DmExposureObservation> Observations,
    IReadOnlyDictionary<string, double> DeviceMotivation);

public sealed record DmExposureSettings
{
    public int PoolCapacity { get; init; } = 36;
    public int RoundLimit { get; init; } = 3;
    public int AttentionSlots { get; init; } = 15;
    public int MaxAccessiblePlatforms { get; init; } = 8;
    public int MaxMatchKeys { get; init; } = 4;
    public int MaxExtraPulls { get; init; } = 15;
    public int QuoteAlternatives { get; init; } = 2;
    public int MaxOtherActions { get; init; } = 8;
    public int MaxBundles { get; init; } = 3;
    public double DeviceInterestDecay { get; init; } = 0.55;
    public double DeviceInterestCap { get; init; } = 1;
    public double DefaultNoConsumptionWeight { get; init; } = 0.35;
    public double DefaultWaitWeight { get; init; } = 0.25;
    public double DefaultSaveWeight { get; init; } = 0.12;
}
