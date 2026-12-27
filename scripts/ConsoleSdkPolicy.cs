using System;
using System.Linq;

public partial class GameManager
{
    internal const string BallySystemId = "BALLY";

    internal static bool AllowsBallyBuild(string language, string engine) => language == "BASIC" && string.IsNullOrEmpty(engine);

    private static bool BallyTitle(GameProject game) => (game.WizardPlan ?? game.BaseProject?.WizardPlan) is { } plan &&
        (game.WizardPlan == null ? game.BaseProject?.F06MarketSystemIds ?? Array.Empty<string>() : game.F06MarketSystemIds).Contains(BallySystemId) &&
        AllowsBallyBuild(plan.LanguageForSystem(BallySystemId), plan.EngineId);

    internal static bool IsConsoleKitModel(IndustryPlatformTarget model) =>
        model is { SystemId: null, Specification: { } board } && ConsoleDevice(board.Form);

    internal IndustryPlatformTarget[] ConsoleKitModels() => !HasIndustryCampaign ? [] : DesignTargets
        .Where(p => ConsoleDevice(p.Blueprint.Form) && !IndustryCommercialEdition(p.Blueprint)).Select(SignOwnTarget)
        .Concat(RivalTargets().Where(IsConsoleKitModel))
        .Where(ConsoleModelOnSale)
        .Concat(TechAvailability.AvailableSystemIds.Select(id => HistoricalStudioTarget(id, GameMonth))
            .Where(model => model != null && ConsoleHistoricalOnSale(model.SystemId))).ToArray();

    private bool ConsoleHistoricalOnSale(string id) =>
        TechHistoryCatalog.Current.FindSystem(id)?.Architecture == "console_system" &&
        RegionalMarket.Regions.Any(region => HistoricalConsoleOnSale(id, region, GameMonth));

    private bool ConsoleModelOnSale(IndustryPlatformTarget model)
    {
        if (model?.SystemId is { } historical) return ConsoleHistoricalOnSale(historical);
        if (!IsConsoleKitModel(model)) return false;
        if (model.Own)
            return Hardware.Products.Find(p => p.Id == model.ProductId) is { Retired: false, Runout: false, FirstSale: { } first } &&
                first.Month <= GameMonth;
        var firm = MarketRivals.Firms.Find(f => f.Name == model.Maker);
        return firm != null && RivalTarget(firm, model.ModelQuarter) != null &&
            firm.Manufacturing?.Models.Find(p => p.Id == model.ModelQuarter + 1) is not ({ Retired: true } or { Runout: true });
    }

    // Use the live board, never the signed or UI snapshot. Regional overrides follow the
    // same configuration as shipment; the desk shows the model manufacturer's home market.
    internal PlatformSdkTarget ConsoleModelSdkTarget(IndustryPlatformTarget model)
    {
        if (!HasIndustryCampaign || model == null) return null;
        if (model.SystemId is { } historical)
        {
            var current = HistoricalStudioTarget(historical, GameMonth);
            return current != null && current.SystemMajor == model.SystemMajor && ConsoleHistoricalOnSale(historical)
                ? SystemSdkTarget(historical, current.SystemMajor) : null;
        }
        IndustryHardwareBlueprint board;
        string owner, hardware, region;
        if (model.Own)
        {
            var product = Hardware.Products.Find(p => p.Id == model.ProductId) ?? AcquiredHardware.FirstOrDefault(p => p.Id == model.ProductId);
            if (product == null) return null;
            var firm = Hardware.Products.Contains(product) ? null : MarketRivals.Firms.Find(f => f.AcquiredPlayerHardware &&
                f.Manufacturing?.Models.Contains(product) == true);
            board = product.Blueprint;
            owner = firm == null ? PlayerTechCompany : RivalTechCompany(firm.Name);
            hardware = RivalHardwareId(product);
            region = firm == null ? HomeRegion : BankArea(firm.Name).ToString();
        }
        else
        {
            var firm = MarketRivals.Firms.Find(f => f.Name == model.Maker);
            if (firm == null) return null;
            board = firm.Manufacturing?.Models.Find(p => p.Id == model.ModelQuarter + 1)?.Blueprint ??
                StoredRivalBlueprint(firm, model.ModelQuarter);
            owner = RivalTechCompany(firm.Name);
            hardware = RivalMarketModelId(firm.Name, model.ModelQuarter);
            region = BankArea(firm.Name).ToString();
        }
        if (board == null || !ConsoleDevice(board.Form)) return null;
        var market = new PressureMarketKey(region, MarketForm(board.Form).ToString(), "system");
        var preload = F24ShipmentPreload(owner, hardware, market, board.Preload);
        // Bare firmware and the legacy embedded fallback do not have a published console OS SDK.
        if (preload == null || preload.HardwareTargetId != hardware ||
            !OsBuyerChannels(MarketBuyer.Manufacturer).Contains(preload.Channel) ||
            !CanShipWithOs(preload.SystemId, preload.MajorVersion, hardware, owner, preload.Channel, market, board)) return null;
        return SystemSdkTarget(preload.SystemId, preload.MajorVersion);
    }

    internal (string SystemName, double MarketShare, PlatformSdkQuote Quote) ReadConsoleKit(IndustryPlatformTarget model)
    {
        var target = ConsoleModelSdkTarget(model);
        if (target == null) return default;
        var quote = PreviewPlatformSdk(PlayerTechCompany, target);
        if (!ConsoleModelOnSale(model) && !quote.HasAccess) quote = quote with { BlockKey = SdkUnavailable };
        return quote.Terms == null ? default : (OsProjects.FindProduct(target.Id)?.Name ?? Loc.Tr(TechHistoryCatalog.Current.FindSystem(target.Id).NameKey), ConsoleOsMarketShare(target.Id), quote);
    }

    private double ConsoleOsMarketShare(string systemId)
    {
        double total = 0, system = 0;
        // Same census as game platform reach: retail consoles/handhelds, opening stock and historical systems.
        foreach (string region in RegionalMarket.Regions)
        foreach (var device in GameDeviceCohorts(region, Platform.Console, GameMonth))
        {
            total += device.Units;
            if (device.System == systemId) system += device.Units;
        }
        return total > 0 ? system / total : 0;
    }

    internal bool TryBuyConsoleKit(IndustryPlatformTarget model, PlatformSdkQuote quote)
    {
        var target = ConsoleModelSdkTarget(model);
        return target != null && ConsoleModelOnSale(model) && quote?.Target == target &&
            quote.Buyer == PlayerTechCompany && TryBuyPlatformSdk(quote);
    }

    private bool HasConsoleGenerationSupport(int generation) => ConsoleKitModels().Any(model =>
        model.SystemId != BallySystemId && (model.SystemId != null || model.Specification.Architecture == generation) &&
        HasPlatformSdk(PlayerTechCompany, ConsoleModelSdkTarget(model)));

    internal PlatformSdkTarget CurrentModelSdkTarget(IndustryPlatformTarget model) =>
        IsConsoleKitModel(model) ? ConsoleModelSdkTarget(model) : ModelSdkTarget(model);

    internal bool ConsoleModelRunsOn(IndustryPlatformTarget model, GameDeviceCohort cohort) =>
        cohort.System != null && ConsoleModelSdkTarget(model) is { } target && cohort.System == target.Id && cohort.Major == target.Version;

    private bool HasGenericConsoleCohortSdk(GameDeviceCohort cohort) => cohort.System != null && cohort.System != BallySystemId &&
        (cohort.Hardware != null ? OsProjects.FindProduct(cohort.System) != null :
            ConsoleHistoricalOnSale(cohort.System)) &&
        HasPlatformSdk(PlayerTechCompany, SystemSdkTarget(cohort.System, cohort.Major));
}
