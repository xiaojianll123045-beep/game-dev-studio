using System;
using System.Collections.Generic;
using System.Linq;

public static partial class DmCohortService
{
    private static IEnumerable<(long Available, long Pending, long DeferredRefund, long Count)> SavingsBalances(DmCohortGroup group) =>
        group.SavingsBuckets == null
            ? group.Layers.Select(layer => (layer.HardwareSavingsMinor, layer.HardwareSavingsPendingMinor,
                layer.HardwareSavingsDeferredRefundMinor, layer.Count))
            : group.SavingsBuckets.SelectMany(bucket => bucket.Cells)
                .Select(cell => (cell.SavingsMinor, cell.PendingMinor, cell.DeferredRefundMinor, cell.Runs.Sum(run => run.Count)));

    public static long SavingsTotal(DmCohortGroup group)
    {
        Int128 sum = 0;
        foreach (var (available, pending, deferred, count) in SavingsBalances(group))
            sum = checked(sum + ((Int128)available + pending + deferred) * count);
        return checked((long)sum);
    }

    // Pure savings floor. Payment also checks the same household's ordinary money, policy, and rights.
    public static long SavingsAtLeast(DmCohortGroup group, long priceMinor)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(priceMinor);
        return SavingsBalances(group).Where(row => row.Available >= priceMinor).Sum(row => row.Count);
    }

    public static IEnumerable<DmSavingsBand> SavingsBands(DmCohortGroup group, long widthMinor)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(widthMinor);
        foreach (var band in SavingsBalances(group).GroupBy(row => row.Available / widthMinor * widthMinor).OrderBy(band => band.Key))
        {
            long count = 0;
            Int128 sum = 0;
            foreach (var row in band)
            {
                count = checked(count + row.Count);
                sum = checked(sum + (Int128)row.Available * row.Count);
            }
            Int128 upper = Int128.Min((Int128)band.Key + widthMinor, (Int128)long.MaxValue + 1);
            yield return new(band.Key, upper, count, sum);
        }
    }

    // Evidence limited to a band total gives a count interval, never a payable cohort.
    public static (long Min, long Max) SavingsBuyerBounds(DmSavingsBand band, long priceMinor)
    {
        ArgumentNullException.ThrowIfNull(band);
        ArgumentOutOfRangeException.ThrowIfNegative(priceMinor);
        Int128 lower = band.LowerMinor, upper = band.UpperExclusiveMinor, count = band.Households, sum = band.SavingsMinor;
        if (lower < 0 || upper <= lower || upper > (Int128)long.MaxValue + 1 || count < 0 ||
            sum < count * lower || sum > count * (upper - 1))
            throw new ArgumentException("Invalid aggregate savings band", nameof(band));
        if (count == 0 || priceMinor >= upper) return (0, 0);
        if (priceMinor <= lower) return (band.Households, band.Households);
        Int128 p = priceMinor;
        Int128 deficit = sum - count * (p - 1);
        Int128 denominator = upper - p;
        Int128 min = deficit <= 0 ? 0 : (deficit - 1) / denominator + 1;
        Int128 max = Int128.Min(count, (sum - count * lower) / (p - lower));
        return (checked((long)min), checked((long)max));
    }
}
