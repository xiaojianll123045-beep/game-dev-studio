using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record GameTradeDemand(GameTradeSku Sku, IndustryPlatformTarget Target, string Region, int Orders,
    int Refunds, double Price, double Fair, bool Preorder = false, string ImportSource = null,
    double ImportPrice = 0, double ImportFraction = 0)
{
    internal ConsumerAward ConsumerAwardSource { get; init; }
    internal string DmOfferKey { get; init; }
    internal string B01Variant { get; init; }
    internal int B01SystemMajor { get; init; }
    internal string B01Hardware { get; init; }
}

public partial class GameManager
{
    internal ConsumerSellerControlFact ReadConsumerSellerControl(AIStudio seller)
    {
        if (seller == null) return new(0, "player", [0]);
        var current = PopulationCompany(seller.Name);
        string actor = IndustryReplay.StudioKey(seller.Name);
        if (current == null || current.Id <= 0 || Industry.CompanyRegister.Find(actor) != current.Id) return null;
        int legal = current.Id;
        var chain = new List<int>();
        while (current != null && !chain.Contains(current.Id))
        {
            chain.Add(current.Id);
            if (current.Id == 0) return new(legal, actor, chain.ToArray());
            var studio = current.Id == legal ? seller : GameTradeStudio(current.Name);
            if (studio != null && ControlsCorporateStudio(studio))
            {
                chain.Add(0);
                return new(legal, actor, chain.ToArray());
            }
            if (current.ParentId < 0)
            {
                // An unresolved independent root is not proof of an external seller.
                string parent = FindRivalFirm(current.Name)?.Parent;
                if (!string.IsNullOrEmpty(parent))
                {
                    if (parent == RivalPlayer || parent == PlayerGamePayee)
                    {
                        chain.Add(0);
                        return new(legal, actor, chain.ToArray());
                    }
                    current = PopulationCompany(parent);
                    continue;
                }
                if (studio == null) return null;
                return new(legal, actor, chain.ToArray());
            }
            if (current.ParentId == 0)
            {
                chain.Add(0);
                return new(legal, actor, chain.ToArray());
            }
            current = Population.Active.FirstOrDefault(row => row.Id == current.ParentId);
        }
        return null;
    }

    internal bool ClosedGameStoreApproved(GameProject game, AIStudio developer, IndustryCommerceState store,
        Platform form, string holder, int month)
    {
        if (store?.Platform != "closed" || holder == null || !store.B01ServesGameStore(form, holder, holder, month)) return false;
        var seller = holder == PlayerGamePayee ? null : GameTradeStudio(holder);
        if (holder != PlayerGamePayee && seller == null) return false;
        return F02ApprovalActive(F02Owner(developer), game.DesktopId, F02StoreRoute(F02Owner(seller)), month);
    }

    internal static int ClosedGameStoreAllocation(IndustryCommerceState store, Platform form, string holder,
        string recipient, int month, bool approved, int wanted, int remaining)
    {
        if (!approved || holder == null || recipient != holder || store?.Platform != "closed" ||
            !store.B01ServesGameStore(form, holder, recipient, month)) return 0;
        return Math.Max(0, Math.Min(wanted, Math.Min(remaining, store.B01AvailableStoreDelivery(month))));
    }
}

public partial class GameDevManager
{
    private (GameTradeClose Close, GameTradeInventory Inventory) QuoteGameTrade(GameProject game, GameSalesAccount account,
        List<GameRegionOrder> modelRows, List<GameRegionOrder> genericRows, StudioChannelOrder channel, int units, int refunds,
        int preorderUnits, GameReleasePriceTerms pricing, int month, StudioGameSeller seller, OfficeFirm office)
    {
        var result = QuoteGameTradeWithDenials(game, account, modelRows, genericRows, channel, units, refunds,
            preorderUnits, pricing, month, seller, office);
        return (result.Close, result.Inventory);
    }

    private (GameTradeClose Close, GameTradeInventory Inventory, Dictionary<int, int> Denied) QuoteGameTradeWithDenials(GameProject game, GameSalesAccount account,
        List<GameRegionOrder> modelRows, List<GameRegionOrder> genericRows, StudioChannelOrder channel, int units, int refunds,
        int preorderUnits, GameReleasePriceTerms pricing, int month, StudioGameSeller seller, OfficeFirm office)
    {
        var rules = GameTradeRules.Settings;
        var inventory = _gm.GameTradeState(game, account, seller).Copy();
        inventory.Deliver(month, account.LastMonth);
        var model = seller?.Game.MarketSales.Target ?? game.PlatformTarget;
        if (model != null && inventory.SignedModelRate == null)
            inventory = inventory with { SignedModelRate = channel?.Rate ?? _gm.PublishedGameRoyalty(model) };
        string publisher = seller?.Owner.Name ?? (office == null ? "@player" : office.Id);
        var lines = new List<GameTradeLine>();
        var B01StoreRemaining = new Dictionary<string, int>(StringComparer.Ordinal);
        var adjustments = new List<GameDealerAdjustment>();
        var planned = new Dictionary<ConsumerPoolKey, long>();
        var reserved = new Dictionary<string, long>(StringComparer.Ordinal);
        Dictionary<int, int> denied = null;
        bool household = _gm.HasIndustryCampaign && pricing.Model == PriceModel.BuyToPlay;
        var wallet = _gm.HasIndustryCampaign && _gm.Kernel.InFlight == month && office == null && preorderUnits == 0 &&
            seller?.Owner.HistoricalSalesBeneficiary != true && pricing.Model == PriceModel.BuyToPlay
            ? _gm.GameConsumers.Settlement : null;
        var sellerFact = wallet == null ? null : _gm.ReadConsumerSellerControl(seller?.Owner);
        double fair = account.BaseReferencePrice > 0 ? account.BaseReferencePrice : FairPrice(game, game.ReleaseReviewScore);
        // Handle the old retailer and already shipped stock even if a title has stopped using physical sales.
        foreach (var shelf in inventory.Dealers.ToArray())
        {
            double current = pricing.Model == PriceModel.Free ? 0 : RegionalMarket.RegionalPrice(pricing.SalePrice,
                account.RegionPriceTiers.GetValueOrDefault(shelf.Region, RegionalPriceTier.Parity));
            var change = GameTradeMath.Markdown(shelf, current, month, rules);
            if (change == null) continue;
            adjustments.Add(change);
            inventory.Dealers.Remove(shelf);
            if (current > 0) inventory.MoveStock(shelf.Sku, change.Returned);
            if (shelf.Units > change.Returned)
                inventory.Dealers.Add(shelf with { Units = shelf.Units - change.Returned, ProtectedPrice = current });
        }

        GameTradeDemand Demand(Platform form, IndustryPlatformTarget target, string region, int count, int returned,
            double price, bool preorder = false) => new(_gm.TradeSkuFor(inventory, form, target, month),
                target, region, count, returned, price, fair, preorder);

        void AddOrders(List<GameRegionOrder> orders, int count, int returned, IndustryPlatformTarget target)
        {
            if (count <= 0 && orders?.Count is not > 0) return;
            var active = orders?.ToArray() ?? [];
            double[] weights = active.Select(r => r.Units).ToArray();
            var quantities = GameTradeMath.Split(count, weights);
            var refundsByRegion = GameTradeMath.Split(returned, quantities.Select(q => (double)q).ToArray());
            for (int i = 0; i < active.Length; i++)
            {
                var r = active[i];
                var rowTarget = _gm.GameOrderTarget(game, target, r.Platform, r.Variant);
                Settle(Demand(r.Platform, rowTarget, r.Region, quantities[i], refundsByRegion[i],
                    pricing.Model == PriceModel.Free ? pricing.UnitValue : r.Price) with
                {
                    ConsumerAwardSource = r.ConsumerAwardSource,
                    DmOfferKey = r.DmOfferKey,
                    ImportSource = r.ImportSource, ImportPrice = r.ImportPrice,
                    B01Variant = r.B01System ?? r.Variant, B01SystemMajor = r.B01SystemMajor, B01Hardware = r.B01Hardware,
                    ImportFraction = r.Units > 0 ? r.Imported / r.Units : 0
                });
            }
            // An untargeted order cannot replace a sale on a specific compatible system.
            if (!_gm.HasIndustryCampaign && quantities.Sum() < count && game.WizardPlan?.SystemIds is not { Length: > 0 } && !game.B02RequiresExplicitSystems)
            {
                Platform form = target?.Platform ?? GameManager.GameTradeForms(game)[0];
                Settle(Demand(form, target, _gm.HomeRegion, count - quantities.Sum(), returned - refundsByRegion.Sum(), pricing.UnitValue));
            }
        }

        void Settle(GameTradeDemand order)
        {
            string owner = office?.Id ?? (seller == null ? "0" : _gm.GameRegionRivalOwner(seller.Owner.Name));
            bool Allowed(string region, IndustryMedium medium) => _gm.B02GameRouteApproved(game, owner, region,
                order.Sku.Form, month, order.Target, medium);
            var distribution = _gm.B02TradeInventory(game, inventory, order.Sku.Form);
            // Used stock is matched in its own region and medium. Pirates, refunds and downloads cannot supply it.
            int used = 0;
            if (order.DmOfferKey == null && !order.Preorder && distribution.Mix != GameTradeMix.DigitalOnly && order.Sku.Medium != IndustryMedium.Digital && pricing.Model == PriceModel.BuyToPlay &&
                Allowed(order.Region, order.Sku.Medium))
            {
                var stocked = inventory.Used.Where(u => u.Sku == order.Sku && u.Region == order.Region && u.AvailableFrom <= month)
                    .OrderBy(u => u.AvailableFrom).ToArray();
                int available = (int)Math.Min(int.MaxValue, stocked.Sum(s => (long)s.Units));
                used = GameTradeMath.UsedSales(available, order.Orders - order.Refunds, rules);
                int remaining = used;
                foreach (var stock in stocked)
                {
                    if (remaining <= 0) break;
                    inventory.Used.Remove(stock);
                    int take = Math.Min(stock.Units, remaining);
                    if (stock.Units > take) inventory.Used.Add(stock with { Units = stock.Units - take });
                    remaining -= take;
                }
            }
            int count = order.Orders - used;
            double physical = _gm.B02RegionalPhysicalShare(game, distribution,
                owner, order.Region, order.Sku.Form, order.Target, order.Sku.Medium, pricing.Model, month);
            string holder = _gm.GamePlatformPayee(order.Target);
            var holderStore = _gm.HasIndustryCampaign && order.Sku.Form == Platform.Console && holder != null
                ? _gm.B01ManagedGameStore(holder) : null;
            bool closed = holderStore?.Platform == "closed";
            // A captive storefront needs listing approval, not a positive discovery share.
            bool closedApproved = closed && _gm.ClosedGameStoreApproved(game, seller?.Owner, holderStore, order.Sku.Form, holder, month);
            var digitalReach = _gm.InternetProductReach(order.Region, month, InternetUse.Download);
            var legacySplit = !_gm.HasIndustryCampaign ? GameTradeMath.Split(count, [physical, 1 - physical]) : null;
            var split = legacySplit == null ? InternetReach.SplitOrders(count, physical,
                pricing.Model == PriceModel.Free ? digitalReach.ConnectedDeviceShare : digitalReach.PaidDeviceShare,
                Allowed(order.Region, order.Sku.Medium) && order.Sku.Medium != IndustryMedium.Digital &&
                    distribution.Mix != GameTradeMix.DigitalOnly && pricing.Model != PriceModel.Free,
                distribution.Mix != GameTradeMix.PhysicalOnly && Allowed(order.Region, IndustryMedium.Digital) &&
                    _gm.CanGameTradeDigital(order.Sku.Form, order.Target, order.Sku.Medium, month) && (!closed || closedApproved),
                distribution.Mix == GameTradeMix.Automatic && pricing.Model == PriceModel.BuyToPlay)
                : new InternetChannelSplit(legacySplit[0], legacySplit[1], 0);
            physical = count > 0 ? (double)split.Physical / count : 0;
            var system = _gm.B01GameSystemTerms(order.Sku.Form, order.B01Variant, order.B01SystemMajor, month);
            (string Owner, double Rate, double Share)[] stores = split.Digital == 0 ? [] : closed
                ? [(holder, holder == publisher ? 0 : Math.Clamp(holderStore.Fee / 100d, 0, 1), 1)]
                : order.Preorder ? [] : _gm.GameDigitalChannels(game, seller?.Owner, order.Sku.Form, holder, publisher, month).ToArray();
            var retailer = order.Preorder ? default : _gm.B01GameRetailChannel(order.Region, publisher);
            var digital = order.Sku with { Medium = IndustryMedium.Digital };
            double totalShare = stores.Sum(s => s.Share);
            var routes = new List<(GameTradeRoute Route, GameTradeSku Sku, string Owner, double Rate, double Share)>
            {
                (retailer.Owner == null ? GameTradeRoute.DirectPhysical : GameTradeRoute.Retail, order.Sku, retailer.Owner, retailer.Rate, physical),
                (GameTradeRoute.DirectDigital, digital, null, 0, closed ? 0 : (1 - physical) * Math.Max(0, 1 - totalShare))
            };
            routes.AddRange(stores.Select(s => (GameTradeRoute.DigitalStore, digital, s.Owner, s.Rate,
                closed ? 1 : (1 - physical) * s.Share / Math.Max(1, totalShare))));
            int[] byRoute = [split.Physical, .. GameTradeMath.Split(split.Digital, routes.Skip(1).Select(r => r.Share).ToArray())];
            int soldDemand = split.Physical + split.Digital;
            int[] byRefund = GameTradeMath.Split(count == 0 ? 0 : (int)Math.Round(Math.Min(count, order.Refunds) * (double)soldDemand / count),
                byRoute.Select(q => (double)q).ToArray());
            for (int i = 0; i < routes.Count; i++)
            {
                var r = routes[i];
                Route(r.Route, r.Sku, r.Owner, r.Rate, byRoute[i], byRefund[i]);
            }
            if (used > 0)
                lines.Add(GameTradeMath.Settle(order.Sku, order.Region, GameTradeRoute.Retail, null, null,
                    0, 0, 0, 0, 0, used, 0, order.Price * (1 - rules.UsedDiscount), 1, 0, 0));

            void Route(GameTradeRoute route, GameTradeSku sku, string recipient, double fee, int demand, int requestedRefunds)
            {
                if (demand == 0 || !Allowed(order.Region, sku.Medium)) return;
                double piracyRate = pricing.Model == PriceModel.BuyToPlay && !order.Preorder && order.DmOfferKey == null
                    ? _gm.GameTradePiracy(order.Region, sku.Form, sku.Medium, order.Target, game, seller, order.Price, order.Fair, month) : 0;
                int pirated = (int)Math.Round((demand - requestedRefunds) * piracyRate);
                int wanted = demand - pirated;
                bool boxed = route is GameTradeRoute.Retail or GameTradeRoute.DirectPhysical;
                if (!boxed && closed)
                {
                    if (route != GameTradeRoute.DigitalStore || recipient != holder) return;
                    if (!B01StoreRemaining.TryGetValue(recipient, out int remaining)) remaining = holderStore.B01AvailableStoreDelivery(month);
                    int served = GameManager.ClosedGameStoreAllocation(holderStore, sku.Form, holder, recipient,
                        month, closedApproved, wanted, remaining);
                    B01StoreRemaining[recipient] = remaining - served;
                    int servedRefunds = wanted == 0 ? 0 : (int)Math.Round(served * (requestedRefunds / (double)wanted));
                    Fulfill(order.Region, order.Price, recipient, fee, served, servedRefunds, pirated, null,
                        stockout: wanted - served, B01StoreDelivered: served);
                    return;
                }
                if (route == GameTradeRoute.DigitalStore && _gm.B01ManagedGameStore(recipient) is { } store &&
                    store.B01ServesGameStore(sku.Form, holder, recipient, month))
                {
                    if (!B01StoreRemaining.TryGetValue(recipient, out int available)) available = store.B01AvailableStoreDelivery(month);
                    int served = Math.Min(available, wanted);
                    B01StoreRemaining[recipient] = available - served;
                    int servedRefunds = wanted == 0 ? 0 : (int)Math.Round(served * (requestedRefunds / (double)wanted));
                    int overflow = wanted - served;
                    Fulfill(order.Region, order.Price, recipient, fee, served, servedRefunds, pirated, null,
                        stockout: store.Platform == "closed" ? overflow : 0, B01StoreDelivered: served);
                    if (overflow > 0 && store.Platform != "closed")
                        Fulfill(order.Region, order.Price, null, 0, overflow, requestedRefunds - servedRefunds, 0, null,
                            fallback: GameTradeRoute.DirectDigital);
                    return;
                }
                int imported = boxed && order.ImportSource != null && physical > 0
                    ? (int)Math.Round((wanted - requestedRefunds) * Math.Clamp(order.ImportFraction / physical, 0, 1)) : 0;
                Fulfill(order.Region, order.Price, recipient, fee, wanted - imported, requestedRefunds, pirated,
                    route == GameTradeRoute.Retail ? retailer.ContractSigned : null);
                if (imported > 0)
                {
                    var source = _gm.B01GameRetailChannel(order.ImportSource, publisher);
                    Fulfill(order.ImportSource, order.ImportPrice, source.Owner, source.Rate, imported, 0, 0, source.ContractSigned);
                }

                void Fulfill(string outlet, double price, string payee, double channelRate, int requested, int refundsRequested, int pirates, int? contractSigned, int stockout = 0, GameTradeRoute? fallback = null, int B01StoreDelivered = 0)
                {
                    if (!Allowed(outlet, sku.Medium)) return;
                    if (order.DmOfferKey != null)
                    {
                        int assigned = lines.Where(line => line.DmOfferKey == order.DmOfferKey).Sum(line => line.Paid);
                        int live = _gm.DmRetailLimit(order.Region, game.DesktopId, requested, EcoGameSales.Cents(1, price),
                            alreadyPlanned: assigned, offerKey: order.DmOfferKey);
                        refundsRequested = requested == 0 ? 0 : (int)Math.Round(refundsRequested * (live / (double)requested));
                        requested = live;
                    }
                    int originalRequest = requested;
                    if (household && requested > 0)
                    {
                        long available = _gm.HouseholdAvailableCents(order.Region, month, HouseholdUse.Games);
                        int funded = EcoGameSales.Affordable(requested, price, available - reserved.GetValueOrDefault(order.Region));
                        refundsRequested = (int)Math.Round(refundsRequested * (double)funded / requested);
                        requested = funded;
                    }
                    var actualRoute = fallback ?? (!boxed ? route : payee == null ? GameTradeRoute.DirectPhysical : GameTradeRoute.Retail);
                    bool directPhysical = actualRoute == GameTradeRoute.DirectPhysical;
                    string checkoutRoute = ConsumerSettlementLedger.RouteKey(actualRoute, sku.Medium, payee);
                    int stockDeliverable = directPhysical ? Math.Min(requested, inventory.OnHand(sku)) : requested;
                    int sold = stockDeliverable;
                    int eligible = directPhysical ? Math.Min(originalRequest, inventory.OnHand(sku)) : originalRequest;
                    ConsumerTradeAuthorization[] consumerSlices = null;
                    ConsumerLineSource consumerSource = null;
                    if (order.DmOfferKey == null && wallet != null && checkoutRoute != null && stockDeliverable > 0 && outlet == order.Region &&
                        !order.Preorder && order.ImportSource == null &&
                        TryConsumerTicketCents(price, out long unitCents))
                    {
                        var state = _gm.GameConsumers;
                        var buyerAward = state.Regions.GetValueOrDefault(order.Region)?.Awards.GetValueOrDefault(game.DesktopId);
                        ConsumerSettlementLedger.RequireLiveAward(state, sellerFact, game.DesktopId, order.ConsumerAwardSource, buyerAward, price);
                        bool openingProven = ConsumerSettlementLedger.HasOpeningTranche(buyerAward, stockDeliverable,
                            band => planned.GetValueOrDefault(new(month, order.Region, band)));
                        consumerSource = new(month, game.DesktopId, order.Region, price, buyerAward, wallet,
                            sellerFact, _gm.ConsumerVoucherAccountingMonth, openingProven, sku);
                        if (openingProven)
                        {
                            int bands = ConsumerChoice.IncomeBands;
                            var weights = new long[bands];
                            var caps = new long[bands];
                            for (int band = 0; band < bands; band++)
                            {
                                var pool = new ConsumerPoolKey(month, order.Region, band);
                                long prior = planned.GetValueOrDefault(pool);
                                weights[band] = Math.Max(0, buyerAward.OpeningAwardUnits(band) - prior);
                                caps[band] = Math.Min(weights[band], Math.Max(0, wallet.AffordableUnits(pool, unitCents) - prior));
                            }
                            int[] allocation = ConsumerSettlementLedger.SplitPaidReach(stockDeliverable, weights, caps);
                            var slices = new List<ConsumerTradeAuthorization>();
                            for (int band = 0; band < bands; band++)
                            {
                                int take = allocation[band];
                                if (take == 0) continue;
                                var pool = new ConsumerPoolKey(month, order.Region, band);
                                var key = new ConsumerPurchaseKey(month, sellerFact.SellerLegalId, game.DesktopId, order.Region,
                                    checkoutRoute, FormattableString.Invariant($"{lines.Count}/{band}"));
                                if (wallet.HasCapture(key)) throw new InvalidOperationException("Game checkout replay would deliver a second copy");
                                slices.Add(new(key, pool, take, unitCents, sellerFact, buyerAward, wallet, _gm.ConsumerVoucherAccountingMonth, sku));
                                planned[pool] = planned.GetValueOrDefault(pool) + take;
                            }
                            sold = allocation.Sum();
                            consumerSlices = slices.ToArray();
                        }
                        // If this existing market line cannot be wholly attributed to opening buyers,
                        // its ordinary fulfilment remains unchanged and its wallet evidence is unknown.
                    }
                    if (actualRoute == GameTradeRoute.Retail)
                    {
                        long already = inventory.Dealers.Where(s => s.Sku == sku && s.Region == outlet && s.Dealer == payee).Sum(s => (long)s.Units);
                        int delivery = (int)Math.Min(inventory.OnHand(sku), Math.Max(0, Math.Ceiling(requested * (1 + rules.DealerReserve)) - already));
                        eligible = (int)Math.Min(eligible, already + inventory.OnHand(sku));
                        if (delivery > 0)
                        {
                            inventory.MoveStock(sku, -delivery);
                            inventory.Dealers.Add(new(sku, outlet, payee, delivery, month, price, 1 - channelRate));
                        }
                        sold = (int)Math.Min(requested, already + delivery);
                    }
                    int inventoryShortfall = directPhysical ? requested - stockDeliverable : requested - sold;
#if DEBUG
                    if (order.DmOfferKey != null && boxed && requested > 0 && _gm.Kernel.InFlight == month)
                        _gm.ObserveDmRetailInventory(DmExposureProductKind.Content, requested, requested - inventoryShortfall);
                    if (eligible > requested && price >= .01)
                    {
                        if (order.DmOfferKey == null && wallet != null && checkoutRoute != null && outlet == order.Region && !order.Preorder &&
                            order.ImportSource == null && TryConsumerTicketCents(price, out long ticket))
                        {
                            var award = order.ConsumerAwardSource;
                            long available = 0;
                            for (int band = 0; award != null && band < ConsumerChoice.IncomeBands; band++)
                            {
                                var pool = new ConsumerPoolKey(month, order.Region, band);
                                available += Math.Max(0, Math.Min(award.OpeningAwardUnits(band), wallet.AffordableUnits(pool, ticket)) - planned.GetValueOrDefault(pool));
                            }
                            eligible = (int)Math.Min(eligible, sold + available);
                        }
                        if (eligible > requested) (denied ??= new())[lines.Count] = eligible - requested;
                    }
#endif
                    int returned = requested == 0 ? 0 : (int)Math.Round(sold * (refundsRequested / (double)requested));
                    int paid = sold - returned;
                    if (household && sold > 0)
                        reserved[order.Region] = checked(reserved.GetValueOrDefault(order.Region) + EcoGameSales.Cents(sold, price));
                    if (boxed && paid > 0)
                    {
                        if (actualRoute == GameTradeRoute.Retail) ConsumeDealerStock(inventory, sku, outlet, payee, paid);
                        else inventory.MoveStock(sku, -paid);
                        int tradeIns = (int)Math.Floor(paid * rules.UsedTradeInFraction);
                        if (tradeIns > 0) inventory.Used.Add(new(sku, order.Region, month + rules.UsedTradeInMonths, tradeIns));
                    }
                    if (actualRoute == GameTradeRoute.DigitalStore && GameplayInterceptors.Listening("game.store_share"))
                        channelRate = payee == publisher ? 0 : 1 - QuoteStoreShare(sku.Form, 1 - channelRate);
                    double modelRate = order.Target == null ? 0 : model?.SameModel(order.Target) == true
                        ? inventory.SignedModelRate ?? 0 : _gm.PublishedGameRoyalty(order.Target);
                    // A named hardware contract takes precedence, including a negotiated zero rate.
                    bool systemRoyalty = holder == null && system.Owner != null;
                    string platformPayee = systemRoyalty ? system.Owner : holder;
                    double license = platformPayee == null || _gm.B01SameGameGroup(platformPayee, publisher) ? 0 :
                        Math.Min(systemRoyalty ? system.Rate : modelRate, _gm.ExistingGameRoyaltyCap(platformPayee));
                    bool directDelivery = actualRoute is GameTradeRoute.DirectDigital or GameTradeRoute.DirectPhysical || payee == publisher;
                    double deliveryRate = directDelivery ? rules.DirectDeliveryRate : 0;
                    double deliveryPerCopy = directDelivery ? rules.DirectDeliveryPerCopy : 0;
                    decimal tax = pricing.Model == PriceModel.Free || office != null
                        ? 0 : _gm.F21RetailTax(outlet, month, GameTradeMath.Money(paid * price));
                    lines.Add(GameTradeMath.Settle(sku, order.Region, actualRoute, payee, platformPayee, channelRate, license, paid, pirates, returned,
                        0, stockout + inventoryShortfall, price, game.GarageStudioRevenueShare, deliveryRate, deliveryPerCopy,
                        order.Preorder ? paid + returned : 0, tax) with
                    {
                        ImportSource = outlet == order.Region ? null : outlet,
                        DmOfferKey = order.DmOfferKey,
                        B01RegionalContractSigned = contractSigned,
                        B01System = system.Id,
                        B01SystemMajor = system.Major,
                        B01SystemRoyalty = systemRoyalty,
                        B01Device = order.B01Hardware ?? (sku.Form == Platform.Console ? order.B01Variant : null),
                        B01StoreDelivered = Math.Min(B01StoreDelivered, sold),
                        ConsumerPaymentShortfall = directPhysical ? stockDeliverable - sold : 0,
                        ConsumerSource = consumerSource,
                        ConsumerAuthorizations = consumerSlices
                    });
                }
            }
        }

        int direct = Math.Min(preorderUnits, units);
        int directRefunds = units == 0 ? 0 : (int)Math.Round(refunds * (double)direct / units);
        if (direct > 0) Settle(Demand(model?.Platform ?? GameManager.GameTradeForms(game)[0], model, _gm.HomeRegion,
            direct, directRefunds, pricing.UnitValue, preorder: true));
        if (channel == null) AddOrders(modelRows, units - direct, refunds - directRefunds, model);
        else
        {
            var split = GameTradeMath.Split(refunds, [channel.Model, channel.Generic]);
            AddOrders(modelRows, channel.Model, split[0], model);
            AddOrders(genericRows, channel.Generic, split[1], null);
        }
        var balances = new Dictionary<string, double>(inventory.DealerBalances, StringComparer.Ordinal);
        foreach (var adjustment in adjustments.Where(a => a.Allowance > 0))
            balances[adjustment.Dealer] = GameTradeMath.Money(balances.GetValueOrDefault(adjustment.Dealer) + adjustment.Allowance);
        double due = GameTradeMath.Money(balances.Values.Sum());
        double paid = Math.Min(GameTradeMath.Money(lines.Sum(l => l.Net)), due);
        inventory = inventory with { DealerBalances = balances, PreordersFilled = inventory.PreordersFilled + lines.Sum(l => l.Preorders) };
        return (new(lines.ToArray(), adjustments.ToArray(), due, paid), inventory, denied);
    }

    internal GameTradeInventory PrepareStudioLaunchMedia(AIStudio owner, AIStudio.AIGameRelease queued, int monthsUntil, decimal reserve = 0)
    {
        if (_gm.CourtFrozen(owner.Name) || StudioGameSeller.PlansFreeTitle(_gm, owner, queued)) return queued.TradeBeforeRelease;
        var target = _gm.StudioSalesTarget(queued.Distribution?.Model);
        queued.MarketSales = new() { Target = target, B02DesktopBuild = queued.B02DesktopBuild, Quality = queued.Score, Review = queued.Score, F04Launch = queued.F04Launch,
            DevelopmentCost = (long)Math.Max(0, queued.ProductionCost ?? 0) };
        var seller = new StudioGameSeller(_gm, _gm.GetNode<CompetitorAI>("CompetitorAI"), owner, queued);
        var game = seller.Product();
        return PrepareGameLaunchMedia(game, seller, monthsUntil, reserve: reserve);
    }

    // For a planned first title, releaseMonth is the anticipated publication month. Only technologies
    // and platform terms already visible to the simulation can contribute to the quote.
    internal decimal StartupMinimumMediaCost(EngineExport desktop, int releaseMonth)
    {
        if (desktop == null) return 0m;
        var game = new GameProject { Platform = Platform.PC, PriceModel = PriceModel.BuyToPlay,
            B02RequiresExplicitSystems = true, WizardPlan = new() { SystemIds = [desktop.SystemId],
                SystemMajors = new() { [desktop.SystemId] = desktop.SystemMajor } } };
        return StartupMediaCost(game, null, _gm.GameTradeState(game, null, null), releaseMonth);
    }

    internal decimal StartupOutstandingMediaCost(AIStudio studio, AIStudio.AIGameRelease title, int releaseMonth)
    {
        if (studio == null || StudioGameSeller.PlansFreeTitle(_gm, studio, title)) return 0m;
        title.MarketSales ??= new() { Target = _gm.StudioSalesTarget(title.Distribution?.Model),
            B02DesktopBuild = title.B02DesktopBuild, Quality = title.Score, Review = title.Score, F04Launch = title.F04Launch };
        var seller = new StudioGameSeller(_gm, _gm.GetNode<CompetitorAI>("CompetitorAI"), studio, title);
        var game = seller.Product();
        return StartupMediaCost(game, seller, _gm.GameTradeState(game, game.Market, seller), releaseMonth);
    }

    private decimal StartupMediaCost(GameProject game, StudioGameSeller seller, GameTradeInventory inventory, int releaseMonth,
        GameTradeSku onlySku = null, int? actualBookingMonth = null)
    {
        if (!inventory.AutoReorder || game.PriceModel != PriceModel.BuyToPlay) return 0m;
        decimal total = 0m;
        var quoted = new HashSet<GameTradeSku>();
        foreach (var (form, target) in _gm.B02GameRoutes(game))
        {
            var sku = _gm.TradeSkuFor(inventory, form, target, _gm.GameMonth);
            if (onlySku != null && sku != onlySku) continue;
            var terms = GameTradeRules.Settings.Media[sku.Medium];
            int month = actualBookingMonth ?? Math.Max(_gm.GameMonth, releaseMonth - terms.Lead);
            long timely = inventory.Orders.Where(batch => batch.Sku == sku && batch.Arrives <= releaseMonth &&
                batch.Arrives > (game.Market?.LastMonth ?? -1)).Sum(batch => (long)batch.Units);
            if (terms.Minimum <= 0 || (long)inventory.OnHand(sku) + timely >= terms.Minimum) continue;
            var distribution = _gm.B02TradeInventory(game, inventory, form);
            if (_gm.GameTradePhysicalShare(distribution, form, target, sku.Medium, game.PriceModel, month) <= 0 || !quoted.Add(sku))
                continue;
            if (_gm.QuoteGameMediaBatch(game, inventory, sku, target, seller, terms.Minimum, month) is { } batch)
                total += (decimal)(batch.Manufacturing + batch.License);
        }
        return total;
    }

    private void PreparePlayerLaunchMedia(GameProject game)
    {
        if (game.PriceModel != PriceModel.BuyToPlay || game.TradeInventoryBeforeRelease?.AutoReorder == false) return;
        if (!IsReleaseCandidate(game) && game.Phase != DevPhase.Marketing &&
            (game.Phase != DevPhase.Developing || game.DevProgress < .5f)) return;
        int month = _gm.GameMonth;
        int? ready = IsReleaseCandidate(game) ? month : ForecastCompletionMonth(game);
        if (!ready.HasValue) return;
        int scheduled = _gm.ReadGameDispatchPlan(game).TargetMonth ?? month;
        game.TradeInventoryBeforeRelease = PrepareGameLaunchMedia(game, null, Math.Max(0, Math.Max(scheduled, ready.Value) - month));
    }

    private GameTradeInventory PrepareGameLaunchMedia(GameProject game, StudioGameSeller seller, int monthsUntil, OfficeFirm office = null, decimal reserve = 0)
    {
        int month = _gm.GameMonth;
        var inventory = _gm.GameTradeState(game, game.Market, seller).Copy();
        if (!inventory.AutoReorder)
        {
            ObserveMediaDecision(game, seller, inventory, "launch", "auto-reorder-disabled", month, eta: monthsUntil);
            return inventory;
        }
        var rules = GameTradeRules.Settings;
        var offers = _gm.B02GameRoutes(game).ToList();
        if (offers.Count == 0)
        {
            ObserveMediaDecision(game, seller, inventory, "launch", "no-routes", month, eta: monthsUntil);
            return inventory;
        }
        var fans = _gm.GetNodeOrNull<FanManager>("FanManager");
        var trends = _gm.GetNodeOrNull<MarketTrendManager>("MarketTrendManager");
        double? previewReview = office != null ? game.FinalScore : seller == null ? PreviewReviewScore(game) : null;
        double fair = FairPrice(game, previewReview ?? game.ReleaseReviewScore);
        var launch = BuildLaunchAudience(game, 0, fans, trends, fair, seller, office, previewReview: previewReview);
        int confirmed = game.Preorder?.Outstanding ?? 0;
        foreach (var (form, platformTarget) in offers)
        {
            var sku = _gm.TradeSkuFor(inventory, form, platformTarget, month);
            var terms = rules.Media[sku.Medium];
            var distribution = _gm.B02TradeInventory(game, inventory, form);
            double fraction = _gm.GameTradePhysicalShare(distribution, form, platformTarget, sku.Medium, game.PriceModel, month);
            if (seller == null)
                fraction = Math.Max(fraction, _gm.B02RegionalPhysicalShare(game, distribution, office?.Id ?? "0",
                    _gm.HomeRegion, form, platformTarget, sku.Medium, game.PriceModel, month));
            if (fraction <= 0 || terms.Lead < monthsUntil)
            {
                ObserveMediaDecision(game, seller, inventory, "launch", fraction <= 0 ? "no-physical-share" : "outside-delivery-window",
                    month, sku, platformTarget, terms.Minimum, eta: monthsUntil, reserve: reserve);
                continue;
            }
            // Player shelf demand includes season/hype variance. Rival production keeps its existing cash exposure.
            double share = seller == null ? rules.LaunchOrderFraction : .08;
            double forecast = Math.Max(confirmed, launch.Demand * share / offers.Count) * fraction;
#if DEBUG
            if (seller != null && _gm.HasIndustryCampaign && form == Platform.PC && platformTarget == null &&
                SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_QA_ECO_LAUNCH_FORECAST") == "1")
                forecast = Math.Max(confirmed * fraction, RivalDesktopLaunchMedia(game, launch, seller, distribution, sku, month));
#endif
            long committed = (long)inventory.OnHand(sku) + inventory.Pipeline(sku, -1);
            int order = (int)Math.Clamp(Math.Ceiling(forecast) - committed, 0, int.MaxValue);
            ObserveMediaDecision(game, seller, inventory, "launch", order <= 0 ? "no-uncovered-demand" : "procurement-request",
                month, sku, platformTarget, terms.Minimum, order, monthsUntil, reserve, forecast);
            if (order <= 0) continue;
            order = Math.Max(terms.Minimum, order);
            BuyPlannedGameMedia(game, inventory, sku, platformTarget, seller, office, order, terms.Minimum, month, reserve, "launch");
        }
        return inventory;
    }

#if DEBUG
    private double RivalDesktopLaunchMedia(GameProject game, GameSalesAccount launch, StudioGameSeller seller,
        GameTradeInventory inventory, GameTradeSku sku, int month)
    {
        string owner = _gm.GameRegionRivalOwner(seller.Owner.Name);
        int year = _gm.CalendarYearAt(month);
        var regions = RegionalMarket.Regions.Select(region => (Region: region, Census: ConsumerGameCensus(region, month)))
            .Select(row => (row.Region, row.Census.Households, row.Census.Opportunities, row.Census.MobileShare,
                Routes: row.Census.Cohorts.Where(row => row.Form == Platform.PC &&
                    _gm.GameRunsInCohort(game, null, row.Form, row.Cohort, month)).ToArray()))
            .Where(row => row.Routes.Length > 0 && _gm.GameRegionAccess(owner, row.Region, month)).ToArray();
        double addressable = regions.Sum(row => row.Opportunities);
        var title = new RegionalTitle(game, launch, game.DesktopId, owner, null, 0, 1);
        double demand = 0, expectedReceipts = 0;
        foreach (var row in regions)
        {
            string region = row.Region;
            if (!_gm.B02GameRouteApproved(game, owner, region, sku.Form, month, null, sku.Medium)) continue;
            var price = GameReleasePricing.At(game, launch, month);
            double physical = _gm.B02RegionalPhysicalShare(game, inventory, owner, region, sku.Form, null, sku.Medium, price.Model, month);
            if (physical <= 0) continue;
            double compatible = row.Routes.Sum(route => route.Cohort.Units);
            double access = Math.Min(1, compatible / Math.Max(1, row.Households));
            var offer = GameOffer(title, region, MarketBuyer.CorePlayer, month, addressable, access, 0, 1);
            if (offer.Reach <= 0) continue;
            double ticket = RegionalMarket.RegionalPrice(offer.Price, offer.PriceTier);
            var market = ConsumerChoice.OpenRegion(region, year, row.Households, row.Opportunities,
                _gm.RegionalNominalPurchasingPower(region), row.MobileShare, null);
            double affordable = market.Opening.Where((_, i) => market.Funds[i] >= ticket).Sum();
            double piracy = _gm.GameTradePiracy(region, sku.Form, sku.Medium, null, game, seller, ticket, offer.FairPrice, month);
            var dealer = _gm.B01GameRetailChannel(region, seller.Owner.Name);
            bool direct = dealer.Owner == null;
            var rules = GameTradeRules.Settings;
            var unit = GameTradeMath.Settle(sku, region, direct ? GameTradeRoute.DirectPhysical : GameTradeRoute.Retail,
                dealer.Owner, null, dealer.Rate, 0, 1, 0, 0, 0, 0, ticket, game.GarageStudioRevenueShare,
                direct ? rules.DirectDeliveryRate : 0, direct ? rules.DirectDeliveryPerCopy : 0,
                retailTax: _gm.F21RetailTax(region, month, ticket));
            double buyers = Math.Min(compatible, affordable * offer.Reach * physical * (1 - piracy));
            demand += buyers;
            expectedReceipts += buyers * unit.Net;
        }
        int units = (int)Math.Clamp(Math.Floor(demand), 0, int.MaxValue);
        if (units <= 0) return 0;
        int minimum = GameTradeRules.Settings.Media[sku.Medium].Minimum;
        var batch = _gm.QuoteGameMediaBatch(game, inventory, sku, null, seller, Math.Max(minimum, units), month);
        return batch != null && expectedReceipts >= batch.Manufacturing + batch.License ? units : 0;
    }
#endif

    private bool BuyLaunchMedia(GameProject game, GameTradeInventory inventory, GameMediaBatch purchase,
        StudioGameSeller seller, OfficeFirm office, decimal reserve, string phase = null)
    {
        if (seller != null && office == null)
        {
            int lead = purchase.Arrives - purchase.Ordered;
            if (phase == "launch" && _gm.EcoGameStartupProtected(seller.Owner))
            {
                decimal cost = (decimal)(purchase.Manufacturing + purchase.License);
                int releaseMonth = Math.Max(purchase.Arrives, seller.Game.ReleaseMonth);
                decimal covered = StartupMediaCost(game, seller, inventory, releaseMonth, purchase.Sku, purchase.Ordered);
                var title = seller.Game;
                title.TradeBeforeRelease = inventory;
                reserve = Math.Max(reserve, _gm.EcoGameStartupReserveForLaunchMedia(seller.Owner, title, Math.Min(cost, covered)));
            }
            decimal available = seller.Owner.Wallet.Available - GameMediaPayrollReserve(
                (decimal)seller.Owner.SeniorPayrollDue, (decimal)seller.Owner.MonthlyStaffCost, lead, reserve);
            if (available < (decimal)(purchase.Manufacturing + purchase.License))
            {
                ObserveMediaDecision(game, seller, inventory, phase, "payroll-reserve", purchase.Ordered, purchase.Sku,
                    requested: purchase.Units, reserve: reserve, batch: purchase);
                return false;
            }
        }
        var opening = seller?.Owner.Wallet;
        bool bought = _gm.BuyGameMediaBatch(game, inventory, purchase, seller, office);
        ObserveMediaDecision(game, seller, inventory, phase, bought ? "bought" : "payment-refused", purchase.Ordered, purchase.Sku,
            requested: purchase.Units, reserve: reserve, batch: purchase, opening: opening);
        return bought;
    }

    private static decimal GameMediaPayrollReserve(decimal due, decimal monthly, int lead, decimal reserve) =>
        Math.Max(reserve, due + monthly * Math.Max(1, lead));

    private bool BuyPlannedGameMedia(GameProject game, GameTradeInventory inventory, GameTradeSku sku,
        IndustryPlatformTarget target, StudioGameSeller seller, OfficeFirm office, int order, int minimum,
        int month, decimal reserve = 0, string phase = null)
    {
        if (seller != null && inventory.Orders.Any(batch => batch.Sku == sku && batch.Ordered == month))
        {
            ObserveMediaDecision(game, seller, inventory, phase, "duplicate-sku-month", month, sku, target, minimum, order, reserve: reserve);
            return false;
        }
        if (_gm.QuoteGameMediaBatch(game, inventory, sku, target, seller, order, month) is not { } batch)
        {
            ObserveMediaDecision(game, seller, inventory, phase, "batch-quote-refused", month, sku, target, minimum, order, reserve: reserve);
            return false;
        }
        if (BuyLaunchMedia(game, inventory, batch, seller, office, reserve, phase)) return true;
        return order > minimum &&
            _gm.QuoteGameMediaBatch(game, inventory, sku, target, seller, minimum, month) is { } fallback &&
            BuyLaunchMedia(game, inventory, fallback, seller, office, reserve, phase);
    }

#if DEBUG
    private static readonly HashSet<string> ObservedLaunchMediaWorks = new(
        (Environment.GetEnvironmentVariable("GDT_QA_ECO_MEDIA_DECISIONS") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.Ordinal);

    internal static bool ObserveLaunchMediaFor(string work) =>
        SteamManager.QaIsolationActive && work != null && ObservedLaunchMediaWorks.Contains(work);
#endif

    [System.Diagnostics.Conditional("DEBUG")]
    private void ObserveMediaDecision(GameProject game, StudioGameSeller seller, GameTradeInventory inventory,
        string phase, string reason, int month, GameTradeSku sku = null, IndustryPlatformTarget target = null,
        int minimum = 0, int requested = 0, int? eta = null, decimal reserve = 0, double? forecast = null,
        GameMediaBatch batch = null, StudioWallet? opening = null)
    {
#if DEBUG
        if (phase == null || seller == null || !ObserveLaunchMediaFor(game.DesktopId)) return;
        var owner = seller.Owner;
        var wallet = owner.Wallet;
        var terms = sku is { } key ? GameTradeRules.Settings.Media[key.Medium] : null;
        var minimumQuote = minimum > 0 && sku is { } quoteSku
            ? _gm.QuoteGameMediaBatch(game, inventory, quoteSku, target, seller, minimum, month) : null;
        var payroll = (decimal)owner.MonthlyStaffCost;
        var arrears = (decimal)owner.SeniorPayrollDue;
        Godot.GD.Print("ECO_MEDIA_DECISION ", System.Text.Json.JsonSerializer.Serialize(new
        {
            work = game.DesktopId, studio = owner.Name, phase, reason, month, eta, sku, requested, forecast,
            lead = terms?.Lead, minimum = terms?.Minimum, minimumCost = MediaBatchCost(minimumQuote),
            batchCost = MediaBatchCost(batch), arrives = batch?.Arrives,
            cashBefore = opening?.Available ?? wallet.Available, cashAfter = wallet.Available,
            paid = opening is { } before ? -wallet.ChangeFrom(before) : 0m,
            payroll, arrears, reserved = terms == null ? (decimal?)null : GameMediaPayrollReserve(arrears, payroll, terms.Lead, reserve),
            onHand = sku is { } stockSku ? inventory.OnHand(stockSku) : (int?)null,
            inTransit = sku is { } transitSku ? inventory.Pipeline(transitSku, -1) : (int?)null,
            dealerStock = sku is { } dealerSku ? inventory.Dealers.Where(row => row.Sku == dealerSku).Sum(row => (long)row.Units) : (long?)null,
            orderedThisMonth = sku is { } orderSku && inventory.Orders.Any(row => row.Sku == orderSku && row.Ordered == month),
            autoReorder = inventory.AutoReorder
        }));

        static double? MediaBatchCost(GameMediaBatch quote) => quote == null ? null : quote.Manufacturing + quote.License;
#endif
    }

    internal GameDealerAdjustment[] PreviewGameDealerMarkdown(GameProject game, GameReleasePricePreview quote)
    {
        if (quote == null || PreviewReleasePriceChange(game, quote.Change) != quote) return [];
        var inventory = game.Market?.TradeInventory;
        if (inventory == null) return [];
        return inventory.Dealers.Select(shelf => GameTradeMath.Markdown(shelf,
            quote.After.Model == PriceModel.Free ? 0 : RegionalMarket.RegionalPrice(quote.After.SalePrice,
                game.Market.RegionPriceTiers.GetValueOrDefault(shelf.Region, RegionalPriceTier.Parity)),
            quote.EffectiveMonth, GameTradeRules.Settings)).OfType<GameDealerAdjustment>().ToArray();
    }

    private static void ConsumeDealerStock(GameTradeInventory inventory, GameTradeSku sku, string region, string dealer, int units)
    {
        foreach (var shelf in inventory.Dealers.Where(s => s.Sku == sku && s.Region == region && s.Dealer == dealer)
            .OrderBy(s => s.Shipped).ToArray())
        {
            if (units == 0) break;
            inventory.Dealers.Remove(shelf);
            int sold = Math.Min(shelf.Units, units);
            if (sold < shelf.Units) inventory.Dealers.Add(shelf with { Units = shelf.Units - sold });
            units -= sold;
        }
    }

    private static bool TryConsumerTicketCents(double price, out long cents)
    {
        cents = 0;
        if (!double.IsFinite(price) || price <= 0 || price > int.MaxValue) return false;
        decimal exact = (decimal)price * 100;
        if (exact != decimal.Truncate(exact)) return false;
        cents = (long)exact;
        return cents > 0;
    }

    private void CommitGameTrade(GameProject game, GameSalesReceipt receipt, StudioGameSeller seller, OfficeFirm office = null)
    {
        if (receipt.Trade is not { } close) return;
        var inventory = receipt.NextTradeInventory;
        var slices = close.Lines.SelectMany(line => line.ConsumerAuthorizations ?? []).ToArray();
        if (close.Lines.Any(line => line.ConsumerSource != null || line.ConsumerAuthorizations != null || line.ConsumerPaymentShortfall != 0))
        {
            var state = _gm.GameConsumers;
            var wallet = state.Settlement;
            var control = _gm.ReadConsumerSellerControl(seller?.Owner);
            if (wallet == null || office != null || state.LastMonth != receipt.Month || _gm.Kernel.InFlight != receipt.Month ||
                state.CheckedOut.Contains(game.DesktopId) || control == null ||
                slices.Any(slice => !ReferenceEquals(slice.Wallet, wallet) || slice.Purchase.BusinessMonth != receipt.Month ||
                    slice.Purchase.Work != game.DesktopId || slice.AccountingMonth != _gm.ConsumerVoucherAccountingMonth ||
                    slice.AccountingMonth - receipt.Month is < 0 or > 1 ||
                    slice.Seller.SellerLegalId != control.SellerLegalId || slice.Seller.VoucherActor != control.VoucherActor ||
                    !slice.Seller.ControlChain.SequenceEqual(control.ControlChain) ||
                    !state.Regions.TryGetValue(slice.Pool.Region, out var market) ||
                    !market.Awards.TryGetValue(game.DesktopId, out var award) || !ReferenceEquals(award, slice.Award) ||
                    !TryConsumerTicketCents(award.Price, out long cents) || cents != slice.UnitCents) ||
                slices.GroupBy(slice => slice.Pool).Any(group => group.Sum(slice => (long)slice.Units) >
                    group.First().Award.OpeningAwardUnits(group.Key.IncomeBand)))
                throw new InvalidOperationException("Stale consumer delivery quote");
            wallet.ValidateAndAuthorizeLines(state, close.Lines, game.DesktopId, receipt.Month, _gm.ConsumerVoucherAccountingMonth, control);
#if DEBUG
            if (slices.Length > 0) _gm.ConsumerCheckoutProbe?.Invoke("authorized", receipt.Month, _gm.ConsumerVoucherAccountingMonth, seller == null ? _gm.ConsumerVoucherAccountingMonth : _gm.StudioPostingMonth, control.VoucherActor, game.DesktopId);
#endif
        }
        game.Market.TradeInventory = inventory;
        if (_gm.HasIndustryCampaign && receipt.Pricing.Model == PriceModel.BuyToPlay)
            EcoChargeGame(_gm, game, receipt);
        if (_gm.HasIndustryCampaign) SettleConsumerGameCheckout(game, receipt);
        foreach (var line in close.Lines)
        {
            bool store = line.Route == GameTradeRoute.DigitalStore;
            if (line.B01StoreDelivered > 0) _gm.B01ManagedGameStore(line.ChannelOwner)?.B01CommitStoreDelivery(receipt.Month, line.B01StoreDelivered);
            _gm.PostGameTradeIncome(line.ChannelOwner, line.ChannelFee, game, storeOrders: store ? line.Paid : 0,
                store: store, externalStore: store && line.ChannelOwner != (seller?.Owner.Name ?? (office == null ? GameManager.PlayerGamePayee : office.Id)));
            _gm.B01PostGameTradeIncome(line.PlatformOwner, line.PlatformFee, game, true, 0, 0, false, false,
                !line.B01SystemRoyalty ? line.Sku.ModelId : null);
        }
        _gm.FixF02RecordSettledStoreSales(game, seller?.Owner, close);
        if (_gm.DynamicMarketMonth?.Retail is { } dynamicRetail && office == null)
            dynamicRetail.ClosedGames.Add(game.DesktopId);
        if (office == null && receipt.Pricing.Model == PriceModel.BuyToPlay)
            for (int i = 0; i < close.Lines.Length; i++)
            {
                var line = close.Lines[i];
#if DEBUG
                if (line.DmOfferKey == null && line.Preorders == 0 && line.ImportSource == null)
                    _gm.ObserveDmRetailLegacy(DmExposureProductKind.Content, null, line.Paid);
#endif
                if (line.Paid == 0 || line.DmOfferKey == null || line.Preorders > 0 || line.ImportSource != null) continue;
                _gm.DmRetailDelivered(line.Region, game.DesktopId, EcoGameSales.Key(game.DesktopId, receipt.Month, i),
                    line.Paid, EcoGameSales.Cents(1, line.Price), line.Sku.Form.ToString(),
                    offerKey: line.DmOfferKey);
            }
        _gm.B01BookDeliveryShortfall(game, close, seller, office);
        // Retail markdown allowances are owed even without consumer purchases that month.
        _gm.SettleGameDealerBalances(game, inventory, close.DealerPaid, seller, office);
        foreach (var shortage in close.Lines.Where(l => !_gm.HasIndustryCampaign && l.Stockout > 0 && l.Preorders == 0)
            .GroupBy(l => (l.Region, l.Sku.Form, l.Sku.Model)))
        {
            string prefix = seller?.Game.Distribution?.Model != null && !shortage.Key.Model ? "generic/" : "";
            double missing = shortage.Sum(l => (double)l.Stockout);
            foreach (var (buyer, weight) in GameBuyerMix)
            {
                string key = $"{prefix}{shortage.Key.Region}/{(int)shortage.Key.Form}/{(int)buyer}/";
                var waits = game.Market.RegionWaiting.Where(entry => entry.Key.StartsWith(key, StringComparison.Ordinal) &&
                    entry.Value.LastMonth == receipt.Month).Select(entry => entry.Value).ToArray();
                foreach (var wait in waits) wait.Stockout += missing * weight / (TotalGameBuyerRatio * waits.Length);
            }
        }
        if (!inventory.AutoReorder || receipt.Age + 1 >= game.SalesLifetimeMonths || receipt.Pricing.Model == PriceModel.Free)
        {
            ObserveMediaDecision(game, seller, inventory, "reorder", !inventory.AutoReorder ? "auto-reorder-disabled" :
                receipt.Age + 1 >= game.SalesLifetimeMonths ? "sales-lifetime-ended" : "free-title", receipt.Month);
            return;
        }
        var rules = GameTradeRules.Settings;
        foreach (var group in close.Lines.Where(l => l.Sku.Medium != IndustryMedium.Digital && (l.Paid > 0 || l.Stockout > 0 || l.Preorders > 0)).GroupBy(l => l.Sku))
        {
            var target = group.Key.Model ? _gm.GameOrderStockTarget(seller?.Game.MarketSales.Target ?? game.PlatformTarget, group.Key) : null;
            int minimum = rules.Media[group.Key.Medium].Minimum;
            long wanted = group.Sum(l => (long)l.Paid + l.Stockout);
            long stock = inventory.OnHand(group.Key) + inventory.Pipeline(group.Key, receipt.Month) +
                inventory.Dealers.Where(s => s.Sku == group.Key).Sum(s => (long)s.Units);
            int lead = rules.Media[group.Key.Medium].Lead;
            long missing = group.Sum(l => (long)l.Stockout);
            // Cover declining new demand over the lead and the decayed unmet orders. The
            // latter are already in wanted; do not count them twice in the forecast.
            long forecast = (long)Math.Ceiling((wanted - missing) * rules.ReorderDemandFraction * lead + missing * Math.Pow(.85, lead));
            if (inventory.PreordersFilled < game.Preorder?.Outstanding) forecast = Math.Max(forecast, wanted);
            int order = forecast > stock ? (int)Math.Clamp(forecast - stock, minimum, int.MaxValue) : 0;
            ObserveMediaDecision(game, seller, inventory, "reorder", forecast <= stock ? "stock-covers-demand" : "procurement-request",
                receipt.Month, group.Key, target, minimum, order, forecast: forecast);
            if (forecast <= stock) continue;
            BuyPlannedGameMedia(game, inventory, group.Key, target, seller, office, order, minimum, receipt.Month, phase: "reorder");
        }
    }

}
