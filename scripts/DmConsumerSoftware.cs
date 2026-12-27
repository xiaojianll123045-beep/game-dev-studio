using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal static string DmSoftwareSku(SoftwareRelease release) => DmExposurePools.Key("software", release.Plan.DesktopId);
    internal static string DmSoftwareRenewal(SoftwareRelease release) => DmExposurePools.Key("software-renewal", release.Plan.DesktopId);
    private static string DmOsSku(string system, int major) => DmExposurePools.Key("os-retail", system, DmExposurePools.Number(major));
    internal static string DmSoftwarePlatform(MarketDeviceForm? form) => form switch
    {
        MarketDeviceForm.Computer => Platform.PC.ToString(),
        MarketDeviceForm.Mobile => Platform.Mobile.ToString(),
        MarketDeviceForm.Console or MarketDeviceForm.Handheld => Platform.Console.ToString(),
        _ => null
    };

    // The legacy sales ledger posts whole currency. Quote the same whole-unit amount in the shared shelf.
    internal static long DmSoftwareUnitMinor(double price) => checked((long)Math.Floor(price) * 100);

    private static double DmSoftwareHosting(SoftwareRelease release) =>
        FixF09SoftwareBusiness.HostingWeight(release.Plan) > 0 ? release.B05HostingCapacity : 1;

    partial void CollectDmRetailSoftwareOffers(List<DmRetailOffer> offers)
    {
        int month = DynamicMarketMonth.Month;
        var devices = DynamicMarket.Cohorts.OpeningDeviceCoverage;
        var annualOs = WorldAnnualOsQueries.For(AnnualHistory?.Snapshot);
        var hardware = HardwareDevelopment.HardwareSystemSales.Where(batch => batch.Month <= month && batch.Units > 0 &&
                !string.IsNullOrEmpty(batch.HardwareId))
            .Select(batch => (Batch: batch, Install: batch.InstallAt(month)))
            .ToLookup(row => (row.Batch.Region, Hardware: FixF10HardwareRoot(row.Batch.HardwareId),
                row.Install.SystemId, row.Install.MajorVersion), row => row.Batch);
        foreach (var (owner, release) in SoftwareMarketCatalog().OrderBy(row => row.Release.Plan.DesktopId, StringComparer.Ordinal))
        {
            var plan = release.Plan;
            if (plan.LaunchDay > _calendar.Start(month) || release.F09ServiceEnded || !B07SoftwareDistributionAllowed(release, month) ||
                owner == SoftwarePlayerOwner && !IndustryServiceLifeAcceptsOrders(plan.DesktopId)) continue;
            var studio = owner == SoftwarePlayerOwner ? null : RivalSoftwareOwner(release);
            if (owner != SoftwarePlayerOwner && (studio == null || !studio.IsOperating)) continue;
            if (DmSoftwareHosting(release) <= 0) continue;
            bool subscription = plan.Mode == SoftwareMode.Subscription;
            double listedPrice = subscription ? plan.MonthlyPrice : plan.Mode == SoftwareMode.Buyout ? plan.Price : 0;
            long price = DmSoftwareUnitMinor(RegionalMarket.RegionalPrice(listedPrice,
                plan.ProductLine.RegionalPrice) * (subscription ? DmSoftwareHosting(release) : 1));
            string home = studio == null ? HomeRegion : StudioOfficeRegion(studio) ?? HomeRegion;
            var product = WithSoftwareChannels(owner, home, month, new(release, 1, 0, 0, 0, 1, 1, 0, 0, 1, plan.ProductLine.RegionalPrice));
            string sku = DmSoftwareSku(release);
            string category = DmExposurePools.Key("software-category", DmExposurePools.Number(plan.Genre));
            var runtimes = SoftwareRuntimeTargets(release).ToHashSet();
            foreach (var (region, coverage) in devices.OrderBy(row => row.Key, StringComparer.Ordinal))
            {
                if (!product.OpenRegions.Contains(region)) continue;
                if (product.Deal is { Deal: SoftwareDeal.Sponsored } sponsor && region != sponsor.Region &&
                    product.LastSalesDay - plan.LaunchDay + 1 <= sponsor.Days) continue;
                foreach (var device in coverage)
                {
                    var system = new SoftwareSystemSupport(device.SystemId, device.SystemMajor);
                    if (!runtimes.Contains(system)) continue;
                    var runtime = B06SoftwareRuntime(release, system, device.HardwareId, month);
                    if (!runtime.CanRun) continue;
                    if (!string.IsNullOrEmpty(device.HardwareId))
                    {
                        var batches = hardware[(region, FixF10HardwareRoot(device.HardwareId), device.SystemId, device.SystemMajor)];
                        bool hasBatch = false, qualified = false;
                        foreach (var batch in batches)
                        {
                            hasBatch = true;
                            if (!runtime.MeetsRequirements(batch.Performance, plan.ProductLine.MinimumMemoryMb == 0 ? 0 : FixF10SaleMemory(batch),
                                plan.ProductLine.MinimumPerformance, plan.ProductLine.MinimumMemoryMb)) continue;
                            qualified = true;
                            break;
                        }
                        if (!qualified)
                        {
                            if (hasBatch || !runtime.MeetsRequirements(0, 0, plan.ProductLine.MinimumPerformance,
                                    plan.ProductLine.MinimumMemoryMb)) continue;
                            bool knownHardware = annualOs == null
                                ? FindAnnualPlatform(device.SystemId, device.SystemMajor)?.HardwareId == device.HardwareId
                                : annualOs.FindComputer(device.HardwareId) is { } computer &&
                                    annualOs.SupportsIsa(device.SystemId, device.SystemMajor, computer.InstructionSetId);
                            if (!knownHardware) continue;
                        }
                    }
                    var forms = device.PlatformId == Platform.PC.ToString() ? new[] { MarketDeviceForm.Computer } :
                        device.PlatformId == Platform.Mobile.ToString() ? new[] { MarketDeviceForm.Mobile } :
                        new[] { MarketDeviceForm.Console, MarketDeviceForm.Handheld };
                    double reach = forms.Max(form => product.Channels(system, region, form).Sum(channel => channel.Share * channel.ReachMultiplier));
                    if (reach <= 0) continue;
                    var offer = new DmRetailOffer(region, sku, category, DmExposureProductKind.Software, price)
                    {
                        PlatformId = device.PlatformId, SystemId = device.SystemId, SystemMajor = device.SystemMajor,
                        RequiredDeviceId = device.HardwareId, VendorId = owner, ActualQuality = Math.Clamp(release.Rating / 100d, 0, 1),
                        Coverage = Math.Clamp(reach * runtime.MarketWeight, 0, 1), LicenseId = sku, TermMonths = subscription ? 1 : 0
                    };
                    offers.Add(offer);
                    if (subscription) offers.Add(offer with { ProductId = DmSoftwareRenewal(release), Kind = DmExposureProductKind.Renewal });
                }
            }
        }
        CollectDmHouseholdOsOffers(offers, month);
    }

    private IEnumerable<SoftwareRetailReceipt> DmSoftwareOrders(int month, IEnumerable<SoftwareRegionalDemand> demand,
        SoftwareMarketProduct[] products, IReadOnlyList<SoftwareRetailReceipt> legacy)
    {
        if (DynamicMarketMonth is not { Retail: not null } active || active.Month != month) return legacy;
        var receipts = legacy.Where(sale => !DmRetailManaged(sale.Region, DmSoftwareSku(sale.Release))).ToList();
        // B04 supplies addressable installed/new/replacement demand and channel eligibility. The frozen
        // household market supplies selection, so old rating, piracy and purchase weights do not run twice.
        int year = CalendarYearAt(month);
        foreach (var route in demand.Where(row => !FixF09SoftwareBusiness.IsOrganization(row.Segment.Buyer))
            .GroupBy(row => (row.Segment.Region, row.Segment.System, row.Segment.Form)))
        foreach (var product in products.OrderBy(row => row.Release.Plan.DesktopId, StringComparer.Ordinal))
        {
            var (region, system, form) = route.Key;
            string sku = DmSoftwareSku(product.Release);
            if (!DmRetailManaged(region, sku)) continue;
            double demandUnits = route.Where(row => SoftwareRegionalSales.Eligible(product, row.Segment, SoftwareCanRunOn))
                .Sum(row => { var qty = SoftwareRegionalSales.Demand(row, year, month % 12 + 1); return qty.Installed + qty.NewDevices + qty.Replacement; });
            if (demandUnits < 1) continue;
            var plan = product.Release.Plan;
            bool subscription = plan.Mode == SoftwareMode.Subscription;
            double listedPrice = subscription ? plan.MonthlyPrice : plan.Mode == SoftwareMode.Buyout ? plan.Price : 0;
            long price = DmSoftwareUnitMinor(RegionalMarket.RegionalPrice(listedPrice, product.PriceTier) *
                (subscription ? DmSoftwareHosting(product.Release) : 1));
            int units = DmRetailLimit(region, sku, (int)Math.Min(int.MaxValue, Math.Floor(demandUnits)), price,
                DmSoftwarePlatform(form), system.SystemId, systemMajor: system.MajorVersion);
            if (units == 0) continue;
            double invoice = price / 100d;
            receipts.Add(new(product.Release, region, new(units, units, 0, units * invoice, invoice, 0),
                product.Channels?.Invoke(system, region, form), form) { System = system });
        }
        return receipts;
    }
}
