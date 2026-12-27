using System;
using System.Collections.Generic;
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
    private int _acquiredMonth;
    public ServerTier CurrentTier
    {
        get => _tier;
        set
        {
            var tier = ServerData.Data.ContainsKey(value) ? value : ServerTier.None;
            if (_tier == tier) return;
            _tier = tier;
            _acquiredMonth = _gm?.GameMonth ?? 0;
        }
    }
    public bool TakeTenants { get; private set; }
    internal sealed record Receipt(int Month, int GameRevenue, int TenantRevenue, long Fee, bool Paid,
        int? BaseFee = null, int? UsageFee = null, int Served = 0, int TenantServed = 0);
    internal readonly record struct TierReductionQuote(ServerTier CurrentTier, ServerTier TargetTier, int Capacity, int Recovery);
    internal readonly record struct OnlineBatchResult(int Changed, int Unchanged, int Ineligible);
    internal Receipt LastReceipt { get; private set; }
    /// <summary>服务器总容量（并发）</summary>
    public int TotalCapacity => CapacityForTier(CurrentTier);

    /// <summary>月费</summary>
    public int MonthlyCost => ForecastHosting().Fee;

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
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem) || !CanUpgradeHosting) return false;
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

    internal TierReductionQuote? QuoteTierReduction(ServerTier target)
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem) || HasNoServer ||
            (target != ServerTier.None && target != ServerData.PreviousTier(CurrentTier))) return null;
        return new(CurrentTier, target, CapacityForTier(target),
            ServerData.RecoveryValue(CurrentTier, target, _gm.GameMonth - _acquiredMonth));
    }

    internal bool DowngradeServer() => CurrentTier > ServerTier.Basic && ReduceTier(ServerData.PreviousTier(CurrentTier));

    internal bool RetireServer() => ReduceTier(ServerTier.None);

    private bool ReduceTier(ServerTier target)
    {
        if (QuoteTierReduction(target) is not { } quote) return false;
        if (target == ServerTier.None) _gm.ObserveServiceLifeReleases();
        _tier = target;
        if (HasNoServer) TakeTenants = false;
        _res.EarnMoney(quote.Recovery, "corporate_recovery", null, "cashbook.tx.server");
        _gm.GetNodeOrNull<LiveOpsSystem>("LiveOpsSystem")?.RecheckHosting();
        return true;
    }

    public bool CanHost(GameProject game) => FundedCapacity > 0 && ServerData.HostingRequested(game) &&
        !_gm.IndustryServiceLifeGameEnded(game.DesktopId);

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

    internal bool CanSetOnline(GameProject game, bool enabled) => _dev.CompletedProjects.Contains(game) && CanChangeHosting(game, enabled);

    private bool CanChangeHosting(GameProject game, bool enabled)
    {
        if (!ServerData.IsGame(game) || !game.IsReleased || game.OriginalReleaseMonth > _gm.GameMonth) return false;
        bool serviceable = ServerData.OnSale(game, _gm.GameMonth) || _gm.HasContinuingHosting(game.DesktopId);
        if (!enabled) return serviceable || ServerData.HostingRequested(game);
        return game.OnlineServices && serviceable && FundedCapacity > 0 &&
            !_gm.IndustryServiceLifeGameEnded(game.DesktopId) && !_gm.IsTechHostingStopped(game.DesktopId);
    }

    internal bool SetOnline(GameProject game, bool enabled)
    {
        if (!CanSetOnline(game, enabled)) return false;
        if (ServerData.HostingRequested(game) == enabled) return true;
        if (!enabled) _gm.ObserveServiceLifeReleases();
        game.F18HostingPaused = !enabled;
        _gm.GetNodeOrNull<LiveOpsSystem>("LiveOpsSystem")?.RecheckHosting(enabled ? new HashSet<GameProject> { game } : null);
        return true;
    }

    internal OnlineBatchResult SetOnlineBatch(IEnumerable<GameProject> games, bool enabled)
    {
        var selection = new HashSet<GameProject>(games, ReferenceEqualityComparer.Instance);
        var catalogue = new HashSet<GameProject>(_dev.CompletedProjects, ReferenceEqualityComparer.Instance);
        var newlyHosted = enabled ? new HashSet<GameProject>(ReferenceEqualityComparer.Instance) : null;
        int changed = 0, unchanged = 0, ineligible = 0;
        if (!enabled) _gm.ObserveServiceLifeReleases();
        foreach (var game in selection)
        {
            if (!catalogue.Contains(game) || !CanChangeHosting(game, enabled)) { ineligible++; continue; }
            if (ServerData.HostingRequested(game) == enabled) { unchanged++; continue; }
            game.F18HostingPaused = !enabled;
            newlyHosted?.Add(game);
            changed++;
        }
        if (changed > 0) _gm.GetNodeOrNull<LiveOpsSystem>("LiveOpsSystem")?.RecheckHosting(newlyHosted);
        return new(changed, unchanged, ineligible);
    }

    public void MonthlyTick()
    {
        int close = _gm.GameMonth;
        if (close <= _lastClose) return;
        _lastClose = close;
        _closingHosting.Clear();
        _closingCommerceCapacity = 0;
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem)) return;
        var requests = _dev.CompletedProjects.ToDictionary(game => game,
            game => ServerData.TitleDemand(game, close - 1, closing: true));
        long total = requests.Values.Sum(n => (long)n);
        int demand = (int)Math.Min(int.MaxValue, total);
        var quote = HostingQuote(CurrentTier, demand);
        long due = FixF18Rules.AccrueServerDebt(F18Arrears, quote.Fee);
        if (due == 0 && HasNoServer) return;
        bool paid = _res.PostExactCorporateCash(-due, "server");
        F18Arrears = paid ? 0 : FixF18Rules.AccrueServerDebt(F18Arrears, F18Arrears == 0 ? quote.Fee : quote.BaseFee);
        LastReceipt = paid ? new(close, 0, quote.TenantRevenue, due, true, quote.BaseFee, quote.UsageFee, quote.Served, quote.TenantServed)
            : new(close, 0, 0, 0, false, 0, 0);
        if (!paid) return;
        long cumulative = 0;
        int distributed = 0;
        foreach (var (game, seats) in requests)
        {
            if (seats == 0) continue;
            cumulative += seats;
            int allocation = FixF18Rules.Share(cumulative, total, quote.Served);
            _closingHosting[game] = allocation - distributed;
            distributed = allocation;
        }
        _closingCommerceCapacity = RemainingCommerceCapacity(demand);
        if (quote.TenantRevenue > 0) _res.EarnMoney(quote.TenantRevenue, "server_hosting", null, null, enjoinableShare: 1);
    }

    internal string SerializeState() => JsonSerializer.Serialize(new { Tier = (int)CurrentTier, TakeTenants, AcquiredMonth = _acquiredMonth, LastReceipt, F18Arrears });

    internal static (ServerTier Tier, bool TakeTenants, Receipt LastReceipt, int? AcquiredMonth) ReadSave(JsonElement root)
    {
        if (!root.TryGetProperty("server", out var block) || block.ValueKind != JsonValueKind.Object) return default;
        if (!block.TryGetProperty("Tier", out var tier) || tier.ValueKind != JsonValueKind.Number ||
            !tier.TryGetInt32(out int raw) || !ServerData.Data.ContainsKey((ServerTier)raw)) return default;
        bool takeTenants = raw != (int)ServerTier.None && block.TryGetProperty("TakeTenants", out var rent) && rent.ValueKind == JsonValueKind.True;
        var receipt = block.TryGetProperty("LastReceipt", out var data) && data.ValueKind == JsonValueKind.Object
            ? data.Deserialize<Receipt>() : null;
        int? acquired = block.TryGetProperty("AcquiredMonth", out var month) && month.ValueKind == JsonValueKind.Number &&
            month.TryGetInt32(out int purchased) && purchased >= 0 ? purchased : null;
        return ((ServerTier)raw, takeTenants, receipt, acquired);
    }

    internal void RestoreState(JsonElement root)
    {
        // The global save contains the calendar after closing that month. A load never replays hosting cash.
        var saved = ReadSave(root);
        (_tier, TakeTenants, LastReceipt) = (saved.Tier, saved.TakeTenants, saved.LastReceipt);
        _acquiredMonth = Math.Min(saved.AcquiredMonth ?? _gm.GameMonth, _gm.GameMonth);
        _lastClose = _gm.GameMonth;
        _closingHosting.Clear();
        _closingCommerceCapacity = 0;
        F18Arrears = root.TryGetProperty("server", out var server) && server.ValueKind == JsonValueKind.Object &&
            server.TryGetProperty(nameof(F18Arrears), out var arrears) && arrears.ValueKind == JsonValueKind.Number && arrears.TryGetInt64(out long amount) && amount >= 0
            ? Math.Min(amount, long.MaxValue - int.MaxValue) : LastReceipt is { Paid: false } ? ServerData.Data[_tier].MonthlyCost : 0;
    }

    public string GetOverloadHint() => HasNoServer ? Loc.Tr("server.no_capacity") : IsOverloaded
        ? Loc.TrF("server.overload", CurrentDemand - TotalCapacity)
        : Loc.TrF("server.capacity_ok", 100f * CurrentDemand / TotalCapacity);
}

public partial class GameManager
{
    internal bool HasContinuingHosting(string id) => ServiceContract("game", id) is { Ended: < 0, Remaining: > 0 };
}
