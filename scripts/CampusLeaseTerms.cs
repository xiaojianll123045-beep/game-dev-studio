using System;

internal sealed record CampusRental(int Level,int Room,int Starts,int Ends,double Rent,double Area)
{
    public int Years {get;init;}
    internal bool Active => Ends>0;
}

internal static class CampusLeaseTerms
{
    internal static int MeanWait(double vacancy,double threshold,int highVacancyMonths) =>
        Math.Max(1,(int)Math.Ceiling(highVacancyMonths*Math.Clamp(vacancy/threshold,0,1)));
    internal static int WaitRange(int mean) => checked(mean*2-1);
    internal const int LegacyRemainingYears = 3;

    internal static CampusRental FromLegacy(int level, int month, int hostEnds, double rent, double area)
    {
        int end = checked(month + 12 * LegacyRemainingYears);
        if (hostEnds > 0) end = Math.Min(end, hostEnds);
        // An already-due head lease will be released on the next close.
        int start = Math.Min(month, end - 1);
        return new(level, 0, start, end, rent, area) { Years = LegacyRemainingYears };
    }

    internal static bool CanReturnLegacy(int opened,int month) => month>opened && (month-opened)%12==0;
}
