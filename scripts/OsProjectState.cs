using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record OsDriverMarketInstall(string SystemId, int Month, string Region, MarketDeviceForm Form, long Units);

internal sealed record OsDownstreamLicenseState(string Supplier, FixF12OsOffer Offer, bool CanShip,
    double? RenewalFee, int? LockedUntil, double? LockedFee, int? ScheduledEnd, int? Ended);

internal sealed record OsOwnerOfferState(FixF12OsOffer Offer, bool OnSale);

public sealed partial class OsProjectState
{
    [JsonInclude] public List<OsDriverMarketInstall> DriverMarketInstalls { get; private set; } = new();
    [JsonInclude] public List<OsDevelopmentProject> Projects { get; private set; } = new();
    [JsonInclude] public List<OsProduct> Products { get; private set; } = new();
    [JsonInclude] public List<OsFollowUpProject> FollowUps { get; private set; } = new();
    [JsonInclude] public Dictionary<string, int> LastCompanyMonth { get; private set; } = new(StringComparer.Ordinal);
    [JsonInclude] public List<OsEvent> Events { get; private set; } = new();
    [JsonInclude] internal Dictionary<string, OsDownstreamLicenseState> DownstreamLicenses { get; private set; } = new(StringComparer.Ordinal);
    [JsonInclude] internal Dictionary<string, OsOwnerOfferState> OwnerOffers { get; private set; } = new(StringComparer.Ordinal);

    public OsProduct FindProduct(string id) => Products.Find(product => product.Id == id);

    public bool TryStart(string companyId, OsProjectProposal proposal, int year, out OsDevelopmentProject project,
        Func<string, OsHistoricalProject> findHistory = null, Func<string, bool> isIndustryAvailable = null,
        Func<string, string, bool> supportsLanguage = null, Func<string, double> isaUnits = null)
    {
        if (!TryQuoteRelease(companyId, proposal, year, out project, findHistory, isIndustryAvailable, supportsLanguage, isaUnits)) return false;
        Projects.Add(project);
        return true;
    }

    internal bool TryQuoteRelease(string companyId, OsProjectProposal proposal, int year, out OsDevelopmentProject project,
        Func<string, OsHistoricalProject> findHistory = null, Func<string, bool> isIndustryAvailable = null,
        Func<string, string, bool> supportsLanguage = null, Func<string, double> isaUnits = null)
    {
        project = null;
        if (proposal == null || !ValidId(companyId) || !ValidId(proposal.Id) || !ValidId(proposal.Name) ||
            proposal.TargetHardware?.Valid != true || proposal.Quality?.Valid != true || proposal.License?.Valid != true ||
            !OsProjectRules.IsPositive(proposal.CostPerPersonYear) || (proposal.Design == null && !Enum.IsDefined(proposal.Architecture)) ||
            !Enum.IsDefined(proposal.Scale) || year < 1960 || FindProduct(proposal.Id) != null ||
            (proposal.Maintenance != null && !proposal.Maintenance.Valid) ||
            Projects.Any(candidate => string.Equals(candidate.Id, proposal.Id, StringComparison.OrdinalIgnoreCase) &&
                candidate.Status != OsProjectStatus.Cancelled)) return false;

        var targets = new[] { proposal.TargetHardware }.Concat(proposal.AdditionalTargets ?? Array.Empty<OsHardwareTarget>()).ToArray();
        var compatibilityTarget = proposal.CompatibilityTargetId == null ? null : FindProduct(proposal.CompatibilityTargetId);
        int targetMajor = proposal.CompatibilityTargetMajor ?? compatibilityTarget?.LatestVersion?.Major ?? 0;
        if (targets.Any(hardware => hardware?.Valid != true) ||
            targets.Select(hardware => hardware.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != targets.Length ||
            (proposal.CompatibilityTargetId != null && (compatibilityTarget == null
                ? targetMajor != 0 || isIndustryAvailable?.Invoke(proposal.CompatibilityTargetId) != true
                : compatibilityTarget.FindVersion(targetMajor) == null)) ||
            (proposal.CompatibilityTargetId != null && (!proposal.ProductGrade ||
                !RunsTargetFamily(targets, compatibilityTarget?.FindVersion(targetMajor))))) return false;

        var design = proposal.Design;
        OsArchitecture architecture = design?.LegacyArchitecture ?? proposal.Architecture;
        bool graphical = design == null ? proposal.GraphicalInterface : design.Interface == OsInterface.Graphical;
        string[] reserves = Array.Empty<string>();
        Dictionary<string, string> isaLanguages = null;
        OsDesignEffort effort = null;
        double required;
        if (design != null)
        {
            if (proposal.HistoricalId != null || !ValidId(proposal.PrimaryLanguageId) || supportsLanguage == null || isaUnits == null ||
                targets.Any(target => !ValidId(target.CpuFamily) || !design.SupportsHardware(target))) return false;
            var isaIds = targets.Select(target => target.CpuFamily).Distinct(StringComparer.Ordinal).ToArray();
            reserves = (proposal.ReserveLanguageIds ?? Array.Empty<string>()).Where(language =>
                ValidId(language) && language != proposal.PrimaryLanguageId).Distinct(StringComparer.Ordinal).ToArray();
            isaLanguages = TechCoverage.Assign(proposal.PrimaryLanguageId, reserves, isaIds, supportsLanguage, isaUnits);
            if (isaLanguages.Count != isaIds.Length) return false;
            effort = OsProjectRules.DesignPersonYears(design, proposal.Scale, year, proposal.ProductGrade,
                proposal.CompatibilityTargetId != null, targets, isaLanguages);
            required = effort.Total;
        }
        else if (proposal.HistoricalId != null)
        {
            var historical = findHistory?.Invoke(proposal.HistoricalId);
            if (historical == null || proposal.Id != proposal.HistoricalId) return false;
            required = historical.PersonYears * targets.Max(target => FixF12OsRules.PortingMultiplier(proposal.Architecture, proposal.GraphicalInterface, target));
        }
        else
        {
            int hardwareTiers = targets.Select(hardware => (hardware.Kind, hardware.AddressBits, hardware.RamBytes, hardware.HasMmu, hardware.CpuFamily)).Distinct().Count();
            required = OsProjectRules.CustomPersonYears(proposal.Architecture, proposal.Scale, proposal.GraphicalInterface,
                year, proposal.ProductGrade, hardwareTiers, proposal.CompatibilityTargetId != null);
            required *= targets.Max(target => FixF12OsRules.PortingMultiplier(proposal.Architecture, proposal.GraphicalInterface, target));
        }
        if (!ValidBudget(required, proposal.CostPerPersonYear)) return false;

        project = new OsDevelopmentProject
        {
            Id = proposal.Id, CompanyId = companyId, Name = proposal.Name.Trim(), HistoricalId = proposal.HistoricalId,
            Architecture = architecture, License = proposal.License, Targets = targets,
            GraphicalInterface = graphical, UsesHardwareProfile = true,
            Design = design, PrimaryLanguageId = design == null ? null : proposal.PrimaryLanguageId,
            ReserveLanguageIds = design == null ? null : reserves, IsaLanguages = isaLanguages, Effort = effort,
            Quality = design == null ? FixF12OsRules.InitialQuality(architecture, graphical, proposal.Quality) :
                OsProjectRules.DesignQuality(design, proposal.Quality),
            CompatibilityTargetId = proposal.CompatibilityTargetId, CompatibilityTargetMajor = targetMajor, Maintenance = proposal.Maintenance,
            CostPerPersonYear = proposal.CostPerPersonYear,
            RequiredPersonYears = required
        };
        return true;
    }

    public bool CancelProject(string companyId, string projectId)
    {
        var project = Projects.Find(item => item.CompanyId == companyId && item.Id == projectId && item.Status == OsProjectStatus.InDevelopment);
        if (project == null) return false;
        project.Status = OsProjectStatus.Cancelled;
        return true;
    }

    internal bool CanStartMajorVersion(string companyId, string productId, string workId, OsVersionProposal proposal, out double effort,
        Func<string, string, bool> supportsLanguage = null) =>
        TryQuoteMajorVersion(companyId, productId, workId, proposal, supportsLanguage, out effort, out _);

    private bool TryQuoteMajorVersion(string companyId, string productId, string workId, OsVersionProposal proposal,
        Func<string, string, bool> supportsLanguage, out double effort, out Dictionary<string, string> isaLanguages)
    {
        effort = 0;
        isaLanguages = null;
        var product = FindProduct(productId);
        if (product?.LatestVersion is not { SupportEndedMonth: null } previous || product.CompanyId != companyId || proposal == null || !Enum.IsDefined(proposal.Focus) ||
            proposal.Quality?.Valid != true || !ValidBudget(proposal.PersonYears, proposal.CostPerPersonYear) || !CanAddWork(workId) ||
            FollowUps.Any(work => work.ProductId == productId && work.Kind == OsWorkKind.MajorVersion)) return false;
        if (proposal.Focus == OsVersionFocus.HardwareSupport
            ? proposal.NewHardware?.Valid != true || product.SupportsHardware(proposal.NewHardware.Id)
            : proposal.NewHardware != null) return false;
        if (proposal.StartsNewAbi && !NetworkHonorsCompatibility(productId, LastNetworkMonth)) return false;
        effort = proposal.PersonYears * (product.UsesHardwareProfile && proposal.NewHardware is { } target
            && previous.Design == null ? FixF12OsRules.PortingMultiplier(product.Architecture, product.GraphicalInterface, target) : 1);
        if (previous.Design is { } design)
        {
            if (previous.IsaLanguages == null) return false;
            isaLanguages = new(previous.IsaLanguages, StringComparer.Ordinal);
            if (proposal.StartsNewAbi)
                effort += previous.Hardware.Sum(existingTarget => OsProjectRules.DriverPersonYears(design, existingTarget));
            if (proposal.NewHardware is { } hardware)
            {
                if (!ValidId(hardware.CpuFamily) || !design.SupportsHardware(hardware)) return false;
                effort += OsProjectRules.DriverPersonYears(design, hardware);
                if (!isaLanguages.ContainsKey(hardware.CpuFamily))
                {
                    if (supportsLanguage == null) return false;
                    var added = TechCoverage.Assign(previous.PrimaryLanguageId, previous.ReserveLanguageIds,
                        new[] { hardware.CpuFamily }, supportsLanguage, _ => 0);
                    if (!added.TryGetValue(hardware.CpuFamily, out string language)) return false;
                    effort += proposal.PersonYears * (isaLanguages.ContainsValue(language) ? .16 : .71);
                    isaLanguages.Add(hardware.CpuFamily, language);
                }
            }
        }
        return ValidBudget(effort, proposal.CostPerPersonYear);
    }

    public bool TryStartMajorVersion(string companyId, string productId, string workId, OsVersionProposal proposal,
        Func<string, string, bool> supportsLanguage = null)
    {
        if (!TryQuoteMajorVersion(companyId, productId, workId, proposal, supportsLanguage, out double effort, out var isaLanguages)) return false;
        var product = FindProduct(productId);
        FollowUps.Add(new OsFollowUpProject
        {
            Id = workId, CompanyId = companyId, ProductId = productId, Kind = OsWorkKind.MajorVersion,
            BaseMajorVersion = product.LatestVersion.Major, Version = proposal, IsaLanguages = isaLanguages,
            RequiredPersonYears = effort, CostPerPersonYear = proposal.CostPerPersonYear
        });
        return true;
    }

    public bool TryStartDriver(string companyId, string productId, int major, string workId, string hardwareId,
        string hardwareMakerId, OsDriverSource source, double quality, double personYears, double costPerPersonYear)
    {
        return TryStartDriver(companyId, productId, major, workId, hardwareId, hardwareMakerId, source,
            quality, personYears, costPerPersonYear, null);
    }

    internal bool TryStartDriver(string companyId, string productId, int major, string workId, string hardwareId,
        string hardwareMakerId, OsDriverSource source, double quality, double personYears, double costPerPersonYear, OsHardwareTarget target)
    {
        var product = FindProduct(productId);
        var version = product?.FindVersion(major);
        if (version == null || version.SupportEndedMonth.HasValue || !ValidId(companyId) || !ValidId(hardwareId) ||
            version.Design != null && target == null ||
            target != null && (target.Id != hardwareId || !product.CanAdaptToHardware(target, major)) ||
            !CanAddWork(workId) || !ValidBudget(personYears, costPerPersonYear) || !OsQuality.IsScore(quality) ||
            !Enum.IsDefined(source) || companyId != (source == OsDriverSource.SystemAuthor ? product.CompanyId : hardwareMakerId) ||
            FollowUps.Any(work => work.ProductId == productId && work.BaseMajorVersion == major && work.Driver?.HardwareId == hardwareId)) return false;
        FollowUps.Add(new OsFollowUpProject
        {
            Id = workId, CompanyId = companyId, ProductId = productId, BaseMajorVersion = major, Kind = OsWorkKind.Driver,
            Driver = new(hardwareId, companyId, source, quality), DriverTarget = target, RequiredPersonYears = personYears, CostPerPersonYear = costPerPersonYear
        });
        return true;
    }

    public bool TryStartCompatibilityLayer(string companyId, string productId, int major, string workId,
        string targetOsId, double personYears, double costPerPersonYear, Func<string, bool> isIndustryAvailable = null, int? targetMajor = null)
    {
        if (!ValidBudget(personYears, costPerPersonYear) || !CanStartCompatibility(companyId, productId, major, workId,
            targetOsId, targetMajor, isIndustryAvailable)) return false;
        FollowUps.Add(new OsFollowUpProject
        {
            Id = workId, CompanyId = companyId, ProductId = productId, BaseMajorVersion = major, Kind = OsWorkKind.CompatibilityLayer,
            CompatibilityTargetId = targetOsId, CompatibilityTargetMajor = targetMajor ?? FindProduct(targetOsId)?.LatestVersion?.Major ?? 0,
            RequiredPersonYears = personYears, CostPerPersonYear = costPerPersonYear
        });
        return true;
    }

    public bool ConfigureMaintenance(string companyId, string productId, int major, OsMaintenanceTerms terms)
    {
        var product = FindProduct(productId);
        var version = product?.FindVersion(major);
        if (version == null || product.CompanyId != companyId || version.SupportEndedMonth.HasValue || terms?.Valid != true) return false;
        version.Maintenance = terms;
        return true;
    }

    internal bool CanScheduleSupportEnd(string companyId, string productId, int major, int month, int? dueMonth) =>
        FindProduct(productId) is { } product && product.CompanyId == companyId &&
        product.FindVersion(major) is { SupportEndedMonth: null } version && month >= version.ReleasedMonth &&
        (!dueMonth.HasValue || dueMonth.Value > month && NetworkHonorsCompatibility(productId, dueMonth.Value)) &&
        DueHonorsEnterpriseContracts(productId, major, dueMonth);

    internal bool ScheduleSupportEnd(string companyId, string productId, int major, int month, int? dueMonth)
    {
        if (!CanScheduleSupportEnd(companyId, productId, major, month, dueMonth)) return false;
        var version = FindProduct(productId).FindVersion(major);
        if (version.ScheduledSupportEndMonth != dueMonth && dueMonth is int due)
            Events.Add(new(OsEventKind.SupportEndScheduled, productId, companyId, major, month,
                due.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        version.ScheduledSupportEndMonth = dueMonth;
        return true;
    }

    public bool StopSupport(string companyId, string productId, int major, int month)
    {
        var product = FindProduct(productId);
        var version = product?.FindVersion(major);
        if (version == null || product.CompanyId != companyId || version.SupportEndedMonth.HasValue ||
            month < version.ReleasedMonth || !NetworkHonorsCompatibility(productId, month) ||
            !DueHonorsEnterpriseContracts(productId, major, month)) return false;
        version.ScheduledSupportEndMonth = null;
        version.SupportEndedMonth = month;
        version.CompatibilityReputationLoss = version.Maintenance?.EndOfSupportCompatibilityLoss ?? 0;
        FollowUps.RemoveAll(work => work.ProductId == productId && work.BaseMajorVersion == major);
        Events.Add(new(OsEventKind.SupportEnded, productId, companyId, major, month));
        return true;
    }

    public bool SetLicense(string companyId, string productId, OsLicenseTerms terms)
    {
        var product = FindProduct(productId);
        if (product == null || product.CompanyId != companyId || terms?.Valid != true) return false;
        product.License = terms;
        return true;
    }

    private bool CanAddWork(string id) => ValidId(id) && !FollowUps.Any(work => work.Id == id);
    private static bool ValidId(string id) => !string.IsNullOrWhiteSpace(id);
    private static bool ValidBudget(double years, double price) => OsProjectRules.IsPositive(years) &&
        OsProjectRules.IsPositive(price) && double.IsFinite(years * price);
}
