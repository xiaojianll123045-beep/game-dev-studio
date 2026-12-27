using System;
using System.Collections.Generic;

public enum DmSurveyMethod { PublicFeedback, Convenience, Probability }
public enum DmSurveyConfidence { Unknown, Directional, Representative }
public enum DmSurveyPeriodStatus { Scheduled, Sampling, Analysis, Review, Delivered, Disputed, Accepted, Refunded, Cancelled }
public enum DmSurveyContractStatus { Requested, Quoted, Signed, Closed }
public enum DmSurveyDecision { Accept, Refund, Discount }

public sealed record DmSurveyScope(string Metric, string[] Economies, string Category = null,
    string Platform = null, string Audience = null);

public sealed record DmSurveyTerms(DmSurveyScope Scope, DmSurveyMethod Method, int ObserveFrom, int ObserveThrough,
    int StartMonth, int DeliveryMonth, int AcceptanceMonth, int DisputeEndMonth, int LastUsefulMonth,
    int TargetEffectiveSamples, double MaximumError, double MinimumCoverage, long Price, long Guarantee,
    long CancellationLimit = 0, string[] BuyerDepartments = null, string DecisionUse = null);

// Simulation input. Subject IDs are pseudonymous, stable across channels for the same measurement.
public sealed record DmSurveySample(string SubjectId, string SourceId, string ClusterId, string EconomyId,
    string Metric, int ObservedMonth, int VisibleMonth, bool Positive, DmSurveyMethod Method,
    string Frame, string Eligibility, double Weight = 1, double ClusterCorrelation = 0,
    string Category = null, string Platform = null, string Audience = null, string AuthorizedCompany = null,
    bool RepresentativeFrame = false, string Stratum = null, double PopulationWeight = 0,
    string GeographyVersion = null, bool MayPublish = false, string AuthorizedContract = null,
    long? InterviewAuthorization = null);

// Decision-side output. Access, observation month and precision are applied before serving this DTO.
public sealed record DmSurveyReportView(string Id, DmSurveyScope Scope, DmSurveyMethod Method,
    int ObserveFrom, int ObserveThrough, int PublishedMonth, DmSurveyConfidence Confidence,
    int? Respondents, double? EffectiveSamples, double? PositiveWeight, double? TotalWeight,
    double? Estimate, double? Lower, double? Upper, double? SamplingError, double Coverage,
    string[] CoveredEconomies, string[] MissingEconomies, string[] Sources, string[] Frames,
    string[] Eligibility, string[] GeographyVersions, string Weighting, string Finding,
    bool Historical, bool RespondentsOnly, bool Public)
{
    public DmSurveyFrameAudit FrameAudit { get; init; }
}

public sealed record DmSurveyFrameAudit(long TargetPeople, long ContactablePeople, int Strata, int DrawnStrata,
    int Invited, int Refused, int UnknownDevice, int Verified, bool CanRepresentTarget);
public sealed record DmSurveyDeviceChannel(string EconomyId, int ValidThroughMonth, double ContactCoverage, double ConsentRate);

public sealed record DmSurveyOfferView(string Id, string Supplier, DmSurveyReportView Preview, long Price, bool Resellable);
public sealed record DmSurveyServiceView(string Supplier, bool Specialist, string[] Economies,
    DmSurveyMethod[] Methods, DmSurveyWork Available, int SuccessfulPeriods, int FailedPeriods);
public sealed record DmSurveyPeriodView(int Index, int Version, DmSurveyTerms Terms, DmSurveyPeriodStatus Status,
    DmSurveyWork Completed, DmSurveyWork Required, long Escrow, long Guarantee, long DirectCost,
    string ReportId, string Reason, DmSurveyWarning Warning, DmSurveyAmendmentView Amendment);
public sealed record DmSurveyContractView(string Id, string Buyer, string Supplier, int QuoteVersion,
    DmSurveyContractStatus Status, DmSurveyPeriodView[] Periods, bool BuyerConfirmed, bool SupplierConfirmed, bool AutoRenew);

public readonly record struct DmSurveyWork(int Sampling, int Analysis, int Review)
{
    internal bool Valid => Sampling >= 0 && Analysis >= 0 && Review >= 0;
    internal bool Covers(DmSurveyWork other) => Sampling >= other.Sampling && Analysis >= other.Analysis && Review >= other.Review;
    internal DmSurveyWork Remaining(DmSurveyWork completed) => new(Math.Max(0, Sampling - completed.Sampling),
        Math.Max(0, Analysis - completed.Analysis), Math.Max(0, Review - completed.Review));
    internal static DmSurveyWork Min(DmSurveyWork a, DmSurveyWork b) => new(Math.Min(a.Sampling, b.Sampling),
        Math.Min(a.Analysis, b.Analysis), Math.Min(a.Review, b.Review));
    public static DmSurveyWork operator +(DmSurveyWork a, DmSurveyWork b) => new(checked(a.Sampling + b.Sampling),
        checked(a.Analysis + b.Analysis), checked(a.Review + b.Review));
}

public sealed record DmSurveyWarning(int EarliestDelivery, double EffectiveSamples, double Coverage,
    DmSurveyWork RemainingWork, long CashShortfall, string[] Risks);

public sealed record DmSurveyAmendmentAuthority(string Id, int ContractPeriod, int OldVersion, int ValidThroughMonth,
    long MinimumPrice, long MaximumPrice, long MaximumGuarantee, int LastDeliveryMonth,
    double MaximumError, double MinimumCoverage, bool AllowNarrowerScope, int MinimumEffectiveSamples = 0);
public sealed record DmSurveyAmendmentView(string Id, int OldVersion, int NewVersion, int ExpiresMonth,
    DmSurveyTerms[] Candidates, int? BuyerCandidate, int? SupplierCandidate, string Result);

public sealed record DmSurveyDepartmentPlan(DmSurveyWork MonthlyHours, DmSurveyWork InternalHours,
    string[] Economies, DmSurveyMethod[] Methods, bool SellsServices, bool Specialist,
    long MonthlyCost, long CostPerSample, double SurveySkill = 1, double AnalysisSkill = 1,
    double ReviewSkill = 1, DmSurveyTerms MonthlyBrief = null, double Buffer = 0,
    string[] StaffIds = null, double Attendance = 1, bool AutoManage = false);

public sealed record DmSurveyPrice(long Setup, long Coverage, long Sampling, long Rush, long Rights, long ExpectedCost)
{
    public long Total => checked(Setup + Coverage + Sampling + Rush + Rights);
}

public sealed record DmSurveyLedgerEntry(string Id, string ContractId, int Period, int Version, int Month,
    string Buyer, string Supplier, long BuyerCash, long SupplierCash, long BuyerEscrow, long SupplierEscrow,
    long ExternalCosts, long AcceptedPrice, long Penalty, string Reason);
