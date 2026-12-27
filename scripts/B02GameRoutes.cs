using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameProject
{
    internal bool B02RequiresExplicitSystems { get; set; }
}

public partial class GameManager
{
    internal IndustryPlatformTarget B02HistoricalGameTarget(string id) =>
        HasIndustryCampaign && !string.IsNullOrEmpty(id) ? HistoricalStudioTarget(id, GameMonth) : null;

    internal IEnumerable<(Platform Form, IndustryPlatformTarget Target)> B02GameRoutes(GameProject game, bool includeNextBatch = false)
    {
        var signed = game.F02SignedTarget;
        if (signed != null && (signed.SystemId != BallySystemId || BallyTitle(game))) yield return (signed.Platform, signed);
        if (game.WizardPlan?.SystemIds is not { Length: > 0 })
        {
            if (signed == null)
                foreach (var form in F02Forms(game.Platform)) yield return (form, null);
            yield break;
        }

        var tech = new WizardTechnology(this);
        var routes = new HashSet<(Platform, IndustryPlatformTarget)>();
        var ids = game.F06MarketSystemIds;
        if (includeNextBatch && game.IsReleased && game.WizardPlan is { StaggeredRelease: true } batch &&
            Math.Clamp(batch.ReleasedSystemCount, 1, batch.SystemIds.Length) is int count && count < batch.SystemIds.Length)
            ids = ids.Append(batch.SystemIds[count]);
        foreach (string id in ids)
        {
            if (id == BallySystemId && !BallyTitle(game)) continue;
            var target = tech.SignedModel(id) ?? (HasIndustryCampaign ? HistoricalStudioTarget(id, GameMonth, GameSystemMajor(game, id, GameMonth)) : null);
            if (id == BallySystemId && target == null) continue;
            if (target == null && TechHistoryCatalog.Current.FindSystem(id) == null && FindAnnualPlatform(id) == null &&
                OsProjects.FindProduct(id)?.LatestVersion?.Hardware.FirstOrDefault() == null) continue;
            Platform form = target?.Platform ?? tech.PlatformFor(id);
            if (target?.SameModel(signed) == true || !routes.Add((form, target))) continue;
            yield return (form, target);
        }
    }

    private IEnumerable<(FixF02Medium Medium, double Share)> B02GameMedia(GameProject game,
        Platform form, IndustryPlatformTarget target, FixF02GamePlan plan, int month)
    {
        var inventory = B02TradeInventory(game, GameTradeState(game, game.Market, null), form, plan);
        var physicalMedium = GameTradeMedium(inventory, form, target, month);
        var price = GameReleasePricing.At(game, game.Market, month).Model;
        double physical = GameTradePhysicalShare(inventory, form, target, physicalMedium, price, month);
        if (physical > 0) yield return (FixF02Medium.Physical, physical);
        if (physical < 1) yield return (FixF02Medium.Digital, 1 - physical);
    }

    internal GameTradeInventory B02TradeInventory(GameProject game, GameTradeInventory inventory, Platform form, FixF02GamePlan plan = null)
    {
        if (!HasIndustryCampaign || inventory.Mix != GameTradeMix.Automatic || form != Platform.PC ||
            (plan ?? F02Plan(game)).PcMedium is not { } medium) return inventory;
        return inventory with { Mix = medium == FixF02Medium.Physical ? GameTradeMix.PhysicalOnly : GameTradeMix.DigitalOnly };
    }

    private static FixF01HistoricalModel B02HistoricalTradeTerms(IndustryPlatformTarget target) =>
        target?.SystemId is { } id ? FixF01SdkBalance.Settings.HistoricalModels.GetValueOrDefault(id) : null;

    private static bool B02DirectPc(Platform form, FixF02Medium medium, FixF02GamePlan plan) =>
        form == Platform.PC && (plan.DirectPc || medium == FixF02Medium.Physical);

    internal static double ApprovedGamePhysicalShare(double share, bool physical, bool digital) =>
        physical == digital ? share : physical ? 1 : 0;

    internal double B02RegionalPhysicalShare(GameProject game, GameTradeInventory inventory, string owner, string region,
        Platform form, IndustryPlatformTarget target, IndustryMedium medium, PriceModel pricing, int month)
    {
        double share = GameTradePhysicalShare(inventory, form, target, medium, pricing, month);
        if (!HasIndustryCampaign || pricing != PriceModel.BuyToPlay || medium == IndustryMedium.Digital ||
            inventory.Mix != GameTradeMix.Automatic || !CanGameTradeDigital(form, target, medium, month) ||
            !F02.Games.TryGetValue(game.DesktopId, out var plan) || !plan.Published) return share;
        // Automatic distribution can fall back only within this region and only to an
        // approved medium. Digital-only and physical-only author choices stay explicit.
        return ApprovedGamePhysicalShare(share, B02GameRouteApproved(game, owner, region, form, month, target, medium),
            B02GameRouteApproved(game, owner, region, form, month, target, IndustryMedium.Digital));
    }

    internal double B02GameCohortReach(GameProject game, string owner, string region, Platform form, int month,
        IndustryPlatformTarget target, bool licensedDistribution = false)
    {
        bool certifiedModel = target != null && game.F05Certificate?.Model == F05ModelKey(target);
        bool admitted = licensedDistribution || (certifiedModel ? F05CertifiedRegion(target, game.F05Certificate, region, month) :
            GameRegionAccess(owner, region, month));
        if (!admitted)
        {
#if DEBUG
            Observe(0);
#endif
            return 0;
        }
        if (!HasIndustryCampaign || !F02.Games.TryGetValue(game.DesktopId, out var plan) || !plan.Published)
        {
#if DEBUG
            Observe(1);
#endif
            return 1;
        }
        var pricing = GameReleasePricing.At(game, game.Market, month).Model;
        var inventory = B02TradeInventory(game, GameTradeState(game, game.Market, null), form, plan);
        var medium = GameTradeMedium(inventory, form, target, month);
        double physical = B02RegionalPhysicalShare(game, inventory, owner, region, form, target, medium, pricing, month);
        double reach = Math.Max(physical > 0 ? F02ComplianceReach(game, owner, region, form, month, true, target, FixF02Medium.Physical) : 0,
            physical < 1 ? F02ComplianceReach(game, owner, region, form, month, true, target, FixF02Medium.Digital) : 0);
#if DEBUG
        Observe(reach);
        void Observe(double value)
        {
            if (!EcoChannelObservation.Enabled || !HasIndustryCampaign || string.IsNullOrEmpty(game.DesktopId)) return;
            EcoChannels.Access(month, game.DesktopId, owner, region, form, region == F02ChannelHome(owner),
                MarketLifecycle.Channels.IsOpen(owner, MarketChannelKind.Game, region, month),
                certifiedModel, certifiedModel && !licensedDistribution ? admitted : (bool?)null, licensedDistribution, value);
        }
#endif
        return reach;
    }

    internal bool B02GameRouteApproved(GameProject game, string owner, string region, Platform form, int month,
        IndustryPlatformTarget target, IndustryMedium medium) =>
        F02ComplianceReach(game, owner, region, form, month, true, target,
            medium == IndustryMedium.Digital ? FixF02Medium.Digital : FixF02Medium.Physical) > 0;
}
