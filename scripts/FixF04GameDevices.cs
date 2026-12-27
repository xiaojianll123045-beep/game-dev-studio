using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal sealed record GameDeviceCohort(string Hardware, string System, int Major, double Units, int LaunchMonth)
{
    internal int? B04PurchaseMonth { get; init; }
    internal bool BallyBasicReady { get; init; }
}

public partial class GameManager
{
    private static MarketDeviceForm GameDeviceForm(Platform platform) => platform switch
    {
        Platform.PC => MarketDeviceForm.Computer,
        Platform.Mobile => MarketDeviceForm.Mobile,
        _ => MarketDeviceForm.Console
    };

    internal IReadOnlyList<(int Form, int OpeningAge, double Opening, double PriorActive, double Active)>
        ObserveHistoricalHardware(string region, int month)
    {
        if (AnnualHistory != null) return [];
        var census = HistoricalHardwareCensus(region, month);
        return HasIndustryCampaign && Empire.Markets.TryGetValue(region, out var market)
            ? market.HistoricalHardwareObservation(census)
            : census.Select(cohort => (cohort.Form, cohort.OpeningAge, cohort.Opening,
                cohort.Opening * cohort.PriorRetention, cohort.Opening * cohort.Retention)).ToArray();
    }

    private bool HistoricalHardwareCandidate => AnnualHistory == null &&
        Environment.GetEnvironmentVariable("GDT_QA_HISTORICAL_HARDWARE_REPLACEMENT") == "1";
    private readonly Dictionary<string, HistoricalHardwareCohort[]> _historicalHardwareOpening = new(StringComparer.Ordinal);
    private (TechAvailabilityState Tech, int Year) _historicalHardwareKey;

    private IReadOnlyList<HistoricalHardwareCohort> HistoricalHardwareCensus(string region, int month)
    {
        var opening = HistoricalHardwareOpening(region);
        if (month == 0) return opening;
        return opening.Select(cohort => cohort with
        {
            PriorRetention = OpeningGameRetention(HistoricalHardwareCohort.DeviceForm(cohort.Form), cohort.OpeningAge, month - 1),
            Retention = OpeningGameRetention(HistoricalHardwareCohort.DeviceForm(cohort.Form), cohort.OpeningAge, month)
        }).ToArray();
    }

    private HistoricalHardwareCohort[] HistoricalHardwareOpening(string region)
    {
        var key = (TechAvailability, CampaignStartYear);
        if (_historicalHardwareKey != key)
        {
            _historicalHardwareOpening.Clear();
            _historicalHardwareKey = key;
        }
        if (_historicalHardwareOpening.TryGetValue(region, out var opening)) return opening;
        Platform[] platforms = [Platform.Console, Platform.PC, Platform.Mobile];
        return _historicalHardwareOpening[region] = platforms.SelectMany((platform, form) =>
            B04OpeningGameDevices(region, platform, 0, b04SplitVintages: true, historyAudit: true)
                .GroupBy(cohort => -(cohort.B04PurchaseMonth ?? 0))
                .Select(group => new HistoricalHardwareCohort(form, group.Key, group.Sum(cohort => cohort.Units), 1, 1))).ToArray();
    }

    private double HistoricalHardwareShare(string region, Platform platform, int age)
    {
        if (AnnualHistory != null) return 0;
        if (!HasIndustryCampaign || !Empire.Markets.TryGetValue(region, out var market) ||
            market.HistoricalDeviceConversions is not { Count: > 0 }) return 1;
        int form = platform == Platform.PC ? 1 : platform == Platform.Mobile ? 2 : 0;
        var cohort = HistoricalHardwareOpening(region).FirstOrDefault(row => row.Form == form && row.OpeningAge == age);
        return cohort.Opening > 0 ? market.HistoricalUnconvertedShare(cohort) : 1;
    }

    private readonly record struct WizardDeviceKey(string Region, Platform Platform, int Month);
    private readonly record struct WizardHardwareSalesKey(int Month);

    private IReadOnlyList<GameDeviceCohort> WizardGameDeviceCohorts(string region, Platform platform, int month) =>
        GameWizardPreview?.Get(new WizardDeviceKey(region, platform, month),
            () => GameDeviceCohortsCore(region, platform, month, indexSales: true).ToArray()) ??
        GameDeviceCohorts(region, platform, month).ToArray();

    private ILookup<(string Region, Platform Platform, bool Workstation), IndustryHardwareSystemSale> WizardHardwareSales(int month) =>
        GameWizardPreview?.Get(new WizardHardwareSalesKey(month), () => HardwareDevelopment.HardwareSystemSales
            .Where(sale => sale.Month <= month && (sale.B06Workstation != true || sale.Form == IndustryDevice.Desktop))
            .ToLookup(sale => (sale.Region, DevicePlatform(sale.Form), sale.B06Workstation == true)));

    internal IEnumerable<GameDeviceCohort> GameDeviceCohorts(string region, Platform platform, int month) =>
        GameDeviceCohortsCore(region, platform, month, indexSales: false);

    private IEnumerable<GameDeviceCohort> GameDeviceCohortsCore(string region, Platform platform, int month, bool indexSales,
        bool annualInstitutional = true)
    {
        var sales = indexSales && HasIndustryCampaign ? WizardHardwareSales(month) : null;
        int form = platform == Platform.PC ? 1 : platform == Platform.Mobile ? 2 : 0;
        if (HasIndustryCampaign && Empire.Markets.TryGetValue(region, out var area) && area.Books.LastOrDefault() is { } last)
        {
            var localSales = sales == null ? HardwareDevelopment.HardwareSystemSales.Where(s => s.Region == region && s.Month <= month &&
                DevicePlatform(s.Form) == platform && s.B06Workstation != true) : sales[(region, platform, false)];
            var batches = localSales.ToLookup(s => s.HardwareId, StringComparer.Ordinal);
            var models = area.Models.Where(entry => entry.Value.Form == form && entry.Value.Vintages.Count > 0 &&
                    entry.Value.DeviceForm is not (MarketDeviceForm.Arcade or MarketDeviceForm.Peripheral or MarketDeviceForm.BaseStation))
                .Select(entry => (Hardware: entry.Key, Active: MarketModelAt(entry.Value, last.Month, month), Launch: entry.Value.Vintages.Keys.Min()))
                .Where(entry => entry.Active > 0).ToLookup(entry => FixF10HardwareRoot(entry.Hardware), StringComparer.Ordinal);
            foreach (var family in models)
            {
                var common = ReadGameCohortSystems(batches[family.Key], month).ToArray();
                // Retail may record both variants under the flagship ID. Honour separate cut batches when present.
                string cut = EngineeringCutId(family.Key);
                var cutSystems = ReadGameCohortSystems(batches[cut], month).ToArray();
                double cutTracked = cutSystems.Sum(system => system.Units);
                double cutAssigned = Math.Min(cutTracked, family.Where(model => model.Hardware == cut).Sum(model => model.Active));
                double remaining = family.Sum(model => model.Active) - cutAssigned;
                double tracked = common.Sum(system => system.Units);
                foreach (var model in family)
                {
                    double separate = model.Hardware == cut ? cutAssigned : 0;
                    double available = model.Active - separate;
                    double shared = remaining > 0 ? Math.Min(available, tracked * (available / remaining)) : 0;
                    var systems = AllocateGameCohortSystems(model.Hardware, model.Launch, shared, common)
                        .Concat(AllocateGameCohortSystems(model.Hardware, model.Launch, separate, cutSystems));
                    foreach (var system in systems.GroupBy(cohort => (cohort.System, cohort.Major)))
                        yield return new(model.Hardware, system.Key.System, system.Key.Major, system.Sum(cohort => cohort.Units), model.Launch);
                    if (available > shared) yield return new(model.Hardware, null, 0, available - shared, model.Launch);
                }
            }
        }

        if (HasIndustryCampaign && platform == Platform.PC)
        {
            var workstationSales = sales == null ? HardwareDevelopment.HardwareSystemSales.Where(s => s.Region == region && s.Month <= month &&
                s.Form == IndustryDevice.Desktop && s.B06Workstation == true) : sales[(region, platform, true)];
            foreach (var workstation in workstationSales.GroupBy(s => s.HardwareId, StringComparer.Ordinal))
            {
                int launch = workstation.Min(sale => sale.Month);
                foreach (var system in ReadGameCohortSystems(workstation, month))
                    // Institutional OS seats remain installed. Only shared, game-enabled seats enter the game audience.
                    yield return new(workstation.Key, system.System, system.Major, system.Units * .15, launch);
            }
        }
        foreach (var cohort in B04OpeningGameDevices(region, platform, month)) yield return cohort;
        if (platform == Platform.PC && AnnualHistory is { } history && WorldAnnualOsQueries.For(history.Snapshot) is { } os)
        {
            if (annualInstitutional)
                foreach (var install in os.InstitutionalInstallations(region))
                    if (install.Units > 0)
                        yield return new(install.Hardware.Id, install.TargetId, install.TargetMajor,
                            install.Units * WorldAnnualOsQueries.InstitutionalGameShare, AnnualHandoffMonth(history.StartYear, install.Hardware.ReleasedOn));

            if (Industry.AnnualHandoff is { } handoff)
                foreach (var (receiptId, receipt) in handoff.Deliveries)
                {
                    if (receipt.RegionId != region || receipt.CloseMonth > month ||
                        (receipt.Institutional ? !annualInstitutional : !receipt.HasInstallationEvidence) ||
                        os.DeliveryInstallation(receiptId, receipt) is not { } install) continue;
                    double units = WorldAnnualOsQueries.ActiveDeliveryUnits(receipt, month);
                    if (receipt.Institutional) units *= WorldAnnualOsQueries.InstitutionalGameShare;
                    if (units > 0)
                        yield return new(install.Hardware.Id, install.TargetId, install.TargetMajor, units,
                            AnnualHandoffMonth(history.StartYear, install.Hardware.ReleasedOn));
                }
        }
    }

    private static IEnumerable<(string System, int Major, double Units)> ReadGameCohortSystems(
        IEnumerable<IndustryHardwareSystemSale> batches, int month) => batches
        .Select(sale => (Sale: sale, Install: sale.InstallAt(month))).Where(row => row.Install.SystemId != null)
        .GroupBy(row => (row.Install.SystemId, row.Install.MajorVersion))
        .Select(group => (group.Key.SystemId, group.Key.MajorVersion, Units: group.Sum(row => row.Sale.Units *
            MarketDeviceLife.Retention(MarketForm(row.Sale.Form), 0, month - row.Sale.Month))))
        .Where(system => system.Units > 0);

    private static IEnumerable<GameDeviceCohort> AllocateGameCohortSystems(string hardware, int launch, double units,
        (string System, int Major, double Units)[] systems)
    {
        if (units <= 0) yield break;
        double factor = units / systems.Sum(system => system.Units);
        foreach (var system in systems) yield return new(hardware, system.System, system.Major, system.Units * factor, launch);
    }

    private IEnumerable<GameDeviceCohort> B04OpeningGameDevices(string region, Platform platform, int month, bool b04SplitVintages = false,
        bool historyAudit = false)
    {
        if (AnnualHistory != null)
        {
            // The game census and its tracked-shipment subtraction use the same opening rows.
            if (platform == Platform.PC)
                foreach (var source in AnnualHandoffHouseholdSources(region, month))
                    yield return new(source.HardwareId, string.IsNullOrEmpty(source.SystemId) ? null : source.SystemId,
                        source.SystemMajor, source.Units, source.PurchaseMonth)
                    { B04PurchaseMonth = source.PurchaseMonth, BallyBasicReady = source.BallyBasicReady };
            yield break;
        }

        var deviceForm = GameDeviceForm(platform);
        // The opening census precedes the first tracked shipment. Each age bucket is depleted on its own schedule.
        int stockForm = platform == Platform.PC ? 0 : platform == Platform.Console ? 1 : 2;
        double stock = FixF04MarketRules.OpeningDevices(region, stockForm, CampaignStartYear);
        if (platform == Platform.Console)
        {
            foreach (string id in FixF01SdkBalance.Settings.HistoricalModels.Keys)
            {
                var (units, opening) = B02HistoricalConsoleCohort(id, region, month, historyAudit);
                stock -= opening;
                if (units <= 0) continue;
                var system = TechHistoryCatalog.Current.FindSystem(id);
                int launch = B02HistoricalRegionalLaunch(system, region);
                int? purchase = historyAudit ?
                    -_openingConsoleCohorts[(TechAvailability, CampaignStartYear, region)][id].Age : null;
                if (system.Id == BallySystemId)
                {
                    double equipped = Math.Clamp(HistoricalBallyBasicDevices(region, month, historyAudit), 0, units);
                    if (equipped > 0) yield return new(null, system.Id, 0, equipped, launch) { BallyBasicReady = true, B04PurchaseMonth = purchase };
                    if (units > equipped) yield return new(null, system.Id, 0, units - equipped, launch) { B04PurchaseMonth = purchase };
                }
                else yield return new(null, system.Id, 0, units, launch) { B04PurchaseMonth = purchase };
            }
        }
        if (stock <= 0) yield break;
        int life = MarketDeviceLife.Lifetime(deviceForm);
        if (month >= life * FixF04MarketRules.Value("openingRetireAtLifetimes")) yield break;
        var openingSystems = TechHistoryCatalog.Current.Systems.Where(s => MarketSystemForm(s.Id, deviceForm) == deviceForm)
            .Where(s => TechAvailability.IsOpeningSystemAvailable(s.Id) && s.Id is not ("APAS" or "PDP" or "DT" or "UX") &&
                (platform != Platform.Console || !FixF01SdkBalance.Settings.HistoricalModels.ContainsKey(s.Id)))
            .Select(s => (s.Id, Launch: B04OpeningSystemRegionalLaunch(s, region))).Where(s => s.Launch <= 0).ToArray();
        const int buckets = 4;
        var openingStock = new Dictionary<string, double>(StringComparer.Ordinal);
        var valid = new List<(int Age, string[] Systems)>();
        for (int bucket = 0; bucket < buckets; ++bucket)
        {
            int age = bucket * life / buckets;
            var systems = openingSystems.Where(s => s.Launch <= -age &&
                    (-age - s.Launch <= 2 * life || s.Id is "WIN" or "LNX" or "OSX" or "IOS" or "AND"))
                .OrderByDescending(s => s.Launch).ThenBy(s => s.Id, StringComparer.Ordinal).Take(3).Select(s => s.Id).ToArray();
            if (systems.Length > 0) valid.Add((age, systems));
        }
        string[] smallSystems = platform == Platform.PC ? new[] { "PDP", "DT", "UX" }.Where(id =>
            TechAvailability.IsOpeningSystemAvailable(id) && B04OpeningSystemRegionalLaunch(TechHistoryCatalog.Current.FindSystem(id), region) <= -life / 2).ToArray() : [];
        double minicomputerShare = smallSystems.Length > 0 ? FixF04MarketRules.Value("openingMinicomputerShare") : 0;
        if (valid.Count == 0)
        {
            // The opening census may predate any named OS; those devices still count in market share.
            double native = 0;
            for (int bucket = 0; bucket < buckets; bucket++)
            {
                int age = bucket * life / buckets;
                double units = stock * (1 - minicomputerShare) / buckets * OpeningGameRetention(deviceForm, age, month);
                if (!historyAudit) units *= HistoricalHardwareShare(region, platform, age);
                if (historyAudit && units > 0)
                    yield return new(null, null, 0, units, 0) { B04PurchaseMonth = -age };
                else native += units;
            }
            if (native > 0) yield return new(null, null, 0, native, 0);
        }
        foreach (var (age, systems) in valid)
        {
            double units = stock * (1 - minicomputerShare) / valid.Count * OpeningGameRetention(deviceForm, age, month);
            if (!historyAudit) units *= HistoricalHardwareShare(region, platform, age);
            for (int i = 0; i < systems.Length; i++)
            {
                var system = systems[i];
                double share = (systems.Length - i) / (systems.Length * (systems.Length + 1) / 2d);
                if (b04SplitVintages && units > 0)
                    yield return new GameDeviceCohort(null, system, 0, units * share, 0) { B04PurchaseMonth = -age };
                else openingStock[system] = openingStock.GetValueOrDefault(system) + units * share;
            }
        }
        if (minicomputerShare > 0)
        {
            foreach (string system in smallSystems)
            {
                double units = stock * minicomputerShare / smallSystems.Length * OpeningGameRetention(deviceForm, life / 2, month);
                if (!historyAudit) units *= HistoricalHardwareShare(region, platform, life / 2);
                if (units > 0) yield return new GameDeviceCohort(null, system, 0, units, 0) { B04PurchaseMonth = -life / 2 };
            }
        }
        foreach (var (system, units) in openingStock)
        {
            int launch = openingSystems.First(s => s.Id == system).Launch;
            if (units > 0) yield return new(null, system, 0, units, launch);
        }
    }

    private int B04OpeningSystemRegionalLaunch(TechHistorySystem system, string region) => Math.Max(HistoricalConsoleLaunch(system),
        (FixF04MarketRules.SystemLaunch(system.Id, region, system.HistoricalYear ?? system.FirstYear) - CampaignStartYear) * 12 +
        FixF04MarketRules.B02SystemLaunchMonth(system.Id, region, system.FirstMonth) - 1);

    internal static double OpeningGameRetention(MarketDeviceForm form, int age, int month) =>
        age + month >= MarketDeviceLife.Lifetime(form) * FixF04MarketRules.Value("openingRetireAtLifetimes") ? 0 :
            MarketDeviceLife.Retention(form, age, month);

    private bool GameRunsOnModel(IndustryPlatformTarget target, string hardware)
    {
        if (hardware == null) return false;
        if (!target.Own)
        {
            string id = RivalMarketModelId(target.Maker, target.ModelQuarter);
            return hardware == id || hardware == EngineeringCutId(id);
        }
        string root = FixF10HardwareRoot(hardware);
        return SignedTargetModels(target).Any(p => RivalHardwareId(p) == root);
    }

    internal bool GameRunsInCohort(GameProject game, IndustryPlatformTarget target, Platform platform,
        GameDeviceCohort cohort, int month)
    {
        if (game.WizardPlan?.TargetIsasBySystem != null)
            return SignedGameRuntime(game, target, platform, cohort, month).CanRun;
        // Bally BASIC tapes do not run on a bare Bally or on another system with a BASIC interpreter.
        if (cohort.System == BallySystemId)
            return platform == Platform.Console && cohort.BallyBasicReady && BallyTitle(game) &&
                (target == null || target.SystemId == BallySystemId);
        if (target?.SystemId == BallySystemId) return false;
        bool osCompatible = false;
        ReadGameRuntimeCompatibility(game, target, platform, cohort, month, ref osCompatible);
        if (osCompatible) return true;
        if (game.InstructionBuild is { } build)
        {
            var annualComputer = WorldAnnualOsQueries.For(AnnualHistory?.Snapshot)?.FindComputer(cohort.Hardware);
            if (annualComputer != null ? !TechIsaRules.CanRun(build, annualComputer.InstructionSetId, IsaExtension.None) :
                IsaRuntimeMultiplier(build, cohort.Hardware == null ? target?.Specification : OsHardwareBlueprint(cohort.Hardware)) <= 0)
                return false;
        }
        if (target?.SystemId is { } historical && platform == target.Platform && OsProjects.FindProduct(historical) == null &&
            (game.WizardPlan is not { StaggeredRelease: true } || game.F06MarketSystemIds.Contains(historical)) &&
            cohort.Hardware == null && cohort.System == historical && (cohort.Major == 0 || cohort.Major == target.SystemMajor)) return true;
        if (target is { SystemId: null } && target.Platform == platform && GameRunsOnModel(target, cohort.Hardware) &&
            (!IsConsoleKitModel(target) || ConsoleModelRunsOn(target, cohort))) return true;
        if (game.WizardPlan?.SystemIds is not { Length: > 0 })
            return target == null && !game.B02RequiresExplicitSystems && (game.Platform == Platform.All || game.Platform == platform) &&
                (!HasIndustryCampaign || platform != Platform.Console || HasGenericConsoleCohortSdk(cohort));
        foreach (string id in game.F06MarketSystemIds)
        {
            if (id.StartsWith("isa-model/", StringComparison.Ordinal))
            {
                if (!HasIndustryCampaign || !int.TryParse(id.AsSpan("isa-model/".Length), NumberStyles.None, CultureInfo.InvariantCulture, out int modelId)) continue;
                var model = target?.ProductId == modelId ? target : ResolveOwnTarget(modelId);
                if (model != null && model.Platform == platform && GameRunsOnModel(model, cohort.Hardware) &&
                    (!IsConsoleKitModel(model) || ConsoleModelRunsOn(model, cohort))) return true;
            }
            else if ((id == cohort.System && OsProjects.FindProduct(id) == null || id == "APAS" && cohort.Hardware == null && cohort.System is "ADOS" or "DOS" && CalendarYearAt(month) >= 1979) &&
                (GameSupportsSystemVersion(game, id, cohort.Major, month) || cohort.Hardware == null && cohort.Major == 0 &&
                    platform == Platform.Console && FixF01SdkBalance.Settings.HistoricalModels.ContainsKey(id))) return true;
        }
        return false;
    }

    partial void ReadGameRuntimeCompatibility(GameProject game, IndustryPlatformTarget target, Platform platform,
        GameDeviceCohort cohort, int month, ref bool compatible);

    internal IndustryPlatformTarget GameOrderTarget(GameProject game, IndustryPlatformTarget target, Platform form, string variant)
    {
        var ids = game.F06MarketSystemIds;
        if (target?.Platform == form && (game.WizardPlan?.SystemIds is not { Length: > 0 } ||
            (target.SystemId is { } system && ids.Contains(system)) || GameRunsOnModel(target, variant)))
            return target;
        if (!HasIndustryCampaign) return null;
        if (form == Platform.Console && ids.Contains(variant) && HistoricalStudioTarget(variant, GameMonth, GameSystemMajor(game, variant, GameMonth)) is { } historical)
            return historical;
        foreach (string id in ids)
            if (id.StartsWith("isa-model/", StringComparison.Ordinal) &&
                int.TryParse(id.AsSpan("isa-model/".Length), NumberStyles.None, CultureInfo.InvariantCulture, out int modelId) &&
                ResolveOwnTarget(modelId) is { } model && model.Platform == form && GameRunsOnModel(model, variant)) return model;
        return null;
    }

    internal IndustryPlatformTarget GameOrderStockTarget(IndustryPlatformTarget target, GameTradeSku sku)
    {
        if (target != null && GameTradeModelId(target) == sku.ModelId) return target;
        if (sku.ModelId?.StartsWith("historical/", StringComparison.Ordinal) == true)
            return HistoricalStudioTarget(sku.ModelId["historical/".Length..], GameMonth);
        const string prefix = "player/";
        return sku.ModelId != null && sku.ModelId.StartsWith(prefix, StringComparison.Ordinal) &&
            int.TryParse(sku.ModelId.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int id)
            ? ResolveOwnTarget(id) : null;
    }

    partial void ReadGameRuntimeCompatibility(GameProject game, IndustryPlatformTarget target, Platform platform,
        GameDeviceCohort cohort, int month, ref bool compatible) =>
        compatible = GameUsesOsRuntime(game, target, platform, cohort, month);

    private bool GameUsesOsRuntime(GameProject game, IndustryPlatformTarget target, Platform platform, GameDeviceCohort cohort, int month) =>
        GameOsRuntime(game, target, platform, cohort, month).CanRun;

    private OsRuntimeResult GameOsRuntime(GameProject game, IndustryPlatformTarget target, Platform platform, GameDeviceCohort cohort, int month)
    {
        if (cohort.System == null) return default;
        OsRuntimeResult best = default;
        if (target?.SystemId is { } system && target.Platform == platform &&
            (game.WizardPlan is not { StaggeredRelease: true } || game.F06MarketSystemIds.Contains(system)))
            best = B06RuntimeAt(cohort.System, cohort.Major, system, target.SystemMajor, cohort.Hardware, month, game.InstructionBuild);
        foreach (string id in game.F06MarketSystemIds)
        {
            if (best.Mode == OsRuntimeMode.Native) break;
            if (id.StartsWith("isa-model/", StringComparison.Ordinal)) continue;
            var route = B06RuntimeAt(cohort.System, cohort.Major, id, GameSystemMajor(game, id, month), cohort.Hardware, month, game.InstructionBuild);
            if (route.MarketWeight > best.MarketWeight) best = route;
        }
        return best;
    }

    internal double GameRuntimeMarketWeight(GameProject game, IndustryPlatformTarget target, Platform platform,
        GameDeviceCohort cohort, int month)
    {
        if (game.WizardPlan?.TargetIsasBySystem != null)
            return SignedGameRuntime(game, target, platform, cohort, month).MarketWeight;
        if (cohort.System == BallySystemId || target?.SystemId == BallySystemId)
            return GameRunsInCohort(game, target, platform, cohort, month) ? 1 : 0;
        var runtime = GameOsRuntime(game, target, platform, cohort, month);
        return runtime.CanRun ? runtime.MarketWeight : GameRunsInCohort(game, target, platform, cohort, month) ? 1 : 0;
    }

    internal Dictionary<string, int> GameSystemMajors(IEnumerable<string> ids) => ids
        .Select(id => (Id: id, Major: OsProjects.FindProduct(id)?.LatestVersion?.Major ?? FindAnnualPlatform(id)?.Major))
        .Where(item => item.Major.HasValue).ToDictionary(item => item.Id, item => item.Major.Value, StringComparer.Ordinal);

    internal bool GameSupportsSystemVersion(GameProject game, string systemId, int major, int month) =>
        major == GameSystemMajor(game, systemId, month);

    private int GameSystemMajor(GameProject game, string systemId, int month)
    {
        if (game.WizardPlan?.SystemMajors?.TryGetValue(systemId, out int selected) == true) return selected;
        int baseline = game.IsReleased ? game.OriginalReleaseMonth : month;
        return OsProjects.FindProduct(systemId)?.Versions.LastOrDefault(v => v.ReleasedMonth <= baseline)?.Major ??
            FindAnnualPlatform(systemId)?.Major ?? 0;
    }

    private GameProject WizardReachProject(WizardProjectPlan plan) => new() { WizardPlan = plan with
        { SystemMajors = plan.SystemMajors ?? GameSystemMajors(plan.SystemIds), StaggeredRelease = false } };

    internal double PreviewWizardGameReach(WizardProjectPlan plan, string region, Platform platform, int month) =>
        PreviewGameReach(WizardReachProject(plan), region, platform, month);

    internal IReadOnlyList<(string Region, double Before, double After)> PreviewWizardReachDelta(WizardProjectPlan plan,
        string systemId, Platform platform, int month)
    {
        if (plan.TargetIsasBySystem != null)
            return PreviewWizardReachDelta(plan, systemId, null, platform, month)
                .Select(row => (row.Region, row.Before.Total, row.After.Total)).ToArray();
        using var scope = BeginGameWizardPreview();
        var others = plan.SystemIds.Where(id => id != systemId).ToArray();
        var before = others.Length == 0 ? null : WizardReachProject(plan with { SystemIds = others });
        var after = WizardReachProject(plan with { SystemIds = others.Append(systemId).ToArray() });
        return RegionalMarket.Regions.Select(region => (region,
            before == null ? 0 : PreviewGameReach(before, region, platform, month),
            PreviewGameReach(after, region, platform, month))).ToArray();
    }

    internal double PreviewGameReach(GameProject game, string region, Platform platform, int month) =>
        GameRegionAccess("0", region, month) ? (GameWizardPreview == null
                ? GameDeviceCohorts(region, platform, month) : WizardGameDeviceCohorts(region, platform, month))
            .Where(c => GameRunsInCohort(game, game.PlatformTarget, platform, c, month)).Sum(c => c.Units) : 0;
}
