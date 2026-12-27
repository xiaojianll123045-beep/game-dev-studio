using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

/// <summary>运营指标</summary>
public class LiveOpsMetrics
{
    public int LastSettledMonth = -1;
    public int LastActivityMonth = -1;
    public int ObservedSales;
    public bool Paused;
    public bool RestoreHosting;
    public LiveOpsReceipt LastReceipt;
    public float DAU;          // 日活
    public float MAU;          // 月活
    public float ARPU;         // 每用户收入
    public float NegativeRate; // 差评率 0~1
    public float OpCost;       // 全规模的经常性运营成本
    public int OperatingScale = 100;
    public long PendingActionCost;
    public bool F18DdosProtected;
    public int F18DdosCooldownUntil;
    public int F18FairPlayCoverage = 100;
    public FixF18PassBook F18Passes = new();
    public int ActivePlayers;  // 活跃玩家
}

public sealed record LiveOpsReceipt(int Month, long Income, long Cost, bool Funded, long SupportCost = 0, long FairPlayCost = 0);

/// <summary>运营事件</summary>
public struct LiveOpsEvent
{
    public string TitleKey;
    public string DescKey;
    public List<LiveOpsOption> Options;
    public string Condition;      // 触发条件
    public float Probability;
}

public struct LiveOpsOption
{
    public string LabelKey;
    public string ResultKey;
    public Action<LiveOpsMetrics> Effect;
    public int TrustCost;
    public long MoneyCost;
}

/// <summary>游戏运营危机系统——发售后不是终点</summary>
public partial class LiveOpsSystem : Node
{
    private GameManager _gm;
    private ResourceManager _res;
    private GameDevManager _devMgr;
    private Random _rng => IndustryReplay.For("live-ops");
    private static ServerData.OperationsBalance Balance => ServerData.Balance;
    internal static IReadOnlyList<int> OperatingScales { get; } = Array.AsReadOnly(Balance.OperatingScales);

    internal readonly record struct OperationsQuote(float Dau, float Mau, int ScalePercent, long RecurringCost, long ActionCost, long Income,
        long SupportCost = 0, long FairPlayCost = 0, double Availability = 1)
    {
        public long Cost => RecurringCost + ActionCost;
    }

    private static readonly LiveOpsEvent DdosEvent = new()
    {
        TitleKey = "liveops.server_ddos", DescKey = "liveops.server_ddos_desc", Probability = FixF18Rules.Rules.DdosProbability, Condition = "ddos",
        Options = new List<LiveOpsOption>
        {
            new LiveOpsOption { LabelKey = "liveops.buy_protection", ResultKey = "liveops.buy_protection_result",
                Effect = (metrics) => { metrics.F18DdosProtected = true; }, MoneyCost = FixF18Rules.Rules.DdosSetupCost },
            new LiveOpsOption { LabelKey = "liveops.ignore_ddos", ResultKey = "liveops.ignore_ddos_result",
                Effect = (metrics) => { metrics.NegativeRate = Math.Min(1, metrics.NegativeRate + FixF18Rules.Rules.DdosUnmitigatedLoss);
                    metrics.DAU *= 1 - FixF18Rules.Rules.DdosUnmitigatedLoss;
                    metrics.MAU *= 1 - FixF18Rules.Rules.DdosUnmitigatedLoss; } },
        }
    };

    private sealed class SaveState
    {
        public int Version { get; set; }
        public Dictionary<string, LiveOpsMetrics> Metrics { get; set; }
        public string PendingDdosGame { get; set; }
        public Dictionary<string, string> PendingCrises { get; set; }
    }

    private static readonly JsonSerializerOptions SaveOptions = new() { IncludeFields = true };
    private Dictionary<string, string> _pendingCrises = new();
    private static string EventKey(string gameName) => $"liveops:{gameName}";

    internal string SerializeState() => JsonSerializer.Serialize(new SaveState
    {
        Version = 3, Metrics = GameMetrics, PendingCrises = _pendingCrises
    }, SaveOptions);

    private static SaveState ReadSave(JsonElement root) => root.TryGetProperty("liveOps", out var data) && data.ValueKind == JsonValueKind.Object
        ? data.Deserialize<SaveState>(SaveOptions) : null;

    internal static void ValidateSave(JsonElement root) => ReadSave(root);

    internal void RestoreState(JsonElement save, bool legacyDdosSeen)
    {
        var state = ReadSave(save);
        GameMetrics = new();
        _pendingCrises = new();
        var titles = Catalogue();
        var community = _gm.GetNodeOrNull<CommunitySystemEx>("CommunitySystemEx");
        community?.ResetManagedSeasons();
        // Old saves keyed metrics by display name. The most recent release overwrote earlier editions.
        bool legacy = state?.Version is null or 0;
        var legacyOwners = legacy ? titles.Values.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.Last()) : null;
        foreach (var (key, game) in titles)
        {
            string savedKey = legacy ? game.Name : key;
            var metrics = state?.Metrics?.GetValueOrDefault(savedKey);
            if (metrics == null || (legacy && legacyOwners[game.Name] != game))
            {
                MetricsFor(key, game).LastSettledMonth = _gm.GameMonth;
                continue;
            }
            if (legacy) metrics.ObservedSales = game.Sales;
            metrics.LastSettledMonth = Math.Max(_gm.GameMonth, metrics.LastSettledMonth);
            if (state.Version < 3)
            {
                // Older pauses cleared the sole online flag. Restore evidence from an explicit resume marker or the online work axis.
                if (metrics.RestoreHosting || game.ModuleProgressOnline > 0 && game.Blueprint?.Has(DesignBlueprint.OnlineCoop) == true)
                {
                    game.F18HostingPaused = !game.OnlineServices;
                    game.OnlineServices = true;
                }
                float basic = InitialMetrics(game).OpCost;
                if (metrics.OpCost >= basic + Balance.DdosProtectionOperatingCost)
                {
                    metrics.F18DdosProtected = true;
                    metrics.OpCost -= Balance.DdosProtectionOperatingCost;
                }
            }
            metrics.F18Passes ??= new();
            if (state.Version < 3 && metrics.RestoreHosting) game.F18HostingPaused = true;
            foreach (var kind in Enum.GetValues<FixF18PassKind>())
                if (metrics.F18Passes.Get(kind)?.Season is { } season) community?.RegisterSeason(season);
            GameMetrics[key] = metrics;
            if (metrics.Paused) continue;
            if (state.PendingCrises?.GetValueOrDefault(savedKey) is string crisis) _pendingCrises[key] = crisis;
            if (state.PendingDdosGame == savedKey) _pendingCrises[key] = DdosEvent.TitleKey;
        }
    }

    // CompletedProjects is persisted in release order. Escape the prefix so a player-entered name
    // cannot collide with another edition's key. The first copy retains its plain name where possible.
    private Dictionary<string, GameProject> Catalogue()
    {
        var result = new Dictionary<string, GameProject>();
        var counts = new Dictionary<string, int>();
        foreach (var game in _devMgr.CompletedProjects)
        {
            if (!ServerData.IsGame(game) || !game.IsReleased || string.IsNullOrEmpty(game.Name)) continue;
            int index = counts.GetValueOrDefault(game.Name);
            counts[game.Name] = index + 1;
            string key = index > 0 ? $"#{index}:{game.Name}" : game.Name.StartsWith('#') ? "#" + game.Name : game.Name;
            result.Add(key, game);
        }
        return result;
    }

    private bool Hosted(GameProject game) => Services.ServerManager?.CanHost(game) == true;
    internal bool IsFreeForOperations(GameProject game) => IsFreeForOperations(game, _gm.GameMonth);

    private static bool IsFreeForOperations(GameProject game, int month) =>
        GameReleasePricing.PlanAt(game, game.Market, month).Model == PriceModel.Free;

    private bool RequiresOps(GameProject game, int? month = null) =>
        Hosted(game) || !game.OnlineServices && IsFreeForOperations(game, month ?? _gm.GameMonth);
    private bool OnSale(GameProject game) => ServerData.OnSale(game, _gm.GameMonth) && !_gm.IndustryServiceLifeGameEnded(game.DesktopId);
    private bool ServiceLifeActive(GameProject game) => game != null && (OnSale(game) || _gm.HasContinuingHosting(game.DesktopId));

    internal void RecheckHosting(IReadOnlySet<GameProject> newlyHosted = null)
    {
        var titles = Catalogue();
        // Explicitly enabling hosting starts operations even for a previously offline free game.
        foreach (var (key, title) in titles)
            if (GameMetrics.GetValueOrDefault(key) is { Paused: true } m &&
                (m.RestoreHosting || newlyHosted?.Contains(title) == true) && ServiceLifeActive(title) && Hosted(title))
            {
                m.Paused = false;
                m.RestoreHosting = false;
            }
        foreach (var (key, crisis) in _pendingCrises.ToArray())
        {
            var game = titles.GetValueOrDefault(key);
            var definition = CrisisPool.FirstOrDefault(evt => evt.TitleKey == crisis);
            if (!ServiceLifeActive(game) || definition.TitleKey == null || !CrisisApplies(definition, game, fresh: false)) ClearPending(key);
        }
    }

    internal void RestorePendingChoice()
    {
        RecheckHosting();
        foreach (var pair in _pendingCrises.ToArray())
        {
            var crisis = CrisisPool.FirstOrDefault(evt => evt.TitleKey == pair.Value);
            if (crisis.TitleKey != null && GameMetrics.ContainsKey(pair.Key)) QueueCrisis(pair.Key, crisis);
            else _pendingCrises.Remove(pair.Key);
        }
    }

    public Dictionary<string, LiveOpsMetrics> GameMetrics { get; private set; } = new();
    public List<LiveOpsEvent> ActiveCrises { get; private set; } = new();

    public override void _Ready()
    {
        _gm = GetNode<GameManager>("..");
        _res = _gm.GetNode<ResourceManager>("ResourceManager");
        _devMgr = _gm.GetNode<GameDevManager>("GameDevManager");
    }

    private LiveOpsMetrics MetricsFor(string key, GameProject game)
    {
        if (GameMetrics.TryGetValue(key, out var metrics)) return metrics;
        return GameMetrics[key] = InitialMetrics(game);
    }

    private static LiveOpsMetrics InitialMetrics(GameProject game)
    {
        // A slot without liveOps starts from its current installed base, with no catch-up bill.
        int age = Math.Max(0, game.MonthsOnMarket - 1);
        return new LiveOpsMetrics
        {
            LastSettledMonth = game.OriginalReleaseMonth,
            ObservedSales = game.Sales,
            DAU = game.Sales * .3f * MathF.Pow(.97f, age),
            MAU = game.Sales * .6f * MathF.Pow(.98f, age),
            ARPU = game.PriceModel == PriceModel.Free ? Balance.OperatingDefaultArpu : 0,
            NegativeRate = Mathf.Clamp((100 - game.FinalScore) / 200f, 0, .5f),
            OpCost = FixF18Rules.BaseOperatingCost(game.Scale),
            ActivePlayers = game.Sales
        };
    }

    public void InitGameMetrics(GameProject proj)
    {
        foreach (var (key, game) in Catalogue())
            if (game == proj) { MetricsFor(key, game); return; }
    }

    private static (float Dau, float Mau) ProjectActivity(GameProject game, LiveOpsMetrics m, bool newSales)
    {
        int newPlayers = newSales ? Math.Max(0, game.Sales - m.ObservedSales) : 0;
        return FixF18Rules.ProjectActivity(m.DAU, m.MAU, newPlayers);
    }

    private static float FreeArpu(GameProject game, LiveOpsMetrics metrics) =>
        game.PriceModel == PriceModel.Free || metrics.ARPU > 0 ? metrics.ARPU : Balance.OperatingDefaultArpu;

    private OperationsQuote Forecast(GameProject game, LiveOpsMetrics m, int? scalePercent = null, int? settlementMonth = null, bool retail = true)
    {
        var (dau, mau) = ProjectActivity(game, m, retail);
        int scale = scalePercent ?? m.OperatingScale;
        float share = scale / 100f;
        int month = settlementMonth ?? _gm.GameMonth + 1;
        var plan = GameReleasePricing.PlanAt(game, game.Market, month);
        var server = Services.ServerManager;
        double availability = 1;
        if (game.OnlineServices)
        {
            bool closing = settlementMonth.HasValue;
            int served = (closing ? server?.ClosedConnections(game) : server?.ForecastConnections(game)) ?? 0;
            availability = FixF18Rules.LimitActivity(server?.HostingAvailability(game, closing) ?? 0, served, mau);
        }
        float servedDau = (float)(dau * share * availability), servedMau = (float)(mau * share * availability);
        int regions = _gm.F18GameRegions(game).Length;
        long support = FixF18Rules.SupportBudget(servedMau, regions);
        long fairPlay = FixF18Rules.Competitive(game) ? FixF18Rules.FairPlayBudget(servedMau, m.F18FairPlayCoverage) : 0;
        long protection = m.F18DdosProtected && availability > 0 ? Balance.DdosProtectionOperatingCost : 0;
        long income = plan.Model == PriceModel.Free ? FixF18Rules.AdvertisingIncome(servedDau, FreeArpu(game, m), plan.MonetizationIntensity) : 0;
        return new(servedDau, servedMau, scale, (long)(m.OpCost * (scale / 100d)) + support + fairPlay + protection,
            m.PendingActionCost, income, support, fairPlay, availability);
    }

    private string OperatingKey(GameProject game)
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.LiveOpsSystem) || !ServiceLifeActive(game)) return null;
        foreach (var (key, title) in Catalogue())
        {
            if (title != game) continue;
            if (RequiresOps(game, _gm.GameMonth + 1) || GameMetrics.GetValueOrDefault(key) is { RestoreHosting: true } &&
                Services.ServerManager?.CanSetOnline(game, true) == true) return key;
            break;
        }
        return null;
    }

    internal OperationsQuote? GetOperationsQuote(GameProject game, int? scalePercent = null)
    {
        if ((scalePercent.HasValue && !OperatingScales.Contains(scalePercent.Value)) || OperatingKey(game) is not string key) return null;
        return Forecast(game, GameMetrics.GetValueOrDefault(key) ?? InitialMetrics(game), scalePercent, retail: OnSale(game));
    }

    internal bool SetOperatingScale(GameProject game, int scalePercent)
    {
        if (!OperatingScales.Contains(scalePercent) || OperatingKey(game) is not string key) return false;
        MetricsFor(key, game).OperatingScale = scalePercent;
        return true;
    }

    private bool CanFund(OperationsQuote quote)
    {
        if (OpeningAmount.TryRead(_res.ExactCash, out var cash, true))
            return cash.Plus(OpeningAmount.FromFloat(quote.Income)).CompareTo(OpeningAmount.FromFloat(quote.Cost)) >= 0;
        float available = _res.Money + quote.Income;
        return float.IsFinite(available) && available >= quote.Cost && (quote.Cost == 0 || available - quote.Cost < available);
    }

    public void MonthlyUpdate()
    {
        RecheckHosting();
        int month = _gm.GameMonth;
        foreach (var (key, game) in Catalogue())
        {
            var m = MetricsFor(key, game);
            if (m.LastSettledMonth >= month) continue;
            m.LastSettledMonth = month;
            if (_gm.IndustryServiceLifeGameEnded(game.DesktopId))
            {
                CloseF18Passes(game, m, false, 0, cancel: true);
                continue;
            }
            // Store sales run first. Include the service period that ended with the final sale.
            bool finalPeriod = game.MonthsOnMarket == game.SalesLifetimeMonths && game.Market?.LastMonth == month;
            bool retail = OnSale(game) || finalPeriod;
            if (!retail && !ServiceLifeActive(game))
            {
                if (_pendingCrises.ContainsKey(key)) ClearPending(key);
                CloseF18Passes(game, m, false, 0);
                continue;
            }
            var quote = Forecast(game, m, settlementMonth: month, retail: retail);
            (m.DAU, m.MAU) = ProjectActivity(game, m, retail);
            if (game.OnlineServices)
            {
                double loss = FixF18Rules.RetentionLoss(m.Paused ? 0 : quote.Availability, FixF18Rules.Competitive(game), m.F18FairPlayCoverage);
                m.DAU *= (float)(1 - loss);
                m.MAU *= (float)(1 - loss);
                if (FixF18Rules.Competitive(game)) m.NegativeRate = Math.Clamp(m.NegativeRate + (float)(loss - .025), 0, 1);
            }
            m.ObservedSales = game.Sales;
            m.ActivePlayers = m.Paused ? 0 : (int)quote.Mau;
            if (m.Paused)
            {
                CloseF18Passes(game, m, false, 0);
                continue;
            }
            bool operating = RequiresOps(game) && quote.Availability > 0;
            if (operating || quote.ActionCost > 0)
            {
                if (!operating) quote = quote with { RecurringCost = 0 };
                long cost = quote.Cost;
                // Income from this period can fund it. An unfunded period delivers no service or cash.
                if (!CanFund(quote))
                {
                    m.LastReceipt = new(month, 0, 0, false);
                    m.ActivePlayers = 0;
                    CloseF18Passes(game, m, false, 0);
                    Pause(key, game, m);
                    _gm.ShowToast(GameTitles.DisplayName(game), Loc.UiText("运营资金不足，游戏已停运。", "Insufficient operating funds. Operations paused."), Theme.Warning);
                    continue;
                }
                if (quote.Income > 0) _res.EarnMoney(quote.Income, "liveops", game.Name);
                if (cost > 0) _res.SpendMoney(cost, "liveops", game.Name);
                m.PendingActionCost = 0;
                m.LastReceipt = new(month, quote.Income, cost, true, quote.SupportCost, quote.FairPlayCost);
            }
            CloseF18Passes(game, m, operating && quote.Availability > 0, quote.Mau);
            m.LastActivityMonth = month;
            if (ServiceLifeActive(game) && operating) RollCrises(key, game, m, quote.Dau);
        }
    }

    private void Pause(string key, GameProject game, LiveOpsMetrics m)
    {
        m.Paused = true;
        if (ServerData.HostingRequested(game))
            m.RestoreHosting = Services.ServerManager?.SetOnline(game, false) == true;
        ClearPending(key);
    }

    private void ClearPending(string key)
    {
        _pendingCrises.Remove(key);
        _gm.RemoveStudioEvent(EventKey(key));
    }

    private static readonly List<LiveOpsEvent> CrisisPool = new()
        {
            DdosEvent,
            new LiveOpsEvent
            {
                TitleKey = "liveops.bug_exploit", DescKey = "liveops.bug_exploit_desc", Probability = 0.2f, Condition = "dau>5000",
                Options = new List<LiveOpsOption>
                {
                    new LiveOpsOption { LabelKey = "liveops.emergency_patch", ResultKey = "liveops.emergency_patch_result",
                        Effect = (metrics) => { metrics.NegativeRate -= 0.05f; metrics.PendingActionCost += Balance.EmergencyPatchActionCost; }, MoneyCost = 20000 },
                    new LiveOpsOption { LabelKey = "liveops.rollback", ResultKey = "liveops.rollback_result",
                        Effect = (metrics) => { metrics.NegativeRate += 0.2f; metrics.DAU *= 0.7f; } },
                }
            },
            new LiveOpsEvent
            {
                TitleKey = "liveops.streamer_crash", DescKey = "liveops.streamer_crash_desc", Probability = 0.1f, Condition = "dau>2000",
                Options = new List<LiveOpsOption>
                {
                    new LiveOpsOption { LabelKey = "liveops.streamer_outreach", ResultKey = "liveops.streamer_outreach_result",
                        Effect = (metrics) => { metrics.DAU *= 1.15f; metrics.NegativeRate -= 0.03f; }, MoneyCost = 15000 },
                    new LiveOpsOption { LabelKey = "liveops.silent_fix", ResultKey = "liveops.silent_fix_result",
                        Effect = (metrics) => { metrics.NegativeRate += 0.05f; metrics.DAU *= 0.95f; } },
                }
            },
            new LiveOpsEvent
            {
                TitleKey = "liveops.competitor_launch", DescKey = "liveops.competitor_launch_desc", Probability = 0.12f, Condition = "dau>5000",
                Options = new List<LiveOpsOption>
                {
                    new LiveOpsOption { LabelKey = "liveops.free_update", ResultKey = "liveops.free_update_result",
                        Effect = (metrics) => { metrics.DAU *= 1.1f; metrics.PendingActionCost += Balance.FreeUpdateActionCost; }, MoneyCost = 50000, TrustCost = 5 },
                    new LiveOpsOption { LabelKey = "liveops.price_drop", ResultKey = "liveops.price_drop_result",
                        Effect = (metrics) => { metrics.DAU *= 1.2f; metrics.ARPU *= 0.7f; } },
                    new LiveOpsOption { LabelKey = "liveops.ignore_comp", ResultKey = "liveops.ignore_comp_result",
                        Effect = (metrics) => { metrics.DAU *= 0.85f; } },
                }
            },
        };

    private void CheckCrises(string gameName)
    {
        var game = Catalogue().GetValueOrDefault(gameName);
        if (ServiceLifeActive(game) && GameMetrics.TryGetValue(gameName, out var m)) RollCrises(gameName, game, m, Forecast(game, m).Dau);
    }

    private void RollCrises(string gameName, GameProject project, LiveOpsMetrics m, float activeDau)
    {
        if (m.Paused || _pendingCrises.ContainsKey(gameName) || !ServiceLifeActive(project)) return;
        foreach (var evt in CrisisPool)
        {
            bool isDdos = evt.TitleKey == DdosEvent.TitleKey;
            if (!CrisisApplies(evt, project) || !isDdos && SeenIncident(evt, project) ||
                isDdos && (_gm.GameMonth < m.F18DdosCooldownUntil || activeDau < FixF18Rules.Rules.DdosDailyPlayers) ||
                evt.Condition == "dau>5000" && activeDau < 5000 || evt.Condition == "dau>2000" && activeDau < 2000) continue;
            double chance = isDdos ? FixF18Rules.DdosProbability(evt.Probability, m.F18DdosProtected) : evt.Probability;
            if (_rng.NextDouble() > chance) continue;
            _pendingCrises[gameName] = evt.TitleKey;
            if (!isDdos) _gm.GetNodeOrNull<StoryEvents>("StoryEvents")?.TryMarkCampaignEvent(IncidentKey(evt, project));
            QueueCrisis(gameName, evt);
            break;
        }
    }

    private static string IncidentKey(LiveOpsEvent evt, GameProject game) => $"liveops-incident/{game.DesktopId}/{evt.TitleKey}";
    private bool SeenIncident(LiveOpsEvent evt, GameProject game) =>
        _gm.GetNodeOrNull<StoryEvents>("StoryEvents")?.HasCampaignEvent(IncidentKey(evt, game)) == true;

    private bool CrisisApplies(LiveOpsEvent evt, GameProject game, bool fresh = true)
    {
        if (game == null || !GameManager.StoryEventPaidAudience(game) || _gm.GameMonth <= game.OriginalReleaseMonth) return false;
        return evt.TitleKey switch
        {
            "liveops.bug_exploit" => Hosted(game) && _gm.ClosedNetworkAvailable && (!fresh || game.BugCount > 0),
            "liveops.streamer_crash" => _gm.StoryEventVideoReady && (!fresh || game.BugCount > 0),
            "liveops.competitor_launch" => Hosted(game) && _gm.ClosedNetworkAvailable &&
                (!fresh || _gm.HasRecentStoryCompetitor(game)),
            _ => evt.TitleKey == DdosEvent.TitleKey && Hosted(game) && _gm.ClosedNetworkAvailable
        };
    }

    private void QueueCrisis(string gameName, LiveOpsEvent evt)
    {
        bool isDdos = evt.TitleKey == DdosEvent.TitleKey;
        var catalogue = GameMetrics;
        var game = Catalogue().GetValueOrDefault(gameName);
        if (!ServiceLifeActive(game) || !CrisisApplies(evt, game, fresh: false))
        { _pendingCrises.Remove(gameName); return; }
        bool Valid() => catalogue == GameMetrics && catalogue.GetValueOrDefault(gameName) is { Paused: false } && ServiceLifeActive(game) &&
            _pendingCrises.GetValueOrDefault(gameName) == evt.TitleKey && CrisisApplies(evt, game, fresh: false);
        var choices = evt.Options.Where(option => !isDdos || option.MoneyCost == 0 || !catalogue[gameName].F18DdosProtected)
            .Select(option => new GameManager.StudioEventOption(Loc.Tr(option.LabelKey), () => {
            if (!Valid()) return false;
            if (option.MoneyCost > 0 && !_res.SpendMoney(option.MoneyCost, "liveops", game.Name))
            {
                _gm.ShowToast("📊", Loc.Tr("ui.insufficient_funds"), Colors.OrangeRed);
                return false;
            }
            _pendingCrises.Remove(gameName);
            var metrics = catalogue[gameName];
            if (isDdos) metrics.F18DdosCooldownUntil = _gm.GameMonth + FixF18Rules.Rules.DdosCooldownMonths;
            if (IsFreeForOperations(game)) metrics.ARPU = FreeArpu(game, metrics);
            option.Effect?.Invoke(metrics);
            _devMgr.PlayerTrust = Mathf.Max(0, _devMgr.PlayerTrust - option.TrustCost);
            _gm.ShowToast("📊", Loc.Tr(option.ResultKey), new Color(0.4f, 0.7f, 0.4f));
            return true;
        })).ToArray();
        string details = isDdos ? Loc.TrF(evt.DescKey, game.Name) : $"{game.Name}\n\n{Loc.Tr(evt.DescKey)}";
        _gm.QueueStudioEvent(EventKey(gameName), Valid, Loc.Tr(evt.TitleKey), details, Theme.Warning, choices);
    }
}
