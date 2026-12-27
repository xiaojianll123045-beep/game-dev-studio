#if DEBUG
using System;
using System.Linq;
using System.Text.Json;

internal static class EcoDemandRegression
{
    internal static void Run()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("eco_demand: " + reason);
        }
        var wallet = HouseholdWallet.Open([2000, 3000, 5003], 100);
        Check(wallet.Parts.Sum(x => x.BudgetCents) == 10003, "rounding across categories");
        wallet.Post(HouseholdUse.Games, "delivery", new(1000, 200, 0, Platform.Console));
        wallet.Post(HouseholdUse.Hardware, "device", new(5001, 0, 0, null));
        wallet.Post(HouseholdUse.Software, "os", new(1000, 0, 0, null));
        wallet.Post(HouseholdUse.Services, "internet", new(3002, 0, 0, null));
        var saved = JsonSerializer.Deserialize<HouseholdWallet>(JsonSerializer.Serialize(wallet));
        saved.Post(HouseholdUse.Games, "delivery", new(1000, 200, 0, Platform.Console));
        saved.Post(HouseholdUse.Games, "late", new(0, 0, 250, null));
        saved.Post(HouseholdUse.Games, "late", new(0, 0, 250, null));
        Check(saved.Available(HouseholdUse.Games) == 200 && saved.Parts.Sum(x => x.SpentCents) == 9553,
            "restored delivery or delayed refund duplicated");
        bool rejected = false;
        try { saved.Post(HouseholdUse.Games, "excess", new(201, 0, 0, null)); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected && saved.Payments.Count == 5, "overspend");

        // Compare a binding category with total purchasing power, keeping prices and requests fixed.
        var mixed = HouseholdWallet.Open([2000, 3000, 5000], 100);
        var service = HouseholdUse.Services;
        mixed.Post(service, "pass/title", new(EcoGameSales.Cents(2, 10), 0, 0, null));
        int limited = EcoGameSales.Affordable(3, 10, mixed.Available(service));
        int pooled = EcoGameSales.Affordable(3, 10, mixed.IncomeCents.Sum() - 2000);
        Check(limited == 1 && pooled == 3, "service envelope comparison");
        mixed.Post(service, "addon/title", new(EcoGameSales.Cents(limited, 10), 0, 0, null));
        mixed.Observe(service, "addon/title", 2, 1000);
        mixed.Observe(service, "addon/title", 2, 1000);
        mixed.Observe(service, "next", 6, 1000);
        var denial = mixed.Denials()[(int)service];
        Check(denial.BlockedUnits == 7 && denial.FlexibleUnits == 2 && denial.ProtectedCents == 5000 &&
            denial.UnfundedCents == 1000 && mixed.Available(HouseholdUse.Hardware) == 5000 &&
            mixed.Parts.Sum(p => p.SpentCents) + denial.FlexibleCents <= mixed.IncomeCents.Sum(),
            "denied units duplicated, hardware savings redirected or household ceiling exceeded");
        var next = HouseholdWallet.Open(mixed.IncomeCents, mixed.Potential);
        next.Post(service, "pass/title/refund", new(0, 0, 2000, null));
        Check(mixed.Available(service) == 0 && next.Available(service) == 3000 &&
            mixed.Parts.Sum(p => p.SpentCents) + next.Parts.Sum(p => p.SpentCents) == 1000,
            "pass refund must preserve addon revenue without funding a new purchase");

        static ConsumerRegionDemand Market() => new() { Population = Enumerable.Repeat(100d, 12).ToArray(),
            Opening = Enumerable.Repeat(50d, 12).ToArray(), Returning = Enumerable.Repeat(2d, 12).ToArray(),
            Funds = Enumerable.Repeat(1d, 12).ToArray() };
        var low = Market();
        var high = Market();
        long[] income = [10000, 500000, 900000];
        GameManager.ExpandConsumerOpening(low, GameManager.DemandPull(0, 100), income);
        GameManager.ExpandConsumerOpening(high, GameManager.DemandPull(5800, 100), income);
        Check(high.Opening.Sum() > low.Opening.Sum() && high.Opening.Take(4).Sum() <= 10.000001 &&
            high.Returning.SequenceEqual(low.Returning), "feedback did not respect purchasing power");
        static decimal Bill(long available) => InternetEconomy.Preview(new(), 0, [new("NA", 1000, 1000, 1, 1, 1)],
            [new("a", "owner", "NA", InternetAccessKind.Internet, 100, 10, true, 1),
             new("b", "owner", "NA", InternetAccessKind.Internet, 100, 10, true, 1)],
            retailBudgetCents: _ => available).Providers.Sum(p => p.Revenue);
        Check(Bill(13999) == 0 && Bill(14000) == 140 && Bill(long.MaxValue) > 140, "shared access budget");
    }
}
#endif
