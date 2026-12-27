#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private void CheckDmRetailFirmStockout(string region, string economy, Action<bool, string> check)
    {
        const string otherRegion = "EU", otherEconomy = "POL";
        const long price = 100;
        int firstMonth = GameMonth + 1;
        var model = new IndustryHardwareProduct { Id = 1, Name = "Shared PC name" };
        var alternate = new IndustryHardwareProduct { Id = 2, Name = model.Name };
        var firm = new IndustryRivalFirm { Name = "Dm Probe Stockout Firm", Manufacturing = new() { Models = [model, alternate] } };
        MarketRivals.Firms.Add(firm);
        string firmKey = IndustryReplay.StudioKey(firm.Name);
        Industry.CompanyRegister.Register(firmKey);
        const string otherFirm = "Dm Probe Other Owner";
        Industry.CompanyRegister.Register(IndustryReplay.StudioKey(otherFirm));
        string vendor = RivalTechCompany(firm.Name);
        string product = RivalRegionalModel(firm, model);
        string otherProduct = RivalRegionalModel(firm, alternate);
        DynamicMarket.Enterprise = new() { EffectiveMonth = 1, LastCommittedMonth = firstMonth - 1 };

        var first = Open(firstMonth);
        Shortage(first, region, economy, product, vendor, 2);
        Shortage(first, otherRegion, otherEconomy, product, vendor, 3);
        Shortage(first, region, economy, otherProduct, vendor, 1);
        Shortage(first, otherRegion, otherEconomy, otherProduct, RivalTechCompany(otherFirm), 4);
        check(Read(product, firstMonth) == null, "open retail activity is not yet manufacturing evidence");
        first.Retail.Closed = true;
        var current = Read(product, firstMonth);
        check(current?.Count == 2 && current.GetValueOrDefault(region) == 2 && current.GetValueOrDefault(otherRegion) == 3,
            "sealed retail supplies exact registered firm SKU shortages by region");
        check(Read(otherProduct, firstMonth) is { Count: 1 } alternateRows && alternateRows.GetValueOrDefault(region) == 1,
            "same display name does not merge different model IDs and wrong owners are excluded");
        SealDmFirmHardwareStockout(first);
        var initial = DynamicMarket.Enterprise.FirmHardwareShortages.ToArray();
        SealDmFirmHardwareStockout(first);
        check(initial.Length == 3 && initial.SequenceEqual(DynamicMarket.Enterprise.FirmHardwareShortages),
            "repeated seal replaces same month rows without duplicates");
        CommitAndReload(firstMonth);
        check(Read(product, firstMonth)?.GetValueOrDefault(otherRegion) == 3 && Read(otherProduct, firstMonth)?.Count == 1,
            "committed SKU and destination shortages survive save and load");

        CommitEmpty(firstMonth + 1);
        check(Read(product, firstMonth + 1) == null && Read(product, firstMonth)?.GetValueOrDefault(region) == 2,
            "empty month leaves no evidence and retains the prior month");

        var third = Open(firstMonth + 2);
        var buyer = Shortage(third, region, economy, product, vendor, 1);
        Shortage(third, otherRegion, otherEconomy, product, vendor, 2);
        Shortage(third, region, economy, otherProduct, vendor, 1);
        var wallet = HouseholdFor(region, third.Month);
        long opening = wallet.Available(HouseholdUse.Hardware);
        string receiptId = "dm-firm-stockout-restocked";
        BookDmRetailHardwarePayment(region, product, receiptId, 1, price / 100d);
        DmRetailDelivered(region, product, receiptId, 1, price);
        const string otherReceiptId = "dm-firm-stockout-alternate-restocked";
        BookDmRetailHardwarePayment(region, otherProduct, otherReceiptId, 1, price / 100d);
        DmRetailDelivered(region, otherProduct, otherReceiptId, 1, price);
        var paid = DynamicMarket.Retail.Receipts[receiptId];
        check(opening - wallet.Available(HouseholdUse.Hardware) == 2 * price && paid.Payers.Single().Household == buyer.HouseholdSpans.Single(),
            "restock performs paid delivery to the exact previously short household");
        third.Retail.Closed = true;
        check(Read(product, third.Month) is { Count: 1 } latest && latest.GetValueOrDefault(otherRegion) == 2,
            "paid restock clears only its own regional shortage in the current month");
        check(Read(otherProduct, third.Month) == null, "a fully restocked exact SKU leaves no positive shortage evidence");
        SealDmFirmHardwareStockout(third);
        CommitAndReload(third.Month);
        check(Read(product, firstMonth)?.GetValueOrDefault(region) == 2 && Read(product, firstMonth + 1) == null &&
            Read(product, third.Month)?.GetValueOrDefault(otherRegion) == 2,
            "committed three-month window preserves prior shortages, empty month, and later fills");
        CommitEmpty(firstMonth + 3);
        check(Read(product, firstMonth) == null && Read(otherProduct, firstMonth) == null &&
            Read(product, firstMonth + 3) == null && Read(product, third.Month)?.GetValueOrDefault(otherRegion) == 2,
            "empty rolling month prunes expired rows and retains recent unresolved shortages");

        var regional = Open(firstMonth + 4);
        var blocked = Shortage(regional, region, economy, product, vendor, 1, record: false);
        Shortage(regional, region, economy, otherProduct, vendor, 1, record: false);
        var dealers = firm.Manufacturing.Dealers;
        dealers.Shelves.Add(new(model.Id, otherRegion, 1, price / 100d));
        var regionalWallet = HouseholdFor(region, regional.Month);
        long available = regionalWallet.Available(HouseholdUse.Hardware);
        int paymentsBefore = regionalWallet.Payments.Count, receiptsBefore = DynamicMarket.Retail.Receipts.Count;
        int funded = DmRetailHardwareDemand(region, product, 0, price / 100d);
        var outlets = RivalHardwareDealerOutlets(dealers, model.Id);
        check(funded == 1 && model.Inventory == 0 && outlets.Any(outlet => outlet.Id == otherRegion) &&
            !outlets.Any(outlet => outlet.Id == region), "NA funded demand cannot use the EU-only dealer outlet");
        RecordRivalFlagshipStockout(region, product, price / 100d, funded, 0, true, outlets);
        RecordRivalFlagshipStockout(region, product, price / 100d, funded, 0, true, outlets);
        check(regional.UnitMarketEvidence.ReadFirmStockout(product) is { Count: 1 } na && na.GetValueOrDefault(region) == 1 &&
            HardwareDealerStock(dealers, model, otherRegion) == 1 && blocked.Devices.Count == 0 &&
            regionalWallet.Payments.Count == paymentsBefore && DynamicMarket.Retail.Receipts.Count == receiptsBefore,
            "EU stock leaves one deduplicated NA shortage without changing inventory, payment, or ownership");

        dealers.Shelves.Add(new(alternate.Id, region, 1, price / 100d));
        alternate.Blueprint = new() { Form = IndustryDevice.Desktop,
            Preload = new("dm-probe-missing-os", 1, "dm-probe-wrong-hardware", OsDistributionChannel.Oem) };
        int rejectedDemand = DmRetailHardwareDemand(region, otherProduct, 0, price / 100d);
        var (rejected, _) = TakeLicensedDealerStock(dealers, alternate, null, otherProduct, vendor, region, region, rejectedDemand, 0);
        RecordRivalFlagshipStockout(region, otherProduct, price / 100d, rejectedDemand, 0, true,
            RivalHardwareDealerOutlets(dealers, alternate.Id));
        check(rejectedDemand == 1 && rejected == 0 && HardwareDealerStock(dealers, alternate, region) == 1 &&
            regional.UnitMarketEvidence.ReadFirmStockout(otherProduct) == null &&
            regionalWallet.Payments.Count == paymentsBefore && DynamicMarket.Retail.Receipts.Count == receiptsBefore,
            "reachable shelf rejected by preload leaves stock and does not create a physical shortage or payment");

        model.Blueprint = new() { Form = IndustryDevice.Desktop, Kernel = HardwareEngineeringKernel.Monitor };
        dealers.Shelves.Add(new(model.Id, region, 1, price / 100d));
        var restockOutlets = RivalHardwareDealerOutlets(dealers, model.Id);
        var (shipped, _) = TakeLicensedDealerStock(dealers, model, null, product, vendor, region, region, funded, 0);
        check(restockOutlets.Any(outlet => outlet.Id == region) && shipped == 1 &&
            HardwareDealerStock(dealers, model, region) == 0 && HardwareDealerStock(dealers, model, otherRegion) == 1 &&
            regional.UnitMarketEvidence.ReadFirmStockout(product)?.GetValueOrDefault(region) == 1,
            "reachable shelf draws only NA stock and stock movement alone does not clear the household shortage");
        BookDmRetailHardwarePayment(region, product, "dm-firm-na-regional-restock", shipped, price / 100d);
        DmRetailHardwareDelivered(region, product, "retail", shipped, price / 100d);
        regional.Retail.Closed = true;
        check(Read(product, regional.Month) == null && available - regionalWallet.Available(HouseholdUse.Hardware) == price &&
            regionalWallet.Payments.Count == paymentsBefore + 1 && DynamicMarket.Retail.Receipts.Count == receiptsBefore + 1,
            "same-month paid NA delivery clears the recorded shortage and debits once");
        SealDmFirmHardwareStockout(regional);
        CommitAndReload(regional.Month);

        DmCoreMonth Open(int month)
        {
            GameMonth = month;
            // Stockout evidence only reads the already-open household allowance.
            HouseholdFor(region, month);
            DynamicMarket.Enterprise.Begin(month, month - 1);
            DynamicMarket.Enterprise.Units.Month = month;
            DynamicMarket.Cohorts.Groups.Clear();
            DynamicMarket.CountryUnits = new();
            var active = new DmCoreMonth(month, 9107)
            {
                Retail = new DmRetailMonth
                {
                    Offers = new(StringComparer.Ordinal),
                    Pools = DmExposurePools.Freeze(9107, month, [])
                }
            };
            return DynamicMarketMonth = active;
        }

        DmCohortLayer Shortage(DmCoreMonth active, string destination, string country, string sku, string owner, int count, bool record = true)
        {
            string id = DmExposurePools.Key("firm-stockout-buyer", destination, sku, owner);
            var layer = new DmCohortLayer
            {
                Id = id, RootId = id, Count = count, WalletMinor = 1000,
                CashByUse = new DmUnitCashWallet(0, 1000, 0, 0), HouseholdSpans = [new(id, 0, count)]
            };
            var group = new DmCohortGroup
            {
                Id = id, EconomyId = country, ClassId = "2", PurposeId = "household", HardConstraintId = "opening-census",
                CurrencyId = DmRetailCurrency, Layers = [layer]
            };
            var offer = new DmRetailOffer(destination, sku, "hardware", DmExposureProductKind.Hardware, price)
            { DeviceId = sku, PlatformId = nameof(Platform.PC), VendorId = owner };
            DynamicMarket.Cohorts.Groups.Add(group);
            var all = DynamicMarket.Cohorts.Groups;
            DynamicMarket.CountryUnits = DmCountryUnits.Freeze(null, active.Month,
                all.GroupBy(g => g.EconomyId).Select(g => new DmCountryPopulationFrame(g.Key, g.Sum(x => x.Count), "firm-stockout-probe")),
                all.Select(g => new DmCountryPopulationEvidence(g.EconomyId, g.Layers.Single().HouseholdSpans.Single(),
                    DmCountryComputerAccess.WithoutComputer)));
            active.Retail.Offers.Add(offer.Key, offer);
            active.Retail.Managed.Add((destination, sku));
            active.Retail.Intents[(destination, sku)] = [new(new(group, layer), offer, count, 0)];
            if (record) RecordDmUnitHardwareStockout(destination, sku, price, count, 0);
            return layer;
        }

        IReadOnlyDictionary<string, long> Read(string sku, int month)
        {
            IReadOnlyDictionary<string, long> result = null;
            ReadDmFirmHardwareStockout(sku, month, ref result);
            return result;
        }

        void CommitEmpty(int month)
        {
            Open(month);
            DynamicMarketMonth = null;
            SealDmFirmHardwareStockout(null);
            CommitAndReload(month);
        }

        void CommitAndReload(int month)
        {
            DynamicMarket.Enterprise.Commit(month);
            DynamicMarketMonth = null;
            var loaded = JsonSerializer.Deserialize<DmEnterpriseState>(JsonSerializer.Serialize(DynamicMarket.Enterprise));
            loaded.Validate(month);
            DynamicMarket.Enterprise = loaded;
        }
    }
}
#endif
