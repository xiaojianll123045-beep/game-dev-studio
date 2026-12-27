using System;
using System.Collections.Generic;
using System.Linq;

public partial class IndustryCampaignData
{
    public IndustryDistributionState ExternalChannels { get; set; } = new();
}

public sealed record HardwareDealerPreload(string Owner, string Hardware, string Region, IndustryHardwarePreload Preload, int Units);

public sealed partial class IndustryHardwareDevelopmentState
{
    public List<HardwareDealerPreload> DealerPreloads { get; set; } = new();
}

public partial class GameManager
{
    private IndustryDistributionState Channels => Industry.ExternalChannels ??= new();
    private sealed record ChannelItem(string Id, string Name, string Category, double Price, double Appeal,
        double Buyers, IndustryHardwareProduct Device = null, GameProject Game = null, AIStudio Partner = null, long WorkSerial = 0, double ReferencePrice = 0);

    private IEnumerable<ChannelItem> HardwareChannelItems(Func<IndustryHardwareProduct,bool> listed = null)
    {
        foreach (var p in Hardware.Products.Where(p => p.FirstSale != null && (listed == null || listed(p)) && !IndustryCommercialEdition(p.Blueprint))) {
            double price = HardwareQuote(p.Blueprint, HardwareEfficiency(p.Blueprint), p.CrossArchitecture).Retail;
            yield return new(RivalHardwareId(p), p.Name, p.Blueprint.Form.ToString(), price, .75, 0, Device:p);
        }
    }
    private IEnumerable<ChannelItem> ChannelItems()
    {
        foreach (var item in HardwareChannelItems()) yield return item;
        foreach (var item in SoftwareChannelItems()) yield return item;
    }
    private IEnumerable<ChannelItem> SoftwareChannelItems()
    {
        if (!EraOnline) yield break;
        foreach (var g in _devMgr.ReleasedGameSources().Where(g => OwnCatalogueTitle(CatalogueOrigin(g)) &&
            g.PlatformTarget == null && g.Platform is Platform.All or Platform.PC && !FranchiseHoldsWork(g.PlatformCatalogId))) {
            if (g.Market == null) continue;
            var terms = GameReleasePricing.At(g, g.Market, GameMonth);
            if (terms.Model != PriceModel.BuyToPlay || terms.SalePrice <= 0) continue;
            double buyers = g.Market.Receipts.LastOrDefault(r => r.Month == GameMonth - 1)?.Units ?? 0;
            yield return new("game/" + g.DesktopId, g.Name, "PC", terms.SalePrice, g.ReleaseReviewScore / 100d, buyers, Game:g,
                ReferencePrice: g.Market.BaseReferencePrice > 0 ? g.Market.BaseReferencePrice : g.Market.ReferencePrice);
        }
        if (!OpenRegionalStore) yield break;
        foreach (var row in ReadCommerceMarket().Rivals.Where(r => r.Release.Distribution?.Model?.SystemId == null &&
            (r.Release.Distribution?.Exclusive != true || r.Release.Distribution.Until >= 0 && GameMonth > r.Release.Distribution.Until))) {
            if (row.Release.MarketSales?.F05Certificate != null) continue;
            var product = new StudioGameSeller(this, _competitor, row.Owner, row.Release).Product();
            var terms = GameReleasePricing.At(product, product.Market, GameMonth);
            if (terms.Model != PriceModel.BuyToPlay || terms.SalePrice <= 0) continue;
            yield return new("partner/" + StudioTitleKey(row.Owner.Name, row.Release), row.Release.Name + " · " + row.Owner.Name,
                "PC", terms.SalePrice, row.Release.Score / 100d, row.Buyers, Partner:row.Owner, WorkSerial:row.Release.WorkSerial,
                ReferencePrice: product.Market?.BaseReferencePrice is > 0 ? product.Market.BaseReferencePrice : product.Market?.ReferencePrice ?? 0);
        }
    }
    private bool OpenRegionalStore => !Channels.ExternalDigital && Distribution.Platform == "open" && CommerceOperating("store");
    private static string StudioTitleKey(string owner, AIStudio.AIGameRelease game) => $"{owner.Length}/{owner}/{game.ReleaseMonth}/{game.Name}";
    private double RegionPrice(string region) => Empire.PriceIn(region);

    internal double RegionalGameDemandFactor(Platform platform, int month)
    {
        double weighted=0, size=0;
        foreach(var r in OpeningRegionalRules.Regions) {
            double weight=EmpireState.Tam(r,CalendarYearAt(month))*(platform switch { Platform.Console=>r.Console,Platform.PC=>r.Pc,Platform.Mobile=>1-r.Console-r.Pc,_=>1 });
            size+=weight; weighted+=weight*EconomyDemand(r.Id);
        }
        return size>0 ? weighted/size : 1;
    }

    private double DealerPrice(IndustryHardwareProduct p, string region) => HardwareQuote(p.Blueprint, HardwareEfficiency(p.Blueprint), p.CrossArchitecture).Retail * RegionPrice(region);
    private bool SetDistributionPrice(string region, double ratio, double? expectedProtection = null)
    {
        if (!PreviewHardwareRegionalPrice(region, ratio).Allowed) return false;
        if (expectedProtection.HasValue && Math.Abs(DistributionProtectionQuote(region, ratio) - expectedProtection.Value) >= .005) return false;
        Empire.RegionPrices[region] = ratio;
        ProtectDealerStock();
        return true;
    }
    private void ProtectDealerStock()
    {
        Channels.Protect((id,region) => Hardware.Products.Find(p => p.Id == id) is { } p ? DealerPrice(p,region) : 0);
        double pay = Math.Min(Channels.ProtectionDue, Math.Max(0,_res.Money));
        if (pay > 0 && _res.SpendMoney((float)pay,"industry_hardware",BusinessText("渠道价保","Retail price protection"))) {
            Channels.ProtectionDue -= pay;
            Channels.ProtectionPaid += pay;
        }
        Channels.PayMarkdown(GameMonth, () => _res.Money, (region,amount) => _res.SpendMoney(amount,"industry_hardware",
            BusinessText("渠道陈列补偿","Dealer markdown allowance") + " · " + DistributionRegionName(region)));
    }
    private decimal PayCompetitorMarkdown(IndustryDistributionState dealers, AIStudio studio) =>
        dealers.PayMarkdownExact(GameMonth, () => studio.Wallet.Available, (_, paid) =>
            studio.PostCash(-(double)paid, StudioCashKind.Expense, "dealer-markdown", exact: -paid));
    private void SettleCompetitorMarkdown()
    {
        foreach (var firm in MarketRivals.Firms) {
            if (firm.Manufacturing is not {} factory || factory.Dealers.MarkdownDue <= 0 || RivalStudio(firm.Name) is not {} studio) continue;
            double cash = -(double)PayCompetitorMarkdown(factory.Dealers, studio);
            if ((factory.QuarterCloseMonth ?? factory.MarketMonth) == GameMonth) factory.ClosedCash += cash;
            else factory.QuarterCash += cash;
        }
    }
    private void ObserveRegionLock()
    {
        if (IndustryRivalAccessOrder) Empire.RegionLock = false;
        if (Empire.RegionLock && Channels.LockObserved == false) {
            _devMgr.PlayerTrust = Math.Max(0, _devMgr.PlayerTrust - 3);
            _devMgr.PublisherReputation = Math.Max(0, _devMgr.PublisherReputation - .03f);
            Empire.Antitrust = Math.Min(1, Empire.Antitrust + .25);
        }
        Channels.LockObserved = Empire.RegionLock;
    }
    internal bool SetDistributionLock(bool locked)
    {
        if (!HasIndustryCampaign || locked && IndustryRivalAccessOrder) return false;
        Channels.LockObserved ??= Empire.RegionLock;
        Empire.RegionLock = locked;
        ObserveRegionLock();
        return true;
    }
    private (string Name,int Offer) DistributionOpponent(EmpireRegion region, string category)
    {
        var rival = MarketRivals.Firms.Where(IndependentRival).Select(f => (f.Name,
            Offer:(int)Math.Min(Math.Max(0,RivalStudio(f.Name).Money) * .012,
                (120 + 650 * f.MarketShare + Math.Sqrt(Math.Max(0,f.LastOrders))) * region.Power *
                (category == "PC" && RivalSpecies(f) == CompetitorSpecies.ECOSYSTEM_HEGEMON || category == "Handheld" && RivalSpecies(f) == CompetitorSpecies.BLUE_OCEAN_TOYMASTER ? 1.4 : 1))))
            .OrderByDescending(b => b.Offer).ThenBy(b => b.Name,StringComparer.Ordinal).FirstOrDefault();
        return (rival.Name, Math.Max((int)(80 * region.Power),rival.Offer));
    }
    private bool BidDistribution(string region, string item, int amount, bool autoRenew = true, int? maximum = null, FixF13DealerPlan plan = FixF13DealerPlan.Standard)
    {
        if (!HasIndustryCampaign || amount is < 1 or > 1_000_000 || maximum < amount || maximum > 1_000_000) return false;
        var area = OpeningRegionalRules.Regions.FirstOrDefault(r => r.Id == region);
        var listing = ChannelItems().FirstOrDefault(p => p.Id == item);
        if (area == null || listing == null || listing.Device?.Retired == true) return false;
        var opponent = DistributionOpponent(area,listing.Category);
        bool placed = Channels.Place(new(region,listing.Category,item,IndustryDistributionState.Deadline(GameMonth),amount,opponent.Offer,opponent.Name, HardwarePlan: plan),
            cost => _res.Money >= cost);
        if (placed)
        {
            SetStandingBid(region, listing.Category, item, amount, maximum ?? amount, autoRenew, plan);
            FinalizeRegionalOffers();
            FollowRegionalOffers();
        }
        return placed;
    }
    private void FinalizeRegionalOffers()
    {
        for (int i = 0; i < Channels.Bids.Count; i++) {
            var bid = Channels.Bids[i];
            if (bid.FinalOffer || GameMonth < bid.Close - 1) continue;
            var region = OpeningRegionalRules.Regions.First(r => r.Id == bid.Region);
            var rival = DistributionOpponent(region,bid.Category);
            int response = rival.Offer;
            if (rival.Name != null && bid.Budget >= response)
                response += Math.Min(response / 2,(bid.Budget - response) / 2 + 1);
            Channels.Bids[i] = bid with { RivalBid = response, Rival = rival.Name, FinalOffer = true };
        }
    }
    private static int DistributionForm(IndustryDevice form) => form == IndustryDevice.Desktop ? 1 : form is IndustryDevice.Handheld or IndustryDevice.Touch ? 2 : 0;
    private double RegionTraffic(EmpireRegion region, ChannelItem item)
    {
        if (item.Device == null) {
            double support = item.Partner == null ? 1 : Math.Clamp(1 + 2 * (ExternalDistributionTax(region) - Distribution.Fee / 100d), .35, 1.4);
            if (OpenRegionalStore && CommerceComputeBypass) support *= .65;
            var regions = OpeningRegionalRules.Regions;
            double total = regions.Sum(r => EmpireState.Tam(r, IndustryYear) * r.Pc);
            var market = regions.First(r => r.Id == region.Id);
            return item.Buyers * EmpireState.Tam(market, IndustryYear) * region.Pc / Math.Max(1,total) * .15 * support;
        }
        int form = DistributionForm(item.Device.Blueprint.Form);
        return (Empire.Markets.GetValueOrDefault(region.Id)?.Available(form) ?? 0) * .001
            * OnsiteDemandMultiplier(region.Id, KernelNextBookMonth - 1);
    }
    // A player who buys a cheaper imported software licence still owns the machine. Express the
    // lost domestic royalty as a fraction of full-price equivalents on the surviving player base.
    internal double DistributionSoftwareArbitrage(IndustryHardwareProduct product)
    {
        if (Empire.RegionLock || !IndustryHardwareDesign.IsPlatform(product.Blueprint.Form)) return 0;
        var regions = OpeningRegionalRules.Regions;
        double domestic = 0, lost = 0;
        foreach (var dest in regions) {
            double price = RegionPrice(dest.Id);
            double preference = DistributionForm(product.Blueprint.Form) switch { 0 => dest.Console, 1 => dest.Pc, _ => 1 - dest.Console - dest.Pc };
            double demandValue = EmpireState.Tam(dest,IndustryYear) * preference * price;
            double leakage = 0;
            foreach (var source in regions) {
                double cheap = RegionPrice(source.Id);
                if (cheap >= price) continue;
                double imports = IndustryDistributionMarket.GrayShare(price,cheap,Math.Sqrt((PopulationRegion(dest.Id)?.GrayCapacity ?? dest.Gray) * (PopulationRegion(source.Id)?.GrayCapacity ?? source.Gray)),false);
                leakage = Math.Max(leakage,imports * (1 - cheap / price));
            }
            domestic += demandValue;
            lost += demandValue * leakage;
        }
        return domestic > 0 ? lost / domestic : 0;
    }
    private int RegionalOrders(EmpireRegion region, ChannelItem item) => IndustryDistributionMarket.Orders(RegionTraffic(region,item),
        item.Appeal, RegionPrice(region.Id), RegionalNominalPurchasingPower(region.Id), item.Device == null ? RegionalPiracy(region, item) : 0);

    private double RegionalPiracy(EmpireRegion region, ChannelItem item)
    {
        double basis = PopulationRegion(region.Id)?.Piracy ?? region.Piracy;
        double reference = item.ReferencePrice > 0 ? item.ReferencePrice : item.Price;
        string protection = item.Game?.CopyProtection ?? Distribution.Protection;
        const string medium = "digital";
        double unsecured = IndustryCommerceModel.Piracy(medium, "none", 0);
        if (unsecured > 0) basis *= IndustryCommerceModel.Piracy(medium, protection, CommerceServiceStrength(protection)) / unsecured;
        return IndustryDistributionMarket.PriceAdjustedPiracy(basis, reference > 0 ? item.Price * RegionPrice(region.Id) / reference : 0, RegionalNominalPurchasingPower(region.Id));
    }
    private static int HardwareDealerStock(IndustryDistributionState dealer, IndustryHardwareProduct model, string region) =>
        dealer.Shelves.Where(lot => lot.Device == model.Id && lot.Region == region).Sum(lot => lot.Units);

    private IndustryHardwarePreload DealerShipmentPreload(IndustryHardwareProduct model, string hardwareId, string owner, string region) =>
        F24ShipmentPreload(owner, hardwareId, new(region, MarketForm(model.Blueprint.Form).ToString(), "system"), model.Blueprint.Preload);

    private int DeliverLicensedHardware(IndustryDistributionState dealer, IndustryHardwareProduct model, AIStudio studio,
        string hardwareId, string owner, string destination, int requested, double grossUnitPrice, FixF13DealerPlan plan, double monthlySales)
    {
        string origin = studio == null ? HomeRegion : BankArea(studio.Name).ToString();
        int held = HardwareDealerStock(dealer, model, destination);
        // Use the same lot rounding and duty as F21DeliverHardware so settlement can commit before stock changes.
        decimal Duty(int count) => FixF21HardwareOrigin.Take(model, count, origin).Sum(lot => {
            double gross = grossUnitPrice * lot.Units;
            decimal invoice = Math.Round((decimal)gross - F21RetailTax(destination, GameMonth, gross), 2);
            decimal wholesale = Math.Round(invoice * (decimal)(1 - FixF13DealerTerms.Commission(plan)), 2);
            return F21FinishedDuty(destination, lot.ClearedRegion ?? lot.Origin, wholesale);
        });
        int units = SettleHardwareShipmentPreload(model, hardwareId, owner, destination, "dealer-delivery",
            Math.Min(requested, model.Inventory), Duty);
        if (units == 0 || !F21DeliverHardware(dealer, model, studio, destination, units, grossUnitPrice, plan,
            ((double)held + units) / Math.Max(1d, monthlySales))) return 0;
        if (DealerShipmentPreload(model, hardwareId, owner, destination) is { } preload)
            HardwareDevelopment.DealerPreloads.Add(new(owner, hardwareId, destination, preload, units));
        IndustryHardwareMarkets.RemoveStock(model, units);
        return units;
    }

    private (int Units, decimal Duty) TakeLicensedDealerStock(IndustryDistributionState dealer, IndustryHardwareProduct model,
        AIStudio studio, string hardwareId, string owner, string source, string destination, int requested, double grossUnitPrice)
    {
        int held = HardwareDealerStock(dealer, model, source);
#if DEBUG
        int wanted = requested;
#endif
        requested = Math.Min(requested, held);
#if DEBUG
        var trace = DmHardwareChannel(hardwareId, destination);
        if (trace != null && trace.Quote.VendorId != owner) trace = null;
        if (trace != null)
        {
            trace.DealerAllocated = (trace.DealerAllocated ?? 0) + requested;
            if (trace.Routes.Count < 6) trace.Routes.Add(new { source, held, wanted, allocated = requested,
                skip = wanted <= 0 ? "no_remaining_demand" : held <= 0 ? "no_source_shelf_stock" : null });
        }
#endif
        if (requested <= 0) return default;
        var credits = HardwareDevelopment.DealerPreloads;
        var preload = DealerShipmentPreload(model, hardwareId, owner, destination);
        bool gray = source != destination;
        var eligible = credits.Where(row => row.Owner == owner && row.Hardware == hardwareId && row.Region == source).ToArray();
        int prepaid = (int)Math.Min(held, eligible.Where(row => row.Preload == preload && !gray).Sum(row => (long)row.Units));
        decimal Duty(int count) {
            if (!gray) return 0;
            double gross = grossUnitPrice * count;
            decimal value = Math.Round((decimal)gross - F21RetailTax(source, GameMonth, gross), 2);
            return F21FinishedDuty(destination, source, value);
        }
        int units = SettleHardwareShipmentPreload(model, hardwareId, owner, destination, gray ? "dealer-gray" : "dealer-local",
            requested, Duty, prepaid);
        if (units == 0) return default;
        var shipment = gray ? F21ReexportHardware(dealer, model, studio, source, destination, units, grossUnitPrice)
            : (dealer.TakeStock(model.Id, source, units), 0d, 0m);
#if DEBUG
        if (trace != null)
        {
            if (shipment.Item1 < units) trace.ShipmentFailure ??= "dealer_shipment";
            if (trace.Routes.Count < 6) trace.Routes.Add(new { source, approved = units, shipped = shipment.Item1 });
        }
#endif
        int available = held - shipment.Item1;
        // Use matching credits first, then preserve only credits still backed by stock on the source shelf.
        int consumed = Math.Min(shipment.Item1, prepaid);
        long unbacked = eligible.Sum(row => (long)row.Units) - consumed - available;
        foreach (var row in eligible.OrderByDescending(row => row.Preload == preload && !gray)) {
            int used = row.Preload == preload && !gray ? Math.Min(consumed, row.Units) : 0;
            consumed -= used;
            int excess = (int)Math.Clamp(unbacked, 0, row.Units - used);
            unbacked -= excess;
            if (used + excess == 0) continue;
            int index = credits.IndexOf(row);
            if (used + excess == row.Units) credits.RemoveAt(index);
            else credits[index] = row with { Units = row.Units - used - excess };
        }
        return (shipment.Item1, shipment.Item3);
    }

    private void StockDealer(ChannelItem item, EmpireRegion area, int orders)
    {
        var p = item.Device;
        if (p.Retired || p.F13Service.Incident != null || p.Inventory == 0) return;
        int stock = HardwareDealerStock(Channels, p, area.Id);
        int target = (int)Math.Floor(2 * Math.Min(5000,orders) * (1 - Math.Clamp(Distribution.RetailPressure,0,1)));
        int units = Math.Min(p.Inventory, Math.Max(0,target - stock));
        if (units == 0) return;
        double price = item.Price * RegionPrice(area.Id);
        var award = Channels.Awards.Last(a => a.Won && a.Bid.Region == area.Id && a.Bid.Item == item.Id &&
            GameMonth >= a.Bid.Close && GameMonth - a.Bid.Close < 3);
        units = DeliverLicensedHardware(Channels, p, null, item.Id, PlayerTechCompany, area.Id, units, price, award.Bid.HardwarePlan, orders);
        if (units == 0) return;
        p.ShippedUnits += units;
        Hardware.ProcessShipments[p.Blueprint.LearningKey] = Hardware.Experience(p.Blueprint) + units;
    }
    private EmpireRegion[] OrderedOutlets(IEnumerable<EmpireRegion> outlets) => outlets
        .OrderByDescending(r => RegionPrice(r.Id)).ThenBy(r => r.Id,StringComparer.Ordinal).ToArray();

    private (EmpireRegion Source, int Units) GrayOrders(EmpireRegion dest, IEnumerable<EmpireRegion> outlets, int orders)
    {
        var source = outlets.Where(r => RegionPrice(r.Id) < RegionPrice(dest.Id))
            .OrderBy(r => RegionPrice(r.Id)).ThenBy(r => r.Id,StringComparer.Ordinal).FirstOrDefault();
        int units = source == null ? 0 : (int)Math.Floor(orders * IndustryDistributionMarket.GrayShare(RegionPrice(dest.Id), RegionPrice(source.Id),
            Math.Sqrt((PopulationRegion(dest.Id)?.GrayCapacity ?? dest.Gray) * (PopulationRegion(source.Id)?.GrayCapacity ?? source.Gray)), Empire.RegionLock));
        return (source, units);
    }

    private void CloseHardwareDealer(HardwareDealerListing dealer, List<RegionalQuota> quotas, bool direct)
    {
        var item = dealer.Item;
        var p = item.Device;
        var regions = OpeningRegionalRules.Regions;
        // A signed outlet has its own reach inside the shared model quota. Unsold demand stays available to direct retail.
        var outletOrders = dealer.OutletOrders.ToDictionary(r => r.Key,
            r => Math.Min(r.Value, quotas.FirstOrDefault(q => q.Region == r.Key)?.Units ?? 0));
        foreach (var region in regions.Where(r => dealer.Awards.Contains(r.Id) && outletOrders.ContainsKey(r.Id)))
            StockDealer(item, region, outletOrders[region.Id]);
        bool Listed(string region) => dealer.Awards.Contains(region) || Channels.Shelves.Any(l => l.Device == p.Id && l.Region == region);
        var outlets = OrderedOutlets(regions.Where(r => Listed(r.Id)));
        var quote = HardwareQuote(p.Blueprint, HardwareEfficiency(p.Blueprint), p.CrossArchitecture);
        foreach (var dest in outlets) {
            int index = quotas.FindIndex(q => q.Region == dest.Id);
            if (index < 0) continue;
            var row = quotas[index];
            string receipt = "dealer/" + item.Id + "/" + dest.Id;
            if (p.Blueprint.Workstation && HardwareDevelopment.InstitutionMonth == GameMonth &&
                HardwareDevelopment.InstitutionReceipts.ContainsKey(receipt)) continue;
            int orders = outletOrders.GetValueOrDefault(dest.Id);
            if (orders == 0) {
                if (!direct) row.Area?.RecordStockout(DistributionForm(p.Blueprint.Form), row.Units);
                continue;
            }
            var (source, imports) = GrayOrders(dest, outlets.Where(r => Listed(r.Id)), orders);
            var (gray, duty) = imports > 0 ? TakeLicensedDealerStock(Channels, p, null, item.Id, PlayerTechCompany,
                source.Id, dest.Id, imports, item.Price * RegionPrice(source.Id)) : default;
            var (local, _) = TakeLicensedDealerStock(Channels, p, null, item.Id, PlayerTechCompany,
                dest.Id, dest.Id, orders - gray, 0);
            int filled = local + gray;
            quotas[index] = row with { Units = row.Units - filled };
            // The direct route reports its own remaining demand, including unfilled orders.
            int requested = direct ? filled : row.Units;
            if (!direct) row.Area?.RecordStockout(DistributionForm(p.Blueprint.Form), requested - filled);
            double gross = item.Price * (local * RegionPrice(dest.Id) + (gray > 0 ? gray * RegionPrice(source.Id) : 0));
            if (requested > 0) {
                var area = EconomyArea(dest.Id);
                var product = EconomyProduct(p.Blueprint);
                PostEconomicSale("player", item.Id, area, product, requested - gray, local,
                    item.Price * local * RegionPrice(dest.Id), channel: "dealer");
                if (gray > 0) PostEconomicSale("player", item.Id, area, product, gray, gray,
                    item.Price * gray * RegionPrice(source.Id), channel: "dealer", importSource: source.Id);
            }
            if (filled == 0) continue;
            if (row.Area != null) ChargeDeviceRetail(dest.Id, "dealer/" + item.Id, gross);
            if (p.Blueprint.Workstation) ChargeInstitution(receipt, gross);
            RecordHardwareSystemRetail(p, item.Id, PlayerTechCompany, dest.Id, "dealer", filled, quote.Performance * p.F13Service.PerformanceFactor, gross / filled);
            RecordHardwareWarranty(p, dest.Id, filled, quote);
            int players = IndustryHardwareDesign.HasPlayerInstallBase(p.Blueprint.Form) ? (int)Math.Floor(filled * (1 - quote.Alpha)) : 0;
            p.PlayerUnits += players;
            if (players > 0) {
                row.Area?.Sell(GameMonth, item.Id, DistributionForm(p.Blueprint.Form), players, MarketForm(p.Blueprint.Form));
                if (Kernel.Devices.TryGetValue(p.Id, out var installed)) installed.Ship(KernelRules, players, 0);
            }
            double lostPremium = gray > 0 ? gray * item.Price * (RegionPrice(dest.Id) - RegionPrice(source.Id)) : 0;
            decimal retailTax = F21BookRetail(null, dest.Id, gross, platform: true);
            B08BookHardwarePatentRevenue(p, gross - (double)retailTax);
            Channels.Record(new(GameMonth,dest.Id,item.Id,filled,gray,gross,0,0,item.Name,gray > 0 ? source.Id : null,lostPremium) {
                RetailTax = retailTax, PlatformTax = retailTax, ImportDuty = duty
            });
        }
    }

    private void CloseRegionalItem(ChannelItem item, string[] awarded, ref int capacity)
    {
        if (item.Game != null && !B07EnsureGameEngine(item.Game)) return;
        var outlets = OrderedOutlets(OpeningRegionalRules.Regions.Where(r => awarded.Contains(r.Id)));
        foreach (var dest in outlets) {
            int orders = RegionalOrders(dest,item);
            if (item.Partner == null && !OpenRegionalStore && SelectedRegionalPublisher(dest) is {} distributorDeal)
                orders = (int)Math.Min(int.MaxValue, Math.Floor(orders * distributorDeal.Reach));
            int requested = orders;
            if (item.Game is { } edition)
            {
                if (OpenRegionalStore && !F02StoreListed(edition, null, F02Player)) continue;
                F02PursueLicensedRegion(edition, null, dest.Id);
                orders = Math.Min((int)(orders * FixF02LicensedGameReach(edition, null, dest.Id, Platform.PC, GameMonth)), int.MaxValue - edition.Sales);
            }
            int partnerIndex = item.Partner?.Releases.FindIndex(r => r.WorkSerial == item.WorkSerial) ?? -1;
            if (item.Partner != null && partnerIndex < 0) continue;
            if (partnerIndex >= 0)
            {
                var partnerTitle = item.Partner.Releases[partnerIndex];
                var seller = new StudioGameSeller(this, _competitor, item.Partner, partnerTitle);
                if (!seller.B07EnsureSellingEngine(GameMonth)) continue;
                item.Partner.Releases[partnerIndex] = seller.Game;
                var product = seller.Product();
                if (OpenRegionalStore && !F02StoreListed(product, item.Partner, F02Player)) continue;
                F02PursueLicensedRegion(product, item.Partner, dest.Id);
                orders = Math.Min((int)(orders * FixF02LicensedGameReach(product, item.Partner, dest.Id, Platform.PC, GameMonth)),
                    int.MaxValue - partnerTitle.Sales);
            }
            bool hosted = OpenRegionalStore;
            if (hosted) {
                orders = Math.Min(orders,capacity);
                double deliveryPerUnit = 1.65 / Math.Clamp(IndustryTech.StorageBandwidthMultiplier,1,5);
                // Reserve gross bandwidth cost so even a below-cost promotion remains payable after refunds and splits.
                orders = Math.Min(orders,(int)Math.Clamp(Math.Floor(Math.Max(0,_res.Money) / deliveryPerUnit),0,int.MaxValue));
            }
            var (source, gray) = GrayOrders(dest, outlets, orders);
            int regular = orders - gray;
            int units = regular + gray;
            if (units == 0) {
                if (requested>0) PostEconomicSale(item.Partner?.Name??"player",item.Id,EconomyArea(dest.Id),WorldEconomy.Product.Games,requested,0,0);
                continue;
            }
            double gross = item.Price * (regular * RegionPrice(dest.Id) + gray * (source == null ? 0 : RegionPrice(source.Id)));
            double tax, cash;
            double delivery = hosted ? units * 1.65 / Math.Clamp(IndustryTech.StorageBandwidthMultiplier,1,5) : 0;
            if (delivery > 0 && !_res.SpendMoney((float)delivery,"publishing",item.Name)) continue;
            decimal retailTax = F21BookRetail(item.Partner, dest.Id, gross, hosted || item.Partner != null || ActiveRegionalPublisher(dest) != null);
            double netSale = gross - (double)retailTax;
            if (item.Partner != null) {
                tax = netSale * Distribution.Fee / 100d;
                var release = item.Partner.Releases[partnerIndex];
                float net = (float)(netSale - tax);
                float retained = _devMgr.F17SplitStudioPayout(item.Partner, release, net);
                var regionalOpening = item.Partner.Wallet;
                ReceiveStudioRevenue(item.Partner, retained, StudioCashKind.Contract, "regional/" + item.WorkSerial + "/" + dest.Id,
                    enjoinable: !hosted && IsEnjoinableStudioTitle(release.MarketSales?.Target));
#if DEBUG
                var regionalCredit = item.Partner.Wallet;
#endif
                GameDevManager.AppendRegionalReceipt(release.MarketSales.Account, GameMonth, units, gross, retained);
                release.MarketSales.Paid += retained;
                release.Sales += units;
                item.Partner.Releases[partnerIndex] = release;
                if (ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem)) _competitor.PostStudioGameRoyalty(item.Partner, release, retained);
                release.MarketSales.Account.RecordGroupNet(GameMonth, item.Partner.Wallet.ChangeFrom(regionalOpening));
#if DEBUG
                _devMgr.EcoObservePayout(GameMonth, item.Partner, release, GameMonth, regionalOpening, regionalCredit, regionalCredit);
#endif
                _res.EarnMoney((float)tax,"publishing_royalty",item.Name);
                cash = tax - delivery;
            } else {
                tax = hosted ? 0 : netSale * ExternalDistributionTax(dest);
                if (tax > 0 && ActiveRegionalPublisher(dest) is { } distributor)
                    ReceiveStudioRevenue(distributor, (float)tax, StudioCashKind.Royalty, item.Id);
                var game = item.Game;
                float retained = SettleIndustryGameReceipt(game,(float)((netSale - tax) * game.GarageStudioRevenueShare));
                int delay = hosted ? 0 : SelectedRegionalPublisher(dest)?.SettlementMonths ?? 0;
                if (delay > 0 && retained > 0)
                {
                    OpenIndustrySalesCash(game);
                    DeferGamePayout(game, GameMonth + delay, retained);
                }
                else PostIndustryGameCash(game,item.Name,retained);
                _devMgr.RecordRegionalGameSales(game, GameMonth, units, gross, retained);
                cash = (delay == 0 ? retained : 0) - delivery;
            }
            if (hosted) {
                capacity -= units;
                // Existing account holders can activate another title. Every activation grants one entitlement.
                double newcomers = Math.Ceiling(units / (1 + Distribution.Accounts / Math.Max(1d,CommerceCapacity)));
                Distribution.Accounts += newcomers;
                Distribution.Entitlements += units;
                CommerceTrial("store").Customers += newcomers;
            }
            double lostPremium = gray == 0 ? 0 : gray * item.Price * (RegionPrice(dest.Id) - RegionPrice(source.Id));
            string actor = item.Partner?.Name ?? "player";
            string channel = hosted ? "hosted-store" : "regional-publisher";
            PostEconomicSale(actor, item.Id, EconomyArea(dest.Id), WorldEconomy.Product.Games, requested - gray, regular,
                item.Price * regular * RegionPrice(dest.Id), channel);
            if (gray > 0) PostEconomicSale(actor, item.Id, EconomyArea(dest.Id), WorldEconomy.Product.Games, gray, gray,
                item.Price * gray * RegionPrice(source.Id), channel, source.Id);
            Channels.Record(new(GameMonth,dest.Id,item.Id,units,gray,gross,tax,cash,item.Name,gray > 0 ? source.Id : null,lostPremium,delivery,hosted) {
                RetailTax = retailTax, PlatformTax = hosted || item.Partner != null || ActiveRegionalPublisher(dest) != null ? retailTax : 0
            });
        }
    }
    private double ExternalDistributionTax(EmpireRegion region) =>
        SelectedRegionalPublisher(region) is { } deal ? deal.Fee : Math.Clamp(.15 + .08 * region.Pc + .12 * MarketRivals.Firms.Where(IndependentRival)
        .Select(f => f.MarketShare).DefaultIfEmpty().Max(), .15, .30);

    private void ReceiveHardwareDealerPayment(double cash)
    {
        if (cash > 0) _res.EarnMoney((float)cash, "industry_hardware", BusinessText("经销商回款", "Dealer payment"), null, enjoinableShare: 1);
    }

    private void CloseIndustryDistribution()
    {
        if (!HasIndustryCampaign || Channels.LastClose >= GameMonth) return;
        F17MigrateRegionalDeals();
        OpenRegionalHardwareMonth();
        ObserveRegionLock();
        Channels.LastClose = GameMonth;
        var s = Channels;
        s.Receipts.RemoveAll(r => GameMonth - r.Month >= 12);
        ReceiveHardwareDealerPayment(F21CollectDealerInvoices(s, null));
        ProtectDealerStock();
        SettleCompetitorMarkdown();
        RenewRegionalBids();
        FinalizeRegionalOffers();
        FollowRegionalOffers();
        RenewExclusiveDistributionDeals();
        s.Award(GameMonth, bid => _res.SpendMoney(bid.Budget,"publishing",DistributionRegionName(bid.Region) + " · " + ChannelCategoryName(bid.Category)));
        for (int i = 0; i < s.Awards.Count; i++) {
            var award = s.Awards[i];
            if (award.Bid.Close != GameMonth || award.Won || award.Bid.Rival == null || RivalStudio(award.Bid.Rival) is not {} competitor) continue;
            double paid = Math.Min(Math.Max(0,competitor.Money),award.Bid.RivalBid);
            competitor.PostCash(-((float)paid), StudioCashKind.Contract, award.Bid.Region);
            s.Awards[i] = award with { RivalPaid = paid };
        }
        if (s.Awards.Count == 0 && s.Shelves.Count == 0) return;
        var current = s.Awards.Where(a => a.Won && GameMonth - a.Bid.Close < 3).Select(a => a.Bid).ToArray();
        int capacity = (int)Math.Clamp(Math.Floor(CommerceCapacity),0,int.MaxValue);
        foreach (var item in SoftwareChannelItems().OrderBy(i => i.Id,StringComparer.Ordinal)) {
            string[] awarded = current.Where(a => a.Item == item.Id).Select(a => a.Region).ToArray();
            if (awarded.Length > 0) CloseRegionalItem(item,awarded,ref capacity);
        }
    }
}
