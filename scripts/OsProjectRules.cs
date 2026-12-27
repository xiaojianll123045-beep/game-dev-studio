using System;
using System.Collections.Generic;
using System.Linq;

public enum OsArchitecture { Monitor, Cooperative, Preemptive, TimeSharing, Microkernel, GraphicalLayer }
public enum OsProjectScale { Small, Medium, Large }
public enum OsHardwareKind { HomeComputer, Console, Phone, ServerWorkstation, Handheld, Embedded }
public enum OsLicensePolicy { FirstPartyPreinstall, OemLicense, Retail, OpenSource }
public enum OsDistributionChannel { FirstPartyPreinstall, Oem, Retail, OpenSource, Enterprise }
public enum OsVersionFocus { Performance, Features, HardwareSupport, BugFixes }
public enum OsDriverSource { SystemAuthor, HardwareMaker }
public enum OsMakerPersonality { Platform, Technology, Content, Other }
public enum OsProjectStatus { InDevelopment, Published, Cancelled }
public enum OsWorkKind { InitialRelease, MajorVersion, Driver, CompatibilityLayer, Maintenance, EngineExport }

public enum OsKernel { Monitor, Monolithic, Microkernel, Hybrid }
public enum OsScheduler { SingleTask, Cooperative, Preemptive, TimeSharing }
public enum OsUserModel { SingleUser, MultiUser }
public enum OsMemoryModel { Flat, Protected, Virtual }
public enum OsInterface { None, CommandLine, Graphical }
public enum OsSystemApi { None, Native, Posix }
public enum OsSecurityModel { None, Permissions, Isolation }

public sealed record OsDesignEffort(double Core, double Ports, double Drivers, double Validation)
{
    public double Total => Core + Ports + Drivers + Validation;
}

public sealed record OsSystemDesign(OsKernel Kernel, OsScheduler Scheduler, OsUserModel Users,
    OsMemoryModel Memory, OsInterface Interface, OsSystemApi SystemApi, OsSecurityModel Security)
{
    internal bool Valid => Enum.IsDefined(Kernel) && Enum.IsDefined(Scheduler) && Enum.IsDefined(Users) &&
        Enum.IsDefined(Memory) && Enum.IsDefined(Interface) && Enum.IsDefined(SystemApi) && Enum.IsDefined(Security) &&
        (Kernel != OsKernel.Monitor || Scheduler is OsScheduler.SingleTask or OsScheduler.Cooperative) &&
        (Security != OsSecurityModel.Isolation || Memory != OsMemoryModel.Flat) &&
        (Users != OsUserModel.MultiUser || Security != OsSecurityModel.None) &&
        (SystemApi != OsSystemApi.Posix || (Kernel != OsKernel.Monitor && Scheduler != OsScheduler.SingleTask));

    internal OsArchitecture LegacyArchitecture => Kernel switch
    {
        OsKernel.Monitor when Scheduler == OsScheduler.SingleTask => OsArchitecture.Monitor,
        OsKernel.Microkernel => OsArchitecture.Microkernel,
        _ => Scheduler switch
        {
            OsScheduler.SingleTask => OsArchitecture.Monitor,
            OsScheduler.Cooperative => OsArchitecture.Cooperative,
            OsScheduler.TimeSharing => OsArchitecture.TimeSharing,
            _ => OsArchitecture.Preemptive
        }
    };

    private int MinimumAddressBits => Memory == OsMemoryModel.Virtual ? 24 :
        Interface == OsInterface.Graphical || Memory == OsMemoryModel.Protected ? 16 : 8;

    private long MinimumRamBytes => 1024L * ((Kernel switch
    {
        OsKernel.Monitor => 2, OsKernel.Monolithic => 8, OsKernel.Microkernel => 16, _ => 24
    }) + (Scheduler is OsScheduler.Preemptive or OsScheduler.TimeSharing ? 8 : 0) +
        (Users == OsUserModel.MultiUser ? 8 : 0) +
        (Memory switch { OsMemoryModel.Protected => 8, OsMemoryModel.Virtual => 32, _ => 0 }) +
        (Interface switch { OsInterface.CommandLine => 2, OsInterface.Graphical => 64, _ => 0 }) +
        (SystemApi == OsSystemApi.Posix ? 16 : 0) + (Security == OsSecurityModel.Isolation ? 8 : 0));

    public bool SupportsHardware(OsHardwareTarget target) => Valid && target?.Valid == true &&
        target.AddressBits >= MinimumAddressBits && target.AddressableRamBytes >= MinimumRamBytes &&
        (Memory == OsMemoryModel.Flat || target.HasMmu);

    internal double HardwarePressure(OsHardwareTarget target) =>
        Math.Clamp((double)MinimumRamBytes / target.AddressableRamBytes, 0, 1);
}

public sealed record OsHardwareTarget(string Id, OsHardwareKind Kind, int AddressBits, long RamBytes, bool HasMmu, string CpuFamily = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool RequiresCertifiedDriver { get; init; }

    internal bool Valid => !string.IsNullOrWhiteSpace(Id) && Enum.IsDefined(Kind) && AddressBits is > 0 and <= 64 &&
        RamBytes > 0;

    public long AddressableRamBytes => AddressBits is > 0 and < 63 ? Math.Min(RamBytes, 1L << AddressBits) : RamBytes;
}

public sealed record OsQuality(double Stability, double Performance, double Usability, double Compatibility, double Security)
{
    internal bool Valid => IsScore(Stability) && IsScore(Performance) && IsScore(Usability) &&
        IsScore(Compatibility) && IsScore(Security);

    internal static bool IsScore(double value) => double.IsFinite(value) && value is >= 0 and <= 100;
}

public sealed record OsLicenseTerms(OsLicensePolicy Policy, double UnitFee = 0)
{
    internal bool Valid => Enum.IsDefined(Policy) && double.IsFinite(UnitFee) && UnitFee >= 0 &&
        (UnitFee == 0 || Policy is OsLicensePolicy.OemLicense or OsLicensePolicy.Retail);
}

public sealed class OsProjectProposal
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string HistoricalId { get; init; }
    public OsHardwareTarget TargetHardware { get; init; }
    public OsArchitecture Architecture { get; init; }
    public OsSystemDesign Design { get; init; }
    public string PrimaryLanguageId { get; init; }
    public string[] ReserveLanguageIds { get; init; } = Array.Empty<string>();
    public OsProjectScale Scale { get; init; } = OsProjectScale.Medium;
    public bool GraphicalInterface { get; init; }
    public bool ProductGrade { get; init; }
    public OsHardwareTarget[] AdditionalTargets { get; init; } = Array.Empty<OsHardwareTarget>();
    public string CompatibilityTargetId { get; init; }
    public int? CompatibilityTargetMajor { get; init; }
    public OsLicenseTerms License { get; init; } = new(OsLicensePolicy.FirstPartyPreinstall);
    public OsQuality Quality { get; init; } = new(0, 0, 0, 0, 0);
    public double CostPerPersonYear { get; init; }
    public OsMaintenanceTerms Maintenance { get; init; }
}

public sealed record OsHistoricalProject(int FirstYear, double PersonYears);

public static class OsProjectRules
{
    internal static bool MatchesHardwareIsa(OsHardwareTarget supported, OsHardwareTarget actual) =>
        supported != null && actual != null && supported.Kind == actual.Kind &&
        (string.IsNullOrWhiteSpace(supported.CpuFamily) || string.IsNullOrWhiteSpace(actual.CpuFamily) ||
            string.Equals(supported.CpuFamily, actual.CpuFamily, StringComparison.OrdinalIgnoreCase));

    public static bool IsPositive(double number) => double.IsFinite(number) && number > 0;

    // 数值稿 §0：职级加权平均月薪 × 1.3，再将人月成本换算成人年。
    public static double CostPerPersonYear(double weightedMonthlySalary) =>
        IsPositive(weightedMonthlySalary) ? weightedMonthlySalary * 1.3 * 12 : 0;

    // 数值稿 §4.9：团队协同后的有效人年。
    public static double MonthlyPersonYears(double staff) => IsPositive(staff) ? staff / (1 + .02 * Math.Max(0, staff - 8)) / 12 : 0;

    internal static OsDesignEffort DesignPersonYears(OsSystemDesign design, OsProjectScale scale, int year,
        bool productGrade, bool compatibility, IReadOnlyList<OsHardwareTarget> targets,
        IReadOnlyDictionary<string, string> languages)
    {
        double core = design.Kernel switch { OsKernel.Monitor => 1.5, OsKernel.Monolithic => 12, OsKernel.Microkernel => 24, _ => 36 };
        core += design.Scheduler switch { OsScheduler.Cooperative => 4, OsScheduler.Preemptive => 11, OsScheduler.TimeSharing => 18, _ => 0 };
        core += design.Memory switch { OsMemoryModel.Protected => 9, OsMemoryModel.Virtual => 22, _ => 0 };
        core += design.Interface switch { OsInterface.CommandLine => 2, OsInterface.Graphical => 45, _ => 0 };
        core += design.SystemApi switch { OsSystemApi.Native => 3, OsSystemApi.Posix => 16, _ => 0 };
        core += design.Security switch { OsSecurityModel.Permissions => 4, OsSecurityModel.Isolation => 13, _ => 0 };
        if (design.Users == OsUserModel.MultiUser) core += 8;
        double size = scale == OsProjectScale.Small ? .5 : scale == OsProjectScale.Large ? 2 : 1;
        double era = year < 1970 ? 1.5 : year < 1980 ? 1.2 : year < 2000 ? 1 : year < 2010 ? .9 : .85;
        core *= size * era;

        int rewrites = languages.Values.Distinct(StringComparer.Ordinal).Count() - 1;
        double ports = core * (.16 * (languages.Count - 1) + .55 * rewrites);
        double drivers = targets.Sum(target => DriverPersonYears(design, target)) * era;
        double validation = (core + ports + drivers) * (.12 + (productGrade ? .28 : 0)) +
            targets.Count * (productGrade ? 1.25 : .35) * era + (compatibility ? core * 2 : 0);
        return new(core, ports, drivers, validation);
    }

    internal static double DriverPersonYears(OsSystemDesign design, OsHardwareTarget target) =>
        (1 + (design.Interface == OsInterface.Graphical ? 1.3 : 0) +
         (design.Memory == OsMemoryModel.Virtual ? .6 : 0) +
         (target.Kind is OsHardwareKind.Phone or OsHardwareKind.Handheld ? .7 : 0)) *
        (1 + .65 * design.HardwarePressure(target));

    internal static OsQuality DesignQuality(OsSystemDesign design, OsQuality proposed) => new(
        FixF12OsRules.Score(proposed.Stability + (design.Memory != OsMemoryModel.Flat ? 12 : 0)),
        FixF12OsRules.Score(proposed.Performance + (design.Kernel is OsKernel.Monitor or OsKernel.Monolithic ? 9 : 0)),
        FixF12OsRules.Score(proposed.Usability + (design.Interface switch { OsInterface.Graphical => 24, OsInterface.CommandLine => 8, _ => -10 })),
        FixF12OsRules.Score(proposed.Compatibility + (design.SystemApi switch { OsSystemApi.Posix => 16, OsSystemApi.Native => 6, _ => -12 })),
        FixF12OsRules.Score(proposed.Security + (design.Security switch { OsSecurityModel.Isolation => 22, OsSecurityModel.Permissions => 9, _ => -18 })));

    internal static OsQuality DesignDeviceQuality(OsSystemDesign design, OsQuality quality, OsHardwareTarget target)
    {
        double pressure = design.HardwarePressure(target);
        return quality with
        {
            Stability = FixF12OsRules.Score(quality.Stability - pressure * 8),
            Performance = FixF12OsRules.Score(quality.Performance - pressure * 16),
            Usability = FixF12OsRules.Score(quality.Usability - pressure * 8)
        };
    }

    // 数值稿 §3.2–3.4。图形界面层作为独立架构或附加 GUI，只计一次。
    public static double CustomPersonYears(OsArchitecture architecture, OsProjectScale scale, bool graphicalInterface,
        int year, bool productGrade, int hardwareTiers, bool compatibility)
    {
        if (year < 1960 || hardwareTiers < 1 || !Enum.IsDefined(architecture) || !Enum.IsDefined(scale)) return 0;
        double core = architecture switch
        {
            OsArchitecture.Monitor => 1.5,
            OsArchitecture.Cooperative => 15,
            OsArchitecture.Preemptive => 40,
            OsArchitecture.TimeSharing => 60,
            OsArchitecture.Microkernel => 120,
            OsArchitecture.GraphicalLayer => 60,
            _ => 0
        };
        double gui = graphicalInterface && architecture != OsArchitecture.GraphicalLayer ? 60 : 0;
        double size = scale == OsProjectScale.Small ? .5 : scale == OsProjectScale.Large ? 2 : 1;
        double era = year < 1970 ? 1.5 : year < 1980 ? 1.2 : year < 2000 ? 1 : year < 2010 ? .9 : .85;
        double validation = productGrade ? 1 + .5 * hardwareTiers + (compatibility ? 2 : 0) : 1;
        return (core + gui) * size * era * validation;
    }

    // 数值稿 §3.6 与 §2.3。使用在网装机量，施压折减由统一施压模块传入。
    public static double DriverWillingness(long onlineInstalls, long formFactorOnline, OsMakerPersonality personality,
        double pressureMultiplier = 1)
    {
        if (onlineInstalls < 0 || formFactorOnline < 0 || !Enum.IsDefined(personality) || !double.IsFinite(pressureMultiplier)) return 0;
        double threshold = Math.Max(5000, .005 * formFactorOnline);
        if (onlineInstalls <= threshold) return 0;
        double weight = personality switch
        {
            OsMakerPersonality.Platform => 1,
            OsMakerPersonality.Technology => .8,
            OsMakerPersonality.Content => .3,
            _ => .1
        };
        return (1 - Math.Exp(-(onlineInstalls - threshold) / (10 * threshold))) * weight * Math.Clamp(pressureMultiplier, 0, 1);
    }
}
