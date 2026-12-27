using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    // Keep every fact used for desktop disclosure in the refresh key. A receipt or delivery
    // can change the desktop in the same month, including outside the walkthrough.
    private readonly record struct GarageProgress(bool Project, bool Delivered, bool Released, bool FullDesktop,
        bool TutorialActive, bool TutorialResources, WorldTechEvidence Broadband, WorldTechEvidence Social, bool HardwareOpen, bool CommissionOpen, bool Listed,
        int OwnedPacks, int EarnedPacks, bool LoanActive, bool FirstGameStarted, bool EarlyNetwork = false);
    private GarageProgress? _lastGarageProgress;
    private Action _refreshGarageDock, _refreshGarageSearch;

    internal bool HasUnreleasedOriginalGame => _devMgr?.Projects.Any(p => !p.IsReleased && p.PostRelease == PostReleaseType.None) == true;

    private GarageProgress Garage => new(
        _devMgr?.Projects.Count > 0 || _software.Current != null || _side.Jobs.Count > 0,
        _tutorialMgr?.FirstContractDelivered == true || GaragePublisherTrust > 0,
        _devMgr?.CompletedProjects.Count > 0 || _software.Library.Count > 0,
        _files?.FullIndustryDesktop == true, _tutorialMgr?.Active == true, _tutorialMgr?.Active == true && _tutorialMgr.Current == TutorialManager.Chapter.Resources,
        AvailableAppOrigin(FixedBroadbandTech), AvailableAppOrigin("social"), IndustryHardwareOpen, CommissionMarketOpen, _devMgr?.IsListed == true,
        _ownedStudioPacks.Count, StudioPacks.Count(pack => _res?.PackRevenue >= pack.Revenue), Loan.HasActiveLoan,
        ProducerAvailable && HasUnreleasedOriginalGame);

    private void RefreshGarageDesktop()
    {
        if (!Alive(_iconGrid) || _files == null) return;
        bool divisionsChanged = HasIndustryCampaign && SyncDivisionDesktopApps();
        var progress = HasIndustryCampaign ? Garage : default(GarageProgress) with { Broadband = AvailableAppOrigin(FixedBroadbandTech) };
        progress = progress with { EarlyNetwork = F18NetworkGamesAvailable };
        if (_lastGarageProgress == progress && !divisionsChanged) return;
        _lastGarageProgress = progress;
        RefreshFiles();
        if (HasIndustryCampaign) _refreshGarageDock?.Invoke();
        _refreshGarageSearch?.Invoke();
    }

    private const string FixedBroadbandTech = "network.fixed_broadband";
    private string RequiredAppTech(string id) => id == "server" && (!F18NetworkGamesAvailable || EraOnline) ? FixedBroadbandTech : null;
    private WorldTechEvidence AvailableAppOrigin(string tech) => WorldTechnology.IsAvailable(tech) ? WorldTechnology.FirstEvidence(tech) : null;

    private bool AppTechLocked(string id) => RequiredAppTech(id) is string tech && !WorldTechnology.IsAvailable(tech);
    internal bool EraShowsApp(string id) => EraDisclosesApp(id) && !AppTechLocked(id);

    private bool EraDisclosesApp(string id)
    {
        if (id is "server" or "teams" or "research" or "software" or "engine" or "debt") return true;
        if (!HasIndustryCampaign) return true;
        if (id is "office" or "build") return false;
        var g = Garage;
        if (id == "outgoing") return g.CommissionOpen;
        if (id == "hardware") return g.HardwareOpen;
        if (g.FullDesktop) return true;
        string packId = id == "market" ? "exchange" : id;
        if (HasStudioPack(packId) || StudioPacks.Any(pack => pack.Id == packId && _res?.PackRevenue >= pack.Revenue)) return true;
        bool trading = g.Delivered || g.Released;
        return id switch
        {
            "work" or "staff" => g.Project || trading,
            "bank" or "finance" => trading || g.LoanActive || g.FirstGameStarted,
            "files" => trading,
            "room" or "talent" or "cards" or "awards" or "arcade" or "records" => g.Released,
            "business" or "packs" => trading || g.EarnedPacks > 0 || g.OwnedPacks > 0,
            "company" or "attack" => g.Released || g.Listed,
            "social" => g.Released || g.Social != null, // The archive also holds the studio's own release history.
            "market" or "voice" or "lottery" => false, // Their individual pack desks are disclosed above.
            _ => true
        };
    }

    private bool EraShowsTab(int tab) => EraShowsApp(tab switch
    {
        1 => "work", 3 => "teams", 4 => "staff", 5 => "research", 6 => "server", 7 => "company",
        8 => "attack", 9 => "room", 10 => "arcade", _ => "dev"
    });

    // IndustryBaseStation uses this historical benchmark for a price premium.
    internal bool EraOnline => WorldTechnology.IsAvailable(FixedBroadbandTech);
    private bool DigitalPaymentsAvailable => WorldTechnology.IsAvailable("commerce.digital_payments");
    private bool OnlineDistributionAvailable => (HasIndustryCampaign ? CommercialInternetAvailable() : EraOnline) && WorldTechnology.IsAvailable("media.Digital");
    internal bool DigitalStoreAvailable => OnlineDistributionAvailable && DigitalPaymentsAvailable;
    private bool SubscriptionAvailable => DigitalStoreAvailable;
    // Free games earn advertising revenue without charging the customer.
    internal bool EraFreeToPlay => OnlineDistributionAvailable;

    private static bool UsesHouseholdDisplay(IndustryHardwareBlueprint model) =>
        !model.Workstation && model.Form is IndustryDevice.Home or IndustryDevice.Desktop;

    // Models with recorded customer shipments supply both the installed-base weights and the
    // retail dates. An unbuilt design or a calendar-generated rival template is not a shipment.
    private IEnumerable<(IndustryHardwareBlueprint Board, int FirstMonth, long Players)> ShippedConsumerModels()
    {
        foreach (var p in Hardware.Products)
            if (p.PlayerUnits > 0 && p.FirstSale is { Month: >= 0 } sale && sale.Month <= GameMonth && !p.Blueprint.Workstation)
                yield return (p.Blueprint, sale.Month, p.PlayerUnits);
        foreach (var firm in MarketRivals.Firms)
            foreach (var (quarter, model) in firm.ShippedModels)
                if (model.Players > 0 && model.FirstShipment >= 0 && model.FirstShipment <= GameMonth &&
                    firm.ModelBlueprints.TryGetValue(quarter, out var board) && !board.Workstation)
                    yield return (board, model.FirstShipment, model.Players);
    }

    private double IndustryHdDisplayShare
    {
        get
        {
            const string id = "display.household_hd";
            if (!WorldTechnology.IsAvailable(id)) return 0;
            int? discovery = WorldTechnology.FirstEvidence(id)?.Month;
            double players = 0, eligible = 0;
            int firstRetail = int.MaxValue;
            foreach (var (board, firstMonth, units) in ShippedConsumerModels())
            {
                if (!UsesHouseholdDisplay(board)) continue;
                players += units;
                if (discovery.HasValue && firstMonth < discovery.Value) continue;
                eligible += units;
                firstRetail = Math.Min(firstRetail, firstMonth);
            }
            if (eligible == 0) return 0;
            double months = GameMonth - firstRetail;
            return (eligible / players) / (1 + Math.Exp(-months / TechRoadmap.Balance.HdDisplayTransitionMonths));
        }
    }

    private double HouseholdDisplayPerformance(double performance)
    {
        if (!HasIndustryCampaign) return performance;
        var rules = TechRoadmap.Balance;
        // Simulation, input and frame rate can still benefit on a standard-definition screen.
        if (performance <= rules.StandardDisplayPerformance) return performance;
        double highResolutionWork = (performance - rules.StandardDisplayPerformance) * rules.DisplaySensitiveFraction;
        return performance - highResolutionWork * (1 - IndustryHdDisplayShare);
    }

    private bool MarketHasGeneralPurposeDevice(IndustryDevice form) =>
        WorldTechnology.IsAvailable("device." + form) &&
        (!HasIndustryCampaign || ShippedConsumerModels().Any(model => model.Board.Form == form && GeneralPurposeBoard(model.Board)));

    internal bool EraPlatform(Platform platform) => platform switch
    {
        Platform.Mobile or Platform.All => MarketHasGeneralPurposeDevice(IndustryDevice.Touch),
        _ => true
    };

    internal string IndustryPcPlatformName() => MarketHasGeneralPurposeDevice(IndustryDevice.Desktop)
        ? Loc.Tr("plat.PC") : StoreprodText.Current.GarageTerminal;

    internal GameGenre[] EraGenres() => Array.FindAll(Enum.GetValues<GameGenre>(), EraGenre);
    internal bool EraGenre(GameGenre genre) => GameInitialUnlocks.IsGenreUnlocked(genre, WorldTechnology) &&
        (genre is not (GameGenre.MMO or GameGenre.MOBA) || EraOnline);

    internal bool EraComponent(GameComponent component) =>
        (string.IsNullOrEmpty(component.RequiredTech) || WorldTechnology.IsAvailable(component.RequiredTech) ||
            component.Id == "physics_play" && WorldTechnology.IsAvailable("physics_v1")) &&
        (component.Id != "ray_trace" || WorldTechnology.IsAvailable("rays")) &&
        (component.Id != "cloud_save" && component.Category != ComponentCategory.Online || (component.Id == "cloud_save" ? EraOnline : F18NetworkGamesAvailable));

    internal bool EraFollowup(PostReleaseType kind) => kind switch
    {
        PostReleaseType.Expansion => WorldTechnology.IsAvailable("media.Disk") || WorldTechnology.IsAvailable("media.Disc") ||
            WorldTechnology.IsAvailable("media.Digital"),
        PostReleaseType.ModKit => WorldTechnology.IsAvailable("tools.game_mod_kit"),
        PostReleaseType.SkinDLC => DigitalStoreAvailable,
        _ => true
    };
    private bool EraSoftwarePlatform(int id) => id switch
    {
        0 => true,
        1 => EraPlatform(Platform.Mobile),
        2 => WorldTechnology.IsAvailable("browser") && (HasIndustryCampaign ? CommercialInternetAvailable(web: true) : EraOnline),
        3 => DigitalStoreAvailable,
        4 => WorldTechnology.IsAvailable("cross_v2") && EraPlatform(Platform.All),
        _ => false
    };
    private bool EraSoftwareMode(SoftwareMode mode) => mode switch
    {
        SoftwareMode.Ads => EraFreeToPlay,
        SoftwareMode.Purchases or SoftwareMode.Combined => DigitalStoreAvailable,
        SoftwareMode.Subscription => SubscriptionAvailable,
        _ => true
    };
}
