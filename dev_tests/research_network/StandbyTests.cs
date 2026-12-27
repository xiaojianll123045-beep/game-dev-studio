#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using static InternetPolicy;
using static InternetEvolution;

public partial class GameManager
{
    internal static void RnStandbyTests()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("standby: " + message);
        }
        static InternetState World(decimal peerCash, int peerLines)
        {
            var s = new InternetState { OpenProtocolProgress = OpenStandardWork };
            s.Actors.Add(new("A", InternetActorKind.Carrier, "NA", 0, peerCash, 0, InternetCapability.None));
            s.Networks.Add(new("P", PlayerId, "NA", 1, OpenImplementation: true, AccessLines: 250));
            s.Networks.Add(new("A", "A", "NA", 1, OpenImplementation: true, AccessLines: peerLines));
            s.Links.Add(new("P~A", PlayerId, "P", "A", 1));
            return s;
        }
        static (InternetMonthResult Result, InternetEconomyMonth Market) Close(InternetState world, decimal money, double accounts, int month = 0, long? playerPrice = null)
        {
            var market = new InternetEconomyState();
            if (playerPrice is long price)
                Check(InternetEconomy.TrySetPrice(market, GetAccessOffers(world).Single(o => o.OwnerId == PlayerId), price), "plan price");
            int clears = 0;
            InternetEconomyMonth Clear(InternetState physical, decimal spendable)
            {
                var paid = InternetEconomy.Close(market, month, [new("NA", accounts, accounts, 1, .5)], GetAccessOffers(physical),
                    _ => { clears++; return true; }, (owner, loss) => loss <= (owner == PlayerId ? spendable : physical.Actors.Single(a => a.Id == owner).Cash));
                Check(paid, "market close refused");
                return market.LastSnapshot;
            }
            var input = new InternetMonthInput(month, PlayerCash: money);
            string before = JsonSerializer.Serialize(world);
            var result = Advance(world, input, Clear);
            Check(before == JsonSerializer.Serialize(world), "edited starting snapshot");
            var replay = Advance(result.State, input, Clear);
            Check(clears == 1 && replay.PlayerInfrastructureOpex == 0 && replay.PlayerCapex == 0 &&
                JsonSerializer.Serialize(replay.State) == JsonSerializer.Serialize(result.State), "duplicate settlement");
            return (result, market.LastSnapshot);
        }
        static InternetNetwork Player(InternetMonthResult result) => result.State.Networks.Single(n => n.OwnerId == PlayerId);
        var outage = Close(World(0, 0), 5_000m, 10_000);
        Check(outage.Market.Providers.Count == 0 && !outage.Result.State.Networks.Single(n => n.OwnerId == "A").Active &&
            Player(outage.Result) is { Active: true, AccessSuspended: false } && outage.Result.PlayerInfrastructureOpex == 2_140m, "same-month disconnect");
        var rejected = Close(World(5_000, 0), 2_500m, 0);
        Check(rejected.Market.Providers.Count == 0 && GetAccessOffers(rejected.Result.State).Count == 1 &&
            rejected.Result.PlayerInfrastructureOpex == 2_140m, "unfunded retail standby");
        var broke = Close(World(5_000, 0), 2_000m, 0);
        Check(broke.Market.Providers.Count == 0 && GetAccessOffers(broke.Result.State).Count == 0 &&
            Player(broke.Result) is { Active: true, AccessSuspended: true, AccessLines: 250 } &&
            broke.Result.State.Links.Single().Active && broke.Result.PlayerInfrastructureOpex == 1_800m, "only retail layer shuts down");
        var exact = Close(World(5_000, 0), 2_140m, 0);
        Check(exact.Result.PlayerInfrastructureOpex == 2_140m && !Player(exact.Result).AccessSuspended, "exact standby balance");
        var recovered = JsonSerializer.Deserialize<InternetState>(JsonSerializer.Serialize(broke.Result.State));
        Check(Player(broke.Result).AccessSuspended && ValidateSaved(recovered), "suspension persists");
        Check(TryQueue(recovered, new(InternetAction.ResumeAsset, "NA"), new(1, PlayerCash: 5_000m), out var resumed, out _), "resume access order refused");
        var online = Close(resumed, 5_000m, 10_000, month: 1);
        Check(online.Market.Providers.Single().Subscribers > 0 && online.Result.PlayerInfrastructureOpex == 1_800m &&
            !Player(online.Result).AccessSuspended, "reconnect paid both retail and standby");
        var diverted = Close(World(5_000, 250), 2_500m, 400, playerPrice: 0);
        Check(diverted.Market.Providers.Single().OwnerId == "A" && diverted.Market.Providers.Single().Subscribers > 0 &&
            diverted.Market.FindRegion("NA").ConnectedAccounts == diverted.Market.Providers.Single().Subscribers &&
            diverted.Result.PlayerInfrastructureOpex == 2_140m, "client reallocation or rejected-plan duplicate cost");
    }
}
#endif
