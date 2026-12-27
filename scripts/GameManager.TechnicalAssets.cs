#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using static TechnicalAssetPortfolio;

public partial class GameManager
{
    internal TechnicalAssetPortfolio TechnicalAssets => Industry.TechnicalAssets;
    private bool _acquiringTechnicalAsset;

    private Team? TechnicalAssetResearchTeam() => _teamMgr.Teams.FirstOrDefault(team =>
        CanAssignEngineTeam(team) && !TechnicalAssetResearchOccupies(team) && !IndustryTeamOnAuditContract(team) &&
        ProjectedTechnicalAssetWork(team) > 0);

    internal bool TechnicalAssetResearchOccupies(Team team) => HasIndustryCampaign &&
        TechnicalAssets.Capabilities.Values.Any(state => state.Research?.TeamId == team.DesktopId);

    private double ProjectedTechnicalAssetWork(Team team) => team.Members.Sum(member =>
        EngineerAssetWork(member) * team.ProductionAttendance(member, WorkMonthDays, settled: false));

    private static double EngineerAssetWork(Employee member) => Math.Clamp((member.GetSkillLevel(SkillType.Program) + 2) / 8d, .25, 2);

    private (F07MiddlewareOffer? Offer, string[] Systems, bool FullyCovered) TechnicalAssetVendor(TechnicalAssetDefinition asset)
    {
        if (asset.MiddlewareKind == null) return (null, [], false);
        var deployed = TechAvailability.AvailableSystemIds
            .Where(id => TechAvailability.IsSystemDeployedBy(PlayerTechCompany, id)).ToArray();
        var options = (from offer in MiddlewareOffers()
                      where offer.Id == asset.MiddlewareKind || offer.Id.EndsWith("/" + asset.MiddlewareKind, StringComparison.Ordinal)
                      where offer.Seller != PlayerTechCompany && offer.Price > 0 && offer.WorkReduction > 0
                      let systems = deployed.Where(id => MiddlewareSupports(offer, id)).Order(StringComparer.Ordinal).ToArray()
                      where systems.Length > 0
                      let improved = systems.Count(id => TechnicalAssets.LicensedLevel(asset.Id, id) < TechnicalAssetLicenseLevel(offer))
                      orderby improved descending, offer.Price, offer.Id
                      select (Offer: (F07MiddlewareOffer?)offer, Systems: systems, FullyCovered: improved == 0));
        return options.FirstOrDefault((null, Array.Empty<string>(), false));
    }

    private static double TechnicalAssetLicenseLevel(F07MiddlewareOffer offer) => Math.Clamp(offer.WorkReduction * 6, .08, .65);

    internal TechnicalAssetQuote QuoteTechnicalAsset(string id, TechnicalAssetAcquisition mode) =>
        QuoteTechnicalAsset(id, mode, out _, out _, out _);

    private TechnicalAssetQuote QuoteTechnicalAsset(string id, TechnicalAssetAcquisition mode, out Team? team,
        out F07MiddlewareOffer? offer, out string[] systems)
    {
        team = null;
        offer = null;
        systems = [];
        double current = HasIndustryCampaign ? TechnicalAssets.Level(id) : 0;
        var unavailable = new TechnicalAssetQuote(id, mode, 0, 0, current, current, "tech.assets.unavailable");
        if (!CanStartPlayerProductResearch || AcquisitionCareerStopped || IndustryProjectWorkBlocked ||
            !Enum.IsDefined(mode) || Find(id) is not { } asset) return unavailable;
        if (mode == TechnicalAssetAcquisition.License)
        {
            var vendor = TechnicalAssetVendor(asset);
            (offer, systems) = (vendor.Offer, vendor.Systems);
            if (offer == null) return unavailable with { BlockReasonKey = "tech.assets.license_unavailable" };
            double level = TechnicalAssetLicenseLevel(offer);
            string? block = vendor.FullyCovered ? "tech.assets.at_capacity" :
                _res.ResearchSpendableCash(StudioDue) < offer.Price ? "fix.f07.insufficient_funds" : null;
            return new(id, mode, offer.Price, 0, current, Math.Max(current, level), block, offer.Id, offer.Seller);
        }

        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem) ||
            (asset.RequiredTechnology != null && !WorldTechnology.CanUse(PlayerTechCompany, asset.RequiredTechnology))) return unavailable;
        if (TechnicalAssets.Pending(id) != null) return unavailable with { BlockReasonKey = "tech.assets.research_pending" };
        double owned = TechnicalAssets.OwnedLevel(id);
        if (owned >= 1) return unavailable with { BlockReasonKey = "tech.assets.at_capacity" };
        team = TechnicalAssetResearchTeam();
        long fee = ResearchTechnicalAssetCost(asset, owned);
        double required = ResearchTechnicalAssetWork(asset, owned);
        string? researchBlock = team == null ? "dev.no_idle_team" :
            _res.ResearchSpendableCash(StudioDue) < fee ? "fix.f07.insufficient_funds" : null;
        int months = team == null ? 0 : (int)Math.Ceiling(required / Math.Max(.01, ProjectedTechnicalAssetWork(team)) + 1 - TechnicalAssetMonthShare(GameMonth, BusinessDay));
        return new(id, mode, fee, months, current, Math.Max(AfterResearch(owned, asset.ResearchGain), TechnicalAssets.LicensedLevel(id)), researchBlock);
    }

    private static long ResearchTechnicalAssetCost(TechnicalAssetDefinition asset, double owned) =>
        (long)Math.Ceiling(asset.PrototypeCost * (1 + owned * .65));
    private static double ResearchTechnicalAssetWork(TechnicalAssetDefinition asset, double owned) => asset.PersonMonths * (1 + owned * .5);
    private double TechnicalAssetMonthShare(int month, int day) =>
        Math.Clamp((double)(_calendar.Start(month + 1) + 1 - day) / _calendar.MonthLength(month), 0, 1);

    internal bool TryAcquireTechnicalAsset(string id, TechnicalAssetAcquisition mode)
    {
        if (_acquiringTechnicalAsset) return false;
        var quote = QuoteTechnicalAsset(id, mode, out var team, out var offer, out var systems);
        if (!quote.Allowed) return false;
        _acquiringTechnicalAsset = true;
        try
        {
            if (mode == TechnicalAssetAcquisition.License && offer != null)
            {
                if (!_res.PostExactCorporateCash(-quote.Cost, "engine_license", detail: offer.Id)) return false;
                TechnicalAssets.GrantLicense(id, new(offer.Id, offer.Seller, GameMonth, offer.Price, TechnicalAssetLicenseLevel(offer), systems));
                CreditEngineVendor(offer.Seller, offer.Price, "company-technical-asset/" + id);
                return true;
            }
            if (team == null || Find(id) is not { } asset || !_res.SpendResearchPortfolio((long)quote.Cost, "company-technical-asset/" + id))
                return false;
            double required = ResearchTechnicalAssetWork(asset, TechnicalAssets.OwnedLevel(id));
            TechnicalAssets.Start(id, new(team.DesktopId, GameMonth, BusinessDay, GameMonth - 1, required, required, asset.ResearchGain, (long)quote.Cost));
            team.Task = TeamTask.DevelopEngine;
            return true;
        }
        finally { _acquiringTechnicalAsset = false; }
    }

    private void AdvanceTechnicalAssetResearch()
    {
        if (!HasIndustryCampaign || AcquisitionCareerStopped || IndustryProjectWorkBlocked || _debtMgr.CrashRecoveryMonths > 0 ||
            !ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem)) return;
        int month = GameMonth - 1;
        foreach (var asset in Catalog)
        {
            if (TechnicalAssets.Pending(asset.Id) is not { } order || month < order.StartedMonth || month <= order.LastWorkMonth) continue;
            var team = _teamMgr.Teams.Find(t => t.DesktopId == order.TeamId);
            if (team == null || team.CurrentProject != null || team.CurrentContract != null ||
                team.Task is not (TeamTask.None or TeamTask.DevelopEngine)) team = TechnicalAssetResearchTeam();
            if (team == null || IndustryTeamOnAuditContract(team)) continue;
            team.Task = TeamTask.DevelopEngine;
            double work = team.Members.Sum(member => EngineerAssetWork(member) * team.ProductionAttendance(member, WorkMonthDays)) *
                team.MonthlyWorkShare(WorkMonthDays);
            if (month == order.StartedMonth)
                work *= TechnicalAssetMonthShare(month, order.StartedDay);
            if (TechnicalAssets.Progress(asset.Id, month, work, team.DesktopId)) team.Task = TeamTask.None;
        }
    }

    internal void RecordTechnicalAssetRelease(GameProject project, string? newlyReleasedSystemId = null)
    {
        if (!HasIndustryCampaign || !project.IsReleased || project.PostRelease is not (PostReleaseType.None or PostReleaseType.Sequel or PostReleaseType.Port))
            return;
        string release = "game/" + project.DesktopId;
        bool port = project.PostRelease == PostReleaseType.Port;
        double scale = .5 + .5 * Math.Clamp(project.Scale, 0, 1);
        bool inHouse = project.WizardPlan is { } technology ? technology.EngineId == null : string.IsNullOrEmpty(project.EngineName);
        var skills = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            [Rendering] = (inHouse ? .11 : .056) * project.ModuleProgressVisual * scale,
            [Input] = (inHouse ? .09 : .052) * project.ModuleProgressCore * scale,
            [Audio] = (inHouse ? .10 : .044) * project.ModuleProgressAudio * scale,
            [Assets] = .10 * Math.Max(project.ModuleProgressVisual, project.ModuleProgressStory) * scale,
            [Testing] = .11 * project.ModuleProgressStability * scale,
            [Build] = .08 * scale,
            [Network] = project.OnlineServices ? .11 * project.ModuleProgressOnline * scale : 0
        };
        if (port)
        {
            skills.Clear();
            skills[Testing] = .04;
            skills[Build] = .05;
            skills[Portability] = .075;
        }

        if (newlyReleasedSystemId == null) TechnicalAssets.RecordDelivery(release, skills);
        if (project.WizardPlan is not { } plan) return;
        var systems = project.F06MarketSystemIds.Distinct(StringComparer.Ordinal).ToArray();
        foreach (string system in systems)
        {
            if (newlyReleasedSystemId != null && system != newlyReleasedSystemId) continue;
            string language = plan.TargetLanguages?.GetValueOrDefault(system) ?? plan.LanguageId;
            bool migrated = port || !string.Equals(system, plan.SystemIds.FirstOrDefault(), StringComparison.Ordinal);
            if (migrated) skills[Portability] = .09 * scale;
            else skills.Remove(Portability);
            if (TechnicalAssets.RecordVerifiedRoute(release, language, system, skills) && migrated)
                TechnicalAssets.RecordDelivery("migration/" + release + "/" + system, new Dictionary<string, double> { [Portability] = .055 * scale });
        }
    }

    internal void RecordTechnicalAssetRelease(SoftwareRelease release)
    {
        if (!HasIndustryCampaign) return;
        var plan = release.Plan;
        var category = (SoftwareCategory)plan.Genre;
        var line = plan.ProductLine;
        string receipt = "software/" + plan.DesktopId;
        double quality = .5 + .5 * Math.Clamp(release.Rating / 100d, 0, 1);
        var skills = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            [Rendering] = category == SoftwareCategory.Media ? .07 * quality : 0,
            [Input] = .045 * quality,
            [Audio] = category == SoftwareCategory.Media ? .05 * quality : 0,
            [Assets] = category == SoftwareCategory.Media ? .06 * quality : 0,
            [Testing] = .08 * quality,
            [Build] = (category == SoftwareCategory.DeveloperTools || line?.F11BuildTool == true ? .10 : .05) * quality,
            [Network] = category == SoftwareCategory.Communications || FixF09SoftwareBusiness.HostingWeight(plan) > 0 ? .08 * quality : 0
        };
        TechnicalAssets.RecordDelivery(receipt, skills);
        if (line == null || release.ProductLine?.SupportedSystems is not { Count: > 0 } systems) return;
        string main = line.Targets.FirstOrDefault()?.SystemId ?? systems[0].SystemId;
        foreach (var system in systems)
        {
            bool migrated = system.SystemId != main;
            if (migrated) skills[Portability] = .08 * quality;
            else skills.Remove(Portability);
            string language = SoftwareProductLine.DevelopmentLanguage(line, system);
            RecordTechnicalAssetMigration(receipt, language, system.SystemId, skills, migrated ? .05 * quality : 0);
        }
    }

    internal void RecordTechnicalAssetSoftwarePort(SoftwareRelease release, SoftwareSystemSupport target)
    {
        if (!HasIndustryCampaign || release.Plan.ProductLine is not { } line ||
            release.ProductLine?.SupportedSystems.Contains(target) != true) return;
        string language = SoftwareProductLine.DevelopmentLanguage(line, target);
        var skills = new Dictionary<string, double>(StringComparer.Ordinal) { [Testing] = .035, [Build] = .045, [Portability] = .08 };
        RecordTechnicalAssetMigration("software/" + release.Plan.DesktopId, language, target.SystemId, skills, .055);
    }

    private void RecordTechnicalAssetMigration(string release, string language, string system,
        IReadOnlyDictionary<string, double> skills, double contribution)
    {
        if (TechnicalAssets.RecordVerifiedRoute(release, language, system, skills) && contribution > 0)
            TechnicalAssets.RecordDelivery("migration/" + release + "/" + system,
                new Dictionary<string, double> { [Portability] = contribution });
    }
}
