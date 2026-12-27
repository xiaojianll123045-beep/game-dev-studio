using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record VentureDemandClose(int Month, double HardwareGap,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double GameGap = 0);

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VentureDemandClose LastVentureDemand { get; set; }
}

public partial class GameManager
{
    private double ReadVentureDemand(int sector, int month) => HasIndustryCampaign
        ? ClosedVentureDemand(Industry.LastVentureDemand, Kernel.Month, sector, month) : 0;

    internal static double ClosedVentureDemand(VentureDemandClose close, int closedThrough, int sector, int month)
    {
        if (month < 0 || month > closedThrough || close?.Month != month) return 0;
        double gap = sector switch { VentureGames => close.GameGap, VentureHardware => close.HardwareGap, _ => 0 };
        return double.IsFinite(gap) ? Math.Clamp(gap, 0, 1) : 0;
    }

    private void CloseVentureDemand()
    {
        var hardware = CaptureVentureHardwareDemand(GameMonth, Empire.Markets.Values);
        var titles = _competitor?.OperatingStudios.SelectMany(s => s.Releases).Select(g => g.MarketSales);
        var potential = CloseConsumerDemand();
        Industry.LastVentureDemand = hardware with
        {
            HardwareGap = Math.Max(hardware.HardwareGap, potential.Hardware),
            GameGap = Math.Max(CaptureVentureGameDemand(GameMonth, titles ?? []), potential.Games)
        };
    }

    internal static double CaptureVentureGameDemand(int month, IEnumerable<StudioTitleSales> titles)
    {
        double paid = 0, shortage = 0;
        foreach (var title in titles)
        {
            if (title is not { FreeToPlay: false, Account.Receipts: { Count: > 0 } receipts } ||
                receipts[^1].Month != month || receipts[^1].Trade?.Lines is not {} lines) continue;
            foreach (var line in lines)
            {
                // Only direct physical checkout separates stockouts from wallet failures.
                // Require actual sales on the same line, never orders or waiting totals.
                if (line is not { Route: GameTradeRoute.DirectPhysical, Paid: > 0, Price: > 0, Preorders: 0 }) continue;
                paid += line.Paid;
                shortage += Math.Max(0, line.Stockout);
            }
        }
        return paid > 0 ? shortage / (paid + shortage) : 0;
    }

    internal static VentureDemandClose CaptureVentureHardwareDemand(int month, IEnumerable<EmpireRegionMarket> markets)
    {
        int form = DistributionForm(IndustryDevice.Home);
        double freshShortage = 0, observedDemand = 0;
        foreach (var area in markets)
        {
            // The live stockout and retry counters belong only to the last book.
            if (area?.Books is not { Count: > 0 } books || books[^1].Month != month) continue;
            int delivered = books[^1].Sales[form];
            int stockout = area.StockoutBuyers[form];
            int retries = area.RetryingBuyers[form];
            // Buyer-level retry attribution is unavailable. Bound the fresh shortage
            // from below by assigning all possible retries to the shortage first.
            freshShortage += Math.Max(0, stockout - retries);
            observedDemand += delivered + (double)stockout;
        }
        return new(month, observedDemand > 0 ? freshShortage / observedDemand : 0);
    }
}
