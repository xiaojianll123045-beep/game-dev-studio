using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

internal static partial class FixF18Rules
{
    internal sealed record Balance(int EarlyOnlineYear, int EarlyCapacity, int OutageGraceMonths,
        int DdosCooldownMonths, double ProtectedDdosRisk, double PlayersPerSupportPost, int SupportPostCost,
        double CompetitivePlayersPerReviewer, int ReviewerCost, double UnmanagedCheatLoss, double ManagedCheatLoss,
        int ContentPassYear, int ProgressPassYear, int ContentPassMonths, int ProgressPassMonths,
        int ContentPassPrice, int ProgressPassPrice, int ContentBudget, int ProgressBudget, double PassTakeRate,
        double DedicatedPaymentLoad, double StorePaymentLoad, int StreamLoad, double RivalAdIntensity, double ServiceOutageLoss,
        double MonthlyPlayersPerSeat, double RegionalSupportOverhead, int DdosSetupCost, float DdosProbability,
        int DdosDailyPlayers, float DdosUnmitigatedLoss, double B09MinimumHostingFraction, int B09ExpansionOverloadMonths);

    private static readonly Lazy<Balance> Settings = new(() => JsonSerializer.Deserialize<Balance>(
        FileAccess.GetFileAsString("res://data/fix_f18_operations.json")));
    internal static Balance Rules => Settings.Value;

    internal static int Share(long requested, long totalRequested, int served) => totalRequested <= 0 ? 0 :
        (int)Math.Floor((decimal)Math.Max(0, requested) * served / totalRequested);

    internal static long AccrueServerDebt(long arrears, int charge) => Math.Min(arrears, long.MaxValue - charge) + charge;

    internal static int Capacity(ServerTier tier, bool broadband, int year) => broadband ? ServerData.Data[tier].Capacity :
        year >= Rules.EarlyOnlineYear && tier != ServerTier.None ? Rules.EarlyCapacity : 0;

    internal static double ConnectionFraction(int requested, int served, bool available) =>
        requested > 0 ? Math.Clamp((double)served / requested, 0, 1) : available ? 1 : 0;
}

public partial class GameProject
{
    public bool F18HostingPaused { get; set; }
}

public partial class ServerManager
{
    private readonly Dictionary<GameProject, int> _closingHosting = new(ReferenceEqualityComparer.Instance);
    private double _closingCommerceCapacity;
    internal long F18Arrears { get; private set; }
    internal int FundedCapacity => F18Arrears == 0 && ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem) ? TotalCapacity : 0;
    internal double ClosedCommerceCapacity => LastReceipt is { Paid: true } bill && bill.Month == _gm.GameMonth ? _closingCommerceCapacity : 0;
    internal double ForecastCommerceCapacity => FundedCapacity > 0 ? RemainingCommerceCapacity(CurrentDemand) : 0;

    internal int CapacityForTier(ServerTier tier) => _gm.HasIndustryCampaign
        ? !_gm.F18NetworkGamesAvailable || tier == ServerTier.None ? 0 : _gm.EraOnline ? ServerData.Data[tier].Capacity : FixF18Rules.Rules.EarlyCapacity
        : FixF18Rules.Capacity(tier, _gm.EraOnline, _gm.IndustryYear);
    private int SoftwareReservation => (int)Math.Clamp(Math.Ceiling(_gm.IndustryServiceLifeBandwidth), 0, int.MaxValue);
    private ServerData.HostingQuote HostingQuote(ServerTier tier, int demand) => ServerData.Quote(tier, demand,
        TakeTenants, Math.Max(0, CapacityForTier(tier) - SoftwareReservation));
    internal ServerData.HostingQuote ForecastHosting() => HostingQuote(CurrentTier, CurrentDemand);
    internal bool CanUpgradeHosting => CurrentTier.CanUpgrade() && _gm.F18NetworkGamesAvailable &&
        (HasNoServer || _gm.EraOnline) && _gm.HostingTierAvailable(ServerData.NextTier(CurrentTier));

    private double RemainingCommerceCapacity(int demand)
    {
        int spare = Math.Max(0, TotalCapacity - SoftwareReservation - demand);
        int tenants = TakeTenants ? Math.Min(spare, ServerData.TenantOrder) : 0;
        return Math.Floor((spare - tenants) * (double)Reliability);
    }

    internal sealed record ServerDebtPreview(long Due, int CapacityAfterPayment, string Reason);

    internal ServerDebtPreview PreviewServerDebt()
    {
        string reason = F18Arrears == 0 ? Loc.Tr("fix.f18.unavailable") :
            _res.AvailableForBank(F18Arrears) < F18Arrears ? Loc.Tr("ui.insufficient_funds") : null;
        return new(F18Arrears, Math.Max(0, TotalCapacity - SoftwareReservation), reason);
    }

    internal bool SettleServerDebt(ServerDebtPreview preview)
    {
        if (preview == null || preview.Reason != null || preview != PreviewServerDebt() || !_res.PostExactCorporateCash(-preview.Due, "server")) return false;
        F18Arrears = 0;
        return true;
    }

    internal int ClosedConnections(GameProject game) => game == null ? 0 : _closingHosting.GetValueOrDefault(game);
    internal double HostingAvailability(GameProject game, bool closing)
    {
        if (!CanHost(game)) return 0;
        int requested = ServerData.TitleDemand(game, _gm.GameMonth - (closing ? 1 : 0), closing);
        int served = closing ? ClosedConnections(game) : ForecastConnections(game);
        bool available = closing ? LastReceipt is { Paid: true } receipt && receipt.Month == _gm.GameMonth : FundedCapacity > SoftwareReservation;
        return Math.Min(FixF18Rules.ConnectionFraction(requested, served, available), _gm.InternetGameServiceReach(game, _gm.GameMonth));
    }

    internal int ForecastConnections(GameProject game) => CanHost(game) ?
        FixF18Rules.Share(ServerData.TitleDemand(game, _gm.GameMonth), CurrentDemand, ForecastHosting().Served) : 0;

    internal sealed record HostingChangePreview(bool Enabled, int Requested, int ForecastServed, int? ClosureAfterMissedMonths, string Reason);
    internal HostingChangePreview PreviewHosting(GameProject game, bool enabled)
    {
        string reason = CanSetOnline(game, enabled) ? null : Loc.Tr(game?.OnlineServices == false
            ? "fix.f18.requires_network_build" : F18Arrears > 0 && enabled ? "fix.f18.server_in_arrears" :
                enabled && HasNoServer ? "server.no_capacity" : "fix.f18.unavailable");
        int demand = enabled && reason == null ? ServerData.TitleDemand(game, _gm.GameMonth, assumeEnabled: true) : 0;
        int total = (int)Math.Min(int.MaxValue, (long)CurrentDemand + (ServerData.HostingRequested(game) ? 0 : demand));
        int served = FixF18Rules.Share(demand, total, HostingQuote(CurrentTier, total).Served);
        return new(enabled, demand, served, !enabled && _gm.HasContinuingHosting(game?.DesktopId)
            ? FixF18Rules.Rules.OutageGraceMonths : null, reason);
    }
}

public partial class GameManager
{
    internal bool F18NetworkGamesAvailable => HasIndustryCampaign
        ? WorldTechnology.IsAvailable("computer.modem") || CommercialInternetAvailable() || EraOnline
        : EraOnline || IndustryYear >= FixF18Rules.Rules.EarlyOnlineYear;
}
