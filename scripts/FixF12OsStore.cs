using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record FixF12OsStoreTerms(double Commission, double Reach);
public sealed record FixF12OsStoreReceipt(int Month, string Region, string SystemId, int MajorVersion,
    string ApplicationId, long Gross, long Commission);

public sealed partial class OsVersion
{
    public FixF12OsStoreTerms StoreTerms { get; set; }
    public int? StoreTermsEffectiveMonth { get; set; }
}

public sealed partial class OsProjectState
{
    [JsonInclude] public List<FixF12OsStoreReceipt> LastAppStoreReceipts { get; private set; } = new();
}

public partial class GameManager
{
    public FixF12OsActionQuote PreviewPlayerOsStore(string id, int major, FixF12OsStoreTerms terms)
    {
        if (!CanStartPlayerProductResearch || OsProjects.FindProduct(id) is not { } product || !product.HasFirstPartyAccess(ProductResearchCompany) ||
            product.FindVersion(major) is not { SupportEndedMonth: null }) return new("fix.f12.unavailable");
        if (terms != null && (!DigitalStoreAvailable || !double.IsFinite(terms.Commission) || terms.Commission < 0 ||
            terms.Commission > FixF12OsRules.Balance.StoreMaximumCommission || !double.IsFinite(terms.Reach) || terms.Reach is < 0 or > 1))
            return new("fix.f12.invalid_offer");
        if (terms != null && product.SoftwareStoreOpenedMonth == null && !OpeningSoftwareStore(id) &&
            PreviewSoftwareStoreFor(product, SoftwarePlayerOwner).Block.Length > 0) return new("fix.f08.funds");
        return new(null);
    }

    public bool TrySetPlayerOsStore(string id, int major, FixF12OsStoreTerms terms)
    {
        if (!PreviewPlayerOsStore(id, major, terms).Available) return false;
        var product = OsProjects.FindProduct(id);
        var version = product.FindVersion(major);
        if (terms != null && product.SoftwareStoreOpenedMonth == null && !OpeningSoftwareStore(id) &&
            !OpenSoftwareStoreFor(product, SoftwarePlayerOwner)) return false;
        version.U05StoreClosed = terms == null;
        version.StoreTerms = terms;
        if (terms != null)
        {
            version.StoreTermsEffectiveMonth = GameMonth;
            product.SoftwareStoreOpenedMonth ??= GameMonth;
        }
        return true;
    }

    public FixF12OsActionQuote PreviewPlayerSoftwareStore(string applicationId, bool enabled) =>
        new(CanStartPlayerProductResearch && _software.Library.Any(release => release.Plan.DesktopId == applicationId &&
            release.ProductLine is { Retired: false }) ? null : "fix.f12.unavailable");

    public bool TrySetPlayerSoftwareStore(string applicationId, bool enabled)
    {
        if (!PreviewPlayerSoftwareStore(applicationId, enabled).Available) return false;
        _software.Library.Find(release => release.Plan.DesktopId == applicationId).ProductLine.AllowOsStore = enabled;
        return true;
    }

    private void RecordSoftwareStorePosting(SoftwareRelease release, string region, SoftwareSystemSupport system, SoftwareChannelPosting posting)
    {
        if (!posting.VersionStore || posting.Kind != SoftwareChannelKind.Store) return;
        OsProjects.LastAppStoreReceipts.Add(new(posting.Month, region, system.SystemId, system.MajorVersion,
            release.Plan.DesktopId, posting.Gross, posting.ChannelFee));
    }

    private void RestoreSoftwareStores()
    {
        foreach (var product in OsProjects.Products.Where(product => product.SoftwareStoreOpenedMonth == null))
        {
            var configured = product.Versions.Where(version => version.StoreTerms != null).ToArray();
            if (configured.Length > 0)
                product.SoftwareStoreOpenedMonth = configured.Min(version => version.StoreTermsEffectiveMonth ?? GameMonth);
        }
    }

    private void PlanRivalOsStores(OsProduct product)
    {
        var version = product.LatestVersion;
        if (!DigitalStoreAvailable || product.HasFirstPartyAccess(ProductResearchCompany) || version is not { SupportEndedMonth: null, StoreTerms: null } ||
            !SoftwareSystemApplications(product.Id, version.Major).Any(release => release.Plan.Mode == SoftwareMode.Buyout && release.ProductLine.AllowOsStore != false)) return;
        var balance = FixF12OsRules.Balance;
        if (product.SoftwareStoreOpenedMonth == null) return;
        version.StoreTerms = new(balance.RivalStoreCommission, balance.RivalStoreReach);
        version.StoreTermsEffectiveMonth = GameMonth;
    }
}
