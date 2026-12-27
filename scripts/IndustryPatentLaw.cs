using System;

public readonly record struct PatentRevenueWindow(double Total, double Enjoinable)
{
    internal bool Valid => double.IsFinite(Total) && double.IsFinite(Enjoinable) && Enjoinable >= 0 && Enjoinable <= Total;
    internal double Exposure => IndustryPatentLaw.Exposure(Total, Enjoinable);
    internal double CoveredReceipts => Total > 0 ? Math.Clamp(Enjoinable, 0, Total) : 0;
    internal PatentRevenueWindow AtMarketEstimate(double factor) => new(Total * factor, CoveredReceipts * factor);
}

internal static class IndustryPatentLaw
{
    internal const int InjunctionStaff = 100;

    internal static bool PhysicalTitle(Platform platform, bool physicalCarrier) =>
        physicalCarrier && (platform is Platform.All or Platform.Console);

    internal static double Exposure(double total, double enjoinable) =>
        total > 0 && double.IsFinite(total) && double.IsFinite(enjoinable)
            ? Math.Clamp(enjoinable, 0, total) / total : 0;

    // The defending portfolio can threaten the plaintiff's exposed business.
    internal static double CounterLethality(double plaintiffExposure, double defendantPatents) =>
        plaintiffExposure * defendantPatents;

    internal static bool MutualDeterrence(double exposure, double patents, EmpireOpponent target, double threshold) =>
        CounterLethality(exposure, target.Patents) >= threshold && CounterLethality(target.Exposure, patents) >= threshold;

    internal static double InjunctionBond(EmpireOpponent target, double share) =>
        target.EnjoinableRevenue > 0 ? target.WindowRevenue * share : 0;
}
