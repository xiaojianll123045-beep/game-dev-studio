using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed partial class IndustryRivalFirm
{
    // Older saves have no separate launch record. A pending launcher creates it at delivery.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndustryCounterProduct CounterProduct { get; set; }
}

public sealed record IndustryCounterProduct(int Launched, int Fee, int LastMonth = -1, double LastShare = 0,
    int LastOrders = 0, double LastFeeIncome = 0)
{
    internal bool Valid(int savedMonth) => Launched >= 0 && Launched <= savedMonth && Fee is >= 0 and <= 100 &&
        (LastMonth == -1 || LastMonth >= Launched && LastMonth <= savedMonth) &&
        double.IsFinite(LastShare) && LastShare is >= 0 and <= 1 && LastOrders >= 0 &&
        double.IsFinite(LastFeeIncome) && LastFeeIncome >= 0 &&
        (LastOrders > 0 ? LastMonth >= 0 && LastShare > 0 : LastShare == 0);
}

internal static class IndustryCounterProductMarket
{
    // An offer's standalone take-up is the open store's reach times its catalogue appeal
    // and market ramp. Converting it to odds lets the offers share one pool with outside routes.
    internal static double Weight(double reach, double quality, int fee, int age)
    {
        double takeUp = reach * quality * (fee > 30 ? .56 : 1) * Math.Clamp(age / 18d, 0, 1);
        return takeUp / (1 - takeUp);
    }

    internal static int Orders(double demand, double weight, double totalWeight, int capacity) =>
        (int)Math.Min(capacity, Math.Floor(demand * (weight / (1 + totalWeight))));
}

public partial class GameManager
{
    private sealed record CounterProductOffer(IndustryRivalFirm Firm, AIStudio Studio, double Weight, int Capacity);

    // Contractual follower agreements are independent of counter-product orders.
    private sealed record CounterProductClose(double DivertedShare)
    {
        internal IReadOnlySet<string> Firms { get; } = new HashSet<string>(StringComparer.Ordinal);
    }

    private void RegisterCompetitorCounterProduct(IndustryRivalFirm firm, int month)
    {
        int fee = firm.EntrantCommerce?.Channels.Fee ?? IndustryCommerceState.DefaultStoreFee;
        firm.CounterProduct ??= new(month, Math.Clamp(fee, 0, 100));
    }

    private double StoreServiceQuality(double sdk, double performance) =>
        Math.Min(1, .18 + .50 * sdk + .14 * Math.Min(2, performance / Math.Max(1, IndustryTech.RivalPerformance)));

    private double StoreDeliveryCost => 1.65 / Math.Clamp(IndustryTech.StorageBandwidthMultiplier, 1, 5);

    private static bool CounterProductCompatible(CommerceRivalGame game, int month) =>
        game.Release.MarketSales is { FreeToPlay: false } sales &&
        IndustryCommerceModel.Compatible("open", sales.Target?.Platform ?? Platform.PC) &&
        (game.Release.Distribution is not { Exclusive: true } deal || deal.Until >= 0 && month > deal.Until);

    private int CountStoreAdopters(IndustryCommerceTrial trial, IReadOnlySet<string> counterFirms) =>
        trial.Adopters.Keys.Count(name => !counterFirms.Contains(name)) + EntrantChannelCompetition("store", IndustryCommerceModel.Player);

    private double CounterProductDiversion(IEnumerable<CommerceRivalGame> games, CounterProductClose market,
        Func<CommerceRivalGame, double> eligibleBuyers) =>
        games.Where(g => CounterProductCompatible(g, GameMonth)).Sum(eligibleBuyers) * market.DivertedShare;

    internal static (double Reach, double EntitlementLimit) AdjustStoreCompetition(double reach, double ownUnits,
        double thirdPartyOrders, double priorThirdPartyOrders, double accounts, double priorAccounts, double retainedEntitlements)
    {
        double diverted = priorThirdPartyOrders - thirdPartyOrders;
        if (diverted <= 0) return (reach, accounts * 10);
        double priorOrders = ownUnits * reach + priorThirdPartyOrders;
        // A smaller inflow must not revoke licences carried into this settlement.
        double carried = Math.Min(priorAccounts * 10, retainedEntitlements);
        return (reach * (1 - diverted / priorOrders), Math.Max(accounts * 10, carried));
    }

    private CounterProductOffer ReadCounterProductOffer(IndustryRivalFirm firm, IndustryCommerceConcept store, double delivery)
    {
        if (!IndependentRival(firm) || RivalStudio(firm.Name) is not { } studio) return null;
        // An already operating ordinary store is one business, not a second copy of this offer.
        if (firm.EntrantCommerce?.Channels.Trials.GetValueOrDefault(store.Id) is
            { Paused: false, Failed: < 0, LastOperated: >= 0 } existing && existing.LastOperated >= GameMonth - 1) return null;
        double budget = Math.Floor(Math.Min(CompetitorOperatingWallet(firm, studio), (double)studio.Wallet.Available));
        int capacity = (int)Math.Clamp(Math.Floor((budget - store.Monthly) / delivery), 0, int.MaxValue);
        if (capacity == 0) return null;

        var product = firm.CounterProduct;
        int age = GameMonth - product.Launched;
        var channel = new IndustryCommerceState { Fee = product.Fee };
        double reach = IndustryCommerceModel.Reach(channel, 0, age, 0, false);
        double quality = StoreServiceQuality(firm.Sdk, firm.Performance);
        return new(firm, studio, IndustryCounterProductMarket.Weight(reach, quality, product.Fee, age), capacity);
    }

    private double PlayerCounterProductWeight(IndustryCommerceConcept store, CommerceMarket market)
    {
        if (Distribution.Platform != "open" || _res.Money < store.Monthly ||
            CommerceTrial(store.Id) is not { Joined: >= 0, Paused: false, Failed: < 0 } trial ||
            trial.Joined >= GameMonth || !CommerceReady(store.Id, market)) return 0;
        int age = GameMonth - trial.Joined;
        double ceiling = Math.Min(market.Capacity, market.MarketSize * 6);
        int competitors = trial.Adopters.Count + EntrantChannelCompetition(store.Id, IndustryCommerceModel.Player);
        double reach = IndustryCommerceModel.Reach(Distribution, ceiling, age, competitors, Distribution.CampaignUntil >= GameMonth);
        if (CommerceComputeBypass) reach *= .65;
        double quality = StoreServiceQuality(IndustryTech.SdkEase, IndustryTech.EffectivePerformance);
        return IndustryCounterProductMarket.Weight(reach, quality, Distribution.Fee, age);
    }

    private CounterProductClose CloseCounterProductMarket(CommerceMarket market)
    {
        var launched = MarketRivals.Firms.Where(f => f.CounterProduct is { } p && p.Launched < GameMonth)
            .OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
        if (launched.Length == 0) return null;

        // The normal commerce tick closes once. A retry uses the persisted close, including zero
        // orders, without charging again or recalculating a past share from new receipts.
        var closed = launched.Where(f => f.CounterProduct.LastMonth == GameMonth).ToArray();
        if (closed.Length > 0) return ClosedCounterProductShare(closed);

        var store = IndustryCommerceConcept.All.First(c => c.Id == "store");
        var publishers = market.Rivals.Where(g => CounterProductCompatible(g, GameMonth)).GroupBy(g => g.Owner)
            .OrderBy(g => g.Key.Name, StringComparer.Ordinal)
            .Select(g => (Studio: g.Key, Buyers: g.Sum(r => r.Buyers))).ToArray();
        double demand = publishers.Sum(r => r.Buyers);
        double delivery = StoreDeliveryCost;
        var offers = demand > 0 && DigitalStoreAvailable ? launched.Select(f => ReadCounterProductOffer(f, store, delivery))
            .OfType<CounterProductOffer>().ToArray() : Array.Empty<CounterProductOffer>();
        double totalWeight = offers.Length == 0 ? 0 : offers.Sum(o => o.Weight) + PlayerCounterProductWeight(store, market);

        // The roster forecasts shelf reach. Publisher fees are transferred only by booked orders.
        var funded = new Dictionary<IndustryRivalFirm, int>();
        foreach (var offer in offers) {
            int expected = IndustryCounterProductMarket.Orders(demand, offer.Weight, totalWeight, offer.Capacity);
            var prior = offer.Firm.GameMediaIncome?.Read(GameMonth - 1);
            double operatingCost = store.Monthly + (prior?.ExternalStoreOrders ?? 0) * delivery;
            if (expected > 0 && PayEntrantCommerce(offer.Firm, offer.Studio, Math.Ceiling(operatingCost), "commerce/store/counter"))
                funded.Add(offer.Firm, expected);
        }
        foreach (var firm in launched) {
            int expected = funded.GetValueOrDefault(firm);
            var prior = firm.GameMediaIncome?.Read(GameMonth - 1);
            firm.CounterProduct = firm.CounterProduct with { LastMonth = GameMonth,
                LastOrders = (int)Math.Min(int.MaxValue, prior?.StoreOrders ?? 0), LastFeeIncome = prior?.StoreFees ?? 0,
                LastShare = expected > 0 ? expected / demand : 0 };
        }
        return ClosedCounterProductShare(launched);
    }

    private static CounterProductClose ClosedCounterProductShare(IEnumerable<IndustryRivalFirm> firms)
    {
        double soldShare = Math.Min(1, firms.Sum(f => f.CounterProduct.LastShare));
        return soldShare > 0 ? new(soldShare) : null;
    }
}
