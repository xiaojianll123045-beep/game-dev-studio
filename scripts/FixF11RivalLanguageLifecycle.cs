using System;
using System.Collections.Generic;
using System.Linq;

public sealed partial class TechAvailabilityState
{
    internal IEnumerable<string> F11DeployedLanguages(string company) =>
        _languageReadyMonths.TryGetValue(company, out var languages)
            ? languages.Where(row => row.Value <= Month).Select(row => row.Key)
            : Array.Empty<string>();
}

public partial class GameManager
{
    private sealed record F11LanguagePlanning(FixF11Career Career, int Month,
        ILookup<string, string> Publications, ILookup<string, SoftwareProject> Projects,
        ILookup<string, (string Company, SoftwareProject Project)> ProjectsByLanguage);

    private F11LanguagePlanning _f11RivalPlanning;

    private F11LanguagePlanning F11RivalLanguagePlanning()
    {
        if (_f11RivalPlanning is { } existing && ReferenceEquals(existing.Career, F11Commerce) && existing.Month == GameMonth)
            return existing;

        // Only catalog and project membership are shared. Each proposal reads current rights, staff and cash.
        var publications = TechAvailability.AvailableLanguageIds.Order(StringComparer.Ordinal)
            .ToLookup(language => TechAvailability.GetLanguagePublisher(language), StringComparer.Ordinal);
        var active = _rivalProductResearch.Active.Where(row => row.Software?.ProductLine != null).ToArray();
        var projects = active.ToLookup(row => row.CompanyId, row => row.Software, StringComparer.Ordinal);
        var projectsByLanguage = active.SelectMany(row => row.Software.ProductLine.Targets
            .Select(target => SoftwareProductLine.DevelopmentLanguage(row.Software.ProductLine, target))
            .Distinct(StringComparer.Ordinal).Select(language => (Language: language, Company: row.CompanyId, Project: row.Software)))
            .ToLookup(row => row.Language, row => (row.Company, row.Project), StringComparer.Ordinal);
        return _f11RivalPlanning = new(F11Commerce, GameMonth, publications, projects, projectsByLanguage);
    }

    private void F11ReviewRivalLanguageUse(string company, IReadOnlyList<string> systems, int year, IEnumerable<SoftwareProject> projects)
    {
        var routes = projects.SelectMany(project => project.ProductLine.Targets
            .Select(target => (Project: project, Target: target))).ToLookup(row =>
                SoftwareProductLine.DevelopmentLanguage(row.Project.ProductLine, row.Target), StringComparer.Ordinal);
        var languages = routes.Select(group => group.Key).Order(StringComparer.Ordinal)
            .Concat(TechAvailability.F11DeployedLanguages(company).Order(StringComparer.Ordinal)).Distinct(StringComparer.Ordinal);
        foreach (string language in languages)
        {
            var business = F11Commerce.Business(language);
            if (!business.Standard && business.Versions is not { Length: > 1 } && !routes.Contains(language)) continue;
            bool supported = systems.Any(system => IsLanguageTargetLicensed(company, language, system) &&
                RivalSoftwareCanUse(company, system, language) &&
                LanguageResearch.Supplement.QueryLanguageSystem(language, system, year) == TechSupportStatus.Supported);
            if (!supported) continue;
            if (!F11LanguageEntitled(company, language))
            {
                if (routes.Contains(language)) F11Deploy(company, language);
                if (!F11LanguageEntitled(company, language)) continue;
            }

            int current = F11CompanyMajor(company, language);
            int latest = F11Latest(language).Major;
            if (current < latest) F11Migrate(company, language);
            if (business.Standard) F11Certify(company, language);

            foreach (var project in routes[language].Where(row => row.Project.Progress < 100).GroupBy(row => row.Project))
            {
                string projectId = project.Key.DesktopId;
                var line = project.Key.ProductLine;
                int baseline = project.Min(row => SoftwareProductLine.DevelopmentLanguageMajor(line, row.Target));
                int major = F11MigratedMajor(company, language, baseline, projectId);
                if (major >= latest || F11MigrationHistory(company, language, projectId).Any(row => row.ReadyMonth > GameMonth)) continue;
                if (project.Any(row => !IsLanguageTargetLicensed(company, language, row.Target.SystemId) ||
                    !B06SoftwareCanUse(company, row.Target.SystemId, language, row.Target.MajorVersion) ||
                    LanguageResearch.Supplement.QueryLanguageSystem(language, row.Target.SystemId, year) != TechSupportStatus.Supported)) continue;
                var quote = F11PreviewProductMigration(company, projectId, language, major, line.EngineVersionId,
                    project.Select(row => row.Target.SystemId));
                if (quote.Allowed && F11Pay(company, quote.Cost))
                    F11Commerce.Migrations.Add(new(company, language, quote.Major, quote.ReadyMonth, projectId));
                else if (business.Versions?.FirstOrDefault(row => row.Major == major)?.SupportUntil is int until &&
                    until < GameMonth + FixF11Balance.Current.ServiceMonths &&
                    !F11MigrationHistory(company, language).Any(row => row.ReadyMonth > GameMonth))
                    F11BuySupport(company, language, major);
            }
        }
    }

    private void F11ReviewRivalLanguagePublication(string company, string language, IReadOnlyList<string> systems,
        decimal payroll, F11LanguagePlanning planning)
    {
        var customers = TechAvailability.TrainedLanguageCompanies(language).Where(buyer => buyer != company &&
            LanguageBusinessCompanyOperating(buyer) && F11LanguageEntitled(buyer, language)).Order(StringComparer.Ordinal).ToArray();
        var projectCustomers = planning.ProjectsByLanguage[language].ToLookup(row => row.Company, row => row.Project, StringComparer.Ordinal);
        F11ReviewRivalLanguageProducts(company, language, systems, payroll, customers, projectCustomers);
        if (customers.Length == 0 && !projectCustomers.Contains(company)) return;

        var rules = FixF11Balance.Current;
        var business = F11Commerce.Business(language);
        var options = CurrentLanguageBusinessOperation(language, company)?.Options;
        int deployments = customers.Length + (TechAvailability.IsLanguageDeployedBy(company, language) ? 1 : 0);
        if (!business.Services && !business.Standard && business.License == FixF11License.Paid &&
            options?.CommercialCompiler != true && options?.RuntimeLicense != true &&
            deployments >= rules.ServiceMinimumDeployments && !F11HasPayingLanguageContracts(company, language) &&
            F11OperatingQuote(company, rules.ServiceCostPayroll).Allowed && F11PreviewLicense(company, language, FixF11License.Open).Allowed)
        {
            // The service listing has its own setup charge. Commit the policy switch only with the listing.
            F11Commerce.Update(business with { License = FixF11License.Open });
            if (!F11EnableServices(company, language)) F11Commerce.Update(business);
        }
        else F11EnableServices(company, language);

        F11StartStandard(company, language);
        F11Certify(company, language);
        business = F11Commerce.Business(language);
        var latest = F11Latest(language);
        var previous = business.Versions is { Length: > 1 } versions ? versions[^2] : null;
        bool ProjectRetainsMajor(string buyer, int major) =>
            projectCustomers[buyer].Any(project => project.Progress < 100 && project.ProductLine.Targets.Any(target =>
                SoftwareProductLine.DevelopmentLanguage(project.ProductLine, target) == language &&
                F11MigratedMajor(buyer, language, SoftwareProductLine.DevelopmentLanguageMajor(project.ProductLine, target),
                    project.DesktopId) == major));

        // Renew a branch with users before the next annual review, and avoid starting another transition on top of it.
        bool previousInUse = previous != null && (ProjectRetainsMajor(company, previous.Major) || customers.Any(buyer =>
            F11CompanyMajor(buyer, language) == previous.Major || ProjectRetainsMajor(buyer, previous.Major)));
        bool extended = previousInUse && previous.SupportUntil is int until && until <= GameMonth + 12 &&
            F11PublishVersion(company, language, FixF11VersionChange.LongTermSupport);
        if (!extended && (latest.Minor < 3 || previousInUse || !F11PublishVersion(company, language, FixF11VersionChange.Breaking)))
            F11PublishVersion(company, language, FixF11VersionChange.Compatible);

        F11Promote(company, language, FixF11Promotion.Documentation);
        if (systems.Count > 0)
            foreach (var version in ExternalEngineOffers().Select(offer => offer.Version).Distinct(StringComparer.Ordinal))
                if (systems.Any(system => F11StartBinding(company, language, version, system))) break;
    }

    private bool F11HasPayingLanguageContracts(string company, string language) =>
        F11Commerce.Licenses.Exists(row => row.Language == language && row.Seller == company && row.Expires > GameMonth && row.Fee > 0) ||
        Industry.F24LicenseAccounts.Any(account => account.Product.Kind == PressureProductKind.Language &&
            account.Product.OwnerId == company && account.Product.ProductId == language && account.InvoiceMonth >= 0 &&
            B09LicenseEffects(B06CurrentLicenseProduct(account.Product), account.Buyer, GameMonth, account.Market) is { } rights &&
            rights.CanLicense && rights.ContractRule?.EntryId == account.RuleId);

    private void F11ReviewRivalLanguageProducts(string company, string language, IReadOnlyList<string> systems, decimal payroll,
        string[] customers, ILookup<string, SoftwareProject> projects)
    {
        var operation = CurrentLanguageBusinessOperation(language, company);
        var current = operation?.Options ?? new LanguageBusinessOptions();
        bool open = F11LanguageLicense(language, company) == FixF11License.Open;
        var research = LanguageResearch.Supplement;
        if (operation == null && customers.Length < FixF11Balance.Current.ServiceMinimumDeployments) return;
        int year = CalendarYearAt(GameMonth);
        var supported = customers.SelectMany(TechAvailability.DeployedSystemsBy).Distinct(StringComparer.Ordinal)
            .Where(system => IsLanguageTargetLicensed(company, language, system) &&
                research.QueryLanguageSystem(language, system, year) == TechSupportStatus.Supported).ToArray();
        var users = customers.Where(customer => customer != ProductResearchCompany && !ControlledResearchPublisher(customer, company) &&
                supported.Any(system => TechAvailability.IsSystemDeployedBy(customer, system)) && F11Studio(customer) != null)
            .Select(customer => (Cash: TechFreeCapital(F11Studio(customer)), Payroll: F11Payroll(customer), Active: projects.Contains(customer))).ToArray();

        decimal Revenue(LanguageBusinessOptions options) => users.Sum(row =>
        {
            decimal fee = decimal.Round(row.Payroll * LanguageBusinessRules.CustomerPayroll(options, row.Active), 2);
            return fee <= row.Cash ? fee : 0m;
        });

        // Keep existing publication commitments and any exclusive term. Compare paid products on their recurring margin.
        var publication = current with
        {
            CommercialCompiler = false, IntegratedEnvironment = false, EnterpriseSupport = false, RuntimeLicense = false
        };
        var best = publication;
        decimal bestMargin = -LanguageBusinessMaintenance(company, publication);
        bool compiler = !open && systems.Count > 0 && supported.Length > 0;
        bool ide = supported.Length > 0 && research.HasCompletedTool(language, LanguageToolComponent.Debugger);
        foreach (var candidate in new[]
        {
            current,
            publication with { CommercialCompiler = compiler },
            publication with { IntegratedEnvironment = ide },
            publication with { EnterpriseSupport = open },
            publication with { CommercialCompiler = compiler, RuntimeLicense = compiler }
        })
        {
            decimal maintenance = LanguageBusinessMaintenance(company, candidate);
            decimal margin = Revenue(candidate) - maintenance;
            decimal setup = decimal.Round(Math.Max(FixF11Balance.Current.LicenseMinimum, payroll) *
                LanguageBusinessRules.SetupPayroll(current, candidate), 2);
            decimal annualMargin = margin - setup / 12;
            if (annualMargin <= bestMargin || !F11CanPay(company, setup + maintenance)) continue;
            best = candidate;
            bestMargin = annualMargin;
        }
        if (best == current) return;
        decimal cost = decimal.Round(Math.Max(FixF11Balance.Current.LicenseMinimum, payroll) *
            LanguageBusinessRules.SetupPayroll(current, best), 2);
        if (cost > 0 && !F11Pay(company, cost)) return;
        var next = new LanguageBusinessOperation(best, company, operation?.PlatformOwner, operation?.ExclusiveUntilMonth,
            operation?.LastMonth ?? GameMonth, operation?.Funded == true && cost == 0);
        F11Commerce.Update(F11Commerce.Business(language) with { Operation = next });
    }
}
