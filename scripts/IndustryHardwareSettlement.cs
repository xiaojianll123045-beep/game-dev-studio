using System;
using System.Collections.Generic;
using System.Linq;

public sealed record CompetitorRetailReceipt(int Model, int Orders, int Units, int CutOrders, int CutUnits, double Gross, double Basis);
public sealed record CompetitorRetailMonth(int Month, List<CompetitorRetailReceipt> Products, Dictionary<string,int> Regions, Dictionary<string,int> CutRegions, double AfterSales = 0);

public partial class GameManager
{
    // Market inputs apply to both buyers. Process experience, line condition and research belong to the owner.
    private IndustryHardwareQuote ProductionBoardQuote(IndustryHardwareBlueprint board, IndustryHardwareLimits limits,
        double starts, double efficiency, bool cross, bool risk, double utilization, double usedD0,
        double service = 0, bool drm = false, double packaging = 0, double memoryLoad = 1, double retention = 1,
        double? transferredDensity = null, double standardCostFactor = 1, double restorationGrade = 1, bool isPlayerOwned = true)
    {
        double ownedDefectDensityMultiplier = isPlayerOwned && board.ChipId == null && HasIndustryCampaign
            ? LegacyTalents.GetProcessYieldMultiplier() : 1;
        var quote = IndustryHardwareDesign.Quote(board, starts, efficiency, limits, cross, service, drm,
            Engineering.FoundryStarts.GetValueOrDefault(board.Process), risk, utilization, packaging, memoryLoad,
            EngineeringMemoryPrice, retention, standardCostFactor, usedD0, transferredDensity, restorationGrade,
            HardwarePreloadOverhead(board), ownedDefectDensityMultiplier);
        return ApplyProductionQuoteAdjustments(quote, board);
    }

    private IndustryHardwareQuote ApplyProductionQuoteAdjustments(IndustryHardwareQuote quote, IndustryHardwareBlueprint board)
    {
        quote = ApplyNodeCostCatchUp(quote, board);
        return EngineeringEmbargo ? quote with { OutsourcedBom = quote.OutsourcedBom * 1.18, FoundryInvoice = quote.FoundryInvoice * 1.18 } : quote;
    }

    private IndustryHardwareLimits RivalBoardLimits(IndustryRivalFirm firm, IndustryHardwareBlueprint board) =>
        new(QualifiedHardwareGeneration, board.Process, firm.Sdk, firm.Sdk, 1, IndustryCrisisMaterialFactor);

    private double? RivalTransferredDensity(IndustryRivalFirm firm, int node) =>
        RivalTransferredDensity(firm, node, IndustryTech.RivalDefects, Engineering.RivalDensity);

    private static double? RivalTransferredDensity(IndustryRivalFirm firm, int node,
        Dictionary<string, double> observedDensity, Dictionary<int, double> sharedDensity)
    {
        double? acquired = firm.ProcessDensity.TryGetValue(node, out double density) ? density : null;
        if (observedDensity.TryGetValue(node + "/" + firm.Name, out double observed))
            acquired = Math.Min(acquired ?? observed, observed);
        return sharedDensity.TryGetValue(node, out double shared) ? Math.Min(acquired ?? shared, shared) : acquired;
    }

    private IndustryHardwareQuote RivalBoardQuote(IndustryRivalFirm firm, IndustryHardwareBlueprint board,
        IndustryHardwareProduct product = null, RivalPrefetchModel? prefetchModel = null)
    {
        var book = firm.Manufacturing;
        product ??= book?.Models.Find(p => ReferenceEquals(p.Blueprint, board) || ReferenceEquals(firm.ModelBlueprints.GetValueOrDefault(p.Id - 1), board));
        var line = firm.DivestedLines.Find(l => l.RetoolUntil <= GameMonth && l.Fits(board));
        bool legacyModel = product == null && firm.ShippedModels.GetValueOrDefault(firm.ModelQuarter)?.TotalShipped > 0 &&
            ReferenceEquals(firm.ModelBlueprints.GetValueOrDefault(firm.ModelQuarter), board);
        board = NormalizeChipBoard(board);
        int node = board.Process;
        double grade = product != null || legacyModel ? product?.TechRestorationGrade ?? 1 :
            BoardRestorationGrade(RivalTechCompany(firm.Name), board);
        IndustryHardwareQuote ReferenceQuote() => ProductionBoardQuote(board, RivalBoardLimits(firm, board),
            book?.WaferStarts.GetValueOrDefault(node) ?? 0,
            1, product?.CrossArchitecture == true, board.RiskProduction && (product == null || product.RiskUntil > GameMonth),
            book?.FabUtilization ?? 1, CourtD0(line), transferredDensity: RivalTransferredDensity(firm, node),
            standardCostFactor: RivalFormatBomFactor(firm, board), restorationGrade: grade, isPlayerOwned: false);

        var forecast = prefetchModel.HasValue && board.OfficeBuild == null ? CurrentMonthPrefetch()?.Boards : null;
        IndustryHardwareQuote quote;
        if (forecast?.IsCompletedSuccessfully == true && forecast.Result is { } boards &&
            boards.TryGetValue(prefetchModel.Value, out var predicted)) {
            var limits = RivalBoardLimits(firm, board);
            var inputs = CaptureRivalBoardInputs(firm, board, limits, product, line, grade, GameMonth);
            bool matches = inputs == predicted.Inputs;
            var physics = matches ? predicted.Physics : inputs.Calculate();
            quote = ApplyProductionQuoteAdjustments(inputs.Finish(board, limits, physics, EngineeringMemoryPrice), board);
#if DEBUG
            if (VerifyMonthPrefetchResults && quote != ReferenceQuote())
                throw new InvalidOperationException($"Month {GameMonth}: board quote differs for {prefetchModel.Value.Maker}/{prefetchModel.Value.Quarter}");
#endif
            ObserveMonthPrefetch(prefetchModel.Value, "board", matches ? "reused" : "recomputed");
        } else {
            quote = ReferenceQuote();
            if (prefetchModel.HasValue) ObserveMonthPrefetch(prefetchModel.Value, "board", "computed");
        }
        quote = ApplyPurchasedChipQuote(quote, board, RivalTechCompany(firm.Name));
        var source = RivalOpeningSupply(firm);
        if (source is { ChipCostFactor: > 1 }) quote = quote with { OutsourcedBom = quote.OutsourcedBom * source.ChipCostFactor,
            FoundryInvoice = quote.FoundryInvoice * source.ChipCostFactor };
        return IndustryCommercialEdition(board) ? IndustryCommercialQuote(board, quote with { Alpha = 0 }) : quote;
    }

    private double RivalFormatBomFactor(IndustryRivalFirm firm, IndustryHardwareBlueprint board) =>
        Crisis.Standards.Any(w => FrontierFormatUses(board, w.Medium) &&
            (w.Result == "won" && B11StandardBacksPlayer(w, firm.Name) ||
             w.Result == "lost" && (w.Sponsor == firm.Name || w.B11FinalVotes?.GetValueOrDefault(firm.Name) == w.Sponsor))) ? WinningFormatBomFactor : 1;

    private sealed record RivalRetailSku(IndustryRivalFirm Firm, IndustryHardwareProduct Product, IndustryHardwareQuote Quote,
        double Catalog, IndustryHardwareOffer Flagship, bool ListFlagship, IndustryHardwareOffer Cut)
    {
        internal IEnumerable<IndustryHardwareOffer> Offers()
        {
            if (ListFlagship) yield return Flagship;
            if (Cut != null) yield return Cut;
        }
    }

    private static string RivalRegionalModel(IndustryRivalFirm firm, IndustryHardwareProduct product) =>
        firm.AcquiredPlayerHardware ? RivalHardwareId(product) :
        "rival/" + IndustryReplay.StudioKey(firm.Name) + "/" + (product.Id - 1);

    private static string RivalSkuId(IndustryRivalFirm firm, IndustryHardwareProduct product) => firm.AcquiredPlayerHardware
        ? "acquired-retail/" + product.Id : product.Id == firm.ModelQuarter + 1
        ? "rival/" + IndustryReplay.StudioKey(firm.Name) : RivalRegionalModel(firm, product);

    private List<RivalRetailSku> ReadRivalRetailShelf()
    {
        var vendors = MarketRivals.Firms.Where(RivalRetailVendor).Where(f => f.Manufacturing?.Models.Count > 0).ToArray();
        var result = new List<RivalRetailSku>();
        if (vendors.Length == 0) return result;
        RivalCatalogInputs catalogInputs = null;
        var released = new Lazy<(GameProject Game, string Owner, int First, int Lifetime)[]>(() => B02OsGameCatalog().ToArray());
        foreach (var firm in vendors) {
            var studio = RivalStudio(firm.Name);
            double following = studio.Fans + firm.ShippedModels.Values.Sum(model => (double)model.Players);
            bool manufacturing = PopulationDeviceMaker(firm);
            var acquiredModel = manufacturing && firm.AcquiredPlayerHardware ? AcquiredFactoryModel(firm) : null;
            var dealerModels = firm.Manufacturing.Dealers.Shelves.Select(lot => lot.Device).ToHashSet();
            foreach (var product in firm.Manufacturing.Models) {
                if (product.LaunchMonth > GameMonth || product.RespinDue > 0 || product.F13Service.Incident != null) {
#if DEBUG
                    if (ObservingDmHardwareSupply) ObserveDmHardwareShelf(firm, product, product.LaunchMonth > GameMonth
                        ? "before_launch" : product.RespinDue > 0 ? "respin" : "service_incident");
#endif
                    continue;
                }
                if (OpenDmFirmCapacity != null && !firm.AcquiredPlayerHardware && product.LaunchMonth > 0 &&
                    DmFirmHouseholdDesktop(product.Blueprint) && !WorldTechnology.IsAvailable(DmFirmDesktopFormTech) &&
                    !CanUseValidatedDmDesktop(firm, product.Blueprint)) {
#if DEBUG
                    if (ObservingDmHardwareSupply) ObserveDmHardwareShelf(firm, product, "desktop-design-unverified");
#endif
                    continue;
                }
                bool current = manufacturing && (firm.AcquiredPlayerHardware ? product == acquiredModel : product.Id == firm.ModelQuarter + 1);
                bool flagship = current || product.Inventory > 0 || dealerModels.Contains(product.Id);
                bool cut = product.Blueprint.Binning && product.BinBook.Listed && (current || product.BinBook.Stock > 0);
#if DEBUG
                if (ObservingDmHardwareSupply) ObserveDmHardwareShelf(firm, product, flagship || cut ? "candidate" : "no_listed_sku");
#endif
                if (!flagship && !cut && product.BinBook.Stock == 0) continue;
                double catalog = MonthPrefetchEnabled && HasIndustryCampaign
                    ? ResolveRivalCatalog(catalogInputs ??= CaptureRivalCatalogInputs(GameMonth), firm, product.Id - 1)
                    : RivalSoftwareCatalog(firm, product.Id - 1);
                result.Add(QuoteRivalSku(firm, product, studio, following, catalog, flagship, cut, released));
            }
        }
        return result;
    }

    private RivalRetailSku QuoteRivalSku(IndustryRivalFirm firm, IndustryHardwareProduct product, AIStudio studio,
        double following, double catalog, bool flagship, bool cut,
        Lazy<(GameProject Game, string Owner, int First, int Lifetime)[]> released = null)
    {
        var board = product.Blueprint with { Price = ShelfPrice(firm, product) };
        var quote = RivalBoardQuote(firm, board, product, new(firm.Name, product.Id - 1));
        quote = quote with { Performance = quote.Performance * product.F13Service.PerformanceFactor };
        var offer = HardwareConsumerOffer(RivalSkuId(firm, product), board, quote, RivalBoardLimits(firm, board),
            IndustryHardwareDesign.RemainingFatigue(product, GameMonth), catalog);
        offer = HardwareCatalogOffer(offer, product, firm, BankArea(firm.Name).ToString(), offer.RequiresCatalog ? released?.Value : null);
        if (IndustryHardwareDesign.IsPlatform(board.Form) && !IndustryCommercialEdition(board))
            offer = offer with { Value = offer.Value + (studio.Reputation - 50) / 100d, AnnouncedWait = CompetitorWait(firm.Name) };
        if (UsesMarketGrowth) offer = offer with { Following = following };
        return new(firm, product, quote, catalog, offer, flagship, cut ? EngineeringCutOffer(offer, product, quote, firm) : null);
    }

    private IndustryHardwareOffer HardwareConsumerOffer(string id, IndustryHardwareBlueprint board, IndustryHardwareQuote quote,
        IndustryHardwareLimits limits, double fatigue, double catalog) => IndustryHardwareMarkets.Offer(id, board,
            UsesHouseholdDisplay(board) ? quote with { Performance = HouseholdDisplayPerformance(quote.Performance) } : quote,
            limits, fatigue, catalog);

    private sealed record HardwareDealerListing(ChannelItem Item, string[] Awards, Dictionary<string,int> OutletOrders);

    private List<HardwareDealerListing> ReadHardwareDealerListings()
    {
        var result = new List<HardwareDealerListing>();
        if (Channels.Awards.Count == 0 && Channels.Shelves.Count == 0) return result;
        OpenRegionalHardwareMonth();
        var awards = Channels.Awards.Where(a => a.Won && GameMonth >= a.Bid.Close && GameMonth - a.Bid.Close < 3)
            .ToLookup(a => a.Bid.Item, a => a.Bid.Region);
        var stock = Channels.Shelves.Where(l => l.Units > 0).ToLookup(l => l.Device, l => l.Region);
        foreach (var item in HardwareChannelItems(p => p.F13Service.Incident == null && (stock.Contains(p.Id) || !p.Retired && awards.Contains(RivalHardwareId(p))))) {
            var signed = awards[item.Id].Distinct().ToArray();
            var outlets = stock[item.Device.Id].Concat(signed).ToHashSet(StringComparer.Ordinal);
            var orders = OpeningRegionalRules.Regions.Where(r => outlets.Contains(r.Id) && HardwareSafetyMarketOpen(item.Device, r.Id))
                .ToDictionary(r => r.Id, r => RegionalOrders(r, item));
            result.Add(new(item, signed, orders));
        }
        return result;
    }

    private (IndustryHardwareMarket Market, RegionalShelf Region) QuoteHardwareSegment(int segment,
        List<IndustryHardwareOffer> offers, IEnumerable<RivalRetailSku> competitors, RegionalShelf rivalOrders, IndustryMarketPeriod? era)
    {
        rivalOrders.QuotedSegments.Add(segment);
        rivalOrders.Dealers ??= ReadHardwareDealerListings();
        var dealers = rivalOrders.Dealers.Where(d => HardwareSegment(d.Item.Device.Blueprint) == segment).ToArray();
        var directIds = offers.Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
        var shelfOnly = new Dictionary<string,HashSet<string>>(StringComparer.Ordinal);
        foreach (var dealer in dealers.Where(d => !directIds.Contains(d.Item.Id))) {
            var p = dealer.Item.Device;
            var quote = HardwareQuote(p.Blueprint, HardwareEfficiency(p.Blueprint), p.CrossArchitecture);
            offers.Add(PlayerHardwareOffer(dealer.Item.Id, p.Blueprint, quote, HardwareLimits,
                IndustryHardwareDesign.RemainingFatigue(p, GameMonth), ModelCatalog(p)));
            shelfOnly.Add(dealer.Item.Id, dealer.OutletOrders.Keys.ToHashSet(StringComparer.Ordinal));
        }
        foreach (var sku in competitors.Where(s => s.ListFlagship && s.Product.Inventory == 0 &&
            (!PopulationDeviceMaker(s.Firm) || (s.Firm.AcquiredPlayerHardware
                ? s.Product != AcquiredFactoryModel(s.Firm) : s.Product.Id != s.Firm.ModelQuarter + 1)))) {
            shelfOnly[sku.Flagship.Id] = sku.Firm.Manufacturing.Dealers.Shelves
                .Where(l => l.Device == sku.Product.Id && l.Units > 0).Select(l => l.Region).ToHashSet(StringComparer.Ordinal);
        }
        var market = IndustryHardwareMarkets.Allocate(offers, IndustryYear, GameMonth, era);
        double available = IndustryCrisisDemandFactor * (segment == 0 ? 1 : HomeEconomicConfidence) * (segment is 1 or 3 ? .23 : segment == 2 ? .72 : 1);
        market = market with { PerformancePool = (int)(market.PerformancePool * available), ExperiencePool = (int)(market.ExperiencePool * available) };
        if (segment == 4) market = ApplyPeripheralDemand(market, offers, competitors);
        market = B08ReturnHardwareStockouts(segment, market);
        if (segment == 3) market = QuoteInstitutionDevices(market, offers, competitors);
        var regional = segment == 0 ? QuoteRegionalHardware(offers, market, era, shelfOnly) : null;
        if (regional != null) {
            if (Hardware.Products.Any(product => regional.Quotas.TryGetValue(RivalHardwareId(product), out var regionalListings) &&
                regionalListings.Count > 0 && CompatibleThirdPartyCatalogue(product) > 0))
                RecordStudioPractice(StudioLegacy.Branch.PlatformEcosystem, 1);
            market = regional.Market;
            var own = offers.Where(o => o.Id.StartsWith("hw/", StringComparison.Ordinal));
            MarketRivals.PerformanceShare = own.Sum(o => market.Shares[o.Id].Performance);
            MarketRivals.ValueShare = own.Sum(o => market.Shares[o.Id].Experience);
            MarketRivals.WaitingShare = (market.Wait.Performance + market.Wait.Experience) / 2;
        }
#if DEBUG
        var observedOffers = ObservingCheckpointRivalShelf()
            ? new Dictionary<IndustryRivalFirm, (int SkuCount, int ValidPriceCount, int NonPositivePriceCount, int NonFinitePriceCount)>()
            : null;
#endif
        foreach (var sku in competitors) {
#if DEBUG
            var counts = observedOffers?.GetValueOrDefault(sku.Firm) ?? default;
#endif
            foreach (var offer in sku.Offers()) {
#if DEBUG
                if (observedOffers != null) {
                    double price = ReferenceEquals(offer, sku.Flagship) ? sku.Quote.Retail : offer.PriceRatio * sku.Quote.Envelope.Price;
                    counts.SkuCount++;
                    if (!double.IsFinite(price)) counts.NonFinitePriceCount++;
                    else if (price > 0) counts.ValidPriceCount++;
                    else counts.NonPositivePriceCount++;
                }
#endif
                rivalOrders.Quotas[offer.Id] = regional == null
                    ? QuoteRivalGlobalRetail(sku, offer.Id, market.Orders(offer.Id)) : regional.Quotas[offer.Id];
                if (segment == 0) sku.Firm.MarketShare += (market.Shares[offer.Id].Performance + market.Shares[offer.Id].Experience) / 2;
            }
#if DEBUG
            if (observedOffers != null) observedOffers[sku.Firm] = counts;
#endif
        }
#if DEBUG
        if (observedOffers != null) {
            int month = GameMonth;
            var firms = observedOffers.Select(row => new { firm = IndustryReplay.StudioKey(row.Key.Name),
                row.Value.SkuCount, row.Value.ValidPriceCount, row.Value.NonPositivePriceCount, row.Value.NonFinitePriceCount }).ToArray();
            PublishAfterMonth(() => Godot.GD.Print("DM_HARDWARE_RIVAL_SHELF " + System.Text.Json.JsonSerializer.Serialize(new {
                month, segment, complete = true, firms })));
        }
#endif
        // Non-platform segments have a global order book. Regional outlets may fill a portion
        // of their model's orders. The existing direct route settles the rest at home.
        if (regional == null && dealers.Length > 0) {
            regional = new RegionalShelf();
            foreach (var offer in offers)
                regional.Quotas[offer.Id] = [new(null, market.Orders(offer.Id), HomeRegion, RegionPrice(HomeRegion))];
        }
        foreach (var dealer in dealers) {
            var item = dealer.Item;
            if (dealer.OutletOrders.Count == 0) continue;
            var rows = regional.Quotas[item.Id];
            int total = regional.Orders(item.Id);
            if (segment != 0) {
                var outlets = dealer.OutletOrders.ToArray();
                var demand = AllocateCompetitorStock(outlets.Select(r => r.Value).ToArray(), total, GameMonth);
                rows.Clear();
                for (int i = 0; i < outlets.Length; i++) rows.Add(new(null, demand[i], outlets[i].Key));
            }
            int quoted = regional.Orders(item.Id);
            CloseHardwareDealer(dealer, rows, directIds.Contains(item.Id));
            if (segment != 0) {
                int remaining = regional.Orders(item.Id);
                int filled = quoted - remaining;
                if (!directIds.Contains(item.Id)) B08RecordHardwareStockout(segment, remaining, item.Device.Blueprint);
                rows.Clear();
                rows.Add(new(null, HardwareSafetyMarketOpen(item.Device, HomeRegion) ? total - filled : 0, HomeRegion, RegionPrice(HomeRegion)));
            }
        }
        return (market, regional);
    }

    private void CloseRivalRetailMonth(List<RivalRetailSku> shelf, RegionalShelf orders)
    {
        // A retired model can still have a dealer lot after its last active segment disappears.
        foreach (int segment in orders.Dealers.Select(d => HardwareSegment(d.Item.Device.Blueprint)).Distinct())
            if (!orders.QuotedSegments.Contains(segment)) QuoteHardwareSegment(segment, [], [], orders, MarketPeriodAt(GameMonth));
        var byFirm = shelf.ToLookup(sku => sku.Firm);
        foreach (var firm in MarketRivals.Firms.Where(RivalRetailVendor))
            CloseCompetitorRetail(firm, RivalStudio(firm.Name), orders, byFirm[firm]);
        foreach (var sale in orders.CompetitorSales) sale.Area?.Sell(GameMonth, sale.Model, sale.Form, sale.Units, sale.DeviceForm);
#if DEBUG
        if (ObservingDmHardwareSupply) ObserveDmHardwareRetail(orders);
#endif
    }

#if DEBUG
    private bool ObservingCheckpointRivalShelf() => SteamManager.QaIsolationActive && _closingMonth && Kernel.InFlight == GameMonth &&
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GDT_CHECKPOINT_DIAGNOSTIC_COMPANIES")) &&
        int.TryParse(Environment.GetEnvironmentVariable("GDT_CHECKPOINT_DIAGNOSTIC_FIRST"), out int first) &&
        int.TryParse(Environment.GetEnvironmentVariable("GDT_CHECKPOINT_DIAGNOSTIC_LAST"), out int last) &&
        GameMonth >= first && GameMonth <= last;
#endif

    private void CloseHardwareMonthWithoutPlayer()
    {
        var shelf = ReadRivalRetailShelf();
        var orders = new RegionalShelf();
        foreach (var firm in MarketRivals.Firms) firm.MarketShare = 0;
        var groups = shelf.ToLookup(sku => HardwareSegment(sku.Product.Blueprint));
        foreach (int segment in groups.Select(g => g.Key).Append(0).Distinct())
            QuoteHardwareSegment(segment, groups[segment].SelectMany(sku => sku.Offers()).ToList(), groups[segment], orders, MarketPeriodAt(GameMonth));
        CloseRivalRetailMonth(shelf, orders);
    }

    private static IEnumerable<HouseholdShipment> RivalHouseholdShipments(IndustryRivalModel sale, IndustryHardwareBlueprint board,
        string company, int modelQuarter)
    {
        string receipt = ProductReceiptId(company, modelQuarter);
        int? flagship = sale.ShippedUnits.HasValue ? sale.FirstFlagshipInstall : sale.FirstShipment;
        if (flagship is int flagMonth) yield return new(board, company, flagMonth, receipt, sale.FirstShipment);
        if (sale.FirstCutInstall is int cutMonth) yield return new(board, company, cutMonth, receipt, sale.FirstShipment, true);
    }
}
