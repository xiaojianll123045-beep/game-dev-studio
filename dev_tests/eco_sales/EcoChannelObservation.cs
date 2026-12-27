#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal sealed class EcoChannelObservation
{
    private static readonly bool Requested = Environment.GetEnvironmentVariable("GDT_QA_ECO_CHANNEL_OBSERVATION") == "1";
    internal static bool Enabled => Requested && SteamManager.QaIsolationActive;

    internal sealed record Account(string Owner, string Kind, string Region, bool Enabled,
        int? EnteredMonth, int? LastAttemptMonth, int? PaidThrough);

    private sealed record Route(string Work, string Owner, string Region, string Form,
        bool Local, bool PaidChannelEffective, bool CertifiedModel, bool? CertificateEffective,
        bool LicensedDistribution, double Reach);

    private readonly HashSet<Route> routes = new();
    private int routeMonth = -1;

    internal static Account Snapshot(MarketChannelAccount account) => account == null ? null :
        new(account.OwnerId, account.Kind.ToString(), account.RegionId, account.Enabled,
            account.EnteredMonth, account.LastAttemptMonth, account.PaidThrough);

    internal void Accounts(int month, string phase, IEnumerable<MarketChannelAccount> accounts)
    {
        if (!Enabled) return;
        var rows = accounts.Where(a => a.Kind == MarketChannelKind.Game)
            .OrderBy(a => a.OwnerId, StringComparer.Ordinal).ThenBy(a => a.RegionId, StringComparer.Ordinal)
            .Select(a => new { account = Snapshot(a), paidChannelEffective = a.Enabled && a.PaidThrough == month }).ToArray();
        Emit("accounts", new { month, phase, rows });
    }

    internal void Payment(string phase, MarketChannelCharge charge, Account before, Account after,
        bool accepted, decimal? cashBefore, decimal? cashAfter, decimal? requestedCash)
    {
        if (!Enabled || charge.Kind != MarketChannelKind.Game) return;
        decimal? paid = cashBefore - cashAfter;
        string matchLevel = paid.HasValue && requestedCash.HasValue && paid == (accepted ? requestedCash : 0m)
            ? "payment-callback-wallet" : "unknown";
        string transition = !accepted ? "refused" : before?.EnteredMonth == null ? "entry" :
            before.PaidThrough == charge.Month - 1 ? "renewal" : "resumed";
        Emit("payment", new { month = charge.Month, phase, owner = charge.OwnerId, region = charge.RegionId, channelKind = charge.Kind.ToString(),
            accountBefore = before, accountAfter = after, transition, accepted, matchLevel,
            entryQuoted = charge.Entry, monthlyQuoted = charge.Monthly, requestedCash, cashBefore, cashAfter, paid,
            paidChannelEffective = after == null ? (bool?)null : after.Enabled && after.PaidThrough == charge.Month });
    }

    internal void Access(int month, string work, string owner, string region, Platform form, bool local,
        bool paidChannelEffective, bool certifiedModel, bool? certificateEffective, bool licensedDistribution, double reach)
    {
        if (!Enabled) return;
        if (routeMonth != month)
        {
            routeMonth = month;
            routes.Clear();
        }
        var route = new Route(work, owner, region, form.ToString(), local, paidChannelEffective,
            certifiedModel, certificateEffective, licensedDistribution, double.IsFinite(reach) ? reach : 0);
        if (routes.Add(route)) Emit("access", new { month, route });
    }

    internal void Payout(string work, string owner, int earnedMonth, int paidMonth,
        decimal walletCredit, decimal walletNet, GameTradeClose trade)
    {
        if (!Enabled) return;
        var regions = trade?.Lines.Where(line => line.Paid > 0 || line.Refunds > 0)
            .Select(line => line.Region).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string region = regions is { Length: 1 } && trade.Lines.All(line => line.Region == regions[0]) ? regions[0] : null;
        Emit("payout", new { work, owner, earnedMonth, paidMonth, walletCredit, walletNet, channelKind = MarketChannelKind.Game.ToString(),
            region, tradeRegions = regions, matchLevel = region == null ? "unknown" : "single-region-receipt" });
    }

    private static void Emit(string kind, object data) => Godot.GD.Print("ECO_CHANNEL_OBSERVATION ",
        JsonSerializer.Serialize(new { schema = 1, kind, data }));
}
#endif
