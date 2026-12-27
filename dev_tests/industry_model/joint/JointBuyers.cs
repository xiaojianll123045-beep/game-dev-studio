#if DEBUG
using System;
using System.Linq;
using System.Text.Json;

public partial class JointCareer
{
    private void Buyers()
    {
        ConsumerListing Title(string id, double price, GameGenre genre = GameGenre.ACT, double reach = 1) =>
            new(id, id, genre, GameTheme.Fantasy, price, 0, Enumerable.Repeat(
                new RegionalMarketOffer(id, 1, price, 24, 1, 80, 80, 80, 1) { Reach = reach }, 4).ToArray());
        ConsumerRegionDemand Clear(double[] memory, params ConsumerListing[] rows)
        {
            var market = ConsumerChoice.OpenRegion("NA", 1990, 100_000, 12_000, 1, 0, null);
            ConsumerChoice.Allocate(market, "NA", 1990, 1, rows, memory);
            for (int i = 0; i < 12; i++)
            {
                double units = market.Awards.Values.Sum(a => a.Cohorts[i]);
                double spend = market.Awards.Values.Sum(a => a.Cohorts[i] * a.Price);
                Check(units <= market.Opening[i] + 1e-6 && spend <= market.Opening[i] * market.Funds[i] + 1e-6, "duplicated cohort " + i);
            }
            return market;
        }
        double[] Bands(ConsumerRegionDemand r, string id = "player") => r.Awards[id].Cohorts.Chunk(4).Select(c => c.Sum()).ToArray();
        var empty = new double[ConsumerChoice.HoldingsLength];
        var gameA = Title("player", 18);
        var peer = Title("ai", 18);
        var baseline = Clear(empty, gameA, peer);
        var reversed = Clear(empty, peer, gameA);
        var cheap = Clear(empty, gameA, Title("ai", 8));
        var expensive = Clear(empty, gameA, Title("ai", 24));
        var hidden = Clear(empty, gameA, Title("ai", 8, reach:0));
        var alone = Clear(empty, gameA);
        foreach (var id in new[] { "player", "ai" })
        {
            Check(baseline.Awards[id].Cohorts.SequenceEqual(reversed.Awards[id].Cohorts), "order dependent " + id);
            var low = Bands(cheap, id); var high = Bands(expensive, id);
            Log("peer-price", new { id, low, high });
            for (int b = 0; b < 3; b++) Check(id == "ai" ? low[b] > high[b] : low[b] < high[b], "substitution band " + b);
        }
        Check(Bands(hidden).SequenceEqual(Bands(alone)) && !hidden.Awards.ContainsKey("ai"), "unreachable competitor");
        var all = Clear(empty, Enum.GetValues<GameGenre>().Select(g => Title(g.ToString(), 18, g)).ToArray());
        Check(all.Awards.Count == 22, "genre fixture incomplete");
        var memory = new double[ConsumerChoice.HoldingsLength];
        var missed = new double[memory.Length];
        var stockout = Clear(missed, gameA, peer);
        ConsumerChoice.Checkout(stockout, stockout.Awards["player"], 0, missed, GameGenre.ACT);
        double sold = Math.Floor(baseline.Awards["player"].Units);
        ConsumerChoice.Checkout(baseline, baseline.Awards["player"], sold, memory, GameGenre.ACT);
        Check(sold > 0 && Math.Abs(memory.Sum() - sold) < 1e-6 && missed.Sum() == 0 && empty.Sum() == 0 && stockout.CheckoutWaiting.Sum() > 0, "purchase memory not actual fulfillment");
        var prior = JsonSerializer.Deserialize<ConsumerGenreHoldings>(JsonSerializer.Serialize(new ConsumerGenreHoldings(1, memory)));
        var recent = ConsumerChoice.RecoverHoldings(prior, 2);
        var later = ConsumerChoice.RecoverHoldings(prior, 25);
        var foreign = Title("player", 18, GameGenre.RPG);
        Check(Bands(Clear(recent, foreign)).SequenceEqual(Bands(Clear(empty, foreign))), "unrelated genre suppressed");
        var next = Bands(Clear(recent, gameA)); var recovered = Bands(Clear(later, gameA)); var control = Bands(alone);
        Check(Bands(Clear(missed, gameA)).SequenceEqual(control), "stockout invented ownership");
        Log("repurchase", new { sold, next, recovered, control });
        for (int b = 0; b < 3; b++) Check(next[b] < recovered[b] && recovered[b] < control[b], "recovery band " + b);
        int lowIndex = ConsumerChoice.HoldingIndex(GameGenre.ACT, 0);
        int highIndex = ConsumerChoice.HoldingIndex(GameGenre.ACT, 8);
        Check(recent[lowIndex] / memory[lowIndex] > recent[highIndex] / memory[highIndex], "tier memory duration");
    }
}
#endif
