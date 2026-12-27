#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Text.Json;
using static InternetAction;
using static InternetEvolution;
using static InternetPolicy;

public partial class ResearchNetworkLogic
{
    private static void Economy()
    {
        var state = new InternetEconomyState();
        InternetRegionInput[] census = [new("NA", 12000, 10000, 1, .5)];
        var open = new InternetAccessOffer("A", "0", "NA", InternetAccessKind.Internet, 5000, 3, true, 1);
        var closed = open with { ProviderId = "B", Kind = InternetAccessKind.Proprietary, AccessLines = 50 };
        var offers = new[] { open, closed };
        int posts = 0;
        Require(!InternetEconomy.Close(state, 0, census, offers, _ => false) && state.LastMonth == -1 && state.LastSnapshot == null, "journal rejection committed");
        bool Post(InternetEconomyMonth journal) { posts++; return true; }
        Require(InternetEconomy.Close(state, 0, census, offers, Post), "retry rejected");
        var snap = state.LastSnapshot;
        var row = snap.FindRegion("NA");
        var a = snap.Providers.Single(p => p.ProviderId == "A");
        var b = snap.Providers.Single(p => p.ProviderId == "B");
        Require(a.EffectiveCapacity == 1000 && b.EffectiveCapacity == 50 && a.Subscribers > 0 && b.Subscribers > 0,
            "backbone/line constraints");
        Require(row.ConnectedAccounts == a.Subscribers + b.Subscribers && row.WebAccounts == a.Subscribers &&
            row.InternetAccounts == a.Subscribers && row.ConnectedAccounts <= row.AccountsWithDevice, "duplicate accounts or closed Web");
        var privateOnly = InternetEconomy.Preview(new(), 0, census, [closed]);
        foreach (var use in Enum.GetValues<InternetUse>())
        {
            var reach = InternetReach.Quote(snap, "NA", use);
            Require(reach.ReachableAccounts == a.Subscribers && reach.PaidDeviceShare == .5 * reach.ConnectedDeviceShare &&
                InternetReach.Quote(privateOnly, "NA", use).ReachableAccounts == 0 &&
                InternetReach.Quote(snap, "NA", use, publicationAuthorized: false).ReachableAccounts == 0 &&
                InternetReach.Quote(snap, "NA", use, 1).ReachableAccounts == 0, "reach gating " + use);
        }
        Require(InternetReach.SplitOrders(100, .6, .12, true, true, true) == new InternetChannelSplit(88, 12, 0) &&
            InternetReach.SplitOrders(100, .6, .12, true, true, false) == new InternetChannelSplit(60, 12, 28) &&
            InternetReach.SplitOrders(100, .6, 0, true, true, true) == new InternetChannelSplit(100, 0, 0) &&
            InternetReach.SplitOrders(100, .6, 1, false, false, true) == new InternetChannelSplit(0, 0, 100), "shared order pool");
        var loaded = JsonSerializer.Deserialize<InternetEconomyState>(JsonSerializer.Serialize(state));
        Require(!InternetEconomy.Close(loaded, 0, census, offers, Post) && posts == 1, "double subscription post");
        Require(InternetEconomy.TrySetPrice(loaded, open, 250), "price change");
        census[0] = census[0] with { PurchasingPower = .1 };
        var high = InternetEconomy.Preview(loaded, 1, census, [open]).Providers.Single();
        Require(InternetEconomy.TrySetPrice(loaded, open, 0), "free plan");
        var free = InternetEconomy.Preview(loaded, 1, census, [open]).Providers.Single();
        Require(free.Subscribers > high.Subscribers && free.Revenue == 0 && free.OperatingCost > 0, "price feedback");
    }

    private sealed record Result(decimal Capex, decimal Opex, decimal Sales, long Capacity, long Users, long OpenUsers, string World);
    private static Result Simulate(InternetAccessKind? mode)
    {
        var s = InternetPolicy.CreateOpening(1980);
        var market = new InternetEconomyState();
        InternetRegionInput[] census = [new("NA", 2000000, 1500000, 1, .5)];
        decimal capex = 0, opex = 0, sales = 0;
        long users = 0, openUsers = 0, capacity = 0;
        var kind = mode ?? InternetAccessKind.Internet;
        for (int month = 0; month < 180; ++month)
        {
            var input = new InternetMonthInput(month, InternetPolicy.AllCapabilities, 60, 100000000 + sales - capex - opex,
                market.LastSnapshot?.UnservedAccountsByRegion(), market.LastSnapshot?.ProviderNetByOwner());
            if (mode != null && GetStatus(s).PlayerProject == null)
            {
                var actions = new System.Collections.Generic.List<InternetOrder>();
                if (kind == InternetAccessKind.Internet) actions.Add(new(PublishOpenProtocol));
                actions.Add(new(BuildLocal, "NA", Kind: kind));
                if (kind == InternetAccessKind.Internet)
                {
                    actions.Add(new(ImplementOpen, "NA"));
                    foreach (var peer in s.Networks.Where(n => n.RegionId == "NA" && n.OwnerId != InternetPolicy.PlayerId))
                        actions.Add(new(PeerOpen, "NA", peer.Id));
                }
                actions.Add(new(LaunchAccess, "NA", Kind: kind));
                if (kind == InternetAccessKind.Internet) actions.Add(new(LaunchWeb, "NA"));
                foreach (var order in actions)
                    if (TryQueue(s, order, input, out var next, out _)) { s = next; break; }
            }
            var result = Advance(s, input);
            s = result.State;
            var replay = Advance(s, input);
            Require(replay.PlayerCapex == 0 && replay.PlayerInfrastructureOpex == 0 &&
                JsonSerializer.Serialize(s) == JsonSerializer.Serialize(replay.State), "duplicate infrastructure settlement");
            capex += result.PlayerCapex; opex += result.PlayerInfrastructureOpex;
            Require(InternetEconomy.Close(market, month, census, GetAccessOffers(s), _ => true), "market close");
            foreach (var p in market.LastSnapshot.Providers.Where(p => p.OwnerId == InternetPolicy.PlayerId))
            {
                Require(p.Kind == mode && p.Subscribers <= p.EffectiveCapacity && p.Revenue == p.Subscribers * p.MonthlyPrice && p.OperatingCost > 0, "provider journal");
                users += p.Subscribers; capacity += p.EffectiveCapacity;
                if (p.Kind == InternetAccessKind.Internet) openUsers += p.Subscribers;
                opex += p.OperatingCost; sales += p.Revenue;
            }
        }
        Require(s.Networks.Any(n => n.OwnerId != InternetPolicy.PlayerId && n.AccessLines > 0) && GetStatus(s).InterconnectedNetworks >= 2, "AI failed to operate");
        GD.Print($"RN PATH {mode?.ToString() ?? "AI"} capex={capex} opex={opex} revenue={sales} seatMonths={capacity} subscriberMonths={users} internetMonths={openUsers}");
        return new(capex, opex, sales, capacity, users, openUsers, JsonSerializer.Serialize(s));
    }
    private static void InfrastructurePaths()
    {
        var wire = new InternetState { OpenProtocolProgress = OpenStandardWork, WebProgress = WebStandardWork };
        wire.Actors.AddRange([new("local", InternetActorKind.Firm, "NA", 10, 500_000, 0, AllCapabilities),
            new("foreign", InternetActorKind.Firm, "EU", 10, 500_000, 0, AllCapabilities)]);
        wire.Networks.AddRange([new("P", PlayerId, "NA", 100, OpenImplementation: true, AccessLines: 20_000, RetailLineMbps: 1.5)
            { SecondaryAccess = new(InternetAccessKind.Proprietary, 50, .056), PrivateConcentratorMbps = 1 },
            new("X", "local", "NA", 100, OpenImplementation: true, WebService: true),
            new("F", "foreign", "EU", 100, OpenImplementation: true, WebService: true) { AddedGatewayMbps = 20 }]);
        wire.Links.AddRange([new("exchange", PlayerId, "P", "X", 40), new("ocean", PlayerId, "P", "F", 8)]);
        InternetRegionInput[] census = [new("NA", 25_000, 20_000, 2, .5, .8)];
        NetworkContentInput[] downloadDemand = [new("NA", 16_000, 0)];
        var state = new InternetEconomyState();
        var offers = GetAccessOffers(wire);
        var baseline = InternetEconomy.Preview(state, 0, census, offers, physical: wire);
        InternetEconomyMonth Measure(InternetState topology, NetworkContentInput[] content) => baseline with
        {
            Network = NetworkInfrastructure.Measure(topology, baseline, content)
        };
        var congested = Measure(wire, downloadDemand);
        var baseExperience = baseline.Network.FindProvider("P");
        var busy = congested.Network.FindProvider("P");
        Require(busy.Bottleneck == NetworkBottleneck.InternationalGateway && busy.PeakLoadRatio > 1 &&
            busy.InteractiveQuality < baseExperience.InteractiveQuality && busy.DownloadQuality < baseExperience.DownloadQuality &&
            busy.RoundTripMilliseconds > baseExperience.RoundTripMilliseconds, "physical international queue was ignored");
        var upgraded = Normalize(wire);
        int index = upgraded.Networks.FindIndex(n => n.Id == "P");
        upgraded.Networks[index] = upgraded.Networks[index] with { AddedGatewayMbps = 20 };
        Require(Measure(upgraded, downloadDemand).Network.FindProvider("P").DownloadQuality > busy.DownloadQuality, "exit upgrade did not relieve congestion");
        var exchangeLimited = Normalize(upgraded);
        int exchange = exchangeLimited.Links.FindIndex(l => l.Id == "exchange");
        exchangeLimited.Links[exchange] = exchangeLimited.Links[exchange] with { Mbps = 2 };
        Require(Measure(exchangeLimited, downloadDemand).Network.FindProvider("P").Bottleneck == NetworkBottleneck.Exchange,
            "exchange capacity did not contribute to the shared queue");
        var lastMileLimited = baseline with { Providers = Array.AsReadOnly(baseline.Providers
            .Select(p => p.ProviderId == "P" ? p with { AccessLines = p.Subscribers } : p).ToArray()) };
        var ampleTrunk = Normalize(upgraded);
        ampleTrunk.Links = ampleTrunk.Links.Select(l => l with { Mbps = 100 }).ToList();
        var narrowAccess = NetworkInfrastructure.Measure(ampleTrunk, lastMileLimited, [new("NA", 100_000, 0)]).FindProvider("P");
        Require(narrowAccess.Bottleneck == NetworkBottleneck.LastMile && narrowAccess.PeakLoadRatio > 1,
            "content burst did not load physically installed access lines");
        var cached = Normalize(wire);
        cached.Networks[index] = cached.Networks[index] with { CacheStorageGb = 1_024, CacheThroughputMbps = 64 };
        var edge = Measure(cached, downloadDemand);
        Require(edge.Network.FindProvider("P").CacheHitShare > 0 &&
            edge.Network.Routes.Single(r => r.LinkId == "ocean").LoadMbps < congested.Network.Routes.Single(r => r.LinkId == "ocean").LoadMbps &&
            InternetReach.Quote(edge, "NA", InternetUse.Download).ConnectedDeviceShare > InternetReach.Quote(congested, "NA", InternetUse.Download).ConnectedDeviceShare,
            "cached traffic did not improve the actual download market input");
        var isolated = Normalize(wire);
        int ocean = isolated.Links.FindIndex(l => l.Id == "ocean");
        isolated.Links[ocean] = isolated.Links[ocean] with { Active = false };
        var rerouted = Measure(isolated, null);
        Require(rerouted.Network.Routes.All(r => r.LinkId != "ocean") &&
            InternetReach.Quote(rerouted, "NA", InternetUse.Interactive).ConnectedDeviceShare < InternetReach.Quote(baseline, "NA", InternetUse.Interactive).ConnectedDeviceShare,
            "international outage did not reach the session model");
        isolated.Links.Clear();
        var privateOnly = InternetEconomy.Preview(state, 0, census, GetAccessOffers(isolated), physical: isolated, content: downloadDemand);
        Require(privateOnly.FindRegion("NA").ConnectedAccounts > 0 &&
            InternetReach.Quote(privateOnly, "NA", InternetUse.Download).ReachableAccounts == 0 &&
            InternetReach.Quote(privateOnly, "NA", InternetUse.Interactive).ReachableAccounts == 0, "private retail leaked public reach");

        var input = new InternetMonthInput(0, AllCapabilities, 1, 1_000_000, SimulateActors: false);
        var pause = new InternetOrder(PauseRetailAccess, "NA", Kind: InternetAccessKind.Internet);
        Require(TryQueue(wire, pause, input, out var paused, out _) && GetAccessOffers(paused).Single().Kind == InternetAccessKind.Proprietary &&
            GetAccessOffers(paused).Single().BackboneMbps == GetAccessOffers(wire).Single(o => o.Kind == InternetAccessKind.Proprietary).BackboneMbps,
            "public retail pause changed independent private capacity");
        var gateway = new InternetOrder(ExpandInternationalGateway, "NA");
        Require(TryQueue(wire, gateway, input, out var queued, out var quote) && quote.Capex > 0 &&
            quote.ProjectedInfrastructureOpex > quote.MonthlyInfrastructureOpex, "unfunded or costless gateway quote");
        var unfinished = Advance(queued, input);
        Require(unfinished.PlayerCapex == quote.Capex && unfinished.State.Networks.Single(n => n.Id == "P").AddedGatewayMbps == 0,
            "queued gateway added capacity before completion");
        var completed = Advance(unfinished.State, input with { MonthIndex = 1, PlayerEngineers = 100 });
        Require(completed.PlayerCapex == 0 && completed.State.Networks.Single(n => n.Id == "P").AddedGatewayMbps == NetworkInfrastructure.GatewayUpgradeMbps(1) &&
            Advance(completed.State, input with { MonthIndex = 2 }).PlayerInfrastructureOpex == quote.ProjectedInfrastructureOpex,
            "gateway charged capex twice or missed maintenance");
        Require(!InternetEconomy.Close(state, 0, census, offers, _ => false, physical: wire, content: downloadDemand) && state.LastSnapshot == null,
            "rejected close retained a network measurement");
        Require(InternetEconomy.Close(state, 0, census, offers, _ => true, physical: wire, content: downloadDemand), "network close rejected");
        string saved = JsonSerializer.Serialize(state);
        var restored = JsonSerializer.Deserialize<InternetEconomyState>(saved);
        InternetEconomy.Normalize(restored, 0);
        Require(JsonSerializer.Serialize(restored) == saved && !InternetEconomy.Close(restored, 0, census, offers, _ => true, physical: wire),
            "network save replay changed throughput or closed twice");
        GD.Print("RN INFRA PASS shared circuits, congestion, cache, independent retail, project cash and persistence");
    }

    private void Paths()
    {
        InfrastructurePaths();
        var stressed = new InternetState();
        stressed.Actors.Add(new("test-lab", InternetActorKind.Research, "NA", 2000, 20000m, 0m, InternetPolicy.AllCapabilities));
        stressed.Networks.Add(new(InternetPolicy.NetworkId("test-lab", "NA"), "test-lab", "NA", 1));
        var limited = Advance(stressed, new(0)).State;
        decimal remaining = limited.Actors.Single().Cash;
        Require(remaining == 200m && limited.OpenProtocolProgress == 20, "AI spent unpayable research labor");
        stressed.Actors[0] = stressed.Actors[0] with { Cash = 1749m };
        var shortfall = Advance(stressed, new(0)).State;
        Require(shortfall.Actors.Single().Cash == 949m && shortfall.OpenProtocolProgress == 0, "underfunded research progressed");
        stressed.Actors[0] = stressed.Actors[0] with { Cash = 20000m };
        stressed.Projects.Add(new("test-lab", new(BuildLocal, "EU"), 13, false));
        var busy = Advance(stressed, new(0)).State;
        Require(busy.Actors.Single().Cash == 19200m && busy.OpenProtocolProgress == 0 && busy.Projects.Single() == stressed.Projects.Single(),
            "existing project double assigned or unfunded work advanced");
        var initial = GetStatus(Game.InternetWorld);
        if (Year == 1980) Require(initial.CommercialInternetOffers == 0, "early opening has commercial Internet");
        if (Year == 2000) Require(initial.CommercialInternetOffers > 0, "late opening lacks commercial Internet");
        var frozen = InternetPolicy.CreateOpening(1980);
        string before = JsonSerializer.Serialize(frozen);
        Require(!TryQueue(frozen, new(BuildLocal, "NA"), new(0, PlayerCash: 10000000, PlayerEngineers: 10), out _, out _) &&
            before == JsonSerializer.Serialize(frozen), "missing technology accepted or mutated state");
        for (int i = 0; i < 360; i++) frozen = Advance(frozen, new(i, SimulateActors: false)).State;
        Require(GetStatus(frozen).InterconnectedNetworks == 0 && GetAccessOffers(frozen).All(o => o.Kind == InternetAccessKind.Proprietary), "calendar created Internet");
        var ai = Simulate(null);
        Require(ai == Simulate(null) && ai.Capex == 0 && ai.Opex == 0 && ai.Users == 0, "AI run charged player or diverged");
        var open = Simulate(InternetAccessKind.Internet);
        var closed = Simulate(InternetAccessKind.Proprietary);
        Require(open.OpenUsers > 0 && closed.OpenUsers == 0 && closed.Users > 0 && open.World != closed.World, "paths indistinguishable");
        foreach (var r in new[] { open, closed }) Require(r.Capex > 0 && r.Opex > 0 && r.Sales > 0 && r.Users <= r.Capacity, "missing cash flow");
    }
}
#endif
