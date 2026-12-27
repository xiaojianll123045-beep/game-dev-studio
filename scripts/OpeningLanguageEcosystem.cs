using System;
using System.Linq;

public partial class GameManager
{
    // Public historical designs have no company that can modify or sell their publication.
    private const string PublicOpeningLanguage = "opening/language/public";

    public WorldAnnualLanguageStats OpeningLanguageStats => AnnualHistory?.Snapshot.LanguageStats is { } stats ?
        stats with { ByOrientationCreated = new(stats.ByOrientationCreated) } : null;
    public int OpeningAssemblyArchitectureCount => AnnualPlatforms().Select(platform => platform.IsaId)
        .Distinct(StringComparer.Ordinal).Count();

    public LanguageResearchProject GetLanguageDesign(string languageId) => string.IsNullOrWhiteSpace(languageId) ? null :
        LanguageResearch.Supplement.FindPublishedLanguage(languageId.ToUpperInvariant());

    public string GetLanguagePublisherName(string languageId)
    {
        string publisher = TechAvailability.GetLanguagePublisher(languageId);
        if (publisher == null) return null;
        if (publisher == ProductResearchCompany) return Founder.CompanyName;
        if (F11Studio(publisher) is { } studio) return studio.Name;
        var index = AnnualTechnology;
        return index?.PublisherName(publisher);
    }

    private void InitializeHistoricalOpeningLanguages(int startYear)
    {
        foreach (var language in TechHistoryCatalog.Current.Languages)
        {
            if (language.PersonYears is not > 0m || !TechAvailability.IsOpeningLanguageAvailable(language.Id)) continue;
            int firstYear = language.HistoricalYear ?? language.FirstYear;
            int age = Math.Max(0, startYear - firstYear);
            var plan = HistoricalLanguageDesign(language, age);
            ImportLanguageDesign("opening/language/" + language.Id, language.Id, PublicOpeningLanguage,
                new DateOnly(firstYear, 1, 1), language.PersonYears.Value, plan, opening: true);

            // The four design axes and the tool classes mature at different rates.
            int library = LanguageMaturity(age, plan.Tier == LanguageResearchTier.Lightweight ? 2 : 1, 10);
            int optimizer = LanguageMaturity(age, plan.Primary == LanguageOrientation.System ? 2 : 5, 14);
            int debugger = LanguageMaturity(age, plan.Primary is LanguageOrientation.Teaching or LanguageOrientation.Business ? 3 : 5, 12);
            var opening = new DateOnly(startYear, 1, 1);
            ImportLanguageTools(language.Id, PublicOpeningLanguage, opening, language.PersonYears.Value, optimizer, library, debugger);
            bool community = plan.Primary is LanguageOrientation.Teaching or LanguageOrientation.Scripting or LanguageOrientation.Functional;
            bool specification = age >= (plan.Primary is LanguageOrientation.Business or LanguageOrientation.Teaching ? 2 : 4);
            bool source = specification && startYear >= 1985 && (community || plan.Primary == LanguageOrientation.System);
            bool commercial = !community && age >= 3 && (plan.Tier >= LanguageResearchTier.Standard || plan.Primary == LanguageOrientation.System);
            bool environment = commercial && debugger > 0 && startYear >= 1980;
            var license = commercial && !source ? FixF11License.Paid : FixF11License.Open;
            // These contributors represent distinct opening libraries without inventing operating firms.
            int contributions = library > 0 ? Math.Min(3, age / (community ? 4 : 7)) : 0;
            for (int i = 1; i <= contributions; i++)
                ImportLanguageTool(language.Id, PublicOpeningLanguage + "/community/" + i, opening, language.PersonYears.Value,
                    LanguageToolComponent.StandardLibrary, 1, "/community/" + i);
            if (F11Commerce.Businesses.Exists(row => row.Language == language.Id)) continue;
            int majorInterval = community ? 7 : 11;
            int major = 1 + Math.Min(4, age / majorInterval);
            var versions = Enumerable.Range(1, major).Select(version => new FixF11Release(version,
                version == major ? age % majorInterval : majorInterval - 1,
                version == major ? null : ((version * majorInterval) - age) * 12 + FixF11Balance.Current.VersionSupportMonths)).ToArray();
            versions[^1] = versions[^1] with { UpdatedMonth = -Math.Min(age, 1) * 12 };
            F11Commerce.Update(new(language.Id, license, Versions: versions)
            {
                Operation = new(new(OpenSpecification: specification, OpenSourceCompiler: source, CommercialCompiler: commercial,
                    IntegratedEnvironment: environment), null, null, null, 0, commercial)
            });
            if (specification) ImportLanguagePromotion(language.Id, FixF11Promotion.Documentation, age % 4 * 4);
            if (community && age >= 3) ImportLanguagePromotion(language.Id, FixF11Promotion.Education, age % 6 * 3);
            if (plan.Tier >= LanguageResearchTier.Standard && age >= 5)
                ImportLanguagePromotion(language.Id, FixF11Promotion.Conference, age % 5 * 4);
            if (major > 1 && TechAvailability.GetLanguageReadyMonth(TechAvailabilityState.PlayerCompanyId, language.Id) == 0)
                ImportLanguageVersion(TechAvailabilityState.PlayerCompanyId, language.Id, major);
        }
    }

    private LanguageResearchPlan HistoricalLanguageDesign(TechHistoryLanguage language, int age)
    {
        var plan = CatalogLanguagePlan(language) with
        {
            Name = Loc.TrForLanguage(1, language.NameKey),
            Tier = language.PersonYears switch
            {
                >= 40m => LanguageResearchTier.Complete,
                >= 12m => LanguageResearchTier.Standard,
                _ => LanguageResearchTier.Lightweight
            }
        };
        int year = Math.Max(1960, language.HistoricalYear ?? language.FirstYear);
        var baseline = B06LanguageQuality.B06Design(plan, year).Quality;
        decimal effort = Math.Min(10m, (language.PersonYears ?? 0m) / 3m);
        decimal maturity = Math.Min(18m, age * 1.25m);
        decimal Axis(decimal value, decimal growth) => decimal.Round(Math.Min(100m, value + growth), 2);
        return plan with { Quality = new(
            Axis(baseline.Performance, effort + maturity / 3m),
            Axis(baseline.EaseOfUse, maturity / 2m),
            Axis(baseline.Reliability, effort / 2m + maturity * .75m),
            Axis(baseline.Tooling, effort / 3m + maturity)) };
    }

    private static int LanguageMaturity(int age, int first, int enhanced) => age >= enhanced ? 2 : age >= first ? 1 : 0;

    private void RestoreAnnualOpeningLanguagePortfolio(WorldAnnualHistoryState history)
    {
        if (history.Snapshot.Languages is not { Length: > 0 } languages) return;
        var index = WorldAnnualTechnologyIndex.For(history.Snapshot);
        var opening = new DateOnly(history.StartYear, 1, 1);
        var businesses = F11Commerce.Businesses.Select(row => row.Language).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var language in languages)
        {
            string publisher = TechAvailability.GetLanguagePublisher(language.Id);
            string company = publisher ?? PublicOpeningLanguage;
            var origin = index.Languages[language.Id];
            var plan = new LanguageResearchPlan { Name = language.Name, Primary = language.Primary,
                Secondary = language.Secondary, Tier = language.Tier, Quality = language.Quality };
            decimal effort = LanguageResearchNumbers.PersonYears(plan.Tier, plan.Primary, plan.Secondary, language.FoundedYear);
            ImportLanguageDesign(language.Id, language.Id, company, origin.AcquiredOn, effort, plan, opening: true);
            ImportLanguageTools(language.Id, company, opening, effort, language.OptimizerLevel, language.StandardLibraryLevel,
                language.DebuggerLevel);
            foreach (string contributor in language.ThirdPartyLibraryCompanyIds)
                ImportLanguageTool(language.Id, index.ResearchCompany(contributor), opening, effort,
                    LanguageToolComponent.StandardLibrary, 1, "/third-party/" + contributor);
            if (GameMonth == 0 && index.OpeningToolchains.Contains(language.Id) &&
                (publisher == null || (businesses.Contains(language.Id) ? F11Commerce.Business(language.Id).License : language.License) == FixF11License.Open))
                TechAvailability.RecordAnnualLanguageDeployment(TechAvailabilityState.PlayerCompanyId, language.Id);

            // A row already present in the save is the live commercial record, including changes to rights.
            if (!businesses.Add(language.Id)) continue;
            var versions = language.Versions.Select(version => new FixF11Release(version.Major, version.Minor, version.SupportUntil)).ToArray();
            if (versions.Length > 0) versions[^1] = versions[^1] with { UpdatedMonth = 0 };
            F11Commerce.Update(new(language.Id, language.License, Versions: versions)
            {
                Operation = new(language.Options, publisher,
                    TechAvailability.GetSystemPublisher(language.Options.ExclusiveSystemId), null, 0, language.Funded)
            });
            foreach (var promotion in language.Promotions)
                ImportLanguagePromotion(language.Id, promotion.Kind, promotion.AgeMonths);
            int openingMajor = versions.LastOrDefault()?.Major ?? 1;
            if (TechAvailability.GetLanguageReadyMonth(TechAvailabilityState.PlayerCompanyId, language.Id) == 0)
                ImportLanguageVersion(TechAvailabilityState.PlayerCompanyId, language.Id, openingMajor);
            foreach (string adopter in language.AdopterCompanyIds)
            {
                string buyer = index.ResearchCompany(adopter);
                if (buyer == publisher) continue;
                if (publisher != null && language.License != FixF11License.Open &&
                    !F11Commerce.Licenses.Exists(row => row.Language == language.Id && row.Buyer == buyer))
                    F11Commerce.Licenses.Add(new(buyer, language.Id, publisher, 0m, FixF11Balance.Current.LicenseMonths));
                ImportLanguageVersion(buyer, language.Id, openingMajor);
            }
        }
    }

    private void ImportLanguagePromotion(string language, FixF11Promotion kind, int age)
    {
        if (age < FixF11Balance.Current.PromotionMonths[(int)kind] &&
            !F11Commerce.Promotions.Exists(row => row.Language == language && row.Kind == kind))
            F11Commerce.Promotions.Add(new(language, kind, -age));
    }

    private void ImportLanguageVersion(string adopter, string language, int major)
    {
        if (major > 1 && !F11Commerce.Migrations.Exists(row => row.Language == language && row.Company == adopter && row.Project == null))
            F11Commerce.Migrations.Add(new(adopter, language, major, 0));
    }

    private void CompleteInheritedLanguage(string projectId, string languageId, string publisher, DateOnly completed)
    {
        if (TechHistoryCatalog.Current.FindLanguage(languageId) is not { PersonYears: > 0m } language) return;
        var plan = HistoricalLanguageDesign(language, 0);
        ImportLanguageDesign(projectId, languageId, publisher, completed, language.PersonYears.Value, plan, opening: false);
        if (!F11Commerce.Businesses.Exists(row => row.Language == languageId))
            F11Commerce.Update(new(languageId, Versions: [new() { UpdatedMonth = GameMonth }]));
    }

    private void ImportLanguageDesign(string id, string language, string company, DateOnly completed, decimal effort,
        LanguageResearchPlan plan, bool opening)
    {
        LanguageResearch.ImportCompletedLanguage(ImportedLanguageProject(id, language, company, completed, effort)
            with { Plan = plan, OpeningEcosystem = opening });
    }

    private void ImportLanguageTools(string language, string company, DateOnly completed, decimal effort,
        int optimizer, int library, int debugger)
    {
        ImportLanguageTool(language, company, completed, effort, LanguageToolComponent.Optimizer, optimizer);
        ImportLanguageTool(language, company, completed, effort, LanguageToolComponent.StandardLibrary, library);
        ImportLanguageTool(language, company, completed, effort, LanguageToolComponent.Debugger, debugger);
    }

    private void ImportLanguageTool(string language, string company, DateOnly completed, decimal effort,
        LanguageToolComponent component, int level, string suffix = "")
    {
        if (level <= 0) return;
        string id = $"opening/language/{language}/{component}{suffix}";
        var work = LanguageResearchNumbers.ToolPersonYears(effort, component, LanguageBackendDifference.NewArchitecture);
        LanguageResearch.ImportCompletedLanguage(ImportedLanguageProject(id, language, company, completed, work) with
        {
            OpeningEcosystem = true,
            OpeningThirdPartyLibrary = suffix.Length != 0,
            ToolPlan = new() { LanguageId = language, Component = component, Enhancement = level >= 2 }
        });
    }

    private static LanguageResearchProject ImportedLanguageProject(string id, string language, string company,
        DateOnly completed, decimal effort) => new()
    {
        Id = id, LanguageId = language, CompanyId = company, RaisedYear = Math.Max(1960, completed.Year),
        RaisedMonth = completed.Month, CompletedYear = completed.Year, CompletedMonth = completed.Month,
        RequiredPersonMonths = LanguageResearchNumbers.PersonMonths(effort),
        CompletedPersonMonths = LanguageResearchNumbers.PersonMonths(effort), State = LanguageResearchState.Completed
    };
}
