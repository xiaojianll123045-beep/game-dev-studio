using System;

public enum OsRuntimeMode
{
    Incompatible, Native, NativeUnoptimized, BackwardCompatible, CompatibilityLayer, InstructionTranslation, Emulator
}

public readonly record struct OsRuntimeResult(OsRuntimeMode Mode, double Performance, double FeatureCoverage,
    long MemoryOverheadBytes = 0)
{
    public bool CanRun => Mode != OsRuntimeMode.Incompatible && Performance > 0 && FeatureCoverage > 0;
    public bool IsPartial => CanRun && FeatureCoverage < 1;
    public double MarketWeight => CanRun ? Performance * FeatureCoverage : 0;

    internal bool MeetsRequirements(double performance, double memoryMb, double minimumPerformance, double minimumMemoryMb) =>
        CanRun && performance * Performance >= minimumPerformance &&
        (minimumMemoryMb == 0 || memoryMb >= minimumMemoryMb + MemoryOverheadBytes / 1_048_576d);

    internal static readonly OsRuntimeResult Native = new(OsRuntimeMode.Native, 1, 1);
    internal static readonly OsRuntimeResult Unoptimized = new(OsRuntimeMode.NativeUnoptimized, .88, 1);
    internal static readonly OsRuntimeResult Backward = new(OsRuntimeMode.BackwardCompatible, .96, 1);
}

public sealed record OsRuntimeResearchOption(string HostSystemId, int HostMajor, string TargetSystemId, int TargetMajor, OsRuntimeMode Mode);
public sealed record OsRuntimeQualification(OsHardwareKind HostKind, string HostIsa, OsHardwareTarget Guest);

public sealed record OsRuntimeResearchQuote(string Error, double Fee = 0, double PersonYears = 0,
    int MinimumAddressBits = 0, long MinimumRamBytes = 0, bool RequiresMmu = false,
    double EstimatedPerformance = 0, double EstimatedFeatureCoverage = 0)
{
    public bool Available => Error == null;
}

internal readonly record struct OsRuntimeProfile(int AddressBits, long RamBytes, bool RequiresMmu,
    double Performance, double FeatureCoverage, double EffortMultiplier, long Overhead)
{
    internal static bool IsResearchMode(OsRuntimeMode mode) => mode is OsRuntimeMode.CompatibilityLayer or
        OsRuntimeMode.InstructionTranslation or OsRuntimeMode.Emulator;

    internal static bool SameIsa(OsHardwareTarget host, OsHardwareTarget guest) =>
        !string.IsNullOrWhiteSpace(host.CpuFamily) && !string.IsNullOrWhiteSpace(guest?.CpuFamily) &&
        string.Equals(host.CpuFamily, guest.CpuFamily, StringComparison.OrdinalIgnoreCase);

    internal static OsRuntimeProfile For(OsRuntimeMode mode, OsHardwareTarget guest)
    {
        // Model working memory separately from the guest’s device capacity. A translator also needs executable page isolation.
        long guestRam = Math.Clamp(guest?.AddressableRamBytes ?? 64 * 1024, 4 * 1024, long.MaxValue / 4);
        int bits = guest?.AddressBits ?? 16;
        bool mmu = guest?.HasMmu == true;
        return mode switch
        {
            OsRuntimeMode.CompatibilityLayer => new(bits, guestRam + guestRam / 4, mmu, .93, .88, 1, guestRam / 4),
            OsRuntimeMode.InstructionTranslation => new(Math.Max(32, bits), guestRam + guestRam / 2, true, .70, .82, 1.8, guestRam / 2),
            OsRuntimeMode.Emulator => new(Math.Max(16, bits), guestRam * 2, mmu, .42, .93, 2.5, guestRam),
            _ => default
        };
    }

    internal bool Fits(OsHardwareTarget host) => Performance > 0 && host.AddressBits >= AddressBits &&
        host.AddressableRamBytes >= RamBytes && (!RequiresMmu || host.HasMmu);

    internal OsRuntimeResult Run(OsRuntimeMode mode, OsHardwareTarget host)
    {
        if (!Fits(host)) return default;
        double headroom = Math.Min(1, (double)host.AddressableRamBytes / (RamBytes * 2d));
        return new(mode, Performance * (.8 + .2 * headroom), FeatureCoverage, Overhead);
    }
}
