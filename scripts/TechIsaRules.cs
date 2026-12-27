using System;
using System.Numerics;

[Flags]
public enum IsaExtension { None = 0, FloatingPoint = 1, Vector = 2, Crypto = 4 }

public readonly record struct IsaBuildProfile(string IsaId, IsaExtension RequiredExtensions,
    IsaExtension AcceleratedExtensions, double PerformanceMultiplier);

public static class TechIsaRules
{
    private const IsaExtension Known = IsaExtension.FloatingPoint | IsaExtension.Vector | IsaExtension.Crypto;
    internal const double MaximumExperience = 24;

    public static bool ValidExtensions(IsaExtension flags) => (flags & ~Known) == 0;
    internal static int ExtensionCount(IsaExtension flags) => BitOperations.PopCount((uint)flags);

    public static bool CanRun(IsaBuildProfile build, string deviceIsa, IsaExtension deviceExtensions) =>
        !string.IsNullOrWhiteSpace(build.IsaId) && string.Equals(build.IsaId, deviceIsa, StringComparison.Ordinal) &&
        ValidExtensions(build.RequiredExtensions) && ValidExtensions(deviceExtensions) &&
        (build.RequiredExtensions & deviceExtensions) == build.RequiredExtensions;

    // A compatible build explicitly retains the baseline path; unsupported devices get no speedup.
    public static double RuntimeMultiplier(IsaBuildProfile build, string deviceIsa, IsaExtension deviceExtensions) =>
        !CanRun(build, deviceIsa, deviceExtensions) ? 0 : Speedup(build.AcceleratedExtensions & deviceExtensions);

    internal static double Speedup(IsaExtension extensions) => 1 +
        ((extensions & IsaExtension.FloatingPoint) != 0 ? .08 : 0) +
        ((extensions & IsaExtension.Vector) != 0 ? .18 : 0) +
        ((extensions & IsaExtension.Crypto) != 0 ? .04 : 0);

    internal static double ExperienceWork(double months, bool assembly) => 1 + (assembly ? .6 : .35) *
        (1 - Math.Clamp(double.IsFinite(months) ? months : 0, 0, MaximumExperience) / MaximumExperience);
}

public partial class Employee
{
    internal double IsaExperience(string isa) => string.IsNullOrEmpty(isa) || Hr.IsaExperienceMonths == null ||
        !Hr.IsaExperienceMonths.TryGetValue(isa, out double months) ? 0 : months;

    internal void PracticeIsa(string isa, double months)
    {
        if (string.IsNullOrWhiteSpace(isa) || !double.IsFinite(months) || months <= 0) return;
        Hr.IsaExperienceMonths ??= new(StringComparer.Ordinal);
        Hr.IsaExperienceMonths[isa] = Math.Clamp(IsaExperience(isa) + months, 0, TechIsaRules.MaximumExperience);
    }
}
