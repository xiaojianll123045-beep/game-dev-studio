using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public enum NetworkLinkKind { Exchange, Backbone, International }
public enum NetworkBottleneck { None, LastMile, Router, Exchange, Backbone, InternationalGateway }

public sealed record NetworkContentInput(string RegionId, double Downloads, double InteractiveAccounts);
public sealed record NetworkProviderExperience(string ProviderId, string RegionId, InternetAccessKind Kind,
    NetworkBottleneck Bottleneck, double RoundTripMilliseconds, double LastMileMbps, double DownloadMbps,
    double PeakLoadRatio, double InteractiveQuality, double DownloadQuality, double CacheHitShare);
public sealed record NetworkRouteExperience(string LinkId, NetworkLinkKind Kind, double CapacityMbps, double LoadMbps,
    double BaseRoundTripMilliseconds);
public sealed record NetworkInfrastructureMonth(int Month, IReadOnlyList<NetworkProviderExperience> Providers,
    IReadOnlyList<NetworkRouteExperience> Routes)
{
    public NetworkProviderExperience FindProvider(string providerId)
    {
        int left = 0, right = Providers.Count - 1;
        while (left <= right)
        {
            int middle = left + (right - left) / 2;
            var item = Providers[middle];
            int compared = string.CompareOrdinal(item.ProviderId, providerId);
            if (compared == 0) return item;
            if (compared < 0) left = middle + 1;
            else right = middle - 1;
        }
        return null;
    }
}

public static class NetworkInfrastructure
{
    public static double RouterUpgradeMbps(int scale) => InternetEvolution.Router(scale) * 4;
    public static double GatewayUpgradeMbps(int scale) => InternetEvolution.LinkRate(scale) * 4;
    public static double CacheThroughputMbps(int scale) => InternetEvolution.Router(scale);
    public static double CacheStorageGb(int scale) => 16 * InternetEvolution.Lines(scale) / 250;

    internal static decimal MonthlyEquipmentCost(InternetNetwork node) =>
        (node.PrivateConcentratorMbps > 0 ? 350m + 260m * (decimal)Math.Sqrt(node.PrivateConcentratorMbps) : 0m) +
        (node.AddedGatewayMbps > 0 ? 1_000m + 225m * (decimal)Math.Sqrt(node.AddedGatewayMbps) : 0m) +
        (node.CacheThroughputMbps > 0 ? 500m + 170m * (decimal)Math.Sqrt(node.CacheThroughputMbps) + .45m * (decimal)node.CacheStorageGb : 0m);

    internal static NetworkLinkKind Classify(InternetLink link, InternetNetwork a, InternetNetwork b) => a.RegionId != b.RegionId
        ? NetworkLinkKind.International : link.DedicatedBackbone || a.OwnerId == b.OwnerId ? NetworkLinkKind.Backbone : NetworkLinkKind.Exchange;

    // Broad regional centers, with the east Pacific route represented by an approximate great-circle span.
    // Fiber propagation is about 0.01 ms per km round trip. Regional centers hide urban last-mile geography.
    private static double BaseRtt(InternetNetwork a, InternetNetwork b, NetworkLinkKind kind)
    {
        if (kind == NetworkLinkKind.Exchange) return 3;
        if (kind == NetworkLinkKind.Backbone) return 12;
        static (double Lat, double Lon) Center(string region) => region switch
        {
            "NA" => (41, -96), "EU" => (50, 9), "EA" => (35, 128), "AU" => (-28, 140),
            "CAM" => (17, -91), "CAR" => (18, -73), "SAM" => (-15, -57),
            "SEA" => (8, 112), "SAS" => (22, 79), "CAS" => (43, 66), "WAS" => (31, 45),
            "NAF" => (27, 12), "EAF" => (0, 37), "WAF" => (12, -3), "MAF" => (0, 23), "SAF" => (-23, 26),
            _ => (7, 30)
        };
        static double Rad(double degrees) => degrees * Math.PI / 180;
        var from = Center(a.RegionId);
        var to = Center(b.RegionId);
        double chord = Math.Pow(Math.Sin(Rad(to.Lat - from.Lat) / 2), 2) +
            Math.Cos(Rad(from.Lat)) * Math.Cos(Rad(to.Lat)) * Math.Pow(Math.Sin(Rad(to.Lon - from.Lon) / 2), 2);
        return 4 + 127.42 * Math.Asin(Math.Sqrt(Math.Clamp(chord, 0, 1))) * 1.24;
    }

    private sealed class Resource(double capacity, NetworkBottleneck kind)
    {
        public double Capacity { get; } = capacity;
        public NetworkBottleneck Kind { get; } = kind;
        public double Load { get; set; }
        public double Ratio => Load / Capacity;
    }
    private sealed record Hop(string Next, Resource Circuit, double Rtt, bool CrossesRegion);
    private sealed record Path(double Rtt, Resource[] Resources);
    private sealed record Flow(InternetProviderMonth Retail, Resource LastMile, Path Local, Path Foreign,
        double LocalShare, double CacheShare, Resource CacheRouter = null);

    internal static double GatewayCapacity(InternetNetwork node, double installedForeignMbps) =>
        Math.Min(node.RouterMbps, installedForeignMbps * .55 + node.AddedGatewayMbps);

    private static double Positive(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1e12) : 0;

    public static NetworkInfrastructureMonth Measure(InternetState state, InternetEconomyMonth retail,
        IEnumerable<NetworkContentInput> content = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(retail);
        var research = state.Actors.Where(a => a.Kind == InternetActorKind.Research).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var nodes = state.Networks.Where(n => n.Active && n.OpenImplementation && !research.Contains(n.OwnerId))
            .ToDictionary(n => n.Id, StringComparer.Ordinal);
        var hops = nodes.Keys.ToDictionary(id => id, _ => new List<Hop>(), StringComparer.Ordinal);
        var routers = nodes.Values.ToDictionary(n => n.Id, n => new Resource(n.RouterMbps, NetworkBottleneck.Router), StringComparer.Ordinal);
        var links = new List<(string Id, NetworkLinkKind Kind, Resource Resource, double Rtt)>();
        foreach (var link in state.Links.Where(l => l.Active).OrderBy(l => l.Id, StringComparer.Ordinal))
        {
            if (!nodes.TryGetValue(link.A, out var a) || !nodes.TryGetValue(link.B, out var b)) continue;
            var kind = Classify(link, a, b);
            var resource = new Resource(link.Mbps, kind == NetworkLinkKind.Exchange ? NetworkBottleneck.Exchange : NetworkBottleneck.Backbone);
            double rtt = BaseRtt(a, b, kind);
            bool cross = kind == NetworkLinkKind.International;
            hops[a.Id].Add(new(b.Id, resource, rtt, cross));
            hops[b.Id].Add(new(a.Id, resource, rtt, cross));
            links.Add((link.Id, kind, resource, rtt));
        }
        // Existing international circuits include a basic equipped port. Additional border capacity is an explicit order.
        var gateways = nodes.Values.ToDictionary(n => n.Id, n => new Resource(
            Math.Max(.001, GatewayCapacity(n, hops[n.Id].Where(h => h.CrossesRegion).Sum(h => h.Circuit.Capacity))),
            NetworkBottleneck.InternationalGateway), StringComparer.Ordinal);
        var sites = state.Networks.Where(n => n.Active).SelectMany(n => Enum.GetValues<InternetAccessKind>()
            .Where(kind => n.Retail(kind) != null).Select(kind => (Id: n.RetailId(kind), Site: n)))
            .ToDictionary(x => x.Id, x => x.Site, StringComparer.Ordinal);
        var publicSubscribers = retail.Providers.Where(p => p.Kind == InternetAccessKind.Internet)
            .GroupBy(p => p.RegionId).ToDictionary(g => g.Key, g => g.Sum(p => (double)p.Subscribers), StringComparer.Ordinal);
        var demand = (content ?? Enumerable.Empty<NetworkContentInput>()).Where(c => c != null && InternetPolicy.IsRegion(c.RegionId))
            .GroupBy(c => c.RegionId).ToDictionary(g => g.Key, g => (Downloads: g.Sum(c => Positive(c.Downloads)),
                Interactive: g.Sum(c => Positive(c.InteractiveAccounts))), StringComparer.Ordinal);
        var flows = new List<Flow>();
        foreach (var provider in retail.Providers.OrderBy(p => p.ProviderId, StringComparer.Ordinal))
        {
            if (!sites.TryGetValue(provider.ProviderId, out var site)) continue;
            // Residential peak: always-on browsing/control plus content actually served during the previous month.
            double accounts = provider.Subscribers;
            double accessRtt = provider.RetailLineMbps <= .128 ? 110 : provider.RetailLineMbps <= 1.5 ? 35 : 14;
            var lastMile = new Resource(provider.AccessLines * provider.BusyHourMbpsPerAccount, NetworkBottleneck.LastMile);
            if (provider.Kind == InternetAccessKind.Proprietary)
            {
                var privateRouter = new Resource(provider.BackboneMbps, NetworkBottleneck.Router);
                double traffic = accounts * provider.BusyHourMbpsPerAccount * .60;
                lastMile.Load = privateRouter.Load = traffic;
                flows.Add(new(provider, lastMile, new(accessRtt, [privateRouter]), null, 1, 0));
                continue;
            }
            if (!nodes.ContainsKey(site.Id)) continue;
            (var local, var foreign) = RoutesFrom(site, nodes, hops, routers, gateways);
            var uses = demand.GetValueOrDefault(provider.RegionId);
            double providerShare = accounts / Math.Max(1, publicSubscribers.GetValueOrDefault(provider.RegionId));
            // Representative transfer mix per access tier (8/120/1200 MB). Four peak hours/day over 30 days.
            double megabytes = provider.RetailLineMbps <= .128 ? 8 : provider.RetailLineMbps <= 1.5 ? 120 : 1_200;
            double downloadTraffic = uses.Downloads * providerShare * megabytes * 8 / (30 * 4 * 3_600);
            double activeAccounts = Math.Min(accounts, uses.Interactive * providerShare);
            double liveTraffic = activeAccounts * .06 * Math.Min(.3, provider.RetailLineMbps * .5);
            double baseline = accounts * provider.BusyHourMbpsPerAccount * .58;
            // Popular objects can be served locally. Storage and cache egress are both constraints.
            double workingSetGb = 16 + Math.Sqrt(uses.Downloads) * megabytes / 1_000;
            double hitShare = Math.Min(.80, .80 * site.CacheStorageGb / workingSetGb);
            if (downloadTraffic > 0) hitShare = Math.Min(hitShare, site.CacheThroughputMbps / downloadTraffic);
            else hitShare = 0;
            double cached = downloadTraffic * hitShare;
            lastMile.Load = baseline + liveTraffic + downloadTraffic;
            routers[site.Id].Load += cached;
            double remoteLoad = lastMile.Load - cached;
            // Local traffic continues after an international outage. The disconnected share has no route.
            const double localShare = .70;
            Charge(local ?? foreign, remoteLoad * localShare);
            Charge(foreign, remoteLoad * (1 - localShare));
            flows.Add(new(provider, lastMile, AddAccessRtt(local ?? foreign, accessRtt), AddAccessRtt(foreign, accessRtt), localShare, hitShare,
                hitShare > 0 ? routers[site.Id] : null));
        }

        var providers = flows.Select(Experience).ToArray();
        var circuits = links.Select(l => new NetworkRouteExperience(l.Id, l.Kind, l.Resource.Capacity, l.Resource.Load, l.Rtt)).ToArray();
        return new(retail.Month, Array.AsReadOnly(providers), Array.AsReadOnly(circuits));
    }

    private static Path AddAccessRtt(Path path, double accessRtt) => path == null ? null : path with { Rtt = path.Rtt + accessRtt };

    private static void Charge(Path path, double load)
    {
        if (path == null) return;
        foreach (var resource in path.Resources) resource.Load += load;
    }

    private static (Path Local, Path Foreign) RoutesFrom(InternetNetwork site, Dictionary<string, InternetNetwork> nodes,
        Dictionary<string, List<Hop>> hops, Dictionary<string, Resource> routers, Dictionary<string, Resource> gateways)
    {
        var queue = new PriorityQueue<string, (double Score, int Sequence)>();
        var distance = new Dictionary<string, double>(StringComparer.Ordinal) { [site.Id] = 0 };
        var from = new Dictionary<string, (string Prior, Hop Hop)>(StringComparer.Ordinal);
        queue.Enqueue(site.Id, (0, 0));
        int sequence = 1;
        string local = site.WebService ? site.Id : null;
        string foreign = null;
        string localPeer = null, foreignPeer = null;
        while (queue.TryDequeue(out string id, out var priority))
        {
            if (priority.Score != distance[id]) continue;
            var node = nodes[id];
            if (site.RegionId == node.RegionId)
            {
                if (node.WebService) local ??= id;
                if (site.OwnerId != node.OwnerId) localPeer ??= id;
            }
            else
            {
                if (node.WebService) foreign ??= id;
                if (site.OwnerId != node.OwnerId) foreignPeer ??= id;
            }
            if (local != null && foreign != null) break;
            foreach (var hop in hops[id])
            {
                double capacity = Math.Min(hop.Circuit.Capacity, routers[hop.Next].Capacity);
                if (hop.CrossesRegion) capacity = Math.Min(capacity, Math.Min(gateways[id].Capacity, gateways[hop.Next].Capacity));
                // Static route metric uses propagation and slow-link serialization; monthly queues do not cause routing loops.
                double nextDistance = priority.Score + hop.Rtt + 12 / Math.Max(.01, capacity);
                if (distance.TryGetValue(hop.Next, out double old) && old <= nextDistance) continue;
                distance[hop.Next] = nextDistance;
                from[hop.Next] = (id, hop);
                queue.Enqueue(hop.Next, (nextDistance, sequence++));
            }
        }

        Path Read(string id)
        {
            if (id == null) return null;
            var resources = new HashSet<Resource> { routers[id] };
            double rtt = 4;
            while (from.TryGetValue(id, out var step))
            {
                rtt += step.Hop.Rtt;
                resources.Add(routers[step.Prior]);
                resources.Add(step.Hop.Circuit);
                if (step.Hop.CrossesRegion)
                {
                    resources.Add(gateways[step.Prior]);
                    resources.Add(gateways[id]);
                }
                id = step.Prior;
            }
            return new(rtt, resources.ToArray());
        }
        return (Read(local ?? localPeer), Read(foreign ?? foreignPeer));
    }

    private static NetworkProviderExperience Experience(Flow flow)
    {
        var p = flow.Retail;
        var peak = flow.LastMile;
        (double RoundTrip, double Delivery) Read(Path path)
        {
            if (path == null) return (0, 0);
            double ratio = flow.LastMile.Ratio;
            foreach (var resource in path.Resources)
            {
                ratio = Math.Max(ratio, resource.Ratio);
                if (resource.Ratio > peak.Ratio) peak = resource;
            }
            double delivery = 1 / Math.Max(1, ratio);
            // Effective busy-hour throughput per active terminal. Queue proxy is capped for display and quality.
            double queue = 12 * Math.Pow(Math.Clamp((ratio - .55) / .45, 0, 5), 2);
            return (path.Rtt + queue, delivery);
        }
        var local = Read(flow.Local);
        var foreign = Read(flow.Foreign);
        double abroad = 1 - flow.LocalShare;
        double rtt = (local.RoundTrip * flow.LocalShare + foreign.RoundTrip * abroad) /
            Math.Max(.001, (flow.Local == null ? 0 : flow.LocalShare) + (flow.Foreign == null ? 0 : abroad));
        double Quality(double latency, double share) => share * 180 / Math.Max(180, latency);
        double interactive = Math.Clamp(flow.LocalShare * Quality(local.RoundTrip, local.Delivery) + abroad * Quality(foreign.RoundTrip, foreign.Delivery), 0, 1);
        double uncachedDelivery = flow.LocalShare * local.Delivery + abroad * foreign.Delivery;
        double cachedDelivery = Read(flow.CacheRouter == null ? null : new Path(0, [flow.CacheRouter])).Delivery;
        double download = Math.Clamp(flow.CacheShare * cachedDelivery + (1 - flow.CacheShare) * uncachedDelivery, 0, 1);
        return new(p.ProviderId, p.RegionId, p.Kind, peak.Ratio >= .72 ? peak.Kind : NetworkBottleneck.None,
            rtt, p.RetailLineMbps, p.RetailLineMbps * download, peak.Ratio, interactive, download, flow.CacheShare);
    }

    internal static NetworkInfrastructureMonth Normalize(NetworkInfrastructureMonth network, InternetEconomyMonth retail)
    {
        if (network == null) return null; // Older settlements did not record operational network measurements.
        static bool Unit(double v) => double.IsFinite(v) && v is >= 0 and <= 1;
        static bool Finite(double v) => double.IsFinite(v) && v >= 0;
        if (network.Month != retail.Month || network.Providers == null || network.Routes == null ||
            network.Providers.Count != retail.Providers.Count || network.Routes.Count > InternetPolicy.MaxAssets ||
            network.Providers.Any(p => p == null || string.IsNullOrWhiteSpace(p.ProviderId) || !Enum.IsDefined(p.Bottleneck) ||
                !Finite(p.RoundTripMilliseconds) || !Finite(p.LastMileMbps) || !Finite(p.DownloadMbps) || p.DownloadMbps > p.LastMileMbps ||
                !Finite(p.PeakLoadRatio) || !Unit(p.InteractiveQuality) || !Unit(p.DownloadQuality) || !Unit(p.CacheHitShare) ||
                !retail.Providers.Any(row => row.ProviderId == p.ProviderId && row.RegionId == p.RegionId && row.Kind == p.Kind && row.RetailLineMbps == p.LastMileMbps)) ||
            network.Providers.Select(p => p.ProviderId).Distinct(StringComparer.Ordinal).Count() != network.Providers.Count ||
            network.Routes.Any(r => r == null || string.IsNullOrWhiteSpace(r.LinkId) || !Enum.IsDefined(r.Kind) ||
                !Finite(r.CapacityMbps) || r.CapacityMbps <= 0 || !Finite(r.LoadMbps) || !Finite(r.BaseRoundTripMilliseconds)) ||
            network.Routes.Select(r => r.LinkId).Distinct(StringComparer.Ordinal).Count() != network.Routes.Count)
            throw new JsonException("Invalid network infrastructure measurements");
        return new(network.Month, Array.AsReadOnly(network.Providers.OrderBy(p => p.ProviderId, StringComparer.Ordinal).ToArray()), Array.AsReadOnly(network.Routes.ToArray()));
    }
}
