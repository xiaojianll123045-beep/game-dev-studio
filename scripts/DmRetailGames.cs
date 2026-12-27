using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameDevManager
{
    internal void CollectDmRetailGameOffers(List<DmRetailOffer> offers, int month)
    {
        var devices = RegionalMarket.Regions.ToDictionary(region => region, region => ConsumerGameCensus(region, month).Cohorts,
            StringComparer.Ordinal);
        void Add(GameProject game, GameSalesAccount account, string owner, StudioGameSeller seller, int opened)
        {
            int age = month - opened;
            if (account == null || age < 0 || age >= game.SalesLifetimeMonths || account.LastMonth >= month ||
                string.IsNullOrEmpty(game.ExistingDesktopId)) return;
            var price = GameReleasePricing.At(game, account, month);
            if (price.Model != PriceModel.BuyToPlay) return;
            var signed = game.PlatformTarget ?? seller?.Game.MarketSales?.Target;
            var inventory = _gm.GameTradeState(game, account, seller);
            string company = _gm.ConsumerCompany(seller?.Owner.Name);
            string studio = seller == null ? null : CompetitorAI.IndustryStudioId(seller.Owner);
            string category = game.Genre.ToString();
            string license = EcoGameSales.Root(game).DesktopId;
            foreach (var (region, cohorts) in devices)
            {
                double coverage = account.AtlasMarkets == null ? 1 : AtlasSales.Coverage(_gm.GameSellerEconomy(owner), region,
                    _gm.CalendarYearAt(month), account.AtlasMarkets, month % 12 + 1);
                if (coverage <= 0 || !_gm.CanAdapt(game, owner, region, month)) continue;
                double localPrice = RegionalMarket.RegionalPrice(price.SalePrice,
                    account.RegionPriceTiers.GetValueOrDefault(region, RegionalPriceTier.Parity));
                if (!double.IsFinite(localPrice) || localPrice < .01 || localPrice > int.MaxValue) continue;
                long unit = EcoGameSales.Cents(1, localPrice);
                void Offer(Platform form, IndustryPlatformTarget target, string system, int major, string hardware, string variant, double runtimeWeight = 1)
                {
                    bool generic = seller?.Game.Distribution?.Model != null && signed != null && target?.SameModel(signed) != true;
                    if (generic && seller.ExclusiveIn(month)) return;
                    var sku = _gm.TradeSkuFor(inventory, form, target, month);
                    var distribution = _gm.B02TradeInventory(game, inventory, form);
                    bool physical = sku.Medium != IndustryMedium.Digital && distribution.Mix != GameTradeMix.DigitalOnly &&
                        _gm.B02GameRouteApproved(game, owner, region, form, month, target, sku.Medium);
                    bool digital = distribution.Mix != GameTradeMix.PhysicalOnly &&
                        _gm.CanGameTradeDigital(form, target, sku.Medium, month) &&
                        _gm.B02GameRouteApproved(game, owner, region, form, month, target, IndustryMedium.Digital);
                    if (!physical && !digital) return;
                    double reach = _gm.B02GameCohortReach(game, owner, region, form, month, target);
                    if (reach <= 0) return;
                    offers.Add(new(region, game.DesktopId, category, DmExposureProductKind.Content, unit)
                    {
                        PlatformId = form.ToString(), SystemId = system, SystemMajor = major, RequiredDeviceId = hardware,
                        VendorId = company, StudioId = studio, LicenseId = license, GameVariant = variant,
                        SeriesId = game.BaseProject == null ? null : license, GenericGameRoute = generic, Game = game, GameTarget = signed,
                        ActualQuality = Math.Clamp(game.FinalScore / GameProject.MaxScore, 0, 1),
                        PublicReview = game.PublishedReviewScore is int published && age > 0 ? Math.Clamp(published / 100d, 0, 1) : null,
                        Coverage = Math.Clamp(coverage * reach * runtimeWeight, 0, 1), PublicShelf = physical, PlatformShelf = digital
                    });
                }
                foreach (var (form, cohort) in cohorts.DistinctBy(row => (row.Form, row.Cohort.Hardware, row.Cohort.System, row.Cohort.Major)))
                {
                    double runtimeWeight = _gm.GameRuntimeMarketWeight(game, signed, form, cohort, month);
                    if (runtimeWeight <= 0) continue;
                    string variant = cohort.Hardware ?? cohort.System;
                    var target = _gm.GameOrderTarget(game, signed, form, variant);
                    string orderVariant = form == Platform.Console || target != null ? variant :
                        game.WizardPlan != null || cohort.Major > 0 ? cohort.System : null;
                    Offer(form, target, cohort.System, cohort.Major, cohort.Hardware, orderVariant, runtimeWeight);
                }
                // Public physical listings may be seen before the first compatible handset ships.
                foreach (var (form, target) in _gm.B02GameRoutes(game))
                {
                    if (target == null)
                    {
                        if (form == Platform.PC && !game.B02RequiresExplicitSystems && game.WizardPlan?.SystemIds is not { Length: > 0 })
                            Offer(form, null, null, 0, null, null);
                        continue;
                    }
                    string hardware = _gm.DmRetailTargetHardware(target);
                    Offer(form, target, target.SystemId, target.SystemMajor, hardware, hardware ?? target.SystemId);
                }
            }
        }

        foreach (var game in CompletedProjects)
            if (game.IsReleased && IsMarketEdition(game) && _gm.ListedMonth(game) is int listed)
                Add(game, game.Market, "0", null, listed);
        if (_gm.GetNodeOrNull<CompetitorAI>("CompetitorAI") is { } ai)
            foreach (var studio in ai.OperatingStudios)
            {
                if (_gm.CourtFrozen(studio.Name)) continue;
                foreach (var release in studio.Releases)
                {
                    if (release.MarketSales?.Account == null || release.MarketSales.AwaitingMarketOpen ||
                        release.ReleaseMonth > month || month - release.ReleaseMonth >= release.MarketSales.Lifetime) continue;
                    var seller = new StudioGameSeller(_gm, ai, studio, release);
                    var game = seller.Product();
                    Add(game, game.Market, _gm.GameRegionRivalOwner(studio.Name), seller, release.ReleaseMonth);
                }
            }
    }

    private IEnumerable<GameRegionOrder> DmRetailGameOrders(string productId, string region, bool generic)
    {
        var state = _gm.DynamicMarketMonth?.Retail;
        if (state == null || state.ClosedGames.Contains(productId) || !state.Intents.TryGetValue((region, productId), out var intents)) yield break;
        foreach (var rows in intents.Where(i => i.Offer.GenericGameRoute == generic && i.Remaining > 0)
            .GroupBy(i => i.Offer.Key))
        {
            var quote = rows.First().Offer;
            if (!Enum.TryParse<Platform>(quote.PlatformId, out var form)) continue;
            int units = _gm.DmRetailLimit(region, productId, int.MaxValue, quote.UnitMinor, offerKey: quote.Key);
            if (units == 0) continue;
            yield return new(region, form, units, quote.UnitMinor / 100d)
            {
                Variant = quote.GameVariant, B01System = form == Platform.Console ? null : quote.SystemId,
                B01SystemMajor = quote.SystemMajor, B01Hardware = quote.RequiredDeviceId, DmOfferKey = quote.Key
            };
        }
    }
}

public partial class GameManager
{
    internal long DmRetailLegacyGameUnits(string region, string platform, string system, string hardware, int major) =>
        DmRetailLegacyGameUnits(region, platform, system, hardware, major, system == BallySystemId ? true : null);

    private long DmRetailLegacyGameUnits(string region, string platform, string system, string hardware, int major, bool? ballyBasicReady)
    {
        var retail = DynamicMarketMonth?.Retail;
        var key = (region, platform, system ?? "", hardware ?? "", major, ballyBasicReady);
        if (retail != null && retail.LegacyDeviceUnits.TryGetValue(key, out long known)) return known;
        long units = DmCohortOpeningDeviceUnits(EconomicRegionCatalog.DefaultEconomy(region) ?? region,
            platform, key.Item3, key.Item4, major > 0 ? major : null, ballyBasicReady: ballyBasicReady);
        if (retail != null) retail.LegacyDeviceUnits.Add(key, units);
        return units;
    }

    internal string DmRetailTargetHardware(IndustryPlatformTarget target) => target.SystemId != null ? null :
        target.Own ? Hardware.Products.Find(product => product.Id == target.ProductId) is { } product ? RivalHardwareId(product) : null :
        RivalMarketModelId(target.Maker, target.ModelQuarter);
}
