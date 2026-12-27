using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// Census inputs, not market outcomes. Accounts are unique household/organization subscriptions;
// installed devices are terminals and can share a subscription. Payment share is a content-market input.
public sealed record InternetRegionInput(string RegionId, double InstalledDevices, double AddressableAccounts,
    double PurchasingPower, double ContentPaymentShare, double OpeningSubscriptionShare = 0);
public sealed record InternetAccessPrice(string ProviderId, string RegionId, long MonthlyPrice);
public enum InternetCapacityBottleneck { None, AccessLines, Backbone, AccessAndBackbone }

public sealed record InternetProviderMonth(string ProviderId, string OwnerId, string RegionId, InternetAccessKind Kind,
    int AccessLines, double BackboneMbps, double BusyHourMbpsPerAccount, double RetailLineMbps,
    int EffectiveCapacity, InternetCapacityBottleneck Bottleneck, bool WebReachable, long MonthlyPrice,
    int Subscribers, decimal Revenue, decimal OperatingCost)
{
    [System.Text.Json.Serialization.JsonIgnore] internal int BudgetRefused { get; init; }
}

public sealed record InternetRegionMonth(string RegionId, double InstalledDevices, int AccountsWithDevice,
    int ServiceableAccounts, int WantedAccounts, int ConnectedAccounts, int InternetAccounts, int WebAccounts,
    double ContentPaymentShare)
{
    [JsonIgnore] public bool CommercialConnectivity => InternetAccounts > 0;
    [JsonIgnore] public int UnservedAccounts => Math.Max(0, WantedAccounts - ConnectedAccounts);
}

public sealed record InternetEconomyMonth(int Month, IReadOnlyList<InternetRegionMonth> Regions,
    IReadOnlyList<InternetProviderMonth> Providers)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NetworkInfrastructureMonth Network { get; init; }
    public InternetRegionMonth FindRegion(string region) => Regions.FirstOrDefault(r => r.RegionId == region);
    public IReadOnlyDictionary<string, double> UnservedAccountsByRegion() => Regions.ToDictionary(
        r => r.RegionId, r => (double)r.UnservedAccounts, StringComparer.Ordinal);
    public IReadOnlyDictionary<string, decimal> ProviderNetByOwner() => Providers.GroupBy(p => p.OwnerId, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.Sum(p => p.Revenue - p.OperatingCost), StringComparer.Ordinal);
}

public sealed class InternetEconomyState
{
    [JsonRequired] public int LastMonth { get; set; } = -1;
    [JsonRequired] public List<InternetAccessPrice> PricePlans { get; set; } = new();
    public InternetEconomyMonth LastSnapshot { get; set; }
}

public static class InternetEconomy
{
    public const long MinMonthlyPrice = 0; // A free plan still has a real operating cost.
    public const long MaxMonthlyPrice = 1_500; // Nominal CNY per subscription-month.
    private const double MonthlyAdoptionAdjustment = .12;
    private const double MaxNetworkPreferenceGain = .25;
    // Gameplay balance, not historical retail quotes; backbone/routers are separately charged by core.
    private const decimal OfferedPlantFixedCost = 1_500m;
    private const decimal MaintainedLineCost = 8m;
    private const decimal ServicedAccountCost = 24m;
    private static bool HistoricalRegion(string id) => EconomicRegionCatalog.LegacyId(id) != null;

    private static bool HasId(string id) => !string.IsNullOrWhiteSpace(id);
    private static int Count(double value) => value > 0 ? (int)Math.Min(int.MaxValue, Math.Floor(value)) : 0;
    private static bool ValidPrice(long price) => price is >= MinMonthlyPrice and <= MaxMonthlyPrice;
    private static bool ValidOffer(InternetAccessOffer offer) => offer != null && HasId(offer.ProviderId) &&
        HasId(offer.OwnerId) && offer.RegionId != null && EconomicRegionCatalog.IsActive(offer.RegionId) &&
        (offer.Kind is InternetAccessKind.Internet or InternetAccessKind.Proprietary) && offer.AccessLines > 0 &&
        double.IsFinite(offer.BackboneMbps) && offer.BackboneMbps >= 0 && double.IsFinite(offer.BusyHourMbpsPerAccount) &&
        offer.BusyHourMbpsPerAccount > 0 && double.IsFinite(offer.RetailLineMbps) && offer.RetailLineMbps > 0 &&
        double.IsFinite(offer.NetworkEffect);

    // The integration boundary checks owner/readonly and re-resolves the current offer, not a stale UI object.
    public static bool TrySetPrice(InternetEconomyState state, InternetAccessOffer offer, long monthlyPrice)
    {
        if (state == null || !ValidOffer(offer) || !ValidPrice(monthlyPrice)) return false;
        state.PricePlans ??= new();
        state.PricePlans.RemoveAll(p => p == null || (p.ProviderId == offer.ProviderId && p.RegionId == offer.RegionId));
        state.PricePlans.Add(new(offer.ProviderId, offer.RegionId, monthlyPrice));
        return true;
    }

    public static long DefaultMonthlyPrice(double retailLineMbps) => retailLineMbps < .128 ? 140 : retailLineMbps < 2 ? 260 : 320;

    // A rejected journal leaves the last committed state unchanged. The caller must post both revenue and costs
    // atomically (or neither); this function neither mutates cash nor replays a skipped month.
    public static bool Close(InternetEconomyState state, int month, IEnumerable<InternetRegionInput> regions,
        IEnumerable<InternetAccessOffer> offers, Func<InternetEconomyMonth, bool> tryPost,
        Func<string, decimal, bool> canCoverNetLoss = null, InternetState physical = null,
        IEnumerable<NetworkContentInput> content = null, Func<string, long> retailBudgetCents = null)
    {
        if (state == null || month < 0 || month <= state.LastMonth || tryPost == null) return false;
        var snapshot = Preview(state, month, regions, offers, canCoverNetLoss, physical, content, retailBudgetCents);
        if (!tryPost(snapshot)) return false;
        state.LastSnapshot = snapshot;
        state.LastMonth = month;
        return true;
    }

    internal static InternetEconomyMonth Snapshot(int month, IEnumerable<InternetRegionMonth> regions,
        IEnumerable<InternetProviderMonth> providers) => new(month, Array.AsReadOnly(regions.ToArray()), Array.AsReadOnly(providers.ToArray()));

    public static void Normalize(InternetEconomyState state, int currentMonth)
    {
        if (state == null || state.LastMonth < -1 || state.LastMonth > Math.Max(-1, currentMonth) || state.PricePlans == null ||
            state.PricePlans.Any(p => p == null || !HasId(p.ProviderId) || p.RegionId == null ||
                !HistoricalRegion(p.RegionId) || !ValidPrice(p.MonthlyPrice)) ||
            state.PricePlans.Select(p => (p.ProviderId, p.RegionId)).Distinct().Count() != state.PricePlans.Count)
            throw new JsonException("Invalid internet market watermark or price plans");
        var saved = state.LastSnapshot;
        if (saved == null) return;
        if (saved.Month < 0 || saved.Month != state.LastMonth || saved.Regions == null || saved.Providers == null ||
            saved.Regions.Any(r => r == null || r.RegionId == null || !HistoricalRegion(r.RegionId) ||
                !double.IsFinite(r.InstalledDevices) || r.InstalledDevices < 0 ||
                !double.IsFinite(r.ContentPaymentShare) || r.ContentPaymentShare is < 0 or > 1 ||
                r.AccountsWithDevice < 0 || r.AccountsWithDevice > r.InstalledDevices || r.ServiceableAccounts < 0 ||
                r.WantedAccounts < 0 || r.WantedAccounts > r.AccountsWithDevice || r.ConnectedAccounts < 0 ||
                r.ConnectedAccounts > Math.Min(r.WantedAccounts, r.ServiceableAccounts) ||
                r.InternetAccounts < 0 || r.InternetAccounts > r.ConnectedAccounts || r.WebAccounts < 0 || r.WebAccounts > r.InternetAccounts) ||
            saved.Regions.Select(r => r.RegionId).Distinct(StringComparer.Ordinal).Count() != saved.Regions.Count ||
            saved.Providers.Any(p => p == null || !HasId(p.ProviderId) || !HasId(p.OwnerId) || p.RegionId == null ||
                !HistoricalRegion(p.RegionId) || p.Kind is not (InternetAccessKind.Internet or InternetAccessKind.Proprietary) ||
                p.AccessLines <= 0 || !double.IsFinite(p.BackboneMbps) || p.BackboneMbps < 0 ||
                !double.IsFinite(p.BusyHourMbpsPerAccount) || p.BusyHourMbpsPerAccount <= 0 ||
                !double.IsFinite(p.RetailLineMbps) || p.RetailLineMbps <= 0 ||
                p.EffectiveCapacity != Math.Min(p.AccessLines, Count(p.BackboneMbps / p.BusyHourMbpsPerAccount)) ||
                !Enum.IsDefined(p.Bottleneck) || !ValidPrice(p.MonthlyPrice) || p.Subscribers < 0 || p.Subscribers > p.EffectiveCapacity ||
                p.Revenue != (decimal)p.Subscribers * p.MonthlyPrice || p.OperatingCost != OperatingCost(p.AccessLines, p.Subscribers)) ||
            saved.Providers.Select(p => (p.ProviderId, p.RegionId)).Distinct().Count() != saved.Providers.Count ||
            saved.Providers.Any(p => saved.FindRegion(p.RegionId) == null) ||
            saved.Regions.Any(r => !ValidTotals(r, saved.Providers.Where(p => p.RegionId == r.RegionId))))
            throw new JsonException("Invalid internet market settlement snapshot");
        state.LastSnapshot = Snapshot(saved.Month, saved.Regions, saved.Providers) with { Network = NetworkInfrastructure.Normalize(saved.Network, saved) };
    }

    private static bool ValidTotals(InternetRegionMonth r, IEnumerable<InternetProviderMonth> rows)
    {
        var providers = rows.ToArray();
        var internet = providers.Where(p => p.Kind == InternetAccessKind.Internet).ToArray();
        return r.ConnectedAccounts == providers.Sum(p => (long)p.Subscribers) &&
            r.InternetAccounts == internet.Sum(p => (long)p.Subscribers) &&
            r.WebAccounts == internet.Where(p => p.WebReachable).Sum(p => (long)p.Subscribers) &&
            r.ServiceableAccounts == (int)Math.Min(r.AccountsWithDevice, providers.Sum(p => (long)p.EffectiveCapacity));
    }

    public static InternetEconomyMonth Preview(InternetEconomyState state, int month, IEnumerable<InternetRegionInput> regions,
        IEnumerable<InternetAccessOffer> offers, Func<string, decimal, bool> canCoverNetLoss = null,
        InternetState physical = null, IEnumerable<NetworkContentInput> content = null, Func<string, long> retailBudgetCents = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        var census = regions.ToArray();
        var plants = offers.ToArray();
        var snapshot = PreviewCore(state, month, census, plants, retailBudgetCents);
        InternetEconomyMonth WithNetwork(InternetEconomyMonth settled) => physical == null ? settled
            : settled with { Network = NetworkInfrastructure.Measure(physical, settled, content) };
        if (canCoverNetLoss == null) return WithNetwork(snapshot);
        for (;;)
        {
            // Zero loss still calls the host, so closed/unknown owner accounts may be rejected.
            var unable = snapshot.ProviderNetByOwner().Where(p => !canCoverNetLoss(p.Key, Math.Max(0, -p.Value)))
                .Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
            if (unable.Count == 0) return WithNetwork(snapshot);
            plants = plants.Where(p => p != null && !unable.Contains(p.OwnerId)).ToArray();
            snapshot = PreviewCore(state, month, census, plants, retailBudgetCents);
        }
    }

    private static InternetEconomyMonth PreviewCore(InternetEconomyState state, int month, InternetRegionInput[] regions,
        InternetAccessOffer[] offers, Func<string, long> retailBudgetCents)
    {
        var inputs = regions.Where(r => r?.RegionId != null && EconomicRegionCatalog.IsActive(r.RegionId))
            .OrderBy(r => r.RegionId, StringComparer.Ordinal).ToArray();
        if (inputs.Select(r => r.RegionId).Distinct(StringComparer.Ordinal).Count() != inputs.Length)
            throw new ArgumentException("Provide a single mutually exclusive account census per region", nameof(regions));
        // Each offer is one physical retail plant. Duplicate keys are ambiguous, so none of the duplicates is sold.
        var plants = offers.Where(ValidOffer).GroupBy(o => (o.ProviderId, o.RegionId)).Where(g => g.Count() == 1)
            .Select(g => g.Single()).ToLookup(o => o.RegionId, StringComparer.Ordinal);
        var prices = (state.PricePlans ?? new()).Where(p => p != null && ValidPrice(p.MonthlyPrice))
            .GroupBy(p => (p.ProviderId, p.RegionId)).ToDictionary(g => g.Key, g => g.Last().MonthlyPrice);
        var results = new List<InternetRegionMonth>();
        var providers = new List<InternetProviderMonth>();
        foreach (var r in inputs)
        {
            double installed = double.IsFinite(r.InstalledDevices) ? Math.Max(0, r.InstalledDevices) : 0;
            double addressable = double.IsFinite(r.AddressableAccounts) ? r.AddressableAccounts : 0;
            int accounts = Count(Math.Min(addressable, installed));
            double power = double.IsFinite(r.PurchasingPower) ? Math.Clamp(r.PurchasingPower, 0, 3) : 0;
            double PayShare(double share) => double.IsFinite(share) ? Math.Clamp(share, 0, 1) : 0;
            var quoted = plants[r.RegionId].OrderBy(p => p.ProviderId, StringComparer.Ordinal).Select(p =>
            {
                int byBackbone = Count(p.BackboneMbps / p.BusyHourMbpsPerAccount);
                int capacity = Math.Min(p.AccessLines, byBackbone);
                var bottleneck = capacity >= accounts ? InternetCapacityBottleneck.None : byBackbone < p.AccessLines ?
                    InternetCapacityBottleneck.Backbone : byBackbone > p.AccessLines ? InternetCapacityBottleneck.AccessLines :
                    InternetCapacityBottleneck.AccessAndBackbone;
                long price = prices.TryGetValue((p.ProviderId, p.RegionId), out long set) ? set : DefaultMonthlyPrice(p.RetailLineMbps);
                var row = new InternetProviderMonth(p.ProviderId, p.OwnerId, p.RegionId, p.Kind, p.AccessLines,
                    p.BackboneMbps, p.BusyHourMbpsPerAccount, p.RetailLineMbps, capacity, bottleneck, p.WebReachable, price, 0, 0, 0);
                // Affordability is a share of accounts, not additional accounts. ¥200/month is the model midpoint.
                double ratio = power > 0 ? price / (200 * power) : double.PositiveInfinity;
                double affordable = price == 0 ? 1 : 1 / (1 + ratio * ratio);
                double appeal = (p.Kind == InternetAccessKind.Internet ? 1 : .60) *
                    (1 + MaxNetworkPreferenceGain * Math.Clamp(p.NetworkEffect, 0, 1));
                return (Row: row, WillingShare: Math.Min(1, affordable * appeal));
            }).ToArray();
            int serviceable = (int)Math.Min(accounts, quoted.Sum(q => (long)q.Row.EffectiveCapacity));
            // Overlapping offers share the same accounts; the best offer sets the ceiling, not a sum of addressable pools.
            double best = quoted.Where(q => q.Row.EffectiveCapacity > 0).Select(q => q.WillingShare).DefaultIfEmpty().Max();
            int ceiling = Count(accounts * best);
            int previous = month > state.LastMonth && state.LastSnapshot?.Month == state.LastMonth
                ? state.LastSnapshot.FindRegion(r.RegionId)?.ConnectedAccounts ?? 0 : 0;
            if (state.LastMonth < 0 && quoted.Any(q => q.Row.Kind == InternetAccessKind.Internet && q.Row.EffectiveCapacity > 0))
                previous = Count(accounts * PayShare(r.OpeningSubscriptionShare));
            previous = Math.Min(previous, ceiling);
            int wanted = previous + Math.Min(ceiling - previous, (int)Math.Ceiling((ceiling - previous) * MonthlyAdoptionAdjustment));
            // Split once across providers. Never allocate beyond either the physical or the offer-affordability cap.
            var seats = Allocate(wanted, quoted.Select(q => new Seat(Math.Min(q.Row.EffectiveCapacity,
                Count(accounts * q.WillingShare)), q.WillingShare)).ToArray());
            int connected = 0, internet = 0, web = 0;
            long remaining = retailBudgetCents?.Invoke(r.RegionId) ?? long.MaxValue;
            for (int i = 0; i < quoted.Length; i++)
            {
                var row = quoted[i].Row;
                long priceCents = row.MonthlyPrice * 100;
                int n = priceCents == 0 ? seats[i] : (int)Math.Min(seats[i], remaining / priceCents);
                remaining -= n * priceCents;
                connected += n;
                if (row.Kind == InternetAccessKind.Internet)
                {
                    internet += n;
                    if (row.WebReachable) web += n;
                }
                providers.Add(row with { Subscribers = n, Revenue = (decimal)n * row.MonthlyPrice,
                    BudgetRefused = seats[i] - n, OperatingCost = OperatingCost(row.AccessLines, n) });
            }
            // A survey floor gives planners an unmet-demand signal before any commercial offer exists.
            // The floor is not adoption and cannot be billed or reach products.
            int surveyed = Count(accounts * .10 * Math.Min(1, power));
            results.Add(new(r.RegionId, installed, accounts, serviceable, Math.Max(wanted, surveyed), connected, internet, web,
                PayShare(r.ContentPaymentShare)));
        }
        return Snapshot(month, results, providers);
    }

    private static decimal OperatingCost(int lines, int subscribers) =>
        OfferedPlantFixedCost + lines * MaintainedLineCost + subscribers * ServicedAccountCost;

    private readonly record struct Seat(int Cap, double Weight);

    // Capped weighted split: remove saturated plans before apportioning integer remainders.
    private static int[] Allocate(int total, Seat[] seats)
    {
        var assigned = new int[seats.Length];
        var active = Enumerable.Range(0, seats.Length).Where(i => seats[i].Cap > 0 && seats[i].Weight > 0).ToList();
        while (total > 0 && active.Count > 0)
        {
            double weight = active.Sum(i => seats[i].Weight);
            var saturated = active.Where(i => seats[i].Cap <= total * seats[i].Weight / weight).ToArray();
            if (saturated.Length > 0)
            {
                foreach (int i in saturated)
                {
                    assigned[i] = Math.Min(total, seats[i].Cap);
                    total -= assigned[i];
                    active.Remove(i);
                }
                continue;
            }
            var ideals = active.Select(i => (Index: i, Exact: total * seats[i].Weight / weight)).ToArray();
            foreach (var item in ideals)
            {
                assigned[item.Index] = Math.Min(total, Count(item.Exact));
                total -= assigned[item.Index];
            }
            foreach (var item in ideals.OrderByDescending(x => x.Exact - Math.Floor(x.Exact)).ThenBy(x => x.Index))
            {
                if (total <= 0) break;
                if (assigned[item.Index] >= seats[item.Index].Cap) continue;
                assigned[item.Index]++;
                total--;
            }
            break;
        }
        return assigned;
    }
}
