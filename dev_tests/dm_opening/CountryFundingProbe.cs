#if DM_OPENING_PROBE || DM_SAVINGS_PROBE
using System;
using System.Linq;
using System.Text.Json;

internal static class CountryFundingProbe
{
    internal static GameManager Create(bool reverse = false)
    {
        var manager = new GameManager();
        var groups = manager.DynamicMarket.Cohorts.Groups;
        foreach (var economy in EconomicRegionCatalog.Economies("AU"))
        {
            string id = economy.Code;
            groups.Add(Group(id, "a-equipped", 2, true));
            groups.Add(Group(id, "b-potential", 3, false));
        }
        if (reverse) groups.Reverse();
        return manager;
    }

    private static DmCohortGroup Group(string economy, string id, long count, bool equipped)
    {
        id = economy + ":" + id;
        var layer = new DmCohortLayer { Id = id, Count = count };
        if (equipped) layer.Devices.Add("original", new("original", "PC"));
        return new() { Id = id, EconomyId = economy, ClassId = "0", CurrencyId = "legacy-market-cent",
            HardConstraintId = equipped ? "opening-census-complete" : "opening-potential-population", Layers = [layer] };
    }

    internal static void Require(bool check, string message)
    {
        if (!check) throw new InvalidOperationException(message);
    }

    internal static void Verify()
    {
        var a = Create();
        var b = Create(reverse: true);
        var restored = JsonSerializer.Deserialize<DmCohortState>(JsonSerializer.Serialize(b.DynamicMarket.Cohorts));
        b.DynamicMarket.Cohorts.Groups = restored.Groups;
        HouseholdWallet Book() => HouseholdWallet.Open([1010, 0, 0], 0);
        var wallet = Book();
        a.OpenCountryProbe(1, wallet);
        b.OpenCountryProbe(1, Book());
        var groups = a.DynamicMarket.Cohorts.Groups;
        var layers = groups.SelectMany(group => group.Layers).ToArray();
        var slotKeys = layers.SelectMany(DmCountryUnits.Households).SelectMany(span => Enumerable.Range((int)span.Start,
            (int)span.Count).Select(index => (span.SourceId, index))).ToArray();
        Require(slotKeys.Length == 5 * EconomicRegionCatalog.Economies("AU").Count && slotKeys.Distinct().Count() == slotKeys.Length,
            "Each original country household slot appears once");
        Require(groups.Where(group => group.EconomyId == "AUS").All(group => group.Layers.Sum(layer => layer.Count * layer.WalletMinor) > 0),
            "Same-country equipped and potential households both receive funding");
        Require(layers.All(layer => layer.CashByUse?.TotalMinor == layer.AvailableMinor), "Exact ordinary balances match all four uses");
        foreach (var use in Enum.GetValues<DmUnitCashUse>())
            Require(layers.Sum(layer => layer.Count * layer.CashByUse.Value.For(use)) == wallet.BaseFunding((HouseholdUse)use),
                "Regional source cents reconcile for " + use);
        Require(layers.Sum(layer => layer.Count * layer.WalletMinor) == 1010 && wallet.Payments.Count == 0,
            "Opening allocates budget without posting consumption");
        string Result(GameManager manager) => JsonSerializer.Serialize(manager.DynamicMarket.Cohorts.Groups.OrderBy(group => group.Id));
        string closing = Result(a);
        Require(closing == Result(b), "Same seed reproduces opening after serialized and reordered M0");
        a.OpenCountryProbe(1, Book());
        Require(closing == Result(a), "Same-month open cannot allocate twice");

        const long population = 1000001;
        var large = DmCountryUnits.Freeze(null, 1, [new("IND", population, "zero-PC-fixture")],
            [new("IND", new("india", 0, population), DmCountryComputerAccess.WithoutComputer)]);
        DmCountryUnits.Validate(large, 1);
        var snapshot = large.Economies["IND"];
        Require(snapshot.ComputerUsers == 0 && snapshot.UserUnits?.UnitCount == 0 && snapshot.Tier.EffectiveSize == 100 &&
            snapshot.PotentialTier?.EffectiveSize == 100000 && snapshot.PotentialUnits == new DmCountryUnitPartition(100000, 10, 1) &&
            large.CohortsBySource["india"].Single().CountInUnit(10) == 1, "Independent zero-PC large-country tier keeps one-person remainder");
        Console.WriteLine($"PASS production opening budget=1010 slots={slotKeys.Length} uses=101/505/101/303; zero-PC independent tier 100000 with remainder 1");
    }
}
#endif
