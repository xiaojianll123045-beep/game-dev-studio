using System;
using System.Collections.Generic;
using System.Linq;

public enum DmBusinessOutcome { Funded, Accepted, ServicePaid, Closed, Refunded, RefundHeld }
public enum DmBusinessEnd { None, Expired, BuyerExit, BuyerDevicesLost, VendorUnavailable }

public sealed record DmBusinessMandate(string BuyerId, string Category, long CapCents, long SeatLimit,
    bool Renew = true, bool Enabled = true);

public sealed record DmBusinessQuote(string ProductId, string VendorId, string EconomyId, string Region,
    string SystemId, int SystemMajor, string Category, long Seats, long Sites, int ValidThroughMonth,
    int TermMonths, int DeploymentMonths, int SupportTier, double ServiceTarget, long PriceCents,
    string RequiredFormat, string Extension, bool Compliance, string Currency = "SIM", decimal BaseRate = 1m);

public sealed class DmBusinessLicense
{
    public string Id { get; set; }
    public string BuyerId { get; set; }
    public string PreviousId { get; set; }
    public DmBusinessQuote Quote { get; set; }
    public int SignedMonth { get; set; }
    public int StartMonth { get; set; }
    public int EndMonth { get; set; }
    public long SeatsActive { get; set; }
    public long EscrowCents { get; set; }
    public long PaidCents { get; set; }
    public long RefundedCents { get; set; }
    public long EstateClaimCents { get; set; }
    public int LastProcessedMonth { get; set; } = -1;
    public DmBusinessEnd End { get; set; }
}

public sealed class DmBusinessInstitution
{
    public int LastBudgetMonth { get; set; } = -1;
    public long BudgetCents { get; set; }
    public long AuthorizedCents { get; set; }
    public long ReservedCents { get; set; }
    public long ReturnedCents { get; set; }
}

public sealed record DmBusinessEntry(string Id, int Month, string BuyerId, string VendorId, string ProductId,
    string EconomyId, string Category, DmBusinessOutcome Outcome, long Seats, long Cents, string Cause);

public sealed class DmBusinessState
{
    public int OpenMonth { get; set; } = -1;
    public int ClosedMonth { get; set; } = -1;
    public Dictionary<string, DmBusinessMandate> PendingMandates { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmBusinessMandate> Mandates { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmBusinessInstitution> Institutions { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmBusinessInterview> Interviews { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<long, DmBusinessInterview> InterviewAuthorizations { get; set; } = new();
    public long InterviewAuthorizationSequence { get; set; }
    public Dictionary<string, DmBusinessLicense> Licenses { get; set; } = new(StringComparer.Ordinal);
    public List<DmBusinessEntry> Ledger { get; set; } = new();

    internal bool IsValid() => OpenMonth >= -1 && ClosedMonth >= -1 && OpenMonth >= ClosedMonth &&
        PendingMandates != null && Mandates != null && Institutions != null && Licenses != null && Ledger != null &&
        PendingMandates.Values.All(ValidMandate) && Mandates.Values.All(ValidMandate) &&
        InterviewAuthorizations != null && InterviewAuthorizationSequence >= 0 &&
        InterviewAuthorizations.All(pair => pair.Key > 0 && pair.Key <= InterviewAuthorizationSequence &&
            pair.Value?.Authorization == pair.Key && ValidInterview(pair.Value) && DmSurveySampling.Text(pair.Value.BuyerId) &&
            pair.Value.FromMonth is not < 0 &&
            (pair.Value.FromMonth == null || pair.Value.FromMonth <= pair.Value.ThroughMonth) && pair.Value.RevokedMonth is not < 0) &&
        Interviews != null && Interviews.All(pair => pair.Value != null && pair.Key == pair.Value.ContractId &&
            ValidInterview(pair.Value) && pair.Value.RevokedMonth == null &&
            (pair.Value.Authorization == null && pair.Value.FromMonth == null ||
             pair.Value.Authorization is long id && InterviewAuthorizations.GetValueOrDefault(id) == pair.Value)) &&
        Institutions.Values.All(row => row != null && row.LastBudgetMonth is >= -1 && row.LastBudgetMonth <= OpenMonth &&
            row.BudgetCents >= 0 && row.AuthorizedCents >= 0 && row.ReservedCents >= 0 && row.ReturnedCents >= 0 &&
            (decimal)row.AuthorizedCents + row.ReturnedCents == (decimal)row.BudgetCents + row.ReservedCents) &&
        Licenses.All(pair => pair.Key == pair.Value?.Id && ValidLicense(pair.Value)) &&
        Ledger.All(row => row != null && row.Month >= 0 && row.Month <= OpenMonth && row.Cents >= 0 && row.Seats >= 0);

    private static bool ValidInterview(DmBusinessInterview interview) =>
        !string.IsNullOrWhiteSpace(interview.ContractId) &&
        !string.IsNullOrWhiteSpace(interview.RecipientId) && interview.ThroughMonth >= 0 &&
        interview.Metric is "dm.survey.metric.service" or "dm.survey.metric.demand";

    internal static bool ValidMandate(DmBusinessMandate mandate) => mandate != null &&
        !string.IsNullOrWhiteSpace(mandate.BuyerId) && Enum.TryParse<SoftwareCategory>(mandate.Category, out var category) &&
        Enum.IsDefined(category) && category.ToString() == mandate.Category && mandate.CapCents >= 0 && mandate.SeatLimit >= 0;

    private static bool ValidLicense(DmBusinessLicense row) => row != null && !string.IsNullOrWhiteSpace(row.BuyerId) &&
        row.Quote is { Seats: > 0, PriceCents: > 0, TermMonths: > 0, DeploymentMonths: >= 0, SystemMajor: >= 0 } quote &&
        quote.PriceCents % 100 == 0 && quote.Currency == "SIM" && quote.BaseRate == 1m &&
        !string.IsNullOrEmpty(quote.ProductId) && !string.IsNullOrEmpty(quote.VendorId) &&
        !string.IsNullOrEmpty(quote.Region) && !string.IsNullOrEmpty(quote.EconomyId) && !string.IsNullOrEmpty(quote.SystemId) &&
        Enum.TryParse<SoftwareCategory>(quote.Category, out var category) && Enum.IsDefined(category) && category.ToString() == quote.Category &&
        Enum.IsDefined((SoftwareSupportTier)quote.SupportTier) && quote.ServiceTarget is > 0 and <= 1 &&
        row.SignedMonth >= 0 && quote.ValidThroughMonth >= row.SignedMonth && row.StartMonth - (long)row.SignedMonth == quote.DeploymentMonths &&
        row.EndMonth - (long)row.StartMonth == quote.TermMonths && row.LastProcessedMonth >= -1 &&
        Enum.IsDefined(row.End) && row.SeatsActive >= 0 && row.SeatsActive <= quote.Seats && row.EscrowCents >= 0 &&
        row.PaidCents >= 0 && row.RefundedCents >= 0 && row.EstateClaimCents >= 0 &&
        (decimal)row.EscrowCents + row.PaidCents + row.RefundedCents + row.EstateClaimCents == quote.PriceCents &&
        (row.End == DmBusinessEnd.None || row.EscrowCents == 0 && row.SeatsActive == 0);
}
