#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal static class ConsumerChoiceProbe
{
    internal static void Run()
    {
        static void Check(bool condition, string clue)
        {
            if (!condition) throw new InvalidOperationException("ConsumerChoice: " + clue);
        }
        static bool Near(double a, double b) => Math.Abs(a - b) < .0001;
        static ConsumerRegionDemand Opening(string region = "NA", int year = 2000, double income = 1,
            ConsumerRegionDemand previous = null) => ConsumerChoice.OpenRegion(region, year, 100_000, 12_000, income, .2, previous);
        static ConsumerListing Offer(string id, GameGenre genre = GameGenre.RPG, double price = 20, string company = null) =>
            ConsumerChoice.PublicListing(id, company ?? id, genre, GameTheme.Fantasy, price, 70, 45, 1);
        static double Units(ConsumerRegionDemand demand, string id) => demand.Awards.GetValueOrDefault(id)?.Units ?? 0;
        static double Band(ConsumerRegionDemand demand, string id, int band) =>
            demand.Awards.GetValueOrDefault(id)?.Cohorts.Skip(band * 4).Take(4).Sum() ?? 0;
        static ConsumerRegionDemand Allocate(ConsumerListing[] offers, double income = 1, double[] holdings = null)
        {
            var market = Opening(income: income);
            ConsumerChoice.Allocate(market, "NA", 2000, income, offers, holdings ?? new double[ConsumerChoice.HoldingsLength]);
            return market;
        }

        Check(Near(ConsumerChoice.DistinctHouseholds(100, 100, 100), 170), "devices do not clone the full audience");
        var allGenres = Enum.GetValues<GameGenre>().Select(genre => Offer(genre.ToString(), genre)).ToArray();
        Check(allGenres.Length == 22 && ConsumerChoice.HoldingsLength == 264, "every title genre has exactly one memory slot per cohort");
        var full = Allocate(allGenres);
        var reversed = Allocate(allGenres.Reverse().ToArray());
        for (int i = 0; i < ConsumerChoice.CohortCount; i++)
        {
            double selected = full.Awards.Values.Sum(award => award.Cohorts[i]);
            double spend = full.Awards.Values.Sum(award => award.Cohorts[i] * award.Price);
            Check(selected + full.Waiting[i] < full.Opening[i], "22 genres share one finite intake with abandonment");
            Check(spend <= full.Opening[i] * full.Funds[i], "affordability conserves each cohort currency budget");
        }
        foreach (var offer in allGenres)
            Check(Near(Units(full, offer.Id), Units(reversed, offer.Id)), "sorting and allocation independent of studio iteration order");

        var player = Offer("player", company: "group");
        var rival = Offer("rival", price: 39);
        var oldPrice = Allocate([player, rival]);
        var reverseCheckout = Allocate([rival, player]);
        var memoryForward = new double[ConsumerChoice.HoldingsLength];
        var memoryReverse = new double[ConsumerChoice.HoldingsLength];
        var forwardCheckout = Allocate([player, rival]);
        ConsumerChoice.Checkout(forwardCheckout, forwardCheckout.Awards["player"], 100, memoryForward, GameGenre.RPG);
        ConsumerChoice.Checkout(forwardCheckout, forwardCheckout.Awards["rival"], 70, memoryForward, GameGenre.RPG);
        ConsumerChoice.Checkout(reverseCheckout, reverseCheckout.Awards["rival"], 70, memoryReverse, GameGenre.RPG);
        ConsumerChoice.Checkout(reverseCheckout, reverseCheckout.Awards["player"], 100, memoryReverse, GameGenre.RPG);
        Check(memoryForward.Zip(memoryReverse, Near).All(equal => equal) && Near(memoryForward.Sum(), 170) &&
            forwardCheckout.CheckoutWaiting.Zip(reverseCheckout.CheckoutWaiting, Near).All(equal => equal),
            "exchanging checkout order preserves reservations, actual holdings and failed demand");
        var cut = Allocate([player, rival with { Price = 17 }]);
        for (int band = 0; band < 3; band++)
        {
            Check(Band(cut, "player", band) < Band(oldPrice, "player", band), "same-genre rival cut diverts demand at every income");
            Check(Band(cut, "rival", band) > Band(oldPrice, "rival", band), "same-genre rival cut increases its own orders");
        }
        var invisible = rival with { TasteOffers = rival.TasteOffers.Select(o => o with { Reach = 0, ReachLimit = 0 }).ToArray() };
        Check(Near(Units(Allocate([player]), "player"), Units(Allocate([player, invisible]), "player")), "unreachable rivals cannot divert demand");
        var paired = Allocate([player, Offer("sibling", company: "group")]);
        var independent = Allocate([player, Offer("sibling")]);
        Check(Units(paired, "player") < Units(Allocate([player]), "player"), "sibling cannibalizes original");
        Check(Units(paired, "player") + Units(paired, "sibling") < Units(independent, "player") + Units(independent, "sibling"),
            "duplicate publisher listings share attention");
        Check(Units(Allocate([player, Offer("other-genre", GameGenre.FPS)]), "player") < Units(Allocate([player]), "player"), "cross-genre substitution is observable");
        Check(Band(Allocate([Offer("price", price: 35)], .80), "price", 0) == 0 &&
            Band(Allocate([Offer("price", price: 35)], 1.5), "price", 0) > 0, "nominal purchasing power changes affordability at fixed price");
        Check(Opening("EM", 1980).Population[0] > Opening("EM", 2020).Population[0], "income shares evolve by geography and era");
        Check(Units(Allocate([player with { Theme = GameTheme.Workplace }]), "player") != Units(Allocate([player]), "player"), "theme affects preference");

        var failed = Allocate([player]);
        var emptyHoldings = new double[ConsumerChoice.HoldingsLength];
        ConsumerChoice.Checkout(failed, failed.Awards["player"], 0, emptyHoldings, GameGenre.RPG);
        Check(emptyHoldings.All(value => value == 0) && failed.CheckoutWaiting.Sum() > 0, "stockout waits without holding");
        var returned = Opening(previous: failed);
        Check(returned.Returning.Sum() > 0 && returned.Returning.Sum() < failed.CheckoutWaiting.Sum() + failed.Waiting.Sum(),
            "some waiting buyers return once while others abandon");
        Check(Opening(previous: returned).Returning.Sum() == 0, "returning demand is not copied into a third month");
        var acquired = Allocate([player]);
        var holdings = new double[ConsumerChoice.HoldingsLength];
        var sale = acquired.Awards["player"];
        ConsumerChoice.Checkout(acquired, sale, 250, holdings, GameGenre.RPG);
        Check(Near(holdings.Sum(), 250) && acquired.CheckoutWaiting.Sum() > 0, "partial checkout reconciles holds and waiting");
        var paid = GameTradeMath.Settle(null, "NA", GameTradeRoute.DirectDigital, null, null, 0, 0,
            4, 2, 1, 0, 3, 20, 1, 0, 0);
        var freeLine = paid with { Paid = 7, Price = 0, Pirated = 0, Refunds = 0 };
        var used = paid with { Paid = 0, Used = 3 };
        var preorder = paid with { Paid = 4, Preorders = 5, Refunds = 1 };
        Check(ConsumerChoice.AcquiredCopies(paid) == (4, 0), "piracy, refunds and stockout add no commercial holding");
        Check(ConsumerChoice.AcquiredCopies(freeLine) == (7, 0) && ConsumerChoice.AcquiredCopies(used) == (3, 0),
            "free deliveries and acquired used games count as holdings");
        Check(ConsumerChoice.AcquiredCopies(preorder) == (0, 4), "fulfilled preorders credit only delivered net copies and never ordinary demand");
        double usedBefore = acquired.Used.Sum();
        ConsumerChoice.RecordPreorderPossession(acquired, GameGenre.RPG, 20, ConsumerChoice.AcquiredCopies(preorder).Preordered, holdings);
        Check(Near(holdings.Sum(), 254) && Near(acquired.Used.Sum(), usedBefore), "preorders update memory once without charging current buying slots");
        var regionalOrders = new List<GameRegionOrder> { new("NA", Platform.PC, 60, 20), new("NA", Platform.Console, 40, 20),
            new("EU", Platform.PC, 100, 20) };
        int launchOverlap = ConsumerChoice.ApplyPreorderOverlap(regionalOrders, "NA", 100, .65);
        Check(launchOverlap == 65 && regionalOrders.Where(row => row.Region == "NA").Sum(row => row.Units) == 35 &&
            regionalOrders.Where(row => row.Region == "NA").Sum(row => row.Gross) == 700 && regionalOrders[2].Units == 100,
            "preorder overlap changes local ordinary orders only and preserves their per-copy price");
        Check(ConsumerChoice.ApplyPreorderOverlap([new("EU", Platform.PC, 100, 20)], "NA", 100, .65) == 0,
            "unreachable preorder region never removes another region's demand");

        (double Waiting, double Returning, double Holdings, double Gross) Launch(int walkUpPaid, int preorderPaid, int deducted)
        {
            var area = Opening();
            var slots = new double[ConsumerChoice.CohortCount];
            slots[0] = 100;
            var award = new ConsumerAward(20, slots) { Routes = [new(Platform.PC, null, null, 0, null, false, 100)] };
            var cash = GameTradeMath.Settle(null, "NA", GameTradeRoute.DirectDigital, null, null, 0, 0,
                walkUpPaid, 0, 0, 0, 100 - deducted - walkUpPaid, 20, 1, 0, 0);
            var advance = GameTradeMath.Settle(null, "NA", GameTradeRoute.DirectDigital, null, null, 0, 0,
                preorderPaid, 0, 0, 0, 100 - preorderPaid, 20, 1, 0, 0, preorders: preorderPaid);
            var memory = new double[ConsumerChoice.HoldingsLength];
            ConsumerChoice.Checkout(area, award, ConsumerChoice.AcquiredCopies(cash).WalkUp, memory, GameGenre.RPG, deducted);
            ConsumerChoice.RecordPreorderPossession(area, GameGenre.RPG, 20, ConsumerChoice.AcquiredCopies(advance).Preordered, memory);
            Check(Near(area.Used.Sum(), 100), "overlapping preorders reserve their original slot only once");
            return (area.CheckoutWaiting.Sum(), Opening(previous: area).Returning.Sum(), memory.Sum(), cash.Gross + advance.Gross);
        }
        var fullyDelivered = Launch(35, 100, launchOverlap);
        Check(Near(fullyDelivered.Waiting, 0) && Near(fullyDelivered.Returning, 0) && Near(fullyDelivered.Holdings, 135) &&
            Near(fullyDelivered.Gross, 2700), "35 walk-ups and 100 delivered preorders have no duplicate waiting or cash");
        var preorderShortage = Launch(35, 20, launchOverlap);
        Check(Near(preorderShortage.Waiting, 0) && Near(preorderShortage.Holdings, 55),
            "undelivered preorder copies stay on the preorder path instead of entering ordinary waiting");
        var walkUpShortage = Launch(15, 100, launchOverlap);
        Check(Near(walkUpShortage.Waiting, 12) && Near(walkUpShortage.Returning, 8.64) && Near(walkUpShortage.Holdings, 115) &&
            Near(walkUpShortage.Gross, 2300), "only 20 genuinely unfilled ordinary orders contribute carryover");
        var specific = (double[])holdings.Clone();
        specific[ConsumerChoice.HoldingIndex(GameGenre.RPG, 0)] = 1500;
        specific[ConsumerChoice.HoldingIndex(GameGenre.RPG, 8)] = 1500;
        var memory = new ConsumerGenreHoldings(8, specific);
        var recovered = ConsumerChoice.RecoverHoldings(memory, 20);
        Check(recovered[0] > recovered[8] && recovered[0] < specific[0], "affluent households regain same-genre demand faster, with aging for everyone");
        Check(Units(Allocate([player], holdings: specific), "player") < Units(Allocate([player]), "player"), "same-genre followup is crowded by actual holdings");
        Check(Near(Units(Allocate([Offer("fresh", GameGenre.FPS)], holdings: specific), "fresh"),
            Units(Allocate([Offer("fresh", GameGenre.FPS)]), "fresh")), "unrelated genre is not blocked by holding memory");
        var monthly = new ConsumerChoiceState { LastMonth = 8, Catalog = ["player"] };
        monthly.Regions.Add("NA", Allocate([player]));
        monthly.Regions["NA"].Awards["player"].Routes = [new(Platform.PC, "DOS", "DOS", 0, null, false, 100)];
        monthly.Holdings.Add("NA", memory);
        string before = JsonSerializer.Serialize(monthly);
        var copy = JsonSerializer.Deserialize<ConsumerChoiceState>(before);
        Check(ConsumerChoiceState.Valid(copy, 8) && copy.Holdings["NA"].Units.SequenceEqual(specific) &&
            copy.Regions["NA"].Awards["player"].Routes.SequenceEqual(monthly.Regions["NA"].Awards["player"].Routes),
            "mid-market JSON roundtrip preserves opening quotes, selected routes and holdings");
        Check(!ConsumerChoiceState.Valid(copy, 7), "future dated memory and awards are rejected");
        var unknown = ConsumerChoice.Preview("NA", 2000, 1, 100_000, GameGenre.RPG, GameTheme.Fantasy, null, 70, []);
        var free = ConsumerChoice.Preview("NA", 2000, 1, 100_000, GameGenre.RPG, GameTheme.Fantasy, 0, 70, []);
        var priced = ConsumerChoice.Preview("NA", 2000, 1, 100_000, GameGenre.RPG, GameTheme.Fantasy, 40, 70, []);
        Check(unknown[0].Reason == "price_unknown" && unknown[0].Attraction > 0 && free[0].Attraction > unknown[0].Attraction,
            "unknown is a price-neutral preference preview, distinct from a free launch");
        Check(priced[0].Reason == "over_budget" && priced[0].Attraction == 0 && priced[1].Attraction > 0 && priced[2].Attraction > 0,
            "preview matches directional affordability and exposes a reason per income band");
        Check(JsonSerializer.Serialize(monthly) == before, "preview cannot mutate persistent inputs");

        CompetitorGameReleaseReport Public(string id, int released, int available) => new(1, id, id, "studio", "Studio",
            released, released, available, GameGenre.RPG, GameTheme.Fantasy, 0);
        CompetitorGameReleaseReport[] reports = [Public("recent", 12, 13), Public("at-age-12", 8, 9),
            Public("too-old", 7, 8), Public("not-disclosed", 19, 21)];
        var reportOnly = new List<ConsumerListing>();
        var noComparables = GameManager.AddPublishedConsumerReports(reportOnly, reports, GameGenre.RPG, 20);
        Check(noComparables.ReportCount == 2 && noComparables.ComparablePrice == null && reportOnly.All(listing => listing.OmitPrice),
            "only disclosed recent titles contribute and missing prices impose no fabricated affordability cutoff");
        var even = new List<ConsumerListing> { Offer("local-1", price: 20), Offer("local-2", price: 40), Offer("local-free", price: 0) };
        var observed = GameManager.AddPublishedConsumerReports(even, reports, GameGenre.RPG, 20);
        Check(observed == (30d, 2) && even.Where(listing => listing.Company == "studio").All(listing => listing.Price == 30 && !listing.OmitPrice),
            "finite local paid comparables supply the median in nominal ticket units");
        var lowPower = ConsumerChoice.Preview("EM", 1985, .6, 100_000, GameGenre.RPG, GameTheme.Fantasy, 30, 70, reportOnly);
        var highPower = ConsumerChoice.Preview("NA", 2020, 1.4, 100_000, GameGenre.RPG, GameTheme.Fantasy, 30, 70, reportOnly);
        Check(lowPower[0].Reason == "over_budget" && highPower[0].Attraction > 0 && highPower[1].Attraction > lowPower[1].Attraction,
            "same ticket amount responds to geography, time and purchasing power");
    }
}
#endif
