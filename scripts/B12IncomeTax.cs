using System;
using System.Collections.Generic;
using System.Linq;

public sealed record B12TaxBand(decimal Taxable, decimal Rate);

internal static class B12IncomeTax
{
    internal static decimal B12TaxableBase(decimal profit, decimal losses, decimal lossShare)
    {
        decimal positive = Math.Max(0, profit);
        return positive - Math.Min(losses, positive * lossShare);
    }

    // The legacy ledger retained an assessment but no monthly taxable bases. Preserve that assessment.
    internal static List<B12TaxBand> B12OpeningBands(decimal taxable, decimal assessed) =>
        taxable > 0 ? [new(taxable, assessed / taxable)] : [];

    internal static decimal B12Assess(List<B12TaxBand> bands, decimal taxable, decimal rate)
    {
        decimal change = taxable - bands.Sum(b => b.Taxable);
        if (change > 0) {
            if (bands.Count > 0 && bands[^1].Rate == rate)
                bands[^1] = bands[^1] with { Taxable = bands[^1].Taxable + change };
            else bands.Add(new(change, rate));
        }
        // An in-year loss first offsets the latest taxable profits, reversing tax at those profits' rates.
        for (int i = bands.Count - 1; change < 0 && i >= 0; i--) {
            var band = bands[i];
            decimal reversal = Math.Min(-change, band.Taxable);
            change += reversal;
            if (reversal == band.Taxable) bands.RemoveAt(i);
            else bands[i] = band with { Taxable = band.Taxable - reversal };
        }
        return decimal.Round(bands.Sum(b => b.Taxable * b.Rate), 2);
    }
}
