using System;
using System.Linq;

public sealed record ProductToolchainDeploymentQuote(decimal Cost, int ReadyMonth, string DisabledReasonKey = null)
{
    public bool CanDeploy => DisabledReasonKey == null;
    public string DisabledReason => CanDeploy ? null : Loc.Tr(DisabledReasonKey);
}

public partial class GameManager
{
    public ProductToolchainDeploymentQuote PreviewSoftwareLanguageDeployment(string languageId) =>
        PreviewLanguageDeployment(ProductResearchCompany, languageId,
            (decimal)Math.Max(0, _res.Money));

    public bool TryDeploySoftwareLanguage(string languageId) => PreviewSoftwareLanguageDeployment(languageId).CanDeploy &&
        TryDeployPlayerLanguage(languageId);

    public ProductToolchainDeploymentQuote PreviewSoftwareSystemDeployment(string systemId) =>
        PreviewPlayerVersionedSoftwareDeployment(new(systemId, SystemSdkTarget(systemId)?.Version ?? 0));

    private ProductToolchainDeploymentQuote PreviewPlayerVersionedSoftwareDeployment(SoftwareSystemSupport route) =>
        B05PreviewSoftwareDeployment(ProductResearchCompany, route, SoftwareTrainingPayroll(null), _res.AvailableForBank(decimal.MaxValue), null);

    public bool TryDeploySoftwareSystem(string systemId) =>
        TryDeployPlayerVersionedSoftware(new(systemId, SystemSdkTarget(systemId)?.Version ?? 0));

    private bool TryDeployPlayerVersionedSoftware(SoftwareSystemSupport route)
    {
        if (!PreviewPlayerVersionedSoftwareDeployment(route).CanDeploy) return false;
        var target = SystemSdkTarget(route.SystemId, route.MajorVersion);
        if (!HasSoftwarePlatformSdk(ProductResearchCompany, route) &&
            !TryBuyPlatformSdk(PreviewPlatformSdk(ProductResearchCompany, target))) return false;
        var deployment = PreviewVersionedSystemDeployment(ProductResearchCompany, route.SystemId, SoftwareTrainingPayroll(null),
            _res.AvailableForBank(decimal.MaxValue), route.MajorVersion);
        return DeploySoftwareSystem(ProductResearchCompany, route.SystemId, deployment,
            fee => _res.PostExactCorporateCash(-fee, "software", "industry.tech.toolchain"));
    }

    private decimal SoftwareTrainingPayroll(AIStudio studio) => studio == null
        ? SoftwareLeadRoster().Where(employee => !employee.IsFounder).Sum(employee => (decimal)employee.Salary)
        : RivalResearchRoster(studio, TalentMarketDomain.Software).Sum(employee => (decimal)employee.Salary);

    private ProductToolchainDeploymentQuote PreviewLanguageDeployment(string companyId, string id, decimal balance)
    {
        if (!TechAvailability.IsLanguageAvailable(id)) return new(0, GameMonth, "newgame.tech.unpublished");
        if (!F11LanguageAllowed(companyId, id))
            return new(0, GameMonth, "newgame.tech.sdk");
        if (F11LanguageEntitled(companyId, id)) return new(0, GameMonth);
        if (TechAvailability.GetLanguageReadyMonth(companyId, id) is int pending && pending > TechAvailability.Month)
            return new(0, pending, "newgame.tech.training");
        var quote = F11PreviewDeployment(companyId, id);
        return new(quote.Cost, quote.ReadyMonth, quote.ReasonKey ?? (quote.Cost <= balance ? null : "ui.insufficient_funds"));
    }

    private ProductToolchainDeploymentQuote PreviewSystemDeployment(string companyId, string id, decimal payroll, decimal balance) =>
        PreviewVersionedSystemDeployment(companyId, id, payroll, balance, null);

    private ProductToolchainDeploymentQuote PreviewVersionedSystemDeployment(string companyId, string id, decimal payroll, decimal balance, int? major,
        SoftwareQuoteLookups lookups = null
#if DEBUG
        , SoftwareQuoteDiagnostics diagnostics = null
#endif
        )
    {
#if DEBUG
        using var preview = diagnostics?.Measure("SoftwareQuote.Setup.DeploymentPreview") ?? default;
#endif
        if (!TechAvailability.IsSystemAvailable(id)) return new(0, GameMonth, "newgame.tech.unpublished");
        var system = lookups == null ? OsProjects.FindProduct(id) : lookups.Product(id);
        string publisher = TechAvailability.GetSystemPublisher(id);
        var version = system?.FindVersion(major);
        if (system != null && (version == null || version.ReleasedMonth > GameMonth || version.SupportEndedMonth <= GameMonth))
            return new(0, GameMonth, "newgame.tech.unverified");
        bool licensed;
#if DEBUG
        using (diagnostics?.Measure("SoftwareQuote.Setup.DeploymentLicense") ?? default)
#endif
            licensed = system != null ? B06OsLicenseAllowed(system, version, companyId, GameMonth, null, lookups
#if DEBUG
                , diagnostics
#endif
                ) :
                PreviewHistoricalSystemLicense(companyId, id, publisher, lookups
#if DEBUG
                    , diagnostics
#endif
                );
        if (!licensed)
            return new(0, GameMonth, "newgame.tech.sdk");
        if (TechAvailability.IsSystemDeployedBy(companyId, id)) return new(0, GameMonth);
        // Catalog-only targets use the existing free tool bundle. Third-party systems require SDK integration labor.
        decimal cost = publisher == null || publisher == companyId ? 0m : payroll / 2m;
        return new(cost, GameMonth, cost <= balance ? null : "ui.insufficient_funds");
    }

    private bool PreviewHistoricalSystemLicense(string company, string system, string publisher, SoftwareQuoteLookups lookups
#if DEBUG
        , SoftwareQuoteDiagnostics diagnostics
#endif
        )
    {
        if (lookups == null) return RivalResearchLicenseAllowed(publisher, PressureProductKind.System, system, company);
        if (publisher == null || publisher == company) return true;
        PressureMarketKey market;
#if DEBUG
        using (diagnostics?.Measure("SoftwareQuote.Setup.LicenseBuyer") ?? default)
#endif
            market = lookups.HistoricalSystemMarket(company);
        var product = new PressureProduct(publisher, PressureProductKind.System, system);
#if DEBUG
        using var ruleTiming = diagnostics?.Measure("SoftwareQuote.Setup.PressureRules") ?? default;
#endif
        return Pressure.B09GetEffects(product, company, GameMonth, market, null, orderedRules: lookups.Rules(product, company)).CanLicense;
    }

    private bool DeploySoftwareSystem(string companyId, string id, ProductToolchainDeploymentQuote quote, Func<decimal, bool> pay) =>
        quote.CanDeploy && (TechAvailability.IsSystemDeployedBy(companyId, id) ||
            (quote.Cost == 0 || pay(quote.Cost)) && TechAvailability.RecordSystemDeployment(companyId, id));
}
