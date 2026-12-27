using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

[Flags]
public enum InternetCapability
{
    None = 0, PacketSwitching = 1, LocalNetworking = 2, Internetworking = 4,
    Routing = 8, Access = 16, Web = 32,
}

public enum InternetAccessKind { Proprietary, Internet }
public enum InternetActorKind { Research, Carrier, Firm }
public enum InternetAction
{
    PublishOpenProtocol, ImplementOpen, BuildLocal, PeerOpen, BuildBackbone,
    LaunchAccess, LaunchWeb, ExpandAccess, PauseAsset, ResumeAsset, CancelOrder,
    UpgradeRouter, ExpandInternationalGateway, DeployCache, PauseRetailAccess, ResumeRetailAccess,
}
public enum InternetBlock
{
    None, InvalidOrder, Busy, MissingTechnology, NeedEngineers, InsufficientCash,
    AlreadyExists, NeedStandard, NeedNetwork, NeedImplementation, NeedIndependentPeer,
    PartnerDeclined, NeedInterconnection, NeedWebSpec, NothingToManage, AtCapacity,
}

public sealed record InternetOrder(InternetAction Action, string RegionId = null, string TargetNetworkId = null,
    InternetAccessKind Kind = InternetAccessKind.Internet, int Scale = 1);
public sealed record InternetQuote(InternetBlock Block, decimal Capex = 0m, decimal MonthlyInfrastructureOpex = 0m,
    int EngineerMonths = 0, InternetCapability RequiredTechnology = InternetCapability.None)
{
    public bool Allowed => Block == InternetBlock.None;
    public decimal ProjectedInfrastructureOpex { get; init; }
    // Exact commitment in the next work month; the quote does not debit cash.
    public decimal Reserve => Capex + MonthlyInfrastructureOpex;
}

// Prices are game-wallet units; engineering is measured in people-months, throughput in Mbps.
public sealed record InternetMonthInput(int MonthIndex, InternetCapability PlayerCapabilities = InternetCapability.None,
    double PlayerEngineers = 0, decimal PlayerCash = 0m,
    IReadOnlyDictionary<string, double> UnservedAccountsByRegion = null,
    IReadOnlyDictionary<string, decimal> ProviderNetByOwner = null, bool SimulateActors = true)
{
    public NetworkInfrastructureMonth PreviousNetwork { get; init; }
}
public sealed record InternetMonthResult(InternetState State, decimal PlayerCapex, decimal PlayerInfrastructureOpex);
public sealed record InternetAccessOffer(string ProviderId, string OwnerId, string RegionId, InternetAccessKind Kind,
    int AccessLines, double BackboneMbps, bool WebReachable, double NetworkEffect)
{
    public double BusyHourMbpsPerAccount { get; init; } = .003;
    public double RetailLineMbps { get; init; } = .056;
}

public sealed record InternetActor(string Id, InternetActorKind Kind, string HomeRegionId, int Engineers,
    decimal Cash, decimal MonthlyFunding, InternetCapability Capabilities);
public sealed record InternetNetwork(string Id, string OwnerId, string RegionId, double RouterMbps,
    InternetAccessKind Kind = InternetAccessKind.Internet, bool Active = true, bool OpenImplementation = false,
    int AccessLines = 0, bool WebService = false, double RetailLineMbps = .056)
{
    // A retail shutdown keeps the access plant installed and does not disable the router or peering.
    public bool AccessSuspended { get; init; }
    public InternetRetailPlant SecondaryAccess { get; init; }
    public double PrivateConcentratorMbps { get; init; }
    public double AddedGatewayMbps { get; init; }
    public double CacheThroughputMbps { get; init; }
    public double CacheStorageGb { get; init; }

    internal InternetRetailPlant Retail(InternetAccessKind kind) => Kind == kind && AccessLines > 0
        ? new(Kind, AccessLines, RetailLineMbps, AccessSuspended)
        : SecondaryAccess?.Kind == kind ? SecondaryAccess : null;

    internal string RetailId(InternetAccessKind kind) => Kind == kind ? Id : Id + "/retail";

    internal InternetNetwork WithRetail(InternetRetailPlant plant) => AccessLines == 0 || Kind == plant.Kind
        ? this with { Kind = plant.Kind, AccessLines = plant.Lines, RetailLineMbps = plant.LineMbps, AccessSuspended = plant.Suspended }
        : this with { SecondaryAccess = plant };
}
public sealed record InternetRetailPlant(InternetAccessKind Kind, int Lines, double LineMbps, bool Suspended = false);
public sealed record InternetLink(string Id, string OwnerId, string A, string B, double Mbps, bool Active = true)
{
    public bool DedicatedBackbone { get; init; }
}
public sealed record InternetProject(string OwnerId, InternetOrder Order, double RemainingEngineerMonths, bool Paid);

// Snapshot facts are persisted, not the derived offers, graph, staff availability or wallet balance of the player.
public sealed class InternetState
{
    [JsonRequired] public int SchemaVersion { get; set; } = 1;
    [JsonRequired] public int LastMonthIndex { get; set; } = -1;
    [JsonRequired] public List<InternetActor> Actors { get; set; } = new();
    [JsonRequired] public List<InternetNetwork> Networks { get; set; } = new();
    [JsonRequired] public List<InternetLink> Links { get; set; } = new();
    [JsonRequired] public List<InternetProject> Projects { get; set; } = new();
    public int OpenProtocolProgress { get; set; }
    public string OpenProtocolEditorId { get; set; }
    public double PlayerStandardEngineerMonths { get; set; }
    public int WebProgress { get; set; }
}

public sealed record InternetStatus(bool OpenStandardPublished, int OpenProtocolProgress,
    int IndependentImplementations, int InterconnectedNetworks, int InterconnectedRegions,
    bool WebStandardReady, int WebServices, int CommercialInternetOffers, int ProprietaryOffers,
    decimal PlayerInfrastructureOpex, InternetProject PlayerProject);

public static class InternetPolicy
{
    public const string PlayerId = "0"; // Same company identity as the established regional market.
    public const int OpenStandardWork = 120;
    public const int WebStandardWork = 140;
    internal const int MaxAssets = 128;
    internal const int MaxLines = 20_000_000;
    internal const double MaxMbps = 2_000_000;
    internal const decimal MaxBudget = 100_000_000_000m;
    internal const InternetCapability AllCapabilities = InternetCapability.PacketSwitching | InternetCapability.LocalNetworking |
        InternetCapability.Internetworking | InternetCapability.Routing | InternetCapability.Access | InternetCapability.Web;
    public static IReadOnlyList<string> Regions { get; } = EconomicRegionCatalog.ActiveIds;

    internal static bool IsRegion(string id) => Regions.Contains(id);
    internal static string NetworkId(string owner, string region) => owner + "/net/" + region;
    internal static string LinkId(string a, string b) => string.CompareOrdinal(a, b) < 0 ? a + "~" + b : b + "~" + a;
    internal static bool IsResearch(InternetState s, string owner) => s.Actors.Any(a => a.Id == owner && a.Kind == InternetActorKind.Research);

    public static string TechnologyId(InternetCapability capability) => capability switch
    {
        InternetCapability.PacketSwitching => "applied.net.packet",
        InternetCapability.LocalNetworking => "applied.net.lan",
        InternetCapability.Internetworking => "applied.net.internetwork",
        InternetCapability.Routing => "applied.net.routing",
        InternetCapability.Access => "applied.net.access",
        InternetCapability.Web => "applied.net.web",
        _ => null,
    };

    // Only the opening snapshot reads a calendar year. Actors are composites, not historical organizations.
    // 1980: experimental multi-network protocols (RFC 675, RFC 760/761, RFC 801); no production TCP/IP Internet assumed.
    // 1990: academic IP and some commercial experiments (NSF Internet history); no public WWW on January 1 (CERN/W3C).
    // 2000 onward: established commercial Internet and public Web, then broadband and fiber. Use only
    // evidence predating that January: ITU/World Bank fixed broadband subscriptions (IT.NET.BBND.P2).
    // Physical figures are representative game capacity, not observed ISP counts or penetration rates.
    // 2030 starts at the latest modeled observed tier, not a prediction; no opening data is read after creation.
    // https://www.rfc-editor.org/rfc/rfc801.html  https://www.nsf.gov/impacts/internet  https://www.w3.org/about/history/
    // https://data.worldbank.org/indicator/IT.NET.BBND.P2
    public static InternetState CreateOpening(int startYear, int lastMonthIndex = -1)
    {
        if (lastMonthIndex < -1) throw new ArgumentOutOfRangeException(nameof(lastMonthIndex));
        var state = new InternetState { LastMonthIndex = lastMonthIndex };
        const InternetCapability local = InternetCapability.LocalNetworking | InternetCapability.PacketSwitching;
        const InternetCapability ip = local | InternetCapability.Internetworking | InternetCapability.Routing;
        const InternetCapability carrier = ip | InternetCapability.Access;
        void Add(string id, InternetActorKind kind, string region, int staff, decimal cash, decimal funding, InternetCapability tech) =>
            state.Actors.Add(new(id, kind, region, staff, cash, funding, tech));

        // Actors in early starts are prospective participants, not existing network plant or presumed members.
        Add("research-na", InternetActorKind.Research, "NA", 10, 800_000, 48_000, local | InternetCapability.Internetworking);
        Add("research-eu", InternetActorKind.Research, "EU", 9, 700_000, 42_000, local | InternetCapability.Internetworking);
        Add("research-na2", InternetActorKind.Research, "NA", 7, 520_000, 34_000, local | InternetCapability.Internetworking);
        Add("carrier-na", InternetActorKind.Carrier, "NA", 13, 1_300_000, 63_000, local | InternetCapability.Access);
        Add("carrier-na2", InternetActorKind.Carrier, "NA", 10, 900_000, 54_000, local | InternetCapability.Access);
        foreach (string region in Regions.Where(r => r != "NA" && !EconomicRegionCatalog.IsEmerging(r)))
            Add("carrier-" + region.ToLowerInvariant(), InternetActorKind.Carrier, region, 10, 880_000, 49_000, local | InternetCapability.Access);
        // The original composite carrier remains one actor, with its holdings spread across the former market.
        Add("carrier-em", InternetActorKind.Carrier, "SAS", 10, 880_000, 49_000, local | InternetCapability.Access);
        Add("services-eu", InternetActorKind.Firm, "EU", 7, 460_000, 34_000, local);
        Add("services-na", InternetActorKind.Firm, "NA", 7, 460_000, 34_000, local);

        InternetNetwork Node(string id, double mbps, bool implementation = false, int lines = 0, bool web = false, double retail = .056, string market = null)
        {
            string region = market ?? state.Actors.Single(a => a.Id == id).HomeRegionId;
            var node = new InternetNetwork(NetworkId(id, region), id, region, mbps,
                lines > 0 && !implementation ? InternetAccessKind.Proprietary : InternetAccessKind.Internet, true, implementation, lines, web, retail);
            state.Networks.Add(node);
            return node;
        }
        void Link(InternetNetwork a, InternetNetwork b, double mbps) => state.Links.Add(new(LinkId(a.Id, b.Id), a.OwnerId, a.Id, b.Id, mbps));
        if (startYear < 1980) return state;

        state.OpenProtocolProgress = startYear >= 1990 ? OpenStandardWork : 56;
        if (startYear >= 1990) state.OpenProtocolEditorId = "research-na";
        if (startYear >= 1990)
            state.Actors = state.Actors.Select(a => a.Kind == InternetActorKind.Research ? a with { Capabilities = ip }
                : a.Kind == InternetActorKind.Carrier ? a with { Capabilities = carrier }
                : a with { Capabilities = ip }).ToList();
        bool academic = startYear >= 1990;
        bool commercial = startYear >= 2000;
        var na = Node("research-na", academic ? 8 : .056, academic);
        var second = Node("research-na2", academic ? 4 : .056, academic);
        var eu = Node("research-eu", academic ? 4 : .056, academic);
        if (academic) { Link(na, second, 1.544); Link(na, eu, 1.544); }
        if (!commercial)
        {
            Node("carrier-na", academic ? 4 : .45, false, academic ? 2_000 : 150);
            if (academic) Node("carrier-na2", 4, true); // A pilot implementation is not a public Internet service.
            return state;
        }

        state.WebProgress = WebStandardWork;
        state.Actors = state.Actors.Select(a => a.Kind == InternetActorKind.Firm ? a with { Capabilities = ip | InternetCapability.Web } : a).ToList();
        int footprint = startYear >= 2020 ? 10 : startYear >= 2010 ? 4 : 1;
        int backbone = startYear >= 2020 ? 200 : startYear >= 2010 ? 28 : 1;
        double typicalLine = startYear >= 2020 ? 8 : startYear >= 2010 ? 1.5 : .056;
        var commercialNa = Node("carrier-na", 2_400 * backbone, true, 600_000 * footprint, retail: typicalLine);
        var commercialNa2 = Node("carrier-na2", 1_200 * backbone, true, 360_000 * footprint, retail: typicalLine);
        var commercialEu = Node("carrier-eu", 1_800 * backbone, true, 380_000 * footprint, retail: typicalLine);
        var commercialEa = Node("carrier-ea", 1_500 * backbone, true, 280_000 * footprint, retail: typicalLine);

        var commercialAu = Node("carrier-au", 360 * backbone, true, 70_000 * footprint, retail: typicalLine);
        Link(commercialNa, na, 45);
        Link(commercialNa, commercialNa2, 1_200 * backbone);
        Link(commercialNa, commercialEu, 1_400 * backbone);
        Link(commercialNa, commercialEa, 900 * backbone);
        long[] lines = EmpireRegionalEconomyData.SplitMarketUnits(35_000 * footprint, startYear);
        for (int i = 0; i < EconomicRegionCatalog.EmergingIds.Count; i++)
        {
            string region = EconomicRegionCatalog.EmergingIds[i];
            double share = EmpireRegionalEconomyData.MarketShare(region, startYear);
            var localCarrier = Node("carrier-em", 140 * backbone * share, true, (int)lines[i],
                retail: startYear >= 2020 ? 1.5 : .056, market: region);
            Link(commercialEu, localCarrier, 160 * backbone * share);
        }
        Link(commercialEa, commercialAu, 420 * backbone);
        Link(commercialEu, Node("services-eu", 300 * backbone, true, web: true), 150 * backbone);
        Link(commercialNa, Node("services-na", 400 * backbone, true, web: true), 155 * backbone);
        return state;
    }

    internal static decimal NetworkOpex(InternetNetwork n) => !n.Active ? 0m :
        350m + 450m * (decimal)Math.Sqrt(n.RouterMbps) + (n.OpenImplementation ? 450m : 0m) + (n.WebService ? 950m : 0m)
        + NetworkInfrastructure.MonthlyEquipmentCost(n);
    internal static decimal LinkOpex(InternetLink l) => !l.Active ? 0m : 240m + 310m * (decimal)Math.Sqrt(l.Mbps);
    internal static decimal StandbyOpex(InternetRetailPlant plant) => 300m + .16m * plant.Lines;
}
