using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;

public sealed partial class OsProjectState
{
    [JsonInclude] public Dictionary<string, int> LastInstallMonth { get; private set; } = new(StringComparer.Ordinal);
    [JsonInclude] public Dictionary<string, HashSet<string>> InstallBatches { get; private set; } = new(StringComparer.Ordinal);

    public bool AdvanceCompanyMonth(string companyId, int month, Func<OsWorkRequest, double> allocatePersonYears,
        Func<OsWorkRequest, double, bool> trySpend, Func<OsProduct, bool> tryPublish)
    {
        if (!ValidId(companyId) || month < 0 || allocatePersonYears == null || trySpend == null || tryPublish == null ||
            (LastCompanyMonth.TryGetValue(companyId, out int previousMonth) && month <= previousMonth)) return false;

        var owned = Products.Where(product => product.CompanyId == companyId).ToArray();
        foreach (var product in owned) EnsureMaintenance(product);
        var maintained = owned
            .SelectMany(product => product.Versions.Select(version => (Product: product, Version: version))).ToArray();

        // End support before paying for maintenance or advancing work on that version.
        foreach (var (product, version) in maintained)
            if (version.ScheduledSupportEndMonth is int due && due <= month)
                StopSupport(companyId, product.Id, version.Major, due);

        foreach (var entry in maintained) MaintainVersion(entry.Product, entry.Version, month, allocatePersonYears, trySpend);

        foreach (var project in Projects.Where(item => item.CompanyId == companyId && item.Status == OsProjectStatus.InDevelopment).ToArray())
        {
            var request = new OsWorkRequest(companyId, project.Id, project.Id, OsWorkKind.InitialRelease,
                project.RequiredPersonYears - project.CompletedPersonYears, project.CostPerPersonYear);
            if (month > project.LastProgressMonth)
            {
                project.CompletedPersonYears += ApplyWork(request, allocatePersonYears, trySpend);
                project.LastProgressMonth = month;
            }
            if (!Complete(project.CompletedPersonYears, project.RequiredPersonYears)) continue;
            project.CompletedPersonYears = project.RequiredPersonYears;
            var version = new OsVersion
            {
                Major = 1, ReleasedMonth = month, Quality = project.Quality, Hardware = project.Targets.ToList(),
                Design = project.Design, PrimaryLanguageId = project.PrimaryLanguageId,
                ReserveLanguageIds = project.ReserveLanguageIds?.ToArray(),
                IsaLanguages = project.IsaLanguages == null ? null : new(project.IsaLanguages, StringComparer.Ordinal),
                Drivers = project.Design == null ? new() : project.Targets.Select(hardware =>
                    new OsDriver(hardware.Id, companyId, OsDriverSource.SystemAuthor, project.Quality.Stability)).ToList(),
                Maintenance = project.Maintenance ?? DefaultPlayerMaintenance(project.RequiredPersonYears, project.CostPerPersonYear)
            };
            if (project.CompatibilityTargetId != null) version.CompatibilityLayers.Add(new(project.CompatibilityTargetId, month, project.CompatibilityTargetMajor));
            var product = new OsProduct
            {
                Id = project.Id, CompanyId = companyId, Name = project.Name,
                Architecture = project.Architecture, License = project.License, Versions = new() { version },
                GraphicalInterface = project.GraphicalInterface, UsesHardwareProfile = project.UsesHardwareProfile
            };
            if (!tryPublish(product)) continue;
            Products.Add(product);
            project.Status = OsProjectStatus.Published;
            Events.Add(new(OsEventKind.Released, product.Id, companyId, 1, month));
            if (project.CompatibilityTargetId != null) RecordCompatibilityThreat(product, 1, project.CompatibilityTargetId, month);
        }

        foreach (var work in FollowUps.Where(item => item.CompanyId == companyId).ToArray())
        {
            if (month <= work.LastProgressMonth) continue;
            var request = new OsWorkRequest(companyId, work.ProductId, work.Id, work.Kind,
                work.RequiredPersonYears - work.CompletedPersonYears, work.CostPerPersonYear);
            work.CompletedPersonYears += ApplyWork(request, allocatePersonYears, trySpend);
            work.LastProgressMonth = month;
            if (!Complete(work.CompletedPersonYears, work.RequiredPersonYears)) continue;
            FinishFollowUp(work, month);
            FollowUps.Remove(work);
        }

        LastCompanyMonth[companyId] = month;
        return true;
    }

    // 1% of the first release effort per month; these are provisional lifecycle tuning values.
    internal static OsMaintenanceTerms DefaultPlayerMaintenance(double releaseYears, double yearCost) =>
        new(Math.Max(FixF12OsRules.Balance.MinimumMaintenanceYears, releaseYears * FixF12OsRules.Balance.MaintenanceShare),
            yearCost, FixF12OsRules.Balance.MissedPatchReputationLoss, FixF12OsRules.Balance.EndSupportCompatibilityLoss);

    private static bool Complete(double completed, double required) => completed >= required || required - completed <= required * 1e-12;

    private static double ApplyWork(OsWorkRequest request, Func<OsWorkRequest, double> allocate,
        Func<OsWorkRequest, double, bool> trySpend)
    {
        if (request.RequestedPersonYears <= 0) return 0;
        double allocated = allocate(request);
        if (!OsProjectRules.IsPositive(allocated)) return 0;
        double work = Math.Min(allocated, request.RequestedPersonYears);
        return trySpend(request, work) ? work : 0;
    }

    private void FinishFollowUp(OsFollowUpProject work, int month)
    {
        var product = FindProduct(work.ProductId);
        var version = product.FindVersion(work.BaseMajorVersion);
        switch (work.Kind)
        {
            case OsWorkKind.MajorVersion:
                var proposal = work.Version;
                var hardware = version.Hardware.ToList();
                if (proposal.NewHardware != null) hardware.Add(proposal.NewHardware);
                var drivers = !proposal.StartsNewAbi ? version.Drivers.ToList() : version.Drivers.Where(driver =>
                    version.Design != null && driver.Source == OsDriverSource.SystemAuthor).ToList();
                if (version.Design != null && proposal.NewHardware is { } newTarget)
                    drivers.Add(new(newTarget.Id, product.CompanyId, OsDriverSource.SystemAuthor, proposal.Quality.Stability));
                var next = new OsVersion
                {
                    SoftwareToolPermission = version.SoftwareToolPermission,
                    DriverDocumentationOpen = version.DriverDocumentationOpen,
                    Major = version.Major + 1, DevelopmentWorkId = work.Id, ReleasedMonth = month, Focus = proposal.Focus,
                    Quality = proposal.Quality, Hardware = hardware, Drivers = drivers,
                    Design = version.Design, PrimaryLanguageId = version.PrimaryLanguageId,
                    ReserveLanguageIds = version.ReserveLanguageIds?.ToArray(),
                    IsaLanguages = work.IsaLanguages == null ? null : new(work.IsaLanguages, StringComparer.Ordinal),
                    CompatibilityLayers = new(),
                    AbiParent = proposal.StartsNewAbi ? null : version.Major, Maintenance = version.Maintenance,
                    CommercialOffer = version.CommercialOffer, StoreTerms = version.StoreTerms,
                    CertificationPolicy = version.CertificationPolicy,
                    DriverCertificates = proposal.StartsNewAbi ? new() : version.DriverCertificates.ToList()
                };
                product.Versions.Add(next);
                Events.Add(new(OsEventKind.MajorVersionReleased, product.Id, product.CompanyId, next.Major, month));
                break;
            case OsWorkKind.Driver:
                if (work.DriverTarget is { } target)
                {
                    if (!product.CanAdaptToHardware(target, version.Major)) break;
                    if (!product.SupportsHardware(target.Id, version.Major))
                        version.Hardware.Add(target with { RequiresCertifiedDriver = work.Driver.Source == OsDriverSource.HardwareMaker });
                }
                version.DriverCertificates.RemoveAll(certificate => certificate.HardwareId == work.Driver.HardwareId);
                version.Drivers.RemoveAll(driver => driver.HardwareId == work.Driver.HardwareId);
                version.Drivers.Add(work.Driver);
                break;
            case OsWorkKind.CompatibilityLayer:
                version.CompatibilityLayers.Add(new(work.CompatibilityTargetId, month, work.CompatibilityTargetMajor)
                { Mode = work.RuntimeMode, Qualifications = work.RuntimeQualifications });
                RecordCompatibilityThreat(product, version.Major, work.CompatibilityTargetId, month);
                break;
            case OsWorkKind.EngineExport:
                version.EngineExports.Add(work.EngineExport);
                break;
        }
    }

    private void RecordCompatibilityThreat(OsProduct product, int major, string targetOsId, int month) =>
        Events.Add(new(OsEventKind.CompatibilityThreat, targetOsId, FindProduct(targetOsId)?.CompanyId, major, month, product.Id));

    private void MaintainVersion(OsProduct product, OsVersion version, int month, Func<OsWorkRequest, double> allocate,
        Func<OsWorkRequest, double, bool> trySpend)
    {
        if (version.Maintenance is not { } terms || version.SupportEndedMonth.HasValue || month <= version.LastMaintenanceMonth) return;
        var request = new OsWorkRequest(product.CompanyId, product.Id, version.Major.ToString(CultureInfo.InvariantCulture),
            OsWorkKind.Maintenance, terms.MonthlyPersonYears, terms.CostPerPersonYear);
        // A patch consumes a full month of planned maintenance; a partial assignment is insufficient.
        double capacity = allocate(request);
        var balance = FixF12OsRules.Balance;
        if (double.IsFinite(capacity) && capacity >= terms.MonthlyPersonYears && trySpend(request, terms.MonthlyPersonYears))
        {
            version.Patch++;
            var release = ReleaseProject(product);
            double baseline = release == null ? terms.MonthlyPersonYears :
                DefaultPlayerMaintenance(release.RequiredPersonYears, release.CostPerPersonYear).MonthlyPersonYears;
            double extra = Math.Max(0, terms.MonthlyPersonYears / baseline - 1);
            version.SecurityExposure = Math.Max(0, version.SecurityExposure - balance.SecurityRecoveryPerPatch * (1 + extra));
        }
        else
        {
            version.SecurityExposure = Math.Min(balance.SecurityExposureLimit, version.SecurityExposure + balance.SecurityExposurePerMonth);
            product.Reputation = Math.Max(0, product.Reputation - terms.MonthlyReputationLoss);
        }
        version.LastMaintenanceMonth = month;
    }

    public bool CanDistribute(string osId, int majorVersion, string hardwareId, string companyId, OsDistributionChannel channel)
    {
        var product = FindProduct(osId);
        return product?.FindVersion(majorVersion) is { OnSale: true } version && product.HasReadyHardwareTarget(hardwareId, majorVersion) &&
            ValidId(companyId) && product.ChannelFee(version, channel, companyId).HasValue;
    }

    public bool RecordInstallBatch(string osId, int majorVersion, string hardwareId, int month, string shipmentId,
        string companyId, OsDistributionChannel channel, long units, out double royalties,
        Func<double, bool> authorizePayment = null, double? agreedUnitFee = null, bool mandatoryAccess = false) =>
        RecordInstallBatch(osId, majorVersion, hardwareId, month, shipmentId, companyId, channel, units, out royalties,
            authorizePayment, agreedUnitFee, mandatoryAccess, null);

    internal bool RecordInstallBatch(string osId, int majorVersion, string hardwareId, int month, string shipmentId,
        string companyId, OsDistributionChannel channel, long units, out double royalties,
        Func<double, bool> authorizePayment, double? agreedUnitFee, bool mandatoryAccess, string marketKey)
    {
        royalties = 0;
        var contract = channel == OsDistributionChannel.Oem ? FindOemAgreement(osId, majorVersion, hardwareId, companyId, month, marketKey) : null;
        if (!ValidId(shipmentId) || units <= 0) return false;
        var product = FindProduct(osId);
        if (!CanDistribute(osId, majorVersion, hardwareId, companyId, channel) &&
            !(contract != null && product?.HasReadyHardwareTarget(hardwareId, majorVersion) == true) &&
            !(mandatoryAccess && channel == OsDistributionChannel.Oem && ValidId(companyId) &&
                product?.HasReadyHardwareTarget(hardwareId, majorVersion) == true &&
                (marketKey != null || product.FindVersion(majorVersion) is { SupportEndedMonth: null }))) return false;
        if (month < product.FindVersion(majorVersion).ReleasedMonth ||
            (LastInstallMonth.TryGetValue(osId, out int lastMonth) && month < lastMonth)) return false;
        string batchKey = FormattableString.Invariant($"{majorVersion}/{companyId.Length}:{companyId}/{hardwareId.Length}:{hardwareId}/{shipmentId}");
        if (lastMonth == month && InstallBatches.TryGetValue(osId, out var batches) && batches.Contains(batchKey)) return false;
        product.InstallsByHardware.TryGetValue(hardwareId, out long previous);
        if (long.MaxValue - previous < units) return false;
        double revenue = (contract?.UnitFee ?? agreedUnitFee ?? product.ChannelFee(product.FindVersion(majorVersion), channel, companyId) ?? 0) * units;
        if (!double.IsFinite(revenue) || revenue < 0 || authorizePayment != null && !authorizePayment(revenue)) return false;
        if (lastMonth != month || !InstallBatches.ContainsKey(osId)) InstallBatches[osId] = new(StringComparer.Ordinal);
        InstallBatches[osId].Add(batchKey);
        LastInstallMonth[osId] = month;
        product.InstallsByHardware[hardwareId] = previous + units;
        royalties = revenue;
        return true;
    }
}
