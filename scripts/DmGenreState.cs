using System;
using System.Collections.Generic;

// Save data owned by the world. Exact consumer eligibility and orders remain in their own ledgers.
public sealed class DmGenreState
{
    public DmGenreRules Rules { get; set; } = new();
    public int? FrozenMonth { get; set; }
    public int? ClosedMonth { get; set; }
    public Dictionary<string, DmGenreMemory> Memory { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmGenreAudience> FrozenAudiences { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmGenreDemand> Frozen { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<DmGenreMonth>> History { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<int, List<DmGenrePropagation>> Pending { get; set; } = new();
    public SortedDictionary<int, List<DmGenreContact>> Contacts { get; set; } = new();
    public DmGenreArrivalArchive Arrivals { get; set; } = new();
}

public sealed record DmGenreRules(double RestRetention = .78, double AwarenessRetention = .995,
    double AffinityRetention = .992, double InterestRetention = .82, double FamiliarityToInterest = .18,
    double MonthlySpilloverCap = .35, int HistoryMonths = 120, int InactiveMonths = 60,
    int MinimumTrendPeople = 100, int MaxRoutesPerEconomy = 32, int MaxPropagationSourcesPerGenre = 8);

public enum DmGenreContactKind { Announcement, Media, Viewing, Demo, Loan, Recommendation, Nostalgia, NewPlatform }
public enum DmGenreTrend { Insufficient, Unformed, Emerging, Expanding, Saturated, Declining, Dormant, Reviving, Steady }
public enum DmGenreBarrier { None, SupplyUnknown, NoLegalSupply, Incompatible, Unaffordable, Unavailable }

// Cohort ID is the stable audience slice, not a transient transaction branch.
public sealed record DmGenreAudience(string EconomyId, string CohortId, long People,
    double BudgetPressure = 0, double Alternatives = 0);
public sealed record DmGenreContact(string EventId, string SourceId, string EconomyId, string CohortId,
    string GenreId, DmGenreContactKind Kind, double Reach, double Appeal, string ProductId = null);
// SourceId identifies the underlying evidence, so repeated outlets carrying it do not compound reach.
public sealed record DmGenreExperience(string ExperienceId, string EconomyId, string CohortId,
    string GenreId, long Players, double HoursPerPlayer, double Satisfaction, string ProductId = null);
// Scope covers the whole stable cohort. Where eligibility is mixed, omit it and resolve on the exact buyer.
public sealed record DmGenreSupply(string EconomyId, string CohortId, string GenreId,
    int LegalOffers, bool? Compatible = null, bool? Affordable = null, bool? Available = null);
public sealed record DmGenreTrade(string ReceiptId, string EconomyId, string GenreId, long Delivered, long Refunded = 0);
public sealed record DmGenreRoute(string RouteId, string OriginEconomyId, string DestinationEconomyId,
    string DestinationCohortId, string ChannelId, int DelayMonths, double AudienceOverlap,
    double Language, double Transport, double Media, double Social, double DeviceAccess);
public sealed record DmGenrePropagation(string EventId, string SourceId, int OriginMonth, int ArrivalMonth,
    string OriginEconomyId, string OriginCohortId, string DestinationEconomyId, string DestinationCohortId,
    string ChannelId, string GenreId, string ProductId, double AudienceOverlap, double Reach, double Appeal,
    string OriginEventId = null);

public sealed record DmGenreMemory(string EconomyId, string CohortId, string GenreId, int LastActiveMonth, int UpdatedMonth,
    double Awareness, double Affinity, double Fatigue, double Interest, double Recommendation, int WaitMonths,
    double PeakInterest = 0);
public sealed record DmGenreDemand(string EconomyId, string CohortId, string GenreId, long People,
    long Reached, long Aware, long Interested, long Seeking, long? Payable, long? Serviceable,
    double Awareness, double Affinity, double Fatigue, double Interest, double Recommendation,
    double Preference, double AttentionPerOffer, int WaitMonths, DmGenreBarrier Barrier);
public sealed record DmGenreMonth(string EconomyId, string GenreId, int Month, long CoveredPeople,
    long Reached, long Aware, long Interested, long Seeking, long? Payable, long? Serviceable,
    long? Delivered, long? Refunded, double Recommendation, double Fatigue, double AttentionPerOffer,
    double SmoothedInterest, DmGenreTrend Trend);
