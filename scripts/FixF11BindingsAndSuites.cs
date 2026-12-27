using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    public FixF11Quote PreviewPlayerLanguageBinding(string language, string engineVersion, string target) =>
        F11PreviewBinding(ProductResearchCompany, language, engineVersion, target);

    private FixF11Quote F11PreviewBinding(string company, string language, string engineVersion, string target)
    {
        int year = CalendarYearAt(GameMonth);
        var catalog = TechHistoryCatalog.Current;
        if (string.IsNullOrWhiteSpace(language) || string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(engineVersion))
            return new(0, F11Unavailable);
        string profile = LanguageResearchSupplement.SystemProfile(language);
        int major = F11CompanyMajor(company, language);
        var technical = PublishedEngineTechnical(engineVersion);
        int targetMajor = EngineSystemMajor(target);
        bool opening = engineVersion != "asm_direct" && TechAvailability.IsOpeningEngineVersionAvailable(engineVersion);
        if ((!opening && technical == null) ||
            !F11LanguageEntitled(company, language) || !IsLanguageTargetLicensed(company, language, target) ||
            !RivalSoftwareCanUse(company, target, language) ||
            !TechAvailability.IsSystemDeployedBy(company, target) ||
            LanguageResearch.Supplement.QueryLanguageSystem(language, target, year, profile) != TechSupportStatus.Supported ||
            (technical != null
                ? !CanUseEngineExport(technical, target, targetMajor) || EngineExportImplementation(technical, target, targetMajor) == language
                : catalog.QueryRuntimeEngineSystem(engineVersion, target, profile) != TechSupportStatus.Supported ||
                    catalog.EngineSystemEdges.Any(edge => edge.EngineVersionId == engineVersion && edge.SystemId == target && edge.Requirement == "licensed_sdk") ||
                    catalog.QueryRuntimeSupport(language, engineVersion, target, profile) == TechSupportStatus.Supported) ||
            F11Commerce.Bindings.Any(row => row.Company == company && row.Language == language && row.EngineVersion == engineVersion &&
                row.Target == target && row.Major == major))
            return new(0, F11Unavailable);
        return F11OperatingQuote(company, FixF11Balance.Current.BindingCostPayroll) with
        { ReadyMonth = GameMonth + FixF11Balance.Current.BindingMonths, Major = major };
    }

    private bool F11StartBinding(string company, string language, string engineVersion, string target)
    {
        var quote = F11PreviewBinding(company, language, engineVersion, target);
        if (!quote.Allowed || !F11Pay(company, quote.Cost)) return false;
        F11Commerce.Bindings.Add(new(language, engineVersion, target, company, quote.ReadyMonth, quote.Major));
        return true;
    }

    public bool TryStartPlayerLanguageBinding(string language, string engineVersion, string target) =>
        CanStartPlayerProductResearch && F11StartBinding(ProductResearchCompany, language, engineVersion, target);

    internal bool F11HasBinding(string company, string language, string engineVersion, string target = null) =>
        engineVersion != null && F11Commerce.Bindings.Any(row => row.Company == company && row.Language == language && row.EngineVersion == engineVersion &&
            (target == null || row.Target == target) && row.CompletedMonth <= GameMonth && row.Major == F11CompanyMajor(company, language));

    public FixF11Quote PreviewPlayerDevelopmentSuite(string implementationLanguage, string target, bool debugger, bool buildTool,
        bool versionControl) => F11PreviewDevelopmentSuite(ProductResearchCompany, implementationLanguage, target, debugger, buildTool, versionControl);

    private FixF11Quote F11PreviewDevelopmentSuite(string company, string language, string target, bool debugger, bool buildTool, bool versionControl)
    {
        int year = CalendarYearAt(GameMonth);
        var research = LanguageResearch.Supplement;
        if (!(debugger || buildTool || versionControl) || !F11LanguageEntitled(company, language) ||
            !RivalSoftwareCanUse(company, target, language) || research.QueryLanguageSystem(language, target, year) != TechSupportStatus.Supported ||
            debugger && !research.HasCompletedTool(language, LanguageToolComponent.Debugger) && TechHistoryCatalog.Current.FindLanguage(language) == null)
            return new(0, F11Unavailable);
        int components = (debugger ? 1 : 0) + (buildTool ? 1 : 0) + (versionControl ? 1 : 0);
        return F11OperatingQuote(company, components * FixF11Balance.Current.SuiteIntegrationPayroll) with { Major = F11CompanyMajor(company, language) };
    }

    internal bool TryConfigurePlayerDevelopmentSuite(SoftwareProject draft, bool debugger, bool buildTool, bool versionControl)
    {
        if (draft?.ProductLine is not { } line || draft.LaunchDay != 0 || draft.Progress > 0 || draft == _software.Current ||
            !PreviewPlayerDevelopmentSuite(line.LanguageId, line.Targets.FirstOrDefault()?.SystemId, debugger, buildTool, versionControl).Allowed)
            return false;
        line.Tool = SoftwareTool.IntegratedEnvironment;
        line.F11Debugger = debugger;
        line.F11BuildTool = buildTool;
        line.F11VersionControl = versionControl;
        return true;
    }

    internal static double F11SuiteValue(SoftwareRelease release)
    {
        if (release.Plan.ProductLine is not { Tool: SoftwareTool.IntegratedEnvironment } line) return 1;
        int components = (line.F11Debugger ? 1 : 0) + (line.F11BuildTool ? 1 : 0) + (line.F11VersionControl ? 1 : 0);
        int targets = Math.Max(0, release.ProductLine.SupportedSystems.Count - 1);
        var rules = FixF11Balance.Current;
        return 1 + components * rules.SuiteComponentPricePremium + targets * rules.SuiteAdditionalTargetPricePremium;
    }

    private FixF11Quote F11SoftwareToolQuote(string company, SoftwareLinePlan line) =>
        F11SoftwareToolQuote(company, line, line.Targets.Concat(line.IndependentPorts.Select(port => port.System)));

    private FixF11Quote F11SoftwareToolQuote(string company, SoftwareLinePlan line, IEnumerable<SoftwareSystemSupport> systems)
    {
        decimal cost = 0;
        bool suite = line.Tool == SoftwareTool.IntegratedEnvironment;
        var builds = systems.Distinct().ToArray();
        if (suite || line.Tool == SoftwareTool.Debugger)
            foreach (var target in builds)
            {
                var quote = F11PreviewDevelopmentSuite(company, SoftwareProductLine.DevelopmentLanguage(line, target), target.SystemId,
                    !suite || line.F11Debugger, suite && line.F11BuildTool, suite && line.F11VersionControl);
                cost += quote.Cost;
                if (!quote.Allowed) return quote with { Cost = cost };
            }
        if (line.B04ClientLanguages != null)
        {
            var targets = B04QuoteToolTargets(company, line, builds);
            cost += targets.Cost;
            if (!targets.Allowed) return targets with { Cost = cost };
        }
        return new(cost, F11CanPay(company, cost) ? null : F11Funds);
    }
}
