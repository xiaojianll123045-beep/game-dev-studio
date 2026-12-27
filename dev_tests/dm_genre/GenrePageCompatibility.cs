#if DM_GENRE_PAGE_PROBE
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

internal static partial class GenrePageProbe
{
    private const int MaxRaw = 32 * 1024 * 1024, MaxCompressed = 8 * 1024 * 1024;
    private const int MaxEnvelope = ((MaxCompressed + 2) / 3) * 4 + 4096;
    private const int MaxRows = 100_000, MaxStrings = 150_000, MaxStringBytes = 8192;
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
    // CampusPersistence campaign resolver changes campus metadata only. Genre uses default metadata.
    private static readonly JsonSerializerOptions CampaignOptions = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
    private sealed record Envelope(int Version, string Queue, int Month, int RawLength, int Count, byte[] Digest, byte[] Payload);

    private static Envelope Seal(PageKey key, DmGenrePropagation[] rows)
    {
        byte[] raw = Pack(rows);
        return new(1, key.Queue, key.Month, raw.Length, rows.Length, SHA256.HashData(raw), Compress(raw));
    }

    private static DmGenrePropagation[] ReadPage(ReadOnlySpan<byte> wire, PageKey expected)
    {
        if (wire.Length > MaxEnvelope) throw new InvalidDataException("JSON envelope exceeds byte limit");
        var page = JsonSerializer.Deserialize<Envelope>(wire);
        return Open(page ?? throw new InvalidDataException("Null JSON envelope"), expected);
    }

    private static DmGenrePropagation[] Open(Envelope page, PageKey expected)
    {
        if (page.Version != 1 || page.Month != expected.Month || page.Queue != expected.Queue || page.Month < 0 ||
            page.Queue is not ("Pending" or "Arrivals") || page.Count is < 0 or > MaxRows ||
            page.RawLength is < 2 or > MaxRaw || page.Payload is not { Length: > 0 and <= MaxCompressed } ||
            page.Digest is not { Length: 32 }) throw new InvalidDataException("Page metadata or limits");
        var raw = new byte[page.RawLength];
        using var decoder = new BrotliDecoder();
        var status = decoder.Decompress(page.Payload, raw, out int consumed, out int written);
        if (status != OperationStatus.Done || consumed != page.Payload.Length || written != raw.Length)
            throw new InvalidDataException("Compressed length or stream differs");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(raw), page.Digest))
            throw new InvalidDataException("Page checksum");

        using var stream = new MemoryStream(raw, writable: false);
        using var reader = new BinaryReader(stream);
        int strings = Count(reader, MaxStrings);
        var table = new string[strings + 1];
        for (int i = 1; i < table.Length; i++)
        {
            int length = Count(reader, MaxStringBytes);
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();
            table[i] = StrictUtf8.GetString(bytes);
        }
        string S() => table[Count(reader, strings)];
        int rows = Count(reader, MaxRows);
        if (rows != page.Count || (long)rows * 36 > stream.Length - stream.Position)
            throw new InvalidDataException("Row count or row bytes differ");
        var result = new DmGenrePropagation[rows];
        for (int i = 0; i < rows; i++)
        {
            string id = S(), source = S(), origin = S(), originSlice = S(), destination = S(), destinationSlice = S();
            string channel = S(), genre = S(), product = S(), originEvent = S();
            int observed = Count(reader, int.MaxValue), arrival = Count(reader, int.MaxValue);
            double overlap = reader.ReadDouble(), reach = reader.ReadDouble(), appeal = reader.ReadDouble();
            if (arrival <= observed || (page.Queue == "Pending" ? arrival != page.Month : arrival > page.Month) ||
                !(overlap is >= 0 and <= 1 && reach is >= 0 and <= 1 && appeal is >= 0 and <= 1))
                throw new InvalidDataException("Invalid route timing or ratio");
            result[i] = new(id, source, observed, arrival, origin, originSlice, destination, destinationSlice,
                channel, genre, product, overlap, reach, appeal, originEvent);
        }
        if (stream.Position != stream.Length) throw new InvalidDataException("Trailing row bytes");
        return result;
    }

    private static int Count(BinaryReader reader, int maximum)
    {
        int value = reader.Read7BitEncodedInt();
        if (value < 0 || value > maximum) throw new InvalidDataException("Decoded count exceeds limit");
        return value;
    }

    private static string World(string kernelJson) => """{"industryCampaign":{"Kernel": """ + kernelJson + "}}";

    private static IndustryKernelState Kernel(PageKey key, List<DmGenrePropagation> rows)
    {
        var kernel = new IndustryKernelState { Month = 36 };
        kernel.DynamicMarket.Genre.FrozenMonth = kernel.DynamicMarket.Genre.ClosedMonth = 36;
        PutPage(kernel.DynamicMarket.Genre, key, rows);
        return kernel;
    }

    private static void PutPage(DmGenreState state, PageKey key, List<DmGenrePropagation> rows)
    {
        if (key.Queue == "Pending") state.Pending.Add(key.Month, rows);
        else state.Arrivals.Add(key.Month, rows);
    }

    private static void VerifyCompatibility(string originalPath, List<Page> pages)
    {
        using var original = File.OpenRead(originalPath);
        foreach (var sample in pages)
        {
            var key = sample.Key;
            original.Position = sample.Offset;
            var bytes = new byte[sample.RawBytes];
            original.ReadExactly(bytes);
            var originalRows = JsonSerializer.Deserialize<List<DmGenrePropagation>>(bytes, CampaignOptions);
            CheckRows(sample.Rows, originalRows);
            if (key.Queue == "Arrivals") VerifyM36ArrivalArchive(key.Month, originalRows);
            var legacy = Kernel(key, originalRows);
            string oldKernel = LegacyKernelFixture(key, bytes);
            var oldRead = JsonSerializer.Deserialize<IndustryKernelState>(oldKernel);
            var wire = JsonSerializer.SerializeToUtf8Bytes(Seal(key, originalRows.ToArray()), CampaignOptions);
            var roundTrip = ReadPage(wire, key);
            var restored = Kernel(key, roundTrip.ToList());
            CheckRows(originalRows, roundTrip);
            string baseline = LegacyKernelFixture(key, JsonSerializer.SerializeToUtf8Bytes(originalRows));
            string restoredLogical = JsonSerializer.Serialize(restored, LegacyArrivalOptions);
            Require(baseline == restoredLogical, "Projected bytes differ from the independent old kernel format");
            string oldDigest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(baseline)));
            Require(oldRead.Digest() == oldDigest && restored.Digest() == oldDigest, "Kernel.Digest differs from old bytes");
            string oldHash = IndustryReplayWorld.Hash(World(oldKernel));
            string newHash = IndustryReplayWorld.Hash(World(JsonSerializer.Serialize(restored, CampaignOptions)));
            Require(oldHash == newHash, "Legacy WorldHash differs");
            if (key.Queue == "Arrivals")
            {
                foreach (int month in new[] { key.Month + 1, key.Month, key.Month - 1, key.Month })
                    CheckRows(DmGenreMarket.ReadArrivals(oldRead.DynamicMarket.Genre, month),
                        DmGenreMarket.ReadArrivals(restored.DynamicMarket.Genre, month));
            }
            Console.WriteLine($"COMPAT {key.Queue}/{key.Month} rows={roundTrip.Length} Kernel={oldDigest} World={newHash}");
        }
        VerifyApplicationMonth();
        VerifyRejectedPages(pages.First());
        VerifyProductionArrivalArchive();
    }

    private static string LegacyKernelFixture(PageKey key, byte[] oldRows)
    {
        var empty = new IndustryKernelState { Month = 36 };
        empty.DynamicMarket.Genre.FrozenMonth = empty.DynamicMarket.Genre.ClosedMonth = 36;
        string baseline = JsonSerializer.Serialize(empty);
        string property = JsonSerializer.Serialize(key.Queue);
        string marker = property + ":{}";
        int offset = baseline.IndexOf(marker, StringComparison.Ordinal);
        Require(offset >= 0, "Legacy fixture requires an empty queue or archive");
        string month = key.Month.ToString(CultureInfo.InvariantCulture);
        return baseline[..offset] + property + ":{" + JsonSerializer.Serialize(month) + ":" + Encoding.UTF8.GetString(oldRows) +
            "}" + baseline[(offset + marker.Length)..];
    }

    private static void VerifyApplicationMonth()
    {
        DmGenreAudience[] audiences = [new("USA", "middle", 1000), new("JPN", "middle", 1000)];
        DmGenreContact[] contacts = [new("event", "source", "USA", "middle", "PZL", DmGenreContactKind.Demo, 1, 1)];
        DmGenreRoute[] routes = [new("route", "USA", "JPN", "middle", "media", 170, 1, 1, 1, 1, 1, 1)];
        var legacy = new DmGenreState();
        DmGenreMarket.BeginMonth(legacy, 36, audiences, contacts);
        DmGenreMarket.CloseMonth(legacy, 36, routes: routes);
        var restored = JsonSerializer.Deserialize<DmGenreState>(JsonSerializer.Serialize(legacy, CampaignOptions));
        var pending = new PageKey("Pending", 206);
        restored.Pending[206] = Open(Seal(pending, restored.Pending[206].ToArray()), pending).ToList();
        foreach (int month in new[] { 205, 207, 208 })
        {
            foreach (var state in new[] { legacy, restored })
            {
                DmGenreMarket.BeginMonth(state, month, audiences);
                DmGenreMarket.CloseMonth(state, month);
            }
            Require(JsonSerializer.Serialize(legacy, CampaignOptions) == JsonSerializer.Serialize(restored, CampaignOptions),
                "Logical state changed after due-page consumption");
        }
        var application = new PageKey("Arrivals", 207);
        var archivalRows = Open(Seal(application, DmGenreMarket.ReadArrivals(restored, 207).ToArray()), application);
        Require(archivalRows.Single().ArrivalMonth == 206 && DmGenreMarket.ReadArrivals(restored, 206).Count == 0 &&
            DmGenreMarket.ReadArrivals(restored, 208).Count == 0, "Scheduled and applied months collapsed");
        Console.WriteLine("PASS application month 207 retains scheduled month 206 and 170-month route");
    }

    private static void VerifyRejectedPages(Page sample)
    {
        var key = sample.Key;
        var valid = Seal(key, sample.Rows);
        void Reject(string name, Envelope envelope)
        {
            try { _ = Open(envelope, key); }
            catch (Exception e) when (e is InvalidDataException or IOException or FormatException or DecoderFallbackException)
            {
                Console.WriteLine($"REJECT {name} {e.GetType().Name}");
                return;
            }
            throw new InvalidOperationException("Accepted invalid page: " + name);
        }
        Envelope Raw(byte[] bytes) => valid with { RawLength = bytes.Length, Digest = SHA256.HashData(bytes), Payload = Compress(bytes) };
        byte[] Binary(params int[] fields)
        {
            using var mem = new MemoryStream();
            using var writer = new BinaryWriter(mem);
            foreach (int v in fields) writer.Write7BitEncodedInt(v);
            return mem.ToArray();
        }
        Reject("unknown-version", valid with { Version = 2 });
        Reject("wrong-month", valid with { Month = key.Month + 1 });
        Reject("wrong-queue", valid with { Queue = key.Queue == "Arrivals" ? "Pending" : "Arrivals" });
        Reject("compressed-limit", valid with { Payload = new byte[MaxCompressed + 1] });
        Reject("raw-limit", valid with { RawLength = MaxRaw + 1 });
        Reject("undersized-declared-output", valid with { RawLength = valid.RawLength - 1 });
        Reject("oversized-declared-output", valid with { RawLength = valid.RawLength + 1 });
        Reject("truncated-brotli", valid with { Payload = valid.Payload[..^1] });
        Reject("trailing-brotli", valid with { Payload = [.. valid.Payload, 0x42] });
        Reject("checksum-mismatch", valid with { Digest = new byte[32] });
        Reject("dictionary-limit", Raw(Binary(MaxStrings + 1, 0)));
        Reject("row-limit", Raw(Binary(0, MaxRows + 1)));
        Reject("string-byte-limit", Raw(Binary(1, MaxStringBytes + 1)));
        Reject("invalid-utf8", Raw([1, 1, 0xff, 0]));
        Reject("count-mismatch", valid with { Count = valid.Count - 1 });
        var badIndex = new byte[38];
        badIndex[1] = 1;
        badIndex[2] = 1;
        Reject("out-of-range-index", Raw(badIndex) with { Count = 1 });
        Reject("trailing-row-bytes", Raw([.. Pack(sample.Rows), 0x42]));
        var badArrival = sample.Rows[0] with { ArrivalMonth = key.Month + 1 };
        Reject("arrival-after-application", Seal(key, [badArrival]));
        void RejectWire(string name, byte[] wire)
        {
            try { _ = ReadPage(wire, key); }
            catch (Exception e) when (e is InvalidDataException or JsonException)
            {
                Console.WriteLine($"REJECT {name} {e.GetType().Name}");
                return;
            }
            throw new InvalidOperationException("Accepted invalid JSON page: " + name);
        }
        RejectWire("json-envelope-byte-limit", new byte[MaxEnvelope + 1]);
        RejectWire("null-envelope", "null"u8.ToArray());
        RejectWire("invalid-base64-envelope", """{"Payload":"???"}"""u8.ToArray());
        Console.WriteLine("PASS 21 malformed or over-budget pages rejected");
    }
}

// Resolve unrelated host types for the linked kernel/WorldHash sources. The tested branches never use campus or localization.
public sealed class IndustryKernelRules { }
public sealed class IndustryKernelFinance
{
    public List<ProbeKernelAsset> Assets { get; } = [];
    public long[] RollingIncome { get; } = new long[36];
    public long[] RollingEbitda { get; } = new long[12];
    public long[] RollingRecurring { get; } = new long[12];
    public long[] RollingCoreProfit { get; } = new long[12];
}
public sealed class ProbeKernelAsset
{
    public int Start { get; set; }
    public int LifeMonths(IndustryKernelRules rules) => 1;
}
public sealed class IndustryKernelBudget
{
    public int End { get; set; }
    public int LastMonth { get; set; }
    public double[] Remaining { get; set; } = [];
}
public sealed class IndustryKernelCohorts { public void AgeThrough(int through, IndustryKernelRules rules) { } }
internal static class Loc
{
    internal static string[] LangNames => [];
    internal static string TrForLanguage(int locale, string key) => throw new NotSupportedException();
}
internal static class CampusAwardEvidence { internal const string SaveKey = "probe-campus-award"; }
internal static class CampusPersistence
{
    internal const string ReplayLayoutPath = "/industryCampaign/campus_3d_scene_layout_cosmetic";
    internal const string ReplayFloorPath = "/industryCampaign/campus_spatial_summary_sim/Floors/[]";
    internal const string ReplayRoomPath = ReplayFloorPath + "/Rooms/[]/Room";
    internal static JsonElement LegacyRoomSummary(JsonElement room) => throw new NotSupportedException();
}
internal sealed record CampusFloor(int Parcel, int Corridors);
internal sealed record CampusRoom(int Width);
#endif
