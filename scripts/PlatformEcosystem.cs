using System;
using System.Collections.Generic;
using System.Linq;

public sealed record PlatformEcosystemRow(string SystemId, int MajorVersion, string Name, string RegionId,
    double? InstalledDevices, int CompatibleApplications, double ApplicationValue, double DriverCoverage, bool? OnSale, bool Supported);

internal static class PlatformEcosystem
{
    internal static double ApplicationQuality(double quality, double users)
    {
        // An application with no users still has option value. Proven use can double its weight.
        return Math.Clamp(quality, 0, 1) * (.5 + .5 * Math.Max(0, users) / (Math.Max(0, users) + 1_000));
    }

    internal static double MigrationCost(bool compatibleUpgrade, double lostCatalog, bool organization)
    {
        double setup = compatibleUpgrade ? .10 : .35;
        // Lost application value adds a replacement and retraining cost beyond the target's own catalog.
        return setup + Math.Min(1.5, Math.Max(0, lostCatalog) * .50) * (organization ? 1.5 : 1);
    }

    internal const double SignedOemReach = .95;
    internal const double UncommittedOemReach = .65;
}

public partial class GameManager
{
    private static MarketDeviceForm EcosystemDeviceForm(OsHardwareKind kind) => kind switch
    {
        OsHardwareKind.Console => MarketDeviceForm.Console,
        OsHardwareKind.Handheld => MarketDeviceForm.Handheld,
        OsHardwareKind.Phone => MarketDeviceForm.Mobile,
        OsHardwareKind.Embedded => MarketDeviceForm.BaseStation,
        _ => MarketDeviceForm.Computer
    };

    private IEnumerable<SoftwareSystemSupport> EcosystemDevelopmentRoutes(string id, int month)
    {
        if (OsProjects.FindProduct(id) is not { } product)
        {
            yield return new(id, AnnualOpeningSystemVersion(id) ?? 0);
            yield break;
        }
        foreach (var version in product.Versions.Where(v => v.ReleasedMonth <= month && !(v.SupportEndedMonth <= month)))
            yield return new(id, version.Major);
    }

    private OsRuntimeResult EcosystemDevelopmentRuntime(SoftwareSystemSupport target, B04SoftwareDevice device, int month)
    {
        var runtime = device.B04System;
        return runtime?.SystemId == null || device.B04Active <= 0 ? default : B06RuntimeAt(
            runtime.SystemId, runtime.MajorVersion, target.SystemId, target.MajorVersion, device.B06HardwareId, month);
    }

    private bool EcosystemDevelopmentCanReach(SoftwareSystemSupport target, B04SoftwareDevice device, int month) =>
        EcosystemDevelopmentRuntime(target, device, month).CanRun;

    private double EcosystemDevelopmentReach(SoftwareSystemSupport target, B04SoftwareDevice device, int month) =>
        EcosystemDevelopmentRuntime(target, device, month).MarketWeight * MarketDeviceLife.UnsupportedSoftware(month,
            OsProjects.FindProduct(device.B04System?.SystemId)?.FindVersion(device.B04System?.MajorVersion)?.SupportEndedMonth);

    private Dictionary<(string Region, string System, int Major), double> ReadEcosystemInstallBase(int month) =>
        RegionalMarket.Regions.SelectMany(region => B04RegionalSoftwareDevices(region, month, readMemory: false))
            .Where(device => device.B04System.SystemId != null && device.B04Active > 0)
            .GroupBy(device => (device.B04Region, device.B04System.SystemId, device.B04System.MajorVersion))
            .ToDictionary(group => group.Key, group => group.Sum(device => device.B04Active));

    private static double EcosystemOsAcquisitionPrice(OsProduct product, int major)
    {
        if (product?.FindVersion(major) is not { } version) return 0;
        var offer = product.OfferFor(version);
        return offer.OpenSource ? 0 : offer.RetailFee ?? offer.OemFee ?? offer.EnterpriseSeatFee ?? 0;
    }

    internal bool EcosystemDevelopmentLicense(OsProduct product, OsVersion version, string company) =>
        B06OsLicenseAllowed(product, version, company, GameMonth, null);

    private bool EcosystemEngineBuild(string language, SoftwareSystemSupport target, string company, int month) =>
        TechAvailability.IsSystemAvailable(target.SystemId) && F11LanguageEntitled(company, language) &&
        HasSoftwarePlatformSdk(company, target) &&
        LanguageResearch.Supplement.QueryLanguageSystem(language, target.SystemId, CalendarYearAt(month),
            LanguageResearchSupplement.SystemProfile(language)) == TechSupportStatus.Supported &&
        (OsProjects.FindProduct(target.SystemId) is not { } product ||
            product.FindVersion(target.MajorVersion) is { } version && version.ReleasedMonth <= month &&
            !(version.SupportEndedMonth <= month) && B06OsLicenseAllowed(product, version, company, month, null));

    public IReadOnlyList<PlatformEcosystemRow> ReadPlatformEcosystems() => ReadPlatformEcosystems(includePrivateFacts: false);
    internal IReadOnlyList<PlatformEcosystemRow> ReadPlatformEcosystemFacts() => ReadPlatformEcosystems(includePrivateFacts: true);

    private IReadOnlyList<PlatformEcosystemRow> ReadPlatformEcosystems(bool includePrivateFacts)
    {
        if (!HasIndustryCampaign) return Array.Empty<PlatformEcosystemRow>();
        int month = GameMonth;
        var catalog = new EcosystemCatalog(this, month, weightByUsers: includePrivateFacts);
        var installed = ReadEcosystemInstallBase(month);
        var rows = new List<PlatformEcosystemRow>();
        foreach (string region in RegionalMarket.Regions)
        {
            foreach (var product in OsProjects.Products.OrderBy(product => product.Id, StringComparer.Ordinal))
            foreach (var version in product.Versions.Where(version => version.ReleasedMonth <= month))
            {
                bool own = product.CompanyId == ProductResearchCompany;
                bool supported = !(version.SupportEndedMonth <= month);
                var boards = version.Hardware.Where(board => product.HasReadyHardwareTarget(board.Id, version.Major)).ToArray();
                var entries = boards.SelectMany(board => catalog.Read(product.Id, version.Major, board.Id, EcosystemDeviceForm(board.Kind), region));
                var unique = UniqueEcosystemCatalog(entries).ToArray();
                double? devices = includePrivateFacts || own ? installed.GetValueOrDefault((region, product.Id, version.Major)) : null;
                // Offers on other companies' private commercial ledger do not determine public visibility.
                bool? onSale = !supported ? false : includePrivateFacts || own ? version.OnSale : ReadPublicEcosystemOffer(product, version);
                rows.Add(new(product.Id, version.Major, product.Name, region, devices, unique.Length,
                    ScoreRegionalCatalog(unique), version.Hardware.Count > 0 ? (double)boards.Length / version.Hardware.Count : 0,
                    onSale, supported));
            }
        }
        return rows.AsReadOnly();
    }

    private static bool? ReadPublicEcosystemOffer(OsProduct product, OsVersion version)
    {
        var offer = product.OfferFor(version);
        return offer.OpenSource || offer.RetailFee.HasValue ? version.OnSale : null;
    }
}
