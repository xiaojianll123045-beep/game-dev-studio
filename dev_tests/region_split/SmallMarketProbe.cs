#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using WorldEconomy;

public partial class GameDevManager
{
    internal static void VerifySmallMarket()
    {
        static void Check(bool ok, string label) => RegionSplitProbe.Require(ok, "small market: " + label);
        static double[] Vector(double value = 0) => Enumerable.Repeat(value, ConsumerChoice.CohortCount).ToArray();
        static bool Equal(double a, double b) => Math.Abs(a - b) < 1e-9;

        ConsumerRegionDemand Scenario(string label, (string Id, int Cohort, double Units, double Fresh, double Price)[] titles,
            int expected, Func<string, bool> route = null, string incompatible = null, bool invalidPrice = false)
        {
            var market = new ConsumerRegionDemand { Population = Vector(100), Opening = Vector(10), Funds = Vector(20),
                Returning = Vector(2), Used = Vector(), Waiting = Vector(), CheckoutWaiting = Vector() };
            foreach (var (id, cohort, units, fresh, price) in titles)
            {
                var total = Vector(); var opening = Vector();
                total[cohort] = units; opening[cohort] = fresh;
                market.Awards.Add(id, new(price, total) { OpeningCohorts = opening });
            }
            double[] totalByCohort = Vector(), freshByCohort = Vector();
            for (int i = 0; i < totalByCohort.Length; i++)
            {
                totalByCohort[i] = market.Awards.Values.Sum(a => a.Cohorts[i]);
                freshByCohort[i] = market.Awards.Values.Sum(a => a.OpeningCohorts[i]);
            }
            var basis = market.Awards.ToDictionary(p => p.Key, p => (int)Math.Floor(p.Value.Units), StringComparer.Ordinal);
            foreach (var (id, units) in basis.Where(row => row.Value > 0))
                market.Awards[id].Routes = units == 1
                    ? [new(Platform.PC, "pc", null, 0, null, true, 1)]
                    : [new(Platform.PC, "pc", null, 0, null, true, 1), new(Platform.Console, "console", null, 0, null, true, units - 1)];
            var originalRoutes = market.Awards.ToDictionary(row => row.Key, row => row.Value.Routes);
            if (incompatible != null) basis.Remove(incompatible);
            var extras = ApportionSmallMarket(market, 701, 24, "CAM", basis, id => {
                if (route != null && !route(id)) return false;
                Check(originalRoutes[id].Length == 0, "whole title cannot get an extra");
                market.Awards[id].Routes = [new(Platform.PC, "pc", null, 0, null, true, 1)];
                return true;
            });
            Check(basis.Where(row => row.Value > 0).All(row => ReferenceEquals(originalRoutes[row.Key], market.Awards[row.Key].Routes)),
                label + " original routes and their whole orders");
            Check(extras.Count == expected, label + " integer order count");
            for (int i = 0; i < totalByCohort.Length; i++)
                Check(Equal(totalByCohort[i], market.Awards.Values.Sum(a => a.Cohorts[i])) &&
                    Equal(freshByCohort[i], market.Awards.Values.Sum(a => a.OpeningCohorts[i])), label + " cohort conservation");
            if (!invalidPrice) Check(market.Valid(market.Awards.Keys.ToHashSet()), label + " valid buyer state");
            GD.Print($"REGION ROUND FIXTURE {label} extra={extras.Count} mass={totalByCohort.Sum():R} fresh={freshByCohort.Sum():R}");
            return market;
        }

        Scenario("under-one", [("a", 0, .42, .42, 10), ("b", 0, .41, .41, 10)], 0);
        Scenario("exact-pooled-unit", [("a", 0, .50, .50, 10), ("b", 0, .50, .50, 10)], 1);
        var combined = Scenario("same-cohort", [("a", 0, .60, .60, 10), ("b", 0, .55, .55, 10)], 1);
        var reversed = Scenario("reordered", [("b", 0, .55, .55, 10), ("a", 0, .60, .60, 10)], 1);
        Check(combined.Awards.All(p => p.Value.Cohorts.SequenceEqual(reversed.Awards[p.Key].Cohorts)), "stable input order");
        var tied = Scenario("tie", [("a", 0, .60, .60, 10), ("b", 0, .60, .60, 10)], 1);
        var tiedReverse = Scenario("tie-reordered", [("b", 0, .60, .60, 10), ("a", 0, .60, .60, 10)], 1);
        Check(tied.Awards.All(p => p.Value.Cohorts.SequenceEqual(tiedReverse.Awards[p.Key].Cohorts)), "stable tie order");
        Scenario("exact-integer", [("a", 0, 1, 1, 10), ("b", 0, 2, 2, 10)], 0);
        Scenario("two-existing-routes-plus-fractions", [("multi", 0, 2.25, 2.25, 10), ("a", 0, .60, .60, 10), ("b", 0, .55, .55, 10)], 1);
        Scenario("cross-band", [("a", 0, .60, .60, 10), ("b", 4, .55, .55, 10)], 0);
        Scenario("cross-taste", [("a", 0, .60, .60, 10), ("b", 1, .55, .55, 10)], 0);
        Scenario("price-outside-cohort", [("a", 0, .60, .60, 10), ("b", 0, .55, .55, 20.01)], 0, invalidPrice: true);
        Scenario("returning-only", [("a", 0, .60, 0, 10), ("b", 0, .55, 0, 10)], 0);
        Scenario("incompatible-route", [("a", 0, .60, .60, 10), ("b", 0, .55, .55, 10)], 0, incompatible: "b");
        Scenario("pool-multiple-orders", [("a", 0, .82, .82, 10), ("b", 0, .62, .62, 10),
            ("c", 0, .59, .59, 10), ("d", 0, .65, .65, 10)], 2);
        Scenario("closed-route", [("a", 0, .60, .60, 10), ("b", 0, .55, .55, 10)], 0, _ => false);

        var winner = combined.Awards.Single(p => p.Value.Units >= 1);
        var wallet = new ConsumerSettlementLedger();
        for (int band = 0; band < ConsumerChoice.IncomeBands; band++)
            wallet.OpenPool(new(24, "CAM", band), ConsumerSettlementLedger.OpeningFunding(combined, band));
        var low = new ConsumerPoolKey(24, "CAM", 0);
        var buy = new ConsumerPurchaseKey(24, 1, winner.Key, "CAM", "directPhysical", "probe");
        Check(!wallet.TryAuthorize(buy with { Slice = "over-price" }, low, 1, 2001), "individual affordability");
        Check(!wallet.TryAuthorize(buy with { Slice = "over-units" }, low, 41, 1000), "budget and unit ceiling");
        Check(wallet.TryAuthorize(buy, low, 1, 1000), "authorize one payable unit");
        var voucher = new VoucherId(24, "probe", "title-direct", winner.Key, 1);
        var delivery = new ConsumerDelivery(24, "probe-delivery", 1, 0, 1000, 0, 1);
        var capture = wallet.Capture(buy, delivery, voucher);
        Check(wallet.Capture(buy, delivery, voucher) == capture, "duplicate capture");
        var snapshot = wallet.Snapshot();
        var restored = ConsumerSettlementLedger.Restore(JsonSerializer.Deserialize<ConsumerSettlementSnapshot>(JsonSerializer.Serialize(snapshot)));
        restored.Capture(buy, delivery, voucher);
        Check(JsonSerializer.Serialize(restored.Snapshot()) == JsonSerializer.Serialize(snapshot), "saved wallet and replay");
        foreach (var pool in snapshot.Pools)
        {
            long paid = pool.OpeningCents - pool.AvailableCents - pool.HeldCents;
            Check(paid == (pool.Pool.IncomeBand == 0 ? 1000 : 0) && pool.HeldCents == 0, "per-band cash");
            GD.Print($"REGION ROUND WALLET band={pool.Pool.IncomeBand} opening={pool.OpeningCents} balance={pool.AvailableCents} paid={paid}");
        }

        var copy = JsonSerializer.Deserialize<ConsumerRegionDemand>(JsonSerializer.Serialize(combined));
        var genre = GameGenre.ACT;
        foreach (var (id, award) in combined.Awards)
        {
            ConsumerChoice.Checkout(combined, award, id == winner.Key ? 1 : 0, new double[ConsumerChoice.HoldingsLength], genre);
            ConsumerChoice.Checkout(copy, copy.Awards[id], 0, new double[ConsumerChoice.HoldingsLength], genre);
        }
        var next = ConsumerChoice.OpenRegion("CAM", 1982, 1000, 100, 20, 0, combined);
        var restoredNext = ConsumerChoice.OpenRegion("CAM", 1982, 1000, 100, 20, 0,
            JsonSerializer.Deserialize<ConsumerRegionDemand>(JsonSerializer.Serialize(combined)));
        Check(Equal(combined.Used.Sum(), 1.15) && combined.CheckoutWaiting.Sum() < copy.CheckoutWaiting.Sum() &&
            Equal(combined.CheckoutWaiting.Sum(), .075) && Equal(copy.CheckoutWaiting.Sum(), .575) &&
            next.Returning.Sum() > 0 && next.Returning.Sum() <= combined.CheckoutWaiting.Sum() &&
            next.Returning.SequenceEqual(restoredNext.Returning), "waiting enters following month once");
        GD.Print($"REGION ROUND WAITING used={combined.Used.Sum():R} paidWaiting={combined.CheckoutWaiting.Sum():R} unfilledWaiting={copy.CheckoutWaiting.Sum():R} nextReturning={next.Returning.Sum():R}");
    }
}
#endif
