using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal enum SoftwareChannelChoice { Automatic, Boxed, Store, Direct }
internal enum SoftwareChannelKind { Boxed, Store, Direct, Advertising, Hosted }

internal sealed record SoftwareChannel(SoftwareChannelKind Kind, string Recipient, string ExternalVendor,
    double Rate, double RenewalRate, double Share, int Term, int LaunchCost, double ReachMultiplier = 1, bool VersionStore = false)
{
    public string B03SystemId { get; init; }
    public int? B03Platform { get; init; }
}

internal sealed record SoftwareChannelPosting(int Month, SoftwareChannelKind Kind, string Recipient, string ExternalVendor,
    long Gross, long ChannelFee, long PublisherFee, int DueMonth, double Rate, double RenewalRate, long Units = 0, long DeliveryCost = 0, bool VersionStore = false);

internal sealed record SoftwareDealTerms(SoftwareDeal Deal, string Partner, string PartnerName, string Region,
    long Advance, double Fee, double Reach, int Days, long RequiredUsers);

internal sealed class SoftwareDistributionContract
{
    public SoftwareDealTerms Terms { get; set; }
    public long QualifiedUsers { get; set; }
    public bool Closed { get; set; }
}

internal sealed record SoftwareComplianceProject(int ReadyMonth, int PaidThroughMonth);
internal sealed record SoftwareComplianceQuote(long Cost, int ReadyMonth, long Renewal, int PaidThroughMonth, string Block)
{
    internal bool Allowed => string.IsNullOrEmpty(Block);
}

internal sealed record SoftwareLaunchQuote(long Cost, SoftwareDealTerms Deal, IReadOnlyList<SoftwareChannel> Channels,
    string Block)
{
    internal bool Allowed => string.IsNullOrEmpty(Block);
    internal IReadOnlyList<FixF02ReviewQuote> B03Reviews { get; init; } = [];
    internal IEnumerable<FixF02ReviewQuote> B03Submissions => B03Reviews.Where(review =>
        (review.Status is FixF02ReviewStatus.Required or FixF02ReviewStatus.Rejected) && review.BlockKey == null);
    internal FixF02ReviewQuote Review => B03Reviews.FirstOrDefault(review => review.Status != FixF02ReviewStatus.Approved) ?? B03Reviews.FirstOrDefault();
    internal bool B03LegacyScheduled { get; init; }
    internal long Renewal { get; init; }
    internal bool NeedsSubmission => B03Reviews.Any(review => review.Status == FixF02ReviewStatus.Pending ||
        review.Status != FixF02ReviewStatus.Approved && review.DueMonth > ReviewMonth);
    internal int ReviewMonth { get; init; }
    internal long ReviewCost => NeedsSubmission ? B03Submissions.Sum(review => review.Total) : 0;
    internal long PublishCost => Cost + Renewal + (NeedsSubmission ? 0 : B03Reviews.Sum(review => review.Total));
    internal long Total => ReviewCost + PublishCost;
    internal long OperationCost => NeedsSubmission ? ReviewCost : PublishCost;
}

internal sealed record SoftwareDistributionBalance(double BoxRate, int BoxLaunch, int StoreLaunch, int DirectLaunch, int StoreSetup, double StoreSetupExpectedSpend,
    double StoreRate, double RenewalRate, double DirectRate, double AdRate, double StoreDiscovery, double BoxDiscovery, double DirectDiscovery, double BaseReach, double AiWorkingCapitalDiscount, double AiSponsorConfidence, double AiSubscriptionCycles, int DigitalTransitionYear,
    int DigitalTransitionYears, Dictionary<string, int> StoreYears, Dictionary<string, string> StoreVendors, Dictionary<string, int> BrowserYears, string[] BrowserLanguages, long SponsorAmount, long SponsorActivationCost, int SponsorRating,
    long SponsorUsers, int SponsorDays, decimal SponsorCashFraction, double JointRate, double JointReach, int JointDays,
    long GuaranteeAmount, double GuaranteeRate, double GuaranteeReach, int GuaranteeDays,
    long ComplianceSetup, int ComplianceMonths, long ComplianceMaintenance, int ComplianceAuditMonths,
    int ShelfMinimumBid, int ShelfMaximumBid, double ShelfReachBonus, double AiShelfBudgetShare,
    int HostedDownloadCost, double HostedDigitalShare);

internal static class FixF08SoftwareTerms
{
    private static readonly Lazy<SoftwareDistributionBalance> Data = new(() =>
        JsonSerializer.Deserialize<SoftwareDistributionBalance>(Godot.FileAccess.GetFileAsString("res://data/fix_f08_software.json"))
        ?? throw new JsonException("Missing software distribution balance"));
    internal static SoftwareDistributionBalance Balance => Data.Value;

    internal static bool Matches(int platform, MarketDeviceForm form, bool browser) => platform switch
    {
        0 => form == MarketDeviceForm.Computer,
        1 => form == MarketDeviceForm.Mobile,
        2 => browser && form is MarketDeviceForm.Computer or MarketDeviceForm.Mobile,
        3 => form is MarketDeviceForm.Console or MarketDeviceForm.Handheld,
        4 => form is MarketDeviceForm.Computer or MarketDeviceForm.Mobile or MarketDeviceForm.Console or MarketDeviceForm.Handheld,
        _ => false
    };

    internal static double BoxShare(int year, bool digital, int start, int duration) => !digital ? 1 :
        Math.Clamp((start + duration - year) / (double)duration, 0, 1);

    internal static double Discovery(SoftwareChannelKind kind) => kind switch
    {
        SoftwareChannelKind.Store => Balance.StoreDiscovery,
        SoftwareChannelKind.Boxed => Balance.BoxDiscovery,
        _ => Balance.DirectDiscovery
    };

    internal static int ContractDays(int age, int days, int window) => Math.Clamp(window - Math.Max(0, age), 0, days);

    internal static double Reach(SoftwareDealTerms terms, int age, int days) => terms == null || days <= 0 ? 1 :
        1 + terms.Reach * ContractDays(age, days, terms.Days) / days;

    internal static bool Compliant(SoftwareLinePlan plan, string region, int month) =>
        plan.ComplianceProjects.TryGetValue(region, out var review)
            ? review.ReadyMonth <= month && review.PaidThroughMonth >= month
            : plan.ComplianceRegions.Contains(region);

    internal static long Fee(long gross, long renewals, bool sameOwner, SoftwareChannel channel) => sameOwner ? 0 :
        (long)decimal.Floor((gross - renewals) * (decimal)channel.Rate + renewals * (decimal)channel.RenewalRate);
}
