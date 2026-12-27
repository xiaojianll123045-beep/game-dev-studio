#if DM_GENRE_PROBE
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

internal static class GenreProbe
{
    private const string Genre = "PZL";
    private const string Slice = "middle";
    private static readonly DmGenreAudience[] Audiences =
        [new("USA", Slice, 10_000), new("JPN", Slice, 10_000), new("DEU", Slice, 10_000)];
    private static readonly DmGenreContact Demo = new("demo-usa", "onsite-event", "USA", Slice, Genre,
        DmGenreContactKind.Demo, .65, .95, "first-work");
    private static readonly DmGenreRoute Route = new("us-jp", "USA", "JPN", Slice, "media", 2,
        .8, .8, .8, .8, .8, .8);

    private static void Main()
    {
        FirstContactAndCrossBorder();
        ExperienceFreeze();
        DuplicateSources();
        DefaultRoutes();
        Replay();
        ArchivePrevalidationAndRetention();
        Console.WriteLine("PASS all genre assertions");
    }

    private static void ArchivePrevalidationAndRetention()
    {
        var world = new DmGenreState { Rules = new(HistoryMonths: 3) };
        DmGenreMarket.BeginMonth(world, 1, Audiences, [Demo]);
        DmGenreMarket.CloseMonth(world, 1, routes: [Route]);
        var scheduled = world.Pending[3].Single();
        world.Pending[3][0] = scheduled with { ArrivalMonth = 4 };
        byte[] before = JsonSerializer.SerializeToUtf8Bytes(world);
        bool rejected = false;
        try { DmGenreMarket.BeginMonth(world, 3, Audiences, [Demo]); }
        catch (JsonException) { rejected = true; }
        Check(rejected && before.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(world)),
            "invalid arrival cannot consume Pending or publish frozen state");
        world.Pending[3][0] = scheduled;
        DmGenreMarket.BeginMonth(world, 3, Audiences);
        Check(world.Pending.Count == 0 && DmGenreMarket.ReadArrivals(world, 3).Count == 0, "unclosed arrival stays hidden");
        DmGenreMarket.CloseMonth(world, 3);
        Check(DmGenreMarket.ReadArrivals(world, 3).Single() == scheduled, "successful retry archives the original arrival");
        DmGenreMarket.BeginMonth(world, 5, Audiences);
        DmGenreMarket.CloseMonth(world, 5);
        Check(world.Arrivals.RowCount == 1, "retention includes the boundary month");
        DmGenreMarket.BeginMonth(world, 6, Audiences);
        DmGenreMarket.CloseMonth(world, 6);
        Check(world.Arrivals.RowCount == 0 && DmGenreMarket.ReadArrivals(world, 3).Count == 0, "retention evicts older pages");
        Console.WriteLine("PASS rollback-safe arrival prevalidation, retry, visibility and eviction");
    }

    private static void FirstContactAndCrossBorder()
    {
        var world = new DmGenreState();
        DmGenreMarket.BeginMonth(world, 0, Audiences, supply: [Supply("USA", 1, true)]);
        var blank = Demand(world, 0, "USA");
        Check(blank.People > 0 && blank.Aware == 0 && blank.Interested == 0 && blank.Seeking == 0, "initial demand");
        DmGenreMarket.CloseMonth(world, 0);

        DmGenreMarket.BeginMonth(world, 1, Audiences, [Demo], [Supply("USA", 1, true)]);
        var first = Demand(world, 1, "USA");
        Check(first.Reached >= first.Aware && first.Aware >= first.Interested && first.Interested >= first.Seeking
            && first.Seeking > 0 && first.Affinity > 0, "first contact funnel");
        Check(Demand(world, 1, "JPN").Aware == 0, "no same-month foreign awareness");
        DmGenreMarket.CloseMonth(world, 1, routes: [Route]);
        Check(world.Pending.TryGetValue(3, out var queued) && queued.Count == 1 && queued[0].OriginEventId == Demo.EventId,
            "delayed route and origin evidence");
        Check(DmGenreMarket.ReadHistory(world, "USA", Genre, 1, 1).Single().Trend == DmGenreTrend.Emerging, "emerging label");

        DmGenreMarket.BeginMonth(world, 2, Audiences);
        Check(Demand(world, 2, "JPN").Interested == 0, "no arrival before delay");
        DmGenreMarket.CloseMonth(world, 2);

        DmGenreMarket.BeginMonth(world, 3, Audiences, supply: [Supply("JPN", 0, true)]);
        var blocked = Demand(world, 3, "JPN");
        Check(blocked.Aware > 0 && blocked.Seeking > 0 && blocked.Payable == blocked.Seeking && blocked.Serviceable == 0
            && blocked.Barrier == DmGenreBarrier.NoLegalSupply && blocked.WaitMonths == 1, "foreign awareness without legal channel");
        DmGenreMarket.CloseMonth(world, 3, trades: [new("zero-official-tally", "JPN", Genre, 0)]);
        Check(DmGenreMarket.ReadArrivals(world, 3).Single() == queued[0], "arrival retains provenance");
        Check(DmGenreMarket.ReadHistory(world, "JPN", Genre, 3, 3).Single().Delivered == 0, "confirmed zero from ledger input");

        DmGenreMarket.BeginMonth(world, 4, Audiences, supply: [Supply("JPN", 1, true, compatible: false)]);
        var incompatible = Demand(world, 4, "JPN");
        Check(incompatible.Serviceable == 0 && incompatible.Barrier == DmGenreBarrier.Incompatible, "incompatible equipment");
        DmGenreMarket.CloseMonth(world, 4);

        DmGenreMarket.BeginMonth(world, 5, Audiences);
        var unknown = Demand(world, 5, "JPN");
        Check(unknown.Seeking > 0 && unknown.Payable == null && unknown.Serviceable == null
            && unknown.Barrier == DmGenreBarrier.SupplyUnknown, "partial shelf remains unknown");
        DmGenreMarket.CloseMonth(world, 5);
        Check(DmGenreMarket.ReadHistory(world, "JPN", Genre, 5, 5).Single().Delivered == null, "unknown sales remain unknown");

        DmGenreMarket.BeginMonth(world, 6, Audiences, supply: [Supply("JPN", 1, true)]);
        var open = Demand(world, 6, "JPN");
        Check(open.Seeking > 0 && open.Serviceable == open.Payable && open.Barrier == DmGenreBarrier.None, "legal and compatible offer");
        DmGenreMarket.CloseMonth(world, 6, trades: [new("official-fulfillment", "JPN", Genre, 4, 1)]);
        var actual = DmGenreMarket.ReadHistory(world, "JPN", Genre, 6, 6).Single();
        Check(actual.Delivered == 4 && actual.Refunded == 1, "receipt-only history");
        Console.WriteLine($"PASS A01 zero -> {first.Seeking} US seekers -> {blocked.Seeking} JP seekers with 0 serviceable, months 1/3");
    }

    private static void ExperienceFreeze()
    {
        var good = new DmGenreState();
        var bad = new DmGenreState();
        foreach (var world in new[] { good, bad })
            DmGenreMarket.BeginMonth(world, 11, Audiences, [Demo]);
        var freeze = Demand(good, 11, "USA");
        DmGenreMarket.CloseMonth(good, 11, [new("session", "USA", Slice, Genre, 8_000, 10, .95)], [Route]);
        DmGenreMarket.CloseMonth(bad, 11, [new("session", "USA", Slice, Genre, 8_000, 10, .05)], [Route]);
        Check(Demand(good, 11, "USA") == freeze && Demand(bad, 11, "USA") == freeze, "frozen sales preference");
        Check(good.Pending[13].Count == 2 && bad.Pending[13].Count == 1, "positive play travels separately from shelf contact");
        foreach (var world in new[] { good, bad }) DmGenreMarket.BeginMonth(world, 12, Audiences);
        var liked = Demand(good, 12, "USA");
        var disliked = Demand(bad, 12, "USA");
        Check(liked.Affinity > disliked.Affinity && liked.Interest > disliked.Interest && liked.Fatigue > .3,
            "next-month enjoyment and fatigue");
        Console.WriteLine($"PASS A02/A03 category feedback starts next month, affinity {liked.Affinity:F4}/{disliked.Affinity:F4}, fatigue {liked.Fatigue:F4}");
    }

    private static void DuplicateSources()
    {
        var repeatedDemo = Demo with { EventId = "another-outlet", Reach = .50 };
        var repeatedRoute = Route with { RouteId = "slower-outlet", DelayMonths = 3 };
        var single = new DmGenreState();
        var repeat = new DmGenreState();
        DmGenreMarket.BeginMonth(single, 21, Audiences, [Demo]);
        DmGenreMarket.BeginMonth(repeat, 21, Audiences, [repeatedDemo, Demo, Demo]);
        Check(Demand(single, 21, "USA") == Demand(repeat, 21, "USA"), "duplicate local exposure");
        DmGenreMarket.CloseMonth(single, 21, routes: [Route]);
        DmGenreMarket.CloseMonth(repeat, 21, routes: [repeatedRoute, Route, Route]);
        Check(repeat.Pending.Count == 1 && repeat.Pending[23].SequenceEqual(single.Pending[23]), "duplicate routes and origins");
        DmGenreMarket.BeginMonth(repeat, 22, Audiences);
        DmGenreMarket.CloseMonth(repeat, 22);
        DmGenreMarket.BeginMonth(repeat, 23, Audiences);
        var expect = Demand(repeat, 23, "JPN");
        DmGenreMarket.BeginMonth(repeat, 23, Audiences, [Demo]);
        DmGenreMarket.CloseMonth(repeat, 23);
        DmGenreMarket.CloseMonth(repeat, 23);
        Check(Demand(repeat, 23, "JPN") == expect && DmGenreMarket.ReadArrivals(repeat, 23).Count == 1
            && DmGenreMarket.ReadHistory(repeat, "JPN", Genre, 23, 23).Count == 1, "same-month retry");
        Console.WriteLine("PASS A01/A10 duplicate contact, route, freeze and close replay exactly once");
    }

    private static void DefaultRoutes()
    {
        var early = new GameManager { Year = 1975, Online = false, DynamicMarketMonth = new(1, 4192) };
        var later = new GameManager { Year = 1998, Online = true, DynamicMarketMonth = new(1, 4192) };
        var disabled = new GameManager { DynamicMarketMonth = new(1, 4192) };
        foreach (var host in new[] { early, later, disabled }) host.FreezeDmGenre(Audiences, [Demo]);
        early.CloseDmGenre();
        later.CloseDmGenre();
        disabled.CloseDmGenre(routes: Array.Empty<DmGenreRoute>());
        Check(early.DynamicMarket.Genre.Pending[4].Count == 2 && later.DynamicMarket.Genre.Pending[2].Count == 2
            && disabled.DynamicMarket.Genre.Pending.Count == 0, "production wrapper defaults and explicit disable");
        var routesA = DmGenreMarket.DefaultRoutes(later.DynamicMarket.Genre, 1998, 4192, true).ToArray();
        var routesB = DmGenreMarket.DefaultRoutes(later.DynamicMarket.Genre, 1998, 4192, true).ToArray();
        Check(routesA.SequenceEqual(routesB) && routesA.GroupBy(r => r.OriginEconomyId).All(g => g.Count() <= 16), "seeded fanout");
        Console.WriteLine("PASS A01/A11 production wrapper default route delays 3 and 1, and override disables propagation");
    }

    private static void Replay()
    {
        var world = new DmGenreState();
        DmGenreMarket.BeginMonth(world, 31, Audiences, [Demo]);
        DmGenreMarket.CloseMonth(world, 31, routes: [Route]);
        var loaded = Restore(world);
        for (int month = 32; month <= 36; month++)
        {
            var current = new[] { world, loaded };
            foreach (var state in current)
                DmGenreMarket.BeginMonth(state, month, Audiences, supply: [Supply("JPN", 1, true)]);
            loaded = Restore(loaded);
            foreach (var state in new[] { world, loaded })
                DmGenreMarket.CloseMonth(state, month);
            loaded = Restore(loaded);
            var before = Snapshot(loaded);
            _ = Demand(loaded, month, "JPN");
            _ = DmGenreMarket.ReadArrivals(loaded, month);
            _ = DmGenreMarket.ReadContacts(loaded, month);
            _ = DmGenreMarket.ReadHistory(loaded, "JPN", Genre, 31, month);
            Check(before.SequenceEqual(Snapshot(loaded)) && before.SequenceEqual(Snapshot(world)), $"replay month {month}");
        }
        Console.WriteLine($"PASS A10 closed and frozen save/load with read-only queries. Final SHA256 {Convert.ToHexString(SHA256.HashData(Snapshot(world)))}");
    }

    private static DmGenreSupply Supply(string economy, int count, bool affordable, bool compatible = true) =>
        new(economy, Slice, Genre, count, compatible, affordable, true);

    private static DmGenreDemand Demand(DmGenreState world, int month, string economy) =>
        DmGenreMarket.ReadDemand(world, month, economy, Slice, Genre) ?? throw new Exception("Missing frozen demand");

    private static byte[] Snapshot(DmGenreState world) => JsonSerializer.SerializeToUtf8Bytes(world);
    private static DmGenreState Restore(DmGenreState world) => JsonSerializer.Deserialize<DmGenreState>(Snapshot(world));

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL " + name);
    }
}
#endif
