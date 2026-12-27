#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    internal readonly record struct FactoryCashMark(StudioWallet Wallet, double QuarterCash, double ClosedCash,
        int Quarter, int? CloseMonth, StudioCashBook Book, int FirstVoucher);
    internal sealed record FactoryCashWindow(int Month, string Firm, int? Model, string Stage, string Supplier,
        int Built, int PaidUnits, FactoryCashMark Before, FactoryCashMark After, StudioCashVoucher[] Vouchers);
    internal Action<FactoryCashWindow> FactoryCashQaObserver { get; set; }

    private FactoryCashMark? MarkFactoryCash(AIStudio studio, CompetitorManufacturingBook book)
    {
        if (FactoryCashQaObserver == null || !SteamManager.QaIsolationActive || SteamManager.Initialized ||
            DisplayServer.GetName() != "headless" || !HasIndustryCampaign || !_closingMonth || Kernel.InFlight != GameMonth)
            return null;
        return ReadFactoryCash(studio, book);
    }

    private static FactoryCashMark ReadFactoryCash(AIStudio studio, CompetitorManufacturingBook book)
    {
        var cash = studio.Audited ? studio.CashCompany.CashBook : null;
        return new(studio.Wallet, book.QuarterCash, book.ClosedCash, book.Quarter, book.QuarterCloseMonth,
            cash, cash?.Vouchers.Count ?? 0);
    }

    private void ObserveFactoryCash(FactoryCashMark? mark, IndustryRivalFirm firm, int? model, string stage,
        AIStudio studio, CompetitorManufacturingBook book, string supplier = null, int paidUnits = 0)
    {
        if (mark is not { } before || FactoryCashQaObserver is not { } observe) return;
        var after = ReadFactoryCash(studio, book);
        var vouchers = before.Book != null && ReferenceEquals(before.Book, after.Book) && after.FirstVoucher >= before.FirstVoucher
            ? after.Book.Vouchers.GetRange(before.FirstVoucher, after.FirstVoucher - before.FirstVoucher).ToArray() : null;
        observe(new(GameMonth, IndustryReplay.StudioKey(firm.Name), model, stage, supplier, book.Built, paidUnits, before, after, vouchers));
    }

    private sealed class DmHardwareSupplyRow
    {
        internal string Factory, Design, DesktopStage, DesktopDeferredStage;
        internal object DesktopEvidence;
        internal object Opening, Qualification, Run, NextPlan, Retail;
        internal string Shelf;
        internal int? AcceptedUnits, Built;
        internal long RetailUnits;
        internal bool HadStock, QuoteObserved, HasRegionalQuota, DmQuoteObserved, HasDmQuote;
        internal string EmptyStock;
    }

    private Dictionary<(string Firm, int Sku), DmHardwareSupplyRow> _dmHardwareSupply;
    private int _dmHardwareSupplyMonth = -1;
    private DmHardwareChannelTrace _dmHardwareChannelTrace;

    private sealed class DmHardwareChannelTrace(int month)
    {
        internal readonly int Month = month;
        internal Dictionary<(string Product, string Region, long Price), DmRetailOffer> Quotes;
        internal readonly Dictionary<(string Product, string Region), DmHardwareChannelRow> Rows = new();
        internal bool Sampled;
        internal string SnapshotHash, GenerationId;
        internal readonly List<DmAnnualHardwareComparison> Annual = new(2);
    }

    private sealed class DmAnnualHardwareComparison(string firm, string sku)
    {
        internal readonly string Firm = firm, Sku = sku;
        internal string ProductId, ProductName, MappingFailure;
        internal int? ModelIndex, RuntimeId;
        internal object FrozenStocks, OpeningRuntime, RetailRuntime, DirectQuotas;
        internal bool RetailEntered;
        internal string Shelf;
        internal int? QuotaCount;
    }

    private void CaptureDmAnnualHardware(DmHardwareChannelTrace trace)
    {
        var history = AnnualHistory;
        var ledger = Industry.AnnualHandoff;
        trace.SnapshotHash = history?.SnapshotHash;
        trace.GenerationId = history?.GenerationId;
        foreach (string id in new[] { "annual/NA/firm/243", "annual/EU/firm/173" })
        {
            var item = new DmAnnualHardwareComparison(id, "rival/" + id + "/0");
            trace.Annual.Add(item);
            if (history?.Snapshot == null || ledger == null || ledger.SnapshotHash != history.SnapshotHash ||
                ledger.GenerationId != history.GenerationId)
            {
                item.MappingFailure = "annual_snapshot_not_matched";
                continue;
            }
            var products = history.Snapshot.Products.Where(product => product.CompanyId == id &&
                product.Kind == WorldAnnualProductKind.Computer &&
                ledger.HardwareModels.TryGetValue(product.Id, out int index) && index == 0).Take(2).ToArray();
            if (products.Length != 1)
            {
                item.MappingFailure = products.Length == 0 ? "annual_model_mapping_missing" : "annual_model_mapping_ambiguous";
                continue;
            }
            var product = products[0];
            item.ProductId = product.Id;
            item.ProductName = product.Name;
            item.ModelIndex = ledger.HardwareModels[product.Id];
            item.FrozenStocks = product.Stocks.OrderBy(row => row.RegionId, StringComparer.Ordinal)
                .Select(row => new { region = row.RegionId, row.OnHand, row.Locked, row.InTransit, free = row.OnHand - row.Locked }).ToArray();
            var firm = history.Snapshot.Firms.FirstOrDefault(candidate => candidate.Id == id);
            var runtime = firm == null ? null : AnnualHardwareRuntime(ledger, firm.Name, product.Id);
            if (runtime is not { } live || RivalRegionalModel(live.Firm, live.Unit) != item.Sku)
            {
                item.MappingFailure = "runtime_model_mapping_missing_or_different";
                continue;
            }
            item.RuntimeId = live.Unit.Id;
            item.OpeningRuntime = DmAnnualRuntimeStock(live.Unit, live.Firm.Manufacturing.Dealers);
        }
    }

    private static object DmAnnualRuntimeStock(IndustryHardwareProduct product, IndustryDistributionState dealers) => new {
        factory = product.Inventory, cut = product.BinBook.Stock,
        factoryByOrigin = product.StockOrigins?.GroupBy(lot => (lot.Origin, lot.ClearedRegion))
            .OrderBy(group => group.Key.Origin, StringComparer.Ordinal).ThenBy(group => group.Key.ClearedRegion, StringComparer.Ordinal)
            .Select(group => new { group.Key.Origin, group.Key.ClearedRegion, units = group.Sum(lot => (long)lot.Units) }).ToArray(),
        shelves = dealers.Shelves.Where(lot => lot.Device == product.Id).GroupBy(lot => lot.Region)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new { region = group.Key, units = group.Sum(lot => (long)lot.Units) }).ToArray(),
        inTransit = product.InTransit.GroupBy(lot => (lot.DueMonth, lot.ClearedRegion)).OrderBy(group => group.Key.DueMonth)
            .ThenBy(group => group.Key.ClearedRegion, StringComparer.Ordinal)
            .Select(group => new { group.Key.DueMonth, region = group.Key.ClearedRegion, units = group.Sum(lot => (long)lot.Units) }).ToArray() };

    private void ObserveAnnualHardwareRetailEntry(string sku, IndustryHardwareProduct product, IndustryDistributionState dealers,
        IReadOnlyList<RegionalQuota> quotas)
    {
        if (ActiveDmHardwareChannels is not { } trace || trace.Annual.Find(item => item.Sku == sku) is not { } annual) return;
        annual.RetailEntered = true;
        annual.QuotaCount = quotas.Count;
        annual.RetailRuntime = DmAnnualRuntimeStock(product, dealers);
        annual.DirectQuotas = quotas.OrderBy(quota => quota.Region, StringComparer.Ordinal)
            .Select(quota => new { region = quota.Region, quota.Units, household = quota.Area != null }).ToArray();
    }

    private sealed class DmHardwareChannelRow(DmRetailOffer quote, long requested, long executable, int funded)
    {
        internal readonly DmRetailOffer Quote = quote;
        internal readonly long Requested = requested, Executable = executable, Funded = funded;
        internal long? DirectFree, DirectAllocated, DealerAllocated, Filled, Delivered;
        internal long? DirectQuota;
        internal bool PreloadEntered, PreloadChecked, ShipmentBudgetReached, DeliveryEntered;
        internal string DealerSkip, GraySkip, DirectSkip;
        internal string ShipmentFailure, CheckoutFailure;
        internal readonly List<object> Routes = new(3);
        internal string FirstBreak => Requested == 0 ? "no_selected_request" :
            Executable < Requested ? "checkout_eligibility_or_payer_funds" : Funded < Executable ? "household_budget" :
            Funded > 0 && DirectAllocated == null ? "allocation_not_reached" :
            Funded > 0 && DirectAllocated == 0 && (DealerAllocated == 0 || DealerSkip != null) ? "inventory" :
            CheckoutFailure ?? (Filled > 0 && (!DeliveryEntered || Delivered is null or 0) ? "receipt_missing" :
                Funded > 0 && Filled == null ? "retail_not_observed" :
                Filled < Funded ? ShipmentFailure ?? "inventory_or_allocation" : "none");
    }

    private DmHardwareChannelTrace ActiveDmHardwareChannels =>
        _dmHardwareChannelTrace is { } trace && trace.Month == GameMonth && Kernel.InFlight == GameMonth ? trace : null;

    private DmHardwareChannelRow DmHardwareChannel(string product, string destination) =>
        destination == null ? null : ActiveDmHardwareChannels?.Rows.GetValueOrDefault((product, destination));

    private void ObserveDmHardwareFunding(string product, string region, long ticket, long requested, long executable, int funded)
    {
        if (ActiveDmHardwareChannels is not { } trace || DynamicMarketMonth?.Retail?.Offers is not { } offers) return;
        trace.Quotes ??= offers.Values.Where(offer => offer.Kind == DmExposureProductKind.Hardware && offer.OnSale &&
            offer.HouseholdRetail && offer.VendorId != null && offer.ProductId.StartsWith("rival/", StringComparison.Ordinal))
            .ToLookup(offer => (offer.ProductId, offer.Region, offer.UnitMinor))
            .Where(group => group.Select(offer => offer.VendorId).Distinct(StringComparer.Ordinal).Count() == 1)
            .ToDictionary(group => group.Key, group => group.First());
        if (trace.Quotes.TryGetValue((product, region, ticket), out var quote))
            trace.Rows.TryAdd((product, region), new(quote, requested, executable, funded));
    }

    private void ObserveDmHardwareShipment(string hardware, string owner, string region, string route, int requested,
        int? affordable, int? cleared, string reason, string batchFailure = null)
    {
        if (route is not ("retail" or "cut" or "dealer-local" or "dealer-gray")) return;
        string product = route == "cut" ? EngineeringCutId(hardware) : hardware;
        if (DmHardwareChannel(product, region) is not { } row || row.Quote.VendorId != owner) return;
        row.PreloadEntered = true;
        row.PreloadChecked |= requested > 0;
        row.ShipmentBudgetReached |= affordable.HasValue;
        if (cleared < requested) row.ShipmentFailure ??= reason ?? batchFailure;
        if (row.Routes.Count < 6) row.Routes.Add(new { route, requested, affordable, cleared, reason, batchFailure });
    }

    private static void EmitDmHardwareChannels(DmHardwareChannelTrace trace, string phase)
    {
        var rows = trace.Rows.Values;
        GD.Print("DM_HARDWARE_CHANNEL " + JsonSerializer.Serialize(new { month = trace.Month, phase,
            keys = rows.Count, requested = rows.Sum(row => row.Requested), executable = rows.Sum(row => row.Executable),
            funded = rows.Sum(row => row.Funded),
            allocatedDirect = ObservedHardwareTotal(rows.Select(row => row.DirectAllocated)),
            allocatedDealer = ObservedHardwareTotal(rows.Select(row => row.DealerAllocated)),
            delivered = ObservedHardwareTotal(rows.Select(row => row.Delivered)),
            reached = new { funding = rows.Count, direct = rows.Count(row => row.DirectAllocated.HasValue),
                dealer = rows.Count(row => row.DealerAllocated.HasValue), preload = rows.Count(row => row.PreloadEntered),
                preloadCheck = rows.Count(row => row.PreloadChecked), shipmentBudget = rows.Count(row => row.ShipmentBudgetReached),
                retail = rows.Count(row => row.Filled.HasValue), delivery = rows.Count(row => row.DeliveryEntered) },
            breaks = rows.GroupBy(row => row.FirstBreak).ToDictionary(group => group.Key, group => group.Count()),
            samples = rows.OrderByDescending(row => row.Funded > 0 && (row.Delivered is null or 0))
                .ThenByDescending(row => row.Requested).ThenBy(row => row.Quote.ProductId, StringComparer.Ordinal)
                .ThenBy(row => row.Quote.Region, StringComparer.Ordinal).Take(6).Select(row => new {
                    vendor = row.Quote.VendorId, sku = row.Quote.ProductId, region = row.Quote.Region,
                    unitMinor = row.Quote.UnitMinor, row.FirstBreak, row.Requested, row.Executable, row.Funded,
                    row.DirectQuota, row.DirectFree, row.DirectAllocated, row.DealerAllocated, row.Filled, row.Delivered,
                    row.PreloadEntered, row.PreloadChecked, row.ShipmentBudgetReached, row.DeliveryEntered,
                    row.DealerSkip, row.GraySkip, row.DirectSkip, row.Routes }) }));
        if (trace.Annual.Count == 0) return;
        GD.Print("DM_HARDWARE_ANNUAL_COMPARE " + JsonSerializer.Serialize(new { month = trace.Month, phase,
            trace.SnapshotHash, trace.GenerationId, models = trace.Annual.Select(item => new {
                item.Firm, item.Sku, item.ProductId, item.ProductName, item.MappingFailure, item.ModelIndex, item.RuntimeId,
                item.FrozenStocks, item.OpeningRuntime, item.Shelf, item.RetailEntered, item.RetailRuntime, item.DirectQuotas,
                firstUnvisited = item.MappingFailure ?? (!item.RetailEntered ?
                    (item.Shelf is not (null or "candidate") ? item.Shelf : "sku_settlement_not_reached") :
                    item.QuotaCount == 0 ? "no_regional_quota" : null),
                regions = rows.Where(row => row.Quote.ProductId == item.Sku).OrderBy(row => row.Quote.Region, StringComparer.Ordinal)
                    .Select(row => new { region = row.Quote.Region, row.FirstBreak, row.Requested, row.Funded, row.DirectQuota,
                        row.DirectFree, row.DirectAllocated, row.DealerAllocated, row.DealerSkip, row.GraySkip, row.DirectSkip,
                        row.PreloadEntered, row.PreloadChecked, row.ShipmentBudgetReached, row.Filled, row.DeliveryEntered,
                        row.Delivered, row.Routes }).ToArray() }).ToArray() }));
    }
    private static long? ObservedHardwareTotal(IEnumerable<long?> values)
    {
        long? total = null;
        foreach (long? value in values)
            if (value.HasValue) total = (total ?? 0) + value.Value;
        return total;
    }

    private static readonly JsonSerializerOptions DmHardwareSupplyJson = new() {
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
    private bool ObservingDmHardwareSupply => _dmHardwareSupply != null && _dmHardwareSupplyMonth == GameMonth &&
        Kernel.InFlight == GameMonth;

    private string TracedAnnualFactory(IndustryRivalFirm firm)
    {
        if (ActiveDmHardwareChannels == null) return null;
        string id = IndustryReplay.StudioKey(firm.Name);
        return id is "annual/NA/firm/243" or "annual/EU/firm/173" ? id : null;
    }

    private void TraceAnnualFactoryPlan(string firmId, IndustryRivalFirm firm, IndustryHardwareProduct model,
        FactoryClose close, CompetitorFactoryPlan plan)
    {
        string sku = model == null ? null : RivalRegionalModel(firm, model);
        string vendor = RivalTechCompany(firm.Name);
        var active = DynamicMarketMonth;
        object[] demand = sku == null ? [] : ActiveDmHardwareChannels.Rows
            .Where(entry => entry.Key.Product == sku && entry.Value.Quote.VendorId == vendor)
            .OrderBy(entry => entry.Key.Region, StringComparer.Ordinal).Select(entry => (object)new {
                region = entry.Key.Region, entry.Value.Quote.UnitMinor, entry.Value.Requested, entry.Value.Funded,
                entry.Value.DirectQuota, entry.Value.DirectAllocated, entry.Value.DealerAllocated, entry.Value.Delivered
            }).ToArray();
        // Use the exact settled evidence already read by the planner, without opening or rebuilding a book.
        var book = firm.Manufacturing;
        var studio = RivalStudio(firm.Name);
        var carry = Industry.AnnualHandoff;
        long latestArrival = (long)GameMonth + close.Lead;
        string hub = model == null ? null : F21RivalFactoryRegion(firm);
        bool DueForCredit(IndustryHardwareLot lot) => lot.DueMonth <= latestArrival && lot.Cost > 0 &&
            (lot.OwnLine || lot.FoundryPurchase != null) && lot.ValidFoundryPurchase(GameMonth);
        object[] observed = sku == null || active is not { Retail.Closed: true, DesktopDemandByProduct: { } byProduct } ? [] :
            byProduct[sku].Where(row => row.Quote.VendorId == vendor &&
                DmRetailManaged(row.Quote.Region, sku) &&
                active.Retail.PublicListings.TryGetValue((row.Quote.Region, sku), out var listing) &&
                listing.Kind == DmExposureProductKind.Hardware && listing.VendorId == vendor && listing.UnitMinor == row.Quote.UnitMinor)
            .GroupBy(row => row.Quote.Region, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => {
                string region = group.Key;
                long purchased = group.Sum(row => row.Counts.Purchased ?? 0);
                long stockout = group.Sum(row => row.Counts.Stockout ?? 0);
                long stock = book.Dealers.Shelves.Where(lot => lot.Device == model.Id && lot.Region == region && lot.Units > 0)
                    .Sum(lot => (long)lot.Units);
                if (model.Inventory > 0 && FixF21HardwareOrigin.ValidStock(model))
                    stock += model.StockOrigins == null ? (region == hub ? model.Inventory : 0) : model.StockOrigins
                        .Where(lot => (lot.ClearedRegion ?? hub) == region).Sum(lot => (long)lot.Units);
                long due = model.InTransit.Where(lot => (lot.ClearedRegion ?? hub) == region && DueForCredit(lot)).Sum(lot => (long)lot.Units);
                return (object)new { region, purchased, stockout,
                    stockCredit = close.DmDesktop ? Math.Min(purchased + stockout, stock) : (long?)null,
                    pipelineCredit = close.DmDesktop ? Math.Min(Math.Max(0, purchased + stockout - stock), due) : (long?)null };
            }).ToArray();
        var openAnnualDeliveries = carry == null || AnnualHistory?.Snapshot is not { } snapshot ? null : snapshot.Contracts
            .Where(contract => contract.SellerId == firmId && contract.ProductId != null && (contract.Delivered < contract.Quantity || contract.Paid < contract.Total))
            .Join(snapshot.PendingEvents.Where(row => !carry.CompletedEvents.Contains(row.Id)),
                contract => contract.Id, row => row.ContractId, (contract, row) => new {
                    contract.Id, contract.ProductId, contract.RegionId, contract.Quantity, row.Kind, row.DueOn
                }).ToArray();
        TraceAnnualFactory(firmId, model?.Id, "decision", new { sku, close.DmDesktop, demand, observed,
            retailClosed = active?.Retail.Closed, launchMonth = model?.LaunchMonth, retired = model?.Retired, runout = model?.Runout,
            close.Orders, close.Sales, close.Lead, stockCredit = close.Stock, pipelineCredit = close.Pipeline,
            firstReject = model == null ? "no_current_model" : close.Orders <= 0 && plan.Order is not { Units: > 0 } ? "no_observed_orders" :
                plan.Order is not { Units: > 0 } ? "forecast_net_zero" : null,
            plan.Order, wallet = studio?.Wallet.Available, annualReservedCash = carry?.Firms.GetValueOrDefault(firmId)?.RestrictedCash,
            openAnnualDeliveries, lots = model?.InTransit.Select(lot => new { lot.DueMonth, lot.Units, lot.Cost,
                lot.Origin, region = lot.ClearedRegion ?? hub, lot.OwnLine, lot.FoundryPurchase,
                eligibleForDesktopCredit = close.DmDesktop && DueForCredit(lot) }).ToArray(),
            committedContract = book.Contract == null ? null : new { book.Contract.Model, book.Contract.Start, book.Contract.End, book.Contract.Monthly },
            book.PenaltyDue });
    }

    private void TraceAnnualFactory(string firmId, int? sku, string stage, object data) =>
        GD.Print("DM_HARDWARE_ANNUAL_FACTORY " + JsonSerializer.Serialize(new { month = GameMonth,
            phase = "provisional", firm = firmId, sku, stage, data }, DmHardwareSupplyJson));

    private static object AnnualComponentStock(FixF13Components book) => new
    {
        book.LastMonth, book.Desired, book.RequiredBuffer, book.Memory, book.Media,
        book.MemoryOrdered, book.MediaOrdered, book.Due, book.MemoryArrived, book.MediaArrived,
        book.MemoryContractArrived, book.MediaContractArrived, contracts = book.Contracts.ToArray()
    };

    private static object AnnualComponentVouchers(AIStudio studio, int? start) => start is int mark
        ? studio.CashCompany?.CashBook?.Vouchers.Skip(mark).Select((voucher, index) => new {
            voucherIndex = mark + index, voucher.Month, voucher.Amount, voucher.ExactAmount, voucher.Kind, voucher.Source }).ToArray()
        : null;

    private void TraceAnnualRetailDelivery(string firmId, int runtimeId, string sku, string vendor, string region,
        bool cut, int units, int direct, double price, string ledgerId)
    {
        string route = cut ? "cut" : "retail";
        bool managed = DmRetailManaged(region, sku);
        long ticket = EcoGameSales.Cents(1, price);
        DmRetailReceipt receipt = null;
        if (managed)
        {
            string id = DmExposurePools.Key("hardware", DmExposurePools.Number(GameMonth), region, sku, route);
            if (DynamicMarket.Retail.Receipts.TryGetValue(id, out var posted) && posted.Month == GameMonth &&
                posted.ProductId == sku && posted.Region == region && posted.VendorId == vendor &&
                posted.UnitMinor == ticket && posted.RegionalPaymentId == ledgerId)
                receipt = posted;
        }
        TraceAnnualFactory(firmId, runtimeId, "retail-delivery", new { sku, region, route, managed,
            allocatedUnits = units, direct, dealer = units - direct, unitMinor = ticket,
            receipt = receipt == null ? null : new { receipt.Id, receipt.RegionalPaymentId, receipt.Units, receipt.UnitMinor },
            attribution = "sku_region_quantity" });
    }

    private void BeginDmHardwareSupply()
    {
        if (_closingMonth && Kernel.InFlight == GameMonth && SteamManager.QaIsolationActive &&
            System.Environment.GetEnvironmentVariable("GDT_MARKET_PHASE_TRACE") == "1")
        {
            var trace = new DmHardwareChannelTrace(GameMonth);
            _dmHardwareChannelTrace = trace;
            if (System.Environment.GetEnvironmentVariable("GDT_FOUNDRY_TRACE") == "1") {
                var rules = FoundryMarketRules.Config.Value;
                var tech = rules.Offers.Select(x => x.RequiredTech).Where(x => x != null).Distinct().Select(id =>
                    new { id, available = WorldTechnology.IsAvailable(id), evidence = WorldTechnology.FirstEvidence(id) != null });
                var sites = rules.Available(WorldTechnology.IsAvailable).Select(x => new { x.Id, x.BenchmarkYear, x.MonthlyUnits });
                GD.Print("FOUNDRY BASE " + JsonSerializer.Serialize(new { GameMonth, tech, sites }));
            }
            if (trace.Month == 1) CaptureDmAnnualHardware(trace);
            PublishAfterMonth(() => {
                if (ReferenceEquals(_dmHardwareChannelTrace, trace)) _dmHardwareChannelTrace = null;
                if (Kernel.Month == trace.Month && Kernel.InFlight == null) {
                    EmitDmHardwareChannels(trace, "committed");
                    GD.Print("DM_HARDWARE_ANNUAL_FACTORY " + JsonSerializer.Serialize(new { month = trace.Month, phase = "committed" }));
                }
            });
        }
        if (!_closingMonth || Kernel.InFlight != GameMonth || (!DmRetailDiagnosticsEnabled && ActiveDmHardwareChannels == null)) return;
        int month = GameMonth;
        var rows = new Dictionary<(string Firm, int Sku), DmHardwareSupplyRow>();
        _dmHardwareSupply = rows;
        _dmHardwareSupplyMonth = month;
        PublishAfterMonth(() => {
            if (ReferenceEquals(_dmHardwareSupply, rows)) _dmHardwareSupply = null;
            if (Kernel.Month != month || Kernel.InFlight != null || !DmRetailDiagnosticsEnabled) return;
            foreach (var (key, row) in rows.OrderBy(entry => entry.Key.Firm, StringComparer.Ordinal).ThenBy(entry => entry.Key.Sku))
            {
                string firstBreak = row.Factory ?? (row.Shelf is { } shelf && shelf != "candidate" ? shelf :
                    row.QuoteObserved && !row.HasRegionalQuota ? "no_regional_quota_combined_gates" :
                    row.DmQuoteObserved && !row.HasDmQuote ? "no_dm_hardware_quote_combined_gates" :
                    row.RetailUnits > 0 ? "none" :
                    row.HadStock ? "stock_without_retail_delivery" : row.EmptyStock ?? "retail_not_observed");
                GD.Print("DM_HARDWARE_SUPPLY " + JsonSerializer.Serialize(new { month, phase = "committed",
                    firm = key.Firm, sku = key.Sku, firstBreak, row.Opening, row.Design, row.Qualification, row.Run, row.NextPlan,
                    row.Shelf, row.Retail, DesktopStage = row.DesktopStage ?? row.DesktopDeferredStage, row.DesktopEvidence }, DmHardwareSupplyJson));
            }
        });
    }

    private DmHardwareSupplyRow DmHardwareSupplyRowFor(IndustryRivalFirm firm, int sku)
    {
        var key = (IndustryReplay.StudioKey(firm.Name), sku);
        if (!_dmHardwareSupply.TryGetValue(key, out var row)) _dmHardwareSupply.Add(key, row = new());
        return row;
    }

    private void ObserveDmFirmDesktopStage(IndustryRivalFirm firm, string stage, object evidence)
    {
        var row = DmHardwareSupplyRowFor(firm, firm.ModelQuarter + 1);
        if (row.DesktopStage != null) return;
        row.DesktopStage = stage;
        row.DesktopEvidence = new { CompanyId = CompetitorCompanyId(firm.Name), Detail = evidence };
    }

    private void ObserveDmHardwareFactory(IndustryRivalFirm firm, bool settlement, bool? buildsDevices)
    {
        var book = firm.Manufacturing;
        var project = Industry.Competitors.Firms.Find(entry => entry.Name == firm.Name)?.Project;
        bool preparing = HardwareVenturePreparing(firm.Name);
        if (book == null && buildsDevices != true && project?.Move != "generation" && !preparing) return;
        var row = DmHardwareSupplyRowFor(firm, firm.ModelQuarter + 1);
        row.Factory = !settlement ? "factory_ineligible" : buildsDevices == false ? "not_device_maker" : null;
        var model = book?.Models.Find(product => product.Id == firm.ModelQuarter + 1);
        if (OpenDmFirmCapacity != null && model?.Blueprint.Workstation == true) {
            row.DesktopDeferredStage = !settlement ? "factory-ineligible" : buildsDevices != true ? "no-device-department" :
                project != null ? "project-in-progress" : "not-ranked";
            row.DesktopEvidence = new { CompanyId = CompetitorCompanyId(firm.Name) };
        }
        row.Opening = new { settlement, buildsDevices, preparing, firm.ModelQuarter,
            firm.Move, firm.Due, project = project == null ? null : new { project.Move, project.Target, project.SignedMonth,
                project.Due, project.PaidResearchMonths },
            mask = book?.Mask is not { } mask ? null : new { mask.Funded, mask.Product.Id, mask.Product.LaunchMonth,
                respin = mask.Product.RespinDue > 0 }, planMonth = book?.PlanMonth, priorOrder = book?.Order,
            beforeIntake = model == null ? null : DmHardwareStock(firm, model) };
    }

    private void ObserveDmHardwareQualification(IndustryRivalFirm firm, IndustryHardwareProduct product, bool qualified,
        CompetitorFactoryOrder accepted)
    {
        var row = DmHardwareSupplyRowFor(firm, product?.Id ?? firm.ModelQuarter + 1);
        if (!qualified) row.Factory = product?.F13Service.Incident != null ? "service_incident" : "no_qualified_model";
        row.AcceptedUnits = accepted?.Units;
        row.Qualification = new { qualified, order = accepted, form = qualified ? product.Blueprint.Form.ToString() : null,
            launchMonth = qualified ? product.LaunchMonth : (int?)null,
            afterIntake = qualified ? DmHardwareStock(firm, product) : null };
    }

    private static object DmHardwareStock(IndustryRivalFirm firm, IndustryHardwareProduct product) => new
    {
        factory = product.Inventory, cut = product.BinBook.Stock,
        dealer = firm.Manufacturing.Dealers.Shelves.Where(lot => lot.Device == product.Id).Sum(lot => (long)lot.Units),
        inTransit = product.InTransit.GroupBy(lot => lot.DueMonth).OrderBy(lots => lots.Key)
            .Select(lots => new { dueMonth = lots.Key, units = lots.Sum(lot => (long)lot.Units) }).ToArray(),
        cutInTransit = product.BinBook.Pending.Sum(lot => (long)lot.Units)
    };

    private void ObserveDmHardwareShelf(IndustryRivalFirm firm, IndustryHardwareProduct product, string shelf)
    {
        DmHardwareSupplyRowFor(firm, product.Id).Shelf = shelf;
        if (ActiveDmHardwareChannels is { } trace)
            foreach (var item in trace.Annual)
                if (item.RuntimeId == product.Id && item.Sku == RivalRegionalModel(firm, product)) item.Shelf = shelf;
    }

    private void ObserveDmHardwareRetail(RegionalShelf orders)
    {
        if (ActiveDmHardwareChannels is { Sampled: false } trace)
        {
            trace.Sampled = true;
            EmitDmHardwareChannels(trace, "provisional");
        }
        var dmOffers = DynamicMarketMonth?.Retail?.Offers?.Values
            .Where(offer => offer.Kind == DmExposureProductKind.Hardware).ToLookup(offer => offer.ProductId);
        foreach (var firm in MarketRivals.Firms.Where(firm => firm.Manufacturing != null))
        {
            var book = firm.Manufacturing;
            var receipts = book.RecentRetail.LastOrDefault(close => close.Month == GameMonth);
            foreach (var product in book.Models)
            {
                var row = DmHardwareSupplyRowFor(firm, product.Id);
                if (row.Shelf == null) row.Shelf = "not_in_vendor_shelf";
                string sku = RivalSkuId(firm, product), model = RivalRegionalModel(firm, product);
                IReadOnlyList<RegionalQuota> quoted = orders.Quotas.TryGetValue(sku, out var flagship) ? flagship : [];
                IReadOnlyList<RegionalQuota> cut = orders.Quotas.TryGetValue(EngineeringCutId(sku), out var cutRows) ? cutRows : [];
                var sales = receipts?.Products.Where(receipt => receipt.Model == product.Id).ToArray();
                row.RetailUnits = sales?.Sum(sale => (long)sale.Units) ?? 0;
                row.HadStock = row.RetailUnits > 0 || product.Inventory > 0 || product.BinBook.Stock > 0 ||
                    book.Dealers.Shelves.Any(lot => lot.Device == product.Id && lot.Units > 0);
                int segment = HardwareSegment(product.Blueprint);
                row.QuoteObserved = row.Shelf == "candidate" && segment == 0 && !product.Blueprint.Workstation &&
                    orders.QuotedSegments.Contains(segment);
                row.HasRegionalQuota = quoted.Count > 0 || cut.Count > 0;
                row.DmQuoteObserved = row.Shelf == "candidate" && segment == 0 && !product.Blueprint.Workstation && dmOffers != null;
                row.HasDmQuote = dmOffers != null && (dmOffers[model].Any() || dmOffers[EngineeringCutId(model)].Any());
                row.EmptyStock = product.InTransit.Any(lot => lot.Units > 0) || product.BinBook.Pending.Any(lot => lot.Units > 0)
                    ? "in_transit_without_stock" : row.Qualification == null ? "no_stock_production_unobserved" :
                    row.AcceptedUnits is null or 0 ? "no_accepted_production_units" :
                    row.Built == 0 ? "production_zero" : "no_available_stock";
                row.Retail = new { form = product.Blueprint.Form.ToString(), segment,
                    product.Blueprint.Workstation, product.LaunchMonth, respin = product.RespinDue > 0,
                    incident = product.F13Service.Incident != null, stock = DmHardwareStock(firm, product),
                    boardPreload = product.Blueprint.Preload,
                    safetyFilings = product.F24Safety?.Select(a => new { a.Region, a.FiledMonth, a.ReadyMonth }).ToArray(),
                    flagshipQuotas = quoted.Select(q => new { q.Region, q.Units }).ToArray(),
                    cutQuotas = cut.Select(q => new { q.Region, q.Units }).ToArray(),
                    dmRegions = dmOffers == null ? null : dmOffers[model].Select(o => o.Region).OrderBy(r => r, StringComparer.Ordinal).ToArray(),
                    dmCutRegions = dmOffers == null ? null : dmOffers[EngineeringCutId(model)].Select(o => o.Region)
                        .OrderBy(r => r, StringComparer.Ordinal).ToArray(), sales };
            }
        }
    }
}
#endif
