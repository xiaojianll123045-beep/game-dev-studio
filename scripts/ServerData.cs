using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

/// <summary>
/// 服务器档位枚举
/// </summary>
public enum ServerTier
{
    None,       // 无服务器
    Basic,      // 基础服务器
    Standard,   // 标准服务器
    Pro,        // 专业服务器
    Enterprise, // 企业级
    Cloud,      // 云端集群
}

/// <summary>
/// 服务器数据类
/// </summary>
public static class ServerData
{
    internal sealed record OperationsBalance(decimal UsageFeePerConnection, int ResaleInitialPercent,
        int ResaleFloorPercent, int ResaleDepreciationMonths, int[] OperatingScales, int OperatingBaseCost,
        int OperatingProjectScaleCost, float OperatingDefaultArpu, int DdosProtectionOperatingCost, int EmergencyPatchActionCost, int FreeUpdateActionCost);

    private static readonly Lazy<OperationsBalance> BuiltInBalance = new(() =>
        JsonSerializer.Deserialize<OperationsBalance>(FileAccess.GetFileAsString("res://scripts/world_economy/server_operations.json")));
    internal static OperationsBalance Balance => BuiltInBalance.Value;

    public class ServerInfo
    {
        public string Name;
        public int Capacity;          // 最大并发用户数
        public int PurchaseCost;
        public int MonthlyCost;
        public float Reliability;     // 稳定性系数 (0~1，影响联机评分)
        public Color Color;
    }

    public static readonly Dictionary<ServerTier, ServerInfo> Data = new()
    {
        [ServerTier.None] = new ServerInfo
        {
            Name = "无服务器",
            Capacity = 0,
            PurchaseCost = 0,
            MonthlyCost = 0,
            Reliability = 0f,
            Color = new Color(0.4f, 0.4f, 0.4f),
        },
        [ServerTier.Basic] = new ServerInfo
        {
            Name = "基础服务器",
            Capacity = 5000,
            PurchaseCost = 20000,
            MonthlyCost = 3000,
            Reliability = 0.7f,
            Color = new Color(0.3f, 0.7f, 0.3f),
        },
        [ServerTier.Standard] = new ServerInfo
        {
            Name = "标准服务器",
            Capacity = 20000,
            PurchaseCost = 60000,
            MonthlyCost = 8000,
            Reliability = 0.85f,
            Color = new Color(0.3f, 0.5f, 0.9f),
        },
        [ServerTier.Pro] = new ServerInfo
        {
            Name = "专业服务器",
            Capacity = 80000,
            PurchaseCost = 200000,
            MonthlyCost = 25000,
            Reliability = 0.93f,
            Color = new Color(0.7f, 0.3f, 0.9f),
        },
        [ServerTier.Enterprise] = new ServerInfo
        {
            Name = "企业级服务器",
            Capacity = 300000,
            PurchaseCost = 600000,
            MonthlyCost = 80000,
            Reliability = 0.97f,
            Color = new Color(0.9f, 0.6f, 0.15f),
        },
        [ServerTier.Cloud] = new ServerInfo
        {
            Name = "云端集群",
            Capacity = 1500000,
            PurchaseCost = 2000000,
            MonthlyCost = 250000,
            Reliability = 0.995f,
            Color = new Color(0.15f, 0.8f, 0.9f),
        },
    };

    public static ServerTier NextTier(ServerTier current)
    {
        return current switch
        {
            ServerTier.None => ServerTier.Basic,
            ServerTier.Basic => ServerTier.Standard,
            ServerTier.Standard => ServerTier.Pro,
            ServerTier.Pro => ServerTier.Enterprise,
            ServerTier.Enterprise => ServerTier.Cloud,
            _ => ServerTier.Cloud,
        };
    }

    internal static ServerTier PreviousTier(ServerTier current) => current > ServerTier.None ? current - 1 : ServerTier.None;

    internal static int RecoveryValue(ServerTier current, ServerTier target, int monthsOwned)
    {
        var rules = Balance;
        decimal lifeUsed = Math.Clamp(monthsOwned, 0, rules.ResaleDepreciationMonths) / (decimal)rules.ResaleDepreciationMonths;
        decimal recoveryPercent = rules.ResaleInitialPercent - lifeUsed * (rules.ResaleInitialPercent - rules.ResaleFloorPercent);
        return (int)((Data[current].PurchaseCost - Data[target].PurchaseCost) * recoveryPercent / 100);
    }

    /// <summary>返回当前档位的本地化名称</summary>
    public static string GetTierName(ServerTier tier) => tier switch
    {
        ServerTier.None => Loc.Tr("server.tier_none"),
        ServerTier.Basic => Loc.Tr("server.tier_basic"),
        ServerTier.Standard => Loc.Tr("server.tier_standard"),
        ServerTier.Pro => Loc.Tr("server.tier_pro"),
        ServerTier.Enterprise => Loc.Tr("server.tier_enterprise"),
        ServerTier.Cloud => Loc.Tr("server.tier_cloud"),
        _ => "",
    };

    /// <summary>是否可以升级</summary>
    public static bool CanUpgrade(this ServerTier t) => t < ServerTier.Cloud;

    /// <summary>返回下一档数据（含null guard）</summary>
    public static ServerInfo NextInfo(this ServerTier t) => Data[NextTier(t)];

    internal const int TenantOrder = 2000;

    internal static bool IsGame(GameProject game) => game != null && game.PostRelease is
        PostReleaseType.None or PostReleaseType.Sequel or PostReleaseType.Remaster or PostReleaseType.Port or PostReleaseType.GameOfTheYear;

    internal static bool HostingRequested(GameProject game) => IsGame(game) && game.OnlineServices && !game.F18HostingPaused;

    internal static bool OnSale(GameProject game, int month) => IsGame(game) && game.IsReleased &&
        game.OriginalReleaseMonth <= month && game.MonthsOnMarket < game.SalesLifetimeMonths;

    internal static int TitleDemand(GameProject game, int month, bool closing = false, bool assumeEnabled = false)
    {
        if (!(assumeEnabled ? IsGame(game) && game.OnlineServices : HostingRequested(game))) return 0;
        int retail = !GameplayInterceptors.Listening("hosting.title_demand") ? BaseTitleDemand(game, month, closing) : (int)GameplayInterceptors.Number("hosting.title_demand", new() { ["game"] = game?.Name ?? "", ["month"] = month },
            () => BaseTitleDemand(game, month, closing), 0, 2000000000);
        return Services.GameManager?.IndustryServiceLifeDemand(game, month, retail) ?? retail;
    }

    private static int BaseTitleDemand(GameProject game, int month, bool closing)
    {
        // Retail sales advance before hosting charges. The last retail period still had players.
        bool finalPeriod = closing && game.IsReleased && game.OriginalReleaseMonth <= month &&
            game.MonthsOnMarket == game.SalesLifetimeMonths && game.Market?.LastMonth == month + 1;
        if (!OnSale(game, month) && !finalPeriod) return 0;
        // Continued sales and catalogue extensions keep older titles serviceable at a lower concurrency rate.
        int year = (int)Math.Clamp(((long)month - game.OriginalReleaseMonth) / 12, 0, 3);
        return game.Sales > 0 ? Math.Max(1, ComputeDemand(game.Sales, 1f / (1 << year))) : 0;
    }

    internal static int ComputeDemand(IEnumerable<GameProject> catalogue, int month, bool closing = false)
    {
        long total = 0;
        foreach (var game in catalogue) total += TitleDemand(game, month, closing);
        return (int)Math.Min(total, int.MaxValue);
    }

    public static int ComputeDemand(int totalActiveSales, float onlineRatio) =>
        (int)(Math.Max(0, totalActiveSales) * 0.15 * Math.Clamp(onlineRatio, 0f, 1f));

    internal readonly record struct HostingQuote(int Served, int TenantServed, int BaseFee, int UsageFee)
    {
        public int Fee => BaseFee + UsageFee;
        public int GameRevenue => 0;
        public int TenantRevenue => TenantServed;
        public int Revenue => GameRevenue + TenantRevenue;
        public int Net => Revenue - Fee;
    }

    internal static HostingQuote Quote(ServerTier tier, int demand, bool takeTenants = false, int? capacity = null)
    {
        var plan = Data[tier];
        int available = Math.Clamp(capacity ?? plan.Capacity, 0, plan.Capacity);
        int own = Math.Clamp(demand, 0, available);
        int external = takeTenants ? Math.Min(TenantOrder, available - own) : 0;
        int Served(int count) => (int)(count * (decimal)plan.Reliability);
        int served = Served(own);
        int tenantServed = Served(external);
        int usageFee = (int)Math.Ceiling((served + tenantServed) * Balance.UsageFeePerConnection);
        return new(served, tenantServed, plan.MonthlyCost, usageFee);
    }
}
