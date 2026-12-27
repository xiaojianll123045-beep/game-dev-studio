using System;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed record FixF12OsProfile(long RamBytes, int AddressBits, bool Mmu, double Stability,
    double Performance, double Usability, double Compatibility, double Security, double Business);

internal sealed record FixF12OsBalance(double MaintenanceShare, double MinimumMaintenanceYears,
    double MissedPatchReputationLoss, double EndSupportCompatibilityLoss, double SecurityExposurePerMonth,
    double SecurityRecoveryPerPatch, double SecurityExposureLimit, double MajorReleaseShare,
    int RivalUpgradeAgeMonths, int RivalFundingMonths, FixF12OsProfile[] Profiles, double MmuPenalty,
    double OptimizationMultiplier, double PerformancePenalty, double SecurityPenalty, double UsabilityPenalty,
    double StabilityPenalty, double MaximumFee, int EnterpriseMonths, int EnterpriseMinimumSeats,
    double EnterpriseDiscount, double UpgradeDiscount, int UpgradeWaitMonths, double StockDemandRate,
    double UpgradeDemandRate, double MigrationDemandRate, double EnterpriseRenewalRate, double OsFairPrice,
    double OemShare, double PersonalShare, double BusinessShare, double ServerBusinessShare, double EmbeddedBusinessShare,
    double CompatibilityEffort, double ExportPerformanceFloor, double ExportMinimumYears, double ExportEffortShare,
    double StoreMaximumCommission, double RivalStoreCommission, double RivalStoreReach, double DriverCertificationEffortShare, double LaunchRetailFee,
    double LaunchOemFee, double LaunchEnterpriseFee, double MajorQualityGain, double MajorMinimumYears, int OemAgreementMonths, double BusinessSecurityFloor, double BusinessStabilityFloor, int OemAgreementMinimumUnits);

internal static class FixF12OsRules
{
    internal static FixF12OsBalance Balance { get; } = ReadBalance();

    internal static string ReadConfig()
    {
#if GAME_LOOSE_DATA
        return LooseData.ReadText("fix_f12_os.json");
#else // The standalone B06 probe embeds its fixture without Godot.
        using var data = typeof(FixF12OsRules).Assembly.GetManifestResourceStream("fix_f12_os.json")
            ?? throw new InvalidOperationException("Missing fix_f12_os.json");
        using var reader = new System.IO.StreamReader(data);
        return reader.ReadToEnd();
#endif
    }

    private static FixF12OsBalance ReadBalance() => JsonSerializer.Deserialize<FixF12OsBalance>(ReadConfig());

    internal static FixF12OsProfile Profile(OsArchitecture architecture) => Balance.Profiles[(int)architecture];

    internal static double HardwareShortfall(OsArchitecture architecture, bool graphical, OsHardwareTarget target)
    {
        var core = Profile(architecture);
        var gui = graphical ? Profile(OsArchitecture.GraphicalLayer) : core;
        double ram = (double)target.AddressableRamBytes / Math.Max(core.RamBytes, gui.RamBytes);
        double address = (double)target.AddressBits / Math.Max(core.AddressBits, gui.AddressBits);
        double protection = !target.HasMmu && (core.Mmu || gui.Mmu) ? Balance.MmuPenalty : 0;
        return 1 - Math.Min(1, Math.Min(ram, address)) * (1 - protection);
    }

    internal static double PortingMultiplier(OsArchitecture architecture, bool graphical, OsHardwareTarget target) =>
        1 + HardwareShortfall(architecture, graphical, target) * Balance.OptimizationMultiplier;

    internal static OsQuality InitialQuality(OsArchitecture architecture, bool graphical, OsQuality original)
    {
        var core = Profile(architecture);
        double usability = graphical ? Profile(OsArchitecture.GraphicalLayer).Usability : core.Usability;
        return new(Score(original.Stability + core.Stability), Score(original.Performance + core.Performance),
            Score(original.Usability + usability), Score(original.Compatibility + core.Compatibility), Score(original.Security + core.Security));
    }

    internal static OsQuality DeviceQuality(OsQuality quality, OsArchitecture architecture, bool graphical, OsHardwareTarget target)
    {
        double shortfall = HardwareShortfall(architecture, graphical, target);
        return quality with
        {
            Stability = Score(quality.Stability - shortfall * Balance.StabilityPenalty),
            Performance = Score(quality.Performance - shortfall * Balance.PerformancePenalty),
            Usability = Score(quality.Usability - shortfall * Balance.UsabilityPenalty),
            Security = Score(quality.Security - shortfall * Balance.SecurityPenalty)
        };
    }

    internal static double MajorEffort(double releaseYears) => Math.Max(Balance.MajorMinimumYears, releaseYears * Balance.MajorReleaseShare);

    internal static double Score(double value) => Math.Clamp(value, 0, 100);
}

public sealed partial class OsDevelopmentProject
{
    public bool GraphicalInterface { get; init; }
    public bool UsesHardwareProfile { get; init; }
    public int? CompatibilityTargetMajor { get; init; }
}

public sealed partial class OsProduct
{
    public bool GraphicalInterface { get; init; }
    public bool UsesHardwareProfile { get; init; }
}

public sealed partial class OsVersion
{
    public double SecurityExposure { get; set; }

    internal double SecurityAt(int month)
    {
        double unsupported = SupportEndedMonth is int ended ? Math.Max(0, month - ended + 1) * FixF12OsRules.Balance.SecurityExposurePerMonth : 0;
        return FixF12OsRules.Score(Quality.Security - Math.Min(FixF12OsRules.Balance.SecurityExposureLimit, SecurityExposure + unsupported));
    }
}

public sealed partial class OsProjectState : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        foreach (var product in Products) EnsureMaintenance(product);
    }

    internal OsDevelopmentProject ReleaseProject(OsProduct product) =>
        Projects.Find(project => project.Id == product.Id && project.CompanyId == product.CompanyId && project.Status == OsProjectStatus.Published);

    internal void EnsureMaintenance(OsProduct product)
    {
        var release = ReleaseProject(product);
        if (release == null) return;
        foreach (var version in product.Versions)
            version.Maintenance ??= release.Maintenance ?? DefaultPlayerMaintenance(release.RequiredPersonYears, release.CostPerPersonYear);
    }
}
