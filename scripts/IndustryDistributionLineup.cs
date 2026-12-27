using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private bool ChannelCompatible(GameProject g, IndustryHardwareProduct p) => g.PlatformTarget == null ?
        g.Platform == Platform.All || g.Platform == DevicePlatform(p.Blueprint.Form) : RunsOn(g.PlatformTarget,p);

    // A released port reaches another platform even when the original retains its signed target.
    private static HashSet<GameProject> DistributedSourcePorts(IEnumerable<GameProject> catalogue) => catalogue
        .Where(p => p.IsReleased && p.PostRelease == PostReleaseType.Port && p.BaseProject?.PlatformTarget is { Own:true } source && !source.SameModel(p.PlatformTarget))
        .Select(p => p.BaseProject).ToHashSet();
    private DistributionRights FirstPartyRights(GameProject g, bool ported)
    {
        if (g.PostRelease == PostReleaseType.Port || g.PlatformTarget?.Own != true || ported) return DistributionRights.Multi;
        return Channels.FirstPartyWindows.TryGetValue(g.DesktopId,out int until)
            ? IndustryDistributionMarket.Rights(true,until,GameMonth) : DistributionRights.Exclusive;
    }
    private bool CanBookPcPort(GameProject g) => OwnCatalogueTitle(g) && g.PlatformTarget?.Own == true && !FranchiseHoldsWork(g.PlatformCatalogId) &&
        _devMgr.NextPortPlatform(g) == Platform.PC && GameDevManager.CanCreatePostRelease(PostReleaseType.Port,g);

    private bool BookDistributionPort(GameProject g, bool timed, int months = 12)
    {
        if (!CanBookPcPort(g) || timed && (IndustryRivalAccessOrder || !IndustryDistributionTerms.ValidExclusiveMonths(months))) return false;
        long cost = GameDevManager.GetPostReleaseCost(PostReleaseType.Port,g);
        if (!_devMgr.CommissionRecovery(g,PostReleaseType.Port,cost)) return false;
        if (timed) {
            var port = _devMgr.Projects.Last(p => p.BaseProject == g && p.PostRelease == PostReleaseType.Port && p.Platform == Platform.PC && p.RecoveryWork != null);
            int opens = GameMonth + months;
            port.RecoveryWork = port.RecoveryWork with { DueDay = Math.Max(port.RecoveryWork.DueDay,_calendar.Start(opens)) };
            Channels.FirstPartyWindows[g.DesktopId] = opens - 1;
        }
        return true;
    }
    private bool CatalogModelRunsOn(IndustryPlatformTarget target, IndustryHardwareProduct product, IndustryRivalFirm firm)
    {
        if (target is not { SystemId: null } || target.Platform != DevicePlatform(product.Blueprint.Form)) return false;
        if (target.Own)
            return (firm == null || firm.AcquiredPlayerHardware) && target.Specification is { } spec &&
                RunsOnProduct(target.ProductId, spec, product, firm?.Manufacturing.Models);
        return firm != null && target.Maker == firm.Name && target.ModelQuarter == product.Id - 1;
    }

    private bool CatalogModelRunsOn(IndustryStudioPlatform model, IndustryHardwareProduct product, IndustryRivalFirm firm) =>
        model is { SystemId: null } && (model.ProductId > 0
            ? (firm == null ? StudioRunsOn(model, product) : firm.AcquiredPlayerHardware &&
                firm.Manufacturing.Models.Find(source => source.Id == model.ProductId) is { } source &&
                RunsOnProduct(source.Id, source.Blueprint, product, firm.Manufacturing.Models))
            : firm != null && model.Maker == firm.Name && model.Quarter == product.Id - 1);

    private IEnumerable<CatalogEntry> DistributionLineup(IndustryHardwareProduct product, IndustryRivalFirm firm,
        Platform platform, string region, int month,
        IEnumerable<(GameProject Game, string Owner, int First, int Lifetime)> games)
    {
        foreach (var (game, owner, first, lifetime) in games)
        {
            if (first > month || month - first >= lifetime || string.IsNullOrEmpty(game.DesktopId)) continue;
            var signed = game.F02SignedTarget;
            // A signed native build is distinct from the OS-labelled ports of the same release.
            var modelTarget = CatalogModelRunsOn(signed, product, firm) ? signed : null;
            if (modelTarget == null && game.WizardPlan?.SystemIds is { Length: > 0 } ids)
                foreach (string id in ids)
                    if (id.StartsWith("isa-model/", StringComparison.Ordinal) && int.TryParse(id.AsSpan("isa-model/".Length), out int modelId) &&
                        (signed?.ProductId == modelId ? signed : ResolveOwnTarget(modelId)) is { } native && CatalogModelRunsOn(native, product, firm))
                    {
                        modelTarget = native;
                        break;
                    }
            // Legacy projects without a signed target or OS tags still have a native broad-platform build.
            bool legacy = signed == null && game.WizardPlan?.SystemIds is not { Length: > 0 } && !game.B02RequiresExplicitSystems &&
                (game.Platform == Platform.All || game.Platform == platform);
            if ((modelTarget != null || legacy) && B02GameCohortReach(game, owner, region, platform, month, modelTarget) > 0)
                yield return new(game.DesktopId, (int)game.Genre, game.ReleaseReviewScore / (double)GameProject.MaxScore);
        }

        foreach (var (studio, game, remaining) in _competitor.UpcomingReleases)
        {
            if (!studio.IsOperating || CourtFrozen(studio.Name) || game.Distribution is not { F05Withdrawn: false } deal ||
                !CatalogModelRunsOn(deal.Model, product, firm) || !F05HasPaidSigning(studio, game) ||
                deal.F05Launch is { } contract && (contract.Deadline < month || contract.AgreedMonth > month + PlatformEcologyRules.LaunchGraceMonths ||
                    remaining > contract.Deadline - month) ||
                deal.F05Launch == null && game.ReleaseMonth > month + PlatformEcologyRules.LaunchGraceMonths ||
                !GameRegionAccess(F02Rival(studio), region, month)) continue;
            string id = CompetitorAI.GetRivalWorkId(studio, game) ?? DistributionRenewalKey(studio, game);
            double discount = Math.Min(.5, PlatformEcologyRules.LaunchCatalogueWeight) / (1 + Math.Max(0, remaining));
            yield return new(id, (int)game.Genre, discount * Math.Clamp(game.Score / GameProject.MaxScore, 0, 1));
        }
    }

    private IEnumerable<(GameProject Game, string Owner, int First, int Lifetime)> HardwareCatalogGames(IndustryHardwareProduct product,
        IndustryRivalFirm firm, IEnumerable<(GameProject Game, string Owner, int First, int Lifetime)> released)
    {
        foreach (var entry in released ?? B02OsGameCatalog()) yield return entry;
        if (product.FirstSale != null || product.LaunchMonth > GameMonth) yield break;
        // Prepared, released editions open as soon as their signed model ships this month.
        foreach (var game in _devMgr.ReleasedGameSources())
            if (game.Market != null && game.PlatformTarget is { } target &&
                (target.Own ? target.ProductId == product.Id : target.ModelQuarter == product.Id - 1) &&
                CatalogModelRunsOn(target, product, firm) && target.PlannedLaunch <= GameMonth && ActualTargetLaunch(target) == null)
                yield return (game, "0", Math.Max(target.PlannedLaunch, game.OriginalReleaseMonth), game.SalesLifetimeMonths);
    }
    private double BlueOceanAppeal(IndustryHardwareProduct p, IndustryHardwareQuote q, GameProject game) =>
        game == null || p.Blueprint.Form != IndustryDevice.Handheld || p.Blueprint.RiskProduction ? 0 :
        IndustryDistributionMarket.ValueAppeal(q.Retail/q.Envelope.Price,q.UnitBom/q.Envelope.Price,q.Watts/q.Envelope.Watts,
            game.ReleaseReviewScore,game.EffectiveGameplayScore) * Math.Clamp(q.Yield,0,1);
    private GameProject ChannelFlagship(IndustryHardwareProduct p, IEnumerable<GameProject> works) =>
        Channels.Flagships.TryGetValue(p.Id,out string id) ? works.FirstOrDefault(g => g.DesktopId == id && OwnCatalogueTitle(g) && ChannelCompatible(g,p)) : null;
    private bool SetDistributionFlagship(int device, string id)
    {
        var p = Hardware.Products.Find(p => p.Id == device && !p.Retired && p.Blueprint.Form == IndustryDevice.Handheld);
        if (p == null || Channels.Flagships.GetValueOrDefault(device) == id || !_devMgr.ReleasedGameSources().Any(g => g.DesktopId == id && OwnCatalogueTitle(g) &&
            ChannelCompatible(g,p) && !FranchiseHoldsWork(g.PlatformCatalogId)) || !_res.SpendMoney(600,"marketing",p.Name)) return false;
        Channels.Flagships[device] = id;
        return true;
    }
    internal sealed record DistributionSigning(string Key, string Studio, string Title, IndustryStudioPlatform Platform,
        int Launch, int Cost, int EngineeringMonths, bool Prelaunch);
    internal IEnumerable<DistributionSigning> DistributionSignings(DistributionRights rights, int months = 12)
    {
        if (!Enum.IsDefined(rights) || rights != DistributionRights.Multi && IndustryRivalAccessOrder ||
            rights == DistributionRights.Timed && !IndustryDistributionTerms.ValidExclusiveMonths(months)) yield break;
        foreach (var pending in _competitor.UpcomingReleases.Where(t => t.studio.IsOperating && !ControlsCorporateStudio(t.studio))) {
            var game = pending.game;
            string key = DistributionRenewalKey(pending.studio, game);
            if (game.F04Launch is not {} announcement || announcement.AnnouncedMonth > GameMonth ||
                F05HasPaidSigning(pending.studio, game) || game.Distribution is { Exclusive: true } ||
                game.Distribution?.Model?.SystemId != null || game.ReleaseMonth < GameMonth) continue;
            var models = StudioPlatforms(pending.studio, GameMonth, funded: true).ToArray();
            foreach (var model in models.Where(m => m.ProductId > 0)) {
                double alternative = Math.Max(1.65,models.Where(m => m != model).Select(m => m.Score).DefaultIfEmpty(0).Max());
                double premium = rights == DistributionRights.Exclusive ? 2.5 : rights == DistributionRights.Timed ? 1.6 : 1;
                double cost = (600 + pending.studio.Fans * .012 + Math.Max(0,game.Score) * 18) * premium * (1 + Math.Max(0,alternative-model.Score));
                if (rights != DistributionRights.Multi) {
                    double ask = DiplomacyAsk(pending.studio, game, model, models, rights == DistributionRights.Timed);
                    if (rights == DistributionRights.Timed) ask *= IndustryDistributionTerms.ExclusivePriceFactor(months);
                    if (!double.IsFinite(ask) || ask < 0 || ask > int.MaxValue) continue;
                    cost = Math.Max(cost, ask);
                }
                var schedule = F05ScheduleDistribution(game, model);
                // The advance underwrites the additional port work as well as the rights.
                double fundedCost = cost + F05StudioPortFunding(pending.studio, schedule.Delay);
                if (!double.IsFinite(fundedCost) || fundedCost < 0 || fundedCost > int.MaxValue) continue;
                yield return new(key,pending.studio.Name,game.Name,model,schedule.Launch,(int)Math.Ceiling(fundedCost),schedule.Delay,schedule.Prelaunch);
            }
        }
    }
    internal sealed record GameDistributionQuote(DistributionSigning Offer, DistributionRights Rights, int Months, double Rate, string Reason);

    internal GameDistributionQuote PreviewGameDistribution(string key, int device, DistributionRights rights, int months, double? rate = null)
    {
        var offer = DistributionSignings(rights, months).FirstOrDefault(o => o.Key == key && o.Platform.ProductId == device);
        double effectiveRate = rate ?? offer?.Platform.Fee ?? 0;
        string reason = offer == null ? "unavailable" : !CanSignGameRoyalty(offer.Platform, effectiveRate) ? "rate" :
            !_res.CanSpendExactMoney(offer.Cost) ? "funds" : null;
        return new(offer, rights, months, effectiveRate, GameTradeReason(reason));
    }

    internal bool SignDistributionTitle(string key, int device, DistributionRights rights, int months = 12, bool autoRenew = true, int? quotedAdvance = null)
    {
        var quote = PreviewGameDistribution(key, device, rights, months);
        return quote.Offer != null && (!quotedAdvance.HasValue || quote.Offer.Cost == quotedAdvance.Value) && ApplyGameDistribution(quote, autoRenew);
    }

    internal bool ApplyGameDistribution(GameDistributionQuote quote, bool autoRenew)
    {
        if (quote is not { Offer: { } offer, Reason: null } ||
            PreviewGameDistribution(offer.Key, offer.Platform.ProductId, quote.Rights, quote.Months, quote.Rate) != quote) return false;
        string key = offer.Key;
        var rights = quote.Rights;
        int months = quote.Months;
        int index = _competitor.UpcomingReleases.FindIndex(t => DistributionRenewalKey(t.studio, t.game) == key);
        if (index < 0 || !_res.SpendMoney(offer.Cost,"publishing",offer.Title)) return false;
        var pending = _competitor.UpcomingReleases[index];
        var game = pending.game;
        game.ReleaseMonth = offer.Launch;
        game.Distribution = new(offer.Platform with { Fee = quote.Rate },rights != DistributionRights.Multi,game.Distribution?.Alternative ?? 0,
            rights == DistributionRights.Timed ? offer.Launch + months - 1 : -1,AlternativeName:game.Distribution?.AlternativeName) {
                F05Launch = offer.Prelaunch ? F05NewLaunchContract(offer.Platform, offer.Launch, offer.Cost,
                    rights == DistributionRights.Timed ? months : 0) : null,
                F05SupportThrough = offer.Launch + PlatformEcologyRules.ExitReviewMonths - 1
            };
        if (!offer.Prelaunch) ReceiveStudioRevenue(pending.studio, offer.Cost, StudioCashKind.Contract, game.WorkSerial.ToString());
        _competitor.UpcomingReleases[index] = (pending.studio,game,pending.monthsUntil + offer.EngineeringMonths);
        Channels.StudioSignings.Add(key);
        if (rights == DistributionRights.Timed)
            Channels.ExclusiveRenewals[DistributionRenewalKey(pending.studio, game)] = new(months, DistributionRenewalCost(game, months), autoRenew);
        if (!offer.Prelaunch && rights != DistributionRights.Multi) DipPact(RivalPlayer,pending.studio.Name,CompetitorPact.Exclusive,game.Distribution.Until < 0 ? int.MaxValue : game.Distribution.Until+1);
        DipDelivered(RivalPlayer,pending.studio.Name);
        return true;
    }
    private static int DistributionRenewalCost(AIStudio.AIGameRelease game, int months = 12) =>
        (int)Math.Min(int.MaxValue, Math.Ceiling((1000 + .45 * game.Distribution.ModelCopies) * IndustryDistributionTerms.ExclusivePriceFactor(months)));
    private bool RenewDistributionTitle(AIStudio studio, string key, int months = 12, int? contractedCost = null)
    {
        if (IndustryRivalAccessOrder || !studio.IsOperating || ControlsCorporateStudio(studio) || !IndustryDistributionTerms.ValidExclusiveMonths(months)) return false;
        int index = studio.Releases.FindIndex(g => StudioTitleKey(studio.Name,g) == key);
        if (index < 0) return false;
        var game = studio.Releases[index];
        var deal = game.Distribution;
        if (IsOriginalContractWork(studio, game) || deal is not { Exclusive:true, Model.ProductId: > 0 } || deal.Until < GameMonth || deal.Until - GameMonth >= 3) return false;
        int cost = DistributionRenewalCost(game, months);
        if (contractedCost.HasValue && contractedCost.Value != cost) return false;
        if (!_res.SpendMoney(cost,"publishing",game.Name)) return false;
        ReceiveStudioRevenue(studio, cost, StudioCashKind.Contract, game.WorkSerial.ToString());
        game.Distribution = deal with { Until = deal.Until + months };
        studio.Releases[index] = game;
        DipPact(RivalPlayer,studio.Name,CompetitorPact.Exclusive,game.Distribution.Until+1); DipDelivered(RivalPlayer,studio.Name);
        return true;
    }

}
