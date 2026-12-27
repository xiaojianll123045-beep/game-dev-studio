using System;
using System.Text.Json;

// Month indices and elapsed days start at zero. Business day IDs start at one.
// Before an old slot's calendar change, its ledger used exactly 30 days per month.
internal enum StudioScenarioKind { Industry, Legacy }

internal readonly record struct StudioCalendar(int FirstMonth, int ElapsedAtStart, int? Epoch, StudioScenarioKind Kind)
{
    internal const int NewStartYear = 1980, LegacyStartYear = 2025;
    // Three-argument callers predate the explicit scenario kind.
    internal StudioCalendar(int firstMonth, int elapsedAtStart, int? epoch = null)
        : this(firstMonth, elapsedAtStart, epoch, epoch == LegacyStartYear ? StudioScenarioKind.Legacy : StudioScenarioKind.Industry) { }
    internal bool IsIndustry => Kind == StudioScenarioKind.Industry;
    internal int HistoryMonth(int month) => month + (StartYear - NewStartYear) * 12;
    internal int StartYear => Epoch ?? NewStartYear;
    internal int YearAt(int month) => StartYear + (int)Math.Floor(month / 12d);
    private const int CycleMonths = 4800, CycleDays = 146097;
    // Anchor arithmetic in an equivalent Gregorian cycle, including epochs near DateOnly.MaxValue.
    private DateOnly Origin => new(1 + (StartYear - 1) % 400, 1, 1);

    internal int MonthLength(int month) => DateTime.DaysInMonth(Origin.Year + month % CycleMonths / 12, month % 12 + 1);
    private long GregorianStart(int month) => (long)(month / CycleMonths) * CycleDays +
        Origin.AddMonths(month % CycleMonths).DayNumber - Origin.DayNumber;

    internal int Start(int month) => checked((int)(month < FirstMonth ? (long)month * 30 :
        ElapsedAtStart + GregorianStart(month) - GregorianStart(FirstMonth)));

    internal int MonthOf(int businessDay)
    {
        int elapsed = Math.Max(0, businessDay - 1);
        if (elapsed < ElapsedAtStart && FirstMonth > 0) return Math.Min(FirstMonth - 1, elapsed / 30);
        long days = Math.Max(0, GregorianStart(FirstMonth) + elapsed - ElapsedAtStart);
        var date = Origin.AddDays((int)(days % CycleDays));
        return checked((int)(days / CycleDays * CycleMonths + (date.Year - Origin.Year) * 12 + date.Month - 1));
    }

    internal DateOnly? DateOf(int businessDay)
    {
        if (businessDay < 1) return null;
        int month = MonthOf(businessDay), year = YearAt(month);
        if (year > 9999) return null;
        int day = Math.Clamp(businessDay - Start(month), 1, MonthLength(month));
        return new DateOnly(year, month % 12 + 1, day);
    }

    internal const int MinutesPerDay = 24 * 60;
    internal int MinuteOfMonth(int month, float progress)
    {
        int length = MonthLength(month) * MinutesPerDay;
        return Math.Clamp((int)MathF.BitIncrement(progress * length), 0, length - 1);
    }
    internal int DayIndex(int month, float progress) => MinuteOfMonth(month, progress) / MinutesPerDay;
    internal float FromLegacyProgress(int month, float progress)
    {
        float position = Math.Clamp(progress, 0, MathF.BitDecrement(1f)) * 30f;
        int index = (int)position, length = MonthLength(month);
        // Legacy February 29/30 can map to the same final date. Preserve the time of day.
        return Math.Clamp((Math.Min(index, length - 1) + (position - index)) / length, 0, MathF.BitDecrement(1f));
    }
}

// Slot previews and the live loader must interpret the same month fraction and business-day anchor.
internal readonly record struct SavedStudioClock(StudioCalendar Calendar, int Month, float Progress, int SettledDays)
{
    internal static SavedStudioClock Read(JsonElement root)
    {
        var header = root.TryGetProperty("meta", out var meta) ? meta : root;
        int year = StudioCalendar.LegacyStartYear;
        bool hasEpoch = header.TryGetProperty("CampaignStartYear", out var epoch);
        if (hasEpoch && (epoch.ValueKind != JsonValueKind.Number || !epoch.TryGetInt32(out year) || year is < 1 or > 9999))
            throw new JsonException("Invalid campaign start year");
        StudioScenarioKind kind;
        if (header.TryGetProperty("CampaignKind", out var tag)) {
            if (!hasEpoch || tag.ValueKind != JsonValueKind.String) throw new JsonException("Invalid CampaignKind or missing CampaignStartYear");
            kind = tag.GetString() switch {
                "industry" => StudioScenarioKind.Industry,
                "legacy" when year == StudioCalendar.LegacyStartYear => StudioScenarioKind.Legacy,
                _ => throw new JsonException("Invalid CampaignKind for this epoch")
            };
            if (root.TryGetProperty("industryCampaign", out _) != (kind == StudioScenarioKind.Industry))
                throw new JsonException("CampaignKind disagrees with industryCampaign payload");
        } else {
            kind = year switch {
                StudioCalendar.NewStartYear => StudioScenarioKind.Industry,
                StudioCalendar.LegacyStartYear => StudioScenarioKind.Legacy,
                _ => throw new JsonException("Custom campaign epoch requires CampaignKind")
            };
        }

        int month = header.GetProperty("Month").GetInt32();
        float progress = header.TryGetProperty("MonthProgress", out var fraction) ? fraction.GetSingle() : 0;
        if (month < 0 || !float.IsFinite(progress)) throw new JsonException("Invalid campaign date");
        progress = Math.Clamp(progress, 0, MathF.BitDecrement(1f));
        bool hasBusiness = root.TryGetProperty("business", out var business);
        long settled = hasBusiness ? business.GetProperty("throughDay").GetInt32() : (long)month * 30 + (int)(progress * 30);
        if (settled is < 0 or >= int.MaxValue) throw new JsonException("Invalid business day");
        var calendar = new StudioCalendar(0, 0, year, kind);
        if (hasBusiness && business.TryGetProperty("calendarMonth", out var first))
        {
            calendar = new(first.GetInt32(), business.GetProperty("calendarStart").GetInt32(), year, kind);
            if (calendar.FirstMonth < 0 || calendar.ElapsedAtStart > settled) throw new JsonException("Invalid calendar anchor");
        }
        else
        {
            progress = calendar.FromLegacyProgress(month, progress);
            calendar = new(month, (int)settled - calendar.DayIndex(month, progress), year, kind);
        }
        return new(calendar, month, progress, (int)settled);
    }
}
