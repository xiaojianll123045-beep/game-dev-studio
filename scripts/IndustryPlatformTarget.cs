using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

// Product IDs belong to the campaign. A rival model is identified by its manufacturer and generation quarter.
public sealed record IndustryPlatformTarget(int ProductId, string Maker, int ModelQuarter, string Name, Platform Platform,
    IndustryHardwareBlueprint Specification, int PlannedLaunch, int? FirstShipmentAtSigning, double Sdk,
    int ComputeLimit, int StorageLimit, double UsableMemoryKB, int FpsTarget, double Bandwidth, double Piracy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string SystemId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int SystemMajor = 0)
{
    internal bool Own => ProductId > 0;
    internal bool SameModel(IndustryPlatformTarget other) => other != null && (SystemId != null || other.SystemId != null
        ? SystemId == other.SystemId : ProductId == other.ProductId && Maker == other.Maker && ModelQuarter == other.ModelQuarter);
}

public sealed partial class DesignBlueprint
{
    public IndustryPlatformTarget Target { get; set; }

    internal DesignBlueprint ForTarget(IndustryPlatformTarget target)
    {
        return new DesignBlueprint { ModuleMask = ModuleMask, Compression = Compression, UseGaragePublisher = UseGaragePublisher,
            CreativeRulesVersion = CreativeRulesVersion, Engineering = Engineering, Target = target };
    }
}

public partial class GameProject
{
    internal IndustryPlatformTarget PlatformTarget => Blueprint?.Target;

    internal void SignMachineMeters()
    {
        if (PlatformTarget is not { } t) return;
        var budget = Blueprint.Quote(Platform, EquippedComponents);
        if (Blueprint.Engineering != null)
        {
            Blueprint.SignedRamKB = budget.RamKB;
            Blueprint.SignedComplexity = budget.Complexity;
            Blueprint.SignedComplexityCap = budget.ComplexityLimit;
        }
        Blueprint.AcceptedComputeUsed = budget.ComputeUsed;
        Blueprint.AcceptedComputeLimit = budget.ComputeLimit;
        Blueprint.AcceptedStorageUsed = budget.StorageUsed;
        Blueprint.AcceptedStorageLimit = budget.StorageLimit;
        SignTargetPerformance(t.UsableMemoryKB, t.FpsTarget, budget, t.Bandwidth);
    }
}

public partial class GameManager
{
    internal static Platform DevicePlatform(IndustryDevice form) => form switch {
        IndustryDevice.Desktop => Platform.PC, IndustryDevice.Touch => Platform.Mobile, _ => Platform.Console };

    internal IEnumerable<IndustryHardwareProduct> DesignTargets => HasIndustryCampaign ? Hardware.Products.Where(p =>
        (!IndustryCommercialEdition(p.Blueprint) || p.PlayerUnits > 0) &&
        (!p.Retired || p.PlayerUnits > 0) && IndustryHardwareDesign.HasPlayerInstallBase(p.Blueprint.Form)) : [];

    internal IndustryPlatformTarget SignOwnTarget(IndustryHardwareProduct p)
    {
        var b = p.Blueprint;
        var quote = HardwareQuote(b, HardwareEfficiency(b), p.CrossArchitecture);
        double compiler = IndustryTech.UsableMemoryKB / IndustryTech.AddressableMemoryKB;
        int generation = b.Architecture - 1;
        double ram = HardwareEngineeringStack.AddressableKb(b, HardwareEngineeringStack.Supported(b, b.Plugins).HasFlag(HardwareEngineeringPlugin.Wide)) * compiler;
        double mapper = b.Medium == IndustryMedium.Cartridge ? IndustryTech.CartridgeMapperStorageFactor : 1;
        return new(p.Id, null, 0, p.Name, DevicePlatform(b.Form), b with { }, p.LaunchMonth, p.FirstSale?.Month,
            HardwareLimits.Sdk, Math.Max(1, (int)Math.Floor(quote.Performance)), Math.Max(1, (int)Math.Floor(quote.DesignScale * compiler * mapper)),
            ram, generation == 0 ? 24 : generation <= 2 || b.Form == IndustryDevice.Touch ? 30 : 60,
            Math.Pow(1.5, generation) * Math.Sqrt(b.Memory), quote.Beta);
    }

    internal IndustryPlatformTarget ResolveOwnTarget(int id) => DesignTargets.FirstOrDefault(p => p.Id == id) is { } product ? SignOwnTarget(product) : null;

    // Only a later revision that explicitly supports the previous library inherits it. A break anywhere ends the chain.
    internal bool RunsOn(IndustryPlatformTarget target, IndustryHardwareProduct machine)
    {
        if (target?.Own != true || target.Specification is not { } spec) return false;
        return RunsOnProduct(target.ProductId, spec, machine);
    }

    private bool RunsOnProduct(int productId, IndustryHardwareBlueprint spec, IndustryHardwareProduct machine, List<IndustryHardwareProduct> family = null)
    {
        family ??= Hardware.Products;
        while (machine != null && machine.Id >= productId && machine.Blueprint.Form == spec.Form) {
            if (machine.Id == productId) return true;
            var b = machine.Blueprint;
            if ((!b.Slim && b.Compatibility == IndustryCompatibility.CleanBreak) || b.Memory < spec.Memory || b.Architecture < spec.Architecture) return false;
            // Older saves predate the explicit parent. Normal design chose the previous machine of that form.
            machine = machine.PredecessorId > 0 ? family.Find(p => p.Id == machine.PredecessorId && p.Id < machine.Id) :
                family.LastOrDefault(p => p.Id < machine.Id && p.Blueprint.Form == spec.Form);
        }
        return false;
    }

    private IEnumerable<IndustryHardwareProduct> AcquiredHardware => MarketRivals.Firms.Where(f => f.AcquiredPlayerHardware)
        .SelectMany(f => f.Manufacturing.Models);

    private IEnumerable<IndustryHardwareProduct> SignedTargetModels(IndustryPlatformTarget target)
    {
        if (target?.Own != true || target.Specification is not { } spec) return [];
        if (target.ProductId > Hardware.AcquiredProductIdFloor) return Hardware.Products.Where(p => RunsOn(target, p));
        var family = MarketRivals.Firms.FirstOrDefault(f => f.AcquiredPlayerHardware &&
            f.Manufacturing.Models.Any(p => p.Id == target.ProductId))?.Manufacturing.Models;
        return family?.Where(p => RunsOnProduct(target.ProductId, spec, p, family)) ?? [];
    }

    internal int? ActualTargetLaunch(IndustryPlatformTarget target) => target.SystemId != null ? target.PlannedLaunch : target.Own
        ? SignedTargetModels(target).FirstOrDefault(p => p.Id == target.ProductId && p.ShippedUnits > 0)?.FirstSale?.Month
        : RivalModel(target)?.FirstShipment;

    private double ActiveOwnPlayers(IndustryHardwareProduct product, int month)
    {
        if (product.FirstSale is not { } first || first.Month > month) return 0;
        long sold = Math.Min(product.PlayerUnits, product.ShippedUnits);
        string key = RivalHardwareId(product);
        bool tracked = Empire.Markets.Values.Any(area => area.Models.ContainsKey(key) || area.Models.ContainsKey(EngineeringCutId(key)));
        if (tracked) return Empire.Markets.Keys.Sum(region => MarketModelDevices(key, region, month));
        // Factory-only sales can predate regional retail; use their dated receipts.
        var form = MarketForm(product.Blueprint.Form);
        var last = product.LastSale;
        long recent = last != null && last.Month > first.Month && last.Month <= month ? Math.Min(sold, last.Players) : 0;
        return (sold - recent) * MarketDeviceLife.Retention(form, 0, month - first.Month) +
            (recent > 0 ? recent * MarketDeviceLife.Retention(form, 0, month - last.Month) : 0);
    }

    private double ActiveRivalPlayers(string maker, int quarter, int month)
    {
        var model = MarketRivals.Firms.Find(f => f.Name == maker)?.ShippedModels.GetValueOrDefault(quarter);
        if (model == null || model.FirstShipment > month) return 0;
        string key = RivalMarketModelId(maker, quarter);
        return Empire.Markets.Keys.Sum(region => MarketModelDevices(key, region, month));
    }

    internal long InstalledPlayers(IndustryPlatformTarget target, int? atMonth = null)
    {
        int month = atMonth ?? GameMonth;
        if (target.SystemId is { } system)
            return (long)Math.Floor(RegionalMarket.Regions.Sum(region => HistoricalStudioDevices(system, region, month)));
        return (long)Math.Floor(target.Own
            ? SignedTargetModels(target).Sum(p => ActiveOwnPlayers(p, month))
            : ActiveRivalPlayers(target.Maker, target.ModelQuarter, month));
    }

    internal double SharedTargetAudience(IndustryPlatformTarget target, IndustryPlatformTarget other)
    {
        long installed = InstalledPlayers(target);
        if (installed == 0) return 0;
        double shared = Hardware.Products.Where(p => RunsOn(target, p) && RunsOn(other, p)).Sum(p => ActiveOwnPlayers(p, GameMonth));
        return Math.Min(1, shared / installed);
    }

    internal bool TargetLaunchWindow(GameProject game, int month) => game.PlatformTarget is { } t && ActualTargetLaunch(t) is int first &&
        month - first is >= 0 and < 3 && game.OriginalReleaseMonth < first + 3;

    internal int ReachableTargetCopies(GameProject game, GameSalesAccount account, int month) => TargetReach(game, account, month).Reachable;

    internal IndustryTargetReceipt TargetReach(GameProject game, GameSalesAccount account, int month, IndustryPlatformTarget signedTarget = null)
    {
        var target = signedTarget ?? game.PlatformTarget;
        if (ActualTargetLaunch(target) is not int first || month < first) return new(0,0,null);
        var period = MarketPeriodAt(month);
        double distribution = period is { } era ? era.Reachable(account.DistributionCapacity) / era.Potential : 1;
        var pricing = GameReleasePricing.At(game, account, month);
        double gifts = 0, owners = 0, audience = 0;
        if (target.SystemId != null) {
            owners = InstalledPlayers(target, month);
            audience = owners;
        } else if (target.Own) {
            foreach (var p in SignedTargetModels(target)) {
                double active = ActiveOwnPlayers(p, month);
                if (active <= 0) continue;
                double baseline = HardwareQuote(p.Blueprint, HardwareEfficiency(p.Blueprint), p.CrossArchitecture).Beta;
                double piracy = TargetPricePiracy(game, baseline, p.Blueprint.Medium, pricing, month);
                double gifted = p.Bundle?.Benefit == game.PlatformCatalogId && p.Bundle != null
                    ? p.Bundle.Shipments.Sum(s => s.Month <= month ? s.Count * MarketDeviceLife.Retention(MarketForm(p.Blueprint.Form), 0, month - s.Month) : 0) : 0;
                gifted = Math.Min(active, gifted);
                owners += active;
                gifts += gifted;
                audience += (active - gifted) * (1 - piracy);
            }
        } else {
            owners = ActiveRivalPlayers(target.Maker, target.ModelQuarter, month);
            var medium = RivalModel(target)?.Medium ?? target.Specification?.Medium ?? RivalMedium(target.ModelQuarter);
            double piracy = TargetPricePiracy(game, RivalPiracy(target.Maker, target.ModelQuarter), medium, pricing, month);
            audience = owners * (1 - piracy);
        }
        long installed = (long)Math.Floor(owners);
        int reachable = (int)Math.Clamp(Math.Floor(audience * Math.Clamp(distribution, 0, 1)), 0, int.MaxValue);
        return new(installed, reachable, first, (long)Math.Floor(gifts), owners > gifts ? audience / (owners - gifts) : null);
    }

    internal int? ListedMonth(GameProject game) => game.PlatformTarget is not { } t ? game.OriginalReleaseMonth :
        ActualTargetLaunch(t) is int first ? Math.Max(first, game.OriginalReleaseMonth) : null;

    private double CatalogContribution(GameProject g) => (.25 + Math.Clamp(g.ReleaseReviewScore / 100d, 0, 1)) /
        (1 + Math.Max(0, GameMonth - (ListedMonth(g) ?? GameMonth)) / 60d);

    private double ModelCatalog(IndustryHardwareProduct p)
    {
        var generic = HardwareCatalog(p.Blueprint.Form);
        double firstParty = _devMgr.ReleasedGameSources().Where(g => RunsOn(g.PlatformTarget, p)).Sum(g => {
            bool launch = g.PlatformTarget.ProductId == p.Id && (p.FirstSale == null || TargetLaunchWindow(g, GameMonth));
            return CatalogContribution(g) * (launch ? 1.5 : 1);
        });
        double partners = CompatibleThirdPartyCatalogue(p);
        if (IndustryHardwareDesign.IsPlatform(p.Blueprint.Form))
            partners *= 1 + LegacyTalents.GetPlatformEcosystemBonus();
        return generic + Math.Log(1 + firstParty + partners + F05LaunchCatalogue(p.Id, null, 0)) / 2;
    }

    private double CompatibleThirdPartyCatalogue(IndustryHardwareProduct product) => SignedStudioLibrary()
        .Where(entry => StudioRunsOn(entry.Game.Distribution.Model, product))
        .Sum(entry => StudioCatalogValue(entry.Game) * IndustryStandardCatalogFactor(entry.Owner.Name));

    // Pack-in royalties are for third-party releases. HQ titles already have per-edition market accounts.
    private double ThirdPartyCatalog()
    {
        double catalog = 0;
        if (_competitor != null) foreach (var studio in _competitor.OperatingStudios) {
            if (ControlsCorporateStudio(studio)) continue;
            double score = 0;
            foreach (var release in studio.Releases) {
                int age = GameMonth - release.ReleaseMonth;
                if (release.Distribution == null && release.Sales > 0 && age is >= 0 and < 24)
                    score += Math.Clamp(release.Score / 100d, 0, 1) / (1 + age);
            }
            catalog += score * IndustryStandardCatalogFactor(studio.Name);
        }
        return Math.Min(1, Math.Log(1 + catalog) / 2);
    }
}
