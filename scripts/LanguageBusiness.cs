#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

public sealed record LanguageEcosystemVersion(int Major, int Minor, int? SupportUntil);

public sealed record LanguageBusinessOptions(
    bool OpenSpecification = false, bool OpenSourceCompiler = false, bool CommercialCompiler = false,
    bool IntegratedEnvironment = false, bool EnterpriseSupport = false, bool RuntimeLicense = false,
    string? ExclusiveSystemId = null);

public sealed record LanguageEcosystemSnapshot(
    string LanguageId, string? Publisher, LanguageBusinessOptions Options, FixF11License License,
    int Major, int Minor, int Compiler, int StandardLibrary, int ThirdPartyLibraries, int DeveloperTools,
    int Documentation, int Community, decimal CompatibleLicensing, int AdoptingCompanies,
    decimal MonthlyMaintenance, bool MaintenanceFunded, int? ExclusiveUntilMonth,
    IReadOnlyList<LanguageEcosystemVersion> Versions);

public sealed record LanguageBusinessQuote(decimal Cost, decimal MonthlyMaintenance, decimal PlatformRevenue,
    int? ExclusiveUntilMonth, string? ReasonKey = null)
{
    public bool Allowed => ReasonKey == null;
    public string? DisabledReason => Allowed ? null : Loc.Tr(ReasonKey!);
}

internal sealed record LanguageBusinessOperation(LanguageBusinessOptions Options, string Publisher,
    string? PlatformOwner, int? ExclusiveUntilMonth, int LastMonth, bool Funded);

internal static class LanguageBusinessRules
{
    internal const int ExclusiveMonths = 24;

    internal static bool TargetAllowed(LanguageBusinessOperation? operation, string publisher, string systemId, int month) =>
        operation?.Publisher != publisher || operation.ExclusiveUntilMonth is not int end || month >= end ||
        string.Equals(operation.Options.ExclusiveSystemId, systemId, StringComparison.OrdinalIgnoreCase);

    internal static decimal SetupPayroll(LanguageBusinessOptions old, LanguageBusinessOptions next)
    {
        decimal work = 0m;
        if (next.OpenSpecification && !old.OpenSpecification) work += .50m;
        if (next.OpenSourceCompiler && !old.OpenSourceCompiler) work += 1m;
        if (next.CommercialCompiler && !old.CommercialCompiler) work += 1.5m;
        if (next.IntegratedEnvironment && !old.IntegratedEnvironment) work += 2m;
        if (next.EnterpriseSupport && !old.EnterpriseSupport) work += .50m;
        if (next.RuntimeLicense && !old.RuntimeLicense) work += 1.5m;
        return work;
    }

    internal static decimal MaintenancePayroll(LanguageBusinessOptions options) =>
        (options.OpenSpecification ? .025m : 0m) + (options.OpenSourceCompiler ? .05m : 0m) +
        (options.CommercialCompiler ? .08m : 0m) + (options.IntegratedEnvironment ? .12m : 0m) +
        (options.EnterpriseSupport ? .15m : 0m) + (options.RuntimeLicense ? .10m : 0m);

    internal static decimal CustomerPayroll(LanguageBusinessOptions options, bool activeProduct) =>
        (options.CommercialCompiler ? .035m : 0m) + (options.IntegratedEnvironment ? .045m : 0m) +
        (options.EnterpriseSupport && activeProduct ? .07m : 0m) + (options.RuntimeLicense && activeProduct ? .04m : 0m);
}

public partial class GameManager
{
    private static FixF11ToolBenefits AverageLanguageBenefits(IEnumerable<FixF11ToolBenefits> values)
    {
        var rows = values.ToArray();
        if (rows.Length == 0) return FixF11ToolBenefits.Neutral;
        return new(rows.Average(row => row.Work), rows.Average(row => row.Performance), rows.Average(row => row.Recovery))
        {
            B06DefectGeneration = rows.Average(row => row.B06DefectGeneration)
        };
    }

    public LanguageEcosystemSnapshot GetLanguageEcosystem(string languageId)
    {
        using var preview = BeginGameWizardPreview();
        languageId = CanonicalBusinessLanguage(languageId);
        if (!TechAvailability.IsLanguageAvailable(languageId))
            return new(languageId, null, new(), FixF11License.Proprietary, 0, 0, 0, 0, 0, 0, 0, 0, 0m,
                0, 0m, false, null, Array.Empty<LanguageEcosystemVersion>());
        if (languageId == "ASM")
            return new(languageId, null, new(), FixF11License.Open, 0, 0, 0, 0, 0, 0, 0, 0, 0m,
                0, 0m, false, null, Array.Empty<LanguageEcosystemVersion>());

        string publisher = TechAvailability.GetLanguagePublisher(languageId);
        var business = F11Commerce.Business(languageId);
        var operation = CurrentLanguageBusinessOperation(languageId, publisher);
        var options = CurrentLanguageBusinessOptions(operation, business);
        bool maintained = operation?.Funded == true;
        int year = CalendarYearAt(GameMonth);
        var research = LanguageResearch.Supplement;
        var latest = F11Latest(languageId);
        int adopters = TechAvailability.TrainedLanguageCompanies(languageId)
            .Count(company => LanguageBusinessCompanyOperating(company) && F11LanguageEntitled(company, languageId));
        int libraries = LanguageThirdPartyLibraries(languageId, publisher);
        double validation = research.ToolLevel(languageId, LanguageToolComponent.Optimizer, year) * 20 +
            (double)(research.FindPublishedLanguage(languageId)?.Plan?.Quality?.Reliability ?? 0m) * .25;
        int compiler = (int)Math.Clamp(30 + validation + (maintained && options.CommercialCompiler ? 12 : 0), 0, 100);
        int standard = 50 * research.ToolLevel(languageId, LanguageToolComponent.StandardLibrary, year);
        int tools = (int)Math.Clamp(30 * research.ToolLevel(languageId, LanguageToolComponent.Debugger, year) +
            .5 * B04CommercialTools(language: languageId) + (maintained && options.IntegratedEnvironment ? 20 : 0), 0, 100);
        int docs = (int)Math.Clamp((options.OpenSpecification ? 25 : 0) +
            LanguagePromotionStrength(languageId, FixF11Promotion.Documentation) * 50 +
            LanguagePromotionStrength(languageId, FixF11Promotion.Education) * 25, 0, 100);
        int community = (int)Math.Clamp(14 * Math.Log(1 + adopters) + 8 * libraries +
            LanguagePromotionStrength(languageId, FixF11Promotion.Conference) * 15 + (options.OpenSourceCompiler ? 15 : 0), 0, 100);
        var license = F11LanguageLicense(languageId, publisher);
        decimal compatibility = license == FixF11License.Proprietary ? 0 :
            (license == FixF11License.Open ? 55 : 30) + (options.OpenSpecification ? 20 : 0) + (business.Standard ? 25 : 0);
        if (options.ExclusiveSystemId != null) compatibility *= .5m;
        var versions = (business.Versions ?? new[] { latest }).Select(v => new LanguageEcosystemVersion(v.Major, v.Minor, v.SupportUntil)).ToArray();
        return new(languageId, publisher, options, license, latest.Major, latest.Minor, compiler, standard,
            Math.Min(100, libraries * 20), tools, docs, community, compatibility, adopters,
            publisher == null ? 0 : LanguageBusinessMaintenance(publisher, operation?.Options ?? new()),
            maintained, options.ExclusiveSystemId == null ? null : operation?.ExclusiveUntilMonth, versions);
    }

    public LanguageBusinessQuote PreviewPlayerLanguageBusiness(string languageId, LanguageBusinessOptions options) =>
        QuotePlayerLanguageBusiness(CanonicalBusinessLanguage(languageId), options, out _);

    private LanguageBusinessQuote QuotePlayerLanguageBusiness(string language, LanguageBusinessOptions options,
        out LanguageBusinessOperation? next)
    {
        next = null;
        var blocked = new LanguageBusinessQuote(0, 0, 0, null, F11Unavailable);
        string company = ProductResearchCompany;
        if (!CanStartPlayerProductResearch || !LanguageBusinessCompanyOperating(company) || options == null ||
            TechAvailability.GetLanguagePublisher(language) != company) return blocked;

        var business = F11Commerce.Business(language);
        var operation = CurrentLanguageBusinessOperation(language, company);
        var persisted = operation?.Options ?? new LanguageBusinessOptions();
        var current = CurrentLanguageBusinessOptions(operation, business);
        if (options.ExclusiveSystemId is { } requestedSystem)
        {
            string? canonical = TechAvailability.AvailableSystemIds.FirstOrDefault(id =>
                string.Equals(id, requestedSystem, StringComparison.OrdinalIgnoreCase));
            if (canonical == null) return blocked;
            options = options with { ExclusiveSystemId = canonical };
        }
        if (current == options || (current.OpenSpecification && !options.OpenSpecification) ||
            (persisted.OpenSourceCompiler && !options.OpenSourceCompiler) ||
            (options.OpenSourceCompiler && !options.OpenSpecification) ||
            (current.ExclusiveSystemId != null && (current.ExclusiveSystemId != options.ExclusiveSystemId ||
                options.OpenSpecification || options.OpenSourceCompiler))) return blocked;

        var research = LanguageResearch.Supplement;
        if (options.IntegratedEnvironment && !research.HasCompletedTool(language, LanguageToolComponent.Debugger) ||
            options.RuntimeLicense && !HasLanguageRuntimeTarget(language)) return blocked;

        decimal payroll = Math.Max(FixF11Balance.Current.LicenseMinimum, F11Payroll(company));
        decimal cost = decimal.Round(payroll * LanguageBusinessRules.SetupPayroll(persisted, options), 2);
        decimal monthly = LanguageBusinessMaintenance(company, options);
        decimal platformRevenue = 0m;
        string? platform = null;
        int? termEnd = null;
        if (options.ExclusiveSystemId is { } system)
        {
            platform = TechAvailability.GetSystemPublisher(system);
            if (current.ExclusiveSystemId == system)
            {
                platform = operation?.PlatformOwner;
                termEnd = operation?.ExclusiveUntilMonth;
            }
            else
            {
                int year = CalendarYearAt(GameMonth);
                if (business.Standard || options.OpenSpecification || options.OpenSourceCompiler ||
                    F11LanguageLicense(language, company) == FixF11License.Open || platform == null ||
                    ControlledResearchPublisher(company, platform) || F11Studio(platform) is not { IsOperating: true } studio ||
                    CourtFrozen(studio.Name) || OsProjects.FindProduct(system)?.LatestVersion?.SupportEndedMonth != null ||
                    !TechAvailability.IsSystemDeployedBy(platform, system) ||
                    research.QueryLanguageSystem(language, system, year) != TechSupportStatus.Supported) return blocked;

                decimal platformPayroll = F11Payroll(platform);
                if (platformPayroll <= 0) return blocked;
                platformRevenue = decimal.Round(Math.Max(FixF11Balance.Current.LicenseMinimum, platformPayroll) * 2m, 2);
                termEnd = GameMonth + LanguageBusinessRules.ExclusiveMonths;
                if (platformRevenue < cost || !F11CanPay(platform, platformRevenue))
                    return new(cost, monthly, platformRevenue, termEnd, F11Funds);
            }
        }
        if (platformRevenue == 0 && !F11CanPay(company, cost))
            return new(cost, monthly, 0, termEnd, F11Funds);

        next = new(options, company, platform, termEnd, operation?.LastMonth ?? GameMonth,
            operation?.Funded == true || LanguageBusinessRules.MaintenancePayroll(persisted) == 0);
        return new(cost, monthly, platformRevenue, termEnd);
    }

    public bool TrySetPlayerLanguageBusiness(string languageId, LanguageBusinessOptions options)
    {
        string language = CanonicalBusinessLanguage(languageId);
        var quote = QuotePlayerLanguageBusiness(language, options, out var next);
        if (!quote.Allowed || next == null) return false;
        if (quote.PlatformRevenue > 0)
        {
            // Settle the platform payment and the setup charge as one net transfer.
            decimal net = quote.PlatformRevenue - quote.Cost;
            if (next.PlatformOwner == null || !F11Pay(next.PlatformOwner, quote.PlatformRevenue, next.Publisher, net)) return false;
            B06BookLanguageLicense(next.Publisher, language, B06LanguageMarket(next.PlatformOwner), net);
        }
        else if (quote.Cost > 0 && !F11Pay(next.Publisher, quote.Cost)) return false;

        F11Commerce.Update(F11Commerce.Business(language) with { Operation = next });
        return true;
    }

    internal bool IsLanguageTargetLicensed(string company, string language, string systemId)
    {
        string publisher = TechAvailability.GetLanguagePublisher(language);
        return publisher == null || LanguageBusinessRules.TargetAllowed(
            CurrentLanguageBusinessOperation(language, publisher), publisher, systemId, GameMonth);
    }

    private bool LanguageBusinessExclusiveActive(string language, string publisher) =>
        CurrentLanguageBusinessOperation(language, publisher)?.ExclusiveUntilMonth is int end && end > GameMonth;

    private LanguageBusinessOperation? CurrentLanguageBusinessOperation(string language, string publisher)
    {
        foreach (var business in F11Commerce.Businesses)
            if (string.Equals(business.Language, language, StringComparison.OrdinalIgnoreCase))
                return business.Operation?.Publisher == publisher ? business.Operation : null;
        return null;
    }

    private LanguageBusinessOptions CurrentLanguageBusinessOptions(LanguageBusinessOperation? operation, FixF11LanguageBusiness business)
    {
        var options = operation?.Options ?? new LanguageBusinessOptions();
        return options with
        {
            OpenSpecification = options.OpenSpecification || business.Standard,
            ExclusiveSystemId = operation?.ExclusiveUntilMonth > GameMonth ? options.ExclusiveSystemId : null
        };
    }

    private string CanonicalBusinessLanguage(string? language) => TechAvailability.AvailableLanguageIds
        .FirstOrDefault(id => string.Equals(id, language, StringComparison.OrdinalIgnoreCase)) ?? language ?? string.Empty;

    private bool LanguageBusinessCompanyOperating(string company) => company == ProductResearchCompany
        ? !_gameOver && !AcquisitionCareerStopped
        : F11Studio(company) is { IsOperating: true } studio && !CourtFrozen(studio.Name);

    private decimal LanguageBusinessMaintenance(string company, LanguageBusinessOptions options) =>
        decimal.Round(Math.Max(FixF11Balance.Current.LicenseMinimum, F11Payroll(company)) *
            LanguageBusinessRules.MaintenancePayroll(options), 2);

    private bool HasLanguageRuntimeTarget(string language)
    {
        int year = CalendarYearAt(GameMonth);
        return TechAvailability.AvailableSystemIds.Any(system =>
            LanguageResearch.Supplement.QueryLanguageSystem(language, system, year) == TechSupportStatus.Supported);
    }

    private double LanguagePromotionStrength(string language, FixF11Promotion kind) => F11Commerce.Promotions
        .Where(row => row.Language == language && row.Kind == kind)
        .Select(row => Math.Clamp(1 - (GameMonth - row.Month) / (double)FixF11Balance.Current.PromotionMonths[(int)kind], 0, 1))
        .DefaultIfEmpty(0).Max();

    private int LanguageThirdPartyLibraries(string language, string publisher) => LanguageResearch.Projects
        .Where(project => project.LanguageId == language && project.CompanyId != publisher &&
            project.CompanyId != PublicOpeningLanguage &&
            project.Component == LanguageToolComponent.StandardLibrary && project.State == LanguageResearchState.Completed)
        .Select(project => project.CompanyId).Distinct(StringComparer.Ordinal).Count();

    private decimal LanguageBusinessEase(string language, string publisher)
    {
        var options = CurrentLanguageBusinessOperation(language, publisher)?.Options;
        decimal ease = LanguageResearch.Supplement.FindPublishedLanguage(language)?.Plan?.Quality?.EaseOfUse ?? 50m;
        ease += (decimal)(15 * LanguagePromotionStrength(language, FixF11Promotion.Documentation) +
            10 * LanguagePromotionStrength(language, FixF11Promotion.Education));
        if (options?.OpenSpecification == true) ease += 8;
        if (options?.OpenSourceCompiler == true) ease += 7;
        return Math.Clamp(ease, 0, 100);
    }

    private decimal LanguageBusinessAdoptionSignal(string language, FixF11LanguageBusiness business)
    {
        string publisher = TechAvailability.GetLanguagePublisher(language);
        decimal result = Math.Min(2, LanguageThirdPartyLibraries(language, publisher)) * .25m;
        var options = business.Operation?.Options;
        if (options == null || business.Operation.Publisher != publisher) return result;
        if (options.OpenSpecification) result += .4m;
        if (options.OpenSourceCompiler) result += .6m;
        if (business.Operation.Funded && (options.CommercialCompiler || options.IntegratedEnvironment)) result += .35m;
        if (business.Operation.ExclusiveUntilMonth > GameMonth) result *= .5m;
        return result;
    }

    private FixF11ToolBenefits F11TargetBenefits(string language, string target, int year)
    {
        var benefits = FixF11Research.Benefits(LanguageResearch.Supplement, language, target, year);
        if (string.IsNullOrWhiteSpace(language) || string.IsNullOrWhiteSpace(target)) return benefits;
        var business = CurrentLanguageBusinessOperation(language, TechAvailability.GetLanguagePublisher(language));
        if (business == null || LanguageResearch.Supplement.QueryLanguageSystem(language, target, year) != TechSupportStatus.Supported) return benefits;
        var options = business.Options;
        double work = options.OpenSpecification ? .02 : 0;
        if (options.OpenSourceCompiler) work += .025;
        if (business.Funded && options.IntegratedEnvironment) work += .055;
        double recovery = business.Funded && options.EnterpriseSupport ? .075 : 0;
        double performance = business.Funded && options.CommercialCompiler ? .025 : 0;
        return benefits with { Work = benefits.Work * (1 + work), Recovery = benefits.Recovery * (1 + recovery),
            Performance = benefits.Performance * (1 + performance) };
    }

    private void SettleLanguageBusinessMonth()
    {
        if (!HasIndustryCampaign) return;
        foreach (var row in F11Commerce.Businesses.Where(b => b.Operation != null).OrderBy(b => b.Language, StringComparer.Ordinal).ToArray())
        {
            var operation = row.Operation!;
            if (operation.Publisher == null || operation.LastMonth >= GameMonth ||
                TechAvailability.GetLanguagePublisher(row.Language) != operation.Publisher) continue;
            decimal maintenance = LanguageBusinessMaintenance(operation.Publisher, operation.Options);
            bool funded = LanguageBusinessCompanyOperating(operation.Publisher) &&
                (maintenance == 0 || F11Pay(operation.Publisher, maintenance));
            F11Commerce.Update(row with { Operation = operation with { LastMonth = GameMonth, Funded = funded } });
            if (funded) SellMonthlyLanguageProducts(row.Language, operation);
        }
    }

    private void SellMonthlyLanguageProducts(string language, LanguageBusinessOperation operation)
    {
        if (LanguageBusinessRules.CustomerPayroll(operation.Options, activeProduct: true) == 0) return;
        var active = _rivalProductResearch.Active.Where(project => project.Software?.ProductLine is { } line &&
                (line.LanguageId == language || line.Targets.Any(t => t.DevelopmentLanguageId == language)))
            .Select(project => project.CompanyId).ToHashSet(StringComparer.Ordinal);
        var supported = TechAvailability.AvailableSystemIds.Where(system =>
            IsLanguageTargetLicensed(operation.Publisher, language, system) &&
            LanguageResearch.Supplement.QueryLanguageSystem(language, system, CalendarYearAt(GameMonth)) == TechSupportStatus.Supported).ToArray();
        if (supported.Length == 0) return;
        foreach (string customer in TechAvailability.TrainedLanguageCompanies(language).Order(StringComparer.Ordinal))
        {
            if (customer == ProductResearchCompany || ControlledResearchPublisher(customer, operation.Publisher) ||
                !LanguageBusinessCompanyOperating(customer) || !F11LanguageEntitled(customer, language) ||
                !supported.Any(system => TechAvailability.IsSystemDeployedBy(customer, system))) continue;
            decimal price = decimal.Round(F11Payroll(customer) * LanguageBusinessRules.CustomerPayroll(operation.Options, active.Contains(customer)), 2);
            if (price > 0 && F11Pay(customer, price, operation.Publisher, price))
                B06BookLanguageLicense(operation.Publisher, language, B06LanguageMarket(customer), price);
        }
    }
}
