#if DEBUG
using System.Linq;

internal static class EcoHistoricalHardwareTrace
{
    internal static object Snapshot(GameManager game, IndustryCampaignData world, int month)
    {
        if (Godot.OS.GetEnvironment("GDT_QA_ECO_HISTORICAL_HARDWARE_TRACE") != "1") return null;
        return world.Empire.Markets.OrderBy(pair => pair.Key, System.StringComparer.Ordinal).Select(pair =>
        {
            var (region, ledger) = pair;
            var historical = game.ObserveHistoricalHardware(region, month);
            var book = ledger.Books.LastOrDefault(row => row.Month == month);
            return new
            {
                region,
                forms = Enumerable.Range(0, 3).Select(form => new
                {
                    form,
                    ages = historical.Where(row => row.Form == form).Select(row => new
                    {
                        row.OpeningAge, row.Opening, row.PriorActive, row.Active,
                        naturalExits = System.Math.Max(0, row.PriorActive - row.Active),
                        eligible = row.OpeningAge + month >= MarketDeviceLife.Lifetime(HistoricalHardwareCohort.DeviceForm(form))
                            ? row.Active : 0
                    }).ToArray(),
                    simulatedInstalled = ledger.Installed[form],
                    simulatedEligible = ledger.Eligible[form],
                    firstPurchaseEstimate = ledger.FirstOrders(form),
                    simulatedReplacementEstimate = ledger.ReplacementDemand[form],
                    historicalReplacementEstimate = ledger.HistoricalOrders(form),
                    returnedBuyers = ledger.RetryingBuyers[form],
                    stockoutBuyers = ledger.StockoutBuyers[form],
                    retailSales = book?.Sales[form],
                    simulatedReplacementSales = book?.Replacements[form],
                    historicalReplacementSales = book?.HistoricalReplacements?[form],
                    disconnected = book?.Disconnected[form],
                    crossRetired = book?.CrossRetirements[form]
                }).ToArray()
            };
        }).ToArray();
    }
}
#endif
