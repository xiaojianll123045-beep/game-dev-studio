using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record FixF12EnterpriseAgreement(string Id, string SystemId, int MajorVersion, string HardwareId,
    string Region, long Seats, double AnnualSeatFee, int StartMonth, int EndMonth);

public sealed partial class OsProjectState
{
    [JsonInclude] public List<FixF12EnterpriseAgreement> EnterpriseAgreements { get; private set; } = new();
    [JsonInclude] public int LastCommercialMonth { get; internal set; } = -1;

    internal bool DueHonorsEnterpriseContracts(string id, int major, int? dueMonth) => !dueMonth.HasValue ||
        !EnterpriseAgreements.Any(agreement => agreement.SystemId == id && agreement.MajorVersion == major && agreement.EndMonth > dueMonth.Value);
}

public partial class GameManager
{
    private readonly record struct BareOsStockKey(string Owner, string Model, string Region, int ShipmentMonth,
        IndustryDevice Form, double Performance, double? MemoryMb, bool? Workstation);

    private static BareOsStockKey? BareOsStock(IndustryHardwareSystemSale row, int saleMonth) =>
        row.Month < saleMonth && row.Units > 0 && row.SystemId == null && row.MajorVersion == 0 &&
        row.EnterpriseAgreementId == null && row.OsInstallMonth == null && row.PriorInstallations.Count == 0 &&
        !string.IsNullOrEmpty(row.HardwareOwner)
            ? new(row.HardwareOwner, row.HardwareId, row.Region, row.Month, row.Form, row.Performance, row.MemoryMb, row.B06Workstation)
            : null;

    private static long OsPersonalStockDemand(long opening, long remaining, double retained, double share) =>
        Math.Min(remaining, (long)Math.Floor(opening * (share * FixF12OsRules.Balance.StockDemandRate * retained)));

    private static Dictionary<int, int[]> GroupBareOsStock(IEnumerable<int> indices, List<IndustryHardwareSystemSale> sales, int month) =>
        indices.Select(index => (Index: index, Key: BareOsStock(sales[index], month)))
            .Where(row => row.Key.HasValue).GroupBy(row => row.Key.Value)
            .Where(group => group.Count() > 1).Select(group => group.Select(row => row.Index).ToArray())
            .ToDictionary(indices => indices[0]);

    private void SettleF12OsDemand(IReadOnlyDictionary<(string Region, int Form), double> quotas,
        Action<MarketBuyer, OsMarketListing, RegionalMarketOrder> observeOrder = null, bool dynamicHouseholds = false)
    {
        if (OsProjects.LastCommercialMonth >= GameMonth) return;
        OsProjects.LastCommercialMonth = GameMonth;
        var studios = RivalResearchStudios();
        var products = OsProjects.Products.Where(product => product.CompanyId == ProductResearchCompany ||
            studios.TryGetValue(product.CompanyId, out var owner) && owner.IsOperating).ToArray();
        if (products.Length == 0) return;
        var makers = MarketRivals.Firms.SelectMany(firm => firm.ShippedModels.Keys.Select(model =>
                (Id: RivalMarketModelId(firm.Name, model), Owner: RivalTechCompany(firm.Name))))
            .Concat(Hardware.Products.Select(model => (Id: RivalHardwareId(model), Owner: ProductResearchCompany)))
            .DistinctBy(model => model.Id).ToDictionary(model => model.Id, model => model.Owner, StringComparer.Ordinal);
        var cuts = makers.Keys.ToDictionary(EngineeringCutId, id => id, StringComparer.Ordinal);
        var sales = HardwareDevelopment.HardwareSystemSales;
        var balance = FixF12OsRules.Balance;
        OsProjects.OemAgreements.RemoveAll(agreement => agreement.EndMonth <= GameMonth);
        RenewF12OsAgreements(products, studios);
        var openAgreements = OsProjects.EnterpriseAgreements.Where(contract => contract.EndMonth > GameMonth)
            .Select(contract => contract.Id).ToHashSet(StringComparer.Ordinal);
        int count = sales.Count;
        var openingUnits = sales.Select(batch => batch.Units).ToArray();
        var workstationModels = B06WorkstationModels();
        var ecosystem = new EcosystemCatalog(this, GameMonth);
        var installed = ReadEcosystemInstallBase(GameMonth);
        var inventory = Enumerable.Range(0, count).Where(index => sales[index].Month <= GameMonth && sales[index].Units > 0)
            .GroupBy(index => (sales[index].Region, Form: B06OsPool(sales[index], workstationModels))).ToArray();
        foreach (var area in inventory.OrderBy(group => group.Key.Region, StringComparer.Ordinal).ThenBy(group => group.Key.Form))
        {
            string region = area.Key.Region;
            int form = area.Key.Form;
            double newUnits = area.Where(index => sales[index].Month == GameMonth && sales[index].SystemId == null).Sum(index => (double)openingUnits[index]);
            double newBudget = form switch
            {
                3 or 4 => newUnits,
                >= 0 and <= 2 => Math.Min(newUnits, quotas.GetValueOrDefault((region, form))),
                _ => 0
            };
            double business = form == 3 ? balance.ServerBusinessShare : form == 4 ? balance.EmbeddedBusinessShare : balance.BusinessShare;
            double personal = form is 3 or 4 ? 0 : balance.PersonalShare;
            double oem = form is 3 or 4 ? 1 - business : balance.OemShare;
            foreach (var (buyer, share) in new[] { (MarketBuyer.Manufacturer, oem), (MarketBuyer.SoftwarePersonal, personal), (MarketBuyer.LargeBusiness, business) })
            {
                if (share <= 0) continue;
                var listings = new List<OsMarketListing>();
                var capacity = new Dictionary<int, long>();
                Dictionary<int, int[]> grouped = buyer == MarketBuyer.SoftwarePersonal ? GroupBareOsStock(area, sales, GameMonth) : new();
                var followers = grouped.Values.SelectMany(indices => indices.Skip(1)).ToHashSet();
                foreach (int index in area)
                {
                    if (followers.Contains(index)) continue;
                    var batch = sales[index];
                    string target = makers.ContainsKey(batch.HardwareId) ? batch.HardwareId : cuts.GetValueOrDefault(batch.HardwareId);
                    if (target == null || !makers.TryGetValue(target, out string maker)) continue;
                    if (batch.EnterpriseAgreementId != null && openAgreements.Contains(batch.EnterpriseAgreementId)) continue;
                    bool fresh = batch.Month == GameMonth && batch.SystemId == null;
                    if (!fresh && (buyer == MarketBuyer.Manufacturer || GameMonth - (batch.OsInstallMonth ?? batch.Month) < balance.UpgradeWaitMonths && batch.SystemId != null)) continue;
                    double retained = MarketDeviceLife.Retention(MarketForm(batch.Form), 0, GameMonth - batch.Month);
                    if (retained <= 0) continue;
                    bool oldEnded = OsProjects.FindProduct(batch.SystemId)?.FindVersion(batch.MajorVersion)?.SupportEndedMonth <= GameMonth;
                    bool expiredContract = batch.EnterpriseAgreementId != null;
                    double rate = batch.SystemId == null ? balance.StockDemandRate : oldEnded || expiredContract ? balance.MigrationDemandRate : balance.UpgradeDemandRate;
                    double fraction = fresh ? share * (newUnits <= 0 ? 0 : newBudget / newUnits) : share * rate * retained;
                    grouped.TryGetValue(index, out var members);
                    long budget = members != null
                        ? OsPersonalStockDemand(members.Sum(i => openingUnits[i]), members.Sum(i => sales[i].Units), retained, share)
                        : buyer == MarketBuyer.SoftwarePersonal && BareOsStock(batch, GameMonth).HasValue
                            ? OsPersonalStockDemand(openingUnits[index], batch.Units, retained, share)
                            : Math.Min(batch.Units, (long)Math.Floor(openingUnits[index] * fraction));
                    if (budget <= 0) continue;
                    var board = OsHardwareBlueprint(target);
                    foreach (var product in products)
                    foreach (var version in product.Versions.Where(version => version.ReleasedMonth <= GameMonth))
                    {
                        string supported = OsHardwareTargetId(product, version.Major, target);
                        if (!OsSupportsHardware(product, version.Major, target, board)) continue;
                        bool same = product.Id == batch.SystemId;
                        bool upgrade = same && version.Major > batch.MajorVersion;
                        // Active users may switch vendors at a normal upgrade opportunity. A cheap new
                        // licence still has to overcome setup and the value of the old application library.
                        if (batch.SystemId != null && same && !upgrade &&
                            !(version.Major == batch.MajorVersion && expiredContract && buyer == MarketBuyer.LargeBusiness)) continue;
                        var offer = product.OfferFor(version);
                        string distributor = buyer == MarketBuyer.Manufacturer ? maker : product.CompanyId;
                        foreach (var channel in OsBuyerChannels(buyer))
                        {
                            var market = new PressureMarketKey(region, MarketForm(batch.Form).ToString(), "system");
                            var quote = QuoteOsChannel(product, version.Major, supported, distributor, channel, market, GameMonth, board);
                            if (quote == null || !MarketOsChannelOpen(product, studios, channel, region)) continue;
                            if (channel == OsDistributionChannel.Oem && quote.Contract == null && !quote.SpecialAccess &&
                                maker != ProductResearchCompany && maker != product.CompanyId &&
                                (HardwareCompanyStudio(maker) ?? studios.GetValueOrDefault(maker)) is { } buyerStudio &&
                                !AcceptsCommercialAlliance(CompetitorCompanyId(buyerStudio.Name), GameMonth, "oem")) continue;
                            if (channel == OsDistributionChannel.Enterprise && budget < balance.EnterpriseMinimumSeats) continue;
                            if (channel == OsDistributionChannel.Enterprise && (version.ScheduledSupportEndMonth ?? int.MaxValue) < GameMonth + balance.EnterpriseMonths) continue;
                            double price = channel == OsDistributionChannel.Enterprise ? quote.UnitFee * (1 - balance.EnterpriseDiscount)
                                : channel == OsDistributionChannel.Retail && upgrade ? offer.UpgradeFee ?? quote.UnitFee * balance.UpgradeDiscount : quote.UnitFee;
                            listings.Add(new(product.Id, supported, distributor, channel, balance.OsFairPrice, 0, 1, MarketForm(batch.Form),
                                batch.HardwareId, budget, version.Major, price, index)
                            {
                                IncumbentSystem = batch.SystemId,
                                IncumbentMajor = batch.MajorVersion,
                                HasOemPlacement = quote.Contract != null || quote.SpecialAccess
                            });
                            capacity.TryAdd(index, budget);
                        }
                    }
                }
                double demand = capacity.Values.Sum(units => (double)units);
                if (demand <= 0) continue;
                long Fulfill(OsMarketListing listing, string areaId, MarketBuyer group, int month, RegionalMarketOrder order)
                {
                    observeOrder?.Invoke(buyer, listing, order);
                    int index = listing.BatchIndex;
                    grouped.TryGetValue(index, out var members);
                    long remaining = members == null ? sales[index].Units : members.Sum(i => sales[i].Units);
                    long units = FulfillF12OsOrder(listing, areaId, month, order, Math.Min(capacity[index], remaining), sales[index], studios,
                        members, members == null ? null : member => {
                            var source = sales[member];
                            double retained = MarketDeviceLife.Retention(MarketForm(source.Form), 0, month - source.Month);
                            return Math.Min(source.Units, (long)Math.Floor(openingUnits[member] * (business * balance.StockDemandRate * retained)));
                        }, dynamicHouseholds && buyer == MarketBuyer.SoftwarePersonal &&
                            DmRetailManaged(areaId, DmOsSku(listing.SystemId, listing.Major)));
                    capacity[index] -= units;
                    if (members == null && units > 0) sales[index] = sales[index] with { Units = sales[index].Units - units };
                    return units;
                }
                if (dynamicHouseholds && buyer == MarketBuyer.SoftwarePersonal)
                {
                    var managed = listings.Where(listing => DmRetailManaged(region, DmOsSku(listing.SystemId, listing.Major))).ToArray();
                    if (managed.Length == 0)
                        SettleOsRegionWithEcosystem(region, form, buyer, GameMonth, demand, listings, Fulfill,
                            independentDemand: true, ecosystem: ecosystem, installed: installed, cohortDemand: capacity);
                    else
                    {
                        var actual = CloseDmOsHouseholdRegion(region, demand, managed, capacity, Fulfill);
                        var legacy = listings.Where(listing => !DmRetailManaged(region, DmOsSku(listing.SystemId, listing.Major))).ToArray();
                        if (legacy.Length > 0)
                            SettleOsRegionWithEcosystem(region, form, buyer, GameMonth, capacity.Values.Sum(units => (double)units),
                                legacy, Fulfill, independentDemand: true, ecosystem: ecosystem, installed: installed, cohortDemand: capacity);
                        string key = FormattableString.Invariant($"{region}/{form}/{buyer}");
                        var old = OsProjects.RegionalMarketMonths.GetValueOrDefault(key);
                        if (old?.Month == GameMonth) actual.AddRange(old.Adoptions);
                        OsProjects.RegionalWait.Remove(key);
                        OsProjects.RegionalMarketMonths[key] = new(GameMonth, region, form, buyer.ToString(), demand,
                            actual.Select(row => row with { Share = row.Units / demand }).ToArray());
                    }
                }
                else SettleOsRegionWithEcosystem(region, form, buyer, GameMonth, demand, listings, Fulfill,
                    independentDemand: true, ecosystem: ecosystem, installed: installed, cohortDemand: capacity);
            }
        }
        sales.RemoveAll(batch => batch.Units == 0);
    }

    private static OsDistributionChannel[] OsBuyerChannels(MarketBuyer buyer) => buyer switch
    {
        MarketBuyer.Manufacturer => [OsDistributionChannel.FirstPartyPreinstall, OsDistributionChannel.Oem, OsDistributionChannel.OpenSource],
        MarketBuyer.LargeBusiness => [OsDistributionChannel.Enterprise, OsDistributionChannel.OpenSource],
        _ => [OsDistributionChannel.Retail, OsDistributionChannel.OpenSource]
    };

    private bool MarketOsChannelOpen(OsProduct product, IReadOnlyDictionary<string, AIStudio> studios, OsDistributionChannel channel, string region)
    {
        if (channel is not (OsDistributionChannel.Retail or OsDistributionChannel.Enterprise)) return true;
        var studio = studios.GetValueOrDefault(product.CompanyId);
        if (studio == null && product.CompanyId != ProductResearchCompany) return false;
        string home = studio == null ? HomeRegion : StudioOfficeRegion(studio) ?? HomeRegion;
        string owner = B04SoftwareChannelOwner(studio);
        return owner != null && MarketChannelOpen(owner, MarketChannelKind.Software, region, GameMonth, home);
    }

    private long FulfillF12OsOrder(OsMarketListing listing, string region, int month, RegionalMarketOrder order, long capacity,
        IndustryHardwareSystemSale batch, IReadOnlyDictionary<string, AIStudio> studios, int[] bareStockMembers = null,
        Func<int, long> businessReserve = null, bool dynamicHousehold = false)
    {
        var balance = FixF12OsRules.Balance;
        var product = OsProjects.FindProduct(listing.SystemId);
        var market = new PressureMarketKey(region, listing.DeviceForm.ToString(), "system");
        var board = OsHardwareBlueprint(batch.HardwareId);
        var quote = QuoteOsChannel(product, listing.Major, listing.HardwareId, listing.DistributorId, listing.Channel, market, month, board);
        if (quote == null) return 0;
        string payee = quote.Supplier;
        var studio = payee == ProductResearchCompany ? null : PressureStudio(payee) ?? studios.GetValueOrDefault(payee);
        if (payee != ProductResearchCompany && studio == null) return 0;
        double fee = listing.Channel == OsDistributionChannel.Oem ? quote.UnitFee : listing.Price ?? quote.UnitFee;
        long unitMinor = (long)EcoTechCheckout.RetailCents(1, fee);
        if (dynamicHousehold) fee = unitMinor / 100d;
        long units = Math.Min(capacity, (long)Math.Floor(order.Units));
        bool enterprise = listing.Channel == OsDistributionChannel.Enterprise;
        if (enterprise && units < balance.EnterpriseMinimumSeats || units <= 0) return 0;
        bool paidOem = listing.Channel == OsDistributionChannel.Oem && listing.DistributorId != product.CompanyId;
        var payer = paidOem && listing.DistributorId != ProductResearchCompany
            ? HardwareCompanyStudio(listing.DistributorId) ?? studios.GetValueOrDefault(listing.DistributorId) : null;
        if (paidOem && listing.DistributorId != ProductResearchCompany && payer == null) return 0;
        if (paidOem)
        {
            double cash = payer == null ? (double)_res.AvailableForBank(decimal.MaxValue) : (double)payer.Wallet.Available;
            if (fee > 0) units = (long)Math.Min(units, Math.Floor(Math.Max(0, cash) / fee));
            long low = 0, high = units;
            while (low < high) {
                long candidate = low + (high - low - 1) / 2 + 1;
                if (QuoteOsBatch(quote, market, month, candidate, fee, out _, out _) <= (decimal)cash)
                    low = candidate;
                else high = candidate - 1;
            }
            units = low;
        }
        bool household = listing.Channel == OsDistributionChannel.Retail && fee > 0;
        long requested = units;
        if (household)
            units = EcoTechCheckout.Limit(units, HouseholdAvailableCents(region, month, HouseholdUse.Software),
                count => dynamicHousehold ? count * (decimal)unitMinor : EcoTechCheckout.RetailCents(count, fee));
        string id = FormattableString.Invariant($"regional/{month}/{listing.Id}");
        if (units == 0 && requested > 0) ObserveHouseholdDenial(region, month, HouseholdUse.Software, "os:" + id, requested, (long)EcoTechCheckout.RetailCents(1, fee));
        if (units <= 0) return 0;
        if (!RecordOsInstallBatch(product.Id, listing.Major, listing.HardwareId, month, id, listing.DistributorId, listing.Channel,
            market, units, out double royalty, Pay, fee, board)) return 0;
        if (requested > units) ObserveHouseholdDenial(region, month, HouseholdUse.Software, "os:" + id, requested - units, (long)EcoTechCheckout.RetailCents(1, fee));
        if (household)
            ChargeHousehold(region, month, HouseholdUse.Software, "os:" + id,
                dynamicHousehold ? checked(units * unitMinor) : (long)EcoTechCheckout.RetailCents(units, fee));
        if (paidOem && payee == product.CompanyId && units >= balance.OemAgreementMinimumUnits &&
            month == GameMonth)
            SignOsOemAgreement(product.Id, listing.Major, listing.HardwareId, listing.DistributorId, market, board);
        if (royalty > 0)
        {
            BookPressureRevenue(payee, market, royalty);
            if (payee == ProductResearchCompany) _res.EarnMoney((float)royalty, "engine_license", product.Name, "industry.os.cash.oem");
            else ReceiveStudioRevenue(studio, (float)royalty, StudioCashKind.Royalty, id);
            B06RecordOsLicenseReceipt(product, product.FindVersion(listing.Major), studio, royalty);
#if DEBUG
            EcoTechObserve(month, new { kind = "receipt", month, companyId = payee, region, channel = listing.Channel.ToString(),
                product.Id, listing.HardwareId, batch.HardwareOwner, shipment = batch.Month, units, royalty });
#endif
        }
        if (enterprise) OsProjects.EnterpriseAgreements.Add(new(id, product.Id, listing.Major, listing.HardwareId,
            region, units, fee, month, month + balance.EnterpriseMonths));
        var sales = HardwareDevelopment.HardwareSystemSales;
        if (bareStockMembers == null)
            sales.Add(batch.WithInstall(product.Id, listing.Major, month, units, enterprise ? id : null));
        else
        {
            // License and royalty settle once for the market order. Scatter the resulting installs
            // across original receipt indices without a second market decision or a second rounding.
            long remaining = units;
            var assignedByMember = new long[bareStockMembers.Length];
            // Preserve the later business buyer's per-receipt capacity when scattering personal installs.
            for (int pass = 0; pass < 2 && remaining > 0; pass++)
                for (int i = 0; i < bareStockMembers.Length && remaining > 0; i++)
                {
                    int index = bareStockMembers[i];
                    long available = sales[index].Units - assignedByMember[i] - (pass == 0 ? businessReserve(index) : 0);
                    long assigned = Math.Min(remaining, Math.Max(0, available));
                    assignedByMember[i] += assigned;
                    remaining -= assigned;
                }
            for (int i = 0; i < bareStockMembers.Length; i++)
            {
                long assigned = assignedByMember[i];
                if (assigned == 0) continue;
                int index = bareStockMembers[i];
                var source = sales[index];
                sales[index] = source with { Units = source.Units - assigned };
                sales.Add(source.WithInstall(product.Id, listing.Major, month, assigned, null));
            }
        }
        return units;

        bool Pay(double amount)
        {
            if (!paidOem || amount == 0) return true;
            if (payer == null) return _res.PostExactCorporateCash(-(decimal)amount, "engine_license", "industry.os.cash.oem");
            payer.PostCash(-amount, StudioCashKind.Royalty, id, exact: -(decimal)amount);
            return true;
        }
    }

    private void RenewF12OsAgreements(OsProduct[] products, IReadOnlyDictionary<string, AIStudio> studios)
    {
        var balance = FixF12OsRules.Balance;
        var sales = HardwareDevelopment.HardwareSystemSales;
        var cohorts = Enumerable.Range(0, sales.Count).Where(index => sales[index].EnterpriseAgreementId != null)
            .ToLookup(index => sales[index].EnterpriseAgreementId);
        var agreements = OsProjects.EnterpriseAgreements;
        for (int index = agreements.Count - 1; index >= 0; index--)
        {
            var agreement = agreements[index];
            if (agreement.EndMonth > GameMonth) continue;
            var product = Array.Find(products, product => product.Id == agreement.SystemId);
            var version = product?.FindVersion(agreement.MajorVersion);
            int[] covered = cohorts[agreement.Id].ToArray();
            var market = new PressureMarketKey(agreement.Region, covered.Length == 0 ? "" : MarketForm(sales[covered[0]].Form).ToString(), "system");
            if (agreement.EndMonth == GameMonth && version is { OnSale: true, SupportEndedMonth: null } &&
                (version.ScheduledSupportEndMonth ?? int.MaxValue) >= GameMonth + balance.EnterpriseMonths &&
                F24OsUnitFee(product, version.Major, agreement.HardwareId, product.CompanyId, OsDistributionChannel.Enterprise, market, GameMonth) is double price &&
                MarketOsChannelOpen(product, studios, OsDistributionChannel.Enterprise, agreement.Region) &&
                (!product.UsesHardwareProfile || product.QualityOnHardware(agreement.HardwareId, agreement.MajorVersion, GameMonth) is { } quality &&
                    quality.Security >= balance.BusinessSecurityFloor && quality.Stability >= balance.BusinessStabilityFloor))
            {
                double active = covered.Sum(index => sales[index].Units * MarketDeviceLife.Retention(MarketForm(sales[index].Form), 0,
                    GameMonth - sales[index].Month));
                long seats = (long)Math.Floor(Math.Min(agreement.Seats, active) * balance.EnterpriseRenewalRate);
                if (seats >= balance.EnterpriseMinimumSeats)
                {
                    double fee = price * (1 - balance.EnterpriseDiscount);
                    string renewalId = FormattableString.Invariant($"{agreement.Id}/renew/{GameMonth}");
                    double share = seats / active;
                    foreach (int batchIndex in covered)
                    {
                        var row = sales[batchIndex];
                        long retained = Math.Clamp((long)Math.Round(row.Units * share), 0, row.Units);
                        sales[batchIndex] = row with { Units = row.Units - retained };
                        if (retained > 0) sales.Add(row with { Units = retained, EnterpriseAgreementId = renewalId });
                    }
                    agreements[index] = agreement with { Id = renewalId, Seats = seats, AnnualSeatFee = fee,
                        StartMonth = GameMonth, EndMonth = GameMonth + balance.EnterpriseMonths };
                    var studio = studios.GetValueOrDefault(product.CompanyId);
                    CreditF12Os(product, studio, seats * fee, renewalId);
                    if (product.CompanyId == ProductResearchCompany || studio != null)
                    {
                        BookPressureRevenue(product.CompanyId, market, seats * fee);
                        B06RecordOsLicenseReceipt(product, version, studio, seats * fee);
                    }
                    continue;
                }
            }
            agreements.RemoveAt(index);
        }
    }

    private void CreditF12Os(OsProduct product, AIStudio studio, double fee, string id, string cashReason = "industry.os.cash.oem")
    {
        if (fee <= 0) return;
        if (product.CompanyId == ProductResearchCompany) _res.EarnMoney((float)fee, "engine_license", product.Name, cashReason);
        else if (studio != null) ReceiveStudioRevenue(studio, (float)fee, StudioCashKind.Royalty, id);
    }
}
