using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private void OpenRegionalHardwareMonth()
    {
        var regions = OpeningRegionalRules.Regions;
        double cheapest = regions.Min(r => RegionPrice(r.Id));
        foreach (var r in regions) {
            if (!Empire.Markets.TryGetValue(r.Id, out var area)) Empire.Markets[r.Id] = area = new();
            double price = RegionPrice(r.Id);
            double gray = Empire.RegionLock ? 0 : Math.Clamp(r.Gray * (1 - cheapest / price), 0, .65);
            area.Open(GameMonth, EmpireState.Tam(r, IndustryYear + GameMonth % 12 / 12d), r, price * (1-gray),
                Empire.RegionLock, EconomyDemand(r.Id), DeviceFirstHazards(r.Id), KernelRules.ReplaceHazard, KernelRules.CrossSubstitution,
                HistoricalHardwareCandidate ? HistoricalHardwareCensus(r.Id, GameMonth) : null);
        }
    }

    internal bool IsRegionalConsoleCrash(string region, int form) => form == 0 && EconomicEpisode(region,WorldEconomy.Imbalance.ExcessCapacity);

    internal static double RegionalHardwareNewBuyerReach(int performancePool, int experiencePool)
    {
        double pool = (double)performancePool + experiencePool;
#if DEBUG
        if (CompetitorQaFactors.State.Value.LegacyReach) return Math.Min(1d, .001 * pool / 950d);
#endif
        // Keep the founding uplift bounded to 0.9 percentage points as the market scales.
        double scale = pool / 950d;
        return Math.Min(1d, scale <= 1d ? .01 * scale : .001 * scale + .009);
    }

    private sealed record RegionalListing(string Model, int Form, IndustryHardwareProduct Product, string Maker, bool Cut, string Category, MarketDeviceForm DeviceForm);
    private sealed record RegionalQuota(EmpireRegionMarket Area, int Units, string Region, double PriceRatio = 1);
    private sealed partial class RegionalShelf
    {
        internal readonly Dictionary<string,List<RegionalQuota>> Quotas = new();
        internal List<HardwareDealerListing> Dealers;
        internal readonly HashSet<int> QuotedSegments = new();
        internal IndustryHardwareMarket Market;
        internal Action Settle;
        internal int Orders(string id) => Quotas[id].Sum(r => r.Units);
        internal void Book(int month, string id, RegionalListing listing, int orders, int shipped, int units)
        {
            if (units == 0) return;
            var rows = Quotas[id];
            int total = Orders(id);
            if (units < 0 || units > shipped || shipped > orders || orders > total) throw new InvalidOperationException("Consumer shipment exceeds quoted regional orders");
            // Match the order and shipment split used by PostDirectRetail, including its tie breaker.
            var demand = AllocateCompetitorStock(rows.Select(r => r.Units).ToArray(), orders, month);
            var fills = AllocateCompetitorStock(demand, shipped, month);
            var shares = AllocateCompetitorStock(fills, units, month);
            for (int i = 0; i < shares.Length; i++) rows[i].Area.Sell(month, listing.Model, listing.Form, shares[i], listing.DeviceForm);
        }
        internal void Close() { var close = Settle; Settle = null; close?.Invoke(); }
    }

    private IndustryHardwareOffer HardwareCatalogOffer(IndustryHardwareOffer offer, IndustryHardwareProduct product,
        IndustryRivalFirm firm, string region,
        (GameProject Game, string Owner, int First, int Lifetime)[] released = null,
        (string OwnerId, SoftwareRelease Release)[] software = null)
    {
        if (!offer.RequiresCatalog) return offer;
        var board = product.Blueprint;
        string hardware = firm == null ? RivalHardwareId(product) : RivalRegionalModel(firm, product);
        string owner = firm == null ? PlayerTechCompany : RivalTechCompany(firm.Name);
        var form = MarketForm(board.Form);
        var platform = DevicePlatform(board.Form);
        var market = new PressureMarketKey(region, form.ToString(), "system");
        int month = GameMonth;
        var games = HardwareCatalogGames(product, firm, released).ToArray();
        var lineup = DistributionLineup(product, firm, platform, region, month, games);
        double apps = 0;
        var preload = F24ShipmentPreload(owner, hardware, market, board.Preload);
        if (preload != null && preload.HardwareTargetId == hardware && OsBuyerChannels(MarketBuyer.Manufacturer).Contains(preload.Channel) &&
            CanShipWithOs(preload.SystemId, preload.MajorVersion, hardware, owner, preload.Channel, market, board))
        {
            var runtime = new GameDeviceCohort(preload.HardwareTargetId, preload.SystemId, preload.MajorVersion, 1, month);
            lineup = lineup.Concat(RegionalOsGames(games, runtime, platform, region, month));
            double performance = offer.CatalogPerformance * (offer.Id.EndsWith("/cut", StringComparison.Ordinal)
                ? HardwareEngineeringBalance.Get("cutPerformanceFactor") : 1);
            apps = ScoreRegionalCatalog(RegionalOsSoftware(software ?? SoftwareMarketCatalog().ToArray(), runtime, form,
                region, month, performance, HardwareEngineeringStack.MemoryMb(board)));
        }
        double gameWeight = board.Workstation ? .15 : board.Form switch
        {
            IndustryDevice.Home or IndustryDevice.Handheld => .90,
            IndustryDevice.Desktop => .55,
            IndustryDevice.Touch => .50,
            _ => 0
        };
        return offer.WithCatalog(gameWeight * ScoreRegionalCatalog(lineup) + (1 - gameWeight) * apps);
    }

    private bool HouseholdConsoleReady(IndustryHardwareProduct product, IndustryRivalFirm firm, string region)
    {
        var board = product.Blueprint;
        if (!ConsoleDevice(board.Form)) return true;
        string hardware = firm == null ? RivalHardwareId(product) : RivalRegionalModel(firm, product);
        string owner = firm == null ? PlayerTechCompany : RivalTechCompany(firm.Name);
        var market = new PressureMarketKey(region, MarketForm(board.Form).ToString(), "system");
        var image = F24ShipmentPreload(owner, hardware, market, board.Preload);
        return image != null && image.HardwareTargetId == hardware && OsBuyerChannels(MarketBuyer.Manufacturer).Contains(image.Channel) &&
            CanShipWithOs(image.SystemId, image.MajorVersion, hardware, owner, image.Channel, market, board) &&
            FindSdkListing(SystemSdkTarget(image.SystemId, image.MajorVersion)) is { SalesEnded: false };
    }

    private RegionalShelf QuoteRegionalHardware(IReadOnlyList<IndustryHardwareOffer> offers, IndustryHardwareMarket global,
        IndustryMarketPeriod? era, Dictionary<string,HashSet<string>> shelfOnly)
    {
        OpenRegionalHardwareMonth();
        var shelf = new RegionalShelf();
        var denied = new List<(string Id, string Region, int Units, long Cents)>();
        var models = new Dictionary<string,RegionalListing>();
        foreach (var p in Hardware.Products) {
            string id = RivalHardwareId(p);
            int form = DistributionForm(p.Blueprint.Form);
            models[id] = new(id, form, p, null, false, p.Blueprint.Form.ToString(), MarketForm(p.Blueprint.Form));
            models[EngineeringCutId(id)] = new(EngineeringCutId(id), form, p, null, true, p.Blueprint.Form.ToString(), MarketForm(p.Blueprint.Form));
        }
        var rivalSafetyModels = new Dictionary<string, (IndustryRivalFirm Firm, IndustryHardwareProduct Product)>();
        foreach (var firm in MarketRivals.Firms.Where(RivalRetailVendor)) {
            if (firm.Manufacturing == null) continue;
            foreach (var product in firm.Manufacturing.Models) {
                string id = RivalSkuId(firm, product), model = RivalRegionalModel(firm, product);
                int form = DistributionForm(product.Blueprint.Form);
                models[id] = new(model, form, null, firm.Name, false, product.Blueprint.Form.ToString(), MarketForm(product.Blueprint.Form));
                models[EngineeringCutId(id)] = new(EngineeringCutId(model), form, null, firm.Name, true, product.Blueprint.Form.ToString(), MarketForm(product.Blueprint.Form));
                rivalSafetyModels[id] = rivalSafetyModels[EngineeringCutId(id)] = (firm, product);
            }
        }
        var performance = offers.ToDictionary(o => o.Id, _ => 0d);
        var experience = offers.ToDictionary(o => o.Id, _ => 0d);
        foreach (var o in offers) shelf.Quotas[o.Id] = new();
        int perfPool = 0, expPool = 0;
        double waitPerf = 0, waitExp = 0;
        var campaigns = Channels.Awards.Where(a => GameMonth >= a.Bid.Close && GameMonth - a.Bid.Close < 3).ToArray();
        var released = B02OsGameCatalog().ToArray();
        var software = SoftwareMarketCatalog().ToArray();
        foreach (var r in OpeningRegionalRules.Regions.OrderBy(r => r.Id, StringComparer.Ordinal)) {
            var area = Empire.Markets[r.Id];
            var basket = new List<(string Id, long Cents)>();
            foreach (var group in offers.GroupBy(o => models[o.Id].Form)) {
                int form = group.Key;
                var local = group.Where(o => (!shelfOnly.TryGetValue(o.Id, out var outlets) || outlets.Contains(r.Id)) &&
                    (rivalSafetyModels.TryGetValue(o.Id, out var rival) ? HardwareSafetyMarketOpen(rival.Product, r.Id, rival.Firm) :
                        HardwareSafetyMarketOpen(models[o.Id].Product, r.Id))).Select(o => {
                    var model = models[o.Id];
                    if (rivalSafetyModels.TryGetValue(o.Id, out var vendor)
                        ? !HouseholdConsoleReady(vendor.Product, vendor.Firm, r.Id)
                        : !HouseholdConsoleReady(model.Product, null, r.Id)) return null;
                    double spend = campaigns.Where(a => a.Bid.Region == r.Id).Sum(a => model.Product != null ?
                        a.Won && a.Bid.Item == RivalHardwareId(model.Product) ? a.Bid.Budget : 0 :
                        !a.Won && a.Bid.Rival == model.Maker && a.Bid.Category == model.Category ? a.RivalPaid : 0);
                    var localOffer = rivalSafetyModels.TryGetValue(o.Id, out var sku)
                        ? HardwareCatalogOffer(o, sku.Product, sku.Firm, r.Id, released, software)
                        : HardwareCatalogOffer(o, model.Product, null, r.Id, released, software);
                    double installedShare = (area.Models.GetValueOrDefault(model.Model)?.Owned ?? 0) / Math.Max(1,area.Installed[form]);
                    double price = o.PriceRatio * (model.Product == null ? 1 : RegionPrice(r.Id));
                    bool aiSource = rivalSafetyModels.TryGetValue(o.Id, out var sourceSku);
                    string origin = aiSource ? EconomicRegionCatalog.DefaultEconomy(F21RivalFactoryRegion(sourceSku.Firm)) : HomeEconomy;
                    double access = EconomyHardware.MarketFactor(r.Id, origin, IndustryYear, price);
                    if (access <= 0) return null;
                    return localOffer with { PriceRatio = price, Value = o.Value - 1.25 / (.45 + o.PriceRatio) + 1.25 / (.45 + price) +
                        Math.Log(access) + Math.Log(1 + spend / 500d), Ecosystem = localOffer.Ecosystem + installedShare * localOffer.CatalogReach,
                        ChannelSpend = o.ChannelSpend + spend };
                }).Where(o => o != null).ToArray();
                bool consoleCrash = IsRegionalConsoleCrash(r.Id, form);
                var allocation = IndustryHardwareMarkets.Allocate(local, IndustryYear, GameMonth, era, consoleCrash, r.Id);
                double reach = RegionalHardwareNewBuyerReach(global.PerformancePool, global.ExperiencePool);
                double demand = Math.Min(area.Available(form),
                    area.NewDemand(form) * reach * OnsiteDemandMultiplier(r.Id, GameMonth - 1) + area.ReturningBuyers(form));
                int perf = (int)Math.Floor(demand * global.PerformancePool / Math.Max(1d,global.PerformancePool + global.ExperiencePool));
                int exp = (int)Math.Floor(demand) - perf;
                perfPool += perf; expPool += exp;
                waitPerf += perf * allocation.Wait.Performance; waitExp += exp * allocation.Wait.Experience;
                foreach (var o in local) {
                    var share = allocation.Shares[o.Id];
                    double a = perf * share.Performance, b = exp * share.Experience;
                    performance[o.Id] += a; experience[o.Id] += b;
                    shelf.Quotas[o.Id].Add(new(area, (int)Math.Floor(a+b), r.Id, models[o.Id].Product == null ? 1 : RegionPrice(r.Id)));
                    var board = (models[o.Id].Product ?? rivalSafetyModels[o.Id].Product).Blueprint;
                    basket.Add((o.Id, DeviceUnitCents(o.PriceRatio * IndustryHardwareDesign.Envelope(board.Form).Price)));
                }
            }
            // Each form draws from the same regional wallet. Dealers subsequently consume the same rows as direct retail.
            long budget = HouseholdAvailableCents(r.Id, GameMonth, HouseholdUse.Hardware);
            decimal wanted = basket.Sum(line => (decimal)line.Cents * shelf.Quotas[line.Id][^1].Units);
            foreach (var line in basket.OrderBy(x => x.Id, StringComparer.Ordinal)) {
                var rows = shelf.Quotas[line.Id];
                int count = rows[^1].Units;
                int allowed = DeviceAffordableUnits(count, line.Cents, wanted, budget);
                if (allowed < count && line.Cents > 0 && !shelfOnly.ContainsKey(line.Id))
                    denied.Add((line.Id, r.Id, count - allowed, line.Cents));
                wanted -= (decimal)count * line.Cents;
                budget -= allowed * line.Cents;
                rows[^1] = rows[^1] with { Units = allowed };
            }
        }
        shelf.Market = new(offers.ToDictionary(o => o.Id, o => new IndustryHardwareDemand(performance[o.Id] / Math.Max(1,perfPool), experience[o.Id] / Math.Max(1,expPool))),
            new(waitPerf / Math.Max(1,perfPool),waitExp / Math.Max(1,expPool)),perfPool,expPool);
        int month = GameMonth;
        shelf.Settle = () => {
            // Only settled shelves can report refusals. Allocate unsold inventory once across all destinations.
            foreach (var group in denied.GroupBy(x => x.Id, StringComparer.Ordinal)) {
                var listing = models[group.Key];
                var product = listing.Product ?? rivalSafetyModels[group.Key].Product;
                if (product.Retired || product.Blueprint.Preload != null) continue;
                int left = listing.Cut ? product.BinBook.Stock : product.Inventory;
                foreach (var row in group) {
                    if (left <= 0) break;
                    int refused = Math.Min(left, row.Units);
                    ObserveHouseholdDenial(row.Region, month, HouseholdUse.Hardware, "stock/" + row.Id, refused, row.Cents);
                    left -= refused;
                }
            }
            foreach (var o in offers) {
                var model = models[o.Id];
                if (model.Product is {} p && p.LastSale?.Month == month) {
                    var sale = p.LastSale;
                    int cutSold = p.Blueprint.Binning ? p.BinBook.At(month).Sold : 0;
                    int cut = Math.Clamp((int)Math.Floor(cutSold * (1 - sale.Alpha)), Math.Max(0, sale.Players - (sale.Units - cutSold)), Math.Min(sale.Players, cutSold));
                    shelf.Book(month, o.Id, model, model.Cut ? sale.CutOrders : sale.Orders - sale.CutOrders,
                        model.Cut ? cutSold : sale.Units - cutSold, model.Cut ? cut : sale.Players - cut);
                }
            }
        };
        foreach (var region in OpeningRegionalRules.Regions) Empire.Markets[region.Id].SettleRetail += shelf.Close;
        return shelf;
    }
}
