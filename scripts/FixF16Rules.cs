using System;

internal static class FixF16Rules
{
    internal static double PermanentLicensePrice(double cataloguePrice, double floor, int baseTerm, int longestTerm) =>
        Math.Ceiling(Math.Max(floor, cataloguePrice * longestTerm / baseTerm));
    internal static double PatentInvalidityChance(double validity, double scale) => Math.Clamp((1 - validity) * scale, 0, 1);

    internal static int ProjectMonths(double work, double workPerMonth) => Math.Max(1, (int)Math.Ceiling(work / workPerMonth));

    internal static double CreditWork(double delivered, double available, double total) => Math.Min(total, delivered + Math.Max(0, available));

    internal static int FreeLabSlots(int staff, int staffPerLab, int active) =>
        Math.Max(0, (staff <= 0 ? 0 : 1 + (staff - 1) / staffPerLab) - active);
}
