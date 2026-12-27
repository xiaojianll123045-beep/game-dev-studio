using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal FixF11ToolBenefits F11GameBenefits(GameProject game)
    {
        if (game?.WizardPlan is not { } plan || plan.SystemIds.Length == 0) return FixF11ToolBenefits.Neutral;
        int year = CalendarYearAt(GameMonth);
        return AverageLanguageBenefits(plan.SystemIds.Select(system =>
            F11TargetBenefits(plan.LanguageForSystem(system), system, year)));
    }

    internal FixF11ToolBenefits F11SoftwareBenefits(SoftwareProject project, string company = ProductResearchCompany)
    {
        if (project.ProductLine is not { } line) return FixF11ToolBenefits.Neutral;
        int year = CalendarYearAt(GameMonth);
        var benefits = AverageLanguageBenefits(line.Targets.Select(target =>
        {
            string language = SoftwareProductLine.DevelopmentLanguage(line, target);
            var value = F11TargetBenefits(language, target.SystemId, year);
            return value with { Work = value.Work * F11VersionWork(company, language,
                SoftwareProductLine.DevelopmentLanguageMajor(line, target), project.DesktopId) };
        }));
        if (project.Genre < 0 || project.Genre >= FixF11Balance.Current.SoftwarePerformanceWeight.Length) return benefits;
        double sensitivity = FixF11Balance.Current.SoftwarePerformanceWeight[project.Genre];
        return benefits with { Performance = 1 + (benefits.Performance - 1) * sensitivity };
    }

    internal double F11Training(string company, int month) => TechAvailability.HasLanguageTraining(company, month)
        ? FixF11Balance.Current.TrainingEfficiency : 1;

    internal static double F11ShowcaseValue(long users, double quality, int age, int launchYear)
    {
        var rules = FixF11Balance.Current;
        double reference = rules.ShowcaseUnits * Math.Clamp(Math.Pow(2, (launchYear - 1990) / 15d), .05, 10);
        return Math.Log(1 + Math.Max(0, users) / reference) * Math.Clamp((quality - .55) / .45, 0, 1) *
            Math.Pow(.5, Math.Max(0, age) / rules.ShowcaseHalfLife);
    }

    private double F11ShowcaseSignal(string language)
    {
        var evidence = new Dictionary<string, double>(StringComparer.Ordinal);
        void Count(string id, long users, double score, int launch)
        {
            double value = F11ShowcaseValue(users, score, GameMonth - launch, CalendarYearAt(Math.Max(0, launch)));
            evidence[id] = Math.Max(evidence.GetValueOrDefault(id), value);
        }
        if (_devMgr != null)
            foreach (var game in _devMgr.ReleasedGameSources())
                if (game.WizardPlan?.LanguageId == language)
                {
                    var source = game.PostRelease == PostReleaseType.Sequel ? game : game.BaseProject ?? game;
                    Count("game/" + source.DesktopId, game.Sales, game.ReleaseReviewScore / 100d, Math.Max(0, GameMonth - game.MonthsOnMarket));
                }
        void CountSoftware(string company, SoftwareRelease release)
        {
            if (release.Plan.ProductLine?.LanguageId != language || release.ProductLine == null ||
                release.Plan.Genre == (int)SoftwareCategory.DeveloperTools) return;
            double quality = release.Reviews > 0 ? (release.Rating / 100d + (double)release.Positive / release.Reviews) / 2 : release.Rating / 100d;
            Count(company + "/software/" + release.Plan.DesktopId, Math.Max(0, release.Users), quality, release.ProductLine.LaunchMonth);
        }
        foreach (var release in _software.Library) CountSoftware(ProductResearchCompany, release);
        foreach (var product in RivalSoftwareReleases()) CountSoftware(product.CompanyId, product.Release);
        return Math.Min(FixF11Balance.Current.ShowcaseMaximum, evidence.Values.Sum());
    }

    internal decimal F11EcosystemSignal(string language) => F11EcosystemSignal(language, F11ShowcaseSignal(language));

    private decimal F11EcosystemSignal(string language, double showcase)
    {
        var rules = FixF11Balance.Current;
        double promotions = F11Commerce.Promotions.Where(promotion => promotion.Language == language)
            .Sum(promotion => Math.Clamp(1 - (GameMonth - promotion.Month) / (double)rules.PromotionMonths[(int)promotion.Kind], 0, 1));
        var business = F11Commerce.Business(language);
        double standard = business.Standard ? .5 + .25 * F11Commerce.Certifications.Count(certificate => certificate.Language == language &&
            certificate.Major == F11Latest(language).Major) : 0;
        return (decimal)(showcase + promotions + standard) + LanguageBusinessAdoptionSignal(language, business);
    }

    public FixF11Quote PreviewPlayerLanguagePromotion(string language, FixF11Promotion kind) =>
        F11PreviewPromotion(ProductResearchCompany, language, kind);

    private FixF11Quote F11PreviewPromotion(string company, string language, FixF11Promotion kind)
    {
        if (!Enum.IsDefined(kind) || TechAvailability.GetLanguagePublisher(language) != company ||
            F11Commerce.Promotions.Any(row => row.Language == language && row.Kind == kind &&
                GameMonth - row.Month < FixF11Balance.Current.PromotionMonths[(int)kind])) return new(0, F11Unavailable);
        return F11OperatingQuote(company, FixF11Balance.Current.PromotionCosts[(int)kind]);
    }

    private bool F11Promote(string company, string language, FixF11Promotion kind)
    {
        var quote = F11PreviewPromotion(company, language, kind);
        if (!quote.Allowed || !F11Pay(company, quote.Cost)) return false;
        F11Commerce.Promotions.RemoveAll(row => row.Language == language && row.Kind == kind);
        F11Commerce.Promotions.Add(new(language, kind, GameMonth));
        return true;
    }

    public bool TryPromotePlayerLanguage(string language, FixF11Promotion kind) =>
        CanStartPlayerProductResearch && F11Promote(ProductResearchCompany, language, kind);

    private FixF11Quote F11OperatingQuote(string company, decimal payrollMonths)
    {
        decimal cost = decimal.Round(Math.Max(FixF11Balance.Current.LicenseMinimum, F11Payroll(company)) * payrollMonths);
        return new(cost, F11CanPay(company, cost) ? null : F11Funds);
    }

    private void F11RunRivalLanguageBusiness(AIStudio studio)
    {
        string company = CompetitorAI.IndustryStudioId(studio);
        decimal payroll = F11Payroll(company);
        if (payroll <= 0) return;

        int year = CalendarYearAt(GameMonth);
        var systems = TechAvailability.DeployedSystemsBy(company);
        var planning = F11RivalLanguagePlanning();
        F11ReviewRivalLanguageUse(company, systems, year, planning.Projects[company]);
        if (systems.Count > 0 && !TechAvailability.HasLanguageTraining(company, GameMonth))
        {
            string preferred = TechAvailability.AvailableLanguageIds.Where(language => language != "ASM" &&
                F11LanguageAllowed(company, language) && systems.Any(system => IsLanguageTargetLicensed(company, language, system) &&
                    RivalSoftwareCanUse(company, system, language) &&
                    LanguageResearch.Supplement.QueryLanguageSystem(language, system, year) == TechSupportStatus.Supported))
                .OrderByDescending(language => ReadLanguageFit(language, year).Score(SoftwareCategory.DeveloperTools)).ThenBy(language => language, StringComparer.Ordinal)
                .FirstOrDefault(language => F11LanguageEntitled(company, language) || F11PreviewDeployment(company, language).Allowed);
            if (preferred != null && !F11LanguageEntitled(company, preferred)) F11Deploy(company, preferred);
        }

        // This month must intersect both the annual review and the company’s planning cadence.
        int companyId = PopulationCompany(studio.Name)?.Id ?? 0;
        if (GameMonth % 12 != Math.Max(0, companyId) % 12) return;
        foreach (string language in planning.Publications[company])
            F11ReviewRivalLanguagePublication(company, language, systems, payroll, planning);
    }
}
