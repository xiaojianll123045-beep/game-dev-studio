using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record OsMaintenanceTerms(double MonthlyPersonYears, double CostPerPersonYear,
    double MonthlyReputationLoss, double EndOfSupportCompatibilityLoss)
{
    internal bool Valid => OsProjectRules.IsPositive(MonthlyPersonYears) && OsProjectRules.IsPositive(CostPerPersonYear) &&
        double.IsFinite(MonthlyPersonYears * CostPerPersonYear) && OsQuality.IsScore(MonthlyReputationLoss) &&
        OsQuality.IsScore(EndOfSupportCompatibilityLoss);
}

public sealed record OsDriver(string HardwareId, string CompanyId, OsDriverSource Source, double Quality);
public sealed record OsCompatibilityLayer(string TargetOsId, int Month, int? TargetMajorVersion = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public OsRuntimeMode? Mode { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public OsRuntimeQualification[] Qualifications { get; init; }
}
public sealed record OsVersionProposal(OsVersionFocus Focus, double PersonYears, double CostPerPersonYear,
    OsQuality Quality, OsHardwareTarget NewHardware = null, bool? BreaksAbi = null)
{
    [JsonIgnore] internal bool StartsNewAbi => BreaksAbi ?? Focus == OsVersionFocus.Features;
}
public sealed record OsWorkRequest(string CompanyId, string ProductId, string WorkId, OsWorkKind Kind,
    double RequestedPersonYears, double CostPerPersonYear);

public sealed partial class OsVersion
{
    public int Major { get; init; }
    public string DevelopmentWorkId { get; init; }
    public int Patch { get; set; }
    public int ReleasedMonth { get; init; }
    public int? SoftwareToolPermission { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? DriverDocumentationOpen { get; set; }
    public int LastMaintenanceMonth { get; set; } = -1;
    public int? ScheduledSupportEndMonth { get; set; }
    public int? SupportEndedMonth { get; set; }
    public OsVersionFocus? Focus { get; init; }
    public OsQuality Quality { get; init; }
    public OsMaintenanceTerms Maintenance { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public OsSystemDesign Design { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string PrimaryLanguageId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string[] ReserveLanguageIds { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, string> IsaLanguages { get; init; }
    public List<OsHardwareTarget> Hardware { get; init; } = new();
    public List<OsDriver> Drivers { get; init; } = new();
    public List<OsCompatibilityLayer> CompatibilityLayers { get; init; } = new();
    public double CompatibilityReputationLoss { get; set; }

    [JsonIgnore] public string Number => $"{Major}.{Patch}";
}

public sealed partial class OsProduct
{
    public string Id { get; init; }
    private string _companyId;
    public string CompanyId { get => _companyId; init => _companyId = value; }
    internal void TransferTo(string companyId) => _companyId = companyId;
    public string Name { get; init; }
    public OsArchitecture Architecture { get; init; }
    public OsLicenseTerms License { get; set; }
    public List<OsVersion> Versions { get; init; } = new();
    public bool HasFirstPartyAccess(string companyId) => CompanyId == companyId;
    public Dictionary<string, long> InstallsByHardware { get; init; } = new(StringComparer.Ordinal);
    public double Reputation { get; set; } = 100;
    public int? SoftwareStoreOpenedMonth { get; set; }

    [JsonIgnore] public OsVersion LatestVersion => Versions.LastOrDefault();

    public OsVersion FindVersion(int? majorVersion = null) => majorVersion is int major
        ? Versions.Find(version => version.Major == major) : LatestVersion;

    public bool SupportsHardware(string hardwareId, int? majorVersion = null)
    {
        OsVersion version = FindVersion(majorVersion);
        return version?.Hardware.Any(hardware => hardware.Id == hardwareId) == true;
    }

    internal bool SupportsHardwareTarget(OsHardwareTarget actual, int majorVersion) =>
        actual != null && FindVersion(majorVersion) is { } version && DesignCanRunOn(version, actual) &&
        version.Hardware.Any(target => target.Id == actual.Id &&
            OsProjectRules.MatchesHardwareIsa(target, actual) && (!target.RequiresCertifiedDriver ||
                version.Drivers.Any(driver => driver.HardwareId == target.Id &&
                    (driver.Source == OsDriverSource.SystemAuthor || version.DriverIsCertified(driver)))));

    internal bool HasReadyHardwareTarget(string hardwareId, int majorVersion) =>
        FindVersion(majorVersion)?.Hardware.Any(target => target.Id == hardwareId && SupportsHardwareTarget(target, majorVersion)) == true;

    internal bool CanAdaptToHardware(OsHardwareTarget actual, int majorVersion) =>
        actual?.Valid == true && FindVersion(majorVersion) is { } version && DesignCanRunOn(version, actual) &&
        (version.Hardware.Any(target => target.Id == actual.Id)
            ? version.Hardware.Any(target => target.Id == actual.Id && OsProjectRules.MatchesHardwareIsa(target, actual))
            : version.Design != null || !string.IsNullOrWhiteSpace(actual.CpuFamily) && version.Hardware.Any(target =>
                !string.IsNullOrWhiteSpace(target.CpuFamily) && OsProjectRules.MatchesHardwareIsa(target, actual)));

    private static bool DesignCanRunOn(OsVersion version, OsHardwareTarget target) => version.Design == null ||
        (version.Design.SupportsHardware(target) && !string.IsNullOrWhiteSpace(target.CpuFamily) &&
         version.IsaLanguages?.ContainsKey(target.CpuFamily) == true);

    internal bool CanMeetHardwareRequirements(OsHardwareTarget hardware, int? majorVersion = null) =>
        hardware?.Valid == true && FindVersion(majorVersion) is { } version && (version.Design == null
            ? FixF12OsRules.HardwareShortfall(Architecture, GraphicalInterface, hardware) == 0
            : DesignCanRunOn(version, hardware));

    public OsQuality QualityOnHardware(string hardwareId, int? majorVersion = null, int? month = null)
    {
        OsVersion version = FindVersion(majorVersion);
        var target = version?.Hardware.Find(hardware => hardware.Id == hardwareId);
        if (target == null) return null;
        var driver = version.Drivers.Find(entry => entry.HardwareId == hardwareId);
        var quality = version.Quality with { Security = version.SecurityAt(month ?? version.LastMaintenanceMonth) };
        if (version.Design != null) quality = OsProjectRules.DesignDeviceQuality(version.Design, quality, target);
        else if (UsesHardwareProfile) quality = FixF12OsRules.DeviceQuality(quality, Architecture, GraphicalInterface, target);
        double stability = driver == null || driver.Source == OsDriverSource.HardwareMaker && !version.DriverIsCertified(driver)
            ? quality.Stability : Math.Min(quality.Stability, driver.Quality);
        double compatibility = Math.Max(0, quality.Compatibility - version.CompatibilityReputationLoss);
        return quality with { Stability = stability, Compatibility = compatibility };
    }

    public bool CanRunSoftwareFor(string targetOsId, int? majorVersion = null) =>
        FindVersion(majorVersion) is { } version && (targetOsId == Id ||
            AbiVersions(version.Major).Any(source => source.CompatibilityLayers.Any(layer => layer.TargetOsId == targetOsId)));
}

public sealed partial class OsDevelopmentProject
{
    public string Id { get; init; }
    private string _companyId;
    public string CompanyId { get => _companyId; init => _companyId = value; }
    internal void TransferTo(string companyId) => _companyId = companyId;
    public string Name { get; init; }
    public string HistoricalId { get; init; }
    public OsArchitecture Architecture { get; init; }
    public OsLicenseTerms License { get; init; }
    public OsQuality Quality { get; init; }
    public OsHardwareTarget[] Targets { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public OsSystemDesign Design { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string PrimaryLanguageId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string[] ReserveLanguageIds { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, string> IsaLanguages { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public OsDesignEffort Effort { get; init; }
    public string CompatibilityTargetId { get; init; }
    public OsMaintenanceTerms Maintenance { get; init; }
    public double CostPerPersonYear { get; init; }
    public double RequiredPersonYears { get; init; }
    public double CompletedPersonYears { get; set; }
    public int LastProgressMonth { get; set; } = -1;
    public OsProjectStatus Status { get; set; }
    [JsonIgnore] public double EstimatedCost => RequiredPersonYears * CostPerPersonYear;
    [JsonIgnore] public double Progress => RequiredPersonYears > 0 ? CompletedPersonYears / RequiredPersonYears : 0;

    public int? EstimatedMonths(double monthlyPersonYears)
    {
        if (Status != OsProjectStatus.InDevelopment) return Status == OsProjectStatus.Published ? 0 : null;
        if (!OsProjectRules.IsPositive(monthlyPersonYears)) return null;
        double estimate = Math.Ceiling((RequiredPersonYears - CompletedPersonYears) / monthlyPersonYears);
        return estimate <= int.MaxValue ? (int)estimate : null;
    }
}

public sealed partial class OsFollowUpProject
{
    public string Id { get; init; }
    public string ProductId { get; init; }
    private string _companyId;
    public string CompanyId { get => _companyId; init => _companyId = value; }
    internal void TransferTo(string companyId) => _companyId = companyId;
    public OsWorkKind Kind { get; init; }
    public int BaseMajorVersion { get; init; }
    public double RequiredPersonYears { get; init; }
    public double CostPerPersonYear { get; init; }
    public double CompletedPersonYears { get; set; }
    public int LastProgressMonth { get; set; } = -1;
    public OsVersionProposal Version { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, string> IsaLanguages { get; init; }
    private OsDriver _driver;
    public OsDriver Driver { get => _driver; init => _driver = value; }
    internal void TransferDriver(string from, string to)
    {
        if (Driver?.CompanyId == from) _driver = Driver with { CompanyId = to };
    }
    public string CompatibilityTargetId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OsHardwareTarget DriverTarget { get; init; }
}

public enum OsEventKind { Released, MajorVersionReleased, CompatibilityThreat, SupportEnded, SupportEndScheduled }
public sealed record OsEvent(OsEventKind Kind, string ProductId, string CompanyId, int MajorVersion,
    int Month, string OtherProductId = null);
