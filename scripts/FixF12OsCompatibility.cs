using System;
using System.Collections.Generic;
using System.Linq;

public sealed record FixF12EngineExport(string EngineVersionId, string LanguageId);

public sealed partial class OsVersion
{
    public int? AbiParent { get; init; }
    public List<FixF12EngineExport> EngineExports { get; init; } = new();
}

public sealed partial class OsFollowUpProject
{
    public int? CompatibilityTargetMajor { get; init; }
    public FixF12EngineExport EngineExport { get; init; }
}

public sealed partial class OsProduct
{
    internal IEnumerable<OsVersion> AbiVersions(int major)
    {
        var version = FindVersion(major);
        while (version != null)
        {
            yield return version;
            version = version.AbiParent is int previous && previous < version.Major ? FindVersion(previous) : null;
        }
    }
}

public sealed partial class OsProjectState
{
    internal bool CanRunApplication(string system, int major, string target, int targetMajor) =>
        B06CanRunApplication(system, major, target, targetMajor, hardwareId: null);

    internal static bool RunsTargetFamily(IEnumerable<OsHardwareTarget> runtime, OsVersion target)
    {
        if (target == null || target.Hardware.Count == 0 || target.Hardware.Any(hardware => hardware.CpuFamily == null)) return runtime.Any();
        var families = target.Hardware.Select(hardware => hardware.CpuFamily).ToHashSet(StringComparer.Ordinal);
        return runtime.Any(hardware => hardware.CpuFamily == null || families.Contains(hardware.CpuFamily));
    }

    internal bool CanStartCompatibility(string companyId, string productId, int major, string workId,
        string targetOsId, int? targetMajor, Func<string, bool> isIndustryAvailable)
    {
        var product = FindProduct(productId);
        var version = product?.FindVersion(major);
        if (version == null || version.SupportEndedMonth.HasValue || product.CompanyId != companyId || !CanAddWork(workId) ||
            !ValidId(targetOsId) || targetOsId == productId) return false;
        var target = FindProduct(targetOsId);
        int selected = targetMajor ?? target?.LatestVersion?.Major ?? 0;
        if (target == null ? selected != 0 || isIndustryAvailable?.Invoke(targetOsId) != true : target.FindVersion(selected) == null) return false;
        return RunsTargetFamily(version.Hardware, target?.FindVersion(selected)) && !CanRunApplication(productId, major, targetOsId, selected) && !FollowUps.Any(work => work.ProductId == productId &&
            work.BaseMajorVersion == major && work.CompatibilityTargetId == targetOsId &&
            (work.CompatibilityTargetMajor ?? (target == null ? 0 : 1)) == selected);
    }

    internal bool CanStartEngineExport(string companyId, string productId, int major, string workId, FixF12EngineExport export)
    {
        var product = FindProduct(productId);
        return product?.CompanyId == companyId && product.FindVersion(major) is { SupportEndedMonth: null } version &&
            version.Hardware.Count > 0 && CanAddWork(workId) &&
            !product.AbiVersions(major).Any(source => source.EngineExports.Contains(export));
    }

    internal bool TryStartEngineExport(string companyId, string productId, int major, string workId, FixF12EngineExport export,
        double years, double cost)
    {
        if (!CanStartEngineExport(companyId, productId, major, workId, export) || !ValidBudget(years, cost)) return false;
        FollowUps.Add(new() { Id = workId, ProductId = productId, CompanyId = companyId, BaseMajorVersion = major,
            Kind = OsWorkKind.EngineExport, EngineExport = export, RequiredPersonYears = years, CostPerPersonYear = cost });
        return true;
    }
}

public partial class GameManager
{
    public bool CanOsRunApplication(string system, int major, string target, int targetMajor) =>
        GetOsRuntimeCompatibility(system, major, target, targetMajor).CanRun;

    public int PreviewOsAbiApplications(string id, int major) => SoftwareSystemApplications(id, major).Count();

    private bool SoftwareCanRunOn(SoftwareRelease release, SoftwareSystemSupport target) =>
        B06SoftwareRuntime(release, target, null, GameMonth).CanRun;

    private IEnumerable<SoftwareSystemSupport> SoftwareRuntimeTargets(SoftwareRelease release)
    {
        var native = release.ProductLine.SupportedSystems;
        return native.Concat(OsProjects.Products.SelectMany(product => product.Versions.Select(version => new SoftwareSystemSupport(product.Id, version.Major)))
            .Where(target => SoftwareCanRunOn(release, target))).Distinct();
    }

    private static string CompatibilityWorkId(string os, int major, string target, int targetMajor) =>
        FormattableString.Invariant($"os-compat/{os}/{major}/{target}/{targetMajor}");

    public FixF12OsActionQuote PreviewPlayerOsCompatibility(string os, int major, string target, int targetMajor)
    {
        var quote = PreviewPlayerOsRuntimeResearch(os, major, target, targetMajor, OsRuntimeMode.CompatibilityLayer);
        return new(quote.Error, quote.Fee, quote.PersonYears);
    }

    public bool TryStartPlayerOsCompatibility(string os, int major, string target, int targetMajor) =>
        TryStartPlayerOsRuntimeResearch(os, major, target, targetMajor, OsRuntimeMode.CompatibilityLayer);

    private static string EngineExportWorkId(string os, int major, string engine, string language) =>
        FormattableString.Invariant($"os-engine/{os}/{major}/{engine}/{language}");

    private bool OsExportEngineSupports(string engine, string language, int year)
    {
        if (TechAvailability.IsOpeningEngineVersionAvailable(engine))
            return TechHistoryCatalog.Current.QueryEngineLanguage(engine, language, year) == TechSupportStatus.Supported;
        var technical = PublishedEngineTechnical(engine) ?? ResolveExternalEngine(engine)?.Technical ??
            new WizardTechnology(this).ResolveEngine(engine)?.TechnicalRelease;
        return technical?.SupportsImplementation(language) == true;
    }

    public FixF12OsActionQuote PreviewPlayerOsEngineExport(string os, int major, string engine, string language)
    {
        int year = CalendarYearAt(GameMonth);
        var product = OsProjects.FindProduct(os);
        var export = new FixF12EngineExport(engine, language);
        if (!CanStartPlayerProductResearch || string.IsNullOrWhiteSpace(engine) || string.IsNullOrWhiteSpace(language) ||
            product == null || !TechAvailability.IsSystemDeployedBy(ProductResearchCompany, os) ||
            !TechAvailability.IsLanguageDeployedBy(ProductResearchCompany, language) ||
            !OsExportEngineSupports(engine, language, year) ||
            LanguageResearch.Supplement.QueryLanguageSystem(language, os, year) != TechSupportStatus.Supported ||
            !OsProjects.CanStartEngineExport(ProductResearchCompany, os, major, EngineExportWorkId(os, major, engine, language), export))
            return new("fix.f12.unavailable");
        var version = product.FindVersion(major);
        if (!version.Hardware.Any(target => product.QualityOnHardware(target.Id, major).Performance >= FixF12OsRules.Balance.ExportPerformanceFloor))
            return new("fix.f12.hardware");
        double years = Math.Max(FixF12OsRules.Balance.ExportMinimumYears,
            PlayerOsFirstReleaseEffort(product) * FixF12OsRules.Balance.ExportEffortShare);
        return new(null, years * OsProjectRules.CostPerPersonYear((double)PlayerResearchWage()), years);
    }

    public bool TryStartPlayerOsEngineExport(string os, int major, string engine, string language)
    {
        var quote = PreviewPlayerOsEngineExport(os, major, engine, language);
        return quote.Available && OsProjects.TryStartEngineExport(ProductResearchCompany, os, major,
            EngineExportWorkId(os, major, engine, language), new(engine, language), quote.PersonYears, quote.Fee / quote.PersonYears);
    }
}
