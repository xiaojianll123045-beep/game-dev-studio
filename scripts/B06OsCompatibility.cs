using System;
using System.Linq;

public sealed partial class OsProjectState
{
    internal bool B06CanRunApplication(string system, int major, string target, int targetMajor, string hardwareId)
        => B06ApplicationRuntime(system, major, target, targetMajor, hardwareId).CanRun;

    internal OsRuntimeResult B06ApplicationRuntime(string system, int major, string target, int targetMajor, string hardwareId,
        OsHardwareTarget actual = null, int month = int.MaxValue, IsaBuildProfile? build = null,
        IsaExtension hostExtensions = IsaExtension.None, string fallbackIsa = null, string signedIsa = null, bool directAsm = false)
    {
        if (string.IsNullOrWhiteSpace(system) || string.IsNullOrWhiteSpace(target) || major < 0 || targetMajor < 0) return default;
        bool same = system == target;
        if (FindProduct(system) is not { } product) return same && major == targetMajor
            ? B06WithSignedBuild(OsRuntimeResult.Native, build, fallbackIsa, hostExtensions, signedIsa) : default;
        directAsm &= signedIsa != null;
        if (product.FindVersion(major) is not { } runtime || runtime.ReleasedMonth > month ||
            !directAsm && runtime.Design?.SystemApi == OsSystemApi.None) return default;
        if (hardwareId == null && same && major == targetMajor && build == null && signedIsa == null) return OsRuntimeResult.Native;
        var hardware = runtime.Hardware.Where(board => (hardwareId == null || board.Id == hardwareId) &&
            product.SupportsHardwareTarget(actual ?? board, major));
        var abi = product.AbiVersions(major);
        var targetProduct = FindProduct(target);
        var guestVersion = targetProduct?.FindVersion(targetMajor);
        if (targetProduct != null && (guestVersion == null || guestVersion.ReleasedMonth > month ||
            !directAsm && guestVersion.Design?.SystemApi == OsSystemApi.None)) return default;
        OsRuntimeResult best = default;
        foreach (var board in hardware)
        {
            var host = actual ?? board;
            string hostIsa = signedIsa != null ? fallbackIsa ?? host.CpuFamily : host.CpuFamily;
            if (same && major == targetMajor)
            {
                var native = runtime.Drivers.Any(driver => driver.HardwareId == board.Id && driver.Quality < 60 &&
                    (driver.Source == OsDriverSource.SystemAuthor || runtime.DriverIsCertified(driver)))
                    ? OsRuntimeResult.Unoptimized : OsRuntimeResult.Native;
                var result = B06WithSignedBuild(native, build, hostIsa, hostExtensions, signedIsa);
                if (result.MarketWeight > best.MarketWeight) best = result;
                if (signedIsa == null || result.CanRun) continue;
            }
            if (same && major != targetMajor && abi.Any(version => version.Major == targetMajor) && RunsTargetFamily(new[] { host }, guestVersion))
            {
                var result = B06WithSignedBuild(OsRuntimeResult.Backward, build, hostIsa, hostExtensions, signedIsa);
                if (result.MarketWeight > best.MarketWeight) best = result;
                if (signedIsa == null || result.CanRun) continue;
            }
            foreach (var version in abi)
            foreach (var layer in version.CompatibilityLayers)
            {
                if (layer.Month > month || layer.TargetOsId != target ||
                    (layer.TargetMajorVersion ?? (targetProduct == null ? 0 : 1)) != targetMajor) continue;
                var mode = layer.Mode ?? OsRuntimeMode.CompatibilityLayer;
                if (layer.Qualifications is { } qualifications)
                {
                    foreach (var qualification in qualifications)
                    {
                        if (host.Kind != qualification.HostKind ||
                            !string.Equals(host.CpuFamily, qualification.HostIsa, StringComparison.OrdinalIgnoreCase)) continue;
                        var guest = qualification.Guest;
                        if (!B06CanUseRuntimeMode(mode, host, guest)) continue;
                        var result = B06WithSignedBuild(OsRuntimeProfile.For(mode, guest).Run(mode, host), build, guest.CpuFamily,
                            mode == OsRuntimeMode.CompatibilityLayer ? hostExtensions : IsaExtension.None, signedIsa);
                        if (result.MarketWeight > best.MarketWeight) best = result;
                    }
                }
                else if (mode == OsRuntimeMode.CompatibilityLayer && RunsTargetFamily(new[] { host }, guestVersion))
                {
                    // Older saves did not capture the qualification matrix or overhead of their completed layer.
                    var result = B06WithSignedBuild(new OsRuntimeResult(mode, .90, .88), build, hostIsa, hostExtensions, signedIsa);
                    if (result.MarketWeight > best.MarketWeight) best = result;
                }
            }
        }
        return best;
    }

    private static OsRuntimeResult B06WithSignedBuild(OsRuntimeResult runtime, IsaBuildProfile? signed, string isa,
        IsaExtension extensions, string signedIsa)
    {
        if (signedIsa != null && !string.Equals(signedIsa, WizardTechnology.NormalizeInstructionSet(isa), StringComparison.Ordinal))
            return default;
        if (signed is not { } build) return runtime;
        double speed = TechIsaRules.RuntimeMultiplier(build, signedIsa ?? isa, extensions);
        if (speed <= 0) return default;
        double optimization = Math.Min(1, speed / Math.Max(1, build.PerformanceMultiplier));
        return runtime with { Performance = runtime.Performance * optimization,
            Mode = runtime.Mode == OsRuntimeMode.Native && optimization < 1 ? OsRuntimeMode.NativeUnoptimized : runtime.Mode };
    }
}

public partial class GameManager
{
    private const string LegacyPlatformIsaPrefix = "legacy-platform/";

    internal string WizardHistoricalInstructionSet(string systemId) => HistoricalSystemIsa(systemId) ?? (systemId switch
    {
        "CHFL" => "historical/fairchild-f8",
        "BALLY" or "CV" or "SV8" or "TRSDOS" => "historical/z80",
        "O2" => "historical/mcs-48",
        "INTV" => "historical/cp1610",
        "ECV" => "historical/upd77xx",
        "A8ROM" or "ADOS" or "APAS" or "C64" or "FC" or "PETROM" or "VCS" => "historical/6502",
        "AMI" or "MD" => "historical/m68000",
        "SFC" => "historical/65c816",
        "DOS" or "W16" => "historical/x86-16",
        "PS1" => "historical/mips-r3000",
        "N64" => "historical/mips-r4300",
        "PS2" => "historical/mips-r5900",
        "XB" => "historical/x86-32",
        "PS4" or "PS5" or "XONE" or "XS" => "historical/x86-64",
        "Wii" => "historical/powerpc-32",
        "X360" or "PS3" => "historical/powerpc-64",
        "NSW" => "historical/arm64",
        // The catalog aggregates these systems across models with different or unspecified CPUs.
        _ => LegacyPlatformIsaPrefix + systemId
    });

    internal string WizardModelInstructionSet(string modelId, IndustryHardwareBlueprint blueprint)
    {
        if (blueprint?.ChipId is { } chip && PublishedChip(chip) == null) return null;
        return OsTargetFromBlueprint(modelId, blueprint) is { Valid: true } target
            ? WizardTechnology.NormalizeInstructionSet(target.CpuFamily) : null;
    }

    internal string WizardInstalledInstructionSet(OsHardwareTarget target) =>
        WizardTechnology.NormalizeInstructionSet(OsTargetFromBlueprint(target.Id, OsHardwareBlueprint(target.Id))?.CpuFamily ?? target.CpuFamily);

    internal string WizardInstructionSetName(string isaId)
    {
        string name = ResolveIsaName(isaId);
        if (name != "—" || string.IsNullOrEmpty(isaId)) return name;
        if (isaId.StartsWith(LegacyPlatformIsaPrefix, StringComparison.Ordinal))
            return ResolveSystemName(isaId[LegacyPlatformIsaPrefix.Length..]);
        const string historical = "historical/";
        return isaId.StartsWith(historical, StringComparison.Ordinal) ? isaId[historical.Length..] : isaId;
    }

    public bool B06CanOsRunApplicationOnHardware(string system, int major, string target, int targetMajor, string hardwareId)
        => GetOsRuntimeCompatibility(system, major, target, targetMajor, hardwareId).CanRun;

    public OsRuntimeResult GetOsRuntimeCompatibility(string system, int major, string target, int targetMajor, string hardwareId = null) =>
        B06RuntimeAt(system, major, target, targetMajor, hardwareId, GameMonth);

    internal OsRuntimeResult GetSignedOsRuntimeCompatibility(string system, int major, string target, int targetMajor,
        string hardwareId, string signedIsaId, IsaBuildProfile? build = null, int? month = null, bool directAsm = false)
    {
        string isa = WizardTechnology.NormalizeInstructionSet(signedIsaId);
        if (isa == null || build is { } profile && profile.IsaId != isa) return default;
        if (isa.StartsWith(LegacyPlatformIsaPrefix, StringComparison.Ordinal) &&
            (system != target || major != targetMajor || isa != LegacyPlatformIsaPrefix + target)) return default;
        return B06RuntimeAt(system, major, target, targetMajor, hardwareId, month ?? GameMonth, build, isa, directAsm);
    }

    private readonly record struct WizardRuntimeKey(string System, int Major, string Target, int TargetMajor,
        string Hardware, int Month, IsaBuildProfile? Build, string SignedIsa, bool DirectAsm);

    private OsRuntimeResult B06RuntimeAt(string system, int major, string target, int targetMajor, string hardwareId, int month,
        IsaBuildProfile? build = null, string signedIsa = null, bool directAsm = false)
    {
        if (GameWizardPreview is not { } preview)
            return B06RuntimeAtCore(system, major, target, targetMajor, hardwareId, month, build, signedIsa, directAsm);
        return preview.Get(new WizardRuntimeKey(system, major, target, targetMajor, hardwareId, month, build, signedIsa, directAsm),
            () => B06RuntimeAtCore(system, major, target, targetMajor, hardwareId, month, build, signedIsa, directAsm));
    }

    private OsRuntimeResult B06RuntimeAtCore(string system, int major, string target, int targetMajor, string hardwareId, int month,
        IsaBuildProfile? build, string signedIsa, bool directAsm)
    {
        if (string.IsNullOrWhiteSpace(system) || string.IsNullOrWhiteSpace(target)) return default;
        string board = string.IsNullOrEmpty(hardwareId) ? null : FixF10HardwareRoot(hardwareId);
        var annualOs = WorldAnnualOsQueries.For(AnnualHistory?.Snapshot);
        string annualHardwareIsa = annualOs?.FindComputer(board)?.InstructionSetId;
        if (annualHardwareIsa != null && annualOs.IsAnnualTarget(system) && !annualOs.SupportsIsa(system, major, annualHardwareIsa))
            return default;
        if (signedIsa != null && OsProjects.FindProduct(target) == null &&
            !B06SignedArchiveTarget(target, targetMajor, signedIsa, month, annualOs)) return default;
        OsHardwareTarget actual = null;
        IndustryHardwareBlueprint blueprint = null;
        if (board != null && OsProjects.FindProduct(system) is { } product)
        {
            board = OsHardwareTargetId(product, major, hardwareId);
            blueprint = OsHardwareBlueprint(hardwareId);
            actual = OsTargetFromBlueprint(board, blueprint);
            if (blueprint != null && (actual == null || blueprint.ChipId != null && actual.CpuFamily == null)) return default;
        }
        string fallbackIsa = signedIsa == null ? null : annualHardwareIsa;
        if ((build != null || signedIsa != null) && actual == null)
        {
            if (annualHardwareIsa == null) blueprint ??= OsHardwareBlueprint(hardwareId);
            fallbackIsa = signedIsa == null
                ? annualHardwareIsa ?? IsaForBlueprint(blueprint) ?? FindAnnualPlatform(system)?.IsaId ?? HistoricalSystemIsa(system)
                : B06SignedArchiveHostIsa(system, major, signedIsa, month, annualOs, annualHardwareIsa, blueprint);
        }
        return OsProjects.B06ApplicationRuntime(system, major, target, targetMajor, board, actual, month, build,
            build == null ? IsaExtension.None : IsaExtensionsForBlueprint(blueprint), fallbackIsa, signedIsa, directAsm);
    }

    private bool B06SignedArchiveTarget(string system, int major, string isa, int month, WorldAnnualOsQueries annualOs)
    {
        if (annualOs?.IsAnnualTarget(system) == true) return annualOs.SupportsIsa(system, major, isa);
        if (FindAnnualPlatform(system, major) is { } annual) return annual.IsaId == isa;
        return major == 0 && TechHistoryCatalog.Current.FindSystem(system) != null &&
            TechAvailability.IsSystemAvailable(system) && !(TechAvailability.GetSystemReleaseMonth(system) > month) &&
            WizardHistoricalInstructionSet(system) == isa;
    }

    private string B06SignedArchiveHostIsa(string system, int major, string signedIsa, int month,
        WorldAnnualOsQueries annualOs, string annualHardwareIsa, IndustryHardwareBlueprint blueprint)
    {
        if (annualHardwareIsa != null || annualOs?.IsAnnualTarget(system) == true) return annualHardwareIsa;
        if (OsProjects.FindProduct(system) != null) return null; // Read the installed board inside B06ApplicationRuntime.
        if (!B06SignedArchiveTarget(system, major, signedIsa, month, annualOs)) return null;
        return signedIsa.StartsWith(LegacyPlatformIsaPrefix, StringComparison.Ordinal) ? signedIsa :
            IsaForBlueprint(blueprint) ?? signedIsa;
    }

    private bool B06SoftwareCanRunOnHardware(SoftwareRelease release, SoftwareSystemSupport target, string hardware) =>
        B06SoftwareRuntime(release, target, hardware, GameMonth).CanRun;

    private OsRuntimeResult B06SoftwareRuntime(SoftwareRelease release, SoftwareSystemSupport target, string hardware, int month,
        double performance = double.PositiveInfinity, double memoryMb = double.PositiveInfinity)
    {
        if (release.ProductLine == null || target?.SystemId == null) return default;
        var requirements = release.Plan.ProductLine;
        OsRuntimeResult best = default;
        foreach (var source in release.ProductLine.SupportedSystems)
        {
            var route = B06RuntimeAt(target.SystemId, target.MajorVersion, source.SystemId, source.MajorVersion, hardware, month);
            if (route.MarketWeight > best.MarketWeight && route.MeetsRequirements(performance, memoryMb,
                requirements?.MinimumPerformance ?? 0, requirements?.MinimumMemoryMb ?? 0)) best = route;
            if (best.Mode == OsRuntimeMode.Native) break;
        }
        return best;
    }
}
