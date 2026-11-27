using System;
using System.Linq;
using System.Text.Json;
using Godot;

/// <summary>
/// 服务器管理器 — 购买/升级/月费/需求分析
/// </summary>
public partial class ServerManager : Node
{
    private GameManager _gm;
    private ResourceManager _res;

    private GameDevManager _dev;
    private ServerTier _tier;
    private int _lastClose;
    public ServerTier CurrentTier
    {
        get => _tier;
        set => _tier = ServerData.Data.ContainsKey(value) ? value : ServerTier.None;
    }
    public bool TakeTenants { get; private set; }
    internal sealed record Receipt(int Month, int GameRevenue, int TenantRevenue, int Fee, bool Paid);
    internal Receipt LastReceipt { get; private set; }
    /// <summary>服务器总容量（并发）</summary>
    public int TotalCapacity => ServerData.Data[CurrentTier].Capacity;

    /// <summary>月费</summary>
    public int MonthlyCost => ServerData.Data[CurrentTier].MonthlyCost;

    /// <summary>可靠性</summary>
    public float Reliability => ServerData.Data[CurrentTier].Reliability;

    /// <summary>当前需求（由游戏销量+在线比决定）</summary>
    public int CurrentDemand => _dev == null ? 0 : ServerData.ComputeDemand(_dev.CompletedProjects, _gm.GameMonth);

    /// <summary>是否过载（需求>容量）</summary>
    public bool IsOverloaded => CurrentDemand > TotalCapacity && CurrentTier != ServerTier.None;

    /// <summary>是否无服务器</summary>
    public bool HasNoServer => CurrentTier == ServerTier.None;

    public override void _Ready()
    {
        _gm = GetNode<GameManager>("..");
        _res = GetNode<ResourceManager>("../ResourceManager");
        _dev = GetNode<GameDevManager>("../GameDevManager");
    }

    /// <summary>购买/升级服务器</summary>
    public bool UpgradeServer()
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem) || !CurrentTier.CanUpgrade()) return false;
        ModAPI.FireHooks(ModAPI.GameHook.BeforeServerUpgrade);
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeServerUpgrade)) return false;
        var next = CurrentTier.NextInfo();
        if (!_res.SpendMoney(next.PurchaseCost, "server"))
        {
            _gm.ShowToast(Loc.Tr("server.need_money"),
                Loc.TrF("server.need_money_msg", ServerData.GetTierName(ServerData.NextTier(CurrentTier)), next.PurchaseCost),
                new Color(0.9f, 0.3f, 0.2f));
            return false;
        }
        CurrentTier = ServerData.NextTier(CurrentTier);
        _gm.ShowToast(Loc.Tr("server.upgrade_ok"),
            Loc.TrF("server.upgrade_ok_msg", ServerData.GetTierName(CurrentTier), ServerData.Data[CurrentTier].Capacity),
            new Color(0.3f, 0.8f, 0.4f));
        ModAPI.FireHooks(ModAPI.GameHook.AfterServerUpgrade);
        return true;
    }

    public bool CanHost(GameProject game) => !HasNoServer && ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem) &&
        ServerData.IsGame(game) && game.OnlineServices;

    internal bool WouldOverload(GameProject game)
    {
        if (!CanHost(game) || !ServerData.OnSale(game, _gm.GameMonth)) return false;
        // The launch story is picked before the new title is added to CompletedProjects.
        long load = CurrentDemand;
        if (!_dev.CompletedProjects.Contains(game)) load += ServerData.TitleDemand(game, _gm.GameMonth);
        return load > TotalCapacity;
    }

    public float GetLaunchSalesBonus(GameProject game)
    {
        if (!CanHost(game) || game.IsReleased) return 0;
        int spare = Math.Max(0, TotalCapacity - CurrentDemand);
        // Sales has not been assigned yet. Scale determines the launch reservation (1k to 5k seats).
        float reservation = 1000f + 4000f * Math.Clamp(game.Scale, 0f, 1f);
        return 0.20f * Reliability * Math.Min(1f, spare / reservation);
    }

    internal bool SetOnline(GameProject game, bool enabled)
    {
        if (!_dev.CompletedProjects.Contains(game) || !ServerData.OnSale(game, _gm.GameMonth) ||
            (enabled && (HasNoServer || !ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem)))) return false;
        game.OnlineServices = enabled;
        // Very old slots kept separate objects in Projects and CompletedProjects. Match only an unambiguous release.
        if (!_dev.Projects.Contains(game))
        {
            bool Matches(GameProject p) => p.IsReleased && p.Name == game.Name && p.OriginalReleaseMonth == game.OriginalReleaseMonth &&
                p.Platform == game.Platform && p.Genre == game.Genre && p.Theme == game.Theme && p.PostRelease == game.PostRelease;
            var copies = _dev.Projects.Where(Matches).Take(2).ToList();
            if (copies.Count == 1 && _dev.CompletedProjects.Count(Matches) == 1)
            {
                copies[0].OnlineServices = enabled;
                _dev.CompletedProjects[_dev.CompletedProjects.IndexOf(game)] = copies[0];
            }
        }
        _gm.GetNodeOrNull<LiveOpsSystem>("LiveOpsSystem")?.RecheckHosting();
        return true;
    }

    public void MonthlyTick()
    {
        int close = _gm.GameMonth;
        if (close <= _lastClose) return;
        _lastClose = close;
        if (HasNoServer || !ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem)) return;
        var quote = ServerData.Quote(CurrentTier, ServerData.ComputeDemand(_dev.CompletedProjects, close - 1), TakeTenants);
        bool paid = _res.SpendMoney(quote.Fee, "server");
        LastReceipt = paid ? new(close, quote.GameRevenue, quote.TenantRevenue, quote.Fee, true) : new(close, 0, 0, 0, false);
        if (paid && quote.Revenue > 0) _res.EarnMoney(quote.Revenue, "server_hosting");
    }

    internal string SerializeState() => JsonSerializer.Serialize(new { Tier = (int)CurrentTier, TakeTenants, LastReceipt });

    internal void RestoreState(JsonElement root)
    {
        // The global save contains the calendar after closing that month. A load never replays hosting cash.
        CurrentTier = ServerTier.None;
        TakeTenants = false;
        LastReceipt = null;
        _lastClose = _gm.GameMonth;
        if (!root.TryGetProperty("server", out var block) || block.ValueKind != JsonValueKind.Object) return;
        if (block.TryGetProperty("Tier", out var tier) && tier.ValueKind == JsonValueKind.Number && tier.TryGetInt32(out var raw))
            CurrentTier = (ServerTier)raw;
        if (HasNoServer) return;
        TakeTenants = block.TryGetProperty("TakeTenants", out var rent) && rent.ValueKind == JsonValueKind.True;
        if (block.TryGetProperty("LastReceipt", out var receipt) && receipt.ValueKind == JsonValueKind.Object)
            LastReceipt = receipt.Deserialize<Receipt>();
    }

    public string GetOverloadHint() => HasNoServer ? Loc.Tr("server.no_capacity") : IsOverloaded
        ? Loc.TrF("server.overload", CurrentDemand - TotalCapacity)
        : Loc.TrF("server.capacity_ok", 100f * CurrentDemand / TotalCapacity);
}
