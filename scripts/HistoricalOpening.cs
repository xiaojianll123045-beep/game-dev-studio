/// <summary>January opening cutoff, never a simulation eligibility check.</summary>
internal static class HistoricalOpening
{
    internal static bool Contains(int startYear, int? historicalYear, int? historicalMonth = null) =>
        historicalYear is int year && (year < startYear || year == startYear && historicalMonth == 1);
}
