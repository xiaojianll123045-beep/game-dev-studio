using System;
using System.Collections.Generic;
using System.Linq;
using WorldEconomy;

// One row per published region. Keep player-facing observations, never the vouchers,
// forecast inputs, random stream, or the next simulation state.
internal sealed record PublishedFinanceRegion(Area Area, decimal PublishedLeadingIndex, decimal? RealOutput,
    decimal? Growth, decimal? Inflation, decimal Debt, long? GamesSold, decimal? ChipLeadMonths,
    decimal? ElectricityPrice, decimal? Vacancy, decimal? ImportedChips, Area[] ImportOrigins,
    long? FabCapacity = null, decimal? FabUtilization = null, long? FabMade = null)
{
    internal static PublishedFinanceRegion From(RegionalClose region)
    {
        var chips = region.Trade.Where(t => t.Product == Product.Chips).ToArray();
        return new(region.Next.Area, region.PublishedLeadingIndex, region.Next.RealOutput, region.Growth,
            region.Inflation, region.Next.Debt, region.Markets.FirstOrDefault(m => m.Next.Product == Product.Games)?.Sold,
            region.Markets.FirstOrDefault(m => m.Next.Product == Product.Chips)?.ObservedLeadMonths,
            region.Factors.FirstOrDefault(f => f.Factor == Factor.ElectricityKwh)?.UnitPrice, region.Vacancy,
            chips.Length == 0 ? null : chips.Sum(t => (decimal)t.Cleared),
            region.Trade.Where(t => t.Cleared > 0).Select(t => t.Origin).Distinct().Order().ToArray(),
            region.Fab?.Capacity, region.Fab?.Utilization, region.Fab?.Made);
    }
}

internal sealed record PublishedFinancePeriod(int Month, PublishedFinanceRegion[] Regions)
{
    // The current report lives in Published. Only earlier observations need extra save space.
    private const int WindowMonths = 12;

    internal static PublishedFinancePeriod From(MonthClose close) =>
        new(close.Next.Closed, close.Regions.Select(PublishedFinanceRegion.From).ToArray());

    internal static void RetainPrevious(EconomyCampaignBook book, MonthClose next)
    {
        var previous = book.Published;
        if (previous != null && previous.Next.OriginYear != next.Next.OriginYear) book.PreviousReports.Clear();
        else if (previous != null && previous.Next.Closed < next.Next.Closed && previous.Next.Closed > next.Next.Closed - WindowMonths)
            book.PreviousReports.Add(From(previous));
        Trim(book, next.Next.Closed);
    }

    internal static void Trim(EconomyCampaignBook book, int latest)
    {
        book.PreviousReports ??= [];
        var seen = new HashSet<int>();
        book.PreviousReports.RemoveAll(report => report == null || report.Month < 1 || report.Month >= latest ||
            report.Month <= latest - WindowMonths || report.Regions == null ||
            report.Regions.Any(r => r == null ||
                !Enum.IsDefined(r.Area) || r.ImportOrigins == null) ||
            !GameManager.KnownEconomyAreaSet(report.Regions.Select(r => r.Area)) || report.Regions.Select(r => r.Area).Distinct().Count() != report.Regions.Length || !seen.Add(report.Month));
    }
}
