using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record B04ToolLanguage(string B04LanguageId, int B04Major);

internal static class B04SoftwareTools
{
    internal static IReadOnlyList<B04ToolLanguage> B04Targets(SoftwareLinePlan line) => line.B04ClientLanguages ??
        (line.Targets.Any(target => target.DevelopmentLanguageId != null) ? [] : [new(line.LanguageId, line.F11LanguageMajor)]);

    internal static bool B04Supports(SoftwareLinePlan line, B04ToolLanguage language) =>
        language == null || B04Targets(line).Contains(language);

    internal static bool B04ValidTargets(IReadOnlyList<B04ToolLanguage> languages) => languages == null ||
        (languages.Count > 0 && languages.All(row => row != null && !string.IsNullOrWhiteSpace(row.B04LanguageId) && row.B04Major > 0) &&
         languages.Distinct().Count() == languages.Count);

    internal static double B04CommercialEvidence(double approval, double adoption) =>
        100 * Math.Clamp(approval, 0, 1) * (1 - Math.Exp(-Math.Max(0, adoption)));

    internal static double B04Reputation(double baseMaturity, double commercial) =>
        baseMaturity + (100 - baseMaturity) * Math.Clamp(commercial / 100, 0, 1) * B04SoftwareBalance.B04Current.B04ToolchainWeight;
}

public partial class GameManager
{
    internal FixF11Quote B04PreviewToolLanguages(SoftwareProject draft, IReadOnlyList<B04ToolLanguage> languages)
    {
        if (!CanStartPlayerProductResearch || draft?.ProductLine is not { } line || draft.Genre != (int)SoftwareCategory.DeveloperTools ||
            draft.LaunchDay != 0 || draft.Progress > 0 || draft == _software.Current || _side.Shelf.Contains(draft) ||
            _side.Jobs.Any(job => job.ProductPlan == draft) || languages == null || !B04SoftwareTools.B04ValidTargets(languages))
            return new(0, F11Unavailable);
        var proposed = new SoftwareLinePlan { LanguageId = line.LanguageId, F11LanguageMajor = line.F11LanguageMajor,
            ReserveLanguageIds = line.ReserveLanguageIds,
            B04ClientLanguages = languages.ToList(), Targets = line.Targets, IndependentPorts = line.IndependentPorts, Tool = line.Tool,
            F11Debugger = line.F11Debugger, F11BuildTool = line.F11BuildTool, F11VersionControl = line.F11VersionControl };
        return F11SoftwareToolQuote(ProductResearchCompany, proposed);
    }

    internal bool B04ConfigureToolLanguages(SoftwareProject draft, IReadOnlyList<B04ToolLanguage> languages)
    {
        if (!B04PreviewToolLanguages(draft, languages).Allowed) return false;
        draft.ProductLine.B04ClientLanguages = languages.ToList();
        return true;
    }

    private FixF11Quote B04QuoteToolTargets(string company, SoftwareLinePlan line, IReadOnlyList<SoftwareSystemSupport> targets)
    {
        var languages = line.B04ClientLanguages;
        int year = CalendarYearAt(GameMonth);
        if (!B04SoftwareTools.B04ValidTargets(languages) || languages == null || targets.Count == 0 ||
            languages.Any(client => !TechAvailability.IsLanguageAvailable(client.B04LanguageId) ||
                client.B04Major > F11Latest(client.B04LanguageId).Major || !targets.Any(target =>
                    LanguageResearch.Supplement.QueryLanguageSystem(client.B04LanguageId, target.SystemId, year) == TechSupportStatus.Supported)))
            return new(0, F11Unavailable);
        int integrations = languages.Sum(client => targets.Count(target =>
            client != new B04ToolLanguage(SoftwareProductLine.DevelopmentLanguage(line, target), SoftwareProductLine.DevelopmentLanguageMajor(line, target)) &&
            LanguageResearch.Supplement.QueryLanguageSystem(client.B04LanguageId, target.SystemId, year) == TechSupportStatus.Supported));
        return integrations == 0 ? new(0, null) : F11OperatingQuote(company, integrations * FixF11Balance.Current.SuiteIntegrationPayroll);
    }

    private List<string> DeveloperCompaniesInRegion(string region)
    {
        var companies = _competitor?.Studios.Where(studio => studio.IsOperating && (StudioOfficeRegion(studio) ?? HomeRegion) == region)
            .Select(CompetitorAI.IndustryStudioId).ToList() ?? [];
        if (region == HomeRegion) companies.Add(ProductResearchCompany);
        return companies;
    }

    private (B04ToolLanguage Language, double Share)[] B04DeveloperLanguages(string region, string system, int year, List<string> roster = null)
    {
        var companies = roster ?? DeveloperCompaniesInRegion(region);
        var compatible = TechAvailability.AvailableLanguageIds.Where(id => LanguageResearch.Supplement.QueryLanguageSystem(id, system, year)
            == TechSupportStatus.Supported).Order(StringComparer.Ordinal).ToArray();
        var counts = new Dictionary<B04ToolLanguage, double>();
        foreach (var company in companies.Where(company => TechAvailability.IsSystemDeployedBy(company, system)))
        {
            var deployed = compatible.Where(id => id != "ASM" && TechAvailability.IsLanguageDeployedBy(company, id)).ToArray();
            if (deployed.Length == 0 && compatible.Contains("ASM")) deployed = ["ASM"];
            foreach (string id in deployed)
            {
                var key = new B04ToolLanguage(id, F11CompanyMajor(company, id));
                counts[key] = counts.GetValueOrDefault(key) + 1d / deployed.Length;
            }
        }
        if (counts.Count == 0)
            foreach (string id in compatible.Where(id => TechHistoryCatalog.Current.FindLanguage(id) != null))
                counts.Add(new(id, 1), 1);
        double total = counts.Values.Sum();
        return counts.OrderBy(row => row.Key.B04LanguageId, StringComparer.Ordinal).ThenBy(row => row.Key.B04Major)
            .Select(row => (row.Key, row.Value / total)).ToArray();
    }

    private static double B04CustomerLanguageShare(SoftwareRelease release, B04ToolLanguage language, double share,
        IReadOnlyList<(B04ToolLanguage Language, double Share)> mix)
    {
        if (language == null) return 1;
        double supported = mix.Where(row => B04SoftwareTools.B04Supports(release.Plan.ProductLine, row.Language)).Sum(row => row.Share);
        return supported > 0 ? share / supported : 0;
    }

    private double B04CommercialTools(string language = null, SoftwareSystemSupport system = null, int? month = null)
    {
        int at = month ?? GameMonth;
        return SoftwareMarketCatalog().Select(row => row.Release).Where(release =>
            release.Plan.Genre == (int)SoftwareCategory.DeveloperTools && !release.F09ServiceEnded &&
            !release.ProductLine.Retired && release.ProductLine.LaunchMonth <= at &&
            (system == null || SoftwareCanRunOn(release, system)) &&
            (language == null || B04SoftwareTools.B04Targets(release.Plan.ProductLine).Any(target => target.B04LanguageId == language)))
            .Select(release => B04SoftwareTools.B04CommercialEvidence(SoftwareMarket.CustomerApproval(release),
                F11ShowcaseValue(B04ToolUsers(release, system, at), 1, 0, CalendarYearAt(Math.Max(0, release.ProductLine.LaunchMonth)))))
            .DefaultIfEmpty(0).Max();
    }

    private static long B04ToolUsers(SoftwareRelease release, SoftwareSystemSupport system, int month)
    {
        var line = release.ProductLine;
        long retail = system == null ? (long)line.ActiveRetailUsers : line.Regions.Values.SelectMany(region => region.Systems)
            .Where(row => row.System == system).Sum(row => row.Account.Active);
        long businesses = line.Contracts.Where(contract => contract.Status == SoftwareContractStatus.Active &&
            contract.StartMonth <= month && contract.EndMonth > month && (system == null || contract.Terms.RequiredSystem == system))
            .Sum(contract => contract.Terms.Seats);
        return retail + businesses;
    }
}
