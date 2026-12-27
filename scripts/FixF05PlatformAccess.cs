using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static readonly Lazy<F05PlatformSettings> F05Settings = new(() => F05PlatformEconomics.Load(
        FileAccess.GetFileAsString("res://data/fix_f05_platforms.json")));
    internal static F05PlatformSettings PlatformEcologyRules => F05Settings.Value;

    private static string F05HardwareKey(IndustryPlatformTarget target, IndustryHardwareProduct own) => target.Own
        ? RivalHardwareId(own) : RivalMarketModelId(target.Maker, target.ModelQuarter);

    private PressureEffects F05HardwareAccess(IndustryPlatformTarget target, string developer, int month, string region = null)
    {
        var own = target.Own ? Hardware.Products.Find(p => p.Id == target.ProductId) : null;
        string owner = target.Own ? PlayerTechCompany : RivalTechCompany(target.Maker);
        var board = target.Specification;
        var product = new PressureProduct(owner, PressureProductKind.Hardware, F05HardwareKey(target, own),
            OpenSource: board is { FirmwareLock: false, Preload.Channel: OsDistributionChannel.OpenSource });
        var market = region == null || board == null ? null : new PressureMarketKey(region, MarketForm(board.Form).ToString(), "hardware");
        return Pressure.GetEffects(product, developer, month, market, product.ProductId);
    }

    internal string F05PlatformBlock(IndustryPlatformTarget target, string developer, int month, string language = null)
    {
        if (target == null) return "fix.f05.target";
        if (developer != F05ModelOwner(target)) {
            if (!RegionalMarket.Regions.Any(region => F05RegionRoute(target, developer, region, month, distribution: false) != null))
                return "fix.f05.access";
            if (target.Specification?.FirmwareLock == true && target.Sdk < PlatformEcologyRules.MinimumClosedSdk)
                return "fix.f05.sdk";
        }
        if (language != null && !NewIsaAllowsLanguage(target.Specification, language)) return "fix.f05.sdk";
        if (language == null && NewIsaForBlueprint(target.Specification) != null &&
            !TechAvailability.AvailableLanguageIds.Any(id => TechAvailability.IsLanguageDeployedBy(developer, id) &&
                NewIsaAllowsLanguage(target.Specification, id))) return "fix.f05.sdk";
        return null;
    }

    private StudioPlatformOffer? F05StudioOffer(AIStudio studio, StudioPlatformOffer offer, int month, bool funded)
    {
        if (offer.SystemId != null) return offer;
        var target = offer.Target;
        var developer = RivalTechCompany(studio.Name);
        if (F05PlatformBlock(target, developer, month) != null) return null;
        bool firstParty = !target.Own && target.Maker == studio.Name;
        var willingness = StudioHardwareAdaptation(target, month, developer, out double surcharge, offer.Audience);
        var type = MarketRivals.Firms.Find(f => f.Name == studio.Name)?.Type switch {
            "platform" => IndustryHardwareAiType.Platform, "silicon" => IndustryHardwareAiType.Technology,
            "toys" => IndustryHardwareAiType.Content, _ => IndustryHardwareAiType.Other
        };
        double launchScore = F05GameLaunchValue(studio, offer, month, developer, out double launchSurcharge);
        double threshold = IndustryHardwareDevelopmentState.AdaptationDecisionThreshold(type);
        if (!firstParty && !funded && willingness + 35 * launchScore <= threshold) return null;
        if (willingness <= threshold && launchScore > 0) surcharge = launchSurcharge;
        return offer with { InstallValue = willingness / 20, LaunchScore = launchScore,
            Fee = Math.Clamp((firstParty ? 0 : offer.Fee) + surcharge, 0, 1) };
    }

    private double F05GameLaunchValue(AIStudio studio, StudioPlatformOffer offer, int month, string developer, out double surcharge)
    {
        surcharge = 0;
        var target = offer.Target;
        if (offer.LaunchAudience <= 0 || target.Specification == null || F05PlatformProduct(target) is not { } product) return 0;
        var listing = FindSdkListing(CurrentModelSdkTarget(target));
        var terms = listing == null ? null : B02SdkTerms(listing);
        double kitDiscount = 1 / (1 + (double)(terms?.Total ?? offer.SdkDue) / Math.Max(1, FixF01SdkBalance.Settings.Model.Total));
        var firm = target.Own ? null : FindRivalFirm(target.Maker);
        string owner = F05ModelOwner(target);
        double leadTime = Math.Max(0, target.PlannedLaunch - month);
        double best = 0;
        foreach (var audience in offer.Audience ?? F05ReadPlatformAudience(target, month)) {
            string region = audience.Region;
            if (!F05HardwareLaunchRegion(product, region, firm, month) ||
                F05RegionRoute(target, developer, region, month, distribution: true) is not { } route) continue;
            var effects = F05HardwareAccess(target, developer, month, region);
            double regionalSurcharge = developer == owner ? 0 : effects.ExtraRoyaltyPoints / 100d;
            double marketing = Math.Min(1, Math.Log(1 + F05PaidHardwarePromotion(product, region, month) / 500d) / 4);
            double demand = Math.Log(1 + offer.LaunchAudience / F05PlatformEconomics.HardwareThreshold(audience.Regional));
            double distributionCost = route.Fee + (developer == owner ? 0 : offer.Fee + regionalSurcharge);
            double value = (.75 * demand + offer.LaunchLineup + marketing) * (.5 + .5 * kitDiscount) *
                (1 - Math.Clamp(distributionCost, 0, 1)) * Math.Clamp(effects.InterfaceMultiplier, 0, 1) /
                (1 + leadTime / PlatformEcologyRules.LaunchGraceMonths);
            if (value <= best) continue;
            best = value;
            surcharge = regionalSurcharge;
        }
        return Math.Min(studio.Strategy == AIStrategy.NicheHunter ? 3.25 : 3, best);
    }

    private double F05VerifiedGameLineup(IndustryPlatformTarget target, IndustryHardwareProduct product, int month)
    {
        int launch = Math.Max(month, target.PlannedLaunch);
        long deadline = (long)launch + PlatformEcologyRules.LaunchGraceMonths;
        double signed = _competitor.UpcomingReleases.Where(entry => entry.studio.IsOperating && !CourtFrozen(entry.studio.Name) &&
                entry.game.ReleaseMonth <= deadline && entry.game.Distribution is { Model: { } model, F05Withdrawn: false } deal &&
                model.SystemId == null && model.ProductId == target.ProductId && model.Maker == target.Maker && model.Quarter == target.ModelQuarter &&
                (deal.F05Launch is { Advance: > 0 } contract && contract.Deadline >= month &&
                    entry.monthsUntil <= Math.Min(deadline, contract.Deadline) - month ||
                 deal.F05Launch == null && deal.F05SupportThrough >= month && F05HasPaidSigning(entry.studio, entry.game)))
            .Sum(entry => (.25 + Math.Clamp(entry.game.Score / 100d, 0, 1)) / (1 + Math.Max(0, entry.monthsUntil) / 3d));
        signed += SignedStudioLibrary().Where(entry => entry.Game.Distribution is { F05SupportThrough: >= 0, Model: { } model } &&
                model.SystemId == null && model.ProductId == target.ProductId && model.Maker == target.Maker && model.Quarter == target.ModelQuarter &&
                entry.Game.ReleaseMonth <= month && entry.Game.ReleaseMonth >= (long)(product.FirstSale?.Month ?? launch) - PlatformEcologyRules.LaunchGraceMonths)
            .Sum(entry => StudioCatalogValue(entry.Game));
        if (target.Own) {
            signed += _devMgr.ReleasedGameSources().Count(game => RunsOn(game.PlatformTarget, product) && OwnCatalogueTitle(game) &&
                game.OriginalReleaseMonth >= (long)(product.FirstSale?.Month ?? launch) - PlatformEcologyRules.LaunchGraceMonths);
        }
        return Math.Log(1 + signed) * PlatformEcologyRules.LaunchCatalogueWeight;
    }

    private double F05PaidHardwarePromotion(IndustryHardwareProduct product, string region, int month) =>
        Hardware.Products.Contains(product) ? Channels.Awards.Where(award => award.Won && award.Bid.Item == RivalHardwareId(product) &&
            award.Bid.Region == region && award.Bid.Close <= month && month - award.Bid.Close < 3).Sum(award => (double)award.Bid.Budget) : 0;

    private bool F05HardwareLaunchRegion(IndustryHardwareProduct product, string region, IndustryRivalFirm firm, int month)
    {
        string owner = firm?.Name ?? PlayerTechCompany;
        var stock = firm == null ? Hardware.Products : firm.Manufacturing.Models;
        var safety = QuoteHardwareSafety(owner, product, region, stock);
        if (!safety.Approved && product.F24Safety?.Any(assessment => assessment.Region == region &&
            assessment.ReadyMonth == safety.ReadyMonth && assessment.ReadyMonth <= Math.Max(month, product.LaunchMonth)) != true) return false;
        var board = product.Blueprint;
        string hardware = firm == null ? RivalHardwareId(product) : RivalRegionalModel(firm, product);
        string manufacturer = firm == null ? PlayerTechCompany : RivalTechCompany(firm.Name);
        var market = new PressureMarketKey(region, MarketForm(board.Form).ToString(), "system");
        var preload = F24ShipmentPreload(manufacturer, hardware, market, board.Preload);
        if (preload == null ? !HardwareFallbackSystem(product, manufacturer).HasValue : preload.HardwareTargetId != hardware ||
            !OsBuyerChannels(MarketBuyer.Manufacturer).Contains(preload.Channel) ||
            !CanShipWithOs(preload.SystemId, preload.MajorVersion, hardware, manufacturer, preload.Channel, market, board)) return false;
        if (HardwareSegment(board) == 0) return true;
        return firm == null ? region == HomeRegion || Channels.Shelves.Any(lot => lot.Device == product.Id && lot.Region == region && lot.Units > 0) ||
                F05PaidHardwarePromotion(product, region, month) > 0 :
            region == BankArea(firm.Name).ToString() || firm.Manufacturing.Dealers.Shelves.Any(lot => lot.Device == product.Id && lot.Region == region && lot.Units > 0);
    }

    internal IndustryStudioDistribution FreezeStudioDistribution(AIStudio studio, AIStrategy strategy, int month, StudioPlatformOffer[] offers)
    {
        if (ControlsCorporateStudio(studio) || offers.Length == 0) return null;
        var eligible = F05EligibleStudioOffers(studio, offers, month);
        return SelectIndustryStudioDistribution(studio.Name, studio.Fans, StudioPlatformPreferences(studio, strategy), eligible);
    }

    internal StudioPlatformOffer[] F05EligibleStudioOffers(AIStudio studio, StudioPlatformOffer[] offers, int month) =>
        StudioSdkOffers(studio, offers, month).Select(offer => F05StudioOffer(studio, offer, month, false))
            .Where(offer => offer.HasValue).Select(offer => offer.Value).ToArray();

    internal static int F05StudioEngineering(IndustryStudioPlatform model) => model == null || model.SystemId != null ? 0 :
        F05PlatformEconomics.EngineeringDelay(PlatformEcologyRules, model.PortCost);

    private static double F05StudioPortFunding(AIStudio studio, int months) =>
        months * (studio.MonthlyStaffCost / (double)Math.Max(1, studio.EmployeeCount));

    internal bool F05StudioCanSign(AIStudio studio, IndustryStudioPlatform platform, int month, StudioPlatformOffer[] offers)
    {
        return F05EligibleStudioOffers(studio, offers, month).Any(candidate => candidate.ProductId == platform.ProductId &&
            candidate.Maker == platform.Maker && candidate.Quarter == platform.Quarter &&
            candidate.SystemId == platform.SystemId && candidate.SystemMajor == platform.SystemMajor &&
            candidate.LanguageId == platform.LanguageId);
    }

    private IEnumerable<IndustryPlatformTarget> F05PrelaunchRivalTargets()
    {
        foreach (var firm in MarketRivals.Firms.Where(IndependentRival)) {
            var model = firm.Manufacturing?.Models.Find(p => p.Id == firm.ModelQuarter + 1);
            if (model == null || firm.ShippedModels.ContainsKey(firm.ModelQuarter) || !F05LaunchReady(model)) continue;
            if (!IndustryHardwareDesign.IsPlatform(model.Blueprint.Form)) continue;
            yield return BuildRivalTarget(firm, firm.ModelQuarter, null);
        }
    }

    private bool F05LaunchReady(IndustryHardwareProduct product) => !product.Retired && !product.Runout &&
        product.RespinDue <= 0 && string.IsNullOrEmpty(product.ClearanceError) && product.F13Service.Incident == null &&
        product.LaunchMonth <= (long)GameMonth + PlatformEcologyRules.LaunchGraceMonths &&
        F05LaunchForecast(product) > 0;

    private long F05LaunchForecast(IndustryHardwareProduct product) => F05LaunchForecast(product, GameMonth);

    private long F05LaunchForecast(IndustryHardwareProduct product, int month) => F05PlatformEconomics.LaunchAudience(PlatformEcologyRules,
        product.Inventory + product.InTransit.Where(lot => lot.DueMonth <= Math.Max(month, product.LaunchMonth)).Sum(lot => (long)lot.Units));

    private IndustryHardwareProduct F05PlatformProduct(IndustryPlatformTarget target) => target.Own
        ? Hardware.Products.Find(p => p.Id == target.ProductId)
        : MarketRivals.Firms.Find(f => f.Name == target.Maker)?.Manufacturing?.Models.Find(p => p.Id == target.ModelQuarter + 1);
}

public partial class GameDevManager
{
    internal sealed record F05RivalPortPreview(IndustryPlatformTarget Target, long Cost, double LaborMultiplier, string ReasonKey)
    {
        internal string DisabledReason => ReasonKey == null ? null : Loc.Tr(ReasonKey);
    }

    private string F05RivalPortBlock(GameProject source, IndustryPlatformTarget target)
    {
        if (Projects.Any(p => p.BaseProject == source && p.PostRelease == PostReleaseType.Port && target.SameModel(p.PlatformTarget)))
            return "fix.f05.target";
        string language = F05BuildLanguage(source);
        return _gm.F05PlatformBlock(target, TechAvailabilityState.PlayerCompanyId, _gm.GameMonth, language) ??
            ((source.Blueprint ?? new DesignBlueprint()).ForTarget(target).Quote(target.Platform, source.EquippedComponents).Fits
                ? null : "fix.f05.sdk");
    }

    internal F05RivalPortPreview PreviewF05RivalPort(GameProject source, IndustryPlatformTarget target)
    {
        var current = _gm.RivalTargets().FirstOrDefault(model => model.SameModel(target));
        if (source?.IsReleased != true || current == null) return new(current, 0, 0, "fix.f05.target");
        string reason = F05RivalPortBlock(source, current);
        if (reason == null && (!RivalPortTargets(source).Any(model => model.SameModel(current)) ||
            !CanCreatePostRelease(PostReleaseType.Port, source))) reason = "fix.f05.busy";
        long cost = GetPostReleaseCost(PostReleaseType.Port, source);
        if (reason == null && !_gm.HasGamePlatformSdk(current.Platform, current, null, _gm.CurrentConsoleGen)) reason = GameManager.SdkRequired;
        if (reason == null && _res.Money < cost) reason = "fix.f05.funds";
        return new(current, cost, _gm.IndustryTech.PortingCostFor(current.Sdk), reason);
    }
}
