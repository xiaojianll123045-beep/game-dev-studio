#if ATLAS_METRICS_PROBE
using System;

internal static class AtlasMetricsAdoptionProbe
{
    private sealed record PublicStock(decimal? Household, decimal? Institution, long? Population,
        bool IsSettled = true, bool SameResidentFrame = true, bool CanPublish = true);

    private static (long HouseholdPeople, long InstitutionOnlyPeople)? Estimate(PublicStock stock)
    {
        if (!stock.IsSettled || !stock.SameResidentFrame || !stock.CanPublish ||
            stock.Household is not decimal household || household < 0 ||
            stock.Institution is not decimal institution || institution < 0 ||
            stock.Population is not long population || population <= 0)
            return null;

        // Mirrors the annual convention for integer stock. Decimal inputs also exercise
        // the retained fractional stock used in the live regional ledger.
        long home = (long)Math.Min(population, decimal.Floor(household * 1.55m));
        long work = (long)Math.Min(population - home, decimal.Floor(institution * (1.7m - (decimal)home / population)));
        return (home, work);
    }

    private static void Check(PublicStock stock, (long, long)? expected, string label)
    {
        var actual = Estimate(stock);
        if (actual != expected)
            throw new InvalidOperationException($"{label}: expected {expected}, got {actual}");
    }

    private static void Main()
    {
        var opening = new PublicStock(200, 100, 1000);
        Check(opening, (310, 139), "Opening parity on synthetic annual inputs");
        // A nonlinear regional proxy cannot be presented as an economy-level weighted result.
        Check(new(200, 0, 500), (310, 0), "Economy A case");
        Check(new(0, 100, 500), (0, 170), "Economy B case");
        // The economy estimates sum to 480, while applying the regional model to combined inputs yields 449.

        // Same region and month. Household stock: 197 retained opening + 10 delivered from carry +
        // 5 new household retail. Institution: 100 opening + 20 delivered from carry + 7 new workstations.
        var january = new PublicStock(197 + 10 + 5, 100 + 20 + 7, 1000);
        Check(january, (328, 174), "January disjoint stocks");
        Check(january with { Institution = 127 + 20 }, (328, 201), "A duplicated carry receipt would add 27 estimated people");
        Check(january with { Household = 212.9m, Institution = 127.6m }, (329, 174), "Retained fractional devices");
        Check(new(630, 100, 1000), (976, 24), "Institution share allocated to residents remaining after home use");
        Check(new(1000, 1000, 1000), (1000, 0), "Resident population cap");
        Check(new(0, 0, 1000), (0, 0), "Known zero");
        Check(january with { Institution = null }, null, "Unclassified or missing institution stock");
        Check(january with { Household = null }, null, "Missing household ledger");
        Check(january with { Population = null }, null, "Missing resident denominator");
        Check(january with { Population = 0 }, null, "Zero denominator");
        Check(january with { Household = -1 }, null, "Invalid stock");
        Check(january with { SameResidentFrame = false }, null, "Unresolved device location versus habitual residence");
        Check(january with { CanPublish = false }, null, "Nonpublic inputs");
        Check(january with { IsSettled = false }, null, "Open or future month");
    }
}
#endif
