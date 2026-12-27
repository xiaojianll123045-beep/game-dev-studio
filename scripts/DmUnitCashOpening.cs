using System;
using System.Collections.Generic;
using System.Linq;

public static partial class DmUnitCash
{
    internal static long[] Partition(long cents, IReadOnlyList<decimal> weights)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cents);
        if (weights.Any(weight => weight < 0)) throw new ArgumentException("Negative country funding weight", nameof(weights));
        decimal total = weights.Sum();
        if (total == 0) return new long[weights.Count];

        var exact = weights.Select(weight => cents * (weight / total)).ToArray();
        var parts = exact.Select(value => (long)decimal.Floor(value)).ToArray();
        foreach (int index in Enumerable.Range(0, weights.Count).OrderByDescending(i => exact[i] - parts[i])
            .Take(checked((int)(cents - parts.Sum()))))
            parts[index]++;
        return parts;
    }

    // Allocate each purpose independently. The last cent belongs to a real slot in the same band.
    internal static long[] Partition(long cents, IReadOnlyList<long> weights)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cents);
        Int128 denominator = 0;
        foreach (long weight in weights)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(weight);
            denominator = checked(denominator + weight);
        }

        var parts = new long[weights.Count];
        if (denominator == 0) return parts;

        var remainders = new Int128[weights.Count];
        long assigned = 0;
        for (int i = 0; i < weights.Count; i++)
        {
            Int128 numerator = checked((Int128)cents * weights[i]);
            parts[i] = checked((long)(numerator / denominator));
            remainders[i] = numerator % denominator;
            assigned = checked(assigned + parts[i]);
        }
        foreach (int index in Enumerable.Range(0, weights.Count).OrderByDescending(i => remainders[i])
            .Take(checked((int)(cents - assigned))))
            parts[index]++;
        return parts;
    }
}
