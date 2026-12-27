using System;
using System.Collections.Generic;
using System.Linq;

internal static class FixF10SoftwareAudience
{
    internal static string SystemKey(SoftwareSystemSupport system) => FormattableString.Invariant($"{system.MajorVersion}:{system.SystemId}");

    internal static void InitializeCustomers(SoftwareRelease release, int month)
    {
        foreach (var account in release.ProductLine.Regions.Values) account.InitializeSystems(release);
    }

    internal static void Track(SoftwareRegionLedger account, long before, long entrants, int month,
        IEnumerable<SoftwareRetailReceipt> receipts)
    {
        account.CustomerCohortsInitialized = true;
        double retention = before == 0 ? 0 : Math.Clamp((account.Active - entrants) / (double)before, 0, 1);
        foreach (string key in account.UsersBySystem.Keys.ToArray())
        {
            var existing = account.UsersBySystem[key];
            account.UsersBySystem[key] = new(existing.Active * retention, existing.AcquisitionMonthTotal * retention);
        }
        var distributions = receipts.Where(r => r.System != null).GroupBy(r => SystemKey(r.System))
            .Select(g => (Key: g.Key, Units: g.Sum(r => r.Order.Units))).ToArray();
        double total = distributions.Sum(row => row.Units);
        if (total <= 0 || entrants <= 0) return;
        foreach (var (key, units) in distributions) AddUsers(account, key, entrants * units / total, month);
    }

    internal static void AddUsers(SoftwareRegionLedger account, string key, double units, int month)
    {
        var existing = account.UsersBySystem.GetValueOrDefault(key);
        account.UsersBySystem[key] = new((existing?.Active ?? 0) + units, (existing?.AcquisitionMonthTotal ?? 0) + units * month);
    }

    internal static List<SoftwareFormatStandard> Standards(SoftwareRegionalMarketState state,
        IEnumerable<SoftwareRetailReceipt> retail, IEnumerable<SoftwareMarketProduct> products, int month)
    {
        var balance = FixF10SoftwareBalance.Current;
        var sales = retail.GroupBy(x => x.Release.Plan.DesktopId).ToDictionary(g => g.Key, g => g.Sum(x => x.Order.PaidUnits));
        var standards = new List<SoftwareFormatStandard>();
        foreach (var category in products.Where(p => !string.IsNullOrWhiteSpace(p.Release.Plan.ProductLine.FormatId)).GroupBy(p => p.Release.Plan.Genre))
        {
            var usage = category.Select(p => p.Release).GroupBy(r => r.Plan.ProductLine.FormatId, StringComparer.Ordinal)
                .Select(g => (Format: g.Key, Releases: g.Select(r => (Release: r, Units: Footprint(r))).ToArray())).ToArray();
            var history = state.FormatFootprints.GetValueOrDefault(category.Key) ?? new(StringComparer.Ordinal);
            var shares = new Dictionary<string, double>(StringComparer.Ordinal);
            double total = usage.Sum(format => format.Releases.Sum(r => r.Units));
            var prior = state.Standards.FirstOrDefault(s => s.Category == category.Key);
            if (total <= 0)
            {
                if (prior != null && usage.Any(format => format.Format == prior.FormatId)) standards.Add(prior);
                continue;
            }
            foreach (var format in usage)
            {
                double current = format.Releases.Sum(r => r.Units) / total;
                shares[format.Format] = history.Count == 0 ? current : balance.FormatRetention * history.GetValueOrDefault(format.Format) +
                    (1 - balance.FormatRetention) * current;
            }
            state.FormatFootprints[category.Key] = shares;
            string leader = shares.OrderByDescending(row => row.Value).ThenBy(row => row.Key, StringComparer.Ordinal).First().Key;
            if (prior != null && shares.TryGetValue(prior.FormatId, out double incumbent) &&
                shares[leader] - incumbent < balance.FormatLeadMargin) leader = prior.FormatId;
            string product = usage.First(format => format.Format == leader).Releases.OrderByDescending(r => r.Units)
                .ThenBy(r => r.Release.Plan.DesktopId, StringComparer.Ordinal).First().Release.Plan.DesktopId;
            standards.Add(new(category.Key, product, leader, shares[leader] / shares.Values.Sum()));
        }
        return standards;

        double Footprint(SoftwareRelease release) => release.ProductLine.Regions.Values.Sum(a => (double)a.Active) +
            release.ProductLine.Contracts.Where(c => c.Status == SoftwareContractStatus.Active && c.EndMonth > month)
                .Sum(c => (double)c.Terms.Seats) + sales.GetValueOrDefault(release.Plan.DesktopId);
    }
}
