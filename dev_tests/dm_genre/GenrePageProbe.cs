#if DM_GENRE_PAGE_PROBE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

internal static partial class GenrePageProbe
{
    private readonly record struct PageKey(string Queue, int Month);
    private sealed record Page(PageKey Key, DmGenrePropagation[] Rows, int RawBytes, long Offset);
    private static readonly HashSet<PageKey> Samples =
        [new("Arrivals", 12), new("Arrivals", 24), new("Arrivals", 36), new("Pending", 37), new("Pending", 38), new("Pending", 39)];
    private static readonly string[] PathToGenre = ["industryCampaign", "Kernel", "DynamicMarket", "Genre"];

    private static void Main(string[] args)
    {
        if (args.Length is < 1 or > 2 || args.Length == 2 && args[1] != "--compat")
            throw new ArgumentException("Pass original M36 snapshot path and optionally --compat");
        var clock = Stopwatch.StartNew();
        var pages = Scan(args[0], out long readBytes, out int peakBuffer, out var counts, out var sizes);
        Console.WriteLine($"SCAN snapshotBytes={new FileInfo(args[0]).Length} readBytes={readBytes} maxBuffer={peakBuffer} elapsedMs={clock.Elapsed.TotalMilliseconds:F0} rows={string.Join(",", counts.Select(x => $"{x.Key}:{x.Value}"))} arrayBytes={string.Join(",", sizes.Select(x => $"{x.Key}:{x.Value}"))}");
        Require(counts.GetValueOrDefault("Arrivals") == 746_313 && counts.GetValueOrDefault("Pending") == 120_015,
            "M36 propagation totals changed");
        Require(pages.Count >= 5, "Missing representative pages");
        VerifyCompatibility(args[0], pages);
        if (args.Length == 2) return;
        var archive = pages.ToDictionary(p => p.Key, p => Compress(Pack(p.Rows)));
        foreach (var page in pages)
        {
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(page.Rows);
            byte[] zippedJson = Compress(json);
            byte[] packed = Pack(page.Rows);
            byte[] zippedPack = archive[page.Key];
            CheckRows(page.Rows, ReadJson(json));
            CheckRows(page.Rows, ReadJson(Inflate(zippedJson)));
            CheckRows(page.Rows, Unpack(packed));
            CheckRows(page.Rows, Unpack(Inflate(zippedPack)));
            CheckRows(page.Rows, UnpackBrotli(zippedPack));
            Console.WriteLine($"PAGE {page.Key.Queue}/{page.Key.Month} rows={page.Rows.Length} raw={page.RawBytes} json={json.Length} brotliJson={zippedJson.Length} pack={packed.Length} brotliPack={zippedPack.Length} b64Pack={((zippedPack.Length + 2) / 3) * 4}");
            Bench("json", () => ReadJson(json));
            Bench("brotliJson", () => ReadJson(Inflate(zippedJson)));
            Bench("pack", () => Unpack(packed));
            Bench("brotliPack", () => Unpack(Inflate(zippedPack)));
            Bench("streamPack", () => UnpackBrotli(zippedPack));
            string encoded = Convert.ToBase64String(zippedPack);
            Bench("b64StreamPack", () => UnpackBrotli(Convert.FromBase64String(encoded)));
        }
        CheckMonthlyQueries(pages, archive);
        LongRoute();
        Console.WriteLine("PASS sampled raw fields, record order, double bits, indexed month queries and long-route save/restore");
    }

    private static List<Page> Scan(string path, out long readBytes, out int peakBuffer,
        out Dictionary<string, long> counts, out Dictionary<string, long> sizes)
    {
        using var file = File.OpenRead(path);
        var buffer = new byte[64 * 1024];
        var pages = new List<Page>();
        counts = new(StringComparer.Ordinal);
        sizes = new(StringComparer.Ordinal);
        var state = new JsonReaderState();
        long offset = 0, pageStart = 0, rowStart = 0;
        int filled = 0, prefix = 0, pageDepth = -1;
        bool inGenre = false, finished = false;
        string queue = null;
        PageKey? pending = null;
        List<DmGenrePropagation> rows = null;
        List<(string Name, JsonTokenType Type, string Text)> fields = null;
        string property = null;
        var foundQueues = new HashSet<string>(StringComparer.Ordinal);
        while (!finished)
        {
            int got = file.Read(buffer, filled, buffer.Length - filled);
            bool eof = got == 0;
            filled += got;
            var reader = new Utf8JsonReader(buffer.AsSpan(0, filled), eof, state);
            while (reader.Read())
            {
                int depth = reader.CurrentDepth;
                var token = reader.TokenType;
                if (!inGenre && token == JsonTokenType.PropertyName && depth <= 4)
                {
                    prefix = depth <= prefix + 1 && reader.ValueTextEquals(PathToGenre[depth - 1]) ? depth : Math.Min(prefix, depth - 1);
                    continue;
                }
                if (!inGenre && prefix == 4 && token == JsonTokenType.StartObject && depth == 4)
                {
                    inGenre = true;
                    continue;
                }
                if (!inGenre) continue;
                if (token == JsonTokenType.PropertyName && depth == 5)
                {
                    string name = reader.GetString();
                    queue = name is "Pending" or "Arrivals" ? name : null;
                    if (queue != null) foundQueues.Add(queue);
                }
                if (queue == null) continue;
                if (token == JsonTokenType.PropertyName && depth == 6)
                    pending = new(queue, int.Parse(reader.GetString(), CultureInfo.InvariantCulture));
                if (token == JsonTokenType.StartArray && depth == 6 && pending is { } key)
                {
                    pageDepth = depth;
                    pageStart = offset + reader.TokenStartIndex;
                    if (Samples.Contains(key)) rows = [];
                }
                if (token == JsonTokenType.StartObject && depth == pageDepth + 1 && pageDepth >= 0)
                {
                    counts[queue] = counts.GetValueOrDefault(queue) + 1;
                    if (rows != null) { fields = []; rowStart = offset + reader.TokenStartIndex; }
                }
                if (fields != null && depth == pageDepth + 2)
                {
                    if (token == JsonTokenType.PropertyName) property = reader.GetString();
                    else fields.Add((property, token, token == JsonTokenType.String ? reader.GetString() :
                        Encoding.UTF8.GetString(reader.ValueSpan)));
                }
                if (fields != null && token == JsonTokenType.EndObject && depth == pageDepth + 1)
                {
                    rows.Add(ParseRow(fields, rowStart));
                    fields = null;
                }
                if (token == JsonTokenType.EndArray && depth == pageDepth && pending is { } finishedKey)
                {
                    long bytes = offset + reader.BytesConsumed - pageStart;
                    sizes[finishedKey.Queue] = sizes.GetValueOrDefault(finishedKey.Queue) + bytes;
                    if (rows != null) pages.Add(new(finishedKey, rows.ToArray(), checked((int)bytes), pageStart));
                    rows = null;
                    pending = null;
                    pageDepth = -1;
                }
                if (token == JsonTokenType.EndObject && depth == 5)
                {
                    queue = null;
                    if (foundQueues.Count == 2) { finished = true; break; }
                }
            }
            int consumed = checked((int)reader.BytesConsumed);
            offset += consumed;
            filled -= consumed;
            state = reader.CurrentState;
            if (finished || eof) break;
            if (filled > 0) Buffer.BlockCopy(buffer, consumed, buffer, 0, filled);
            if (filled == buffer.Length)
            {
                Require(buffer.Length < 1024 * 1024, "An individual JSON token exceeded streaming ceiling");
                Array.Resize(ref buffer, buffer.Length * 2);
            }
        }
        Require(finished, "Genre dictionaries not located");
        readBytes = file.Position;
        peakBuffer = buffer.Length;
        return pages;
    }

    private static DmGenrePropagation ParseRow(List<(string Name, JsonTokenType Type, string Text)> fields, long offset)
    {
        var values = fields.ToDictionary(field => field.Name, StringComparer.Ordinal);
        string S(string field) => values.TryGetValue(field, out var value) && value.Type == JsonTokenType.String ? value.Text : null;
        int I(string field) => int.Parse(values[field].Text, CultureInfo.InvariantCulture);
        double D(string field) => double.Parse(values[field].Text, CultureInfo.InvariantCulture);
        Require(values.Count is 14 or 15 && values.ContainsKey("EventId") && values.ContainsKey("SourceId")
            && values.ContainsKey("OriginEconomyId") && values.ContainsKey("OriginCohortId") && values.ContainsKey("DestinationEconomyId")
            && values.ContainsKey("DestinationCohortId") && values.ContainsKey("ChannelId") && values.ContainsKey("GenreId")
            && values.ContainsKey("ProductId") && (values.Count == 14 || values.ContainsKey("OriginEventId")), $"Unexpected fields near byte {offset}");
        return new(S("EventId"), S("SourceId"), I("OriginMonth"), I("ArrivalMonth"), S("OriginEconomyId"), S("OriginCohortId"),
            S("DestinationEconomyId"), S("DestinationCohortId"), S("ChannelId"), S("GenreId"), S("ProductId"),
            D("AudienceOverlap"), D("Reach"), D("Appeal"), S("OriginEventId"));
    }

    private static byte[] Pack(DmGenrePropagation[] rows)
    {
        var dictionary = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var r in rows) foreach (string value in TextFields(r))
            if (value != null) dictionary.TryAdd(value, dictionary.Count + 1);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write7BitEncodedInt(dictionary.Count);
        foreach (var value in dictionary.Keys) writer.Write(value);
        writer.Write7BitEncodedInt(rows.Length);
        foreach (var r in rows)
        {
            foreach (var value in TextFields(r)) writer.Write7BitEncodedInt(value == null ? 0 : dictionary[value]);
            writer.Write7BitEncodedInt(r.OriginMonth);
            writer.Write7BitEncodedInt(r.ArrivalMonth);
            writer.Write(r.AudienceOverlap);
            writer.Write(r.Reach);
            writer.Write(r.Appeal);
        }
        return stream.ToArray();
    }

    private static string[] TextFields(DmGenrePropagation r) => [r.EventId, r.SourceId, r.OriginEconomyId, r.OriginCohortId,
        r.DestinationEconomyId, r.DestinationCohortId, r.ChannelId, r.GenreId, r.ProductId, r.OriginEventId];

    private static DmGenrePropagation[] Unpack(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        return Unpack(stream);
    }

    private static DmGenrePropagation[] UnpackBrotli(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var brotli = new BrotliStream(stream, CompressionMode.Decompress);
        return Unpack(brotli);
    }

    private static DmGenrePropagation[] Unpack(Stream stream)
    {
        using var reader = new BinaryReader(stream);
        var table = new string[reader.Read7BitEncodedInt() + 1];
        for (int i = 1; i < table.Length; i++) table[i] = reader.ReadString();
        string S() => table[reader.Read7BitEncodedInt()];
        var rows = new DmGenrePropagation[reader.Read7BitEncodedInt()];
        for (int i = 0; i < rows.Length; i++)
        {
            string id = S(), source = S(), origin = S(), originSlice = S(), destination = S(), destinationSlice = S();
            string channel = S(), genre = S(), product = S(), originEvent = S();
            rows[i] = new(id, source, reader.Read7BitEncodedInt(), reader.Read7BitEncodedInt(), origin, originSlice, destination,
                destinationSlice, channel, genre, product, reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), originEvent);
        }
        Require(stream.ReadByte() == -1, "Surplus bytes");
        return rows;
    }

    private static byte[] Compress(byte[] bytes)
    {
        using var stream = new MemoryStream();
        using (var brotli = new BrotliStream(stream, CompressionLevel.Fastest, leaveOpen: true)) brotli.Write(bytes);
        return stream.ToArray();
    }

    private static byte[] Inflate(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var brotli = new BrotliStream(stream, CompressionMode.Decompress);
        using var output = new MemoryStream();
        brotli.CopyTo(output);
        return output.ToArray();
    }

    private static DmGenrePropagation[] ReadJson(byte[] bytes) => JsonSerializer.Deserialize<DmGenrePropagation[]>(bytes);

    private static void Bench(string name, Func<DmGenrePropagation[]> read)
    {
        for (int i = 0; i < 3; i++) _ = read();
        var times = new double[9];
        long allocated = 0;
        for (int i = 0; i < times.Length; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            var rows = read();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            GC.KeepAlive(rows);
        }
        Array.Sort(times);
        Console.WriteLine($" READ {name} medianMs={times[4]:F3} bytesAllocated={allocated / times.Length}");
    }

    private static void CheckRows(IReadOnlyList<DmGenrePropagation> expected, IReadOnlyList<DmGenrePropagation> actual)
    {
        Require(expected.Count == actual.Count, "Page row count changed");
        for (int i = 0; i < expected.Count; i++)
        {
            var left = expected[i];
            var right = actual[i];
            Require(left == right && Bits(left.Reach) == Bits(right.Reach) && Bits(left.Appeal) == Bits(right.Appeal)
                && Bits(left.AudienceOverlap) == Bits(right.AudienceOverlap), $"Field, order or double changed at row {i}");
        }
    }

    private static long Bits(double value) => BitConverter.DoubleToInt64Bits(value);

    private static void CheckMonthlyQueries(List<Page> pages, Dictionary<PageKey, byte[]> archive)
    {
        var legacy = new DmGenreState { ClosedMonth = 36 };
        foreach (var p in pages.Where(p => p.Key.Queue == "Arrivals")) legacy.Arrivals.Add(p.Key.Month, p.Rows.ToList());
        foreach (int month in new[] { 36, 12, 24, 36, 500 })
        {
            DmGenrePropagation[] decoded = archive.TryGetValue(new("Arrivals", month), out var page) ? Unpack(Inflate(page)) : [];
            CheckRows(DmGenreMarket.ReadArrivals(legacy, month), decoded);
        }
        Require(archive.Keys.Any(k => k.Queue == "Pending"), "Missing future routes");
    }

    private static void LongRoute()
    {
        var audiences = new[] { new DmGenreAudience("USA", "middle", 100_000), new DmGenreAudience("JPN", "middle", 100_000) };
        var contact = new DmGenreContact("custom-origin", "future-source", "USA", "middle", "PZL",
            DmGenreContactKind.Demo, .8, .95, "work/");
        var route = new DmGenreRoute("custom", "USA", "JPN", "middle", "opaque-channel", 170, .8, 1, 1, 1, 1, 1);
        var world = new DmGenreState();
        DmGenreMarket.BeginMonth(world, 36, audiences, [contact]);
        DmGenreMarket.CloseMonth(world, 36, routes: [route]);
        var loaded = new DmGenreState { FrozenMonth = 36, ClosedMonth = 36, Memory = new(world.Memory) };
        var future = world.Pending[206].ToArray();
        var negativeZero = future[0] with { EventId = "zero-test", AudienceOverlap = -0.0, ProductId = null };
        CheckRows([negativeZero], Unpack(Inflate(Compress(Pack([negativeZero])))));
        loaded.Pending.Add(206, Unpack(Inflate(Compress(Pack(future)))).ToList());
        foreach (int month in new[] { 205, 207 })
        {
            foreach (var state in new[] { world, loaded })
            {
                DmGenreMarket.BeginMonth(state, month, audiences);
                DmGenreMarket.CloseMonth(state, month);
            }
            CheckRows(DmGenreMarket.ReadArrivals(world, month), DmGenreMarket.ReadArrivals(loaded, month));
            Require(DmGenreMarket.ReadDemand(world, month, "JPN", "middle", "PZL") ==
                DmGenreMarket.ReadDemand(loaded, month, "JPN", "middle", "PZL"), "Long-route demand diverged");
        }
        Require(loaded.Pending.Count == 0 && DmGenreMarket.ReadArrivals(loaded, 207).Single().ArrivalMonth == 206,
            "Long route expired, or scheduled and applied months collapsed");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
