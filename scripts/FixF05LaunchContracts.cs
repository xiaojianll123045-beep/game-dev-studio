using System;
using System.Linq;

public sealed record F05LaunchContract(int BuyerProductId, string Buyer, int AgreedMonth, int Deadline, int Advance, int ExclusiveMonths);

public partial class GameManager
{
    internal sealed record F05SigningPreview(DistributionSigning Offer, string ReasonKey)
    {
        internal string DisabledReason => ReasonKey == null ? null : Loc.Tr(ReasonKey);
    }

    internal F05SigningPreview PreviewF05DistributionSigning(string key, int device, DistributionRights rights, int months = 12)
    {
        if (!HasIndustryCampaign) return new(null, "fix.f05.target");
        var pending = _competitor.UpcomingReleases.FirstOrDefault(p => DistributionRenewalKey(p.studio, p.game) == key);
        var target = ResolveOwnTarget(device);
        if (pending.studio == null || target == null || F05HasPaidSigning(pending.studio, pending.game))
            return new(null, "fix.f05.target");
        string block = F05PlatformBlock(target, RivalTechCompany(pending.studio.Name), GameMonth);
        if (block != null) return new(null, block);
        var offer = DistributionSignings(rights, months).FirstOrDefault(o => o.Key == key && o.Platform.ProductId == device);
        return new(offer, offer == null ? "fix.f05.target" : _res.Money < offer.Cost ? "fix.f05.funds" : null);
    }

    private bool F05HasPaidSigning(AIStudio studio, AIStudio.AIGameRelease game) =>
        game.Distribution is { F05SupportThrough: >= 0 } || Channels.StudioSignings.Contains(DistributionRenewalKey(studio, game)) ||
        Channels.StudioSignings.Contains(StudioTitleKey(studio.Name, game));

    internal (int Launch, int Delay, bool Prelaunch) F05ScheduleDistribution(AIStudio.AIGameRelease game, IndustryStudioPlatform model)
    {
        var target = F05SigningTarget(model);
        int delay = game.Distribution?.Model is { } prior && target?.SameModel(F05SigningTarget(prior)) == true
            ? 0 : F05StudioEngineering(model);
        int delivery = Math.Max(GameMonth, game.ReleaseMonth) + delay;
        return (Math.Max(delivery, target?.PlannedLaunch ?? delivery), delay, target != null && ActualTargetLaunch(target) == null);
    }

    private IndustryPlatformTarget F05SigningTarget(IndustryStudioPlatform model) => StudioSalesTarget(model) ??
        (model is { ProductId: 0 } ? F05PrelaunchRivalTargets().FirstOrDefault(t => t.Maker == model.Maker && t.ModelQuarter == model.Quarter) : null);

    private double F05LaunchCatalogue(int productId, string maker, int quarter) => _competitor.UpcomingReleases
        .Where(entry => entry.game.Distribution is { F05Launch: { } contract, Model: { } model } && entry.studio.IsOperating &&
            model.ProductId == productId && model.Maker == maker && model.Quarter == quarter &&
            contract.AgreedMonth <= GameMonth + PlatformEcologyRules.LaunchGraceMonths && contract.Deadline >= GameMonth)
        .Sum(entry => PlatformEcologyRules.LaunchCatalogueWeight * (.25 + Math.Clamp(entry.game.Score / 100d, 0, 1)) /
            (1 + Math.Max(0, entry.monthsUntil)));

    internal F05LaunchContract F05NewLaunchContract(IndustryStudioPlatform model, int launch, int advance, int exclusiveMonths) =>
        new(model.ProductId, model.Maker, launch, launch + PlatformEcologyRules.LaunchGraceMonths, advance, exclusiveMonths);

    internal void F05CancelLaunch(AIStudio studio, AIStudio.AIGameRelease game, bool platformMissed)
    {
        if (game.Distribution?.F05Launch is not { } contract) return;
        int damages = platformMissed ? (int)Math.Floor(contract.Advance * PlatformEcologyRules.LaunchCancellationShare) : 0;
        if (damages > 0) ReceiveStudioRevenue(studio, damages, StudioCashKind.Contract, game.WorkSerial.ToString());
        int refund = contract.Advance - damages;
        if (contract.BuyerProductId > 0) {
            _res.EarnMoney(refund, "publishing", game.Name);
            Channels.StudioSignings.Remove(DistributionRenewalKey(studio, game));
            Channels.ExclusiveRenewals.Remove(DistributionRenewalKey(studio, game));
        } else if (RivalStudio(contract.Buyer) is { } buyer) {
            buyer.PostCash(refund, StudioCashKind.Contract, game.WorkSerial.ToString());
        }
    }

    internal bool F05CloseLaunch(AIStudio studio, ref AIStudio.AIGameRelease game, int progressRemaining, int month,
        Func<AIStudio.AIGameRelease, bool> ship)
    {
        var deal = game.Distribution;
        if (deal?.F05Launch is not { } contract) return false;
        var target = StudioSalesTarget(deal.Model);
        bool shipped = target != null && ActualTargetLaunch(target) <= month;
        if (month >= contract.AgreedMonth && month <= contract.Deadline && progressRemaining <= 0 && shipped && !CourtFrozen(studio.Name) &&
            TryF05CertifyStudioBuild(studio, game, target, month, out _)) {
            int until = contract.ExclusiveMonths > 0 ? month + contract.ExclusiveMonths - 1 : -1;
            var ready = game;
            ready.Distribution = deal with { F05Launch = null, Until = until, F05SupportThrough = month + PlatformEcologyRules.ExitReviewMonths - 1 };
            if (ship(ready)) {
                game = ready;
                ReceiveStudioRevenue(studio, contract.Advance, StudioCashKind.Contract, game.WorkSerial.ToString());
                if (deal.Exclusive) DipPact(contract.BuyerProductId > 0 ? RivalPlayer : contract.Buyer,
                    studio.Name, CompetitorPact.Exclusive, until < 0 ? int.MaxValue : until + 1);
                return true;
            }
        }
        if (month < contract.Deadline) return false;
        F05CancelLaunch(studio, game, !shipped && progressRemaining <= 0 && !CourtFrozen(studio.Name));
        game.Distribution = null;
        return progressRemaining <= 0 && !CourtFrozen(studio.Name);
    }
}

public partial class CompetitorAI
{
    internal void RemoveF05ScheduledTitles(Func<AIStudio, bool> remove)
    {
        for (int i = UpcomingReleases.Count - 1; i >= 0; i--) {
            var entry = UpcomingReleases[i];
            if (!remove(entry.studio)) continue;
            _gm?.F05CancelLaunch(entry.studio, entry.game, false);
            UpcomingReleases.RemoveAt(i);
        }
    }

    internal void SettleF05LaunchContracts(int month)
    {
        if (!UpcomingReleases.Any(x => x.game.Distribution?.F05Launch != null)) return;
        for (int i = UpcomingReleases.Count - 1; i >= 0; i--) {
            var entry = UpcomingReleases[i];
            if (entry.game.Distribution?.F05Launch == null) continue;
            string signedId = _gm.HasIndustryCampaign ? GetRivalWorkId(entry.studio, entry.game) : null;
            bool legacySigned = signedId != null && _gm.LegacyProductionContracts.Contains(signedId);
            bool shipped = false;
            var production = entry.game.Production;
            var externalEngine = entry.game.ExternalEngine;
            var productionCost = entry.game.ProductionCost;
            bool ready = _gm.F05CloseLaunch(entry.studio, ref entry.game, entry.monthsUntil, month, title =>
            {
                var launch = (entry.studio, title, entry.monthsUntil);
                shipped = B07ShipScheduledGame(ref launch, month, legacySigned: legacySigned).HasValue;
                production = launch.title.Production;
                externalEngine = launch.title.ExternalEngine;
                productionCost = launch.title.ProductionCost;
                return shipped;
            });
            entry.game.Production = production;
            entry.game.ExternalEngine = externalEngine;
            entry.game.ProductionCost = productionCost;
            if (ready && (shipped || B07ShipScheduledGame(ref entry, month, legacySigned: legacySigned).HasValue)) {
                if (legacySigned) _gm.LegacyProductionContracts.Remove(signedId);
                UpcomingReleases.RemoveAt(i);
            } else UpcomingReleases[i] = entry;
        }
    }
}
