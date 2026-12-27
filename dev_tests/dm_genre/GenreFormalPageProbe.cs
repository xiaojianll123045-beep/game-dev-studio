#if DEBUG && DM_GENRE_FORMAL_PAGE_PROBE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

// Opt-in harness in the production assembly, so the real internal persistence APIs are used.
internal static class GenreFormalPageProbe
{
    internal static void Verify(IndustryCampaignData closedCampaign, Action<string> report) =>
        Verify(closedCampaign,
            genre => genre["Arrivals"] is JsonObject archive && archive["Version"] != null && archive["Months"] is JsonObject,
            genre => FirstPage(genre)["Digest"] = Convert.ToBase64String(new byte[32]),
            genre => FirstPage(genre)["RawLength"] = DmGenreArrivalArchive.MaxRawBytes + 1, report);

    private static JsonObject FirstPage(JsonObject genre) =>
        genre["Arrivals"]["Months"].AsObject().First().Value.AsArray()[0].AsObject();

    internal static void Verify(IndustryCampaignData closedCampaign,
        Func<JsonObject, bool> hasPages, Action<JsonObject> corruptPayload, Action<JsonObject> exceedPageLimit, Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(hasPages);
        ArgumentNullException.ThrowIfNull(corruptPayload);
        ArgumentNullException.ThrowIfNull(exceedPageLimit);
        ArgumentNullException.ThrowIfNull(report);
        int month = closedCampaign.Kernel.Month;
        Require(month >= 3, "Use a closed campaign at M3 or later");
        Require(closedCampaign.Kernel.DynamicMarket.Genre.FrozenMonth == month &&
            closedCampaign.Kernel.DynamicMarket.Genre.ClosedMonth == month, "Genre watermarks must match the closed campaign");
        string savedCampaign = CampusPersistence.WriteCampaign(closedCampaign);
        string replayCampaign = CampusPersistence.WriteCampaign(closedCampaign, includeLayout: false);
        var fixtures = new[]
        {
            (Month: month - 1, Rows: Fixture(month - 1, month - 2)),
            (Month: month, Rows: Fixture(month, month - 1))
        };
        foreach (var page in fixtures)
            VerifyPages(savedCampaign, replayCampaign, month, [page], hasPages, null, null, report);
        VerifyPages(savedCampaign, replayCampaign, month, fixtures, hasPages, corruptPayload, exceedPageLimit, report);
    }

    private static void VerifyPages(string savedCampaign, string replayCampaign, int month,
        (int Month, DmGenrePropagation[] Rows)[] fixtures, Func<JsonObject, bool> hasPages, Action<JsonObject> corruptPayload,
        Action<JsonObject> exceedPageLimit, Action<string> report)
    {
        JsonObject Legacy(string campaign)
        {
            var root = JsonNode.Parse(campaign).AsObject();
            var rows = new JsonObject();
            foreach (var entry in fixtures)
                rows.Add(entry.Month.ToString(System.Globalization.CultureInfo.InvariantCulture), JsonSerializer.SerializeToNode(entry.Rows));
            Genre(root)["Arrivals"] = rows;
            Require(!hasPages(Genre(root)), "Use a compact test campaign with an initially empty archive");
            return root;
        }

        var oldSave = Legacy(savedCampaign);
        var oldReplay = Legacy(replayCampaign);
        var imported = Read(oldSave);
        string oldKernelHash = imported.Kernel.Digest();
        string oldWorldHash = WorldHash(oldReplay.ToJsonString());
        string packed = CampusPersistence.WriteCampaign(imported);
        var packedTree = JsonNode.Parse(packed).AsObject();
        Require(hasPages(Genre(packedTree)) && !JsonNode.DeepEquals(Genre(oldSave)["Arrivals"], Genre(packedTree)["Arrivals"]),
            "Formal writer did not replace the legacy archive with pages");
        var restored = Read(packed);
        Require(restored.Kernel.Digest() == oldKernelHash, "Formal Kernel.Digest changed");
        var replayWire = CampusPersistence.WriteCampaign(restored, includeLayout: false);
        Require(WorldHash(replayWire) == oldWorldHash, "Formal WorldHash changed");

        var genre = restored.Kernel.DynamicMarket.Genre;
        foreach (int queried in new[] { month, month - 1, month + 1, month - 2, month })
        {
            var expected = fixtures.FirstOrDefault(page => page.Month == queried).Rows ?? [];
            var actual = DmGenreMarket.ReadArrivals(genre, queried);
            Require(actual.Count == expected.Length, $"Unexpected row count in M{queried}");
            for (int i = 0; i < expected.Length; i++)
                Require(Equal(expected[i], actual[i]), $"Field, order or bit change in M{queried}, row {i}");
        }
        Require(restored.Kernel.Digest() == oldKernelHash, "History reads changed game state");
        if (corruptPayload != null && exceedPageLimit != null)
        {
            Reject(packedTree, corruptPayload, "corrupt page");
            Reject(packedTree, exceedPageLimit, "over-budget page");
            Require(Read(packed).Kernel.Digest() == oldKernelHash, "Valid archive could not be reopened after rejection");
        }
        report($"FORMAL pages={string.Join(",", fixtures.Select(page => page.Month))} kernel={oldKernelHash} world={oldWorldHash}");
    }

    private static void Reject(JsonObject good, Action<JsonObject> mutate, string label)
    {
        var broken = good.DeepClone().AsObject();
        mutate(Genre(broken));
        Require(!JsonNode.DeepEquals(good, broken), $"No wire mutation for {label}");
        try
        {
            _ = Read(broken);
        }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            return;
        }
        throw new InvalidOperationException($"Formal reader accepted {label}");
    }

    private static JsonObject Genre(JsonObject root) =>
        root["Kernel"]["DynamicMarket"]["Genre"].AsObject();

    private static IndustryCampaignData Read(JsonObject tree) => Read(tree.ToJsonString());

    private static IndustryCampaignData Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        return CampusPersistence.ReadCampaign(document.RootElement);
    }

    private static string WorldHash(string campaign) =>
        IndustryReplayWorld.Hash("""{"industryCampaign": """ + campaign + "}");

    private static DmGenrePropagation[] Fixture(int applied, int arrival) =>
    [
        new($"z/源/{applied}", "source", arrival - 1, arrival, "USA", "middle", "JPN", "middle",
            "media", "PZL", null, -0.0, .12, .5, "origin/z"),
        new($"a/源/{applied}", "source", applied - 1, applied, "USA", "middle", "JPN", "middle",
            "media", "PZL", "", Math.BitIncrement(.5), .84, .93, "origin/a")
    ];

    private static bool Equal(DmGenrePropagation a, DmGenrePropagation b) => a == b &&
        BitConverter.DoubleToInt64Bits(a.AudienceOverlap) == BitConverter.DoubleToInt64Bits(b.AudienceOverlap) &&
        BitConverter.DoubleToInt64Bits(a.Reach) == BitConverter.DoubleToInt64Bits(b.Reach) &&
        BitConverter.DoubleToInt64Bits(a.Appeal) == BitConverter.DoubleToInt64Bits(b.Appeal);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
