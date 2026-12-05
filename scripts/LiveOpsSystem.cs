using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

/// <summary>运营指标</summary>
public class LiveOpsMetrics
{
    public int LastSettledMonth = -1;
    public int ObservedSales;
    public bool Paused;
    public bool RestoreHosting;
    public LiveOpsReceipt LastReceipt;
    public float DAU;          // 日活
    public float MAU;          // 月活
    public float ARPU;         // 每用户收入
    public float NegativeRate; // 差评率 0~1
    public float OpCost;       // 运营成本
    public int ActivePlayers;  // 活跃玩家
}

public sealed record LiveOpsReceipt(int Month, long Income, long Cost, bool Funded);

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
    private Random _rng = new();

    private static readonly LiveOpsEvent DdosEvent = new()
    {
        TitleKey = "liveops.server_ddos", DescKey = "liveops.server_ddos_desc", Probability = 0.15f, Condition = "dau>10000",
        Options = new List<LiveOpsOption>
        {
            new LiveOpsOption { LabelKey = "liveops.buy_protection", ResultKey = "liveops.buy_protection_result",
                Effect = (metrics) => { metrics.OpCost += 5000; }, MoneyCost = 30000 },
            new LiveOpsOption { LabelKey = "liveops.ignore_ddos", ResultKey = "liveops.ignore_ddos_result",
                Effect = (metrics) => { metrics.NegativeRate += 0.1f; metrics.DAU *= 0.9f; } },
        }
    };

    private sealed class SaveState
    {
        public int Version { get; set; }
        public Dictionary<string, LiveOpsMetrics> Metrics { get; set; }
        public bool DdosResolved { get; set; }
        public string PendingDdosGame { get; set; }
        public Dictionary<string, string> PendingCrises { get; set; }
    }

    private static readonly JsonSerializerOptions SaveOptions = new() { IncludeFields = true };
    private bool _ddosResolved;
    private string _pendingDdosGame;
    private Dictionary<string, string> _pendingCrises = new();
    private static string EventKey(string gameName) => $"liveops:{gameName}";

    internal string SerializeState() => JsonSerializer.Serialize(new SaveState
    {
        Version = 1, Metrics = GameMetrics, DdosResolved = _ddosResolved, PendingDdosGame = _pendingDdosGame, PendingCrises = _pendingCrises
    }, SaveOptions);

    internal void RestoreState(JsonElement save, bool legacyDdosSeen)
    {
        var state = save.TryGetProperty("liveOps", out var data) && data.ValueKind == JsonValueKind.Object
            ? data.Deserialize<SaveState>(SaveOptions) : null;
        GameMetrics = new();
        _pendingCrises = new();
        _pendingDdosGame = null;
        _ddosResolved = state?.DdosResolved ?? (legacyDdosSeen || _devMgr.CompletedProjects.Count > 0);
        var titles = Catalogue();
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
            if (game.PriceModel != PriceModel.Free) metrics.ARPU = 0;
            if (legacy) metrics.ObservedSales = game.Sales;
            metrics.LastSettledMonth = Math.Max(_gm.GameMonth, metrics.LastSettledMonth);
            GameMetrics[key] = metrics;
            if (metrics.Paused) continue;
            if (state.PendingCrises?.GetValueOrDefault(savedKey) is string crisis) _pendingCrises[key] = crisis;
            if (!_ddosResolved && state.PendingDdosGame == savedKey) _pendingDdosGame = key;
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
    private bool RequiresOps(GameProject game) => game.PriceModel == PriceModel.Free || Hosted(game);
    private bool OnSale(GameProject game) => ServerData.OnSale(game, _gm.GameMonth);

    internal void RecheckHosting()
    {
        var titles = Catalogue();
        // Turning hosting back on in the Servers panel also restarts this title's operations.
        foreach (var (key, title) in titles)
            if (GameMetrics.GetValueOrDefault(key) is { Paused: true, RestoreHosting: true } m && OnSale(title) && Hosted(title))
            {
                m.Paused = false;
                m.RestoreHosting = false;
            }
        if (_pendingDdosGame == null) return;
        var game = titles.GetValueOrDefault(_pendingDdosGame);
        if (OnSale(game) && Hosted(game) && GameMetrics.GetValueOrDefault(_pendingDdosGame) is { Paused: false }) return;
        _gm.RemoveStudioEvent(EventKey(_pendingDdosGame));
        _pendingDdosGame = null;
    }

    internal void RestorePendingChoice()
    {
        RecheckHosting();
        if (_pendingDdosGame != null) QueueCrisis(_pendingDdosGame, DdosEvent);
        foreach (var pair in _pendingCrises.ToArray())
        {
            var crisis = CrisisPool.FirstOrDefault(evt => evt.TitleKey == pair.Value && evt.TitleKey != DdosEvent.TitleKey);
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
        if (GameMetrics.TryGetValue(key, out var m)) return m;
        // A slot without liveOps starts from its current installed base, with no catch-up bill.
        int age = Math.Max(0, game.MonthsOnMarket - 1);
        GameMetrics[key] = m = new LiveOpsMetrics
        {
            LastSettledMonth = game.OriginalReleaseMonth,
            ObservedSales = game.Sales,
            DAU = game.Sales * .3f * MathF.Pow(.97f, age),
            MAU = game.Sales * .6f * MathF.Pow(.98f, age),
            ARPU = game.PriceModel == PriceModel.Free ? 2 : 0,
            NegativeRate = Mathf.Clamp((100 - game.FinalScore) / 200f, 0, .5f),
            OpCost = 5000 + game.Scale * 10000,
            ActivePlayers = game.Sales
        };
        return m;
    }

    public void InitGameMetrics(GameProject proj)
    {
        foreach (var (key, game) in Catalogue())
            if (game == proj) { MetricsFor(key, game); return; }
    }

    private static (float Dau, float Mau, float Cost, long Income) Forecast(GameProject game, LiveOpsMetrics m)
    {
        int newPlayers = Math.Max(0, game.Sales - m.ObservedSales);
        float dau = m.DAU * .97f + newPlayers * .3f;
        float mau = m.MAU * .98f + newPlayers * .6f;
        return (dau, mau, m.OpCost * 1.01f, game.PriceModel == PriceModel.Free ? (long)(dau * m.ARPU) : 0);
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
            // Store sales run first. Include the service period that ended with the final sale.
            bool finalPeriod = game.MonthsOnMarket == game.SalesLifetimeMonths && game.Market?.LastMonth == month;
            if (!OnSale(game))
            {
                if (_pendingCrises.ContainsKey(key)) ClearPending(key);
                if (!finalPeriod) continue;
            }
            var quote = Forecast(game, m);
            m.ObservedSales = game.Sales;
            m.DAU = quote.Dau;
            m.MAU = quote.Mau;
            m.ActivePlayers = (int)m.MAU;
            if (m.Paused) continue;
            if (RequiresOps(game))
            {
                long cost = (long)quote.Cost;
                // Income from this period can fund it. An unfunded period delivers no service or cash.
                if (_res.Money + quote.Income < cost)
                {
                    m.LastReceipt = new(month, 0, 0, false);
                    Pause(key, game, m);
                    _gm.ShowToast(GameTitles.DisplayName(game), Loc.UiText("运营资金不足，游戏已停运。", "Insufficient operating funds. Operations paused."), Theme.Warning);
                    continue;
                }
                if (quote.Income > 0) _res.EarnMoney(quote.Income, "liveops", game.Name);
                if (cost > 0) _res.SpendMoney(cost, "liveops", game.Name);
                m.OpCost = quote.Cost;
                m.LastReceipt = new(month, quote.Income, cost, true);
            }
            if (OnSale(game)) RollCrises(key, game, m);
        }
    }

    private void Pause(string key, GameProject game, LiveOpsMetrics m)
    {
        m.Paused = true;
        if (game.OnlineServices && OnSale(game))
            m.RestoreHosting = Services.ServerManager.SetOnline(game, false);
        ClearPending(key);
    }

    private void ClearPending(string key)
    {
        _pendingCrises.Remove(key);
        if (_pendingDdosGame == key) _pendingDdosGame = null;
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
                        Effect = (metrics) => { metrics.NegativeRate -= 0.05f; metrics.OpCost += 10000; }, MoneyCost = 20000 },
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
                        Effect = (metrics) => { metrics.DAU *= 1.1f; metrics.OpCost += 20000; }, MoneyCost = 50000, TrustCost = 5 },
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
        if (OnSale(game) && GameMetrics.TryGetValue(gameName, out var m)) RollCrises(gameName, game, m);
    }

    private void RollCrises(string gameName, GameProject project, LiveOpsMetrics m)
    {
        if (m.Paused || _pendingCrises.ContainsKey(gameName) || gameName == _pendingDdosGame) return;
        foreach (var evt in CrisisPool)
        {
            bool isDdos = evt.TitleKey == DdosEvent.TitleKey;
            bool isBug = evt.TitleKey is "liveops.bug_exploit" or "liveops.streamer_crash";
            if (isBug && (project == null || project.LaunchBugEventTriggered)) continue;
            if (isDdos && (_ddosResolved || _pendingDdosGame != null || !Hosted(project))) continue;
            if (_rng.NextDouble() > evt.Probability) continue;
            if (evt.Condition == "dau>10000" && m.DAU < 10000) continue;
            if (evt.Condition == "dau>5000" && m.DAU < 5000) continue;
            if (evt.Condition == "dau>2000" && m.DAU < 2000) continue;

            if (isDdos) _pendingDdosGame = gameName;
            else _pendingCrises[gameName] = evt.TitleKey;
            if (isBug) project.LaunchBugEventTriggered = true;
            QueueCrisis(gameName, evt);
            break; // 每月只触发一个
        }
    }

    private void QueueCrisis(string gameName, LiveOpsEvent evt)
    {
        bool isDdos = evt.TitleKey == DdosEvent.TitleKey;
        var catalogue = GameMetrics;
        var game = Catalogue().GetValueOrDefault(gameName);
        if (!OnSale(game)) { _pendingCrises.Remove(gameName); return; }
        bool Valid() => catalogue == GameMetrics && catalogue.GetValueOrDefault(gameName) is { Paused: false } && OnSale(game) &&
            (isDdos ? _pendingDdosGame == gameName && Hosted(game) : _pendingCrises.GetValueOrDefault(gameName) == evt.TitleKey);
        var choices = evt.Options.Select(option => new GameManager.StudioEventOption(Loc.Tr(option.LabelKey), () => {
            if (!Valid()) return false;
            if (option.MoneyCost > 0 && !_res.SpendMoney(option.MoneyCost, "liveops", game.Name))
            {
                _gm.ShowToast("📊", Loc.Tr("ui.insufficient_funds"), Colors.OrangeRed);
                return false;
            }
            if (isDdos) { _ddosResolved = true; _pendingDdosGame = null; }
            else _pendingCrises.Remove(gameName);
            option.Effect?.Invoke(catalogue[gameName]);
            _devMgr.PlayerTrust = Mathf.Max(0, _devMgr.PlayerTrust - option.TrustCost);
            _gm.ShowToast("📊", Loc.Tr(option.ResultKey), new Color(0.4f, 0.7f, 0.4f));
            return true;
        })).ToArray();
        string details = isDdos ? Loc.TrF(evt.DescKey, game.Name) : $"{game.Name}\n\n{Loc.Tr(evt.DescKey)}";
        _gm.QueueStudioEvent(EventKey(gameName), Valid, Loc.Tr(evt.TitleKey), details, Theme.Warning, choices);
    }
}
