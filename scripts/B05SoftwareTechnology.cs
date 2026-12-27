using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record B05SoftwareTechnologyQuote(decimal Cost, EnginePurchaseQuote Engine, string BlockReason);

    private B05SoftwareTechnologyQuote B05QuoteSoftwareTechnology(SoftwareLinePlan line, int seats,
        IEnumerable<SoftwareSystemSupport> routes)
    {
        var targets = routes.ToArray();
        if (targets.Any(route => !B05SoftwareSystemReady(ProductResearchCompany, route.SystemId)))
            return new(0, null, Loc.Tr("r2.b05.system_deployment"));
        if (targets.Any(target => !F11LanguageEntitled(ProductResearchCompany, SoftwareProductLine.DevelopmentLanguage(line, target)) ||
            !IsLanguageTargetLicensed(ProductResearchCompany, SoftwareProductLine.DevelopmentLanguage(line, target), target.SystemId)))
            return new(0, null, Loc.Tr(F11Unavailable));
        var tools = F11SoftwareToolQuote(ProductResearchCompany, line, targets);
        if (!tools.Allowed) return new(tools.Cost, null, tools.DisabledReason);
        var engine = IsExternalEngineId(line.EngineId) ? PreviewEnginePurchase(line.EngineId, Math.Max(1, seats)) : null;
        if (engine is { Allowed: false }) return new(tools.Cost, engine, engine.Reason);
        if (engine != null && engine.Offer.Version != line.EngineVersionId)
            return new(tools.Cost, engine, Loc.Tr("fix.f07.engine_unavailable"));
        return new(tools.Cost + (engine?.Upfront ?? 0), engine, null);
    }

    private bool B05BuySoftwareTechnology(SoftwareProject plan, B05SoftwareTechnologyQuote quote, long materials)
    {
        decimal total = quote.Cost + materials;
        if (quote.BlockReason != null || !_res.PostExactCorporateCash(-total,
                materials > 0 ? "software_production" : quote.Engine?.Upfront > 0 ? "engine_license" : "software", plan.Name.Trim()))
            return false;
        var line = plan.ProductLine;
        line.F11LanguageMajor = F11CompanyMajor(ProductResearchCompany, line.LanguageId);
        line.F07EngineDeal = ConfirmEnginePurchase(quote.Engine, plan.Name.Trim());
        return true;
    }

    private ProductToolchainDeploymentQuote B05PreviewSoftwareDeployment(string company, SoftwareSystemSupport target,
        decimal payroll, decimal cash, AIStudio studio)
    {
        var quote = PreviewVersionedSystemDeployment(company, target.SystemId, payroll, cash, target.MajorVersion);
        if (!quote.CanDeploy || HasSoftwarePlatformSdk(company, target)) return quote;
        var sdk = SoftwareSdkQuote(company, target, studio);
        decimal total = quote.Cost + sdk.Due;
        return quote with { Cost = total, DisabledReasonKey = !sdk.CanBuy ? SdkRequired : total > cash ? "ui.insufficient_funds" : null };
    }

    private bool B05SoftwareSystemReady(string company, string system)
    {
        string publisher = TechAvailability.GetSystemPublisher(system);
        return publisher == null || publisher == company || TechAvailability.IsSystemDeployedBy(company, system);
    }
}
