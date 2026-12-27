using System;
using System.Collections.Generic;
using System.Linq;

internal static class B04SoftwareAudience
{
    internal static long B04Remove(SoftwareRegionLedger account, long requested)
    {
        long before = account.Active;
        long removed = Math.Clamp(requested, 0, before);
        if (removed == 0) return 0;
        account.Active -= removed;
        account.Subscribers = (long)decimal.Floor(account.Active * (decimal)account.Subscribers / before);
        double retained = account.Active / (double)before;
        foreach (string key in account.UsersBySystem.Keys.ToArray())
        {
            var group = account.UsersBySystem[key];
            account.UsersBySystem[key] = new(group.Active * retained, group.AcquisitionMonthTotal * retained);
        }
        if (account.Active == 0) account.LossCarry = 0;
        return removed;
    }

    internal static SoftwareRetailReceipt[] B04CapOrders(IEnumerable<SoftwareRetailReceipt> receipts, IEnumerable<SoftwareRelease> releases)
    {
        var catalog = releases.ToDictionary(release => release.Plan.DesktopId, StringComparer.Ordinal);
        var sales = receipts.ToArray();
        var ratio = sales.Where(sale => sale.B04PreviousProduct != null)
            .GroupBy(sale => (sale.B04PreviousProduct, sale.Region, sale.System, sale.Form))
            .ToDictionary(group => group.Key, group =>
            {
                if (!catalog.TryGetValue(group.Key.B04PreviousProduct, out var source) ||
                    !source.ProductLine.Regions.TryGetValue(group.Key.Region, out var region)) return 0d;
                region.InitializeSystems(source);
                long active = B04SystemAccount(region, group.Key.System, group.Key.Form)?.Active ?? 0;
                return Math.Min(1, active / group.Sum(sale => sale.Order.Units));
            });
        return sales.Select(sale =>
        {
            if (sale.B04PreviousProduct == null) return sale;
            double share = ratio[(sale.B04PreviousProduct, sale.Region, sale.System, sale.Form)];
            var order = sale.Order;
            return sale with { Order = order with { Units = order.Units * share, PaidUnits = order.PaidUnits * share,
                PiratedUnits = order.PiratedUnits * share, Gross = order.Gross * share, Share = order.Share * share } };
        }).Where(sale => sale.Order.Units > 0).ToArray();
    }

    // Reserve departures before billing any publisher, including when two publishers exchange customers.
    internal static Dictionary<(SoftwareRelease Release, string Region, SoftwareSystemSupport System, MarketDeviceForm? Form), long>
        B04SettleMigrations(SoftwareRetailReceipt[] receipts, IEnumerable<SoftwareRelease> releases)
    {
        var duplicateAccounts = new Dictionary<(SoftwareRelease, string, SoftwareSystemSupport, MarketDeviceForm?), long>();
        var catalog = releases.ToDictionary(r => r.Plan.DesktopId, StringComparer.Ordinal);
        var changed = new HashSet<(SoftwareRelease Release, SoftwareRegionLedger Region)>();
        foreach (var group in receipts.Where(sale => sale.System != null)
            .GroupBy(sale => (sale.Release, sale.Region, sale.System, sale.Form)))
        {
            if (!group.Any(sale => sale.B04PreviousProduct != null)) continue;
            var (release, region, system, form) = group.Key;
            var account = release.ProductLine.Regions.GetValueOrDefault(region);
            account?.InitializeSystems(release);
            var opening = B04SystemAccount(account, system, form);
            double paid = opening?.PaidCarry ?? 0;
            double pirate = opening?.PirateCarry ?? 0;
            double refund = opening?.RefundCarry ?? 0;
            double refundRate = release.Plan.Mode == SoftwareMode.Buyout
                ? SoftwareMarket.RefundRate(release, SoftwareMarket.CustomerApproval(release)) : 0;
            foreach (var sale in group)
            {
                long previousPaid = (long)Math.Floor(paid);
                long previousPirate = (long)Math.Floor(pirate);
                long previousRefund = (long)Math.Floor(refund + previousPaid * refundRate);
                paid += sale.Order.Units - sale.Order.PiratedUnits;
                pirate += sale.Order.PiratedUnits;
                long buyers = (long)Math.Floor(paid) - previousPaid;
                long entrants = buyers - ((long)Math.Floor(refund + Math.Floor(paid) * refundRate) - previousRefund) + (long)Math.Floor(pirate) - previousPirate;
                string previous = sale.B04PreviousProduct;
                if (previous == null || entrants == 0) continue;
                long departed = 0;
                if (previous != release.Plan.DesktopId && catalog.TryGetValue(previous, out var source) &&
                    source.ProductLine.Regions.TryGetValue(region, out var sourceRegion))
                {
                    sourceRegion.InitializeSystems(source);
                    var sourceAccount = B04SystemAccount(sourceRegion, system, form);
                    if (sourceAccount != null) departed = B04Remove(sourceAccount, entrants);
                    source.Period.Lost += departed;
                    changed.Add((source, sourceRegion));
                }
                duplicateAccounts[group.Key] = duplicateAccounts.GetValueOrDefault(group.Key) + entrants - departed;
            }
        }
        foreach (var (release, region) in changed) region.SumBalances();
        foreach (var release in changed.Select(row => row.Release).Distinct())
            release.Active = release.ProductLine.ActiveRetailUsers = release.ProductLine.Regions.Values.Sum(a => (double)a.Active);
        return duplicateAccounts;
    }

    internal static SoftwareRegionLedger B04SystemAccount(SoftwareRegionLedger region, SoftwareSystemSupport system,
        MarketDeviceForm? form) => region?.Systems.Find(row => row.System == system && row.Form == form)?.Account ??
        region?.Systems.Find(row => row.System == system && row.Form == null)?.Account;
}
