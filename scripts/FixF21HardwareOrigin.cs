using System;
using System.Collections.Generic;
using System.Linq;

public sealed record FixF21HardwareOrigin(string Origin, int Units, string ClearedRegion = null)
{
    internal static bool ValidRegion(string region) => region == null || IndustryDistributionState.Regions.Contains(region);

    internal static bool ValidStock(IndustryHardwareProduct product) => product.StockOrigins == null ||
        product.StockOrigins.All(row => row != null && row.Units > 0 && ValidRegion(row.Origin) && ValidRegion(row.ClearedRegion)) &&
        product.StockOrigins.Sum(row => (long)row.Units) == product.Inventory;

    internal static IEnumerable<FixF21HardwareOrigin> Take(IndustryHardwareProduct product, int count, string legacyOrigin)
    {
        if (product.StockOrigins == null) {
            yield return new(legacyOrigin, count);
            yield break;
        }
        foreach (var lot in product.StockOrigins) {
            if (count == 0) yield break;
            int units = Math.Min(count, lot.Units);
            yield return lot with { Origin = lot.Origin ?? legacyOrigin, Units = units };
            count -= units;
        }
    }

    internal static void Remove(IndustryHardwareProduct product, int count)
    {
        var lots = product.StockOrigins;
        if (lots == null) return;
        int consumed = 0;
        while (count > 0) {
            var lot = lots[consumed];
            if (count < lot.Units) {
                lots[consumed] = lot with { Units = lot.Units - count };
                break;
            }
            consumed++;
            count -= lot.Units;
        }
        lots.RemoveRange(0, consumed);
    }
}
