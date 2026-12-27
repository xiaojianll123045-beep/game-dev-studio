#if DM_GENRE_PAGE_PROBE
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class GenrePageProbe
{
    private static readonly JsonSerializerOptions LegacyArrivalOptions = new()
    {
        Converters = { new DmGenreArrivalLegacyJsonConverter() }
    };

    private static void VerifyM36ArrivalArchive(int month, List<DmGenrePropagation> expected)
    {
        var legacy = new SortedDictionary<int, List<DmGenrePropagation>> { [month] = expected };
        byte[] oldBytes = JsonSerializer.SerializeToUtf8Bytes(legacy);
        var imported = JsonSerializer.Deserialize<DmGenreArrivalArchive>(oldBytes);
        byte[] wire = JsonSerializer.SerializeToUtf8Bytes(imported);
        var restored = JsonSerializer.Deserialize<DmGenreArrivalArchive>(wire);
        CheckRows(expected, restored.ReadRows(month).ToArray());
        Require(restored.RowCount == expected.Count && oldBytes.AsSpan().SequenceEqual(
            JsonSerializer.SerializeToUtf8Bytes(restored, LegacyArrivalOptions)), "Production archive legacy bytes changed");
        Console.WriteLine($"ARCHIVE M{month} rows={restored.RowCount} wire={wire.Length} legacySHA={Convert.ToHexString(SHA256.HashData(oldBytes))}");
    }

    private static void VerifyProductionArrivalArchive()
    {
        var archive = new DmGenreArrivalArchive();
        DmGenrePropagation Row(int id) => new($"row/{id}", "source", 4, 5, "USA", "middle", "JPN",
            "middle", "media", "PZL", null, -0.0, Math.BitIncrement(.5), .95, "origin");
        var rows = Enumerable.Range(0, DmGenreArrivalArchive.RowsPerPage + 1).Reverse().Select(Row).ToArray();
        archive.Add(12, rows);
        archive.Add(9, [Row(-1)]);
        archive.Add(11, []);
        string good = JsonSerializer.Serialize(archive);
        var wire = JsonNode.Parse(good).AsObject();
        var pages = wire["Months"]["12"].AsArray();
        Require(pages.Count == 2, "Production page count limit did not split the month");
        var restored = JsonSerializer.Deserialize<DmGenreArrivalArchive>(good);
        Require(restored.Months.SequenceEqual(new[] { 9, 11, 12 }) && restored.RowCount == rows.Length + 1,
            "Arrival month index or count changed");
        CheckRows(rows, restored.ReadRows(12).ToArray());
        var logical = new SortedDictionary<int, List<DmGenrePropagation>>
        {
            [9] = [Row(-1)], [11] = [], [12] = rows.ToList()
        };
        Require(JsonSerializer.Serialize(logical) == JsonSerializer.Serialize(restored, LegacyArrivalOptions),
            "Mixed-month legacy bytes changed");
        Require(restored.ReadRows(13).Count() == 0 && restored.ReadRows(11).Count() == 0, "Empty or absent month changed");
        Require(restored.ReadRows(12).First().ArrivalMonth == 5, "Applied and scheduled months collapsed");
        restored.RemoveBefore(12);
        Require(restored.Months.SequenceEqual(new[] { 12 }) && restored.RowCount == rows.Length, "Archive retention boundary changed");

        var large = new DmGenreArrivalArchive();
        string largeValue = new string('a', DmGenreArrivalArchive.MaxRawBytes / 2);
        large.Add(12, [Row(1) with { ProductId = largeValue }, Row(2) with { ProductId = largeValue }]);
        Require(JsonNode.Parse(JsonSerializer.Serialize(large))["Months"]["12"].AsArray().Count == 2,
            "Production byte limit did not split the month");

        bool rejected = false;
        try { archive.Add(13, rows.Append(Row(-2) with { ArrivalMonth = 14 })); }
        catch (JsonException) { rejected = true; }
        Require(rejected && JsonSerializer.Serialize(archive) == good, "Failed month write partially published an archive");

        void Reject(Action<JsonObject> mutate, string label)
        {
            var invalid = wire.DeepClone().AsObject();
            mutate(invalid);
            try { _ = JsonSerializer.Deserialize<DmGenreArrivalArchive>(invalid.ToJsonString()); }
            catch (JsonException) { return; }
            throw new InvalidOperationException("Production archive accepted " + label);
        }
        Reject(node => node["Version"] = 2, "unknown version");
        Reject(node => node["Months"]["12"][0]["RawLength"] = DmGenreArrivalArchive.MaxRawBytes + 1, "excess raw bytes");
        Reject(node => node["Months"]["12"][0]["Count"] = DmGenreArrivalArchive.RowsPerPage + 1, "excess rows");
        Reject(node => node["Months"]["12"][0]["Digest"] = Convert.ToBase64String(new byte[32]), "bad digest");
        Reject(node => node["Months"]["12"][0]["Payload"] = "???", "invalid payload");
        Reject(node => node["Months"]["12"][0]["Digest"] = new string('A', 48), "excess digest characters");
        Reject(node => node["Months"]["12"][0]["Digest"] = new string('A', 44), "33-byte digest within text cap");
        Reject(node => node["Months"]["12"][0]["Digest"] = new string('A', 42) + "==", "31-byte digest within text cap");
        int payloadLimit = DmGenreArrivalArchive.MaxCompressedBytes;
        int maxPayloadChars = ((payloadLimit + 2) / 3) * 4;
        Reject(node => node["Months"]["12"][0]["Payload"] = new string('A', maxPayloadChars + 4), "excess payload characters");
        Reject(node => node["Months"]["12"][0]["Payload"] = Convert.ToBase64String(new byte[payloadLimit + 1]),
            "oversize payload within text cap");
        Reject(node => node["Months"]["12"][0]["Payload"] = "AA==", "truncated compressed payload");
        Reject(node =>
        {
            var parts = node["Months"]["12"].AsArray();
            var first = parts[0];
            parts.RemoveAt(0);
            parts.Add(first);
        }, "reordered pages");
        Reject(node =>
        {
            var index = node["Months"].AsObject();
            var moved = index["12"];
            index.Remove("12");
            index.Add("13", moved);
        }, "reassigned application month");
        CheckRows(rows, JsonSerializer.Deserialize<DmGenreArrivalArchive>(good).ReadRows(12).ToArray());
        VerifyEscapedArrivalBase64(rows, wire);
        Console.WriteLine("PASS production archive row and byte splitting, transactional rejection, quarantine and retention");
    }

    private static void VerifyEscapedArrivalBase64(DmGenrePropagation[] expected, JsonObject original)
    {
        var escaped = original.ToJsonString();
        var pages = original["Months"]["12"].AsArray();
        foreach (string field in new[] { "Digest", "Payload" })
        {
            var node = pages.Select(page => page[field]).First(value => value.GetValue<string>().Contains('+'));
            string value = node.GetValue<string>();
            string quoted = (char)34 + value.Replace("+", "\\u002B", StringComparison.Ordinal) + (char)34;
            escaped = escaped.Replace(node.ToJsonString(), quoted, StringComparison.Ordinal);
            using var document = JsonDocument.Parse(escaped);
            Require(document.RootElement.GetProperty("Months").GetProperty("12").EnumerateArray()
                .Any(page => page.GetProperty(field).GetRawText().Contains("\\u002B", StringComparison.Ordinal)),
                "Fixture did not escape " + field);
        }
        var before = JsonSerializer.Deserialize<DmGenreArrivalArchive>(original.ToJsonString());
        var after = JsonSerializer.Deserialize<DmGenreArrivalArchive>(escaped);
        CheckRows(expected, after.ReadRows(12).ToArray());
        byte[] originalLogical = JsonSerializer.SerializeToUtf8Bytes(before, LegacyArrivalOptions);
        byte[] restoredLogical = JsonSerializer.SerializeToUtf8Bytes(after, LegacyArrivalOptions);
        Require(originalLogical.AsSpan().SequenceEqual(restoredLogical), "Escaped page changed old byte projection");
        Console.WriteLine($"PASS escaped Digest and Payload preserve ordered rows and old SHA {Convert.ToHexString(SHA256.HashData(restoredLogical))}");
    }
}
#endif
