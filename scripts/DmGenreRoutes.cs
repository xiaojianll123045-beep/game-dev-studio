using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class DmGenreMarket
{
    // Coverage proxies for play balancing until measured bilateral media data is available.
    // Each source gets a fixed set of destinations plus a stable exploration slot.
    internal static IEnumerable<DmGenreRoute> DefaultRoutes(DmGenreState state, int year, int seed, bool online)
    {
        if (state.Rules.MaxRoutesPerEconomy <= 0) yield break;
        var economies = state.FrozenAudiences.Values.GroupBy(a => a.EconomyId, StringComparer.Ordinal)
            .Where(g => EconomicRegionCatalog.CanonicalEconomy(g.Key) == g.Key)
            .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (Id: g.Key, Region: EconomicRegionCatalog.ForEconomy(g.Key),
                Data: EconomyData.Get(g.Key, year), Audiences: g.OrderBy(a => a.CohortId, StringComparer.Ordinal).ToArray())).ToArray();
        int limit = Math.Min(online ? 16 : 8, state.Rules.MaxRoutesPerEconomy);
        foreach (var origin in economies)
        {
            double sourceNetwork = Fraction(origin.Data.Internet, origin.Data.Population);
            var ranked = economies.Where(dest => dest.Id != origin.Id).Select(dest =>
            {
                bool near = origin.Region == dest.Region;
                double computer = Fraction(dest.Data.Computers, dest.Data.Population);
                double network = Math.Min(sourceNetwork, Fraction(dest.Data.Internet, dest.Data.Population));
                double jitter = RouteRank(seed, origin.Id, dest.Id) / (double)uint.MaxValue;
                return (Destination: dest, Near: near, Computer: computer, Network: network, Jitter: jitter,
                    Rank: (near ? .40 : 0) + .15 * computer + (online ? .25 * network : 0) + .30 * jitter);
            }).ToArray();
            var anchors = ranked.OrderByDescending(x => x.Rank).ThenBy(x => x.Destination.Id, StringComparer.Ordinal)
                .Take(Math.Min(3, limit)).ToList();
            if (anchors.Count < limit && ranked.OrderBy(x => x.Jitter).ThenBy(x => x.Destination.Id, StringComparer.Ordinal)
                .FirstOrDefault(x => anchors.All(a => a.Destination.Id != x.Destination.Id)) is { Destination.Id: not null } extra)
                anchors.Add(extra);
            int emitted = 0;
            int maxSlices = Math.Max(1, limit / Math.Max(1, anchors.Count));
            foreach (var route in anchors)
            {
                bool linked = online && route.Network >= .025;
                string channel = linked ? "network" : "media-and-social";
                int delay = linked ? 1 : route.Near || year >= 1985 ? 2 : 3;
                foreach (var audience in route.Destination.Audiences.OrderByDescending(a => a.People)
                    .ThenBy(a => a.CohortId, StringComparer.Ordinal).Take(maxSlices))
                {
                    if (emitted++ >= limit) break;
                    yield return new(Key(origin.Id, route.Destination.Id, audience.CohortId, channel), origin.Id,
                        route.Destination.Id, audience.CohortId, channel, delay, .45, route.Near ? .85 : .70,
                        route.Near ? .90 : .65, linked ? .70 + .25 * route.Network : .62,
                        route.Near ? .75 : .62, .42 + .58 * route.Computer);
                }
            }
        }
    }

    private static uint RouteRank(int seed, string origin, string destination)
    {
        // Stable and domain-separated from purchase and opinion draws.
        uint hash = unchecked((uint)seed ^ 2166136261u);
        foreach (char c in Key("genre-route", origin, destination)) hash = unchecked((hash ^ c) * 16777619u);
        return unchecked((hash ^ (hash >> 16)) * 2246822519u);
    }
}
