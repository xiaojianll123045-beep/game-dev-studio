#if DEBUG
using System;
using System.Text.Json;

public partial class JointCareer
{
    internal static void CheckVentureDemand()
    {
        const int month = 7;
        var home = new EmpireRegionMarket
        {
            Books = [new() { Month = month, Sales = [60, 3, 2] }],
            StockoutBuyers = [40, 800, 900],
            RetryingBuyers = [10, 0, 0],
            Orders = [10_000, 20_000, 30_000]
        };
        var other = new EmpireRegionMarket
        {
            Books = [new() { Month = month, Sales = [25, 0, 0] }],
            StockoutBuyers = [5, 0, 0],
            RetryingBuyers = [10, 0, 0]
        };
        var close = GameManager.CaptureVentureHardwareDemand(month, [home, other]);
        Check(Math.Abs(close.HardwareGap - 30d / 130) < 1e-12, "venture gap must use regional Home deliveries and stockouts net of retries");
        home.Books.Add(new() { Month = month + 1 });
        home.StockoutBuyers[0] = 9_000;
        home.RetryingBuyers[0] = 0;
        Check(GameManager.CaptureVentureHardwareDemand(month, [home]).HardwareGap == 0, "venture gap combined a historical book with live counters");
        home.StockoutBuyers[0] = 0;
        Check(GameManager.CaptureVentureHardwareDemand(month + 1, [home]).HardwareGap == 0, "potential demand alone created a venture gap");
        var saved = JsonSerializer.Deserialize<VentureDemandClose>(JsonSerializer.Serialize(close));
        var line = new GameTradeLine(default, "home", GameTradeRoute.DirectPhysical, null, null, 0, 0,
            60, 0, 0, 0, 40, 1, 60, 0, 0, 0, 60) { ConsumerPaymentShortfall = 900 };
        var receipt = new GameSalesReceipt(month, 0, 1, 1, 1, 0, 1, 1, 1, 1, 60, 60, 60, null, 0)
            { Trade = new([line, line with { Paid = 0 }, line with { Route = GameTradeRoute.DirectDigital }], [], 0, 0) };
        var title = new StudioTitleSales { Account = new() { Receipts = [receipt] } };
        double gap = GameManager.CaptureVentureGameDemand(month, [title]);
        var both = JsonSerializer.Deserialize<VentureDemandClose>(JsonSerializer.Serialize(close with { GameGap = gap }));
        Check(GameManager.ClosedVentureDemand(both, month, 0, month) == .4 && both.HardwareGap == close.HardwareGap,
            "game gap must isolate paid physical stockouts and survive reload");
        title.Account.Receipts[0] = receipt with { Trade = new([line with { Stockout = 0 }], [], 0, 0) };
        Check(GameManager.CaptureVentureGameDemand(month, [title]) == 0, "failed payments created a game gap");
        Check(GameManager.ClosedVentureDemand(saved, month, 1, month) == close.HardwareGap, "closed venture gap did not survive reload");
        Check(GameManager.ClosedVentureDemand(saved, month - 1, 1, month) == 0 &&
            GameManager.ClosedVentureDemand(saved, month, 1, month - 1) == 0 &&
            GameManager.ClosedVentureDemand(null, month, 1, month) == 0 &&
            GameManager.ClosedVentureDemand(saved, month, 0, month) == 0 &&
            GameManager.ClosedVentureDemand(saved, month, 2, month) == 0, "unverified venture demand should be zero");
    }
}
#endif
