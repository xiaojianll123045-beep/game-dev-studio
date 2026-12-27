using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed partial record IndustryHardwareSystemSale
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? B06Workstation { get; init; }
}

public partial class GameManager
{
    private static PressureProduct B06OsPressureProduct(OsProduct product, OsVersion version) => new(product.CompanyId,
        PressureProductKind.System, product.Id, OpenSource: version != null && product.OfferFor(version).OpenSource);

    private bool B06OsLicenseAllowed(OsProduct product, OsVersion version, string company, int month, PressureMarketKey market,
        SoftwareQuoteLookups lookups = null
#if DEBUG
        , SoftwareQuoteDiagnostics diagnostics = null
#endif
        )
    {
        if (version == null) return false;
        if (product.CompanyId == company) return true;
        var pressureProduct = B06OsPressureProduct(product, version);
        string buyer;
#if DEBUG
        using (diagnostics?.Measure("SoftwareQuote.Setup.LicenseBuyer") ?? default)
#endif
            buyer = lookups == null ? PressureRecipient(company, PressureProductKind.System) : lookups.PressureBuyer(company);
        return B09LicenseEffects(pressureProduct, buyer, month, market, lookups: lookups
#if DEBUG
            , diagnostics: diagnostics
#endif
        ).CanLicense;
    }

    private string B06OsRoyaltyRecipient(OsProduct product, int major, OsDistributionChannel channel, PressureMarketKey market) =>
        product.FindVersion(major) is { } version && product.OfferFor(version).OpenSource ? product.CompanyId : F24OsRoyaltyRecipient(product, channel, market);

    private static string B06OsLicenseKey(OsProduct product, OsVersion version) =>
        FormattableString.Invariant($"{product.Id}/os-license/{version.Major}");

    private void B06RecordOsLicenseReceipt(OsProduct product, OsVersion version, AIStudio studio, double amount)
    {
        if (version == null || amount <= 0) return;
        int owner = studio == null ? 0 : CompetitorCompanyId(studio.Name);
        RecordF22ProductReceipt(owner, product.Id, amount, license: false);
        if (!product.OfferFor(version).OpenSource)
            RecordF22ProductReceipt(owner, B06OsLicenseKey(product, version), amount, license: true, trackProduct: false);
    }

    private IEnumerable<CompanyTechnologyValue> B06OsTechnologyEvidence(string company, int through)
    {
        var installations = HardwareDevelopment.HardwareSystemSales.Where(sale => sale.Month <= through)
            .Select(sale => (sale.Units, Install: sale.InstallAt(through)))
            .Where(row => row.Install.SystemId != null)
            .GroupBy(row => (row.Install.SystemId, row.Install.MajorVersion))
            .ToDictionary(group => group.Key, group => group.Sum(row => (double)row.Units));
        foreach (var product in OsProjects.Products.Where(product => product.CompanyId == company && product.LatestVersion != null))
        {
            var versions = product.Versions.Where(version => version.ReleasedMonth <= through).ToArray();
            if (versions.Length == 0) continue;
            // Older unversioned receipts are eligible only if their first-release policy and all eligible majors are closed.
            bool legacyOpen = product.License.Policy == OsLicensePolicy.OpenSource || versions.Any(v => product.OfferFor(v).OpenSource);
            yield return new(CompanyTechnologyKind.OperatingSystem, product.Id, 0, OpenSource: legacyOpen);
            foreach (var version in versions)
            {
                double devices = versions.Length == 1 ? product.InstallsByHardware.Values.Sum(units => (double)units) :
                    installations.GetValueOrDefault((product.Id, version.Major));
                yield return new(CompanyTechnologyKind.OperatingSystem, B06OsLicenseKey(product, version), 0,
                    InstalledDevices: devices, OpenSource: product.OfferFor(version).OpenSource);
            }
        }
    }

    private HashSet<string> B06WorkstationModels() => Hardware.Products.Where(product => product.Blueprint.Workstation)
        .Select(RivalHardwareId).Concat(MarketRivals.Firms.SelectMany(firm => firm.ShippedModels.Keys
            .Where(quarter => RivalModelBlueprint(firm, quarter)?.Workstation == true)
            .Select(quarter => RivalMarketModelId(firm.Name, quarter)))).ToHashSet(StringComparer.Ordinal);

    private static int B06OsPool(IndustryHardwareSystemSale batch, HashSet<string> workstationModels) => batch.Form switch
    {
        IndustryDevice.BaseStation => 4,
        IndustryDevice.Desktop when batch.B06Workstation ?? workstationModels.Contains(FixF10HardwareRoot(batch.HardwareId)) => 3,
        _ => OsReplacementPool(MarketForm(batch.Form))
    };
}
