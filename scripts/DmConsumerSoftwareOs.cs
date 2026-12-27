using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private bool TryCloseDmRetailOs(int month, IReadOnlyDictionary<(string Region, int Form), double> quotas)
    {
        if (DynamicMarketMonth is not { Retail: not null } active || active.Month != month) return false;
        SettleF12OsDemand(quotas, dynamicHouseholds: true);
        return true;
    }

    private void CollectDmHouseholdOsOffers(List<DmRetailOffer> offers, int month)
    {
        var studios = RivalResearchStudios();
        var products = OsProjects.Products.Where(product => product.CompanyId == ProductResearchCompany ||
            studios.TryGetValue(product.CompanyId, out var owner) && owner.IsOperating).OrderBy(p => p.Id, StringComparer.Ordinal).ToArray();
        var workstations = B06WorkstationModels();
        var devices = HardwareDevelopment.HardwareSystemSales.Where(batch => batch.Month <= month && batch.Units > 0 &&
            B06OsPool(batch, workstations) is >= 0 and <= 2 && !string.IsNullOrEmpty(batch.HardwareId))
            .DistinctBy(batch => (batch.Region, batch.Form, batch.HardwareId, batch.SystemId, batch.MajorVersion));
        foreach (var batch in devices)
        {
            var form = MarketForm(batch.Form);
            string platform = DmSoftwarePlatform(form);
            if (platform == null) continue;
            var board = OsHardwareBlueprint(batch.HardwareId);
            var market = new PressureMarketKey(batch.Region, form.ToString(), "system");
            foreach (var product in products)
            foreach (var version in product.Versions.Where(version => version.ReleasedMonth <= month && version.OnSale))
            {
                if (batch.SystemId == product.Id && batch.MajorVersion >= version.Major) continue;
                string target = OsHardwareTargetId(product, version.Major, batch.HardwareId);
                if (!OsSupportsHardware(product, version.Major, batch.HardwareId, board)) continue;
                foreach (var channel in OsBuyerChannels(MarketBuyer.SoftwarePersonal))
                {
                    if (!MarketOsChannelOpen(product, studios, channel, batch.Region)) continue;
                    var quote = QuoteOsChannel(product, version.Major, target, product.CompanyId, channel, market, month, board);
                    if (quote == null) continue;
                    double fee = DmOsRetailPrice(product, version, batch.SystemId, channel, quote.UnitFee);
                    long unitMinor = (long)EcoTechCheckout.RetailCents(1, fee);
                    string sku = DmOsSku(product.Id, version.Major);
                    var quality = product.QualityOnHardware(batch.HardwareId, version.Major, month);
                    offers.Add(new(batch.Region, sku, "operating-system", DmExposureProductKind.OperatingSystem, unitMinor)
                    {
                        PlatformId = platform, SystemId = batch.SystemId ?? "", SystemMajor = batch.MajorVersion,
                        RequiredDeviceId = batch.HardwareId, InstalledSystemId = product.Id, InstalledSystemMajor = version.Major,
                        VendorId = product.CompanyId, LicenseId = sku, SeriesId = product.Id, Coverage = Math.Clamp(.7 * PlatformNetworkConsumerMultiplier(product.Id), 0, 1),
                        ActualQuality = quality == null ? null : (quality.Stability + quality.Performance + quality.Usability +
                            quality.Compatibility + quality.Security) / 500d
                    });
                }
            }
        }
    }

    private static double DmOsRetailPrice(OsProduct product, OsVersion version, string incumbent, OsDistributionChannel channel, double fee) =>
        channel == OsDistributionChannel.Retail && product.Id == incumbent
            ? product.OfferFor(version).UpgradeFee ?? fee * FixF12OsRules.Balance.UpgradeDiscount : fee;

    private List<OsMarketAdoption> CloseDmOsHouseholdRegion(string region, double demand, IReadOnlyList<OsMarketListing> listings,
        IReadOnlyDictionary<int, long> capacity, Func<OsMarketListing, string, MarketBuyer, int, RegionalMarketOrder, long> fulfill)
    {
        const MarketBuyer buyer = MarketBuyer.SoftwarePersonal;
        int month = DynamicMarketMonth.Month;
        var adoptions = new List<OsMarketAdoption>();
        foreach (var listing in listings.OrderBy(row => row.BatchIndex).ThenBy(row => row.Id, StringComparer.Ordinal))
        {
            string sku = DmOsSku(listing.SystemId, listing.Major);
            if (!DmRetailManaged(region, sku)) continue;
            string platform = DmSoftwarePlatform(listing.DeviceForm);
            string incumbent = listing.IncumbentSystem ?? "";
            long price = (long)EcoTechCheckout.RetailCents(1, listing.Price.GetValueOrDefault());
            int requested = (int)Math.Min(int.MaxValue, capacity[listing.BatchIndex]);
            int units = DmRetailLimit(region, sku, requested, price, platform, incumbent,
                systemMajor: listing.IncumbentMajor, hardwareId: listing.MarketHardwareId);
            if (units <= 0) continue;
            double gross = units * (price / 100d);
            units = checked((int)fulfill(listing, region, buyer, month, new(units, units, 0, gross, price / 100d, units / demand)));
            if (units <= 0) continue;
            string receipt = FormattableString.Invariant($"os:regional/{month}/{listing.Id}");
            DmRetailDelivered(region, sku, receipt, units, price, platform, incumbent, listing.IncumbentMajor, listing.MarketHardwareId);
            adoptions.Add(new(listing.SystemId, listing.HardwareId, units, units / demand, listing.Major));
        }
        return adoptions;
    }
}
