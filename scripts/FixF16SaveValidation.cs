using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private static void ValidateF16IndustryRecords(IndustryCampaignData data, WorldTechState world, int month)
    {
        var rights = new HashSet<string>(StringComparer.Ordinal);
        var evidence = world.ToSave().Evidence.ToLookup(e => (e.TechId, e.CompanyId));
        foreach (var patent in data.TechnologyPatents ?? []) {
            if (patent == null || !ValidReverseEngineeringCompany(patent.Owner) ||
                !ValidReverseEngineeringCompany(patent.Inventor ?? patent.Owner) || !rights.Add(patent.Technology) ||
                !SavedMonth(patent.Granted, month) || patent.Expires <= patent.Granted ||
                !double.IsFinite(patent.Validity) || patent.Validity is <= 0 or > 1 ||
                patent.Invalidated is int revoked && !SavedMonth(revoked, month, patent.Granted) ||
                !evidence[(patent.Technology, patent.Inventor ?? patent.Owner)].Any(e => e.Kind == WorldTechEvidenceKind.Actual &&
                    e.Month <= patent.Granted && WorldTechOpenSource.HasTitle(e))) throw new JsonException("Invalid technology patent");
        }
        var reviewIds = new HashSet<(string, string, string, int)>();
        foreach (var r in data.PatentReviews ?? []) {
            if (r == null || !HasSaveId(r.Petitioner) || !HasSaveId(r.Respondent) || r.Petitioner == r.Respondent ||
                !HasSaveId(r.Technology) || !reviewIds.Add((r.Petitioner, r.Respondent, r.Technology, r.Granted)) ||
                !SavedMonth(r.Granted, r.Filed) || !SavedMonth(r.Filed, month) || r.Due <= r.Filed ||
                !double.IsFinite(r.InvalidityChance) || r.InvalidityChance is < 0 or > 1 || !SaveAmount(r.Fee) || r.Fee <= 0 ||
                r.Resolved is int decision && !SavedMonth(decision, month, r.Due) || r.Invalidated && !r.Resolved.HasValue)
                throw new JsonException("Invalid patent review");
        }
        ValidateOriginalProductRecords(data, month);
    }

    private static void ValidateOriginalProductRecords(IndustryCampaignData data, int month)
    {
        var products = new Dictionary<string, OriginalProductOrder>(StringComparer.Ordinal);
        var releases = new HashSet<(string, long)>();
        var workIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in data.OriginalProductOrders ?? []) {
            if (!ValidOriginalOrder(p, month) || !products.TryAdd(p.Id, p) ||
                p.Delivered && (!releases.Add((p.ReleasePublisher, p.WorkSerial)) || p.ReleasedWorkId != null && !workIds.Add(p.ReleasedWorkId)))
                throw new JsonException("Invalid original product agreement");
        }
        foreach (var p in products.Values) {
            if (p.SourceId != null && (!products.TryGetValue(p.SourceId, out var source) || !source.Delivered ||
                source.Closed > p.Signed || source.Agreement == OriginalProductAgreement.LicensedPort ||
                source.Genre != p.Genre || source.Theme != p.Theme)) throw new JsonException("Invalid original product source");
        }
        var signatures = new HashSet<OriginalDispositionConsent>();
        foreach (var c in data.OriginalDispositionConsents ?? []) {
            if (c?.Quote is not { Request: {} request } quote || !HasSaveId(request.SourceId) || !HasSaveId(request.Recipient) ||
                !Enum.IsDefined(request.Kind) || !products.TryGetValue(request.SourceId, out var source) || !source.Delivered ||
                quote.Owner != source.RightsOwner || quote.CoOwner != source.CoOwner || !SavedMonth(quote.Month, month, source.Closed.Value) ||
                !HasSaveId(c.Signer) || !OriginalDispositionParties(quote).Contains(c.Signer) || !signatures.Add(c) ||
                (request.Kind == OriginalDispositionKind.Assignment ? quote.Order != null || !SaveAmount(quote.Price) || quote.Price <= 0 :
                    quote.Price != 0 || !ValidOriginalOrder(quote.Order, month) || quote.Order.Signed != quote.Month ||
                    quote.Order.Closed.HasValue || quote.Order.SourceId != request.SourceId || quote.Order.Title != request.Title ||
                    quote.Order.PortTarget != request.Target)) throw new JsonException("Invalid original product consent");
        }
        var archives = (data.Population?.Archive ?? []).Where(c => c != null).ToLookup(c => c.Name);
        foreach (var (workId, sale) in data.ArchivedOriginalSales ?? []) {
            if (!HasSaveId(workId) || sale is not { Serial: > 0, Terms.Account: not null } || sale.Terms.Pending == null ||
                !releases.Contains((sale.Publisher, sale.Serial)) || !archives[sale.Publisher].Any(c => c.Works.Any(w => w.Id == workId)) ||
                !workId.EndsWith(FormattableString.Invariant($"/{sale.Serial}"), StringComparison.Ordinal) || sale.Terms.Lifetime < 0 ||
                !float.IsFinite(sale.Terms.Paid) || sale.Terms.Paid < 0 || sale.Terms.Pending.Any(p => p == null ||
                    !SavedMonth(p.Earned, month) || p.Due < p.Earned || !float.IsFinite(p.Amount) || p.Amount < 0))
                throw new JsonException("Invalid archived original product account");
        }
        if (data.OriginalEstateProceeds?.Any(r => !archives.Contains(r.Key) || !SaveAmount(r.Value)) == true)
            throw new JsonException("Invalid original product estate account");
    }

    private static bool ValidOriginalOrder(OriginalProductOrder p, int month)
    {
        if (p == null || !HasSaveId(p.Sponsor) || !HasSaveId(p.Developer) || !HasSaveId(p.Title) ||
            p.Publisher != (p.Developer == RivalPlayer ? p.Sponsor : p.Developer) || p.Publisher == RivalPlayer ||
            !Enum.IsDefined(p.Agreement) || !Enum.IsDefined(p.Genre) || !Enum.IsDefined(p.Theme) ||
            !SavedMonth(p.Signed, month) || p.TargetMonth <= p.Signed || p.Milestones is < 0 or > 3 ||
            !SaveAmount(p.SponsorCost) || !SaveAmount(p.DeveloperCost) || p.DeveloperCost <= 0 ||
            !double.IsFinite(p.SponsorRevenueShare) || p.SponsorRevenueShare is <= 0 or >= 1 ||
            !SaveAmount(p.SponsorWork) || !SaveAmount(p.DeveloperWork) || p.DeveloperWork <= 0 ||
            !SaveAmount(p.SponsorProgress) || p.SponsorProgress > p.SponsorWork || !SaveAmount(p.DeveloperProgress) || p.DeveloperProgress > p.DeveloperWork ||
            p.LastWorkMonth is int posted && !SavedMonth(posted, month, p.Signed + 1) ||
            p.Closed is int closed && !SavedMonth(closed, month, p.Delivered ? p.Signed + 1 : p.Signed) || p.WorkSerial < 0 ||
            p.PendingWorkSerial is long pendingSerial && (pendingSerial is <= 0 or > uint.MaxValue || p.Delivered) ||
            p.Delivered != (p.Milestones == 3) || p.Delivered && !p.Closed.HasValue ||
            p.ReleasedWorkId != null && (!p.Delivered || !p.ReleasedWorkId.EndsWith(FormattableString.Invariant($"/{p.WorkSerial}"), StringComparison.Ordinal)) ||
            p.Continuation is {} c && (!HasSaveId(c.Producer) || !HasSaveId(c.Contractor) || c.Producer == c.Contractor ||
                c.Publisher != (c.Contractor == RivalPlayer ? c.Producer : c.Contractor) || c.Publisher == RivalPlayer ||
                !SavedMonth(c.Month, p.Closed ?? month, p.Signed) || p.Platform != null && c.Producer != p.Sponsor) ||
            p.AssignedOwner != null && (!HasSaveId(p.AssignedOwner) || !p.Delivered && p.Agreement != OriginalProductAgreement.LicensedSequel)) return false;

        bool derivative = p.Agreement is OriginalProductAgreement.LicensedPort or OriginalProductAgreement.LicensedSequel;
        if (derivative) return HasSaveId(p.SourceId) && p.Platform == null && p.ExclusiveMonths == 0 && p.SponsorWork == 0 &&
            (p.CoLicensor == null ? p.CoLicenseShare == 0 : HasSaveId(p.CoLicensor) && p.CoLicensor != p.Sponsor &&
                double.IsFinite(p.CoLicenseShare) && p.CoLicenseShare > 0 && p.CoLicenseShare < p.SponsorRevenueShare) &&
            (p.Agreement == OriginalProductAgreement.LicensedSequel ? p.PortTarget == null && p.AssignedOwner != null : p.AssignedOwner == null);
        return p.SourceId == null && p.PortTarget == null && p.CoLicensor == null && p.CoLicenseShare == 0 && p.Sponsor != p.Developer && p.SponsorCost > 0 &&
            (p.Agreement == OriginalProductAgreement.PlatformCommission ? p.ExclusiveMonths > 0 && p.Platform != null && p.SponsorWork == 0 :
                p.ExclusiveMonths == 0 && p.Platform == null && p.SponsorWork > 0);
    }
}
