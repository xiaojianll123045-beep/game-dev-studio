using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public enum FixF02ReviewStatus { Required, Pending, Approved, Rejected, Delisted }
public enum FixF02ReviewDecision { Approve, Return, Delist }
public enum FixF02Medium { Physical, Digital }
public enum FixF02Age { Everyone = 0, Teen = 12, Mature = 16, Adult = 18 }

public sealed record FixF02Contract(int From, long Annual, long Listing, long Certification, long Resubmission,
    int Months, int MaxDefects, int MaxAge);
public sealed record FixF02Rating(int From, int QuestionnaireFrom, long Physical, long Digital, int Months, int MaxAge);

internal sealed class FixF02ReleaseRules
{
    public Dictionary<string, FixF02Contract[]> Contracts { get; init; } = new();
    public Dictionary<string, FixF02Rating> Ratings { get; init; } = new();
    public int PermitFrom { get; init; }
    public long PermitPreparation { get; init; }
    public int PermitMonths { get; init; }
    public double MainlandShareOfEA { get; init; }
    public int MainlandMaxAge { get; init; }
    public long RemediationPerDefect { get; init; }
    public int RemediationMonths { get; init; }
    public double TeenReach { get; init; }
    public double MatureReach { get; init; }
    public double AdultReach { get; init; }
    public int RivalExpansionReserve { get; init; }
    public int RivalExpansionMinReleases { get; init; }
    public int StoreQueuePerMonth { get; init; }
    public int StoreRecoveryCopies { get; init; }
    public int B02StoreInvitationMonths { get; init; } = 3;
    public double B02StoreApplicationReserve { get; init; } = 4;
    public double B02StoreIncrementalShare { get; init; } = .25;

    internal static FixF02ReleaseRules Load(string json) => JsonSerializer.Deserialize<FixF02ReleaseRules>(json)
        ?? throw new JsonException("Missing publication rules");

    internal FixF02Contract Contract(string route, int year) => Contracts.TryGetValue(route, out var eras)
        ? eras.LastOrDefault(rule => rule.From <= year) : null;

    internal FixF02Rating Rating(string region, int year)
    {
        var rule = Ratings.GetValueOrDefault(region ?? "") ??
            Ratings.GetValueOrDefault(EconomicRegionCatalog.LegacyId(region) ?? "");
        return rule != null && rule.From <= year ? rule : null;
    }

    internal double Audience(FixF02Age age) => age switch {
        FixF02Age.Teen => TeenReach, FixF02Age.Mature => MatureReach, FixF02Age.Adult => AdultReach, _ => 1
    };
}

public sealed record FixF02ReviewQuote(string Owner, string Work, string Build, string Route, string Recipient,
    FixF02ReviewStatus Status, int Attempt, int DueMonth, long Annual, long Listing, long Review,
    long Rework, int Defects, FixF02Age Age, string FindingKey, string BlockKey, int RecoveryCopies = 0, bool ListingWaived = false)
{
    public long Total => Annual + Listing + Review + Rework;
    public PlatformSdkTarget B02ProgramTarget { get; init; }
}

public sealed record FixF02ReviewReceipt(FixF02ReviewQuote Quote, FixF02ReviewStatus Outcome)
{
    internal FixF02ReviewStatus At(int month) => Outcome == FixF02ReviewStatus.Delisted ? Outcome
        : month < Quote.DueMonth ? FixF02ReviewStatus.Pending : Outcome;
}

public sealed record FixF02Enrollment(string Owner, string Route, string Recipient, int ExpiresMonth, bool AutoRenew = true)
{
    public PlatformSdkTarget B02ProgramTarget { get; init; }
}

public sealed record FixF02ListingRecovery(string Owner, string Work, string Store, long Fee, int CopiesRequired,
    double Copies = 0, int? RefundedMonth = null);

public sealed partial class FixF02PublicationState
{
    public Dictionary<string, FixF02ReviewReceipt> Reviews { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, FixF02Enrollment> Accounts { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, FixF02GamePlan> Games { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, FixF02StorePolicy> Stores { get; set; } = new(StringComparer.Ordinal);
    public int LastClose { get; set; } = -1;
    public HashSet<string> Listings { get; set; } = new(StringComparer.Ordinal);
    public List<FixF02ReviewReceipt> History { get; set; } = new();
    public Dictionary<string, FixF02ListingRecovery> Recoveries { get; set; } = new(StringComparer.Ordinal);

    private static string Key(params string[] parts) => string.Concat(parts.Select(s => $"{s?.Length ?? 0}:{s}"));
    internal FixF02ReviewReceipt Receipt(string owner, string build, string route) => Reviews.GetValueOrDefault(Key(owner, build, route));
    internal FixF02Enrollment Account(string owner, string route) => Accounts.GetValueOrDefault(Key(owner, route));
    internal bool Enrolled(string owner, string route, int month) => Account(owner, route) is { } a && a.ExpiresMonth > month;
    internal bool Listed(string owner, string work, string route) => Listings.Contains(Key(owner, work, route));
    internal void UpdateRecovery(FixF02ListingRecovery recovery) =>
        Recoveries[Key(recovery.Owner, recovery.Work, recovery.Store)] = recovery;
    internal FixF02ListingRecovery Recovery(string owner, string work, string store) => Recoveries.GetValueOrDefault(Key(owner, work, store));
    internal void Enroll(FixF02Enrollment account) => Accounts[Key(account.Owner, account.Route)] = account;

    internal FixF02ReviewQuote Quote(string owner, string work, string build, string route, string recipient,
        int month, long cash, FixF02Contract contract, int defects, FixF02Age age, bool remediation,
        FixF02ReleaseRules rules, int earliest = 0, bool delisted = false)
    {
        var old = Receipt(owner, build, route);
        var status = old?.At(month) ?? FixF02ReviewStatus.Required;
        if ((status is FixF02ReviewStatus.Pending or FixF02ReviewStatus.Approved) || status == FixF02ReviewStatus.Delisted && !delisted)
            return old.Quote with { Status = status, Annual = 0, Listing = 0, Review = 0, Rework = 0,
                BlockKey = status == FixF02ReviewStatus.Approved ? null : FixF02Text.Key(status == FixF02ReviewStatus.Delisted ? "delisted" : "pending") };

        int attempt = (old?.Quote.Attempt ?? 0) + 1;
        if ((int)age > contract.MaxAge)
            return new(owner, work, build, route, recipient, FixF02ReviewStatus.Rejected, attempt, month,
                0, 0, 0, 0, defects, age, FixF02Text.Key("content"), FixF02Text.Key("content"));
        long annual = Enrolled(owner, route, month) ? 0 : contract.Annual;
        long listing = Listed(owner, work, route) ? 0 : contract.Listing;
        long review = attempt == 1 ? contract.Certification : contract.Resubmission;
        int fixedDefects = remediation ? Math.Max(0, defects - contract.MaxDefects) : 0;
        long rework = fixedDefects * rules.RemediationPerDefect;
        string finding = defects - fixedDefects > contract.MaxDefects ? FixF02Text.Key("defects") : null;
        int due = Math.Max(earliest, month + contract.Months + (fixedDefects > 0 ? rules.RemediationMonths : 0));
        return new(owner, work, build, route, recipient, status, attempt, due, annual, listing, review, rework, defects - fixedDefects,
            age, finding, cash < annual + listing + review + rework ? FixF02Text.Key("cash") : null);
    }

    private bool submitting;

    internal bool Submit(FixF02ReviewQuote quote, int month, Func<long, bool> pay)
    {
        if (submitting || quote.BlockKey != null || quote.Status == FixF02ReviewStatus.Approved) return false;
        var old = Receipt(quote.Owner, quote.Build, quote.Route);
        if (quote.Attempt != (old?.Quote.Attempt ?? 0) + 1 || old?.At(month) is FixF02ReviewStatus.Pending or FixF02ReviewStatus.Approved)
            return false;
        submitting = true;
        try
        {
            if (quote.Total > 0 && !pay(quote.Total)) return false;
        }
        finally { submitting = false; }
        var updated = new FixF02ReviewReceipt(quote, quote.FindingKey == null ? FixF02ReviewStatus.Approved : FixF02ReviewStatus.Rejected);
        Reviews[Key(quote.Owner, quote.Build, quote.Route)] = updated;
        History.Add(updated);
        if (B02AccountRoute(quote.Route) && !Enrolled(quote.Owner, quote.Route, month))
            Enroll(new(quote.Owner, quote.Route, quote.Recipient, month + 12,
            Account(quote.Owner, quote.Route)?.AutoRenew ?? true) { B02ProgramTarget = quote.B02ProgramTarget });
        Listings.Add(Key(quote.Owner, quote.Work, quote.Route));
        return true;
    }

    internal bool Decide(string owner, string build, string route, string recipient, int month, FixF02ReviewDecision decision)
    {
        var receipt = Receipt(owner, build, route);
        if (receipt == null || receipt.Quote.Recipient != recipient) return false;
        var status = receipt.At(month);
        if (decision == FixF02ReviewDecision.Delist ? status != FixF02ReviewStatus.Approved : status != FixF02ReviewStatus.Pending) return false;
        var outcome = decision switch {
            FixF02ReviewDecision.Approve => FixF02ReviewStatus.Approved,
            FixF02ReviewDecision.Return => FixF02ReviewStatus.Rejected,
            _ => FixF02ReviewStatus.Delisted
        };
        var updated = new FixF02ReviewReceipt(receipt.Quote with {
            DueMonth = month, FindingKey = decision == FixF02ReviewDecision.Return ? FixF02Text.Key("returned") : receipt.Quote.FindingKey
        }, outcome);
        Reviews[Key(owner, build, route)] = updated;
        History.Add(updated);
        return true;
    }
}

public sealed record FixF02GamePlan(bool Automatic = true, bool DirectPc = false, FixF02Age? DeclaredAge = null,
    FixF02Medium? PcMedium = null, bool DeferDomestic = false, int DomesticResumeMonth = 0, bool Published = false, int PublishedYear = 0);

public sealed record FixF02StorePolicy(long Annual, long Listing, long Certification, long Resubmission,
    int Months, int MaxDefects, FixF02Age MaximumAge, int ReviewsPerMonth, int RecoveryCopies = 0, int WaiveListingUpToEmployees = 0)
{
    internal FixF02Contract Contract => new(0, Annual, Listing, Certification, Resubmission, Months, MaxDefects, (int)MaximumAge);
}

internal static class FixF02Text
{
    internal static string Key(string name) => "fix.f02." + name;
    internal static string Localize(string key) => key == null ? null : Loc.Tr(key);
}
