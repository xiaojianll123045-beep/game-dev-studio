using System;
using System.Collections.Generic;
using System.Linq;

// Immutable annual census shared by opening, household budgets and legacy aggregate allocation.
internal static class EmpireRegionalEconomyData
{
    internal readonly record struct Census(long Population, long Internet, long Computers, double Potential,
        double LowIncome, double MiddleIncome, double HighIncome)
    {
        internal double IncomePerConsumer => Potential > 0 ? (LowIncome + MiddleIncome + HighIncome) / Potential : 0;
    }

    private const int FirstYear = 1960, LastYear = 2030;
    private static readonly Lazy<Dictionary<string, Census[]>> Series = new(Build);

    internal static Census Annual(string region, int year) => Series.Value[region][Math.Clamp(year, FirstYear, LastYear) - FirstYear];

    internal static double MarketShare(string region, int year) => EconomicRegionCatalog.IsEmerging(region)
        ? Annual(region, year).Potential / Annual("EM", year).Potential : 1;

    internal static double PopulationShare(string region, int year) => EconomicRegionCatalog.IsEmerging(region)
        ? (double)Annual(region, year).Population / Annual("EM", year).Population : 1;

    internal static double IncomeFactor(string region, int year) => EconomicRegionCatalog.IsEmerging(region)
        ? Annual(region, year).IncomePerConsumer / Annual("EM", year).IncomePerConsumer : 1;

    // Largest remainders have stable atlas-order ties. Decimal keeps even long-sized totals exact.
    internal static long[] SplitMarketUnits(long total, int year) => SplitUnits(total, year, false);
    internal static long[] SplitPopulationUnits(long total, int year) => SplitUnits(total, year, true);

    private static long[] SplitUnits(long total, int year, bool population)
    {
        var weights = EconomicRegionCatalog.EmergingIds.Select(id => (decimal)(population
            ? Annual(id, year).Population : Annual(id, year).Potential)).ToArray();
        decimal denominator = weights.Sum();
        var exact = weights.Select(w => total * (w / denominator)).ToArray();
        var whole = exact.Select(x => (long)decimal.Floor(x)).ToArray();
        foreach (int i in Enumerable.Range(0, whole.Length).OrderByDescending(i => exact[i] - whole[i]).Take(checked((int)(total - whole.Sum()))))
            whole[i]++;
        return whole;
    }

    private static Dictionary<string, Census[]> Build()
    {
        var result = new Dictionary<string, Census[]>(StringComparer.Ordinal);
        foreach (string region in EconomicRegionCatalog.ActiveIds.Append("EM"))
        {
            var members = EconomicRegionCatalog.Economies(region).OrderBy(e => e.Code, StringComparer.Ordinal).ToArray();
            if (members.Length == 0) throw new InvalidOperationException($"Missing annual census for {region}");
            var series = new Census[LastYear - FirstYear + 1];
            for (int year = FirstYear; year <= LastYear; year++)
            {
                long population = 0, internet = 0, computers = 0;
                double potential = 0, low = 0, middle = 0, high = 0;
                foreach (var member in members)
                {
                    var row = EconomyData.Get(member.Code, year);
                    population += row.Population;
                    internet += row.Internet;
                    computers += row.Computers;
                    double active = Math.Clamp((double)Math.Max(row.Computers, row.Internet), 0, row.Population);
                    double audience = active + .015 * (row.Population - active);
                    potential += audience;
                    low += audience * row.LowShare * row.Low;
                    middle += audience * row.MiddleShare * row.Middle;
                    high += audience * row.HighShare * row.High;
                }
                series[year - FirstYear] = new(population, internet, computers, potential, low, middle, high);
            }
            result.Add(region, series);
        }
        return result;
    }
}
