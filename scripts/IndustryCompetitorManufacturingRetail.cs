using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed partial class RegionalShelf
    {
        internal readonly List<(string Model, EmpireRegionMarket Area, int Units, int Form, MarketDeviceForm DeviceForm)> CompetitorSales = new();
    }

    private double CurrentCompetitorShelfPrice(IndustryRivalFirm f) =>
        f.Manufacturing?.Clearance is {} offer && offer.Month == GameMonth && offer.Model == f.ModelQuarter + 1 ?
            Math.Min(f.Price, offer.Price) : f.Price;

    private double ShelfPrice(IndustryRivalFirm f, IndustryHardwareProduct p) => f.AcquiredPlayerHardware ? p.Blueprint.Price :
        p.Id == f.ModelQuarter + 1 ? CurrentCompetitorShelfPrice(f) :
        Math.Min(f.Price, p.Blueprint.Price * FactoryRules.Value.ClearanceFloorShare);

    private void ProtectCompetitorShelves(IndustryRivalFirm f, AIStudio studio)
    {
        var s = f.Manufacturing;
        s.Dealers.Protect((id, _) => ShelfPrice(f, s.Models.Find(p => p.Id == id)));
        double payment = Math.Min(s.Dealers.ProtectionDue, Math.Max(0, studio.Money));
        if (PayFactory(studio, payment)) { s.Dealers.ProtectionDue -= payment; s.Dealers.ProtectionPaid += payment; }
    }

    private static void RemoveFactoryStock(IndustryHardwareProduct model, int units) => IndustryHardwareMarkets.RemoveStock(model, units);

    private void StockCompetitorDealers(IndustryRivalFirm f, IndustryHardwareProduct current, AIStudio studio)
    {
        var s = f.Manufacturing;
        var regions = IndustryDistributionState.Regions;
        var needs = new int[regions.Count];
        for (int i = 0; i < regions.Count; i++) {
            int sold = s.RegionalSales.GetValueOrDefault(regions[i]) - s.CutSalesByRegion.GetValueOrDefault(regions[i]);
            int held = s.Dealers.Shelves.Where(l => l.Region == regions[i]).Sum(l => l.Units);
            needs[i] = Math.Max(0, (int)Math.Ceiling(sold * FactoryRules.Value.DealerCoverMonths / 3d) - held);
        }
        var allocations = AllocateCompetitorStock(needs, current.Inventory, GameMonth);
        for (int i = 0; i < regions.Count; i++) {
            int fill = allocations[i];
            if (fill == 0) continue;
            double monthlyPayroll = (double)studio.MonthlyStaffCost;
            var plan = studio.Money < monthlyPayroll * FixF13DealerTerms.Months(regions[i], FixF13DealerPlan.Standard)
                ? FixF13DealerPlan.Immediate : FixF13DealerPlan.Standard;
            int sold = s.RegionalSales.GetValueOrDefault(regions[i]) - s.CutSalesByRegion.GetValueOrDefault(regions[i]);
            DeliverLicensedHardware(s.Dealers, current, studio, RivalRegionalModel(f, current), RivalTechCompany(f.Name),
                regions[i], fill, ShelfPrice(f, current), plan, sold / 3d);
        }
    }

    // Largest remainders conserve both physical stock and orders. Only equal remainders rotate priority.
    internal static int[] AllocateCompetitorStock(int[] orders, int stock, int sequence)
    {
        long total = orders.Sum(n => (long)n);
        int units = (int)Math.Min(stock, total);
        var shares = new int[orders.Length];
        if (units == 0) return shares;
        var remainders = new long[orders.Length];
        for (int i = 0; i < orders.Length; i++) {
            long weighted = (long)units * orders[i];
            shares[i] = (int)(weighted / total);
            remainders[i] = weighted % total;
        }
        int left = units - shares.Sum();
        foreach (int i in Enumerable.Range(0, orders.Length).OrderByDescending(i => remainders[i])
            .ThenBy(i => (i + sequence) % orders.Length).Take(left)) shares[i]++;
        return shares;
    }

    private List<RegionalQuota> QuoteRivalGlobalRetail(RivalRetailSku sku, string offer, int orders)
    {
        string home = BankArea(sku.Firm.Name).ToString();
        var rows = new List<RegionalQuota>();
        if (sku.ListFlagship && offer == sku.Flagship.Id) {
            var stock = sku.Firm.Manufacturing.Dealers.Shelves;
            var regions = OpeningRegionalRules.Regions.Where(r => stock.Any(l => l.Device == sku.Product.Id && l.Region == r.Id && l.Units > 0) &&
                HardwareSafetyMarketOpen(sku.Product, r.Id, sku.Firm)).ToArray();
            if (regions.Length > 0) {
                var item = new ChannelItem(offer, sku.Product.Name, sku.Product.Blueprint.Form.ToString(),
                    sku.Quote.Retail, .75, 0, Device:sku.Product);
                var demand = AllocateCompetitorStock(regions.Select(r => IndustryDistributionMarket.Orders(
                    RegionTraffic(r, item), item.Appeal, 1, r.Power, 0)).ToArray(), orders, GameMonth);
                for (int i = 0; i < regions.Length; i++)
                    if (demand[i] > 0) rows.Add(new(null, demand[i], regions[i].Id));
            }
        }
        int remaining = orders - rows.Sum(q => q.Units);
        int homeRow = rows.FindIndex(q => q.Region == home);
        if (HardwareSafetyMarketOpen(sku.Product, home, sku.Firm)) {
            if (homeRow >= 0) rows[homeRow] = rows[homeRow] with { Units = rows[homeRow].Units + remaining };
            else if (remaining > 0 || rows.Count == 0) rows.Add(new(null, remaining, home));
        }
        return rows;
    }

    private void CloseCompetitorRetail(IndustryRivalFirm f, AIStudio studio, RegionalShelf regional, string offer, int orders)
    {
        var product = FactoryModel(f);
        if (product == null || !f.Manufacturing.Models.Contains(product) || !regional.Quotas.ContainsKey(offer) || RivalSkuId(f, product) != offer) return;
        var sku = QuoteRivalSku(f, product, studio, studio.Fans, RivalSoftwareCatalog(f), true, false);
        CloseCompetitorRetail(f, studio, regional, [sku], Math.Clamp(orders, 0, regional.Orders(offer)));
    }

    private void CloseCompetitorRetail(IndustryRivalFirm f, AIStudio studio, RegionalShelf regional, IEnumerable<RivalRetailSku> listings,
        int? quotedFlagshipOrders = null)
    {
        var book = FactoryBook(f);
        if (book.MarketMonth >= GameMonth) return;
#if DEBUG
        var retailCash = MarkFactoryCash(studio, book);
#endif
        // A legacy book recorded its quarterly cash close in MarketMonth. Preserve that date before the first monthly sale.
        if (book.QuarterCloseMonth == null && book.Quarter >= 0 && book.MarketMonth >= 0)
            book.QuarterCloseMonth = book.MarketMonth;
        double opening = studio.Money;
        book.RegionalSales.Clear();
        book.CutSalesByRegion.Clear();
        book.CutOrders = 0;
        ProtectCompetitorShelves(f, studio);
        double collected = F21CollectDealerInvoices(book.Dealers, studio);
        book.Dealers.LastClose = GameMonth;
        if (collected > 0) ReceiveStudioRevenue(studio, (float)collected, StudioCashKind.Hardware, "dealer-invoices");
        var receipts = new List<CompetitorRetailReceipt>();
        foreach (var sku in listings) {
            bool frozen = ScopedDiplomacyInjunction(f.Name, SampleReceiptId(PatentParty(f.Name), sku.Product.Id - 1, "hardware"));
            double demandFactor = frozen ? 1 - DipRule("freezeSalesLoss") : 1;
            var sale = SettleRivalSku(sku, regional, studio, demandFactor, quotedFlagshipOrders);
            int cutUnits = sku.Product.BinBook.Months.GetValueOrDefault(GameMonth)?.Sold ?? 0;
            receipts.Add(new(sku.Product.Id, sale.Orders, sale.Units, sale.CutOrders, cutUnits, sale.HardwareGross,
                IndustryHardwareMarkets.SettledBasis(sku.Product, sale)));
        }
        book.RecentRetail.RemoveAll(r => r.Month <= GameMonth - 3);
        CheckFieldDefect(book.Models, MarketRivals.Seed ^ IndustryReplay.StudioKey(f.Name).Aggregate(0, (hash, c) => unchecked(hash * 31 + c)), false);
        double afterSales = book.Models.Sum(p => p.F13Service.Retail.Where(b => b.Month == GameMonth).Sum(b => b.WarrantyReserve) +
            p.F13Service.Repairs.Where(r => r.Month == GameMonth).Sum(r => r.Paid));
        book.RecentRetail.Add(new(GameMonth, receipts, new(book.RegionalSales), new(book.CutSalesByRegion), afterSales));
        book.RegionalSales.Clear();
        book.CutSalesByRegion.Clear();
        foreach (var month in book.RecentRetail) {
            foreach (var (region, units) in month.Regions) book.RegionalSales[region] = book.RegionalSales.GetValueOrDefault(region) + units;
            foreach (var (region, units) in month.CutRegions) book.CutSalesByRegion[region] = book.CutSalesByRegion.GetValueOrDefault(region) + units;
        }
        double overhead = CompetitorQuarterlyFactoryExpense(f) / 3;
        if (overhead > 0) studio.PostCash(-overhead, StudioCashKind.Expense, "factory-overhead");
        book.Models.RemoveAll(p => !f.AcquiredPlayerHardware && p.Id != f.ModelQuarter + 1 && p.Inventory == 0 && p.InTransit.Count == 0 &&
            p.BinBook.Stock == 0 && p.BinBook.Pending.Count == 0 && p.BinBook.Months.Count == 0 && !book.Dealers.Shelves.Any(l => l.Device == p.Id) &&
            p.F13Components.Contracts.Count == 0 && p.F13Components.Memory == 0 && p.F13Components.Media == 0 &&
            p.F13Service.Incident == null && p.F13Service.Liability <= 0 && p.F13Service.Retail.Count == 0 && p.F13Service.OlderUnits == 0);
        var period = book.RecentRetail.SelectMany(r => r.Products).ToArray();
        book.Sales = f.LastOrders = period.Sum(r => r.Units);
        book.RetailOrders = period.Sum(r => r.Orders);
        book.CutOrders = period.Sum(r => r.CutOrders);
        f.EntrantRetailMonth = book.MarketMonth = GameMonth;
        f.EntrantRetailGross = period.Sum(r => r.Gross) + book.Dealers.F13Wholesale.Where(r => r.Month > GameMonth - 3).Sum(r => r.Revenue);
        f.EntrantRetailCost = period.Sum(r => r.Basis) + book.Dealers.F13Wholesale.Where(r => r.Month > GameMonth - 3).Sum(r => r.Basis) +
            book.Dealers.F13BadDebts.Where(r => r.Month > GameMonth - 3).Sum(r => r.Amount) + book.RecentRetail.Sum(r => r.AfterSales);
        book.QuarterCash += studio.Money - opening;
        if (book.Quarter < RivalQuarter) {
            RecordFrontierStandardShipment(f);
            book.Quarter = RivalQuarter;
            book.QuarterCloseMonth = GameMonth;
            book.ClosedCash = book.QuarterCash;
            book.QuarterCash = 0;
        }
#if DEBUG
        ObserveFactoryCash(retailCash, f, null, "retail", studio, book);
#endif
    }

    private IndustryHardwareSale SettleRivalSku(RivalRetailSku sku, RegionalShelf regional, AIStudio studio, double demandFactor, int? quotedFlagshipOrders)
    {
        var f = sku.Firm;
        var p = sku.Product;
        var board = p.Blueprint;
        string hardwareId = RivalRegionalModel(f, p);
        string owner = RivalTechCompany(f.Name);
        bool commercial = IndustryCommercialEdition(board);
        var dealers = f.Manufacturing.Dealers;
        int Orders(string id) => (int)(CourtDemand(board.Form, regional.Orders(id)) * demandFactor);
        var sale = new IndustryHardwareSale { Month = GameMonth, Orders = quotedFlagshipOrders ?? (sku.ListFlagship ? Orders(sku.Flagship.Id) : 0) };
        var quotas = sku.ListFlagship ? regional.Quotas[sku.Flagship.Id] : new List<RegionalQuota>();
        var demand = AllocateCompetitorStock(quotas.Select(q => q.Units).ToArray(), sale.Orders, 0);
        for (int i = 0; i < demand.Length; i++)
            if (quotas[i].Area != null) demand[i] = DmRetailHardwareDemand(quotas[i].Region, hardwareId, demand[i], sku.Quote.Retail);
        var remaining = (int[])demand.Clone();
        var shelf = new int[quotas.Count];
        var outlets = RivalHardwareDealerOutlets(dealers, p.Id);
        bool dealerAllocation = dealers.Shelves.Any(lot => lot.Device == p.Id && lot.Units > 0);
#if DEBUG
        string annualId = TracedAnnualFactory(f);
        var stockBefore = annualId == null ? null : DmAnnualRuntimeStock(p, dealers);
        ObserveAnnualHardwareRetailEntry(hardwareId, p, dealers, quotas);
        for (int i = 0; i < quotas.Count; i++)
            if (DmHardwareChannel(hardwareId, quotas[i].Region) is { } trace && trace.Quote.VendorId == owner)
                trace.DealerSkip = outlets.Any(outlet => outlet.Id == quotas[i].Region) ? null : "destination_not_in_outlets";
#endif
        foreach (var dest in outlets) {
            int i = quotas.FindIndex(q => q.Region == dest.Id);
            if (i < 0) continue;
            var (source, imports) = GrayOrders(dest, outlets, remaining[i]);
#if DEBUG
            if (imports <= 0 && DmHardwareChannel(hardwareId, dest.Id) is { } trace && trace.Quote.VendorId == owner)
                trace.GraySkip = remaining[i] <= 0 ? "no_remaining_demand" : "no_gray_allocation";
#endif
            var (gray, _) = imports > 0 ? TakeLicensedDealerStock(dealers, p, studio, hardwareId, owner, source.Id, dest.Id,
                imports, ShelfPrice(f, p) * RegionPrice(source.Id)) : default;
            var (local, _) = TakeLicensedDealerStock(dealers, p, studio, hardwareId, owner, dest.Id, dest.Id, remaining[i] - gray, 0);
            shelf[i] = gray + local;
            remaining[i] -= shelf[i];
        }
        var direct = AllocateCompetitorStock(remaining, p.Inventory, 0);
#if DEBUG
        for (int i = 0; i < direct.Length; i++)
            if (DmHardwareChannel(hardwareId, quotas[i].Region) is { } trace && trace.Quote.VendorId == owner)
            {
                trace.DirectQuota = quotas[i].Units;
                trace.DirectFree = p.Inventory;
                trace.DirectAllocated = direct[i];
                if (direct[i] == 0) trace.DirectSkip = remaining[i] == 0 ? "no_remaining_demand" :
                    p.Inventory == 0 ? "no_factory_inventory" : "no_destination_allocation";
            }
#endif
        for (int i = 0; i < demand.Length; i++)
            if (quotas[i].Area != null && demand[i] > direct[i])
                RecordRivalFlagshipStockout(quotas[i].Region, hardwareId, sku.Quote.Retail, demand[i], direct[i],
                    dealerAllocation, outlets);
#if DEBUG
        for (int i = 0; i < demand.Length; i++)
            if (quotas[i].Area != null && DmRetailManaged(quotas[i].Region, hardwareId) && demand[i] > 0)
                ObserveDmRetailInventory(DmExposureProductKind.Hardware, demand[i], shelf[i] + direct[i]);
#endif
        for (int i = 0; i < direct.Length; i++)
            direct[i] = SettleHardwareShipmentPreload(p, hardwareId, owner, quotas[i].Region, "retail", direct[i]);
        int dealerUnits = shelf.Sum();
        int flagshipOrders = demand.Sum();
        sale.Orders = direct.Sum() + dealerUnits;
        IndustryHardwareMarkets.Sell(p, sale, sku.Quote, sku.Catalog, f.Sdk, 4, commercial, dealerUnits);
        sale.Orders = flagshipOrders;
        int flagshipUnits = sale.Units, flagshipPlayers = sale.Players;
        double directGross = (sale.Units - dealerUnits) * sku.Quote.Retail;
        if (sku.ListFlagship) directGross -= (double)BookRivalRetail(regional, sku, studio, false, demand,
            shelf.Zip(direct, (a, b) => a + b).ToArray(), direct, flagshipPlayers);
        sale.HardwareGross = directGross;
        if (board.Binning) {
            int cutOrders = sku.Cut == null ? 0 : Orders(sku.Cut.Id);
            var cutQuotas = sku.Cut == null ? new List<RegionalQuota>() : regional.Quotas[sku.Cut.Id];
            var cutDemand = AllocateCompetitorStock(cutQuotas.Select(q => q.Units).ToArray(), cutOrders, 0);
            if (sku.Cut != null)
                for (int i = 0; i < cutDemand.Length; i++)
                    if (cutQuotas[i].Area != null)
                        cutDemand[i] = DmRetailHardwareDemand(cutQuotas[i].Region, EngineeringCutId(hardwareId), cutDemand[i],
                            sku.Cut.PriceRatio * sku.Quote.Envelope.Price);
            cutOrders = cutDemand.Sum();
            var fills = AllocateCompetitorStock(cutDemand, p.BinBook.Stock, 0);
#if DEBUG
            if (ActiveDmHardwareChannels != null && cutQuotas.Count > 0)
            {
                string product = EngineeringCutId(hardwareId);
                for (int i = 0; i < fills.Length; i++)
                    if (DmHardwareChannel(product, cutQuotas[i].Region) is { } trace && trace.Quote.VendorId == owner)
                    {
                        trace.DirectQuota = cutQuotas[i].Units;
                        trace.DirectFree = p.BinBook.Stock;
                        trace.DirectAllocated = fills[i];
                        if (fills[i] == 0) trace.DirectSkip = cutDemand[i] == 0 ? "no_funded_demand" :
                            p.BinBook.Stock == 0 ? "no_cut_inventory" : "no_destination_allocation";
                    }
            }
#endif
            if (sku.Cut != null) {
                string cutId = EngineeringCutId(hardwareId);
                long price = EcoGameSales.Cents(1, sku.Cut.PriceRatio * sku.Quote.Envelope.Price);
                for (int i = 0; i < cutDemand.Length; i++)
                    if (cutQuotas[i].Area != null && cutDemand[i] > fills[i] && DmRetailManaged(cutQuotas[i].Region, cutId))
                        RecordDmUnitHardwareStockout(cutQuotas[i].Region, cutId, price, cutDemand[i], fills[i]);
            }
#if DEBUG
            for (int i = 0; i < cutDemand.Length; i++)
                if (cutQuotas[i].Area != null && DmRetailManaged(cutQuotas[i].Region, EngineeringCutId(hardwareId)) && cutDemand[i] > 0)
                    ObserveDmRetailInventory(DmExposureProductKind.Hardware, cutDemand[i], fills[i]);
#endif
            double finishing = HardwareEngineeringBalance.Get("cutVariableCost");
            int approvedCut = 0;
            for (int i = 0; i < fills.Length; i++) {
                fills[i] = SettleHardwareShipmentPreload(p, hardwareId, owner, cutQuotas[i].Region, "cut", fills[i],
                    units => (decimal)((approvedCut + units) * finishing));
                approvedCut += fills[i];
            }
            double cutCash = 0;
            IndustryHardwareMarkets.SellCut(p, sale, sku.Quote, approvedCut, commercial,
                () => double.MaxValue, cost => {
                    studio.PostCash(-cost, StudioCashKind.Expense, "factory-invoice", exact: -(decimal)cost);
                    return true;
                }, revenue => cutCash += revenue,
                sku.Cut == null ? sku.Quote.Retail : sku.Cut.PriceRatio * sku.Quote.Envelope.Price);
            p.BinBook.At(sale.Month).Orders += cutOrders - approvedCut;
            sale.CutOrders = cutOrders;
            sale.Orders = flagshipOrders + cutOrders;
            if (cutOrders > 0)
                cutCash -= (double)BookRivalRetail(regional, sku, studio, true, cutDemand, fills, fills, sale.Players - flagshipPlayers);
            if (cutCash > 0) {
                double before = studio.Money;
                ReceiveStudioRevenue(studio, (float)cutCash, StudioCashKind.Hardware, "retail/" + p.Id + "/cut");
                sale.HardwareGross = directGross + studio.Money - before;
            }
        }
        if (directGross > 0) {
            double before = studio.Money;
            ReceiveStudioRevenue(studio, (float)directGross, StudioCashKind.Hardware, "retail/" + p.Id);
            sale.HardwareGross += studio.Money - before - directGross;
        }
        if (sale.Units > 0 && f.AcquiredPlayerHardware) {
            if (p.FirstSale == null) {
                p.FirstSale = sale;
                RecordShippedHardwareEvidence(WorldTechnology, board, RivalTechCompany(f.Name), GameMonth,
                    PlayerHardwareShipmentReceiptId(p.Id), p.TechRestorationGrade);
            }
            if (sale.Players > 0 && Kernel.Devices.TryGetValue(p.Id, out var cohort)) {
                cohort.Open(GameMonth, KernelRules);
                cohort.Ship(KernelRules, sale.Players, 0);
            }
        }
        if (sale.Units > 0 && !f.AcquiredPlayerHardware) {
            int model = p.Id - 1;
            bool first = !f.ShippedModels.ContainsKey(model);
            p.FirstSale ??= sale;
            double performance = sku.Quote.Performance * (flagshipUnits == 0 ? HardwareEngineeringBalance.Get("cutPerformanceFactor") : 1);
            RecordRivalShipment(f, model, sale.Units, flagshipPlayers, sale.Players - flagshipPlayers, performance);
            RecordMarketDeviceSale(f, model, sale.Units, performance);
            if (first) QueueRivalDiffusion(f.Name + "/" + model, f.Name, GameMonth, performance, board);
            if (!first && sale.Players > 0 && ConfirmHouseholdRivalMask(f, model, GameMonth))
                foreach (var shipment in RivalHouseholdShipments(f.ShippedModels[model], board, RivalTechCompany(f.Name), model))
                    if (shipment.Month == GameMonth) RecordHouseholdHd(WorldTechnology, shipment);
        }
#if DEBUG
        if (annualId != null) TraceAnnualFactory(annualId, p.Id, "retail-stock", new { sku = hardwareId,
            stockBefore, stockAfter = DmAnnualRuntimeStock(p, dealers), flagshipUnits, cutUnits = sale.Units - flagshipUnits,
            regions = quotas.Select((quota, index) => new { region = quota.Region, quota.Units, demand = demand[index],
                direct = direct[index], dealer = shelf[index] }).ToArray(), attribution = "fungible_inventory" });
#endif
        return sale;
    }

    private EmpireRegion[] RivalHardwareDealerOutlets(IndustryDistributionState dealers, int model) =>
        OrderedOutlets(OpeningRegionalRules.Regions.Where(region =>
            dealers.Shelves.Any(lot => lot.Device == model && lot.Region == region.Id)));

    private void RecordRivalFlagshipStockout(string region, string product, double price, int funded, int direct,
        bool hasDealerStock, IReadOnlyList<EmpireRegion> outlets)
    {
        // A destination in the outlet loop can encounter licensing and budget gates before dealer delivery.
        if (hasDealerStock && outlets.Any(outlet => outlet.Id == region)) return;
        if (DmRetailManaged(region, product))
            RecordDmUnitHardwareStockout(region, product, EcoGameSales.Cents(1, price), funded, direct);
    }

    private decimal BookRivalRetail(RegionalShelf regional, RivalRetailSku sku, AIStudio studio, bool cut, int[] demand, int[] fills, int[] direct, int players)
    {
        var firm = sku.Firm;
        var book = firm.Manufacturing;
        var board = sku.Product.Blueprint;
        string model = RivalRegionalModel(firm, sku.Product);
        if (cut) model = EngineeringCutId(model);
        string offer = cut ? sku.Cut.Id : sku.Flagship.Id;
        double price = cut ? sku.Cut.PriceRatio * sku.Quote.Envelope.Price : sku.Quote.Retail;
        var installs = AllocateCompetitorStock(fills, players, 0);
        var quotas = regional.Quotas[offer];
        if (board.Workstation && fills.Sum() > 0 && !ChargeInstitution("rival/" + offer, price * fills.Sum())) return 0;
        decimal directTax = 0;
        for (int i = 0; i < fills.Length; i++) {
            if (demand[i] == 0) continue;
            var quota = quotas[i];
#if DEBUG
            if (quota.Area != null && DmHardwareChannel(model, quota.Region) is { } trace &&
                trace.Quote.VendorId == RivalTechCompany(firm.Name)) trace.Filled = fills[i];
#endif
            double localPrice = quota.Area == null ? price : DmRetailHardwareCashPrice(quota.Region, model, price);
            quota.Area?.RecordStockout(DistributionForm(board.Form), demand[i] - fills[i]);
            B08RecordHardwareStockout(HardwareSegment(board), demand[i] - fills[i], board);
            PostEconomicSale(IndustryReplay.StudioKey(firm.Name), model, EconomyArea(quota.Region), EconomyProduct(board),
                demand[i], fills[i], localPrice * fills[i]);
#if DEBUG
            if (quota.Area != null && !DmRetailManaged(quota.Region, model))
                ObserveDmRetailLegacy(DmExposureProductKind.Hardware, demand[i], fills[i]);
#endif
            if (fills[i] == 0) continue;
            if (quota.Area != null) BookDmRetailHardwarePayment(quota.Region, model, "rival/" + offer, fills[i], localPrice);
            if (quota.Area != null) DmRetailHardwareDelivered(quota.Region, model, cut ? "cut" : "retail", fills[i], localPrice);
#if DEBUG
            if (TracedAnnualFactory(firm) is { } annualId)
                TraceAnnualRetailDelivery(annualId, sku.Product.Id, model, RivalTechCompany(firm.Name), quota.Region,
                    cut, fills[i], direct[i], localPrice, "rival/" + offer);
#endif
            directTax += F21BookRetail(studio, quota.Region, localPrice * direct[i]);
            F21BookRetail(studio, quota.Region, localPrice * (fills[i] - direct[i]), platform: true);
            RecordHardwareSystemRetail(sku.Product, RivalRegionalModel(firm, sku.Product), RivalTechCompany(firm.Name), quota.Region,
                cut ? "cut" : "retail", fills[i], sku.Quote.Performance * (cut ? HardwareEngineeringBalance.Get("cutPerformanceFactor") : 1), price,
                receiptHardwareId: model);
            RecordHardwareWarranty(sku.Product, quota.Region, fills[i], sku.Quote);
            book.RegionalSales[quota.Region] = book.RegionalSales.GetValueOrDefault(quota.Region) + fills[i];
            if (cut) book.CutSalesByRegion[quota.Region] = book.CutSalesByRegion.GetValueOrDefault(quota.Region) + fills[i];
            if (installs[i] > 0) regional.CompetitorSales.Add((model, quota.Area, installs[i], DistributionForm(board.Form), MarketForm(board.Form)));
        }
        return directTax;
    }
}
