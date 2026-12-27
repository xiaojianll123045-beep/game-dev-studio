using System;
using System.Collections.Immutable;
using System.Text.Json.Serialization;

public enum DmHistoryKind
{
    Decision, PublicMilestone, Constraint, Fulfillment, Outcome, TurningPoint,
    Release, Inspiration, FirstContact, Adoption, Technology, Channel, WeakSignal
}

public enum DmHistoryClaim { Fact, SupportedImpact, Hypothesis }
public enum DmHistoryPrecision { Qualitative, Banded, Exact }
public enum DmHistoryReplayView { AtDecision, Retrospective }
public enum DmHistoryScope { Company, Project, Contract, Product }
public enum DmHistoryVisibility { Restricted, Public, Company, Grant }

public readonly record struct DmHistoryRef(string Id, int Version);

// Coverage is the scope of the actual observation, never a permission to infer finer slices.
public sealed record DmHistoryCoverage(string EconomyId = null, string RegionId = null,
    string PlatformId = null, string CategoryId = null, string AudienceId = null, string CatalogVersion = null);

public sealed record DmHistoryAccess(DmHistoryVisibility Visibility, string Key = null,
    DmHistoryPrecision Precision = DmHistoryPrecision.Qualitative, DmHistoryCoverage Coverage = null,
    string ViewerCompanyId = null)
{
    public static DmHistoryAccess Public { get; } = new(DmHistoryVisibility.Public);
}

// GrantAllowed is supplied by the current evidence authority on every read. The caller binds the
// company identity, never accepts it from an untrusted page query, and checks full coverage and precision.
internal sealed record DmHistoryReader(string CompanyId, int CurrentMonth,
    Func<string, DmHistoryAccess, bool> GrantAllowed = null);

// Scores are publication-safe bands (0–3). Use independent variants/events when publishing
// different precision or coverage, or leave a field out of the coarse publication entirely.
public sealed record DmHistorySignificance(int Reach = 0, int Resources = 0, int Decision = 0, int Evidence = 0)
{
    internal int Score => Reach + Resources + Decision + Evidence;
}

public sealed record DmHistoryEvent(string Id, DmHistoryKind Kind, int EventMonth,
    int VisibleMonth, int RecordedMonth, int CalendarYear, string Summary, DmHistoryAccess Access)
{
    public int Version { get; init; } = 1;
    public int? RecognizedMonth { get; init; }
    public string CompanyId { get; init; }
    public string ProjectId { get; init; }
    public string ContractId { get; init; }
    public string ProductId { get; init; }
    public string CauseId { get; init; }
    public string SnapshotId { get; init; }
    public string AuthorityId { get; init; }
    public DmHistoryClaim Claim { get; init; }
    public DmHistorySignificance Significance { get; init; } = new();
    public bool AnnualCandidate { get; init; }
    public DmHistoryRef? Corrects { get; init; }
    public ImmutableArray<DmHistoryRef> Evidence { get; init; } = [];
    // Reference requires a recorded creative/design source, never a similarity or an exposure guess.
    [JsonPropertyName("inspiration_source_ids")]
    public ImmutableArray<string> InspirationSourceIds { get; init; } = [];
    public decimal? ObservedCoverage { get; init; }
    public decimal? AdoptionThreshold { get; init; }
    public DmHistoryWeakSummary WeakSignal { get; init; }

    [JsonIgnore] public DmHistoryRef Reference => new(Id, Version);
}

// Producers compress weak observations with identical permissions, scope and provenance before close.
public sealed record DmHistoryWeakSummary(long Count, int FromMonth, int ToMonth, string Source);

// KnownEvents contains exact versions the deciding company was authorized to see. A later copy,
// correction or permission grant cannot enter this set. The seal intersects it with live access on read.
public sealed record DmHistorySnapshot(string Id, string CompanyId, int Month, string DecisionVersion)
{
    public int RecordedMonth { get; init; } = Month;
    public string ProjectId { get; init; }
    public string ContractId { get; init; }
    public ImmutableArray<DmHistoryRef> KnownEvents { get; init; } = [];
}

// Read models carry only the authorized publication, never ACL keys, hidden counts or raw positions.
internal sealed record DmHistoryNode(string Id, DmHistoryKind Kind, DmHistoryClaim Claim,
    int EventMonth, int VisibleMonth, int? RecognizedMonth, string Summary,
    DmHistoryPrecision Precision, DmHistoryCoverage Coverage, ImmutableArray<string> InspirationSourceIds,
    decimal? ObservedCoverage, decimal? AdoptionThreshold, DmHistoryWeakSummary WeakSignal,
    int Version, string AuthorityId);

internal sealed record DmHistoryEntry(DmHistoryNode Node, ImmutableArray<DmHistoryNode> Evidence);
internal sealed record DmHistoryGroup(DmHistoryEntry Primary, ImmutableArray<DmHistoryEntry> Related);
internal sealed record DmHistoryDecision(string Id, int Month, string DecisionVersion, string ProjectId, string ContractId);
internal sealed record DmHistoryReplay(string DecisionVersion, int DecisionMonth, ImmutableArray<DmHistoryGroup> Timeline);
internal sealed record DmHistoryYear(int Year, ImmutableArray<DmHistoryGroup> Milestones);
internal sealed record DmHistoryLineage(ImmutableArray<DmHistoryEntry> References, ImmutableArray<DmHistoryEntry> FirstContacts,
    ImmutableArray<DmHistoryEntry> Adoption, ImmutableArray<DmHistoryEntry> Releases);
