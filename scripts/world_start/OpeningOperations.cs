using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    private sealed record OpeningOperatingRules(double HeadquartersRelocationMonths, double BusinessCreditMultiplier);
    private static readonly Lazy<OpeningOperatingRules> OpeningRules = new(() =>
        JsonSerializer.Deserialize<OpeningOperatingRules>(FileAccess.GetFileAsString("res://scripts/world_start/operating_rules.json")));
    private const string DifficultyPreferences = "user://opening_preferences.cfg";

    private double OpeningBusinessCreditMultiplier => _opening != null && Founder.Trait == FounderTrait.Business
        ? OpeningRules.Value.BusinessCreditMultiplier : 1;

    private static OptionButton BuildOpeningDifficulty()
    {
        var preferences = new ConfigFile();
        preferences.Load(DifficultyPreferences);
        int saved = preferences.GetValue("career", "ai_level", (int)GlobalSettings.Difficulty.Normal).AsInt32();
        return BuildDifficultyOptions("OpeningDifficulty", (GlobalSettings.Difficulty)saved);
    }

    private static OptionButton BuildDifficultyOptions(string name, GlobalSettings.Difficulty selected)
    {
        var options = new OptionButton { Name = name, FitToLongestItem = false };
        foreach (var mode in Enum.GetValues<GlobalSettings.Difficulty>())
            options.AddItem(Loc.Tr(AiDifficultyRules.DisplayKey(mode)), (int)mode);
        options.Select(options.GetItemIndex((int)AiDifficultyRules.Normalize(selected)));
        return options;
    }

    private static Action AddDifficultyDescription(Container parent, OptionButton options)
    {
        string Description() => Loc.Tr("opening.difficulty.description." + (GlobalSettings.Difficulty)options.GetSelectedId());
        var description = WorkspaceUi.Text(Description(), 14, WorkspaceUi.Muted);
        parent.AddChild(description);
        void Refresh() => description.Text = Description();
        options.ItemSelected += _ => Refresh();
        return Refresh;
    }

    internal void AddCareerDifficultySetting(Container parent)
    {
        parent.AddChild(WorkspaceUi.Text(Loc.Tr("design.difficulty.name")));
        var options = BuildDifficultyOptions("CareerDifficulty", GlobalSettings.GameDifficulty);
        options.Disabled = IsIronmanLocked || ModDecisionReadOnly;
        options.ItemSelected += index =>
        {
            if (!TrySetCareerDifficulty((GlobalSettings.Difficulty)options.GetItemId((int)index)))
                options.Select(options.GetItemIndex((int)GlobalSettings.GameDifficulty));
        };
        parent.AddChild(options);
        AddDifficultyDescription(parent, options);
        parent.AddChild(WorkspaceUi.Text(Loc.Tr(IsIronmanLocked
            ? "ironman.difficulty_locked" : "opening.difficulty.career_switch_hint"), 14, WorkspaceUi.Muted));
    }

    private bool TrySetCareerDifficulty(GlobalSettings.Difficulty next)
    {
        if (ModDecisionReadOnly || IsIronmanLocked || !Enum.IsDefined(next)) return false;
        GlobalSettings.GameDifficulty = next;
        return true;
    }

    internal static void AddOpeningDifficultySetting(Container parent, Action saveFailed)
    {
        parent.AddChild(WorkspaceUi.Text(Loc.Tr("opening.difficulty.default")));
        var difficulty = BuildOpeningDifficulty();
        parent.AddChild(difficulty);
        difficulty.ItemSelected += _ =>
        {
            var preferences = new ConfigFile();
            preferences.Load(DifficultyPreferences);
            preferences.SetValue("career", "ai_level", difficulty.GetSelectedId());
            if (preferences.Save(DifficultyPreferences) != Error.Ok)
                saveFailed?.Invoke();
        };
    }

    private void AddCareerOpeningSettings(Container parent)
    {
        AddOpeningDifficultySetting(parent, () => ShowToast(Loc.Tr("set.title"), Loc.Tr("save.write_failed"), DeskGold));
        if (_opening == null || !Founder.HasCreated || _gameOver) return;
        var location = WorkspaceUi.Text("");
        void UpdateLocation()
        {
            var current = EconomyData.All.First(e => e.Code == HomeEconomy);
            location.Text = Loc.UiText("总部所在经济体：", "Headquarters economy: ") + WorldAtlas.Label(current.Market) + " · " + HeadquartersLabel(current);
            if (AtlasTime.Note(current.Code, CalendarYearAt(GameMonth), MonthInYear) is { Length: > 0 } note)
                location.Text += "\n" + note;
        }
        UpdateLocation();
        parent.AddChild(location);
        if (MultiplayerHeadquartersGuest) return;
        var button = WorkspaceUi.ActionButton(Loc.Tr("opening.move_hq"), () => ShowHeadquartersRelocation(UpdateLocation));
        button.Name = "HeadquartersRelocation";
        parent.AddChild(button);
    }

    private static bool MultiplayerHeadquartersGuest => GlobalSettings.MultiplayerCareerSaves && StudioMultiplayer.Instance is { IsHost: false };
    private string HeadquartersLabel(EconomyInfo e) => $"{AtlasTime.Name(e, CalendarYearAt(GameMonth), MonthInYear)} ({e.Code})";
    private EconomyInfo HeadquartersTarget(string destination)
    {
        // A three-letter country may also be a region (MAF). UI selections are countries.
        if (EconomicRegionCatalog.IsActive(destination) && !EconomyData.All.Any(e => e.Code == destination))
        {
            if (destination == HomeRegion) return null;
            destination = _opening?.Region == destination ? _opening.Economy : EconomicRegionCatalog.DefaultEconomy(destination);
        }
        return EconomyData.All.FirstOrDefault(e => e.Code == destination);
    }

    private float HeadquartersRelocationQuote(string destination)
    {
        if (_opening == null || MultiplayerHeadquartersGuest || HeadquartersTarget(destination) is not {} country || country.Code == HomeEconomy) return 0;
        string region = EconomicRegionCatalog.ForEconomy(country.Code);
        var target = OpeningSnapshot.Area(region);
        double localMonthlyCosts = _roomMgr.TotalMonthlyRent + _empMgr.Employees.Sum(IndustryPayrollCost);
        double originLabor = OpeningSnapshot.Area(HomeRegion).LaborIndex;
        double movedCosts = originLabor > 0 ? localMonthlyCosts * target.LaborIndex / originLabor : localMonthlyCosts;
        return (float)Math.Ceiling(Math.Max(movedCosts, OpeningSnapshot.ServiceRewardFor(region)) *
            OpeningRules.Value.HeadquartersRelocationMonths);
    }

    private bool RelocateHeadquarters(string destination, float quoted)
    {
        if (_gameOver || _closingMonth || !Founder.HasCreated || !float.IsFinite(quoted) || quoted <= 0 ||
            HeadquartersTarget(destination) is not {} country || HeadquartersRelocationQuote(destination) != quoted ||
            !_res.SpendMoney(quoted, "relocation", null, "opening.move_hq")) return false;
        SetCurrentHeadquarters(EconomicRegionCatalog.ForEconomy(country.Code), country.Code);
        if (GlobalSettings.MultiplayerCareerSaves) OfficeNeedsSave = true;
        RecordInboxItem(InboxEventKind.CompanyRelocation, "player", HeadquartersLabel(country), country.Code);
        RebuildHUDTabs();
        return true;
    }

    private void SetCurrentHeadquarters(string region, string economy)
    {
        string origin = HomeRegion;
        _opening = _opening with { HeadquartersRegion = region, HeadquartersEconomy = economy };
        if (Acquisition.Region != null) Acquisition.Region = region;
        if (origin == region || _campusRegion != origin) return;
        _campusRegion = region;
        _campusFloor = Estate.Floors.FirstOrDefault(floor => floor.Region == region)?.Id ?? 0;
        _campusPolygon.Clear();
    }

    private void ShowHeadquartersRelocation(Action updated)
    {
        const string title = "opening.move_hq";
        var dialog = new ConfirmationDialog { CancelButtonText = Loc.Tr("ui.cancel"), Name = "HeadquartersRelocationQuote", Title = Loc.Tr(title),
            Exclusive = true, DialogHideOnOk = false, OkButtonText = Loc.Tr(title) };
        var body = WorkspaceUi.Stack();
        dialog.AddChild(body);
        var markets = WorldAtlas.Markets.Where(id => EconomyData.All.Any(e => e.Market == id)).ToArray();
        var area = new OptionButton { Name = "HeadquartersMarket", FitToLongestItem = false };
        foreach (var id in markets) area.AddItem(WorldAtlas.Label(id));
        area.Select(Array.IndexOf(markets, WorldAtlas.MarketOf(HomeEconomy)));
        body.AddChild(area);
        var country = new OptionButton { Name = "HeadquartersCountry", FitToLongestItem = false };
        body.AddChild(country);
        var estimate = WorkspaceUi.Text("");
        body.AddChild(estimate);
        EconomyInfo[] choices = [];
        string Destination() => country.Selected < 0 ? null : choices[country.Selected].Code;
        float quote = 0;
        void Refresh()
        {
            quote = HeadquartersRelocationQuote(Destination());
            estimate.Text = Loc.TrF("misc.total_cost", quote);
            if (Destination() is {} code && AtlasTime.Note(code, CalendarYearAt(GameMonth), MonthInYear) is { Length: > 0 } note)
                estimate.Text += "\n" + note;
            dialog.GetOkButton().Disabled = quote <= 0 || _res.Money < quote;
        }
        void SelectMarket()
        {
            country.Clear();
            choices = EconomyData.All.Where(e => e.Market == markets[area.Selected]).OrderBy(HeadquartersLabel).ToArray();
            foreach (var entry in choices) country.AddItem(HeadquartersLabel(entry));
            country.Select(Math.Max(0, Array.FindIndex(choices, e => e.Code == HomeEconomy)));
            Refresh();
        }
        area.ItemSelected += _ => SelectMarket();
        country.ItemSelected += _ => Refresh();
        dialog.Confirmed += () =>
        {
            if (!RelocateHeadquarters(Destination(), quote)) { Refresh(); return; }
            updated();
            dialog.QueueFree();
        };
        dialog.Canceled += dialog.QueueFree;
        _uiLayer.AddChild(dialog);
        SelectMarket();
        dialog.PopupCentered(new Vector2I(450, 190));
    }
}
