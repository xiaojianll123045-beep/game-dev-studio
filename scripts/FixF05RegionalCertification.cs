using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record F05RegionalPermission(string Model, string Region, string Company, bool Approved);
public sealed record F05PublisherLicense(string Model, string Region, string Company, double Fee);
internal sealed record F05ReleaseRoute(string Region, string Publisher, double Fee)
{
    public int? B01RegionalContractSigned { get; init; }
}
internal sealed record F05BuildCertificate(string Model, string Developer, string Build, F05ReleaseRoute[] Routes);

public partial class IndustryCampaignData
{
    public List<F05RegionalPermission> F05RegionalPermissions { get; set; } = new();
    public List<F05PublisherLicense> F05PublisherLicenses { get; set; } = new();

    internal static void ValidateF05RegionalAccess(IndustryCampaignData state)
    {
        static bool Valid(string model, string region, string company) => !string.IsNullOrWhiteSpace(model) &&
            RegionalMarket.Regions.Contains(region) && !string.IsNullOrWhiteSpace(company);
        if (state.F05RegionalPermissions == null || state.F05RegionalPermissions.Any(row => row == null || !Valid(row.Model, row.Region, row.Company)) ||
            state.F05RegionalPermissions.Select(row => (row.Model, row.Region, row.Company)).Distinct().Count() != state.F05RegionalPermissions.Count ||
            state.F05PublisherLicenses == null || state.F05PublisherLicenses.Any(row => row == null || !Valid(row.Model, row.Region, row.Company) ||
                !double.IsFinite(row.Fee) || row.Fee < 0 || row.Fee > 1) ||
            state.F05PublisherLicenses.Select(row => (row.Model, row.Region, row.Company)).Distinct().Count() != state.F05PublisherLicenses.Count)
            throw new JsonException("Invalid regional platform permissions");
    }
}

public partial class GameManager
{
    private static string F05ModelOwner(IndustryPlatformTarget target) => target.Own ? PlayerTechCompany : RivalTechCompany(target.Maker);
    private static string F05ModelKey(IndustryPlatformTarget target) => target.Own
        ? FormattableString.Invariant($"hw/{target.ProductId}") : RivalMarketModelId(target.Maker, target.ModelQuarter);

    internal static bool F05NeedsCertification(IndustryPlatformTarget target, string developer) =>
        target?.Specification?.FirmwareLock == true && F05ModelOwner(target) != developer;

    internal sealed record F05RegionPolicyPreview(IndustryPlatformTarget Target, string Region, string Company,
        bool? DeveloperPermission, double? PublisherFee, string ReasonKey)
    {
        internal string DisabledReason => ReasonKey == null ? null : Loc.Tr(ReasonKey);
    }

    internal F05RegionPolicyPreview PreviewF05RegionPolicy(IndustryPlatformTarget model, string operatorId, string region, string company)
    {
        var target = model == null ? null : model.Own ? ResolveOwnTarget(model.ProductId) : F05SigningTarget(
            new IndustryStudioPlatform(0, model.Maker, model.ModelQuarter, model.Name, model.Sdk, 0, 0, 0, 0, 0));
        if (!HasIndustryCampaign || target?.Specification?.FirmwareLock != true || F05ModelOwner(target) != operatorId ||
            !RegionalMarket.Regions.Contains(region) || string.IsNullOrEmpty(company) || company == operatorId ||
            (company != PlayerTechCompany && HardwareCompanyStudio(company) == null))
            return new(target, region, company, null, null, "fix.f05.target");
        string key = F05ModelKey(target);
        var decision = Industry.F05RegionalPermissions.Find(row => row.Model == key && row.Region == region && row.Company == company);
        var license = Industry.F05PublisherLicenses.Find(row => row.Model == key && row.Region == region && row.Company == company);
        return new(target, region, company, decision?.Approved, license?.Fee, null);
    }

    internal bool SetF05RegionPolicy(string operatorId, F05RegionPolicyPreview quoted, bool? permission, double? publisherFee)
    {
        if (quoted == null || quoted.ReasonKey != null || publisherFee is double fee && (!double.IsFinite(fee) || fee < 0 || fee > 1) ||
            permission == false && IndustryRivalAccessOrder || (quoted.DeveloperPermission == permission && quoted.PublisherFee == publisherFee)) return false;
        var live = PreviewF05RegionPolicy(quoted.Target, operatorId, quoted.Region, quoted.Company);
        if (live.ReasonKey != null || !live.Target.SameModel(quoted.Target) || live.DeveloperPermission != quoted.DeveloperPermission ||
            live.PublisherFee != quoted.PublisherFee) return false;
        string key = F05ModelKey(live.Target);
        Industry.F05RegionalPermissions.RemoveAll(row => row.Model == key && row.Region == quoted.Region && row.Company == quoted.Company);
        if (permission.HasValue) Industry.F05RegionalPermissions.Add(new(key, quoted.Region, quoted.Company, permission.Value));
        Industry.F05PublisherLicenses.RemoveAll(row => row.Model == key && row.Region == quoted.Region && row.Company == quoted.Company);
        if (publisherFee.HasValue) Industry.F05PublisherLicenses.Add(new(key, quoted.Region, quoted.Company, publisherFee.Value));
        return true;
    }

    private bool F05DirectPermission(IndustryPlatformTarget target, string developer, string region)
    {
        if (!F05NeedsCertification(target, developer) || IndustryRivalAccessOrder) return true;
        string key = F05ModelKey(target);
        return Industry.F05RegionalPermissions.Find(row => row.Model == key && row.Region == region && row.Company == developer)?.Approved
            ?? F05DeveloperApproved(target, developer);
    }

    private bool F05PressureAllows(IndustryPlatformTarget target, string company, int month, string region)
    {
        if (company == F05ModelOwner(target)) return true;
        var access = F05HardwareAccess(target, company, month, region);
        return access.CanLicense && !(access.ApprovalMonth > month);
    }

    private bool F05ChannelOpen(string company, string region, int month)
    {
        if (company == PlayerTechCompany) return GameRegionAccess("0", region, month);
        var studio = HardwareCompanyStudio(company);
        return studio != null && !CourtFrozen(studio.Name) && GameRegionAccess(GameRegionRivalOwner(studio.Name), region, month);
    }

    private IEnumerable<F05ReleaseRoute> F05PublisherRoutes(IndustryPlatformTarget target, string developer, string region, int month)
    {
        string key = F05ModelKey(target);
        var licenses = Industry.F05PublisherLicenses.Where(row => row.Model == key && row.Region == region);
        // The platform proprietor can publish itself. Signing a regional publisher that owns a machine does
        // not confer any rights on other machines in the same territory.
        var routes = licenses.Select(row => new F05ReleaseRoute(region, row.Company, row.Fee));
        if (developer == PlayerTechCompany && OpeningRegionalRules.Regions.FirstOrDefault(row => row.Id == region) is { } destination && SelectedRegionalPublisher(destination) is { } selected)
        {
            string company = RivalTechCompany(selected.Name);
            if (company == F05ModelOwner(target)) routes = routes.Append(new(region, company, selected.Fee)
                { B01RegionalContractSigned = selected.B01SignedMonth ?? -1 });
        }
        return routes.Where(row => row.Publisher != developer && F05PressureAllows(target, row.Publisher, month, region) &&
                F05ChannelOpen(row.Publisher, region, month))
            .OrderBy(row => row.Fee).ThenBy(row => row.Publisher, StringComparer.Ordinal);
    }

    private F05ReleaseRoute F05RegionRoute(IndustryPlatformTarget target, string developer, string region, int month, bool distribution)
    {
        if (!F05PressureAllows(target, developer, month, region)) return null;
        if (F05DirectPermission(target, developer, region) && (!distribution || F05ChannelOpen(developer, region, month)))
            return new(region, null, 0);
        return F05NeedsCertification(target, developer) ? F05PublisherRoutes(target, developer, region, month).FirstOrDefault() : null;
    }

    internal F05BuildCertificate CertifyF05Build(IndustryPlatformTarget target, string developer, string build, int month, string language = null)
    {
        if (!F05NeedsCertification(target, developer) || string.IsNullOrEmpty(build) ||
            F05PlatformBlock(target, developer, month, language) != null) return null;
        var routes = RegionalMarket.Regions.Select(region => F05RegionRoute(target, developer, region, month, distribution: true))
            .Where(route => route != null).ToArray();
        return routes.Length == 0 ? null : new(F05ModelKey(target), developer, build, routes);
    }

    internal bool TryF05CertifyStudioBuild(AIStudio studio, AIStudio.AIGameRelease game, IndustryPlatformTarget target, int month,
        out F05BuildCertificate certificate)
    {
        certificate = null;
        string developer = RivalTechCompany(studio.Name);
        if (!F05NeedsCertification(target, developer)) return true;
        if (game.WorkSerial <= 0) return false;
        string build = FormattableString.Invariant($"{game.WorkSerial}/{game.EngineSlot}/{game.ModuleMask}/{game.Score:R}/{game.Production?.B07DefectCount}");
        certificate = CertifyF05Build(target, developer, build, month);
        return certificate != null;
    }

    internal bool F05CertifiedRegion(IndustryPlatformTarget target, F05BuildCertificate certificate, string region, int month)
    {
        if (certificate == null) return true; // Historical releases predate build certification.
        if (target == null || certificate.Model != F05ModelKey(target) || !F05PressureAllows(target, certificate.Developer, month, region)) return false;
        var route = certificate.Routes?.FirstOrDefault(row => row.Region == region);
        if (route == null) return false;
        return route.Publisher == null
            ? F05DirectPermission(target, certificate.Developer, region) && F05ChannelOpen(certificate.Developer, region, month)
            : F05PublisherRoutes(target, certificate.Developer, region, month).Any(row => row.Publisher == route.Publisher);
    }

    internal float SettleF05PublisherFees(GameProject project, GameSalesReceipt receipt)
    {
        var certificate = project.F05Certificate;
        if (certificate == null || receipt.RegionalTrades == null || receipt.Net <= 0) return receipt.Net;
        double storeNet = receipt.RegionalTrades.Sum(trade => trade.StoreNet);
        if (storeNet <= 0) return receipt.Net;
        var target = project.F02SignedTarget;
        string modelId = target == null ? null : GameTradeModelId(target);
        bool identified = receipt.RegionalTrades.Any(trade => trade.B02ModelId != null);
        float remaining = receipt.Net;
        foreach (var route in certificate.Routes.Where(route => route.Publisher != null)) {
            double regionalNet = receipt.RegionalTrades.Where(trade => trade.Region == route.Region &&
                (identified ? trade.B02ModelId == modelId : target == null || trade.Platform == target.Platform)).Sum(trade => trade.StoreNet);
            if (certificate.Developer == PlayerTechCompany && receipt.Trade is { } tradeClose)
                regionalNet = Math.Max(0, regionalNet - tradeClose.Lines.Where(line => B01SameRegionalContract(certificate, route, line) &&
                    (identified ? line.Sku.ModelId == modelId : target == null || line.Sku.Form == target.Platform)).Sum(line => line.Net));
            float fee = (float)Math.Min(remaining, Math.Floor(receipt.Net * regionalNet / storeNet * route.Fee));
            if (fee <= 0) continue;
            if (route.Publisher == PlayerTechCompany) _res.EarnMoney(fee, "publishing", project.Name);
            else if (HardwareCompanyStudio(route.Publisher) is { } publisher)
                ReceiveStudioRevenue(publisher, fee, StudioCashKind.PublishedSale,
                    FormattableString.Invariant($"f05/{project.DesktopId}/{receipt.Month}/{route.Region}"));
            else continue;
            remaining -= fee;
        }
        return remaining;
    }
}

public partial class GameProject
{
    [System.Text.Json.Serialization.JsonInclude]
    internal F05BuildCertificate F05Certificate { get; set; }
}

public partial class GameDevManager
{
    private static string F05BuildLanguage(GameProject project)
    {
        var plan = project.WizardPlan ?? project.BaseProject?.WizardPlan;
        var id = project.PlatformTarget?.SystemId ?? plan?.SystemIds?.FirstOrDefault();
        return id == null ? plan?.LanguageId : plan?.LanguageForSystem(id);
    }

    private string F05BuildVersion(GameProject p)
    {
        string build = FormattableString.Invariant(
            $"{p.DesktopId}/{p.MonthsSpent}/{p.DevProgress:R}/{p.BugCount}/{p.StabilityScore:R}/{p.GraphicsScore:R}/{p.GameplayScore:R}/{p.AudioScore:R}/{p.StoryScore:R}/{p.NetworkScore:R}/{p.Blueprint?.ModuleMask}/{F05BuildLanguage(p)}/{string.Join(',', p.EquippedComponents)}");
        if (p.InstructionBuild is { } isaBuild) build += "/" + JsonSerializer.Serialize(isaBuild);
        if (p.WizardPlan is not { TargetLanguages.Count: > 0 } plan) return build;
        var targets = p.F06MarketSystemIds.Order(StringComparer.Ordinal).Select(id =>
        {
            string language = plan.LanguageForSystem(id);
            return new { id, language, major = plan.TargetLanguageMajors?.GetValueOrDefault(language),
                systemMajor = plan.SystemMajors?.GetValueOrDefault(id), isa = plan.TargetIsasBySystem == null
                    ? plan.TargetInstructionSets?.GetValueOrDefault(id) : plan.TargetIsasBySystem.GetValueOrDefault(id) };
        });
        return build + "/" + JsonSerializer.Serialize(new { EngineVersion = _gm.B07SignedGameEngineVersion(p), Targets = targets });
    }

    internal sealed record F05CertificationPreview(F05BuildCertificate Certificate, string ReasonKey)
    {
        internal string DisabledReason => ReasonKey == null ? null : Loc.Tr(ReasonKey);
    }

    internal F05CertificationPreview PreviewF05Certification(GameProject project)
    {
        if (project == null || !Projects.Contains(project) || !IsMarketEdition(project) ||
            !GameManager.F05NeedsCertification(project.PlatformTarget, GameManager.PlayerTechCompany)) return new(null, "fix.f05.target");
        if (!IsReleaseCandidate(project) || project.DevProgress < 1 || project.Commissions.Any(order => order.B07AwaitingDelivery))
            return new(null, "fix.f05.certification");
        if (F06BuildTechnologyBlock(project, project.F06MarketSystemIds) is { } technology) return new(null, technology);
        if (_gm.B02F05PreparationKey(project) is { } preparation) return new(null, preparation);
        var target = _gm.RivalTargets().FirstOrDefault(model => model.SameModel(project.PlatformTarget));
        string language = F05BuildLanguage(project);
        string reason = _gm.F05PlatformBlock(target, GameManager.PlayerTechCompany, _gm.GameMonth, language);
        if (reason != null) return new(null, reason);
        if (project.Blueprint?.ForTarget(target).Quote(target.Platform, project.EquippedComponents).Fits != true) return new(null, "fix.f05.sdk");
        var certificate = _gm.CertifyF05Build(target, GameManager.PlayerTechCompany, F05BuildVersion(project), _gm.GameMonth, language);
        return certificate == null ? new(null, "fix.f05.access") : new(certificate, null);
    }

    internal bool SubmitF05Certification(GameProject project, F05CertificationPreview quoted)
    {
        if (quoted?.Certificate is not { } submitted || quoted.ReasonKey != null) return false;
        var live = PreviewF05Certification(project).Certificate;
        if (live == null || live.Model != submitted.Model || live.Developer != submitted.Developer || live.Build != submitted.Build ||
            !live.Routes.SequenceEqual(submitted.Routes)) return false;
        project.F05Certificate = live;
        return true;
    }

    private string F05ReleaseBlock(GameProject project)
    {
        if (F06BuildTechnologyBlock(project, project.F06MarketSystemIds) is { } technology) return technology;
        if (!IsMarketEdition(project) || !GameManager.F05NeedsCertification(project.PlatformTarget, GameManager.PlayerTechCompany)) return null;
        var current = PreviewF05Certification(project);
        if (current.ReasonKey != null) return current.ReasonKey;
        var certified = project.F05Certificate;
        return certified?.Build == current.Certificate.Build && certified.Model == current.Certificate.Model &&
            certified.Developer == current.Certificate.Developer && certified.Routes.SequenceEqual(current.Certificate.Routes)
            ? null : "fix.f05.certification";
    }
}
