#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class GameDevManager
{
    // Only the physical availability changes. The sales quote and debit are production methods.
    internal void AuditStock(int supply)
    {
        int month = _gm.GameMonth;
        var game = new GameProject { DesktopId = "audit-stock", Name = "Audit", Platform = Platform.PC,
            IsReleased = true, OriginalReleaseMonth = month, SuggestedPrice = 22, FinalScore = 74,
            Genre = GameInitialUnlocks.StartGenres.First(), Theme = GameInitialUnlocks.StartThemes.First(),
            Market = new() { UnitValue = 22, BaseReferencePrice = 40, ReferencePrice = 40 } };
        var stock = new GameTradeInventory { Mix = GameTradeMix.PhysicalOnly, AutoReorder = false, GenericPcMedium = IndustryMedium.Disk };
        var sku = _gm.TradeSkuFor(stock, Platform.PC, null, month);
        game.Market.TradeInventory = stock; stock.MoveStock(sku, supply);
        var terms = new GameReleasePriceTerms(PriceModel.BuyToPlay, 22, 22, 22, 0, 0, 0, 0);
        var row = new GameRegionOrder(_gm.HomeRegion, Platform.PC, 80, terms.SalePrice);
        var close = QuoteGameTradeWithDenials(game, game.Market, [row], null, null, 80, 0, 0, terms, month, null, null).Close;
        int units = close.Lines.Sum(l => l.Paid);
        var receipt = new GameSalesReceipt(month, 0, 1, 1, 1, 0, 1, 1, 1, 1, units, units * 22, (float)close.Net, null, 0) { Trade = close };
        long before = _gm.HouseholdAvailableCents(_gm.HomeRegion, month, HouseholdUse.Games);
        EcoChargeGame(_gm, game, receipt);
        long debit = before - _gm.HouseholdAvailableCents(_gm.HomeRegion, month, HouseholdUse.Games);
        if (debit <= 0 || units > supply) throw new Exception("Supply checkout failed");
        GD.Print($"AUDIT STOCK {supply} paid={units} debit={debit}");
    }

    internal void AuditNextOpening()
    {
        int month = _gm.GameMonth + 1; string region = _gm.HomeRegion;
        var (households, opportunities, mobile, cohorts) = ConsumerGameCensus(region, month);
        var market = ConsumerChoice.OpenRegion(region, _gm.CalendarYearAt(month), households, opportunities,
            _gm.RegionalNominalPurchasingPower(region), mobile, null);
        double initial = market.Opening.Sum();
        _gm.ApplyConsumerDemand(region, month, market);
        double funded = market.Opening.Sum(), money = market.Opening.Zip(market.Funds, (x,y) => x*y).Sum();
        GD.Print(FormattableString.Invariant($"AUDIT OPEN {region} cohorts={cohorts.Length} base={initial:R} pull={_gm.ClosedConsumerDemand(region, month-1).SupplyPull:R} funded={funded:R} money={money:R}"));
    }
}
#endif
