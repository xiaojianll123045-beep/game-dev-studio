using System;
using System.Collections.Generic;
using System.Linq;

internal sealed partial class SoftwareRelease
{
    // Legacy releases have no map and keep access under their original approval until the next reviewed build.
    public Dictionary<string, string> B03StoreBuilds { get; set; }
}

internal sealed record B03SoftwareReviewPath(string Route, string Recipient, FixF02Contract Contract);

public partial class GameManager
{
    private B03SoftwareReviewPath B03StoreReviewPath(SoftwareChannel channel, int platform, int year, string owner)
    {
        if (channel.Kind != SoftwareChannelKind.Store || channel.B03SystemId == null ||
            channel.Recipient != null && channel.Recipient == owner) return null;
        string kind = platform switch { 1 => "mobile", 3 => "console", _ => "pc-store" };
        if (F02Balance.Contract(kind, year) is not { } contract) return null;
        string recipient = channel.Recipient == SoftwarePlayerOwner ? F02Player :
            SoftwareTradingStudio(channel.Recipient) is { } studio ? F02Rival(studio) : F02MarketOperator;
        return new($"{kind}/software/{recipient}/{channel.B03SystemId}", recipient, contract);
    }

    private readonly record struct B03SoftwareStoreChannel(SoftwareChannel Channel, int Platform);

    private IEnumerable<B03SoftwareReviewPath> B03StoreReviewPaths(IEnumerable<B03SoftwareStoreChannel> stores,
        int year, string owner) => stores.Select(store => B03StoreReviewPath(store.Channel, store.Platform, year, owner))
        .OfType<B03SoftwareReviewPath>().DistinctBy(path => path.Route);

    private long B03SoftwareReviewCash(AIStudio studio) => Math.Min(F02Cash(studio),
        (long)Math.Clamp(SoftwareTradingCash(studio == null ? SoftwarePlayerOwner : MarketOwner(studio.Name)), 0, long.MaxValue));

    private IReadOnlyList<FixF02ReviewQuote> B03SoftwareLaunchReviews(SoftwareProject plan, IEnumerable<SoftwareChannel> channels,
        bool remediation, AIStudio studio)
    {
        if (!HasIndustryCampaign) return [];
        if (plan.ProductLine == null)
        {
            string route = F02SoftwareRoute(plan);
            if (F02Balance.Contract(route, CalendarYearAt(GameMonth)) is not { } contract) return [];
            return [B03QuoteSoftwareReview(plan.DesktopId, plan.DesktopId, plan.Bugs,
                new(route, F02MarketOperator, contract), studio, remediation)];
        }
        string owner = studio == null ? SoftwarePlayerOwner : MarketOwner(studio.Name);
        return B03StoreReviewPaths(channels.Select(channel => new B03SoftwareStoreChannel(channel, plan.Platform)),
                CalendarYearAt(GameMonth), owner)
            .Select(path => B03QuoteSoftwareReview(plan.DesktopId, plan.DesktopId, plan.Bugs, path, studio, remediation)).ToArray();
    }

    private FixF02ReviewQuote B03QuoteSoftwareReview(string work, string build, int defects, B03SoftwareReviewPath path,
        AIStudio studio, bool remediation)
    {
        string owner = F02Owner(studio);
        var quote = F02.Quote(owner, work, build, path.Route, path.Recipient, GameMonth,
            B03SoftwareReviewCash(studio), path.Contract, defects, FixF02Age.Everyone, remediation, F02Balance);
        if (!remediation && quote is { Status: FixF02ReviewStatus.Rejected, Attempt: > 1 })
            quote = F02.Quote(owner, work, build, path.Route, path.Recipient, GameMonth,
                B03SoftwareReviewCash(studio), path.Contract, defects, FixF02Age.Everyone, true, F02Balance);
        if (quote.Annual > 0 && F02.Account(owner, path.Route) is { AutoRenew: false })
            quote = quote with { BlockKey = FixF02Text.Key("required") };
        return quote;
    }

    private FixF02Enrollment B03SoftwareRenewal(FixF02ReviewQuote review) =>
        review.Status == FixF02ReviewStatus.Approved && F02.Account(review.Owner, review.Route) is { } account &&
        account.ExpiresMonth <= GameMonth ? account : null;

    private static FixF02ReviewQuote B03DisplayedSoftwareReview(IReadOnlyList<FixF02ReviewQuote> reviews) =>
        reviews.FirstOrDefault(quote => quote.Status != FixF02ReviewStatus.Approved) ?? reviews.FirstOrDefault();

    private bool B03SubmitSoftwareLaunchReviews(SoftwareLaunchQuote quote, AIStudio studio)
    {
        if (!quote.Allowed || !quote.NeedsSubmission || ModDecisionReadOnly || B03SoftwareReviewCash(studio) < quote.ReviewCost)
            return false;
        foreach (var review in quote.B03Submissions)
            if (!F02Submit(review, studio, "software_launch")) return false;
        return true;
    }

    private void B03CommitSoftwareLaunchReviews(SoftwareRelease release, SoftwareLaunchQuote quote)
    {
        var reviews = quote.B03Reviews;
        foreach (var review in reviews)
        {
            if (review.Status != FixF02ReviewStatus.Approved)
            {
                F02.Submit(review, GameMonth, _ => true);
                F02Credit(review.Recipient, review.Total - review.Rework, review.Work);
            }
            if (B03SoftwareRenewal(review) is { } enrollment)
            {
                F02.Enroll(enrollment with { ExpiresMonth = GameMonth + 12 });
                F02Credit(enrollment.Recipient, F02Annual(enrollment), enrollment.Route);
            }
        }
        B03ApplySoftwareRemediation(release, reviews);
        if (reviews.Any(review => F02.Receipt(review.Owner, review.Build, review.Route)?.Quote.Rework > 0))
            release.Plan.Defects = Math.Min(release.Plan.Defects, release.Bugs);
        if (release.ProductLine == null && reviews.Count > 0) FixF02RecordSoftwareRoute(release.Plan);
        if (release.ProductLine != null && !quote.B03LegacyScheduled)
            release.B03StoreBuilds = reviews.ToDictionary(review => review.Route, review => review.Build, StringComparer.Ordinal);
    }

    private IReadOnlyList<FixF02ReviewQuote> B03SoftwareUpdateReviews(SoftwareRelease release, bool major, AIStudio studio,
        bool remediation = false)
    {
        if (!HasIndustryCampaign || release == null || major && release.ProductLine == null) return [];
        string work = release.Plan.DesktopId;
        int version = major ? release.ProductLine.MajorVersion + 1 : release.Updates + 1;
        string build = FormattableString.Invariant($"{work}/{(major ? "major" : "update")}/{version}");
        int year = CalendarYearAt(GameMonth);
        if (release.ProductLine == null)
        {
            if (F02SoftwareActiveRoute(release) is not { } route || F02Balance.Contract(route, year) is not { } contract) return [];
            return [B03QuoteSoftwareReview(work, build, release.Bugs, new(route, F02MarketOperator, contract), studio, remediation)];
        }
        string owner = studio == null ? SoftwarePlayerOwner : MarketOwner(studio.Name);
        string home = studio == null ? HomeRegion : StudioOfficeRegion(studio) ?? HomeRegion;
        var targets = release.ProductLine.SupportedSystems.AsEnumerable();
        if (!major && release.ProductLine.Work?.System is { } port) targets = targets.Append(port);
        var stores = targets.Distinct().SelectMany(target => SettlementSoftwareChannels(release, target, home, GameMonth, owner, null))
            .Select(channel => new B03SoftwareStoreChannel(channel, channel.B03Platform ?? release.Plan.Platform));
        return B03StoreReviewPaths(stores, year, owner)
            .Select(path => B03QuoteSoftwareReview(work, build, release.Bugs, path, studio, remediation)).ToArray();
    }

    internal (IReadOnlyList<FixF02ReviewQuote> Reviews, long Due, string Block) B03PreviewPlayerSoftwareUpdate(
        SoftwareRelease release, bool major)
    {
        if (ModDecisionReadOnly || release == null || !_software.Library.Contains(release) || major && release.ProductLine == null)
            return ([], 0, Loc.Tr(FixF02Text.Key("unavailable")));
        var reviews = B03SoftwareUpdateReviews(release, major, null);
        var (due, blocker) = B03SoftwareUpdateCost(reviews, null);
        blocker ??= reviews.FirstOrDefault(review => review.Status == FixF02ReviewStatus.Pending)?.BlockKey;
        return (reviews, due, blocker == null ? null : Loc.Tr(blocker));
    }

    private (long Due, string BlockKey) B03SoftwareUpdateCost(IReadOnlyList<FixF02ReviewQuote> reviews, AIStudio studio)
    {
        var renewals = reviews.Select(B03SoftwareRenewal).OfType<FixF02Enrollment>().ToArray();
        long due = reviews.Sum(review => review.Total) + renewals.Sum(F02Annual);
        string blocker = reviews.FirstOrDefault(review => review.Status != FixF02ReviewStatus.Pending && review.BlockKey != null)?.BlockKey;
        if (blocker == null && renewals.Any(account => !account.AutoRenew)) blocker = FixF02Text.Key("required");
        if (blocker == null && due > B03SoftwareReviewCash(studio)) blocker = FixF02Text.Key("cash");
        return (due, blocker);
    }

    private bool B03PrepareSoftwareUpdate(SoftwareRelease release, bool major, AIStudio studio)
    {
        var reviews = B03SoftwareUpdateReviews(release, major, studio);
        if (reviews.Count == 0) return true;
        if (ModDecisionReadOnly || B03SoftwareUpdateCost(reviews, studio).BlockKey != null) return false;
        if (F02Process(reviews, studio, true, "software_launch") != null) return false;
        B03ApplySoftwareRemediation(release, reviews);
        if (release.ProductLine != null)
        {
            release.B03StoreBuilds ??= new(StringComparer.Ordinal);
            foreach (var review in reviews) release.B03StoreBuilds[review.Route] = review.Build;
        }
        return true;
    }

    private void B03ApplySoftwareRemediation(SoftwareRelease release, IEnumerable<FixF02ReviewQuote> reviews)
    {
        foreach (var review in reviews)
            if (F02.Receipt(review.Owner, review.Build, review.Route)?.Quote is { Rework: > 0 } repaired)
                release.Bugs = Math.Min(release.Bugs, repaired.Defects);
    }

    private void B03FinishRivalSoftwareUpdate(SoftwareRelease release, AIStudio studio, int day, bool tester)
    {
        if (B03PrepareSoftwareUpdate(release, major: false, studio)) SoftwareProductLine.CompleteUpdate(release, day, tester);
    }

    private IReadOnlyList<SoftwareChannel> B03FilterSoftwareStoreChannels(SoftwareRelease release,
        IReadOnlyList<SoftwareChannel> channels, string owner, AIStudio studio, int month)
    {
        var approved = channels.Where(channel => B03SoftwareStoreApproved(release, channel, owner, studio, month)).ToArray();
        if (approved.Length == channels.Count || approved.Length == 0) return approved;
        double share = approved.Sum(channel => channel.Share);
        return approved.Select(channel => channel with
            { Share = channel.Share / share, ReachMultiplier = channel.ReachMultiplier * share }).ToArray();
    }

    private bool B03SoftwareStoreApproved(SoftwareRelease release, SoftwareChannel channel, string owner, AIStudio studio, int month)
    {
        if (!HasIndustryCampaign || B03StoreReviewPath(channel, channel.B03Platform ?? release.Plan.Platform,
            CalendarYearAt(month), owner) is not { } path) return true;
        if (release.B03StoreBuilds == null) return FixF02SoftwareOrders(release, studio);
        return release.B03StoreBuilds.TryGetValue(path.Route, out string build) &&
            F02ApprovalActive(F02Owner(studio), build, path.Route, GameMonth);
    }
}
