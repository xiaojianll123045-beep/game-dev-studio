using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

/// <summary>运营指标</summary>
public class LiveOpsMetrics
{
    public float DAU;          // 日活
    public float MAU;          // 月活
    public float ARPU;         // 每用户收入
    public float NegativeRate; // 差评率 0~1
    public float OpCost;       // 运营成本
    public int ActivePlayers;  // 活跃玩家
}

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
        Metrics = GameMetrics, DdosResolved = _ddosResolved, PendingDdosGame = _pendingDdosGame, PendingCrises = _pendingCrises
    }, SaveOptions);

    internal void RestoreState(JsonElement save, bool legacyDdosSeen)
    {
        var state = save.TryGetProperty("liveOps", out var data) ? data.Deserialize<SaveState>(SaveOptions) : null;
        GameMetrics = state?.Metrics ?? new();
        _pendingCrises = state?.PendingCrises ?? new();
        // Old builds never recorded monthly attacks. Grandfather existing release catalogues.
        _ddosResolved = state?.DdosResolved ?? (legacyDdosSeen || _devMgr.CompletedProjects.Count > 0);
        _pendingDdosGame = state?.PendingDdosGame;
        if (_ddosResolved || _pendingDdosGame == null || !GameMetrics.ContainsKey(_pendingDdosGame))
            _pendingDdosGame = null;
    }

    // Metrics in existing slots are indexed by name. When a name is ambiguous, skip the attack.
    private bool IsHosted(string name)
    {
        var titles = _devMgr.CompletedProjects.Where(p => p.Name == name && p.IsReleased).Take(2).ToList();
        return titles.Count == 1 && ServerData.OnSale(titles[0], _gm.GameMonth) && Services.ServerManager?.CanHost(titles[0]) == true;
    }

    internal void RecheckHosting()
    {
        if (_pendingDdosGame == null || IsHosted(_pendingDdosGame)) return;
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

    /// <summary>新游戏发售后初始化运营指标</summary>
    public void InitGameMetrics(GameProject proj)
    {
        var m = new LiveOpsMetrics
        {
            DAU = proj.Sales * 0.3f,
            MAU = proj.Sales * 0.6f,
            ARPU = proj.SuggestedPrice * 0.1f + 2,
            NegativeRate = Mathf.Clamp((100 - proj.FinalScore) / 200f, 0, 0.5f),
            OpCost = 5000 + proj.Scale * 10000,
            ActivePlayers = proj.Sales
        };
        GameMetrics[proj.Name] = m;
    }

    /// <summary>每月运营更新</summary>
    public void MonthlyUpdate()
    {
        RecheckHosting();
        foreach (var kv in GameMetrics.ToList())
        {
            var m = kv.Value;
            // 自然衰减
            m.DAU *= 0.97f;
            m.MAU *= 0.98f;
            m.OpCost *= 1.01f;

            // 收入
            float revenue = m.DAU * m.ARPU;
            float profit = revenue - m.OpCost;
            if (profit > 0) _res?.EarnMoney((long)profit, "liveops", kv.Key);

            // 检查运营事件
            CheckCrises(kv.Key);
        }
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
        if (!GameMetrics.TryGetValue(gameName, out var m) || _pendingCrises.ContainsKey(gameName) || gameName == _pendingDdosGame) return;
        var project = _devMgr.CompletedProjects.LastOrDefault(p => p.IsReleased && p.Name == gameName);
        foreach (var evt in CrisisPool)
        {
            bool isDdos = evt.TitleKey == DdosEvent.TitleKey;
            bool isBug = evt.TitleKey is "liveops.bug_exploit" or "liveops.streamer_crash";
            if (isBug && (project == null || project.LaunchBugEventTriggered)) continue;
            if (isDdos && (_ddosResolved || _pendingDdosGame != null || !IsHosted(gameName))) continue;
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
        bool Valid() => catalogue == GameMetrics && catalogue.ContainsKey(gameName) &&
            (isDdos ? _pendingDdosGame == gameName && IsHosted(gameName) : _pendingCrises.GetValueOrDefault(gameName) == evt.TitleKey);
        var choices = evt.Options.Select(option => new GameManager.StudioEventOption(Loc.Tr(option.LabelKey), () => {
            if (!Valid()) return false;
            if (option.MoneyCost > 0 && !_res.SpendMoney(option.MoneyCost, "liveops", gameName))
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
        string details = isDdos ? Loc.TrF(evt.DescKey, gameName) : $"{gameName}\n\n{Loc.Tr(evt.DescKey)}";
        _gm.QueueStudioEvent(EventKey(gameName), Valid, Loc.Tr(evt.TitleKey), details, Theme.Warning, choices);
    }
}
