using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;

internal sealed record OsMarketListing(string SystemId, string HardwareId, string DistributorId,
    OsDistributionChannel Channel, double FairPrice, double Catalog, double Reach, MarketDeviceForm DeviceForm = MarketDeviceForm.Computer,
    string MarketHardwareId = null, double Capacity = double.PositiveInfinity, int Major = 0, double? Price = null, int BatchIndex = -1)
{
    internal string IncumbentSystem { get; init; }
    internal int IncumbentMajor { get; init; }
    internal bool HasOemPlacement { get; init; }

    internal string Id => FormattableString.Invariant($"{SystemId.Length}:{SystemId}/{HardwareId.Length}:{HardwareId}/{DistributorId.Length}:{DistributorId}/{Channel}/{MarketHardwareId}/{Major}/{BatchIndex}");
}

public sealed record OsMarketAdoption(string SystemId, string HardwareId, double Units, double Share, int MajorVersion = 0);
public sealed record OsMarketMonth(int Month, string Region, int Form, string Buyer, double ReservedDemand, OsMarketAdoption[] Adoptions);

public sealed partial class OsProjectState
{
    [JsonInclude] public Dictionary<string, RegionalMarketWaitState> RegionalWait { get; private set; } = new(StringComparer.Ordinal);
    [JsonInclude] public Dictionary<string, OsMarketMonth> RegionalMarketMonths { get; private set; } = new(StringComparer.Ordinal);
}

public partial class GameManager
{
    internal RegionalMarketResult SettleOsRegion(string region, int form, MarketBuyer buyer, int month,
        double buyerReplacementDemand, IReadOnlyList<OsMarketListing> listings,
        Func<OsMarketListing, string, MarketBuyer, int, RegionalMarketOrder, long> fulfill = null, bool independentDemand = false) =>
        SettleOsRegionWithEcosystem(region, form, buyer, month, buyerReplacementDemand, listings, fulfill, independentDemand,
            new EcosystemCatalog(this, month), null);

    private RegionalMarketResult SettleOsRegionWithEcosystem(string region, int form, MarketBuyer buyer, int month,
        double buyerReplacementDemand, IReadOnlyList<OsMarketListing> listings,
        Func<OsMarketListing, string, MarketBuyer, int, RegionalMarketOrder, long> fulfill, bool independentDemand,
        EcosystemCatalog ecosystem, Dictionary<(string Region, string System, int Major), double> installed,
        IReadOnlyDictionary<int, long> cohortDemand = null)
    {
        if (month < 0 || form < 0 || form > (independentDemand ? 4 : 2) || !RegionalMarket.Regions.Contains(region) ||
            buyer is not (MarketBuyer.Manufacturer or MarketBuyer.SoftwarePersonal or MarketBuyer.LargeBusiness) ||
            !double.IsFinite(buyerReplacementDemand) || buyerReplacementDemand < 0 || listings == null ||
            !Empire.Markets.TryGetValue(region, out var area)) return null;
        string key = FormattableString.Invariant($"{region}/{form}/{buyer}");
        if (OsProjects.RegionalMarketMonths.TryGetValue(key, out var prior) && prior.Month >= month) return null;
        double allocated = OsProjects.RegionalMarketMonths.Values.Where(row => row.Month == month && row.Region == region && row.Form == form)
            .Sum(row => row.ReservedDemand);
        double demand = independentDemand ? buyerReplacementDemand : Math.Min(buyerReplacementDemand, Math.Max(0, area.ReplacementDemand[form] - allocated));
        int year = CalendarYearAt(month);
        installed ??= ReadEcosystemInstallBase(month);
        var offers = new Dictionary<string, (OsMarketListing Listing, RegionalMarketOffer Offer)>(StringComparer.Ordinal);
        foreach (var listing in listings)
        {
            if (listing == null || string.IsNullOrWhiteSpace(listing.SystemId) || string.IsNullOrWhiteSpace(listing.HardwareId) ||
                string.IsNullOrWhiteSpace(listing.DistributorId) || OsProjects.FindProduct(listing.SystemId) is not { } product ||
                !independentDemand && OsReplacementPool(listing.DeviceForm) != form || !double.IsFinite(listing.Catalog) || listing.Catalog < 0 ||
                !double.IsFinite(listing.FairPrice) || listing.FairPrice < 0 || !double.IsFinite(listing.Reach) || listing.Reach <= 0 ||
                (buyer == MarketBuyer.Manufacturer && listing.Channel is OsDistributionChannel.Retail or OsDistributionChannel.Enterprise) ||
                (buyer != MarketBuyer.Manufacturer && listing.Channel is OsDistributionChannel.Oem or OsDistributionChannel.FirstPartyPreinstall)) continue;
            var version = product.FindVersion(listing.Major > 0 ? listing.Major : null);
            var market = new PressureMarketKey(region, listing.DeviceForm.ToString(), "system");
            if (version == null || version.ReleasedMonth > month || !CanDistributeOsAt(product.Id, version.Major, listing.HardwareId,
                listing.DistributorId, listing.Channel, market, month)) continue;
            var quality = product.QualityOnHardware(listing.HardwareId, version.Major, month);
            if (quality == null) continue;
            double? quotedFee = listing.Price ?? F24OsUnitFee(product, version.Major, listing.HardwareId, listing.DistributorId, listing.Channel, market, month);
            if (!quotedFee.HasValue) continue;
            double price = quotedFee.Value;
            double interfaceQuality = Pressure.GetEffects(B06OsPressureProduct(product, version), PressureRecipient(listing.DistributorId, PressureProductKind.System), month, market).InterfaceMultiplier;
            if (price > 0 && listing.FairPrice <= 0) continue;
            if (buyer == MarketBuyer.LargeBusiness && product.UsesHardwareProfile &&
                (quality.Security < FixF12OsRules.Balance.BusinessSecurityFloor || quality.Stability < FixF12OsRules.Balance.BusinessStabilityFloor)) continue;
            double rating = buyer == MarketBuyer.LargeBusiness
                ? (quality.Stability + quality.Compatibility + 2 * quality.Security) / 4
                : (quality.Stability + quality.Performance + quality.Usability + quality.Compatibility + quality.Security) / 5;
            if (buyer == MarketBuyer.LargeBusiness && product.UsesHardwareProfile)
                rating = Math.Min(100, rating * FixF12OsRules.Profile(product.Architecture).Business);
            double reputation = Pressure.AdjustReputation(product.CompanyId, month, product.Reputation);
            double growth = Pressure.InstallationGrowth(B06OsPressureProduct(product, version), month, year);
            double catalog = ecosystem.Value(product.Id, version.Major, listing.HardwareId, listing.DeviceForm, region);
            double reach = buyer == MarketBuyer.Manufacturer && listing.Channel == OsDistributionChannel.Oem &&
                listing.DistributorId != product.CompanyId
                ? (listing.HasOemPlacement ? PlatformEcosystem.SignedOemReach : PlatformEcosystem.UncommittedOemReach) *
                    PlatformNetworkOemMultiplier(product.Id) : 1;
            var offer = new RegionalMarketOffer(listing.Id, Math.Max(.01, interfaceQuality * quality.Performance / 50), price, listing.FairPrice,
                catalog + listing.Catalog, rating, reputation, reputation, month - version.ReleasedMonth)
            {
                Reach = Math.Clamp(listing.Reach * growth * reach, 0, 1),
                ReachLimit = reach,
                Installed = installed.GetValueOrDefault((region, product.Id, version.Major)),
                SwitchingCost = ecosystem.MigrationCost(listing, product, version, region, buyer == MarketBuyer.LargeBusiness),
                MajorVersion = version.Major > 1 && version.ReleasedMonth == month,
                Capacity = listing.Capacity
            };
            offers.TryAdd(listing.Id, (listing, offer));
        }
        if (!OsProjects.RegionalWait.TryGetValue(key, out var wait)) wait = new();
        var result = cohortDemand == null
            ? RegionalMarket.Settle(region, year, month, buyer, demand, offers.Values.Select(entry => entry.Offer).ToArray(), wait)
            : SettleOsHardwareCohorts(region, year, month, buyer, demand, offers, cohortDemand);
        var adoptions = result.Orders.Select(order =>
        {
            var listing = offers[order.Key].Listing;
            double units = fulfill == null ? order.Value.Units : fulfill(listing, region, buyer, month, order.Value);
            if (cohortDemand == null) wait.Stockout += Math.Max(0, order.Value.Units - units);
            int major = listing.Major > 0 ? listing.Major : OsProjects.FindProduct(listing.SystemId).LatestVersion.Major;
            return new OsMarketAdoption(listing.SystemId, listing.MarketHardwareId ?? listing.HardwareId, units,
                result.OfferedDemand > 0 ? units / result.OfferedDemand : 0, major);
        }).Where(order => order.Units > 0).ToArray();
        // Tracked devices already retry as unsold or still on their incumbent version next month.
        // A regional queue here would reintroduce owners from a different hardware/ABI cohort.
        if (cohortDemand == null) OsProjects.RegionalWait[key] = wait;
        else OsProjects.RegionalWait.Remove(key);
        OsProjects.RegionalMarketMonths[key] = new(month, region, form, buyer.ToString(), demand, adoptions);
        return result;
    }

    private static RegionalMarketResult SettleOsHardwareCohorts(string region, int year, int month, MarketBuyer buyer,
        double demand, Dictionary<string, (OsMarketListing Listing, RegionalMarketOffer Offer)> offers,
        IReadOnlyDictionary<int, long> cohortDemand)
    {
        var orders = new Dictionary<string, RegionalMarketOrder>(StringComparer.Ordinal);
        foreach (var cohort in offers.Values.GroupBy(entry => entry.Listing.BatchIndex))
        {
            // One placement per OS version. Alternate distribution paths for the same license
            // must not multiply its visibility within a hardware cohort.
            var shelf = cohort.GroupBy(entry => (entry.Listing.SystemId, entry.Listing.Major, entry.Listing.DistributorId))
                .Select(group => group.OrderByDescending(entry => entry.Offer.ReachLimit).ThenBy(entry => entry.Offer.Price)
                    .ThenBy(entry => entry.Offer.Id, StringComparer.Ordinal).First().Offer).ToArray();
            var result = RegionalMarket.Settle(region, year, month, buyer, cohortDemand.GetValueOrDefault(cohort.Key), shelf);
            foreach (var order in result.Orders) orders.Add(order.Key, order.Value);
        }
        return new(orders, demand, Math.Max(0, demand - orders.Values.Sum(order => order.Units)), 0, 0);
    }

    private static int OsReplacementPool(MarketDeviceForm form) => form switch
    {
        MarketDeviceForm.Computer => 1,
        MarketDeviceForm.Handheld or MarketDeviceForm.Mobile => 2,
        MarketDeviceForm.Console or MarketDeviceForm.BaseStation => 0,
        _ => -1
    };

    partial void CollectMarketPlatformFacts(int month, List<MarketInstalledDevices> installs, List<MarketCatalogProduct> products)
    {
        var sales = HardwareDevelopment.HardwareSystemSales;
        var tracked = new HashSet<(string Region, string Hardware, MarketDeviceForm Form)>();
        foreach (var batch in sales)
        {
            if (batch.Month > month || batch.Units <= 0) continue;
            var form = MarketForm(batch.Form);
            tracked.Add((batch.Region, batch.HardwareId, form));
            var installed = batch.InstallAt(month);
            var product = OsProjects.FindProduct(installed.SystemId);
            if (product?.FindVersion(installed.MajorVersion) is not { } version) continue;
            double live = batch.Units * MarketDeviceLife.Retention(form, 0, month - batch.Month);
            if (live > 0) installs.Add(new(batch.Region, batch.HardwareId, form, live, product.Id, product.CompanyId, version.SupportEndedMonth));
        }
        // The exposure ledger can only supply stock for older saves without physical receipts for the model.
        var legacy = Industry.F24BundleExposure.Where(batch => batch.Hardware != null && batch.Product != null && batch.Month <= month)
            .GroupBy(batch => (batch.Market, batch.Hardware, batch.Product, batch.Owner));
        foreach (var group in legacy) {
            if (!Enum.TryParse<MarketDeviceForm>(group.Key.Market.DeviceForm, out var form) ||
                tracked.Contains((group.Key.Market.RegionId, group.Key.Hardware, form))) continue;
            double live = group.Sum(batch => batch.Units * MarketDeviceLife.Retention(form, 0, month - batch.Month));
            if (live > 0) installs.Add(new(group.Key.Market.RegionId, group.Key.Hardware, form, live, group.Key.Product, group.Key.Owner));
        }
    }
}
