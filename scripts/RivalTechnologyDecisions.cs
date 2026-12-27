using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

internal sealed partial record EngineExport
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EngineExport[] RivalAdditionalBuilds { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int RivalLanguageMajor { get; init; }
}

public partial class GameManager
{
    // A bounded shortlist keeps monthly decisions independent of the catalog's long tail.
    private const int RivalTechnologyTargetLimit = 12;
    private const int RivalTechnologyLanguageLimit = 12;

    private EngineExport RivalDesktopExport(string company, SoftwareSystemSupport route, string language) =>
        new(route.SystemId, route.MajorVersion) { ImplementationLanguageId = language, RivalLanguageMajor = F11CompanyMajor(company, language) };

    internal static WizardProjectPlan RivalDesktopWizardPlan(EngineExport build)
    {
        var builds = new[] { build }.Concat(build.RivalAdditionalBuilds ?? Array.Empty<EngineExport>());
        var majors = new Dictionary<string, int>(StringComparer.Ordinal);
        var languages = new Dictionary<string, string>(StringComparer.Ordinal);
        var languageMajors = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var target in builds)
        {
            if (!majors.TryAdd(target.SystemId, target.SystemMajor)) continue;
            if (target.ImplementationLanguageId == null) continue;
            languages.Add(target.SystemId, target.ImplementationLanguageId);
            if (target.RivalLanguageMajor > 0) languageMajors.TryAdd(target.ImplementationLanguageId, target.RivalLanguageMajor);
        }
        return new()
        {
            LanguageId = build.ImplementationLanguageId ?? "", F11LanguageMajor = Math.Max(1, build.RivalLanguageMajor),
            SystemIds = majors.Keys.ToArray(), SystemMajors = majors, TargetLanguageMajors = languageMajors,
            TargetLanguages = languages, ReserveLanguageIds = languages.Values.Distinct(StringComparer.Ordinal)
                .Where(id => id != build.ImplementationLanguageId).ToArray()
        };
    }

    internal double RivalDesktopPortWork(AIStudio studio, EngineExport build, double coreWork, int engineSlot)
    {
        if (build?.RivalAdditionalBuilds is not { Length: > 0 }) return 0;
        var plan = RivalDesktopWizardPlan(build);
        string engine = engineSlot < 0 ? null : Engines[engineSlot].TechHistoryVersionId;
        var rows = plan.SystemIds.Select(id => new AdaptationTarget(id, true, true, Selected: true, IsMain: id == build.SystemId)).ToArray();
        var estimate = ProjectAdaptationRules.Evaluate(plan.LanguageId, engine, rows,
            new AdaptationProjectSize(coreWork, 1, BaseIncludesRouteMultiplier: true), plan.TargetLanguages,
            ProjectAdaptationRules.Portability(this, RivalTechCompany(studio.Name), plan.SystemMajors));
        return Math.Max(0, estimate.TotalPersonMonths - coreWork);
    }

    private RivalSoftwareQuote ExpandRivalSoftwareCoverage(AIStudio studio, string company, int year, decimal cash,
        decimal wage, int staff, RivalSoftwareQuote primary, WizardTechnology tech,
        IEnumerable<(SoftwareSystemSupport support, ProductToolchainDeploymentQuote deployment, (string region, double units)[] installs)> available,
        IEnumerable<string> rankedLanguages, IReadOnlyDictionary<string, double> ecosystem)
    {
        if (staff <= 0 || wage <= 0) return primary;
        var plan = primary.Plan;
        var line = plan.ProductLine;
        var main = line.Targets[0];
        if (!F11LanguageEntitled(company, line.LanguageId)) return primary;
        var offers = available.Where(row => row.support.SystemId != main.SystemId &&
                tech.PlatformFor(row.support.SystemId) == tech.PlatformFor(main.SystemId))
            .Select(row => (row.support, row.deployment, row.installs, Units: row.installs.Sum(install => install.units)))
            .OrderByDescending(row => row.Units * ecosystem[row.support.SystemId])
            .ThenBy(row => row.support.SystemId, StringComparer.Ordinal).ThenByDescending(row => row.support.MajorVersion)
            .DistinctBy(row => row.support.SystemId).Take(RivalTechnologyTargetLimit).ToDictionary(row => row.support.SystemId, StringComparer.Ordinal);
        if (offers.Count == 0) return primary;
        var reader = tech.BuildSoftwareTargetReader(line.EngineId);
        var languages = rankedLanguages.Where(id => F11LanguageEntitled(company, id)).Take(RivalTechnologyLanguageLimit).ToArray();
        var assignment = TechCoverage.Assign(line.LanguageId, languages, offers.Keys, (language, id) =>
            B06SoftwareCanUse(company, id, language, offers[id].support.MajorVersion) &&
            ProjectAdaptationRules.Classify(language, line.EngineId, reader(language, offers[id].support)).CanSelect,
            id => offers[id].Units);
        if (assignment.Count == 0) return primary;
        var allocation = new Dictionary<string, string>(StringComparer.Ordinal) { [main.SystemId] = line.LanguageId };
        var majors = new Dictionary<string, int>(StringComparer.Ordinal) { [main.SystemId] = main.MajorVersion };
        var targets = new List<AdaptationTarget> { reader(line.LanguageId, main) with { Selected = true, IsMain = true } };
        var portability = ProjectAdaptationRules.Portability(this, company, majors);
        var category = (SoftwareCategory)plan.Genre;
        var selected = primary;
        var competing = SoftwareMarketCatalog().Select(item => item.Release).Where(release => release.Plan.Genre == plan.Genre).ToArray();
        decimal distribution = B03QuoteRivalSoftwareChannel(studio, plan, main, year, line.ChannelChoice, MarketOwner(studio.Name),
            StudioOfficeRegion(studio) ?? HomeRegion).Cost;
        foreach (var (id, row) in offers)
        {
            if (line.Targets.Count >= 3 || !assignment.TryGetValue(id, out var language)) continue;
            allocation.Add(id, language);
            majors.Add(id, row.support.MajorVersion);
            targets.Add(reader(language, row.support) with { Selected = true, IsMain = false });
            var estimate = ProjectAdaptationRules.Evaluate(line.LanguageId, line.EngineId, targets,
                new AdaptationProjectSize((double)primary.Work / staff, staff, AdaptationProductKind.Software, BaseIncludesRouteMultiplier: true),
                allocation, portability);
            decimal extra = Math.Max(0m, (decimal)estimate.TotalPersonMonths - selected.Work);
            double buyers = row.installs.Sum(install => install.units * B04SoftwareAdoption(category, install.region, GameMonth, 50) *
                (category == SoftwareCategory.Communications ? FixF10ConnectedShare(install.region, GameMonth) : 1));
            var route = row.support;
            var os = OsProjects.FindProduct(id);
            var channel = B03QuoteRivalSoftwareChannel(studio, plan, route, year, line.ChannelChoice, MarketOwner(studio.Name),
                StudioOfficeRegion(studio) ?? HomeRegion);
            // Installed reach is discounted because the source and new routes can share buyers through compatibility.
            double net = channel.Value(plan, buyers * .5 * ecosystem[id],
                competing.Count(release => SoftwareCanRunOn(release, route)),
                os == null ? 0 : DipPair(studio.Name, RivalSoftwarePublisherName(os.CompanyId))?.Trust ?? 0,
                EcosystemOsAcquisitionPrice(os, route.MajorVersion), extra * wage + row.deployment.Cost, cash);
            if (estimate.Targets.All(target => target.Included) && net > 0 &&
                (selected.Work + extra) * wage + selected.DeploymentCost + row.deployment.Cost + distribution + channel.Cost <= cash)
            {
                line.Targets.Add(route with { DevelopmentLanguageId = language, DevelopmentLanguageMajor = F11CompanyMajor(company, language) });
                distribution += channel.Cost;
                selected = selected with { Work = selected.Work + extra, DeploymentCost = selected.DeploymentCost + row.deployment.Cost,
                    NetValue = selected.NetValue + net };
                continue;
            }
            allocation.Remove(id);
            majors.Remove(id);
            targets.RemoveAt(targets.Count - 1);
        }
        line.ReserveLanguageIds = allocation.Values.Where(id => id != line.LanguageId).Distinct(StringComparer.Ordinal).ToList();
        line.MainProjectWorkMultiplier *= (double)(selected.Work / primary.Work);
        return selected;
    }
}
