using System;
using System.Collections.Generic;
using System.Linq;
using static InternetPolicy;

public static class InternetEvolution
{
    internal const int MaxScale = 5;
    private const int MaxWork = 2_000;
    private const int AssetLimit = 128;

    private static bool Key(string value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 350;
    private static bool Mbps(double value) => double.IsFinite(value) && value > 0 && value <= MaxMbps;
    private static bool OptionalMbps(double value) => value == 0 || Mbps(value);
    private static bool ProjectAction(InternetAction action) => action is not (InternetAction.PauseAsset or InternetAction.ResumeAsset
        or InternetAction.CancelOrder or InternetAction.PauseRetailAccess or InternetAction.ResumeRetailAccess);
    private static bool OrderShape(InternetOrder o) => o != null && Enum.IsDefined(o.Action) && Enum.IsDefined(o.Kind)
        && o.Scale is >= 1 and <= MaxScale && (o.TargetNetworkId == null || Key(o.TargetNetworkId)) && (o.Action switch
        {
            InternetAction.PublishOpenProtocol or InternetAction.CancelOrder => o.RegionId == null && o.TargetNetworkId == null,
            InternetAction.PauseAsset or InternetAction.ResumeAsset => o.RegionId == null ? o.TargetNetworkId != null : IsRegion(o.RegionId),
            InternetAction.PauseRetailAccess or InternetAction.ResumeRetailAccess => IsRegion(o.RegionId) && o.TargetNetworkId == null && o.Scale == 1,
            InternetAction.PeerOpen or InternetAction.BuildBackbone => IsRegion(o.RegionId) && o.TargetNetworkId != null,
            _ => IsRegion(o.RegionId) && o.TargetNetworkId == null,
        });

    public static bool ValidateSaved(InternetState s)
    {
        if (s == null || s.SchemaVersion != 1 || s.LastMonthIndex < -1 || s.OpenProtocolProgress < 0 || s.OpenProtocolProgress > OpenStandardWork
            || s.WebProgress < 0 || s.WebProgress > WebStandardWork || s.Actors == null || s.Networks == null || s.Links == null || s.Projects == null
            || s.Actors.Count > AssetLimit || s.Networks.Count > MaxAssets || s.Links.Count > MaxAssets || s.Projects.Count > AssetLimit + 1) return false;
        var owners = new HashSet<string>(StringComparer.Ordinal) { PlayerId };
        foreach (var a in s.Actors)
            if (a == null || !Key(a.Id) || !owners.Add(a.Id) || !Enum.IsDefined(a.Kind) || !IsRegion(a.HomeRegionId)
                || a.Engineers is < 0 or > 2_000 || a.Cash is < 0 or > MaxBudget || a.MonthlyFunding is < 0 or > MaxBudget
                || (a.Capabilities & ~AllCapabilities) != 0) return false;
        if (s.OpenProtocolEditorId != null && (s.OpenProtocolProgress < OpenStandardWork || !owners.Contains(s.OpenProtocolEditorId))) return false;
        if (s.WebProgress > 0 && s.OpenProtocolProgress < OpenStandardWork
            || !double.IsFinite(s.PlayerStandardEngineerMonths) || s.PlayerStandardEngineerMonths is < 0 or > OpenStandardWork) return false;
        var occupied = new HashSet<(string, string)>();
        var nodes = new Dictionary<string, InternetNetwork>(StringComparer.Ordinal);
        var retailIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in s.Networks)
            if (n == null || !Key(n.Id) || !nodes.TryAdd(n.Id, n) || !owners.Contains(n.OwnerId) || !IsRegion(n.RegionId) || !occupied.Add((n.OwnerId, n.RegionId))
                || !Mbps(n.RouterMbps) || !Mbps(n.RetailLineMbps) || !Enum.IsDefined(n.Kind) || n.AccessLines is < 0 or > MaxLines
                || !retailIds.Add(n.Id) || n.SecondaryAccess != null && !retailIds.Add(n.Id + "/retail")
                || n.SecondaryAccess is { } plant && (n.AccessLines == 0 || !Enum.IsDefined(plant.Kind) || plant.Kind == n.Kind
                    || plant.Lines is <= 0 or > MaxLines || !Mbps(plant.LineMbps))
                || !OptionalMbps(n.PrivateConcentratorMbps) || !OptionalMbps(n.AddedGatewayMbps) || !OptionalMbps(n.CacheThroughputMbps) || !OptionalMbps(n.CacheStorageGb)
                || (n.CacheThroughputMbps == 0) != (n.CacheStorageGb == 0)
                || n.OpenImplementation && s.OpenProtocolProgress < OpenStandardWork
                || n.WebService && (!n.OpenImplementation || s.WebProgress < WebStandardWork)) return false;
        var pairs = new HashSet<(string, string)>();
        var assetIds = new HashSet<string>(nodes.Keys, StringComparer.Ordinal);
        foreach (var l in s.Links)
            if (l == null || !Key(l.Id) || !assetIds.Add(l.Id) || !owners.Contains(l.OwnerId) || !Mbps(l.Mbps)
                || !Key(l.A) || !Key(l.B) || !nodes.TryGetValue(l.A, out var a) || !nodes.TryGetValue(l.B, out var b)
                || l.A == l.B || !a.OpenImplementation || !b.OpenImplementation
                || !pairs.Add(string.CompareOrdinal(l.A, l.B) < 0 ? (l.A, l.B) : (l.B, l.A))) return false;
        var employed = new HashSet<string>(StringComparer.Ordinal);
        return s.Projects.All(p => p != null && owners.Contains(p.OwnerId) && employed.Add(p.OwnerId) && OrderShape(p.Order)
            && ProjectAction(p.Order.Action) && p.RemainingEngineerMonths is > 0 and <= MaxWork);
    }

    public static InternetState Normalize(InternetState s)
    {
        if (s == null) return new InternetState();
        if (!ValidateSaved(s)) throw new ArgumentException("Invalid internet world snapshot.", nameof(s));
        return new InternetState
        {
            LastMonthIndex = s.LastMonthIndex, OpenProtocolProgress = s.OpenProtocolProgress,
            OpenProtocolEditorId = s.OpenProtocolEditorId, WebProgress = s.WebProgress,
            PlayerStandardEngineerMonths = s.PlayerStandardEngineerMonths,
            Actors = s.Actors.OrderBy(a => a.Id, StringComparer.Ordinal).ToList(),
            Networks = s.Networks.OrderBy(n => n.Id, StringComparer.Ordinal).ToList(),
            Links = s.Links.OrderBy(l => l.Id, StringComparer.Ordinal).ToList(),
            Projects = s.Projects.OrderBy(p => p.OwnerId, StringComparer.Ordinal).ToList(),
        };
    }

    private static InternetNetwork Find(InternetState s, string owner, string region) =>
        s.Networks.Find(n => n.OwnerId == owner && n.RegionId == region);
    private static InternetNetwork Find(InternetState s, string id) => s.Networks.Find(n => n.Id == id);
    private static InternetLink LinkBetween(InternetState s, string a, string b) =>
        s.Links.Find(l => l.A == a && l.B == b || l.A == b && l.B == a);
    private static InternetProject Work(InternetState s, string owner) => s.Projects.Find(p => p.OwnerId == owner);
    internal static int Lines(int scale) => 250 * (1 << ((scale - 1) * 2));
    internal static double Router(int scale) => 1.544 * (1 << ((scale - 1) * 2));
    internal static double LinkRate(int scale) => .512 * (1 << ((scale - 1) * 2));
    private static double RetailRate(int scale) => scale <= 2 ? .056 : scale == 3 ? .128 : scale == 4 ? 1.5 : 8;
    private static decimal CashBound(decimal money) => Math.Clamp(money, 0, MaxBudget);

    private sealed class Topology
    {
        private readonly Dictionary<string, InternetNetwork> _nodes;
        private readonly Dictionary<string, List<(string Neighbor, InternetLink Link)>> _edges;
        private readonly Dictionary<string, HashSet<string>> _components = new(StringComparer.Ordinal);
        private readonly HashSet<string> _research;
        private readonly Dictionary<string, double> _gateways;

        public Topology(InternetState s)
        {
            _nodes = s.Networks.Where(n => n.Active && n.OpenImplementation).ToDictionary(n => n.Id, StringComparer.Ordinal);
            _edges = _nodes.Keys.ToDictionary(k => k, _ => new List<(string, InternetLink)>(), StringComparer.Ordinal);
            _research = s.Actors.Where(a => a.Kind == InternetActorKind.Research).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var l in s.Links.OrderBy(l => l.Id, StringComparer.Ordinal))
                if (l.Active && _nodes.ContainsKey(l.A) && _nodes.ContainsKey(l.B))
                { _edges[l.A].Add((l.B, l)); _edges[l.B].Add((l.A, l)); }
            _gateways = _nodes.Values.ToDictionary(n => n.Id, n => NetworkInfrastructure.GatewayCapacity(n,
                _edges[n.Id].Where(edge => _nodes[edge.Neighbor].RegionId != n.RegionId && !IsResearch(_nodes[edge.Neighbor].OwnerId))
                    .Sum(edge => edge.Link.Mbps)), StringComparer.Ordinal);
        }

        public bool IsResearch(string owner) => _research.Contains(owner);

        private IEnumerable<string> Component(string id, bool commercial)
        {
            if (!_nodes.TryGetValue(id, out var root) || commercial && IsResearch(root.OwnerId)) return Array.Empty<string>();
            if (!commercial && _components.TryGetValue(id, out var cached)) return cached;
            var seen = new HashSet<string>(StringComparer.Ordinal) { id };
            var pending = new Queue<string>();
            pending.Enqueue(id);
            while (pending.Count > 0)
                foreach (var edge in _edges[pending.Dequeue()])
                    if ((!commercial || !IsResearch(_nodes[edge.Neighbor].OwnerId)) && seen.Add(edge.Neighbor)) pending.Enqueue(edge.Neighbor);
            if (!commercial) foreach (var node in seen) _components[node] = seen;
            return seen;
        }

        public bool Peer(InternetNetwork n, bool commercial) => Component(n.Id, commercial).Any(id => _nodes[id].OwnerId != n.OwnerId);
        public bool Web(InternetNetwork n) => Component(n.Id, true).Any(id => _nodes[id].WebService);
        public double NetworkEffect(InternetNetwork n)
        {
            var nodes = Component(n.Id, true).Select(id => _nodes[id]).ToArray();
            int operators = nodes.Select(other => other.OwnerId).Distinct().Count();
            int regions = nodes.Select(other => other.RegionId).Distinct().Count();
            int services = nodes.Count(other => other.WebService);
            return Math.Clamp((operators - 1) * .11 + (regions - 1) * .12 + services * .07, 0, 1);
        }

        // Widest path to a network in the component with another owner. Every hop and router
        // is accounted for again when physically dividing the shared resource among offers.
        public List<(string Id, double Mbps)> Route(InternetNetwork root)
        {
            if (!_nodes.ContainsKey(root.Id) || IsResearch(root.OwnerId)) return new();
            var widest = new Dictionary<string, double>(StringComparer.Ordinal) { [root.Id] = root.RouterMbps };
            var previous = new Dictionary<string, (string Neighbor, InternetLink Link)>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            string destination = null;
            while (true)
            {
                string here = widest.Where(p => !visited.Contains(p.Key)).OrderByDescending(p => p.Value)
                    .ThenBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key).FirstOrDefault();
                if (here == null) break;
                visited.Add(here);
                if (_nodes[here].OwnerId != root.OwnerId) { destination = here; break; }
                foreach (var (neighbor, link) in _edges[here])
                {
                    if (visited.Contains(neighbor) || IsResearch(_nodes[neighbor].OwnerId)) continue;
                    double rate = Math.Min(widest[here], Math.Min(link.Mbps, _nodes[neighbor].RouterMbps));
                    if (_nodes[here].RegionId != _nodes[neighbor].RegionId)
                        rate = Math.Min(rate, Math.Min(_gateways[here], _gateways[neighbor]));
                    if (widest.TryGetValue(neighbor, out double old) && old >= rate) continue;
                    widest[neighbor] = rate;
                    previous[neighbor] = (here, link);
                }
            }
            var route = new Dictionary<string, double>(StringComparer.Ordinal);
            while (destination != null)
            {
                route["router:" + destination] = _nodes[destination].RouterMbps;
                if (!previous.TryGetValue(destination, out var step)) break;
                route["link:" + step.Link.Id] = step.Link.Mbps;
                if (_nodes[destination].RegionId != _nodes[step.Neighbor].RegionId)
                {
                    route["gateway:" + destination] = _gateways[destination];
                    route["gateway:" + step.Neighbor] = _gateways[step.Neighbor];
                }
                destination = step.Neighbor;
            }
            return route.Select(r => (r.Key, r.Value)).ToList();
        }
    }

    public static IReadOnlyList<InternetAccessOffer> GetAccessOffers(InternetState state)
    {
        if (state == null) return Array.Empty<InternetAccessOffer>();
        var graph = new Topology(state);
        var candidates = new List<(InternetNetwork Network, InternetRetailPlant Plant, List<(string Id, double Mbps)> Route)>();
        var users = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var n in state.Networks.Where(n => n.Active).OrderBy(n => n.Id, StringComparer.Ordinal))
        {
            if (graph.IsResearch(n.OwnerId)) continue;
            foreach (var kind in Enum.GetValues<InternetAccessKind>())
            {
                if (n.Retail(kind) is not { Suspended: false } plant) continue;
                // Private service has its own access concentrator and never shares an open transit circuit.
                var path = kind == InternetAccessKind.Internet ? graph.Route(n) : new() { ("private:" + n.Id, PrivateCapacity(n)) };
                if (path.Count == 0) continue;
                candidates.Add((n, plant, path));
                foreach (var resource in path) users[resource.Id] = users.GetValueOrDefault(resource.Id) + 1;
            }
        }
        return candidates.Select(c =>
        {
            var (n, plant, route) = c;
            bool internet = plant.Kind == InternetAccessKind.Internet;
            return new InternetAccessOffer(n.RetailId(plant.Kind), n.OwnerId, n.RegionId, plant.Kind, plant.Lines,
                route.Min(p => p.Mbps / users[p.Id]), internet && graph.Web(n), internet ? graph.NetworkEffect(n) : 0)
            {
                RetailLineMbps = plant.LineMbps,
                BusyHourMbpsPerAccount = BusyHourRate(plant.LineMbps),
            };
        }).ToArray();
    }

    private static double PrivateCapacity(InternetNetwork node) => node.PrivateConcentratorMbps > 0 ? node.PrivateConcentratorMbps : node.RouterMbps;
    private static InternetNetwork WithPublicRouter(InternetNetwork node, double capacity) => node with
    {
        RouterMbps = capacity,
        PrivateConcentratorMbps = node.Retail(InternetAccessKind.Proprietary) == null ? 0 : PrivateCapacity(node),
    };

    private static double BusyHourRate(double lineMbps) => lineMbps <= .128 ? .003 : lineMbps <= 1.5 ? .016 : .048;

    public static InternetStatus GetStatus(InternetState state)
    {
        var s = state ?? new InternetState();
        var graph = new Topology(s);
        var joined = s.Networks.Where(n => graph.Peer(n, false)).ToArray();
        var offers = GetAccessOffers(s);
        return new(s.OpenProtocolProgress >= OpenStandardWork, s.OpenProtocolProgress,
            s.Networks.Where(n => n.OpenImplementation).Select(n => n.OwnerId).Distinct().Count(), joined.Length,
            joined.Select(n => n.RegionId).Distinct().Count(), s.WebProgress >= WebStandardWork,
            joined.Count(n => n.WebService), offers.Count(o => o.Kind == InternetAccessKind.Internet),
            offers.Count(o => o.Kind == InternetAccessKind.Proprietary), Infrastructure(s, PlayerId, offers), Work(s, PlayerId));
    }

    private static decimal Infrastructure(InternetState s, string owner, IReadOnlyList<InternetAccessOffer> offers) =>
        s.Networks.Where(n => n.OwnerId == owner && n.Active).Sum(n => NetworkOpex(n) + Enum.GetValues<InternetAccessKind>()
            .Where(kind => n.Retail(kind) is { Suspended: false } && !offers.Any(o => o.ProviderId == n.RetailId(kind)))
            .Sum(kind => StandbyOpex(n.Retail(kind))))
        + s.Links.Where(l => l.OwnerId == owner).Sum(LinkOpex);

    private static InternetBlock Partner(InternetState s, InternetNetwork from, InternetNetwork to, InternetAction action)
    {
        if (to == null || !to.Active) return InternetBlock.NeedNetwork;
        if (from.Id == to.Id || action == InternetAction.PeerOpen && from.OwnerId == to.OwnerId) return InternetBlock.NeedIndependentPeer;
        if (action == InternetAction.PeerOpen && from.RegionId != to.RegionId) return InternetBlock.InvalidOrder;
        if (!from.OpenImplementation || !to.OpenImplementation) return InternetBlock.NeedImplementation;
        if (from.OwnerId == to.OwnerId) return InternetBlock.None;
        // Other companies cannot make the player's network a transit hub without a player order.
        if (to.OwnerId == PlayerId) return InternetBlock.PartnerDeclined;
        var partner = s.Actors.Find(a => a.Id == to.OwnerId);
        if (partner == null || partner.Engineers <= 0 || partner.Cash < 4_000) return InternetBlock.PartnerDeclined;
        return InternetBlock.None;
    }

    private static bool HasInternationalLink(InternetState s, InternetNetwork node) => s.Links.Any(link => link.Active &&
        (link.A == node.Id && Find(s, link.B) is { Active: true } b && b.RegionId != node.RegionId ||
         link.B == node.Id && Find(s, link.A) is { Active: true } a && a.RegionId != node.RegionId));

    // Physical/project eligibility is shared between preview, command validation, and monthly work.
    private static InternetQuote Plan(InternetState s, string owner, InternetOrder o, InternetCapability capabilities)
    {
        if (!OrderShape(o)) return new(InternetBlock.InvalidOrder);
        var n = Find(s, owner, o.RegionId);
        var target = Find(s, o.TargetNetworkId);
        var blocked = InternetBlock.None;
        decimal capex = 0m;
        int work = 0;
        InternetCapability tech = InternetCapability.None;
        switch (o.Action)
        {
            case InternetAction.CancelOrder:
                return new(Work(s, owner) != null ? InternetBlock.None : InternetBlock.NothingToManage);
            case InternetAction.PauseAsset:
            case InternetAction.ResumeAsset:
            {
                var link = s.Links.Find(l => l.OwnerId == owner && l.Id == o.TargetNetworkId);
                var node = o.TargetNetworkId == null ? n : target?.OwnerId == owner ? target : null;
                bool desired = o.Action == InternetAction.ResumeAsset;
                if (link != null) return new(link.Active == desired ? InternetBlock.NothingToManage : InternetBlock.None);
                return new(node == null || node.Active == desired && !(desired && node.AccessSuspended) ? InternetBlock.NothingToManage : InternetBlock.None);
            }
            case InternetAction.PauseRetailAccess:
            case InternetAction.ResumeRetailAccess:
                return new(n is not { Active: true } || n.Retail(o.Kind) is not { } retail ||
                    retail.Suspended == (o.Action == InternetAction.PauseRetailAccess) ? InternetBlock.NothingToManage : InternetBlock.None);
            case InternetAction.PublishOpenProtocol:
                tech = InternetCapability.Internetworking;
                capex = 49_000m;
                // Public research already completed by institutions reduces the remaining work.
                work = Math.Max(1, OpenStandardWork - s.OpenProtocolProgress);
                if (s.OpenProtocolProgress >= OpenStandardWork) blocked = InternetBlock.AlreadyExists;
                break;
            case InternetAction.BuildLocal:
                tech = InternetCapability.LocalNetworking;
                capex = 21_000m + 9_000m * (decimal)Router(o.Scale);
                work = 8 + 5 * o.Scale;
                if (n != null) blocked = InternetBlock.AlreadyExists;
                else if (s.Networks.Count >= MaxAssets) blocked = InternetBlock.AtCapacity;
                break;
            case InternetAction.ImplementOpen:
                tech = InternetCapability.Internetworking;
                capex = 19_000m; work = 22;
                if (s.OpenProtocolProgress < OpenStandardWork) blocked = InternetBlock.NeedStandard;
                else if (n is not { Active: true }) blocked = InternetBlock.NeedNetwork;
                else if (n.OpenImplementation) blocked = InternetBlock.AlreadyExists;
                break;
            case InternetAction.PeerOpen:
            case InternetAction.BuildBackbone:
            {
                tech = InternetCapability.Routing;
                bool backbone = o.Action == InternetAction.BuildBackbone;
                bool cross = n?.RegionId != target?.RegionId;
                capex = (backbone ? cross ? 59_000m : 34_000m : 9_000m) + (backbone ? 3_100m : 900m) * (decimal)LinkRate(o.Scale);
                work = (backbone ? cross ? 27 : 18 : 8) + 4 * o.Scale;
                if (n is not { Active: true }) blocked = InternetBlock.NeedNetwork;
                else
                {
                    blocked = Partner(s, n, target, o.Action);
                    if (blocked == InternetBlock.None)
                    {
                        var current = LinkBetween(s, n.Id, target.Id);
                        if (current != null && (!backbone || current.OwnerId != owner || !current.Active)) blocked = InternetBlock.AlreadyExists;
                        else if (current != null && current.Mbps + LinkRate(o.Scale) > MaxMbps || current == null && s.Links.Count >= MaxAssets) blocked = InternetBlock.AtCapacity;
                    }
                }
                break;
            }
            case InternetAction.LaunchAccess:
            case InternetAction.ExpandAccess:
            {
                tech = InternetCapability.Access;
                bool launch = o.Action == InternetAction.LaunchAccess;
                int lines = Lines(o.Scale);
                capex = 12_000m + (o.Kind == InternetAccessKind.Internet ? 40m : 30m) * lines;
                work = 10 + 7 * o.Scale;
                if (n is not { Active: true }) blocked = InternetBlock.NeedNetwork;
                else if (IsResearch(s, owner)) blocked = InternetBlock.InvalidOrder;
                else if (launch && n.Retail(o.Kind) != null) blocked = InternetBlock.AlreadyExists;
                else if (!launch && n.Retail(o.Kind) == null) blocked = InternetBlock.NothingToManage;
                else if (!launch && lines > MaxLines - n.Retail(o.Kind).Lines) blocked = InternetBlock.AtCapacity;
                else if (o.Kind == InternetAccessKind.Internet && !new Topology(s).Peer(n, true)) blocked = InternetBlock.NeedInterconnection;
                break;
            }
            case InternetAction.UpgradeRouter:
            case InternetAction.ExpandInternationalGateway:
            case InternetAction.DeployCache:
            {
                tech = o.Action == InternetAction.DeployCache ? InternetCapability.Web : InternetCapability.Routing;
                double capacity = o.Action switch
                {
                    InternetAction.UpgradeRouter => NetworkInfrastructure.RouterUpgradeMbps(o.Scale),
                    InternetAction.ExpandInternationalGateway => NetworkInfrastructure.GatewayUpgradeMbps(o.Scale),
                    _ => NetworkInfrastructure.CacheThroughputMbps(o.Scale),
                };
                capex = o.Action switch
                {
                    InternetAction.UpgradeRouter => 16_000m + 2_400m * (decimal)capacity,
                    InternetAction.ExpandInternationalGateway => 42_000m + 3_600m * (decimal)capacity,
                    _ => 24_000m + 1_650m * (decimal)capacity + 35m * (decimal)NetworkInfrastructure.CacheStorageGb(o.Scale),
                };
                work = 14 + o.Scale * 6;
                if (n is not { Active: true }) blocked = InternetBlock.NeedNetwork;
                else if (!n.OpenImplementation) blocked = InternetBlock.NeedImplementation;
                else if (o.Action == InternetAction.ExpandInternationalGateway && !HasInternationalLink(s, n)) blocked = InternetBlock.NeedInterconnection;
                else if (o.Action == InternetAction.DeployCache && s.WebProgress < WebStandardWork) blocked = InternetBlock.NeedWebSpec;
                else if ((o.Action == InternetAction.UpgradeRouter ? n.RouterMbps : o.Action == InternetAction.ExpandInternationalGateway
                            ? n.AddedGatewayMbps : n.CacheThroughputMbps) + capacity > MaxMbps ||
                        o.Action == InternetAction.DeployCache && n.CacheStorageGb + NetworkInfrastructure.CacheStorageGb(o.Scale) > MaxMbps)
                    blocked = InternetBlock.AtCapacity;
                break;
            }
            case InternetAction.LaunchWeb:
                tech = InternetCapability.Web;
                capex = 28_000m; work = 32;
                if (n is not { Active: true }) blocked = InternetBlock.NeedNetwork;
                else if (n.WebService) blocked = InternetBlock.AlreadyExists;
                else if (!new Topology(s).Peer(n, !IsResearch(s, owner))) blocked = InternetBlock.NeedInterconnection;
                // Until a public specification exists, a player's deployment includes a standards prototype.
                else if (s.WebProgress < WebStandardWork) { capex += 31_000m; work += 64; }
                break;
            default:
                return new(InternetBlock.InvalidOrder);
        }
        if ((capabilities & tech) != tech) return new(InternetBlock.MissingTechnology, capex, 0m, work, tech);
        return new(blocked, capex, 0m, work, tech);
    }

    public static InternetQuote Quote(InternetState state, InternetOrder order, InternetMonthInput input)
    {
        var s = state ?? new InternetState();
        if (input == null || !OrderShape(order)) return new(InternetBlock.InvalidOrder);
        var quote = Plan(s, PlayerId, order, input.PlayerCapabilities);
        if (!quote.Allowed) return quote;
        if (order.Action == InternetAction.CancelOrder) return quote;
        var completed = ProjectedState(s, order);
        quote = quote with { ProjectedInfrastructureOpex = Infrastructure(completed, PlayerId, GetAccessOffers(completed)) };
        if (order.Action is InternetAction.PauseAsset or InternetAction.PauseRetailAccess) return quote;
        var target = s;
        if (!ProjectAction(order.Action)) target = completed;
        quote = quote with { MonthlyInfrastructureOpex = Infrastructure(target, PlayerId, GetAccessOffers(target)) };
        if (ProjectAction(order.Action) && Work(s, PlayerId) != null) return quote with { Block = InternetBlock.Busy };
        if (ProjectAction(order.Action) && (!double.IsFinite(input.PlayerEngineers) || input.PlayerEngineers <= 0)) return quote with { Block = InternetBlock.NeedEngineers };
        return CashBound(input.PlayerCash) < quote.Reserve ? quote with { Block = InternetBlock.InsufficientCash } : quote;
    }

    public static bool TryQueue(InternetState state, InternetOrder order, InternetMonthInput input, out InternetState next, out InternetQuote quote)
    {
        quote = Quote(state, order, input);
        next = state;
        if (!quote.Allowed) return false;
        next = Normalize(state);
        switch (order.Action)
        {
            case InternetAction.CancelOrder: next.Projects.RemoveAll(p => p.OwnerId == PlayerId); break;
            case InternetAction.PauseAsset: SetAsset(next, PlayerId, order, false); break;
            case InternetAction.ResumeAsset: SetAsset(next, PlayerId, order, true); break;
            case InternetAction.PauseRetailAccess: SetRetail(next, PlayerId, order, false); break;
            case InternetAction.ResumeRetailAccess: SetRetail(next, PlayerId, order, true); break;
            default: next.Projects.Add(new(PlayerId, order, quote.EngineerMonths, false)); break;
        }
        return true;
    }

    internal static InternetState ProjectedState(InternetState state, InternetOrder order)
    {
        var next = Normalize(state);
        switch (order.Action)
        {
            case InternetAction.PauseAsset: SetAsset(next, PlayerId, order, false); break;
            case InternetAction.ResumeAsset: SetAsset(next, PlayerId, order, true); break;
            case InternetAction.PauseRetailAccess: SetRetail(next, PlayerId, order, false); break;
            case InternetAction.ResumeRetailAccess: SetRetail(next, PlayerId, order, true); break;
            case InternetAction.CancelOrder: break;
            default: Finish(next, PlayerId, order); break;
        }
        return next;
    }

    private static void SetRetail(InternetState state, string owner, InternetOrder order, bool active)
    {
        var node = Find(state, owner, order.RegionId);
        var plant = node.Retail(order.Kind);
        state.Networks[state.Networks.IndexOf(node)] = node.WithRetail(plant with { Suspended = !active });
    }

    private static void SetAsset(InternetState s, string owner, InternetOrder o, bool active)
    {
        var n = o.TargetNetworkId == null ? Find(s, owner, o.RegionId) : Find(s, o.TargetNetworkId);
        if (n?.OwnerId == owner) s.Networks[s.Networks.IndexOf(n)] = n with { Active = active, AccessSuspended = !active && n.AccessSuspended };
        else
        {
            var l = s.Links.Find(l => l.OwnerId == owner && l.Id == o.TargetNetworkId);
            if (l != null) s.Links[s.Links.IndexOf(l)] = l with { Active = active };
        }
    }

    private static void Finish(InternetState s, string owner, InternetOrder o)
    {
        var n = Find(s, owner, o.RegionId);
        InternetNetwork update = n;
        switch (o.Action)
        {
            case InternetAction.PublishOpenProtocol:
                s.OpenProtocolProgress = OpenStandardWork;
                s.OpenProtocolEditorId = owner;
                break;
            case InternetAction.BuildLocal:
            {
                string id = NetworkId(owner, o.RegionId);
                for (int suffix = 2; Find(s, id) != null; suffix++) id = NetworkId(owner, o.RegionId) + "/" + suffix;
                s.Networks.Add(new(id, owner, o.RegionId, Router(o.Scale), o.Kind));
                break;
            }
            case InternetAction.ImplementOpen: update = n with { OpenImplementation = true }; break;
            case InternetAction.PeerOpen:
            case InternetAction.BuildBackbone:
            {
                var prior = LinkBetween(s, n.Id, o.TargetNetworkId);
                bool backbone = o.Action == InternetAction.BuildBackbone;
                if (prior == null)
                    s.Links.Add(new(LinkId(n.Id, o.TargetNetworkId), owner, n.Id, o.TargetNetworkId, LinkRate(o.Scale)) { DedicatedBackbone = backbone });
                else s.Links[s.Links.IndexOf(prior)] = prior with { Mbps = prior.Mbps + LinkRate(o.Scale), DedicatedBackbone = prior.DedicatedBackbone || backbone };
                // Port upgrades are included in backbone work, so a small experimental router need not strand the upgrade.
                if (o.Action == InternetAction.BuildBackbone)
                {
                    double rate = (prior?.Mbps ?? 0) + LinkRate(o.Scale);
                    update = WithPublicRouter(n, Math.Max(n.RouterMbps, rate));
                    var other = Find(s, o.TargetNetworkId);
                    s.Networks[s.Networks.IndexOf(other)] = WithPublicRouter(other, Math.Max(other.RouterMbps, rate));
                }
                break;
            }
            case InternetAction.LaunchAccess:
                update = n.WithRetail(new(o.Kind, Lines(o.Scale), RetailRate(o.Scale)));
                if (o.Kind == InternetAccessKind.Proprietary)
                    update = update with { PrivateConcentratorMbps = Math.Max(BusyHourRate(RetailRate(o.Scale)) * Lines(o.Scale), Router(o.Scale)) };
                else if (n.Retail(InternetAccessKind.Proprietary) != null && n.PrivateConcentratorMbps == 0)
                    update = update with { PrivateConcentratorMbps = n.RouterMbps };
                break;
            case InternetAction.ExpandAccess:
            {
                var plant = n.Retail(o.Kind);
                update = n.WithRetail(plant with { Lines = plant.Lines + Lines(o.Scale), LineMbps = Math.Max(plant.LineMbps, RetailRate(o.Scale)) });
                if (o.Kind == InternetAccessKind.Proprietary)
                    update = update with { PrivateConcentratorMbps = Math.Min(MaxMbps, PrivateCapacity(n) + Router(o.Scale)) };
                break;
            }
            case InternetAction.UpgradeRouter:
                update = WithPublicRouter(n, n.RouterMbps + NetworkInfrastructure.RouterUpgradeMbps(o.Scale));
                break;
            case InternetAction.ExpandInternationalGateway:
                update = n with { AddedGatewayMbps = n.AddedGatewayMbps + NetworkInfrastructure.GatewayUpgradeMbps(o.Scale) };
                break;
            case InternetAction.DeployCache:
                update = n with { CacheThroughputMbps = n.CacheThroughputMbps + NetworkInfrastructure.CacheThroughputMbps(o.Scale),
                    CacheStorageGb = n.CacheStorageGb + NetworkInfrastructure.CacheStorageGb(o.Scale) };
                break;
            case InternetAction.LaunchWeb:
                s.WebProgress = WebStandardWork;
                update = n with { WebService = true };
                break;
        }
        if (n != null && update != n) s.Networks[s.Networks.IndexOf(n)] = update;
    }

    private static decimal StepWork(InternetState s, string owner, InternetCapability caps, double engineers, decimal cash)
    {
        var p = Work(s, owner);
        if (p == null || engineers <= 0) return 0m;
        var plan = Plan(s, owner, p.Order, caps);
        if (!plan.Allowed)
        {
            // A rival may have finished the same standard or laid the same physical route first.
            // Structural changes terminate a stale plan; temporary cash, skill and access outages can recover.
            if (plan.Block is InternetBlock.AlreadyExists or InternetBlock.AtCapacity or InternetBlock.NeedIndependentPeer or InternetBlock.InvalidOrder)
                s.Projects.Remove(p);
            return 0m;
        }
        decimal debit = p.Paid ? 0m : plan.Capex;
        if (debit > cash) return 0m;
        double outstanding = Math.Min(p.RemainingEngineerMonths, plan.EngineerMonths);
        double remaining = outstanding - engineers;
        if (p.Order.Action == InternetAction.PublishOpenProtocol)
        {
            double contribution = Math.Min(outstanding, engineers);
            if (owner == PlayerId)
            {
                double accumulated = s.PlayerStandardEngineerMonths + contribution;
                // Whole research increments are public immediately; fractions carry to the next staffed month.
                int publicWork = (int)Math.Floor(accumulated + 1e-8) - (int)Math.Floor(s.PlayerStandardEngineerMonths + 1e-8);
                s.OpenProtocolProgress = Math.Min(OpenStandardWork, s.OpenProtocolProgress + publicWork);
                s.PlayerStandardEngineerMonths = Math.Min(OpenStandardWork, accumulated);
            }
        }
        if (remaining <= 1e-8)
        {
            Finish(s, owner, p.Order);
            s.Projects.Remove(p);
        }
        else s.Projects[s.Projects.IndexOf(p)] = p with { Paid = true, RemainingEngineerMonths = remaining };
        return debit;
    }

    private static decimal Maintain(InternetState s, string owner, decimal cash)
    {
        // Keep local equipment alive before long-haul links. Access is settled after the market clears. Obsolete or
        // unfunded player assets stay offline until explicitly resumed; actors may revive theirs.
        decimal spend = 0m;
        foreach (var n in s.Networks.Where(n => n.OwnerId == owner && n.Active).OrderBy(n => n.Id, StringComparer.Ordinal).ToArray())
        {
            decimal fee = NetworkOpex(n);
            if (fee <= cash - spend) spend += fee;
            else s.Networks[s.Networks.IndexOf(n)] = n with { Active = false };
        }
        foreach (var l in s.Links.Where(l => l.OwnerId == owner && l.Active).OrderBy(l => l.Id, StringComparer.Ordinal).ToArray())
        {
            decimal fee = LinkOpex(l);
            if (fee <= cash - spend) spend += fee;
            else s.Links[s.Links.IndexOf(l)] = l with { Active = false };
        }
        return spend;
    }

    public static InternetMonthResult Advance(InternetState state, InternetMonthInput input,
        Func<InternetState, decimal, InternetEconomyMonth> clearRetail = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.MonthIndex < 0) throw new ArgumentOutOfRangeException(nameof(input));
        var s = Normalize(state);
        if (input.MonthIndex <= s.LastMonthIndex) return new(s, 0m, 0m);
        if ((long)input.MonthIndex != (long)s.LastMonthIndex + 1)
            throw new ArgumentException("Internet month close cannot skip unsettled months.", nameof(input));
        decimal playerCash = CashBound(input.PlayerCash);
        decimal playerOpex = Maintain(s, PlayerId, playerCash);
        double engineers = double.IsFinite(input.PlayerEngineers) ? Math.Clamp(input.PlayerEngineers, 0, 2_000) : 0;
        decimal playerCapex = StepWork(s, PlayerId, input.PlayerCapabilities, engineers, playerCash - playerOpex);
        if (input.SimulateActors) Simulate(s, input);
        decimal remainingCash = playerCash - playerOpex - playerCapex;
        // The host clears against the final topology on a working market copy. After clearing, only
        // the access layer can be suspended here; no committed market provider or transit route is removed.
        var market = clearRetail?.Invoke(Normalize(s), remainingCash);
        var billed = (market == null ? GetAccessOffers(s).Select(o => o.ProviderId) : market.Providers.Select(p => p.ProviderId))
            .ToHashSet(StringComparer.Ordinal);
        var netByOwner = market?.ProviderNetByOwner();
        playerOpex += SettleStandby(s, PlayerId, Math.Max(0m, remainingCash + (netByOwner?.GetValueOrDefault(PlayerId) ?? 0m)), billed);
        if (input.SimulateActors)
            for (int i = 0; i < s.Actors.Count; i++)
            {
                var actor = s.Actors[i];
                // AI receives this market month's net at the next close. Reserve losses now so they
                // cannot be spent on standby; do not spend deferred retail receipts or post the net twice.
                decimal cash = actor.Cash - Math.Max(0m, -(netByOwner?.GetValueOrDefault(actor.Id) ?? 0m));
                decimal standby = SettleStandby(s, actor.Id, Math.Max(0m, cash), billed);
                s.Actors[i] = actor with { Cash = actor.Cash - standby };
            }
        s.LastMonthIndex = input.MonthIndex;
        return new(Normalize(s), playerCapex, playerOpex);
    }

    private static decimal SettleStandby(InternetState s, string owner, decimal available, HashSet<string> billed)
    {
        decimal spend = 0m;
        for (int i = 0; i < s.Networks.Count; i++)
        {
            var n = s.Networks[i];
            if (n.OwnerId != owner || !n.Active) continue;
            foreach (var kind in Enum.GetValues<InternetAccessKind>())
            {
                if (n.Retail(kind) is not { Suspended: false } plant || billed.Contains(n.RetailId(kind))) continue;
                decimal fee = StandbyOpex(plant);
                if (fee <= available - spend) spend += fee;
                else n = n.WithRetail(plant with { Suspended = true });
            }
            s.Networks[i] = n;
        }
        return spend;
    }

    // AI acts from funding/last closed market, engineering capacity and available partners, never from the date.
    private static void Simulate(InternetState s, InternetMonthInput input)
    {
        for (int i = 0; i < s.Actors.Count; i++)
        {
            var a = s.Actors[i];
            decimal net = Math.Clamp(input.ProviderNetByOwner?.GetValueOrDefault(a.Id) ?? 0m, -MaxBudget, MaxBudget);
            decimal cash = CashBound(a.Cash + a.MonthlyFunding + net);
            var caps = a.Capabilities;
            if (a.Engineers > 0 && cash >= 70_000m && s.OpenProtocolProgress >= OpenStandardWork)
            {
                if ((caps & InternetCapability.Internetworking) == 0) { caps |= InternetCapability.Internetworking; cash -= 17_000m; }
                else if ((caps & InternetCapability.Routing) == 0) { caps |= InternetCapability.Routing; cash -= 20_000m; }
                else if (a.Kind != InternetActorKind.Research && (caps & InternetCapability.Web) == 0 && s.WebProgress >= WebStandardWork)
                { caps |= InternetCapability.Web; cash -= 24_000m; }
            }
            int engineers = a.Engineers;
            var activeLocal = Find(s, a.Id, a.HomeRegionId);
            if (engineers > 0 && cash > 50_000m && activeLocal is { Active: false })
            {
                SetAsset(s, a.Id, new(InternetAction.ResumeAsset, activeLocal.RegionId), true);
                activeLocal = Find(s, a.Id, a.HomeRegionId);
            }
            if (engineers > 0 && cash > 70_000m)
            {
                var down = s.Links.FirstOrDefault(l => l.OwnerId == a.Id && !l.Active && Find(s, l.A) is { Active: true } && Find(s, l.B) is { Active: true });
                if (down != null) SetAsset(s, a.Id, new(InternetAction.ResumeAsset, TargetNetworkId: down.Id), true);
            }
            cash -= Maintain(s, a.Id, cash);
            activeLocal = Find(s, a.Id, a.HomeRegionId);
            bool standardWork = a.Kind == InternetActorKind.Research && activeLocal is { Active: true } &&
                (caps & InternetCapability.Internetworking) != 0 && Work(s, a.Id) == null && s.OpenProtocolProgress < OpenStandardWork;
            var graph = new Topology(s);
            if (a.Kind == InternetActorKind.Carrier && engineers > 0 && activeLocal is { Active: true }
                && input.UnservedAccountsByRegion?.GetValueOrDefault(a.HomeRegionId) > 0)
                foreach (var kind in Enum.GetValues<InternetAccessKind>())
                    if (activeLocal.Retail(kind) is { Suspended: true } plant && cash >= StandbyOpex(plant)
                        && (kind == InternetAccessKind.Proprietary || graph.Peer(activeLocal, true)))
                        SetRetail(s, a.Id, new(InternetAction.ResumeRetailAccess, activeLocal.RegionId, Kind: kind), true);
            bool webWork = a.Kind != InternetActorKind.Carrier && activeLocal is { Active: true, OpenImplementation: true }
                && graph.Peer(activeLocal, false) && Work(s, a.Id) == null && s.WebProgress < WebStandardWork;
            if (engineers > 0 && (standardWork || webWork))
            {
                const decimal researchCostPerEngineerMonth = 950m;
                int remaining = standardWork ? OpenStandardWork - s.OpenProtocolProgress : WebStandardWork - s.WebProgress;
                int eligible = Math.Min(Math.Max(1, engineers / 3), remaining);
                // Use the balance after maintenance and budget only useful, affordable engineer-months.
                int staff = (int)Math.Min(eligible, decimal.Floor(cash / researchCostPerEngineerMonth));
                engineers -= staff;
                cash -= researchCostPerEngineerMonth * staff;
                if (standardWork)
                {
                    s.OpenProtocolProgress += staff;
                    if (s.OpenProtocolProgress == OpenStandardWork) s.OpenProtocolEditorId = a.Id;
                }
                else s.WebProgress += staff;
            }
            if (Work(s, a.Id) == null && engineers > 0)
                foreach (var order in ActorOrders(s, a, input))
                {
                    var plan = Plan(s, a.Id, order, caps);
                    if (!plan.Allowed || plan.Capex > cash - 12_000m) continue;
                    s.Projects.Add(new(a.Id, order, plan.EngineerMonths, false));
                    break;
                }
            cash -= StepWork(s, a.Id, caps, engineers, cash);
            s.Actors[i] = a with { Cash = cash, Capabilities = caps };
        }
    }

    private static IEnumerable<InternetOrder> ActorOrders(InternetState s, InternetActor actor, InternetMonthInput input)
    {
        string region = actor.HomeRegionId;
        var local = Find(s, actor.Id, region);
        bool carrier = actor.Kind == InternetActorKind.Carrier;
        bool research = actor.Kind == InternetActorKind.Research;
        bool firm = actor.Kind == InternetActorKind.Firm;
        if (local == null)
        {
            yield return new(InternetAction.BuildLocal, region, Kind: carrier ? InternetAccessKind.Proprietary : InternetAccessKind.Internet);
            yield break;
        }
        if (!local.Active) yield break;
        double reported = input.UnservedAccountsByRegion?.GetValueOrDefault(region) ?? 0;
        double unsupplied = double.IsFinite(reported) ? Math.Max(0, reported) : 0;
        var graph = new Topology(s);
        if (carrier && local.AccessLines == 0 && s.OpenProtocolProgress < OpenStandardWork && unsupplied >= 250)
            yield return new(InternetAction.LaunchAccess, region, Kind: InternetAccessKind.Proprietary);
        if (!local.OpenImplementation)
            yield return new(InternetAction.ImplementOpen, region);
        if (local.OpenImplementation)
        {
            var peers = s.Networks.Where(n => n.OwnerId != actor.Id && n.OwnerId != PlayerId && n.Active && n.OpenImplementation
                    && IsResearch(s, n.OwnerId) == research && LinkBetween(s, local.Id, n.Id) == null)
                .OrderBy(n => n.RegionId != region).ThenBy(n => n.Id, StringComparer.Ordinal).ToArray();
            bool connected = graph.Peer(local, !research);
            if (!connected)
                foreach (var other in peers)
                    yield return new(other.RegionId == region ? InternetAction.PeerOpen : InternetAction.BuildBackbone, region, other.Id);
            if (carrier && connected && local.Retail(InternetAccessKind.Internet) == null)
                yield return new(InternetAction.LaunchAccess, region);
            if (firm && connected && s.WebProgress >= WebStandardWork && !local.WebService)
                yield return new(InternetAction.LaunchWeb, region);
            var previous = input.PreviousNetwork?.FindProvider(local.RetailId(InternetAccessKind.Internet));
            if (carrier && connected && previous is { Kind: InternetAccessKind.Internet, PeakLoadRatio: > .85 })
            {
                int scale = previous.PeakLoadRatio >= 1.35 || unsupplied >= 20_000 ? 3 : 2;
                if (previous.Bottleneck == NetworkBottleneck.InternationalGateway)
                    yield return new(InternetAction.ExpandInternationalGateway, region, Scale: scale);
                if (previous.Bottleneck == NetworkBottleneck.Router)
                    yield return new(InternetAction.UpgradeRouter, region, Scale: scale);
                if (previous.Bottleneck == NetworkBottleneck.LastMile && unsupplied > 1_500)
                    yield return new(InternetAction.ExpandAccess, region, Scale: scale);
                if (actor.Capabilities.HasFlag(InternetCapability.Web) && previous.DownloadQuality + .1 < previous.InteractiveQuality
                    && local.CacheThroughputMbps < previous.LastMileMbps * 100)
                    yield return new(InternetAction.DeployCache, region, Scale: scale);
            }
            if (carrier && connected && unsupplied > 1_500)
            {
                var offer = GetAccessOffers(s).FirstOrDefault(o => o.ProviderId == local.RetailId(InternetAccessKind.Internet) && o.Kind == InternetAccessKind.Internet);
                if (offer != null && offer.BackboneMbps < offer.AccessLines * offer.BusyHourMbpsPerAccount * .92)
                    foreach (var link in s.Links.Where(l => l.Active && l.OwnerId == actor.Id && (l.A == local.Id || l.B == local.Id)))
                        yield return new(InternetAction.BuildBackbone, region, link.A == local.Id ? link.B : link.A,
                            Scale: unsupplied >= 20_000 ? 4 : 2);
                else if (offer != null && offer.AccessLines < Math.Min(MaxLines, unsupplied * 1.5))
                    yield return new(InternetAction.ExpandAccess, region, Kind: offer.Kind, Scale: unsupplied >= 20_000 ? 3 : 1);
            }
            // Additional routes create resilience and cross-region reach, not preset regional membership.
            if (connected && (research || carrier && unsupplied >= 1_000))
                foreach (var other in peers.Where(n => n.RegionId != region && (!graph.Peer(n, !research) || unsupplied > 5_000)))
                    yield return new(InternetAction.BuildBackbone, region, other.Id);
        }
    }

    public static InternetState RetirePlayerAssets(InternetState state, string buyerId = null)
    {
        var s = Normalize(state);
        s.Projects.RemoveAll(p => p.OwnerId == PlayerId);
        s.PlayerStandardEngineerMonths = 0;
        if (!s.Networks.Any(n => n.OwnerId == PlayerId) && !s.Links.Any(l => l.OwnerId == PlayerId) && s.OpenProtocolEditorId != PlayerId) return s;
        string replacement = buyerId;
        bool transfer = Key(replacement) && replacement != PlayerId;
        if (!transfer || s.Actors.Any(a => a.Id == replacement && a.Kind == InternetActorKind.Research)
            || s.Networks.Any(n => n.OwnerId == replacement && s.Networks.Any(p => p.OwnerId == PlayerId && p.RegionId == n.RegionId)))
        {
            transfer = false;
            replacement = "former-studio-network/" + s.LastMonthIndex;
            while (s.Actors.Any(a => a.Id == replacement)) replacement += "/x";
        }
        if (!s.Actors.Any(a => a.Id == replacement))
        {
            if (s.Actors.Count >= AssetLimit)
            {
                var removed = s.Networks.Where(n => n.OwnerId == PlayerId).Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
                s.Networks.RemoveAll(n => removed.Contains(n.Id));
                s.Links.RemoveAll(l => l.OwnerId == PlayerId || removed.Contains(l.A) || removed.Contains(l.B));
                if (s.OpenProtocolEditorId == PlayerId) s.OpenProtocolEditorId = null;
                return s;
            }
            string region = s.Networks.Find(n => n.OwnerId == PlayerId)?.RegionId ?? Regions[0];
            // No cash or employees are fabricated for a successor or acquired shell.
            s.Actors.Add(new(replacement, InternetActorKind.Firm, region, 0, 0m, 0m, InternetCapability.None));
        }
        s.Networks = s.Networks.Select(n => n.OwnerId == PlayerId ? n with { OwnerId = replacement, Active = transfer && n.Active } : n).ToList();
        s.Links = s.Links.Select(l => l.OwnerId == PlayerId ? l with { OwnerId = replacement, Active = transfer && l.Active } : l).ToList();
        if (s.OpenProtocolEditorId == PlayerId) s.OpenProtocolEditorId = replacement;
        return s;
    }
}
