using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

// Applied-month archive. Wire format and physics use separate representations.
[JsonConverter(typeof(DmGenreArrivalJsonConverter))]
public sealed class DmGenreArrivalArchive
{
    internal const int RowsPerPage = 4096;
    internal const int MaxRawBytes = 4 * 1024 * 1024;
    internal const int MaxCompressedBytes = MaxRawBytes + 4096;
    private const int MaxBase64Chars = ((MaxCompressedBytes + 2) / 3) * 4;
    private const int MaxPages = 32768, MaxMonths = 16384;
    private const long MaxArchiveBytes = 512L * 1024 * 1024;
    private const long MaxDecodedBytes = 16L * 1024 * 1024 * 1024;
    private sealed record Page(int Count, int RawLength, byte[] Digest, byte[] Payload);
    private readonly SortedDictionary<int, List<Page>> months = new();
    private int pageCount;
    private long compressedBytes, rawBytes;

    internal IEnumerable<int> Months => months.Keys;
    internal long RowCount => months.Values.Sum(pages => pages.Sum(page => (long)page.Count));

    // Publish only after all pages for the applied month have been encoded and checked.
    internal void Add(int month, IEnumerable<DmGenrePropagation> rows)
    {
        if (month < 0 || months.ContainsKey(month) || months.Count >= MaxMonths)
            throw new JsonException("Invalid or duplicate genre arrival month");
        var pages = new List<Page>();
        using var body = new MemoryStream();
        body.WriteByte((byte)'[');
        int count = 0;
        long monthCompressed = 0, monthRaw = 0;
        void Seal()
        {
            body.WriteByte((byte)']');
            var raw = body.GetBuffer().AsSpan(0, (int)body.Length);
            using var output = new MemoryStream();
            using (var brotli = new BrotliStream(output, CompressionLevel.Fastest, leaveOpen: true)) brotli.Write(raw);
            monthCompressed += output.Length;
            monthRaw += raw.Length;
            if (output.Length > MaxCompressedBytes || pageCount + pages.Count >= MaxPages ||
                compressedBytes + monthCompressed > MaxArchiveBytes || rawBytes + monthRaw > MaxDecodedBytes)
                throw new JsonException("Genre arrival archive exceeds size limits");
            pages.Add(new(count, raw.Length, Checksum(raw, month, pages.Count, count), output.ToArray()));
            body.SetLength(0);
            body.WriteByte((byte)'[');
            count = 0;
        }
        foreach (var row in rows)
        {
            ValidateRow(row, month);
            var encoded = JsonSerializer.SerializeToUtf8Bytes(row);
            if (encoded.Length > MaxRawBytes - 2) throw new JsonException("One genre arrival exceeds the page byte limit");
            if (count == RowsPerPage || count > 0 && body.Length + encoded.Length + 2 > MaxRawBytes) Seal();
            if (count++ > 0) body.WriteByte((byte)',');
            body.Write(encoded);
        }
        if (count > 0) Seal();
        months.Add(month, pages);
        pageCount += pages.Count;
        compressedBytes += monthCompressed;
        rawBytes += monthRaw;
    }

    internal void RemoveBefore(long earliest)
    {
        foreach (int month in months.Keys.TakeWhile(month => month < earliest).ToArray())
        {
            var pages = months[month];
            pageCount -= pages.Count;
            foreach (var page in pages)
            {
                compressedBytes -= page.Payload.Length;
                rawBytes -= page.RawLength;
            }
            months.Remove(month);
        }
    }

    internal IEnumerable<DmGenrePropagation> ReadRows(int month)
    {
        if (!months.TryGetValue(month, out var pages)) yield break;
        for (int index = 0; index < pages.Count; index++)
        foreach (var row in Decode(pages[index], month, index))
            yield return row;
    }

    private static void ValidateRow(DmGenrePropagation row, int month)
    {
        if (row == null || row.OriginMonth < 0 || row.ArrivalMonth <= row.OriginMonth || row.ArrivalMonth > month ||
            !(row.AudienceOverlap is >= 0 and <= 1 && row.Reach is >= 0 and <= 1 && row.Appeal is >= 0 and <= 1))
            throw new JsonException("Invalid genre arrival timing or strength");
    }

    private static byte[] Checksum(ReadOnlySpan<byte> raw, int month, int index, int rows)
    {
        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(header, month);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], index);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], rows);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(header);
        hash.AppendData(raw);
        return hash.GetHashAndReset();
    }

    private static DmGenrePropagation[] Decode(Page page, int month, int index, bool verifyOnly = false)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(page.RawLength);
        try { return DecodeRows(page, month, index, buffer.AsSpan(0, page.RawLength), verifyOnly); }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static DmGenrePropagation[] DecodeRows(Page page, int month, int index, Span<byte> raw, bool verifyOnly)
    {
        using var decoder = new BrotliDecoder();
        var status = decoder.Decompress(page.Payload, raw, out int consumed, out int written);
        if (status != OperationStatus.Done || consumed != page.Payload.Length || written != raw.Length ||
            !CryptographicOperations.FixedTimeEquals(Checksum(raw, month, index, page.Count), page.Digest))
            throw new JsonException("Invalid genre arrival page length or checksum");

        var reader = new Utf8JsonReader(raw);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Expected genre arrival rows");
        var rows = verifyOnly ? Array.Empty<DmGenrePropagation>() : new DmGenrePropagation[page.Count];
        for (int row = 0; row < page.Count; row++)
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new JsonException("Missing genre arrival row");
            var item = JsonSerializer.Deserialize<DmGenrePropagation>(ref reader);
            ValidateRow(item, month);
            if (!verifyOnly) rows[row] = item;
        }
        if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray || reader.Read())
            throw new JsonException("Trailing genre arrival data");
        return rows;
    }

    internal static DmGenreArrivalArchive ReadWire(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object) throw new JsonException("Expected genre arrival archive");
        var result = new DmGenreArrivalArchive();
        bool paged = node.TryGetProperty("Version", out var version);
        if (paged)
        {
            if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number != 1 ||
                node.EnumerateObject().Count() != 2 || !node.TryGetProperty("Months", out var index) || index.ValueKind != JsonValueKind.Object)
                throw new JsonException("Invalid genre arrival archive version or month index");
            node = index;
        }
        foreach (var property in node.EnumerateObject())
        {
            if (!int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int month) ||
                property.Name != month.ToString(CultureInfo.InvariantCulture) || result.months.ContainsKey(month) ||
                result.months.Count >= MaxMonths || property.Value.ValueKind != JsonValueKind.Array)
                throw new JsonException("Invalid or duplicate genre arrival month");
            if (!paged)
            {
                result.Add(month, property.Value.EnumerateArray().Select(row => row.Deserialize<DmGenrePropagation>()));
                continue;
            }
            var pages = new List<Page>();
            foreach (var item in property.Value.EnumerateArray())
            {
                if (++result.pageCount > MaxPages || item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Count() != 4)
                    throw new JsonException("Too many or invalid genre arrival pages");
                var page = new Page(ReadInt(item, "Count", 1, RowsPerPage), ReadInt(item, "RawLength", 2, MaxRawBytes),
                    ReadBase64(item, "Digest", 44, 32, 32), ReadBase64(item, "Payload", MaxBase64Chars, 1, MaxCompressedBytes));
                result.compressedBytes += page.Payload.Length;
                result.rawBytes += page.RawLength;
                if (result.compressedBytes > MaxArchiveBytes || result.rawBytes > MaxDecodedBytes)
                    throw new JsonException("Genre arrival archive exceeds size limits");
                _ = Decode(page, month, pages.Count, verifyOnly: true);
                pages.Add(page);
            }
            result.months.Add(month, pages);
        }
        return result;
    }

    private static int ReadInt(JsonElement item, string name, int minimum, int maximum) =>
        item.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number &&
        property.TryGetInt32(out int value) && value >= minimum && value <= maximum ? value :
        throw new JsonException($"Invalid genre arrival page {name}");

    private static byte[] ReadBase64(JsonElement item, string name, int maxChars, int minimum, int maximum)
    {
        if (!item.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String ||
            value.GetRawText().Length > maxChars * 6 + 2)
            throw new JsonException($"Invalid genre arrival page {name}");
        // A campaign JSON rewrite can turn a Base64 character into a six-character Unicode escape.
        string text = value.GetString();
        if (text.Length == 0 || text.Length > maxChars || text.Length % 4 != 0)
            throw new JsonException($"Invalid genre arrival page {name}");
        int padding = text[^1] != '=' ? 0 : text[^2] == '=' ? 2 : 1;
        int length = text.Length / 4 * 3 - padding;
        if (length < minimum || length > maximum)
            throw new JsonException($"Invalid genre arrival page {name}");
        var data = new byte[length];
        if (!Convert.TryFromBase64Chars(text.AsSpan(), data, out int written) || written != length)
            throw new JsonException($"Invalid genre arrival page {name}");
        return data;
    }

    internal void WriteWire(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        if (months.Count > 0)
        {
            writer.WriteNumber("Version", 1);
            writer.WriteStartObject("Months");
            foreach (var (month, pages) in months)
            {
                writer.WriteStartArray(month.ToString(CultureInfo.InvariantCulture));
                foreach (var page in pages)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("Count", page.Count);
                    writer.WriteNumber("RawLength", page.RawLength);
                    writer.WriteBase64String("Digest", page.Digest);
                    writer.WriteBase64String("Payload", page.Payload);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }
}

public sealed class DmGenreArrivalJsonConverter : JsonConverter<DmGenreArrivalArchive>
{
    public override bool HandleNull => true;

    public override DmGenreArrivalArchive Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return DmGenreArrivalArchive.ReadWire(document.RootElement);
    }

    public override void Write(Utf8JsonWriter writer, DmGenreArrivalArchive value, JsonSerializerOptions options) =>
        (value ?? throw new JsonException("Missing genre arrival archive")).WriteWire(writer);
}

internal sealed class DmGenreArrivalLegacyJsonConverter : JsonConverter<DmGenreArrivalArchive>
{
    public override DmGenreArrivalArchive Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        new DmGenreArrivalJsonConverter().Read(ref reader, type, options);

    public override void Write(Utf8JsonWriter writer, DmGenreArrivalArchive value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (int month in value.Months)
        {
            writer.WriteStartArray(month.ToString(CultureInfo.InvariantCulture));
            foreach (var row in value.ReadRows(month))
            {
                JsonSerializer.Serialize(writer, row, options);
                if (writer.BytesPending >= 64 * 1024) writer.Flush();
            }
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }
}
