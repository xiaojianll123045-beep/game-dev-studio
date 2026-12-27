using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>黑天鹅事件和可选的经营应对。</summary>
public class BlackSwanEvent
{
    public string Id { get; set; }
    public string Title { get; set; }
    public string Description { get; set; }
    public int DurationMonths { get; set; } = 6;
    public int RemainingMonths { get; set; }

    /// <summary>当前生效的全局 modifiers</summary>
    public Dictionary<string, float> ActiveModifiers { get; set; } = new();

    /// <summary>玩家是否已做出应对</summary>
    public bool PlayerResponded { get; set; }

    /// <summary>玩家选择（0=选项A，1=选项B，2=接受原影响）</summary>
    public int PlayerChoice { get; set; }

    public string ChoiceATitle { get; set; }
    public string ChoiceADesc { get; set; }
    public string ChoiceBTitle { get; set; }
    public string ChoiceBDesc { get; set; }

    /// <summary>选择的效果（延迟一帧执行）</summary>
    public Action<int> OnChoose { get; set; }
    internal int TemplateIndex { get; set; } = -1;
    internal bool OffersLayoffs { get; init; }

    /// <summary>每月勾选效果</summary>
    public Action<GameManager> MonthlyEffect { get; set; }

    /// <summary>该事件是否为正面</summary>
    public bool IsPositive => ActiveModifiers.Any(modifier => modifier.Key != "platform_boom_market" && modifier.Value > 1f);
}

/// <summary>全局黑天鹅事件管理器</summary>
public static partial class BlackSwanManager
{
    public static List<BlackSwanEvent> ActiveEvents { get; } = new();
    public static List<BlackSwanEvent> EventHistory { get; } = new();

    private static Random _rng => IndustryReplay.For("black-swan");

    /// <summary>Mod 注册自定义事件模板</summary>
    public static void RegisterTemplate(Func<BlackSwanEvent> template)
    {
        if (template != null) _templates.Add(template);
    }

    /// <summary>所有可用事件模板</summary>
    private static readonly List<Func<BlackSwanEvent>> _templates = new()
    {
        CreateOpenWorldFatigue,
        CreatePlatformBoom,
        CreateEconomicCrisis,
        CreateGenreRevival,
        CreateTechLeap,
        CreatePiracyWave,
        CreateIndieSpring,
    };

    internal static bool IsOpenWorld(GameProject project) => project?.EquippedComponents?.Contains("open_world") == true;

    // Built-in slot numbers are stored in replay snapshots.
    private const int OpenWorldFatigueIndex = 0;
    private const int PlatformBoomIndex = 1;
    private const int EconomicCrisisIndex = 2;
    private const int GenreRevivalIndex = 3;
    private const int TechLeapIndex = 4;
    private const int PiracyWaveIndex = 5;
    private const int IndieSpringIndex = 6;
    private const float EconomicCrisisSales = .8f;
    private const int EconomicCrisisMonths = 6;
    private const string Mature3dTech = "3d_v2";
    private const int RetroAdoptionMonths = 6;
    private static readonly int BuiltInTemplateCount = _templates.Count;

    internal static bool CanRunTemplate(int index, GameManager game, bool restoring = false) => index switch
    {
        OpenWorldFatigueIndex => restoring || game.GetNodeOrNull<GameDevManager>("GameDevManager")?.HasOpenWorldMarketFatigue() == true,
        // Preserve events already drawn by an older save, or whose market signal has passed.
        PlatformBoomIndex => restoring || game.HasBlackSwanPlatformMarket(),
        EconomicCrisisIndex => restoring || game.BlackSwanRecessionEligible,
        GenreRevivalIndex => restoring || CanStartGenreRevival(game),
        TechLeapIndex => game.WorldTechnology.IsAvailable("ml_ai"),
        PiracyWaveIndex => restoring || game.HasBlackSwanOnlineDistribution,
        IndieSpringIndex => restoring || game.HasBlackSwanLargePublisher(),
        _ => true,
    };

    private static bool CanStartGenreRevival(GameManager game)
    {
        if (game.GameYear <= 1 || !game.WorldTechnology.IsAvailable(Mature3dTech)) return false;

        // Give mature 3D time to reach the market. Old research receipts can lack a date.
        int? discoveryMonth = game.WorldTechnology.FirstEvidence(Mature3dTech)?.Month;
        return discoveryMonth == null || game.GameMonth - discoveryMonth.Value >= RetroAdoptionMonths;
    }

    internal static void ClearModTemplates() => _templates.RemoveRange(BuiltInTemplateCount, _templates.Count - BuiltInTemplateCount);

    /// <summary>每月调用，极低概率触发新事件</summary>
    public static void MonthlyTick(GameManager gm)
    {
        // 已有事件到期
        for (int i = ActiveEvents.Count - 1; i >= 0; i--)
        {
            ActiveEvents[i].RemainingMonths--;
            if (ActiveEvents[i].RemainingMonths <= 0)
            {
                EventHistory.Add(ActiveEvents[i]);
                ActiveEvents.RemoveAt(i);
            }
        }

        // 触发新事件（~3% 每月概率）
        if (ActiveEvents.Count == 0 && _rng.NextDouble() < 0.03 && gm.GameMonth > 3)
        {
            ModAPI.FireHooks(ModAPI.GameHook.BeforeBlackSwan);
            var eligible = Enumerable.Range(0, _templates.Count).Where(i => CanRunTemplate(i, gm)).ToArray();
            if (eligible.Length == 0) return;
            int index = eligible[_rng.Next(eligible.Length)];
            var evt = _templates[index]();
            if (index == EconomicCrisisIndex)
            {
                gm.MarkBlackSwanRecession();
                if (gm.HasIndustryCampaign) evt.ActiveModifiers.Remove("all_sales");
            }
            if (index == PlatformBoomIndex) RecordPlatformBoomMarkets(gm, evt);
            evt.TemplateIndex = index;
            StartEvent(gm, evt);
        }
    }

    internal static void StartEvent(GameManager gm, BlackSwanEvent evt)
    {
        evt.RemainingMonths = evt.DurationMonths;
        ActiveEvents.Add(evt);
        OfferResponse(gm, evt);
    }

    private static void OfferResponse(GameManager gm, BlackSwanEvent evt)
    {
        var staff = gm.GetNode<EmployeeManager>("EmployeeManager");
        var selected = new HashSet<Employee>();
        Team selectedTeam = null;
        bool Pending() => ActiveEvents.Contains(evt) && !evt.PlayerResponded;
        long Severance() => selected.Sum(person => gm.StaffDismissalCost(person, EmployeeStaffingCosts.OrdinarySeveranceTerms));
        bool CanLayOff() => selected.Count > 0 && selected.All(person => staff.Employees.Contains(person) && person.CanLeaveVoluntarily) &&
            gm.ResMgr.Money >= Severance();
        bool Respond(int choice, string label)
        {
            if (!Pending()) return false;
            if (evt.OffersLayoffs && choice == 0)
            {
                if (!CanLayOff()) return false;
                int dismissed = 0;
                foreach (var person in selected.OrderBy(person => person.Id).ToArray())
                    if (staff.DismissEmployee(person, EmployeeStaffingCosts.OrdinarySeveranceTerms)) dismissed++;
                if (dismissed == 0) return false;
                var dev = Services.GameDevManager;
                dev.PublisherReputation = Mathf.Max(0, dev.PublisherReputation - SwanRules.Value.LayoffReputationLoss);
            }
            if (!TryTemplateResponse(gm, evt, choice, selectedTeam)) return false;
            evt.PlayerResponded = true;
            evt.PlayerChoice = choice;
            if (choice < 2) evt.OnChoose?.Invoke(choice);
            gm.ShowToast(evt.Title, Loc.TrF("interface.swan.chosen", label), choice == 0 ? Theme.Success : Theme.Warning);
            ModAPI.FireHooks(ModAPI.GameHook.AfterBlackSwanResponse);
            return true;
        }
        var options = new List<GameManager.StudioEventOption>();
        Action<VBoxContainer> form = null;
        Func<bool> availableA = null;
        if (evt.OffersLayoffs)
        {
            availableA = CanLayOff;
            form = body =>
            {
                var total = WorkspaceUi.Text(Loc.TrF("misc.total_cost", Severance()), 14);
                body.AddChild(total);
                foreach (var person in staff.Employees.Where(e => e.CanLeaveVoluntarily).OrderBy(e => e.Id))
                {
                    long cost = gm.StaffDismissalCost(person, EmployeeStaffingCosts.OrdinarySeveranceTerms);
                    var box = new CheckBox { Text = $"{person.DisplayName} · {Loc.TrF("misc.total_cost", cost)}", ButtonPressed = selected.Contains(person) };
                    box.Toggled += value =>
                    {
                        if (value) selected.Add(person); else selected.Remove(person);
                        total.Text = Loc.TrF("misc.total_cost", Severance());
                    };
                    body.AddChild(box);
                }
            };
        }
        else if (evt.Id == "indie_spring")
        {
            availableA = () => selectedTeam != null && Services.TeamManager.Teams.Contains(selectedTeam) && Services.TeamManager.Teams.Count >= 2;
            form = body =>
            {
                var chooser = new OptionButton();
                chooser.AddItem(Loc.Tr("evt.teambuild_no"));
                var teams = Services.TeamManager.Teams.ToArray();
                foreach (var team in teams) chooser.AddItem(team.Name);
                chooser.Selected = selectedTeam == null ? 0 : Array.IndexOf(teams, selectedTeam) + 1;
                chooser.ItemSelected += index => selectedTeam = index > 0 ? teams[(int)index - 1] : null;
                body.AddChild(chooser);
            };
        }
        else if (evt.Id == "platform_boom")
            availableA = () => Services.TeamManager.Teams.Any(t => t.Task == TeamTask.DevelopGame && NewPlatform(evt, t.CurrentProject));
        else if (evt.Id == "piracy_wave")
            availableA = () => gm.ResMgr.Money >= SwanRules.Value.PiracyDrmCost;
        options.Add(new(evt.ChoiceATitle, () => Respond(0, evt.ChoiceATitle), availableA, evt.ChoiceADesc));
        options.Add(new(evt.ChoiceBTitle, () => Respond(1, evt.ChoiceBTitle), Preview: evt.ChoiceBDesc));
        string noResponse = Loc.Tr("popup.fan_ignore");
        options.Add(new(noResponse, () => Respond(2, noResponse)));
        gm.AddStudioEvent($"black_swan:{evt.Id}", Pending, evt.Title, evt.Description, Theme.Danger, options.ToArray(), true, form);
    }

    /// <summary>获取当前对所有游戏的销量 modifier</summary>
    public static float GetSalesModifier(GameProject proj)
    {
        float mod = 1f;
        foreach (var evt in ActiveEvents)
        {
            mod *= TemplateSales(evt, proj);
            foreach (var kv in evt.ActiveModifiers)
            {
                if (kv.Key == "all_sales") mod *= evt.Id == "piracy_wave" && Chosen(evt) == 0 ? (1 + kv.Value) / 2 : kv.Value;
                if (kv.Key == "genre_sales_openworld" && IsOpenWorld(proj))
                    mod *= evt.PlayerResponded ? evt.PlayerChoice == 0 ? (1 + kv.Value) / 2 :
                        evt.PlayerChoice == 1 && proj.ReleaseReviewScore > 85 ? 1.2f : kv.Value : kv.Value;
                if (kv.Key == "genre_sales" && proj != null && evt.Id?.Split('_') is { Length: > 1 } id &&
                    string.Equals(proj.Genre.ToString(), id[1], StringComparison.OrdinalIgnoreCase)) mod *= kv.Value;
            }
        }
        return mod;
    }

    // ═══════════════════ 事件模板 ═══════════════════

    private static BlackSwanEvent CreateOpenWorldFatigue() => new()
    {
        Id = "openworld_fatigue",
        Title = Loc.Tr("interface.swan.openworld_fatigue.title"),
        Description = Loc.Tr("interface.swan.openworld_fatigue.description"),
        DurationMonths = 6,
        ActiveModifiers = new() { ["genre_sales_openworld"] = 0.6f },
        ChoiceATitle = Loc.UiText("调整发行策略", "Adjust release strategy"),
        ChoiceADesc = Loc.UiText("开放世界作品的销量惩罚减半。", "Halve the sales penalty for open-world games."),
        ChoiceBTitle = Loc.Tr("interface.swan.openworld_fatigue.option_b"),
        ChoiceBDesc = Loc.UiText("开放世界作品评分高于 85 时，销量改为增加 20%。其余作品维持原有惩罚。",
            "Open-world games rated above 85 gain 20% sales. Other open-world games keep the original penalty."),
    };

    private static BlackSwanEvent CreatePlatformBoom() => new()
    {
        Id = "platform_boom",
        Title = Loc.Tr("interface.swan.platform_boom.title"),
        Description = Loc.Tr("interface.swan.platform_boom.description"),
        DurationMonths = 3,
        ActiveModifiers = new(),
        ChoiceATitle = Loc.Tr("interface.swan.platform_boom.option_a"),
        ChoiceADesc = PlatformResponsePreview(),
        ChoiceBTitle = Loc.Tr("interface.swan.platform_boom.option_b"),
        ChoiceBDesc = Loc.Tr("interface.swan.platform_boom.detail_b"),
    };

    internal static BlackSwanEvent CreateEconomicCrisis() => new()
    {
        Id = "economic_crisis",
        Title = Loc.Tr("interface.swan.economic_crisis.title"),
        Description = Loc.Tr("interface.swan.economic_crisis.description"),
        DurationMonths = EconomicCrisisMonths,
        ActiveModifiers = new() { ["all_sales"] = EconomicCrisisSales },
        ChoiceATitle = Loc.Tr("interface.swan.economic_crisis.option_a"),
        ChoiceADesc = $"{Loc.Tr("comp.publisher_rep")} −{SwanRules.Value.LayoffReputationLoss * 100:0}",
        ChoiceBTitle = Loc.Tr("interface.swan.economic_crisis.option_b"),
        ChoiceBDesc = Loc.Tr("interface.swan.economic_crisis.detail_b"),
        OffersLayoffs = true,
    };

    private static BlackSwanEvent CreateGenreRevival() => new()
    {
        Id = "genre_revival",
        Title = Loc.Tr("interface.swan.genre_revival.title"),
        Description = Loc.Tr("interface.swan.genre_revival.description"),
        DurationMonths = 8,
        ActiveModifiers = new() { ["genre_bonus_retro"] = 1.5f },
        ChoiceATitle = Loc.Tr("interface.swan.genre_revival.option_a"),
        ChoiceADesc = Loc.Tr("interface.swan.genre_revival.detail_a"),
        ChoiceBTitle = Loc.Tr("interface.swan.genre_revival.option_b"),
        ChoiceBDesc = Loc.Tr("interface.swan.genre_revival.detail_b"),
    };

    private static BlackSwanEvent CreateTechLeap() => new()
    {
        Id = "tech_leap",
        Title = Loc.Tr("interface.swan.tech_leap.title"),
        Description = Loc.Tr("interface.swan.tech_leap.description"),
        DurationMonths = 6,
        ActiveModifiers = new(),
        ChoiceATitle = Loc.Tr("interface.swan.tech_leap.option_a"),
        ChoiceADesc = Loc.Tr("interface.swan.tech_leap.detail_a"),
        ChoiceBTitle = Loc.Tr("interface.swan.tech_leap.option_b"),
        ChoiceBDesc = Loc.Tr("interface.swan.tech_leap.detail_b"),
    };

    private static BlackSwanEvent CreatePiracyWave() => new()
    {
        Id = "piracy_wave",
        Title = Loc.Tr("interface.swan.piracy_wave.title"),
        Description = Loc.Tr("interface.swan.piracy_wave.description"),
        DurationMonths = 6,
        ActiveModifiers = new() { ["all_sales"] = 0.7f },
        ChoiceATitle = Loc.Tr("interface.swan.piracy_wave.option_a"),
        ChoiceADesc = Loc.Tr("interface.swan.piracy_wave.detail_a"),
        ChoiceBTitle = Loc.Tr("interface.swan.piracy_wave.option_b"),
        ChoiceBDesc = Loc.Tr("interface.swan.piracy_wave.detail_b"),
    };

    private static BlackSwanEvent CreateIndieSpring() => new()
    {
        Id = "indie_spring",
        Title = Loc.Tr("interface.swan.indie_spring.title"),
        Description = Loc.Tr("interface.swan.indie_spring.description"),
        DurationMonths = 9,
        ActiveModifiers = new() { ["indie_bonus"] = 1.6f },
        ChoiceATitle = Loc.Tr("interface.swan.indie_spring.option_a"),
        ChoiceADesc = Loc.Tr("interface.swan.indie_spring.detail_a"),
        ChoiceBTitle = Loc.Tr("interface.swan.indie_spring.option_b"),
        ChoiceBDesc = Loc.Tr("interface.swan.indie_spring.detail_b"),
    };
}

public partial class GameDevManager
{
    internal bool HasOpenWorldMarketFatigue()
    {
        if (_gm == null) return false;
        int[] months = ReleasedGameSources()
            .Where(p => UsesFullProduction(p) && BlackSwanManager.IsOpenWorld(p) && p.Sales > 0 &&
                _gm.GameMonth - p.OriginalReleaseMonth is >= 0 and < 24)
            .DistinctBy(p => p.DesktopId).Select(p => p.OriginalReleaseMonth)
            .Concat(_gm.OpenWorldRivalReleaseMonths()).ToArray();
        return BaseRedOceanPenalty(months.Length) < 1f && months.Max() - months.Min() >= 6;
    }
}

public partial class GameManager
{
    private IEnumerable<GameProject> SwanPlayerGames() => (_devMgr?.ReleasedGameSources() ?? Enumerable.Empty<GameProject>())
        .Where(p => GameDevManager.UsesFullProduction(p) && p.Sales > 0 && p.OriginalReleaseMonth <= GameMonth)
        .DistinctBy(p => p.DesktopId);

    private IEnumerable<AIStudio.AIGameRelease> SwanRivalGames() => (_competitor?.Studios.AsEnumerable() ?? Enumerable.Empty<AIStudio>())
        .SelectMany(s => s.Releases).Where(g => g.Sales > 0 && g.ReleaseMonth <= GameMonth);

    internal bool HasBlackSwanOnlineDistribution => OnlineDistributionAvailable && SwanPlayerGames().Select(p => p.Market)
        .Concat(SwanRivalGames().Select(g => g.MarketSales?.Account)).Where(book => book != null)
        .SelectMany(book => book.Receipts).Where(r => GameMonth - r.Month is >= 0 and < 12 &&
            r.Trade?.Lines.Any(line => line.Paid > 0 && line.Sku.Medium == IndustryMedium.Digital) == true)
        .Select(r => r.Month).Distinct().Take(2).Count() == 2;

    internal bool HasBlackSwanPlatformMarket() => HasBlackSwanPlatformMarket(Platform.Console) || HasBlackSwanPlatformMarket(Platform.Mobile);

    internal bool HasBlackSwanPlatformMarket(Platform platform)
    {
        bool mobile = platform == Platform.Mobile;
        if (!WorldTechnology.IsAvailable("cross_v2") && (mobile || !WorldTechnology.IsAvailable("cross_v1"))) return false;
        if (mobile && !EraPlatform(Platform.Mobile)) return false;
        if (!HasIndustryCampaign)
            return SwanPlayerGames().Where(p => p.Platform == platform).Select(p => p.OriginalReleaseMonth)
                .Concat(SwanRivalGames().Where(p => p.MarketSales?.Target?.Platform == platform).Select(p => p.ReleaseMonth))
                .Where(month => GameMonth - month < 12).Distinct().Take(2).Count() == 2;
        bool Matches(IndustryHardwareBlueprint board) => mobile
            ? board.Form == IndustryDevice.Touch && GeneralPurposeBoard(board) : ConsoleDevice(board.Form);
        return ShippedConsumerModels().Where(m => Matches(m.Board) && GameMonth - m.FirstMonth is >= 2 and <= 12 &&
                (mobile || m.Board.Architecture >= _currentConsoleGen))
            .Select(m => m.Board.Architecture).Distinct().Any(generation =>
                HardwareRetailInBothMonths(b => Matches(b) && b.Architecture == generation, GameMonth - 2, GameMonth - 1));
    }

    internal bool HasBlackSwanLargePublisher()
    {
        var player = SwanPlayerGames().Where(p => p.Market != null).ToArray();
        var rivals = SwanRivalGames().Where(g => g.MarketSales is { Account: not null, DevelopmentCost: > 0 } &&
            GameMonth - g.ReleaseMonth < 24).ToArray();
        var references = player.Where(p => p.DevelopmentCost > 0 && GameMonth - p.OriginalReleaseMonth < 24)
            .Select(p => (double)p.DevelopmentCost / Math.Max(.1f, p.Scale)).Order().ToArray();
        double fullScaleCost = references.Length > 0 ? references[references.Length / 2] :
            rivals.Select(g => (double)g.MarketSales.DevelopmentCost).DefaultIfEmpty().Max();
        var titles = player.Select(p => (Small: BlackSwanManager.IsIndieProject(p), Large: p.Scale >= .7f, Book: p.Market))
            .Concat(rivals.Select(g => (Small: g.MarketSales.DevelopmentCost <= fullScaleCost * BlackSwanManager.IndieScale,
                Large: g.MarketSales.DevelopmentCost >= fullScaleCost * .7, Book: g.MarketSales.Account))).ToArray();
        (int Small, int Large, double Share) Quarter(int from, int until)
        {
            var observed = titles.Select(t => (t.Small, t.Large, Units: t.Book.Receipts
                .Where(r => r.Month >= from && r.Month < until).Sum(r => (long)r.Units) + t.Book.RegionalReceipts
                .Where(r => r.Month >= from && r.Month < until).Sum(r => (long)r.Units))).Where(t => t.Units > 0).ToArray();
            return (observed.Count(t => t.Small), observed.Count(t => t.Large),
                observed.Where(t => t.Small).Sum(t => t.Units) / (double)Math.Max(1L, observed.Sum(t => t.Units)));
        }
        if (GameMonth < 7) return false;
        var previous = Quarter(GameMonth - 6, GameMonth - 3);
        var latest = Quarter(GameMonth - 3, GameMonth);
        return previous.Small > 0 && previous.Large > 0 && latest.Small >= 2 && latest.Large >= 2 && latest.Share > previous.Share;
    }

    internal int CountOpenWorldRivalWorks() => OpenWorldRivalReleaseMonths().Count();

    internal IEnumerable<int> OpenWorldRivalReleaseMonths()
    {
        static bool SoldOriginal(int sales, IndustryStudioDistribution distribution) =>
            sales > (distribution is { PortMonth: >= 0 } ? distribution.GenericCopies : 0);
        bool Recent(int month) => GameMonth - month is >= 0 and < 24;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (_competitor != null)
            foreach (var studio in _competitor.Studios)
                foreach (var game in studio.Releases)
                    if (game.WorkSerial > 0 && Recent(game.ReleaseMonth) && game.MarketSales is { OpenWorld: true, Account: not null } &&
                        SoldOriginal(game.Sales, game.Distribution) && seen.Add(CompetitorAI.GetRivalWorkId(studio, game)))
                        yield return game.ReleaseMonth;
        if (HasIndustryCampaign)
            foreach (var company in Population.LegacyHistory.Values)
                foreach (var game in company.Works)
                    if (game.OpenWorld && Recent(game.Month) && SoldOriginal(game.Sales, game.Distribution) && seen.Add(game.Id))
                        yield return game.Month;
    }
}
