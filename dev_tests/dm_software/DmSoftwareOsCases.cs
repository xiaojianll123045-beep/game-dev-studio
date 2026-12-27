#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal object RunDmF12Probe()
    {
        const int month = 109, units = 100;
        const string paid = "qa-dm-os-paid", free = "qa-dm-os-free", old = "qa-dm-os-incumbent", enterprise = "qa-dm-os-enterprise";
        DmProbeOpen(month);
        OpenRegionalHardwareMonth();
        var board = new IndustryHardwareBlueprint { Form = IndustryDevice.Desktop, Architecture = 1, Memory = 1, Price = 120 };
        var model = new IndustryHardwareProduct { Id = 991, Name = "QA DM F12 PC", ShippedUnits = 40_000, Blueprint = board };
        Hardware.Products.Add(model);
        string hardware = RivalHardwareId(model);
        var target = OsTargetFromBlueprint(hardware, board);
        AddSystem(paid, new(false, null, 20, null, null), 1);
        AddSystem(free, new(false, null, null, null, null, true), 1);
        AddSystem(enterprise, new(true, null, null, null, 20), 1);
        var sales = HardwareDevelopment.HardwareSystemSales;
        sales.Add(Batch(null, 0, month - 24));
        sales.Add(Batch(old, 1, month - 24));
        sales.Add(Batch(old, 2, month - 24) with { MemoryMb = 256 });
        sales.Add(Batch(null, 0, month));
        OsProjects.EnterpriseAgreements.Add(new("qa-existing-enterprise", enterprise, 1, hardware, DmProbeRegion, 100, 20, month - 3, month + 6));
        sales.Add(Batch(enterprise, 1, month - 6) with { EnterpriseAgreementId = "qa-existing-enterprise", Units = 100 });
        var bare = DmProbeHousehold("qa-os-bare", hardware, "", 0, units);
        var compatible = DmProbeHousehold("qa-os-v2", hardware, old, 2, units);
        var wrong = DmProbeHousehold("qa-os-v1", hardware, old, 1, units);
        var cohorts = DynamicMarket.Cohorts;
        var source = new DmCohortOpeningSource(DmProbeRegion, Platform.PC.ToString(), old, hardware, 2, -18, true, units);
        var original = compatible.Layers.Single().Devices["pc"];
        var openingDevice = new DmCohortDevice(source.Id, source.PlatformId, old, hardware, 2)
        {
            OpeningSourceId = source.Id, OpeningPurchaseMonth = source.PurchaseMonth, BallyBasicReady = source.BallyBasicReady
        };
        var opening = DmProbeHousehold("qa-os-opening", hardware, old, 2, units);
        var openingLayer = opening.Layers.Single();
        openingLayer.Devices.Remove("pc");
        openingLayer.Devices.Add(source.Id, openingDevice);
        cohorts.OpeningHouseholdsVersion = DmCohortState.OpeningHouseholdsCurrentVersion;
        cohorts.OpeningAllocations.Add(source.Id, new(units, units));
        var offers = new List<DmRetailOffer>();
        CollectDmHouseholdOsOffers(offers, month);
        Intent(paid, bare, "", 0, 2000);
        Intent(free, compatible, old, 2, 0);
        DmProbeCheck(DmRetailLimit(DmProbeRegion, DmOsSku(free, 1), units, 0, Platform.PC.ToString(), old,
            systemMajor: 1, hardwareId: hardware) == 0, "F12 major 1 cannot consume a major 2 intent");
        DmProbeCheck(DmRetailLimit(DmProbeRegion, DmOsSku(paid, 1), units, 2000, Platform.PC.ToString(), old,
            systemMajor: 1, hardwareId: hardware) == 0, "F12 installed OS cannot consume bare-device intent");
        var quotas = new Dictionary<(string Region, int Form), double> { [(DmProbeRegion, 1)] = 10_000 };
        DmProbeCheck(Empire.Markets.ContainsKey(DmProbeRegion), "OEM settlement requires an initialized regional market");
        var pressure = new PressureMarketKey(DmProbeRegion, MarketDeviceForm.Computer.ToString(), "system");
        DmProbeCheck(CanDistributeOs(enterprise, 1, hardware, ProductResearchCompany, OsDistributionChannel.FirstPartyPreinstall, pressure, board),
            "OEM fixture has no legal first-party distribution quote");
        var beforeStock = Stock();
        DmProbeCheck(TryCloseDmRetailOs(month, quotas), "F12 did not enter production close");
        var paidReceipt = Receipt(paid);
        var freeReceipt = Receipt(free);
        var wallet = Industry.HouseholdBook.Regions[DmProbeRegion];
        DmProbeCheck(paidReceipt.Units == units && wallet.Payments[$"{HouseholdUse.Software}:{paidReceipt.Id}"].Gross == units * 2000 &&
            bare.Layers.Single().Devices["pc"].SystemId == paid && bare.Layers.Single().Entitlements.Values.Single().BoundDeviceId == "pc",
            "paid F12 checkout, original receipt, or device-bound license mismatch");
        DmProbeCheck(freeReceipt.Units == units && freeReceipt.UnitMinor == 0 && !wallet.Payments.ContainsKey($"{HouseholdUse.Software}:{freeReceipt.Id}") &&
            compatible.Layers.Single().Devices[original.Id] == (original with { SystemId = free, SystemMajor = 1 }) &&
            compatible.Layers.Single().Entitlements.Values.Single().BoundDeviceId == original.Id &&
            wrong.Layers.Single().Devices["pc"].SystemMajor == 1 &&
            wrong.Layers.Single().Entitlements.Count == 0, "free F12 migration, wrong-major guard, or payment mismatch");
        var installedOpening = sales.Single(x => x.HardwareId == hardware && x.SystemId == free && x.OsInstallMonth == month &&
            x.InstallAt(month - 1).SystemId == old && x.InstallAt(month - 1).MajorVersion == 2);
        DmProbeCheck(installedOpening.Month == month - 24 && installedOpening.Performance == 1 && installedOpening.MemoryMb == 256 &&
            installedOpening.InstallAt(month - 1) == new FixF12HardwareInstallation(old, 2, month - 24) &&
            installedOpening.InstallAt(month + 1) == new FixF12HardwareInstallation(free, 1, month),
            "F12 physical install reset hardware age/specifications or lost the previous system");
        long installs = sales.Where(x => x.HardwareId == hardware && x.Month < month && x.EnterpriseAgreementId == null &&
            x.SystemId is paid or free && x.OsInstallMonth == month).Sum(x => x.Units);
        var afterStock = Stock();
        long beforeUnits = beforeStock.Sum(x => x.Units), afterUnits = afterStock.Sum(x => x.Units);
        var markets = OsProjects.RegionalMarketMonths.Values.Where(x => x.Month == month && x.Region == DmProbeRegion && x.Form == 1)
            .Select(x => new { x.Buyer, Adoptions = x.Adoptions.Where(row => row.HardwareId == hardware).ToArray() }).ToArray();
        Godot.GD.Print("DM_SOFTWARE_F12_STOCK " + System.Text.Json.JsonSerializer.Serialize(new
        {
            beforeUnits, afterUnits, expectedStock = 40_100, installs, expectedHousehold = units * 2,
            before = StockRows(beforeStock), after = StockRows(afterStock), markets,
            paidReceipt.Id, paidReceipt.Units, freeReceiptId = freeReceipt.Id, freeReceiptUnits = freeReceipt.Units,
            payment = wallet.Payments[$"{HouseholdUse.Software}:{paidReceipt.Id}"]
        }));
        DmProbeCheck(beforeUnits == 40_100 && afterUnits == beforeUnits,
            $"F12 stock is not conserved (before={beforeUnits}, after={afterUnits})");
        var personal = markets.Single(row => row.Buyer == MarketBuyer.SoftwarePersonal.ToString()).Adoptions;
        var business = markets.Single(row => row.Buyer == MarketBuyer.LargeBusiness.ToString()).Adoptions;
        double personalPaid = personal.Where(row => row.SystemId == paid).Sum(row => row.Units);
        double personalFree = personal.Where(row => row.SystemId == free).Sum(row => row.Units);
        double businessOpenSource = business.Where(row => row.SystemId == free).Sum(row => row.Units);
        DmProbeCheck(personalPaid == paidReceipt.Units && personalFree == freeReceipt.Units && personalPaid + personalFree == units * 2,
            $"F12 household adoption and receipts differ (paid={personalPaid}, free={personalFree})");
        DmProbeCheck(businessOpenSource > 0 && installs == units * 2 + businessOpenSource,
            $"F12 physical installs differ from household and enterprise open-source adoption (physical={installs}, enterprise={businessOpenSource})");
        var oem = OsProjects.RegionalMarketMonths.Values.SingleOrDefault(x => x.Month == month && x.Region == DmProbeRegion &&
            x.Form == 1 && x.Buyer == MarketBuyer.Manufacturer.ToString());
        long oemInstalled = sales.Where(x => x.HardwareId == hardware && x.SystemId == enterprise &&
            x.OsInstallMonth == month && x.EnterpriseAgreementId == null).Sum(x => x.Units);
        DmProbeCheck(oem != null, $"F12 manufacturer snapshot missing after close (actual first-party installs={oemInstalled})");
        long oemUnits = (long)oem.Adoptions.Where(x => x.SystemId == enterprise).Sum(x => x.Units);
        long enterpriseSeats = sales.Where(x => x.HardwareId == hardware && x.EnterpriseAgreementId != null).Sum(x => x.Units);
        DmProbeCheck(oemUnits > 0 && oemUnits == oemInstalled && enterpriseSeats >= 100 &&
            sales.Single(x => x.EnterpriseAgreementId == "qa-existing-enterprise").Units == 100 &&
            DynamicMarket.Retail.Receipts.Values.All(x => x.ProductId != DmOsSku(enterprise, 1)), "OEM and enterprise installs entered household ledger");
        int receiptCount = DynamicMarket.Retail.Receipts.Count, postings = wallet.Payments.Count, stockRows = sales.Count;
        DmProbeCheck(TryCloseDmRetailOs(month, quotas) && receiptCount == DynamicMarket.Retail.Receipts.Count &&
            postings == wallet.Payments.Count && stockRows == sales.Count && afterStock.SequenceEqual(Stock()),
            "same-month F12 replay changed receipt, payment, or stock");
        var previousQuote = offers.Single(row => row.ProductId == DmOsSku(free, 1) && row.SystemId == old &&
            row.SystemMajor == 2 && row.RequiredDeviceId == hardware);
        DmProbeOpen(month + 1);
        DmCohortService.AgeOpeningAssets(cohorts, month + 1, DmCohortOpeningSources(month + 1).Append(source), 1211);
        var migrated = compatible.Layers.Single();
        var nextCoverage = new DmCohortDeviceCoverage[]
        {
            new(source.PlatformId, old, hardware, 2, units),
            new(source.PlatformId, free, hardware, 1, units)
        };
        long anonymousOld = DmCohortService.AnonymouslyInstalledUnits([compatible], nextCoverage, source.PlatformId, old, hardware, 2);
        long anonymousFree = DmCohortService.AnonymouslyInstalledUnits([compatible], nextCoverage, source.PlatformId, free, hardware, 1);
        var openingCoverage = new DmCohortDeviceCoverage(source.PlatformId, old, hardware, 2, units, source.BallyBasicReady, source.Id);
        long openingAnonymousOld = DmCohortService.AnonymouslyInstalledUnits([opening], [openingCoverage], source.PlatformId, old, hardware, 2);
        var independentTracked = nextCoverage[1];
        long openingAnonymousFree = DmCohortService.AnonymouslyInstalledUnits([opening], [openingCoverage, independentTracked],
            source.PlatformId, free, hardware, 1);
        Godot.GD.Print("DM_SOFTWARE_F12_COVERAGE " + System.Text.Json.JsonSerializer.Serialize(new
        {
            anonymousOld, anonymousFree, expectedOld = units, expectedFree = 0,
            openingAnonymousOld, openingAnonymousFree,
            devices = migrated.Devices.Values, coverage = nextCoverage
        }));
        DmProbeCheck(anonymousOld == units && anonymousFree == 0,
            $"next-month coverage counted an exact upgraded device again or subtracted it from the old system (old={anonymousOld}, free={anonymousFree})");
        DmProbeCheck(opening.Layers.Single().Devices[source.Id] == openingDevice && openingAnonymousOld == 0 && openingAnonymousFree == units,
            "next-month opening coverage lost its source identity or subtracted unrelated tracked stock");
        var stale = DmRetailEligibility(migrated, previousQuote, month + 1);
        var repurchase = previousQuote with { SystemId = free, SystemMajor = 1 };
        var duplicate = DmRetailEligibility(migrated, repurchase, month + 1);
        DmProbeCheck(stale.Block.HasFlag(DmExposureBlock.Incompatible) && duplicate.Block.HasFlag(DmExposureBlock.AlreadyOwned),
            "next-month OS eligibility accepted the old system or a duplicate license");
        DmProbeIntent(previousQuote, compatible, migrated);
        DmProbeIntent(repurchase, compatible, migrated);
        DmProbeCheck(TryCloseDmRetailOs(month + 1, quotas) && !DynamicMarket.Retail.Receipts.Values.Any(row =>
            row.Month == month + 1 && row.ProductId == DmOsSku(free, 1)) &&
            migrated.Devices[original.Id] == (original with { SystemId = free, SystemMajor = 1 }) &&
            migrated.Entitlements.Values.Single().OrderId == freeReceipt.Id, "F12 cross-month close duplicated the installed OS license");
        return new { paid = paidReceipt.Units, free = freeReceipt.Units, oemUnits, enterpriseSeats, installs, provenance = true, nextMonthDeduplicated = true };

        IndustryHardwareSystemSale[] Stock() => sales.Where(row => row.HardwareId == hardware).ToArray();
        object StockRows(IndustryHardwareSystemSale[] stock) => stock.Select(row => new
        {
            row.Month, row.SystemId, row.MajorVersion, row.Units, row.OsInstallMonth, row.EnterpriseAgreementId,
            row.MemoryMb, Before = row.InstallAt(month - 1)
        }).ToArray();
        IndustryHardwareSystemSale Batch(string systemId, int major, int shipment) => new(shipment, systemId, major, hardware,
            IndustryDevice.Desktop, DmProbeRegion, 10_000, 1) { HardwareOwner = ProductResearchCompany };
        void AddSystem(string id, FixF12OsOffer commercial, int major)
        {
            var version = new OsVersion { Major = major, ReleasedMonth = 0, Quality = new(90, 90, 90, 90, 90), CommercialOffer = commercial,
                Hardware = [target], Drivers = [new(hardware, ProductResearchCompany, OsDriverSource.SystemAuthor, 90)] };
            OsProjects.Products.Add(new() { Id = id, CompanyId = ProductResearchCompany, Name = id, Architecture = OsArchitecture.Monitor,
                License = new(OsLicensePolicy.Retail, 20), Versions = [version] });
            DmProbeCheck(TechAvailability.PublishSystem(ProductResearchCompany, id), "F12 fixture OS unavailable");
        }
        void Intent(string id, DmCohortGroup group, string incumbent, int major, long price) => DmProbeIntent(offers.Single(row =>
            row.ProductId == DmOsSku(id, 1) && row.Region == DmProbeRegion && row.RequiredDeviceId == hardware &&
            row.SystemId == incumbent && row.SystemMajor == major && row.UnitMinor == price), group, group.Layers.Single());
        DmRetailReceipt Receipt(string id) => DynamicMarket.Retail.Receipts.Values.Single(x => x.ProductId == DmOsSku(id, 1));
    }
}
#endif
