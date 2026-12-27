using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record FixF11Migration(string Company, string Language, int Major, int ReadyMonth, string Project = null);
internal sealed record FixF11Support(string Company, string Language, int Major, int UntilMonth);

public partial class GameManager
{
    private static readonly FixF11Release F11InitialRelease = new();
    private IReadOnlyList<FixF11Migration> _f11IndexedMigrations;
    private int _f11IndexedMigrationCount;
    private readonly Dictionary<(string Company, string Language, string Project), List<FixF11Migration>> _f11Migrations = new();

    // The save list is append-only. Import new rows once and read readiness at the current month.
    private IReadOnlyList<FixF11Migration> F11MigrationHistory(string company, string language, string project = null)
    {
        var source = F11Commerce.Migrations;
        if (!ReferenceEquals(_f11IndexedMigrations, source))
        {
            _f11IndexedMigrations = source;
            _f11IndexedMigrationCount = 0;
            _f11Migrations.Clear();
        }
        while (_f11IndexedMigrationCount < source.Count)
        {
            var row = source[_f11IndexedMigrationCount++];
            var key = (row.Company, row.Language, row.Project);
            if (!_f11Migrations.TryGetValue(key, out var history))
                _f11Migrations.Add(key, history = new());
            history.Add(row);
        }
        return _f11Migrations.TryGetValue((company, language, project), out var result) ? result : Array.Empty<FixF11Migration>();
    }

    private int F11MigratedMajor(string company, string language, int baseline, string project = null)
    {
        foreach (var row in F11MigrationHistory(company, language, project))
            if (row.ReadyMonth <= GameMonth) baseline = Math.Max(baseline, row.Major);
        return baseline;
    }

    internal FixF11Release F11Latest(string language) => F11Commerce.Business(language).Versions?.LastOrDefault() ?? F11InitialRelease;
    internal int F11CompanyMajor(string company, string language) => TechAvailability.GetLanguagePublisher(language) == company
        ? F11Latest(language).Major
        : F11MigratedMajor(company, language, 1);

    internal double F11VersionWork(string company, string language, int major, string project = null)
    {
        if (project != null)
            major = F11MigratedMajor(company, language, major, project);
        var release = F11Commerce.Business(language).Versions?.FirstOrDefault(row => row.Major == Math.Max(1, major));
        bool unsupported = release?.SupportUntil is int until && until <= GameMonth &&
            !F11Commerce.Support.Any(row => row.Company == company && row.Language == language && row.Major == major && row.UntilMonth > GameMonth);
        return unsupported ? FixF11Balance.Current.UnsupportedWork : 1;
    }

    internal WizardProjectPlan SignBuildLanguages(WizardProjectPlan plan)
    {
        const string company = TechAvailabilityState.PlayerCompanyId;
        var majors = plan.SystemIds.Select(plan.LanguageForSystem).Distinct(StringComparer.Ordinal)
            .ToDictionary(id => id, id => F11CompanyMajor(company, id), StringComparer.Ordinal);
        return plan with { F11LanguageMajor = F11CompanyMajor(company, plan.LanguageId), TargetLanguageMajors = majors };
    }

    internal double SignedBuildWork(WizardProjectPlan plan, string project)
    {
        const string company = TechAvailabilityState.PlayerCompanyId;
        if (plan.TargetLanguageMajors is not { Count: > 0 })
            return F11ExistingProjectEntitled(company, plan.LanguageId) ? F11VersionWork(company, plan.LanguageId, plan.F11LanguageMajor, project) : 0;
        double work = 1;
        foreach (var (language, major) in plan.TargetLanguageMajors)
        {
            if (!F11ExistingProjectEntitled(company, language)) return 0;
            work = Math.Min(work, F11VersionWork(company, language, major, project));
        }
        return work;
    }

    public FixF11Quote PreviewPlayerLanguageVersion(string language, FixF11VersionChange kind) =>
        F11PreviewVersion(ProductResearchCompany, language, kind);

    private FixF11Quote F11PreviewVersion(string company, string language, FixF11VersionChange kind)
    {
        var business = F11Commerce.Business(language);
        var latest = F11Latest(language);
        if (!Enum.IsDefined(kind) || TechAvailability.GetLanguagePublisher(language) != company ||
            kind == FixF11VersionChange.Breaking && business.Standard && !F11StandardVote(language, latest.Major).Passed ||
            kind == FixF11VersionChange.LongTermSupport && (business.Versions?.Length ?? 0) < 2)
            return new(0, F11Unavailable);
        var quote = F11OperatingQuote(company, FixF11Balance.Current.VersionCostPayroll[(int)kind]);
        return quote with { Major = kind == FixF11VersionChange.Breaking ? latest.Major + 1 :
            kind == FixF11VersionChange.LongTermSupport ? latest.Major - 1 : latest.Major,
            Minor = kind == FixF11VersionChange.Compatible ? latest.Minor + 1 : 0 };
    }

    private bool F11PublishVersion(string company, string language, FixF11VersionChange kind)
    {
        var quote = F11PreviewVersion(company, language, kind);
        if (!quote.Allowed || !F11Pay(company, quote.Cost)) return false;
        var business = F11Commerce.Business(language);
        var versions = (business.Versions ?? new[] { new FixF11Release() }).ToList();
        int support = GameMonth + FixF11Balance.Current.VersionSupportMonths;
        switch (kind)
        {
            case FixF11VersionChange.Compatible:
                versions[^1] = versions[^1] with { Minor = quote.Minor, UpdatedMonth = GameMonth };
                break;
            case FixF11VersionChange.Breaking:
                versions[^1] = versions[^1] with { SupportUntil = support };
                versions.Add(new(quote.Major) { UpdatedMonth = GameMonth });
                break;
            case FixF11VersionChange.LongTermSupport:
                versions[^2] = versions[^2] with { SupportUntil = Math.Max(GameMonth, versions[^2].SupportUntil ?? GameMonth) + FixF11Balance.Current.VersionSupportMonths };
                break;
        }
        // A certified major remains certified after a source-compatible revision.
        F11Commerce.Update(business with { Versions = versions.ToArray() });
        return true;
    }

    public bool TryPublishPlayerLanguageVersion(string language, FixF11VersionChange kind) =>
        CanStartPlayerProductResearch && F11PublishVersion(ProductResearchCompany, language, kind);

    public FixF11Quote PreviewPlayerLanguageMigration(string language) => F11PreviewMigration(ProductResearchCompany, language);
    private FixF11Quote F11PreviewMigration(string company, string language)
    {
        int major = F11Latest(language).Major;
        if (!F11LanguageEntitled(company, language) || F11CompanyMajor(company, language) >= major ||
            F11MigrationHistory(company, language).Any(row => row.ReadyMonth > GameMonth))
            return new(0, F11Unavailable);
        return F11OperatingQuote(company, FixF11Balance.Current.MigrationPayroll) with { Major = major, ReadyMonth = GameMonth + 1 };
    }

    private bool F11Migrate(string company, string language)
    {
        var quote = F11PreviewMigration(company, language);
        if (!quote.Allowed || !F11Pay(company, quote.Cost)) return false;
        F11Commerce.Migrations.Add(new(company, language, quote.Major, quote.ReadyMonth));
        return true;
    }

    public bool TryMigratePlayerLanguage(string language) => CanStartPlayerProductResearch && F11Migrate(ProductResearchCompany, language);

    public FixF11Quote PreviewPlayerProductLanguageMigration(string productId)
        => PreviewPlayerProductLanguageMigration(productId, null);

    private FixF11Quote PreviewPlayerProductLanguageMigration(string productId, string requested)
    {
        if (string.IsNullOrEmpty(productId)) return new(0, F11Unavailable);
        var software = _software.Current?.DesktopId == productId ? _software.Current : _software.Library.Find(row => row.Plan.DesktopId == productId)?.Plan;
        var game = _devMgr.Projects.Concat(_devMgr.CompletedProjects).FirstOrDefault(row => row.DesktopId == productId);
        if (software?.ProductLine is { } line)
        {
            string language = requested ?? line.LanguageId;
            var targets = line.Targets.Where(t => SoftwareProductLine.DevelopmentLanguage(line, t) == language).ToArray();
            if (targets.Length == 0 && (line.Targets.Count != 0 || language != line.LanguageId)) return new(0, F11Unavailable);
            int major = targets.Length == 0 ? line.F11LanguageMajor : targets.Min(t => SoftwareProductLine.DevelopmentLanguageMajor(line, t));
            return F11PreviewProductMigration(ProductResearchCompany, productId, language, major,
                line.EngineVersionId, targets.Select(t => t.SystemId));
        }
        if (game?.WizardPlan is { } plan)
        {
            string engineVersion = plan.EngineId == null ? null : new WizardTechnology(this).SoftwareEngineVersion(plan.EngineId);
            string language = requested ?? plan.LanguageId;
            var targets = plan.SystemIds.Where(id => plan.LanguageForSystem(id) == language).ToArray();
            if (targets.Length == 0) return new(0, F11Unavailable);
            return F11PreviewProductMigration(ProductResearchCompany, productId, language, plan.LanguageMajorForSystem(targets[0]), engineVersion, targets);
        }
        return new(0, F11Unavailable);
    }

    private FixF11Quote F11PreviewProductMigration(string company, string productId, string language, int major, string engineVersion,
        IEnumerable<string> targets)
    {
        int next = F11CompanyMajor(company, language);
        if (!F11LanguageEntitled(company, language) || next <= major ||
            F11MigrationHistory(company, language, productId).Any(row => row.ReadyMonth > GameMonth || row.Major >= next))
            return new(0, F11Unavailable);
        if (engineVersion != null && targets.Any(system => !ReleasedEngineSupports(company, language, engineVersion, system)))
            return new(0, F11Unavailable);
        return F11OperatingQuote(company, FixF11Balance.Current.MigrationPayroll) with { Major = next, ReadyMonth = GameMonth + 1 };
    }

    public bool TryMigratePlayerProductLanguage(string productId)
        => TryMigratePlayerProductLanguage(productId, null);

    private bool TryMigratePlayerProductLanguage(string productId, string requested)
    {
        if (!CanStartPlayerProductResearch) return false;
        var quote = PreviewPlayerProductLanguageMigration(productId, requested);
        if (!quote.Allowed || !F11Pay(ProductResearchCompany, quote.Cost)) return false;
        var software = _software.Current?.DesktopId == productId ? _software.Current : _software.Library.Find(row => row.Plan.DesktopId == productId)?.Plan;
        var language = requested ?? software?.ProductLine?.LanguageId ?? _devMgr.Projects.Concat(_devMgr.CompletedProjects)
            .First(row => row.DesktopId == productId).WizardPlan.LanguageId;
        F11Commerce.Migrations.Add(new(ProductResearchCompany, language, quote.Major, quote.ReadyMonth, productId));
        return true;
    }

    public FixF11Quote PreviewPlayerLanguageServiceListing(string language) => F11PreviewServiceListing(ProductResearchCompany, language);
    private FixF11Quote F11PreviewServiceListing(string seller, string language)
    {
        var business = F11Commerce.Business(language);
        if (TechAvailability.GetLanguagePublisher(language) != seller || business.Services || F11LanguageLicense(language, seller) != FixF11License.Open ||
            TechAvailability.LanguageDeploymentCount(language) < FixF11Balance.Current.ServiceMinimumDeployments || F11Payroll(seller) <= 0)
            return new(0, F11Unavailable);
        return F11OperatingQuote(seller, FixF11Balance.Current.ServiceCostPayroll);
    }

    private bool F11EnableServices(string seller, string language)
    {
        var quote = F11PreviewServiceListing(seller, language);
        if (!quote.Allowed || !F11Pay(seller, quote.Cost)) return false;
        F11Commerce.Update(F11Commerce.Business(language) with { Services = true });
        return true;
    }

    public bool TryListPlayerLanguageSupport(string language) => CanStartPlayerProductResearch && F11EnableServices(ProductResearchCompany, language);

    public FixF11Quote PreviewPlayerLanguageSupport(string language) => F11PreviewSupport(ProductResearchCompany, language);
    private FixF11Quote F11PreviewSupport(string buyer, string language, int? requestedMajor = null)
    {
        string seller = TechAvailability.GetLanguagePublisher(language);
        int major = requestedMajor ?? F11CompanyMajor(buyer, language);
        var business = F11Commerce.Business(language);
        var version = business.Versions?.FirstOrDefault(row => row.Major == major);
        if (seller == null || seller == buyer || !business.Services ||
            version?.SupportUntil is not int support || support > GameMonth + FixF11Balance.Current.ServiceMonths ||
            !LanguageBusinessCompanyOperating(seller) || F11LanguageLicense(language, seller) != FixF11License.Open ||
            !F11LanguageEntitled(buyer, language)) return new(0, F11Unavailable);

        int staff = seller == ProductResearchCompany ? SoftwareLeadRoster().Count(person => !person.IsFounder) :
            F11Studio(seller) is { IsOperating: true } studio ? F11ServiceStaff(studio).Length : 0;
        var active = F11Commerce.Support.Where(row => row.UntilMonth > GameMonth);
        if (active.Any(row => row.Company == buyer && row.Language == language && row.Major == major) ||
            active.Count(row => TechAvailability.GetLanguagePublisher(row.Language) == seller) >= staff)
            return new(0, F11Unavailable);
        decimal cost = decimal.Round(F11Payroll(seller) / staff * FixF11Balance.Current.ServiceCostPayroll);
        decimal price = decimal.Round(Math.Max(FixF11Balance.Current.LicenseMinimum, cost) *
            (1 + FixF11Balance.Current.ServicePricePayroll));
        return new(price, F11CanPay(buyer, price) ? null : F11Funds, GameMonth + FixF11Balance.Current.ServiceMonths,
            price - cost, major);
    }

    private bool F11BuySupport(string buyer, string language, int? major = null)
    {
        var quote = F11PreviewSupport(buyer, language, major);
        if (!quote.Allowed || !F11Pay(buyer, quote.Cost, TechAvailability.GetLanguagePublisher(language), quote.SupplierRevenue)) return false;
        F11Commerce.Support.RemoveAll(row => row.Company == buyer && row.Language == language && row.Major == quote.Major);
        F11Commerce.Support.Add(new(buyer, language, quote.Major, quote.ReadyMonth));
        return true;
    }

    public bool TryBuyPlayerLanguageSupport(string language) => CanStartPlayerProductResearch && F11BuySupport(ProductResearchCompany, language);

    public (int Members, int Yes, bool Passed) F11StandardVote(string language, int major)
    {
        string author = TechAvailability.GetLanguagePublisher(language);
        var members = TechAvailability.TrainedLanguageCompanies(language).Where(company => F11LanguageEntitled(company, language))
            .Where(company => company == ProductResearchCompany || F11Studio(company) is { IsOperating: true }).ToArray();
        int yes = members.Count(company => company == author || F11CompanyMajor(company, language) == major &&
            (F11Commerce.Business(language).Standard
                ? F11Commerce.Certifications.Any(row => row.Language == language && row.Company == company && row.Major == major)
                : F11Payroll(company) > 0));
        return (members.Length, yes, members.Length >= FixF11Balance.Current.StandardMinimumDeployments && yes > members.Length / 2);
    }

    public FixF11Quote PreviewPlayerLanguageStandard(string language) => F11PreviewStandard(ProductResearchCompany, language);
    private FixF11Quote F11PreviewStandard(string author, string language)
    {
        var business = F11Commerce.Business(language);
        if (TechAvailability.GetLanguagePublisher(language) != author || business.Standard || F11LanguageLicense(language, author) != FixF11License.Open ||
            !F11StandardVote(language, F11Latest(language).Major).Passed) return new(0, F11Unavailable);
        return F11OperatingQuote(author, FixF11Balance.Current.StandardCostPayroll);
    }

    private bool F11StartStandard(string author, string language)
    {
        var quote = F11PreviewStandard(author, language);
        if (!quote.Allowed || !F11Pay(author, quote.Cost)) return false;
        F11Commerce.Update(F11Commerce.Business(language) with { Standard = true });
        return true;
    }

    public bool TryStartPlayerLanguageStandard(string language) => CanStartPlayerProductResearch && F11StartStandard(ProductResearchCompany, language);

    public FixF11Quote PreviewPlayerLanguageCertification(string language) => F11PreviewCertification(ProductResearchCompany, language);
    private FixF11Quote F11PreviewCertification(string company, string language)
    {
        int major = F11CompanyMajor(company, language);
        int year = CalendarYearAt(GameMonth);
        if (!F11Commerce.Business(language).Standard ||
            F11LanguageLicense(language, TechAvailability.GetLanguagePublisher(language)) != FixF11License.Open ||
            !F11LanguageEntitled(company, language) ||
            F11Commerce.Certifications.Any(row => row.Language == language && row.Company == company && row.Major == major) ||
            !TechAvailability.AvailableSystemIds.Any(system => TechAvailability.IsSystemDeployedBy(company, system) &&
                LanguageResearch.Supplement.QueryLanguageSystem(language, system, year) == TechSupportStatus.Supported))
            return new(0, F11Unavailable);
        return F11OperatingQuote(company, FixF11Balance.Current.CertificationCostPayroll) with { Major = major };
    }

    private bool F11Certify(string company, string language)
    {
        var quote = F11PreviewCertification(company, language);
        if (!quote.Allowed || !F11Pay(company, quote.Cost)) return false;
        F11Commerce.Certifications.Add(new(language, company, quote.Major));
        return true;
    }

    public bool TryCertifyPlayerLanguage(string language) => CanStartPlayerProductResearch && F11Certify(ProductResearchCompany, language);
}
