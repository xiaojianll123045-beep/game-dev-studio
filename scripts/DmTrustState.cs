using System;
using System.Collections.Generic;

public enum DmTrustSubjectKind { Company, Studio, Publisher, Series, Producer, Category, Work }
public enum DmTrustAxis { Q, V, T, S, A }

public sealed record DmTrustContext(string AudienceId, string EconomyId, string CategoryId, string UseId = "");
public sealed record DmTrustIdentity(DmTrustSubjectKind Kind, string Id, double Weight = 1);
public sealed record DmTrustAttribution(DmTrustSubjectKind Kind, string Id, DmTrustAxis Axis, double Weight = 1);

// SourceId identifies the underlying channel audience, so syndication of one source
// must use the same ID. Reach is the destination fraction after local route attenuation.
public sealed record DmTrustRoute(DmTrustContext Target, string Channel, string SourceId,
    int DelayMonths = 1, double Reach = 1);

public sealed record DmTrustPromise(string Id, double Target, double Delivered,
    bool Official = true, bool AudienceReached = true, bool Verified = true,
    double Materiality = 0, double VerificationCoverage = 0);

// Optional inputs are independent. Only actual use belongs in Quality, while
// a cancelled shipment can supply Service and spectators can supply Affinity.
public sealed record DmTrustEvidence
{
    public string Id { get; init; }
    public string WorkId { get; init; }
    public string SourceEconomyId { get; init; }
    public int ObservedMonth { get; init; }
    public double? Quality { get; init; }
    public double? Service { get; init; }
    public double? Affinity { get; init; }
    public DmTrustPromise Promise { get; init; }
    public double Weight { get; init; } = 1;
    public double Representativeness { get; init; } = 1;
    public IReadOnlyList<DmTrustAttribution> Attributions { get; init; } = Array.Empty<DmTrustAttribution>();
}

public sealed record DmTrustArrival(DmTrustEvidence Evidence, DmTrustRoute Route, int Month);
public sealed record DmTrustReach(int Month, double Fraction);
public sealed record DmTrustReleaseDate(string Id, string WorkId, string CompanyId, int DueMonth,
    int VisibleMonth, List<DmTrustRoute> Routes);
public sealed record DmTrustPublicDemo(string Id, string WorkId, string EconomyId, string CategoryId,
    int OpensMonth, double Handling, double Stability, int Bugs);
// Legacy service batches report a region and combined model variants. Preserve
// that exact scope until a receipt can identify the affected household slice.
public sealed record DmTrustRegionalService(string Id, string WorkId, string CompanyId, string RegionId,
    int SaleMonth, int CompletedMonth, long Serviced, long Affected, bool Recall);

public sealed class DmTrustObservation
{
    public DmTrustEvidence Evidence { get; set; }
    public List<DmTrustReach> Increments { get; set; } = new();
    public List<DmTrustArrival> Routes { get; set; } = new();
}

public sealed class DmTrustAudienceState
{
    public DmTrustContext Context { get; set; }
    public Dictionary<string, DmTrustObservation> Observations { get; set; } = new(StringComparer.Ordinal);
}

public sealed class DmTrustState
{
    public int LastFrozenMonth { get; set; } = -1;
    public SortedDictionary<int, List<DmTrustArrival>> Pending { get; set; } = new();
    // Idempotent admission of one complete evidence event (including its route batch).
    public HashSet<string> RegisteredEvidenceIds { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmTrustAudienceState> Audiences { get; set; } = new(StringComparer.Ordinal);
    public List<DmTrustSignal> PublicSignals { get; set; } = new();
    public Dictionary<string, DmTrustReleaseDate> ReleaseDates { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<int, List<DmTrustPublicDemo>> PublicDemos { get; set; } = new();
    public HashSet<string> PublishedDemoIds { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmTrustRegionalService> RegionalService { get; set; } = new(StringComparer.Ordinal);
    // Retain stage-2 signals through a save/resume at the same freeze point.
    public List<DmTrustSignal> FrozenSignals { get; set; } = new();
    public List<DmTrustReleaseDate> FrozenReleaseDates { get; set; } = new();
    public DmTrustRules FrozenRules { get; set; }
}

public enum DmTrustSignalKind { OfficialPromise, MediaExpectation, Preview, PublishedReview }

// These signals must be publicly knowable to this destination at VisibleMonth.
// SourceId identifies a common underlying claim/preview/review across media outlets.
public sealed record DmTrustSignal(string Id, DmTrustContext Context, string WorkId,
    DmTrustSignalKind Kind, int VisibleMonth, double Value, double Weight = 1,
    string SourceId = null, int? ValidThroughMonth = null, long ObservedCount = 0);

public sealed record DmTrustRules
{
    public double Prior { get; init; } = 0.5;
    public double PriorWeight { get; init; } = 0.15;
    public double AlphaPerWeight { get; init; } = 0.25;
    public double MonthlyAlphaLimit { get; init; } = 0.50;
    public double MonthlyQualityWeightPerWork { get; init; } = 0.8;
    public double WindowQualityWeightPerWork { get; init; } = 2.4;
    public double StabilityWeightPerWork { get; init; } = 1;
    public double StabilityScale { get; init; } = 0.50;
    public int MinComparableWorks { get; init; } = 3;
    public double MinWorkEvidenceWeight { get; init; } = 0.10;
    public double SufficientWeight { get; init; } = 1;
    public int BrandWindowMonths { get; init; } = 120;
    public int WorkWindowMonths { get; init; } = 18;
    public double BrandHalfLifeMonths { get; init; } = 48;
    public double WorkHalfLifeMonths { get; init; } = 6;
    public double PromiseTolerance { get; init; } = 0.05;
    public double BreachAcceleration { get; init; } = 2;
    public double RecoveryMateriality { get; init; } = 0.6;
    public double RecoveryCoverage { get; init; } = 0.75;
    public double RecoveryScore { get; init; } = 0.8;
    public double CategoryTransfer { get; init; } = 0.25;
    public double QualityInfluence { get; init; } = 1.2;
    public double StabilityInfluence { get; init; } = 0.20;
    public double PromiseInfluence { get; init; } = 0.25;
    public double ServiceInfluence { get; init; } = 0.35;
    public double AffinityInfluence { get; init; } = 0.30;
    public int SignalWindowMonths { get; init; } = 12;
}
