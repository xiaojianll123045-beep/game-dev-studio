using System;
using System.Linq;

public partial class GameManager
{
    private string F02SoftwareRoute(SoftwareProject p) => p.Platform switch {
        1 => "mobile", 3 => "console", 4 => "pc-store", 2 => "direct",
        _ => p.F02Direct || !DigitalStoreAvailable ? "direct" : "pc-store"
    };

    internal string FixF02PreviewSoftwareDirect(SoftwareProject p)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || !SoftwareCanConfigureRelease(p) || p.Platform != 0 ||
            F02.History.Any(r => r.Quote.Owner == F02Player && r.Quote.Build == p.DesktopId))
            return Loc.Tr(FixF02Text.Key("unavailable"));
        return null;
    }

    internal bool FixF02SetSoftwareDirect(SoftwareProject p, bool direct)
    {
        if (FixF02PreviewSoftwareDirect(p) != null) return false;
        p.F02Direct = direct;
        return true;
    }

    internal FixF02ReviewQuote FixF02PreviewSoftwarePublication(SoftwareProject p, bool remediation = false, AIStudio studio = null)
    {
        if (!HasIndustryCampaign || p == null) return null;
        string owner = studio == null ? SoftwarePlayerOwner : MarketOwner(studio.Name);
        string home = studio == null ? HomeRegion : StudioOfficeRegion(studio) ?? HomeRegion;
        var channels = p.ProductLine?.Targets.SelectMany(target => PreviewSoftwareChannels(p, target, home, SoftwareYear, owner)) ?? [];
        return B03DisplayedSoftwareReview(B03SoftwareLaunchReviews(p, channels, remediation, studio));
    }

    internal string FixF02PreviewSoftwareSubmission(SoftwareProject p, bool remediation)
    {
        string blocker = SoftwareSubmitBlock(p, configurationOnly: true);
        if (blocker.Length > 0) return blocker;
        var quote = PreviewSoftwareLaunchFor(p, SoftwarePlayerOwner, HomeRegion, SoftwareMarket.Rating(p), remediation: remediation);
        return ModDecisionReadOnly || !quote.NeedsSubmission ? Loc.Tr(FixF02Text.Key("unavailable")) :
            quote.Allowed ? null : quote.Block;
    }

    internal string FixF02SubmitSoftwareReview(SoftwareProject p, bool remediation)
    {
        if (FixF02PreviewSoftwareSubmission(p, remediation) is { } blocker) return blocker;
        var quote = PreviewSoftwareLaunchFor(p, SoftwarePlayerOwner, HomeRegion, SoftwareMarket.Rating(p), remediation: remediation);
        return B03SubmitSoftwareLaunchReviews(quote, null) ? null : Loc.Tr(FixF02Text.Key("unavailable"));
    }

    private bool FixF02PrepareSoftware(SoftwareProject plan, AIStudio studio = null, SoftwareLaunchQuote quote = null)
    {
        string owner = studio == null ? SoftwarePlayerOwner : MarketOwner(studio.Name);
        quote ??= PreviewSoftwareLaunchFor(plan, owner, studio == null ? HomeRegion : StudioOfficeRegion(studio) ?? HomeRegion,
            SoftwareMarket.Rating(plan), studio: studio);
        if (B03SubmitSoftwareLaunchReviews(quote, studio) && studio == null)
        {
            plan.F02AutoPublish = true;
            plan.SoftwareLaunchPartner = quote.Deal?.Partner;
        }
        return false;
    }

    private static string F02SoftwareActiveRoute(SoftwareRelease release) => release.Plan.F02DigitalRoute switch {
        1 => "mobile", 3 => "console", 0 => "pc-store", _ => null
    };

    internal FixF02ReviewQuote FixF02PreviewSoftwareUpdate(SoftwareRelease release, bool major, bool remediation = false)
    {
        return release != null && _software.Library.Contains(release)
            ? B03DisplayedSoftwareReview(B03SoftwareUpdateReviews(release, major, null, remediation)) : null;
    }

    private bool FixF02PrepareSoftwareUpdate(SoftwareRelease release, bool major) => B03PrepareSoftwareUpdate(release, major, null);

    private bool FixF02SoftwareOrders(SoftwareRelease release, AIStudio studio = null)
    {
        return !HasIndustryCampaign || F02SoftwareActiveRoute(release) is not { } route ||
            F02ApprovalActive(F02Owner(studio), release.Plan.DesktopId, route, GameMonth);
    }

    private void FixF02RecordSoftwareRoute(SoftwareProject plan)
    {
        if (!HasIndustryCampaign) return;
        var key = F02SoftwareRoute(plan);
        plan.F02DigitalRoute = F02Balance.Contract(key, CalendarYearAt(GameMonth)) == null ? null : key switch {
            "mobile" => 1, "console" => 3, _ => 0
        };
    }
}

public partial class GameDevManager
{
    internal void FixF02AdvancePatches()
    {
        foreach (var patch in Projects.Where(p => IsReleaseCandidate(p) && _gm.FixF02NeedsPatchCertification(p)).ToArray())
            TryLaunchProject(patch);
    }
}
