using System;

// Month indices and elapsed days start at zero. Business day IDs start at one.
// Before an old slot's calendar change, its ledger used exactly 30 days per month.
internal readonly record struct StudioCalendar(int FirstMonth, int ElapsedAtStart)
{
    internal const int StartYear = 2025;
    private const int CycleMonths = 4800, CycleDays = 146097;
    private static readonly DateOnly Origin = new(StartYear, 1, 1);

    internal static int MonthLength(int month) => DateTime.DaysInMonth(StartYear + month % CycleMonths / 12, month % 12 + 1);
    private static long GregorianStart(int month) => (long)(month / CycleMonths) * CycleDays +
        Origin.AddMonths(month % CycleMonths).DayNumber - Origin.DayNumber;

    internal int Start(int month) => checked((int)(month < FirstMonth ? (long)month * 30 :
        ElapsedAtStart + GregorianStart(month) - GregorianStart(FirstMonth)));

    internal int MonthOf(int businessDay)
    {
        int elapsed = Math.Max(0, businessDay - 1);
        if (elapsed < ElapsedAtStart && FirstMonth > 0) return Math.Min(FirstMonth - 1, elapsed / 30);
        long days = Math.Max(0, GregorianStart(FirstMonth) + elapsed - ElapsedAtStart);
        var date = Origin.AddDays((int)(days % CycleDays));
        return checked((int)(days / CycleDays * CycleMonths + (date.Year - StartYear) * 12 + date.Month - 1));
    }

    internal const int MinutesPerDay = 24 * 60;
    internal static int MinuteOfMonth(int month, float progress)
    {
        int length = MonthLength(month) * MinutesPerDay;
        return Math.Clamp((int)MathF.BitIncrement(progress * length), 0, length - 1);
    }
    internal static int DayIndex(int month, float progress) => MinuteOfMonth(month, progress) / MinutesPerDay;
    internal static float FromLegacyProgress(int month, float progress)
    {
        float position = Math.Clamp(progress, 0, MathF.BitDecrement(1f)) * 30f;
        int index = (int)position, length = MonthLength(month);
        // Legacy February 29/30 can map to the same final date. Preserve the time of day.
        return Math.Clamp((Math.Min(index, length - 1) + (position - index)) / length, 0, MathF.BitDecrement(1f));
    }
}
