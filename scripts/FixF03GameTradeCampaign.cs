using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public partial class GameManager
{
    internal const string PlayerGamePayee = "@player";
    internal int MaxGameMediaLead => GameTradeRules.Settings.Media.Values.Max(m => m.Lead);

    internal string GamePlatformPayee(IndustryPlatformTarget target)
    {
        if (target == null) return null;
        if (target.SystemId is { } historical) return "@historical/" + historical;
        if (target.Own) return PlayerGamePayee;
        int holder = CourtPlatformOwner(target.Maker, target.ModelQuarter);
        if (holder == 0) return PlayerGamePayee;
        string name = holder < 0 || holder == CompetitorCompanyId(target.Maker) ? target.Maker : CourtName(holder);
        return GameTradeStudio(name) == null ? null : name;
    }

    private AIStudio GameTradeStudio(string name) => RivalStudio(name) ?? (name == null ? null :
        _competitor?.Studios.Find(studio => studio.Name == name));

    private IndustryHardwareBlueprint GameTradeBoard(IndustryPlatformTarget target) => target?.Specification ??
        (target != null && !target.Own && FindRivalFirm(target.Maker) is { } firm ? RivalModelBlueprint(firm, target.ModelQuarter) : null);

    internal static string GameTradeModelId(IndustryPlatformTarget target) => target.SystemId is { } system ? "historical/" + system : target.Own
        ? "player/" + target.ProductId.ToString(CultureInfo.InvariantCulture)
        : FormattableString.Invariant($"{target.Maker}/{target.ModelQuarter}");

    internal double PublishedGameRoyalty(IndustryPlatformTarget target)
    {
        if (target == null) return 0;
        if (B02HistoricalTradeTerms(target) is { } historical) return historical.B02Royalty;
        string owner = GamePlatformPayee(target);
        double? rate = owner == PlayerGamePayee ? Industry.GamePlatformRates?.GetValueOrDefault(GameTradeModelId(target), -1) :
            owner == null ? null : FindRivalFirm(owner)?.GamePlatformRates?.GetValueOrDefault(target.ModelQuarter, -1);
        var medium = GameTradeBoard(target)?.Medium ?? IndustryMedium.Digital;
        return Math.Min(rate is >= 0 ? rate.Value : GameTradeRules.Settings.Media[medium].PlatformRate, GameTradeRoyaltyCap(target));
    }

    internal GameRoyaltyQuote PreviewGamePlatformRoyalty(IndustryPlatformTarget target, double rate)
    {
        string reason = !HasIndustryCampaign || target == null || GamePlatformPayee(target) != PlayerGamePayee ||
            (target.Own && !Hardware.Products.Any(p => p.Id == target.ProductId)) ? "unavailable" :
            !double.IsFinite(rate) || rate < 0 || rate > GameTradeRoyaltyCap(target) ? "rate" : null;
        return new(target == null ? null : GameTradeModelId(target), target == null || !HasIndustryCampaign ? 0 : PublishedGameRoyalty(target),
            rate, GameTradeReason(reason));
    }

    internal bool ApplyGamePlatformRoyalty(IndustryPlatformTarget target, GameRoyaltyQuote quote)
    {
        if (quote is not { Reason: null } || PreviewGamePlatformRoyalty(target, quote.Proposed) != quote) return false;
        (Industry.GamePlatformRates ??= new())[quote.ModelId] = quote.Proposed;
        return true;
    }

    internal double ExistingGameRoyaltyCap(string owner) => owner == PlayerGamePayee && IndustryRivalAccessOrder
        ? EmpireAntitrustRules.Config.Value.CommissionCapPercent / 100 : 1;

    private double GameTradeRoyaltyCap(IndustryPlatformTarget target) =>
        Math.Min(ExistingGameRoyaltyCap(GamePlatformPayee(target)), GameTradeRules.Settings.MaxPlatformRate);

    internal bool CanSignGameRoyalty(IndustryStudioPlatform model, double rate) => double.IsFinite(rate) && rate >= 0 &&
        rate <= model.Fee && rate <= GameTradeRoyaltyCap(StudioSalesTarget(model));

    internal static string GameTradeReason(string reason) => reason == null ? null : Loc.Tr("fix.f03." + reason);

    internal GameTradeInventory GameTradeState(GameProject game, GameSalesAccount account, StudioGameSeller seller)
    {
        var inventory = account?.TradeInventory ?? game.TradeInventoryBeforeRelease ?? new();
        IndustryMedium medium = HasIndustryCampaign && seller == null ? CommerceMedium(game) switch
        {
            "disc" => IndustryMedium.Disc, "download" => IndustryMedium.Digital, _ => IndustryMedium.Cartridge
        } : WorldTechnology.IsAvailable("media.Disc") ? IndustryMedium.Disc : IndustryMedium.Cartridge;
        if (medium == IndustryMedium.Digital && !DigitalStoreAvailable)
            medium = WorldTechnology.IsAvailable("media.Disc") ? IndustryMedium.Disc : IndustryMedium.Cartridge;
        if (HasIndustryCampaign && medium == IndustryMedium.Cartridge && !CommerceFormatAvailable("cartridge"))
            medium = IndustryMedium.Disk;
        int editionMonth = game.IsReleased && game.OriginalReleaseMonth >= 0 ? game.OriginalReleaseMonth : GameMonth;
        return inventory with { GenericConsoleMedium = inventory.GenericConsoleMedium ?? medium,
            GenericPcMedium = inventory.GenericPcMedium ?? (GameDiscAvailableAt(editionMonth) ? IndustryMedium.Disc : IndustryMedium.Disk) };
    }

    private bool GameDiscAvailableAt(int month) => WorldTechnology.IsAvailable("media.Disc") &&
        WorldTechnology.FirstEvidence("media.Disc") is { } evidence && (evidence.Month ?? 0) <= month;

    internal IndustryMedium GameTradeMedium(GameTradeInventory inventory, Platform form, IndustryPlatformTarget target, int month)
    {
        if (target?.SystemId == BallySystemId) return IndustryMedium.Cassette;
        if (B02HistoricalTradeTerms(target) is { } historical)
            return historical.B02Disc ? IndustryMedium.Disc : IndustryMedium.Cartridge;
        if (GameTradeBoard(target) is { } board) return board.Medium;
        if (form == Platform.Mobile) return IndustryMedium.Digital;
        if (form == Platform.Console) return inventory.GenericConsoleMedium ?? IndustryMedium.Cartridge;
        return inventory.GenericPcMedium ?? (GameDiscAvailableAt(month) ? IndustryMedium.Disc : IndustryMedium.Disk);
    }

    internal bool CanGameTradeDigital(Platform form, IndustryPlatformTarget target, IndustryMedium medium, int month) =>
        target?.SystemId != BallySystemId && DigitalDistributionSince(month).HasValue &&
        (medium == IndustryMedium.Digital || form is Platform.Mobile or Platform.PC || target == null ||
            B02HistoricalTradeTerms(target) is { B02DigitalFrom: > 0 } historical &&
                HistoricalOpening.Contains(CampaignStartYear, historical.B02DigitalFrom));

    internal double GameTradePhysicalShare(GameTradeInventory inventory, Platform form, IndustryPlatformTarget target, IndustryMedium medium,
        PriceModel pricing, int month)
    {
        // Existing physical copies can still circulate after the publisher switches to free access.
        if (pricing == PriceModel.Free || medium == IndustryMedium.Digital ||
            inventory.Mix == GameTradeMix.DigitalOnly && CanGameTradeDigital(form, target, medium, month)) return 0;
        if (inventory.Mix == GameTradeMix.PhysicalOnly || !CanGameTradeDigital(form, target, medium, month)) return 1;
        var rules = GameTradeRules.Settings;
        double floor = form == Platform.PC && pricing == PriceModel.BuyToPlay ? rules.PcMinimumPhysicalShare : rules.MinimumPhysicalShare;
        int since = DigitalDistributionSince(month) ?? month;
        return Math.Clamp(1 - (month - since) / (12d * Math.Max(1, rules.DigitalAdoptionYears)), floor, 1);
    }

    private bool CanManageGameTrade(GameProject game) => game is { IsCancelledAfterProto: false } &&
        GameDevManager.IsMarketEdition(game) && _devMgr.Projects.Contains(game) &&
        (game.IsReleased ? CanManageReleasePricing(game) : GameDevManager.IsReleaseCandidate(game) &&
            (!HasIndustryCampaign || !FranchiseHoldsWork(game.PlatformCatalogId)));

    internal GameTradePolicyQuote PreviewGameTradePolicy(GameProject game, GameTradeMix mix, bool autoReorder)
    {
        string reason = !CanManageGameTrade(game) || !Enum.IsDefined(mix) ? "unavailable" : null;
        if (reason == null && mix != GameTradeMix.Automatic)
        {
            var inventory = GameTradeState(game, game.Market, null);
            foreach (var (form, target) in B02GameRoutes(game))
            {
                var medium = GameTradeMedium(inventory, form, target, GameMonth);
                if ((mix == GameTradeMix.DigitalOnly && !CanGameTradeDigital(form, target, medium, GameMonth)) ||
                    (mix == GameTradeMix.PhysicalOnly && medium == IndustryMedium.Digital)) reason = "medium";
            }
        }
        return new(game?.DesktopId, mix, autoReorder, GameTradeReason(reason));
    }

    internal bool ApplyGameTradePolicy(GameProject game, GameTradePolicyQuote quote)
    {
        if (quote is not { Reason: null } || PreviewGameTradePolicy(game, quote.Mix, quote.AutoReorder) != quote) return false;
        SaveGameTradeState(game, GameTradeState(game, game.Market, null) with { Mix = quote.Mix, AutoReorder = quote.AutoReorder });
        return true;
    }

    internal static Platform[] GameTradeForms(GameProject game) => game.Platform == Platform.All
        ? [Platform.PC, Platform.Console, Platform.Mobile] : [game.Platform];

    private static void SaveGameTradeState(GameProject game, GameTradeInventory inventory)
    {
        if (game.Market == null) game.TradeInventoryBeforeRelease = inventory;
        else game.Market.TradeInventory = inventory;
    }

    internal GameMediaOrder PreviewGameMediaOrder(GameProject game, Platform form, int units) =>
        B02QuoteGameMediaOrder(game, form, units, null, firstTarget: true);

    internal GameMediaOrder B02PreviewGameMediaOrder(GameProject game, Platform form, int units, string modelId) =>
        B02QuoteGameMediaOrder(game, form, units, modelId, firstTarget: false);

    private GameMediaOrder B02QuoteGameMediaOrder(GameProject game, Platform form, int units, string modelId, bool firstTarget)
    {
        if (!CanManageGameTrade(game) || game.IsReleased && game.Market == null) return new(null, GameTradeReason("unavailable"));
        var route = B02GameRoutes(game).Where(pair => pair.Form == form &&
            (firstTarget || (pair.Target == null ? null : GameTradeModelId(pair.Target)) == modelId)).Select(pair => (pair.Target, Found: true)).FirstOrDefault();
        if (!route.Found) return new(null, GameTradeReason("unavailable"));
        var inventory = GameTradeState(game, game.Market, null);
        var target = route.Target;
        var sku = TradeSkuFor(inventory, form, target, GameMonth);
        var routeInventory = B02TradeInventory(game, inventory, form);
        var pricing = GameReleasePricing.At(game, game.Market, GameMonth).Model;
        if (GameTradePhysicalShare(routeInventory, form, target, sku.Medium, pricing, GameMonth) == 0 &&
            !RegionalMarket.Regions.Any(region => GameRegionAccess(F02Player, region, GameMonth) &&
                B02RegionalPhysicalShare(game, routeInventory, F02Player, region, form, target, sku.Medium, pricing, GameMonth) > 0))
            return new(null, GameTradeReason("medium"));
        var batch = QuoteGameMediaBatch(game, inventory, sku, target, null, units, GameMonth);
        if (batch == null) return new(null, GameTradeReason("quantity"));
        return new(batch, _res.AvailableForBank((decimal)(batch.Manufacturing + batch.License)) < (decimal)(batch.Manufacturing + batch.License)
            ? GameTradeReason("funds") : null, inventory.Orders.Count);
    }

    internal GameMediaDisposal PreviewGameMediaDisposal(GameProject game, GameTradeSku sku, int units)
    {
        int available = sku == null ? 0 : game?.Market?.TradeInventory?.OnHand(sku) ?? 0;
        string reason = sku == null || !CanManageGameTrade(game) || game.Market?.TradeInventory == null ? "unavailable" :
            units <= 0 || units > available ? "quantity" : null;
        return new(game?.DesktopId, sku, units, available, GameTradeReason(reason));
    }

    internal bool ScrapGameMedia(GameProject game, GameMediaDisposal quote)
    {
        if (quote is not { Reason: null } || PreviewGameMediaDisposal(game, quote.Sku, quote.Units) != quote) return false;
        var inventory = game.Market.TradeInventory.Copy();
        inventory.MoveStock(quote.Sku, -quote.Units);
        inventory.Scrapped.Add(new(quote.Sku, quote.Units));
        game.Market.TradeInventory = inventory;
        return true;
    }

    internal bool OrderGameMedia(GameProject game, GameMediaOrder quote)
    {
        if (quote is not { Batch: { } batch, Reason: null } || B02PreviewGameMediaOrder(game, batch.Sku.Form, batch.Units, batch.Sku.ModelId) != quote) return false;
        var inventory = GameTradeState(game, game.Market, null).Copy();
        if (!BuyGameMediaBatch(game, inventory, batch, null, null)) return false;
        SaveGameTradeState(game, inventory);
        return true;
    }

    internal GameTradeSku TradeSkuFor(GameTradeInventory inventory, Platform form, IndustryPlatformTarget target, int month) =>
        new(form, target != null, GameTradeMedium(inventory, form, target, month), target == null ? null : GameTradeModelId(target));

    internal GameMediaBatch QuoteGameMediaBatch(GameProject game, GameTradeInventory inventory, GameTradeSku sku,
        IndustryPlatformTarget target, StudioGameSeller seller, int units, int month)
    {
        var terms = GameTradeRules.Settings.Media[sku.Medium];
        int lastClosed = game.Market?.LastMonth ?? -1;
        long stock = inventory.OnHand(sku) + inventory.Dealers.Where(s => s.Sku == sku).Sum(s => (long)s.Units) +
            inventory.Pipeline(sku, lastClosed);
        if (terms.Minimum == 0 || units < terms.Minimum || stock + units > int.MaxValue) return null;
        string holder = GamePlatformPayee(target);
        string publisher = seller?.Owner.Name ?? PlayerGamePayee;
        double perUnitLicense = holder == null || B01SameGameGroup(holder, publisher)
            ? 0 : B02HistoricalTradeTerms(target)?.B02MediaLicense ?? terms.License;
        double manufacturing = terms.Cost * units + IndustryPhysicalCopyCost(game, units);
        return new(sku, month, month + terms.Lead, units, GameTradeMath.Money(manufacturing),
            GameTradeMath.Money(perUnitLicense * units), perUnitLicense > 0 ? holder : null);
    }

    internal bool BuyGameMediaBatch(GameProject game, GameTradeInventory inventory, GameMediaBatch batch,
        StudioGameSeller seller, OfficeFirm office)
    {
        decimal cost = (decimal)(batch.Manufacturing + batch.License);
        if (!PayGameTradeCost(game, cost, seller, office, "outsource")) return false;
        inventory.Orders.Add(batch);
        B01PostGameTradeIncome(batch.Licensee, batch.License, game, true, batch.Units, 0, false, false, batch.Sku.ModelId);
        return true;
    }

    internal bool PayGameTradeCost(GameProject game, decimal cost, StudioGameSeller seller, OfficeFirm office, string category)
    {
        if (cost <= 0) return true;
        if (office != null)
        {
            long rounded = (long)Math.Ceiling(cost);
            if (office.Cash < rounded) return false;
            var project = office.Projects?.Values.FirstOrDefault(p => p.MarketId == game.DesktopId);
            if (project == null || (!project.Released.HasValue && (category != "outsource" || GameMonth < project.Ready))) return false;
            if (category == "outsource") project.MediaPaid = checked(project.MediaPaid + rounded);
            else if (category == "publishing") project.DealerPaidFromCash = checked(project.DealerPaidFromCash + rounded);
            else return false;
            office.Cash -= rounded;
            return true;
        }
        if (seller == null) return _res.PostExactCorporateCash(-cost, category);
        if (seller.Owner.Wallet.Available < cost) return false;
        seller.Owner.PostCash(-(double)cost, StudioCashKind.Expense, game.DesktopId, exact: -cost);
        return true;
    }

    internal void SettleGameDealerBalances(GameProject game, GameTradeInventory inventory, double availableFromSales,
        StudioGameSeller seller = null, OfficeFirm office = null)
    {
        if (inventory == null) return;
        foreach (var (dealer, amount) in inventory.DealerBalances.OrderBy(x => x.Key, StringComparer.Ordinal).ToArray())
        {
            double fromSales = Math.Min(amount, availableFromSales);
            availableFromSales = GameTradeMath.Money(availableFromSales - fromSales);
            double unpaid = GameTradeMath.Money(amount - fromSales);
            decimal cash = (decimal)unpaid;
            if (office != null) cash = Math.Min(cash, office.Cash);
            else if (seller != null) cash = Math.Min(cash, seller.Owner.Wallet.Available);
            else cash = _res.AvailableForBank(cash);
            cash = Math.Max(0, decimal.Floor(cash * 100) / 100);
            if (!PayGameTradeCost(game, cash, seller, office, "publishing")) cash = 0;
            PostGameTradeIncome(dealer, GameTradeMath.Money(fromSales + (double)cash), game);
            unpaid = GameTradeMath.Money(unpaid - (double)cash);
            if (unpaid > 0) inventory.DealerBalances[dealer] = unpaid;
            else inventory.DealerBalances.Remove(dealer);
        }
    }

    internal void PostGameTradeIncome(string owner, double amount, GameProject game, bool platform = false, int licensed = 0,
        int storeOrders = 0, bool store = false, bool externalStore = false)
        => B01PostGameTradeIncome(owner, amount, game, platform, licensed, storeOrders, store, externalStore, null);

    internal void B01PostGameTradeIncome(string owner, double amount, GameProject game, bool platform, int licensed,
        int storeOrders, bool store, bool externalStore, string modelId)
    {
        if (owner == null || (amount <= 0 && storeOrders <= 0)) return;
        string reason = modelId != null && !modelId.StartsWith("historical/", StringComparison.Ordinal)
            ? B01HardwareRoyaltyPrefix + modelId : platform ? "industry.game.platform" : store ? "industry.game.store" : "industry.game.retail";
        if (owner == PlayerGamePayee)
        {
            if (amount > 0) _res.PostExactCorporateCash((decimal)amount, platform ? "industry_hardware" : "publishing_royalty", reason, operatingIncome: true);
        }
        else if (GameTradeStudio(owner) is { } studio && amount > 0)
            ReceiveStudioRevenue(studio, (float)amount, StudioCashKind.Royalty,
                modelId == null ? game.DesktopId : reason, exact: (decimal)amount);
        else if (GameTradeStudio(owner) == null) return;
        if (HasIndustryCampaign && platform && amount > 0 && reason.StartsWith(B01HardwareRoyaltyPrefix, StringComparison.Ordinal))
        {
            var royaltyBook = owner == PlayerGamePayee ? Distribution.GameTradeIncome ??= new() :
                FindRivalFirm(owner) is { } hardwareFirm ? hardwareFirm.GameMediaIncome ??= new() : null;
            royaltyBook?.B01RecordHardware(GameMonth, modelId, (decimal)amount);
        }
        if (HasIndustryCampaign && (licensed > 0 || store))
        {
            var state = owner == PlayerGamePayee ? Distribution : FindRivalFirm(owner)?.EntrantCommerce?.Channels;
            if (state != null && (owner == PlayerGamePayee || state.Trials.ContainsKey("store")))
            {
                var book = state.GameTradeIncome ??= new();
                var month = book.For(GameMonth);
                if (licensed > 0) { month.LicensedCopies += licensed; month.MediaFees += amount; }
                if (store) { month.StoreFees += amount; month.StoreOrders += storeOrders; if (externalStore) month.ExternalStoreOrders += storeOrders; }
            }
            if (owner != PlayerGamePayee && FindRivalFirm(owner) is { } firm)
            {
                var month = (firm.GameMediaIncome ??= new()).For(GameMonth);
                if (licensed > 0) { month.LicensedCopies += licensed; month.MediaFees += amount; }
                if (store) { month.StoreOrders += storeOrders; month.StoreFees += amount; if (externalStore) month.ExternalStoreOrders += storeOrders; }
            }
        }
    }

    internal (string Owner, double Rate) GameRetailChannel(string region, string publisher)
    {
        var channel = B01GameRetailChannel(region, publisher);
        return (channel.Owner, channel.Rate);
    }

    internal List<(string Owner, double Rate, double Share)> GameDigitalChannels(GameProject game, AIStudio developer, Platform form, string holder, string publisher, int month)
    {
        var offers = new List<(string Owner, double Rate, double Share)>();
        if (!HasIndustryCampaign) return offers;
        bool Consider(IndustryCommerceState state, string owner)
        {
            if (!state.B01ServesGameStore(form, holder, owner, month)) return false;
            string store = F02Owner(owner == PlayerGamePayee ? null : GameTradeStudio(owner));
            if (state.LastShare > 0 && F02ApprovalActive(F02Owner(developer), game.DesktopId, F02StoreRoute(store), month)) offers.Add((owner, owner == publisher ? 0 : Math.Clamp(state.Fee / 100d, 0, 1), Math.Clamp(state.LastShare, 0, 1)));
            return true;
        }
        Consider(Distribution, PlayerGamePayee);
        foreach (var firm in MarketRivals.Firms.OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            if (RivalStudio(firm.Name) == null) continue;
            if (firm.EntrantCommerce?.Channels is { } state && Consider(state, firm.Name)) continue;
            if (form == Platform.PC && firm.CounterProduct is { LastShare: > 0 } counter && counter.LastMonth >= month - 1)
                offers.Add((firm.Name, firm.Name == publisher ? 0 : Math.Clamp(counter.Fee / 100d, 0, 1), Math.Clamp(counter.LastShare, 0, 1)));
        }
        return offers;
    }

    internal string GameTradeProtection(GameProject game, StudioGameSeller seller) => game.CopyProtection ??
        (!HasIndustryCampaign ? "none" : seller == null ? Distribution.Protection :
            FindRivalFirm(seller.Owner.Name)?.EntrantCommerce?.Channels.Protection ?? "none");

    internal double GameTradePiracy(string region, Platform form, IndustryMedium medium, IndustryPlatformTarget target,
        GameProject game, StudioGameSeller seller, double price, double fair, int month)
    {
        if (price <= 0) return 0;
        string mediumKey = medium switch
        {
            IndustryMedium.Cartridge => "cartridge", IndustryMedium.Disc => "disc", IndustryMedium.Disk or IndustryMedium.Cassette => "pc",
            IndustryMedium.Digital when form == Platform.Mobile => "mobile", _ => "download"
        };
        string protection = GameTradeProtection(game, seller);
        double service = seller == null ? CommerceServiceStrength(protection) : 0;
        if (seller != null && protection == "service" && FindRivalFirm(seller.Owner.Name)?.EntrantCommerce is { } commerce &&
            commerce.ServerPaidMonth >= month - 1 && commerce.Channels.Trials.GetValueOrDefault("store") is { Paused: false, Failed: < 0 } trial &&
            trial.LastOperated >= month - 1)
            service = Math.Clamp(.25 + IndustryCommerceModel.LockIn(commerce.Channels) * .75, 0, 1);
        double multiplier = IndustryCommerceModel.Piracy(mediumKey, protection, service) /
            IndustryCommerceModel.Piracy("pc", "none", 0);
        if (GameTradeBoard(target)?.SecurityChip == true && medium != IndustryMedium.Digital) multiplier *= .28;
        double basis = RegionalMarket.PiracyRate(region, CalendarYearAt(month));
        if (seller == null && HasIndustryCampaign && Empire.Has(EmpireKind.Legal) && Empire.LegalTutor)
            multiplier *= Empire.Community switch { 1 => .86, 2 => .75, 3 => .50, _ => 1 };
        return IndustryDistributionMarket.PriceAdjustedPiracy(basis * multiplier, price / Math.Max(.01, fair), RegionalMarket.PurchasingPower(region));
    }
}
