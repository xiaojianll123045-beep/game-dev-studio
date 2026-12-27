using System;

public readonly record struct DmCountryUnitPartition(long UnitSize, long FullUnits, long Remainder)
{
    public long UnitCount => checked(FullUnits + (Remainder == 0 ? 0 : 1));
}

public sealed record DmCountryUnitTier(int Month, long? NominalSize, long? EffectiveSize,
    long? CandidateSize, int CandidateMonths);

public static partial class DmCountryUnits
{
    public static long NominalSize(long count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        long size = 100;
        // Divide the population before comparing so the largest Int64 tier cannot overflow.
        while (count / size >= 100) size *= 10;
        return size;
    }

    public static DmCountryUnitPartition Partition(long count, long unitSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(unitSize);
        return new(unitSize, count / unitSize, count % unitSize);
    }

    public static DmCountryUnitTier AdvanceTier(DmCountryUnitTier previous, int month, long? count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(month);
        long? nominal = count is long known ? NominalSize(known) : null;
        if (previous != null && month <= previous.Month)
        {
            if (month == previous.Month && nominal == previous.NominalSize) return previous;
            throw new InvalidOperationException("Conflicting country unit month");
        }

        long? effective = previous?.EffectiveSize;
        if (nominal == null || effective == null || nominal == effective)
            return new(month, nominal, effective ?? nominal, null, 0);
        if (previous.CandidateSize == nominal && previous.Month == month - 1)
            return new(month, nominal, nominal, null, 0);
        return new(month, nominal, effective, nominal, 1);
    }

    private static bool IsTierSize(long size)
    {
        if (size < 100 || size > long.MaxValue / 10) return false;
        while (size % 10 == 0) size /= 10;
        return size == 1;
    }
}
