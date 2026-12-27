using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public sealed record IndustryRivalModel(int FirstShipment, long Players, IndustryMedium? Medium = null)
{
    public long? ShippedUnits { get; init; }
    public int? FirstFlagshipInstall { get; init; }
    public int? FirstCutInstall { get; init; }
    internal long TotalShipped => ShippedUnits ?? Players;
}

public partial class GameManager
{
    private IndustryRivalModel RivalModel(IndustryPlatformTarget target) => MarketRivals.Firms.Find(f => f.Name == target.Maker)?
        .ShippedModels.GetValueOrDefault(target.ModelQuarter);

    private IndustryMedium RivalMedium(int quarter)
    {
        int modelMonth = quarter * 3;
        // Legacy models without a stored medium should reflect what was known at their model date.
        bool Available(string id) => WorldTechnology.IsAvailable(id) &&
            (WorldTechnology.FirstEvidence(id)?.Month is not int discoveryMonth || discoveryMonth <= modelMonth);
        return Available("media.Digital") ? IndustryMedium.Digital :
            Available("media.Disc") ? IndustryMedium.Disc : IndustryMedium.Cartridge;
    }

    private double RivalPiracy(string maker, int quarter)
    {
        var firm = MarketRivals.Firms.Find(f => f.Name == maker);
        var medium = firm?.ShippedModels.GetValueOrDefault(quarter)?.Medium ??
            firm?.ModelBlueprints.GetValueOrDefault(quarter)?.Medium ?? RivalMedium(quarter);
        double exposure = IndustryHardwareDesign.MediumPiracy(medium);
        return firm?.Adopted.Contains("store") == true || firm?.Adopted.Contains("f2p") == true ? exposure * (1 - .62 * .25) : exposure;
    }

    private void RecordRivalShipment(IndustryRivalFirm firm, int model, int units, int flagshipPlayers, int cutPlayers, double performance)
    {
        var previous = firm.ShippedModels.GetValueOrDefault(model);
        if (previous == null) RecordCompetitorShipment(firm.Name, "model/" + model, performance);
        int? firstFlagship = previous is { ShippedUnits: null, Players: > 0 } ? previous.FirstShipment : previous?.FirstFlagshipInstall;
        firm.ShippedModels[model] = new(previous?.FirstShipment ?? GameMonth, (previous?.Players ?? 0) + flagshipPlayers + cutPlayers,
            previous?.Medium ?? firm.ModelBlueprints.GetValueOrDefault(model)?.Medium ?? RivalMedium(model)) {
            ShippedUnits = (previous?.TotalShipped ?? 0) + units,
            FirstFlagshipInstall = firstFlagship ?? (flagshipPlayers > 0 ? GameMonth : null),
            FirstCutInstall = previous?.FirstCutInstall ?? (cutPlayers > 0 ? GameMonth : null)
        };
    }

    internal IEnumerable<IndustryPlatformTarget> RivalTargets()
    {
        if (!HasIndustryCampaign) yield break;
        var issued = new HashSet<(string Maker, int Quarter)>();
        foreach (var purchased in CourtPlatformTargets()) {
            var firm = MarketRivals.Firms.Find(f => f.Name == purchased.Maker);
            if (firm != null && RivalTarget(firm, purchased.ModelQuarter, purchased.Name) is { } target &&
                issued.Add((firm.Name, target.ModelQuarter))) yield return target;
        }
        foreach (var firm in MarketRivals.Firms.Where(IndependentRival)) {
            foreach (int quarter in firm.ShippedModels.Keys.OrderByDescending(q => q)) {
                if (issued.Contains((firm.Name, quarter))) continue;
                if (RivalTarget(firm, quarter) is { } target) yield return target;
            }
        }
    }

    private IndustryPlatformTarget RivalTarget(IndustryRivalFirm firm, int quarter, string name = null)
    {
        var shipment = firm.ShippedModels.GetValueOrDefault(quarter);
        if (shipment == null || shipment.Players <= 0 || !ValidAnnualOrLiveModel(Industry, firm.Name, quarter, shipment, GameMonth)) return null;
        return BuildRivalTarget(firm, quarter, shipment.FirstShipment, name ?? AnnualHardwareProduct(Industry, firm.Name, quarter)?.Name);
    }

    private IndustryPlatformTarget BuildRivalTarget(IndustryRivalFirm firm, int quarter, int? firstShipment, string name = null)
    {
        var specification = StoredRivalBlueprint(firm, quarter);
        var board = specification ?? RivalModelBlueprint(firm, quarter);
        if (!IndustryHardwareDesign.HasPlayerInstallBase(board.Form)) return null;
        double performance = firm.Performance;
        if (quarter != firm.ModelQuarter) {
            var receipt = Intel.Find(CompetitorCompanyId(firm.Name))?.Signals.Find(s =>
                s.Channel == "reverse" && s.Subject == "model/" + quarter && s.Month == firstShipment);
            performance = receipt is { Value: > 0 } ? receipt.Value : HardwareQuote(board, 1, false).Performance;
        }
        int generation = board.Architecture - 1;
        double mapper = board.Medium == IndustryMedium.Cartridge ? IndustryTech.CartridgeMapperStorageFactor : 1;
        return new(0, firm.Name, quarter, name ?? $"{firm.Name} ({CalendarYearAt(quarter * 3)}.{quarter % 4 * 3 + 1:00})",
            DevicePlatform(board.Form), board with { }, firm.Manufacturing?.Models.Find(p => p.Id == quarter + 1)?.LaunchMonth ?? quarter * 3, firstShipment, firm.Sdk, Math.Max(3, (int)Math.Floor(performance)),
            (int)Math.Floor(8 * (1 + generation) * mapper), HardwareEngineeringStack.AddressableKb(board, HardwareEngineeringStack.Supported(board, board.Plugins).HasFlag(HardwareEngineeringPlugin.Wide)), generation == 0 ? 24 : generation <= 2 ? 30 : 60,
            Math.Pow(1.5, generation), RivalPiracy(firm.Name, quarter));
    }

    private void AddRecoveryPorts(Container box, IndustryHardwareProduct product, string id)
    {
        foreach (var g in _devMgr.ReleasedGameSources().Where(g => _devMgr.IsRecoveryExclusive(g, product))) {
            long fee = GameDevManager.GetPostReleaseCost(PostReleaseType.Port, g);
            void Offer(string name, IndustryPlatformTarget rival = null) => FrontierAction(box,
                FrontierText("loss.port", $"{g.Name} → {name}", fee), () =>
                    Hardware.Products.Contains(product) && FrontierHardwareFailed(product) && !Frontiers.Turnarounds.ContainsKey(id) &&
                    _devMgr.IsRecoveryExclusive(g, product) && _devMgr.CommissionRecovery(g, PostReleaseType.Port, fee, rival) &&
                    RecordFrontierRecovery(id, "port", product.Name, g.Name), _res.Money >= fee);
            if (_devMgr.NextPortPlatform(g) == Platform.PC) Offer(Platform.PC.Name());
            foreach (var machine in _devMgr.RivalPortTargets(g)) Offer(machine.Name, machine);
        }
    }

    private double RivalSoftwareCatalog(IndustryRivalFirm f) => RivalSoftwareCatalog(f, f.ModelQuarter);

    private double RivalSoftwareCatalog(IndustryRivalFirm f, int modelQuarter) => MonthPrefetchEnabled && HasIndustryCampaign
        ? ResolveRivalCatalog(CaptureRivalCatalogInputs(GameMonth), f, modelQuarter)
        : RivalSoftwareCatalogReference(f, modelQuarter);

    private double RivalSoftwareCatalogReference(IndustryRivalFirm f, int modelQuarter)
    {
        var reports = ObserveCompetitorGameReleases(GameMonth, issuer: 0).ToDictionary(report => report.WorkId, StringComparer.Ordinal);
        // The listing identifies the compatible model. Its contribution is estimated from
        // public evidence, without reading the player's exact release score or release date.
        double player = 0;
        foreach (var game in _devMgr.ReleasedGameSources()) {
            if (!reports.TryGetValue(game.DesktopId ?? "", out var report) ||
                game.PlatformTarget is not { Own: false } target || target.Maker != f.Name || target.ModelQuarter != modelQuarter)
                continue;
            player += RivalCatalogPlayerValue(report.WorkId, GameMonth, report.MarketMonth, IntelSeed,
                CompetitorCompanyId(f.Name), 1 - IntelConfig.Value.GameThemeAccuracy);
        }
        double partners = SignedStudioLibrary().Where(r => r.Game.Distribution.Model.SystemId == null && r.Game.Distribution.Model.Maker == f.Name &&
            r.Game.Distribution.Model.Quarter == modelQuarter).Sum(r => StudioCatalogValue(r.Game));
        return Math.Log(1 + player + partners + F05LaunchCatalogue(0, f.Name, modelQuarter)) / 2;
    }
}

public partial class GameDevManager
{
    internal IEnumerable<IndustryPlatformTarget> RivalPortTargets(GameProject source)
    {
        if (source?.IsReleased != true || !IsMarketEdition(source) || source.PlatformTarget?.Own == false ||
            source.PlatformTarget == null && source.Platform is Platform.All or Platform.Console || source.PostRelease == PostReleaseType.Port ||
            source.PostRelease == PostReleaseType.Remaster && source.MonthsOnMarket == 0) yield break;
        foreach (var target in _gm.RivalTargets()) {
            if (F05RivalPortBlock(source, target) == null) yield return target;
        }
    }

    internal GameProject CreateRivalPort(GameProject source, IndustryPlatformTarget target, PostReleaseStrategy strategy)
        => RivalPortTargets(source).FirstOrDefault(t => t.SameModel(target)) is { } current
            ? CreateFollowup(source, PostReleaseType.Port, strategy, false, portMachine: current) : null;

    private double EditionOverlap(GameProject game, GameProject other)
    {
        if (game.PlatformTarget is { } target && other.PlatformTarget is { } prior)
        {
            if (target.SameModel(prior)) return 1;
            if (!target.Own || !prior.Own) return 0;
            return _gm.SharedTargetAudience(target, prior);
        }
        return AudienceOverlap(game.Platform, other.Platform);
    }

    // The ordinary sales phase precedes rival and hardware shipments in the month-end sequence.
    private int _targetSettlementMonth = -1;
    internal void SettleTargetMarkets()
    {
        if (_targetSettlementMonth != _gm.GameMonth) return;
        _targetSettlementMonth = -1;
        foreach (var game in Projects.Where(p => p.PlatformTarget != null)) AdvanceSalesMonth(game);
    }
}
