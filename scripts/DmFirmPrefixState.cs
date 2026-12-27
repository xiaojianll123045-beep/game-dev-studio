using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

public readonly record struct DmFirmPrefixVector(long Revenue, long Profit, long Cash);

// All rates use 1/300 of a minor currency unit. The denominator is fixed for this save format.
// Constant-rate versions encode their prefix implicitly: F(origin + n) = n * MonthlyRate.
public sealed record DmFirmPrefixCurve(string Version, int Origin, DmFirmPrefixVector MonthlyRate);

public readonly record struct DmFirmPrefixAnchor(long Booked, long Tail)
{
    internal (DmFirmPrefixAnchor Anchor, long Delta) Advance(Int128 prefixDifference)
    {
        const long q = DmFirmPrefixState.Denominator;
        Int128 exact = checked((Int128)Booked * q + Tail + prefixDifference);
        long target = checked((long)(exact / q));
        return (new(target, (long)(exact % q)), checked(target - Booked));
    }
}

public sealed record DmFirmPrefixPosition(int Boundary, DmFirmPrefixCurve Curve, DmFirmPrefixVector Multiplier,
    DmFirmPrefixAnchor Revenue, DmFirmPrefixAnchor Profit, DmFirmPrefixAnchor Cash);

public sealed record DmFirmPrefixReceipt(string Stream, DmFirmPrefixCurve Curve, int From, int Through,
    DmFirmPrefixVector Multiplier, DmFirmPrefixVector Amount);

public sealed partial class DmFirmPrefixState
{
#if DEBUG
    internal static void AddPackedReceiptTest(JsonSerializerOptions options)
    {
        if (Environment.GetEnvironmentVariable("GDT_PACK_PREFIX") == "1" && SteamManager.QaIsolationActive)
            options.Converters.Add(new PackedReceipt());
    }
    private sealed class PackedReceipt : System.Text.Json.Serialization.JsonConverter<DmFirmPrefixReceipt>
    {
        public override void Write(Utf8JsonWriter w, DmFirmPrefixReceipt row, JsonSerializerOptions options)
        {
            void Vector(DmFirmPrefixVector v) { w.WriteNumberValue(v.Revenue); w.WriteNumberValue(v.Profit); w.WriteNumberValue(v.Cash); }
            w.WriteStartArray(); w.WriteStringValue(row.Stream); w.WriteStringValue(row.Curve.Version);
            w.WriteNumberValue(row.Curve.Origin); w.WriteNumberValue(row.From); w.WriteNumberValue(row.Through);
            Vector(row.Curve.MonthlyRate); Vector(row.Multiplier); Vector(row.Amount); w.WriteEndArray();
        }
        private static long Number(ref Utf8JsonReader r) => r.Read() && r.TokenType == JsonTokenType.Number && r.TryGetInt64(out long n) ? n : throw new JsonException();
        private static string Text(ref Utf8JsonReader r) => r.Read() && r.TokenType == JsonTokenType.String ? r.GetString() : throw new JsonException();
        private static DmFirmPrefixVector Vector(ref Utf8JsonReader r) => new(Number(ref r), Number(ref r), Number(ref r));
        public override DmFirmPrefixReceipt Read(ref Utf8JsonReader r, Type type, JsonSerializerOptions options)
        {
            if (r.TokenType == JsonTokenType.StartObject) return JsonSerializer.Deserialize<DmFirmPrefixReceipt>(ref r);
            if (r.TokenType != JsonTokenType.StartArray) throw new JsonException();
            string stream = Text(ref r), version = Text(ref r);
            int origin = checked((int)Number(ref r)), from = checked((int)Number(ref r)), through = checked((int)Number(ref r));
            var row = new DmFirmPrefixReceipt(stream, new(version, origin, Vector(ref r)), from, through, Vector(ref r), Vector(ref r));
            if (!r.Read() || r.TokenType != JsonTokenType.EndArray) throw new JsonException();
            return row;
        }
    }
    internal static void CheckPackedReceipts()
    {
        var options = new JsonSerializerOptions(); options.Converters.Add(new PackedReceipt());
        var rows = new Dictionary<string, DmFirmPrefixReceipt>();
        for (int i = 0; i < 13242; i++) {
            string stream = StreamId(i, "USD", "企业/closed");
            rows.Add(ReceiptId(stream, 9, 10), new(stream, new("v1", 0, new(i, -i, 300)), 9, 10, new(1, 2, 3), new(long.MinValue, i, long.MaxValue)));
        }
        var old = JsonSerializer.SerializeToUtf8Bytes(rows);
        var packed = JsonSerializer.SerializeToUtf8Bytes(rows, options);
        foreach (var input in new[] { old, packed })
            if (!rows.SequenceEqual(JsonSerializer.Deserialize<Dictionary<string, DmFirmPrefixReceipt>>(input, options))) throw new InvalidOperationException("Receipt mismatch");
        try { JsonSerializer.Deserialize<DmFirmPrefixReceipt>("[1]", options); throw new InvalidOperationException("Invalid receipt accepted"); }
        catch (JsonException) { }
        Godot.GD.Print($"PREFIX PACK PASS rows={rows.Count} old={old.Length} packed={packed.Length}");
    }
#endif
    public const long Denominator = 300;
    public Dictionary<string, DmFirmPrefixPosition> Positions { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmFirmPrefixReceipt> Receipts { get; set; } = new(StringComparer.Ordinal);
    private readonly List<DmFirmPrefixReceipt> _pending = new();
    private readonly Dictionary<(string Group, DmFirmPrefixVector Rate, DmFirmPrefixVector Multiplier, long Steps),
        (Int128 Revenue, Int128 Profit, Int128 Cash)> _batch = new();
    private int _batchMonth = -1;

    internal static string StreamId(int company, string currency, string template) =>
        string.Create(CultureInfo.InvariantCulture, $"{company}/{currency.Length}:{currency}/{template}");

    private static string ReceiptId(string stream, int from, int through) =>
        string.Create(CultureInfo.InvariantCulture, $"{stream.Length}:{stream}/{from}/{through}");

    internal DmFirmPrefixReceipt FindReceipt(string stream, int from, int through) =>
        Receipts.GetValueOrDefault(ReceiptId(stream, from, through));

    private static bool MatchesReceiptId(string key, string stream, int from, int through)
    {
        Span<char> buffer = stackalloc char[160];
        if (!buffer.TryWrite(CultureInfo.InvariantCulture, $"{stream.Length}:{stream}/{from}/{through}", out int length))
            return key == ReceiptId(stream, from, through);
        return buffer[..length].SequenceEqual(key.AsSpan());
    }

    internal bool TryClose(string stream, DmFirmPrefixCurve curve, int from, int through,
        DmFirmPrefixVector multiplier, out DmFirmPrefixReceipt receipt)
    {
        if (string.IsNullOrWhiteSpace(stream) || curve == null || string.IsNullOrWhiteSpace(curve.Version) ||
            from < 0 || through <= from || curve.Origin < 0 || curve.Origin > from)
            throw new ArgumentException("Invalid firm prefix interval");
        // One writer owns each interval in a company/currency/template stream, even across group versions.
        string id = ReceiptId(stream, from, through);
        if (Receipts.TryGetValue(id, out var previous))
        {
            if (previous.Curve != curve || previous.Multiplier != multiplier)
                throw new InvalidOperationException("Conflicting firm prefix receipt");
            receipt = previous;
            return false;
        }

        var opening = Positions.GetValueOrDefault(stream);
        if (opening != null && opening.Curve == curve) curve = opening.Curve;
        if (opening != null && (opening.Boundary != from ||
            (opening.Curve != curve || opening.Multiplier != multiplier) && curve.Origin != from))
            throw new InvalidOperationException("Firm prefix must close the old version at the group boundary");

        long steps = through - (long)from;
        if (_batchMonth != through) { _batch.Clear(); _batchMonth = through; }
        var key = (curve.Version, curve.MonthlyRate, multiplier, steps);
        if (!_batch.TryGetValue(key, out var delta))
        {
            delta = (Scaled(curve.MonthlyRate.Revenue, multiplier.Revenue, steps),
                Scaled(curve.MonthlyRate.Profit, multiplier.Profit, steps), Scaled(curve.MonthlyRate.Cash, multiplier.Cash, steps));
            _batch.Add(key, delta);
        }
        var revenue = (opening?.Revenue ?? default).Advance(delta.Revenue);
        var profit = (opening?.Profit ?? default).Advance(delta.Profit);
        var cash = (opening?.Cash ?? default).Advance(delta.Cash);
        var position = new DmFirmPrefixPosition(through, curve, multiplier, revenue.Anchor, profit.Anchor, cash.Anchor);
        receipt = new(stream, curve, from, through, multiplier, new(revenue.Delta, profit.Delta, cash.Delta));
        Receipts.Add(id, receipt);
        Positions[stream] = position;
        _pending.Add(receipt);
        return true;
    }

    private static Int128 Scaled(long rate, long multiplier, long steps) => checked((Int128)rate * multiplier * steps);

    internal void ValidateIncremental(int month, int effectiveMonth)
    {
        foreach (var receipt in _pending)
            if (receipt.Through > month || receipt.From < effectiveMonth - 1 ||
                FindReceipt(receipt.Stream, receipt.From, receipt.Through) != receipt ||
                !Positions.TryGetValue(receipt.Stream, out var position) || position.Boundary < receipt.Through)
                throw new JsonException("Invalid pending firm prefix receipt");
        ValidateClosedMonth(month);
        _pending.Clear();
    }

    internal void Validate(int throughMonth)
    {
        if (Positions == null || Receipts == null || Receipts.Any(pair => pair.Value == null ||
            string.IsNullOrWhiteSpace(pair.Value.Stream) || pair.Value.Through > throughMonth ||
            !MatchesReceiptId(pair.Key, pair.Value.Stream, pair.Value.From, pair.Value.Through)))
            throw new JsonException("Invalid firm prefix receipt");
#if DEBUG
        bool compare = Environment.GetEnvironmentVariable("GDT_VERIFY_PREFIX") == "1";
        long before = GC.GetAllocatedBytesForCurrentThread();
#endif
        bool ordered = ValidateAppendOrder();
        if (!ordered) {
            var sorted = Receipts.Values.ToArray();
            Array.Sort(sorted, static (a, b) => {
                int stream = StringComparer.Ordinal.Compare(a.Stream, b.Stream);
                return stream != 0 ? stream : a.From.CompareTo(b.From);
            });
            if (!ValidateAppendOrder(sorted)) throw new JsonException("Firm prefix history does not reconcile");
        }
#if DEBUG
        long checkpoint = GC.GetAllocatedBytesForCurrentThread();
        if (compare) {
            ValidateSorted();
            long reference = GC.GetAllocatedBytesForCurrentThread() - checkpoint;
            Godot.GD.Print($"PREFIX PASS month={throughMonth} rows={Receipts.Count} streams={Positions.Count} ordered={ordered} bytes={checkpoint-before} baseline={reference}");
            return;
        }
#endif
    }

#if DEBUG
    internal static void CheckReceiptOrder()
    {
        var book = new DmFirmPrefixState();
        var curve = new DmFirmPrefixCurve("v1", 0, new(901, -301, 122));
        for (int month = 0; month < 12; month++)
            for (int i = 0; i < 1024; i++)
                book.TryClose(StreamId(i, "USD", "closed"), curve with { }, month, month + 1, new(1, 2, 3), out _);
        if (book.Receipts.Values.Any(row => !ReferenceEquals(row.Curve, book.Positions[row.Stream].Curve)))
            throw new InvalidOperationException("Equal curve was not reused");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(book);
        var options = CampusPersistence.ReceiptReadOptions;
        var prior = new JsonSerializerOptions(options);
        prior.Converters.Remove(prior.Converters.Single(c => c.CanConvert(typeof(DmFirmPrefixVector))));
        foreach (var config in new[] { prior, options }) {
            _ = JsonSerializer.Deserialize<DmFirmPrefixState>(bytes, config);
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            long before = GC.GetAllocatedBytesForCurrentThread();
            var decoded = JsonSerializer.Deserialize<DmFirmPrefixState>(bytes, config);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            double elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (!bytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(decoded))) throw new JsonException("Receipt vectors changed");
            Godot.GD.Print($"VECTOR PASS direct={config == options} bytes={allocated} ms={elapsed:F2}");
        }
        var restored = JsonSerializer.Deserialize<DmFirmPrefixState>(bytes, options);
        var firstCurve = restored.Receipts.Values.First().Curve;
        if (restored.Receipts.Values.Any(row => !ReferenceEquals(firstCurve, row.Curve))) throw new JsonException("Curve sharing");
        var variants = new[] { curve, curve with { Origin = 1 }, curve with { Version = "v2" }, curve with { MonthlyRate = new(1, 2, 3) } };
        if (!variants.SequenceEqual(JsonSerializer.Deserialize<DmFirmPrefixCurve[]>(JsonSerializer.SerializeToUtf8Bytes(variants), options)))
            throw new JsonException("Curve distinction");
        Godot.GD.Print("PREFIX READ PASS rows=12288 shared=1 variants=4");
        restored.Validate(12);
        if (!bytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(restored))) throw new JsonException("Prefix history changed");
        Godot.GD.Print("PREFIX SHARE PASS rows=12288 curves=1024 replay=1");
        if (!book.ValidateAppendOrder()) throw new InvalidOperationException("Ordered receipt replay");
        book.Validate(12);
        book.Receipts = book.Receipts.Reverse().ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        if (book.ValidateAppendOrder()) throw new InvalidOperationException("Expected sorted fallback");
        book.Validate(12);
        var first = book.Receipts.First();
        book.Receipts[first.Key] = first.Value with { Amount = new(0, 0, 0) };
        try { book.Validate(12); throw new InvalidOperationException("Corrupt receipt accepted"); }
        catch (JsonException) { }
        book.Receipts[first.Key] = first.Value;
        var position = book.Positions[first.Value.Stream];
        book.Positions[first.Value.Stream] = position with { Boundary = 13 };
        try { book.Validate(12); throw new InvalidOperationException("Wrong boundary accepted"); }
        catch (JsonException) { }
        book.Positions[first.Value.Stream] = position;
        book.Receipts.Remove(ReceiptId(first.Value.Stream, 5, 6));
        try { book.Validate(12); throw new InvalidOperationException("Missing interval accepted"); }
        catch (JsonException) { }
        Godot.GD.Print("PREFIX ORDER PASS rows=12288 reversed=1 corruptRejected=1 boundaryRejected=1 gapRejected=1");
    }
#endif
    private bool ValidateAppendOrder(IEnumerable<DmFirmPrefixReceipt> sorted = null)
    {
        // Streams may interleave. A discontinuity needs the canonical sorted replay,
        // including when an old save lists a later interval before its predecessor.
        var balances = new Dictionary<string, (int End, DmFirmPrefixCurve Curve, DmFirmPrefixVector Factor,
            DmFirmPrefixAnchor Revenue, DmFirmPrefixAnchor Profit, DmFirmPrefixAnchor Cash)>(Positions.Count, StringComparer.Ordinal);
        try {
            foreach (var row in sorted ?? Receipts.Values) {
                var curve = row.Curve;
                if (curve == null || string.IsNullOrWhiteSpace(curve.Version) || row.From < 0 || row.Through <= row.From ||
                    curve.Origin < 0 || curve.Origin > row.From) return false;
                ref var prev = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(balances, row.Stream, out bool exists);
                if (exists && (prev.End != row.From ||
                    (prev.Curve != curve || prev.Factor != row.Multiplier) && curve.Origin != row.From)) return false;
                long steps = row.Through - (long)row.From;
                var rate = curve.MonthlyRate;
                var factor = row.Multiplier;
                var revenue = prev.Revenue.Advance(Scaled(rate.Revenue, factor.Revenue, steps));
                var profit = prev.Profit.Advance(Scaled(rate.Profit, factor.Profit, steps));
                var cash = prev.Cash.Advance(Scaled(rate.Cash, factor.Cash, steps));
                if (row.Amount != new DmFirmPrefixVector(revenue.Delta, profit.Delta, cash.Delta)) return false;
                prev = (row.Through, curve, factor, revenue.Anchor, profit.Anchor, cash.Anchor);
            }
        } catch (ArithmeticException) { return false; }
        if (balances.Count != Positions.Count) return false;
        foreach (var (stream, saved) in Positions) {
            if (saved == null || !balances.TryGetValue(stream, out var b) || b.End != saved.Boundary ||
                b.Curve != saved.Curve || b.Factor != saved.Multiplier || b.Revenue != saved.Revenue ||
                b.Profit != saved.Profit || b.Cash != saved.Cash) return false;
        }
        return true;
    }

#if DEBUG
    private void ValidateSorted()
    {
        var replay = new DmFirmPrefixState();
        try
        {
            foreach (var row in Receipts.Values.OrderBy(row => row.Stream, StringComparer.Ordinal).ThenBy(row => row.From))
                if (!replay.TryClose(row.Stream, row.Curve, row.From, row.Through, row.Multiplier, out var computed) ||
                    computed != row) throw new JsonException("Firm prefix receipt does not reconcile");
        }
        catch (Exception ex) when (ex is ArithmeticException or ArgumentException or InvalidOperationException)
        {
            throw new JsonException("Invalid firm prefix history", ex);
        }
        if (Positions.Count != replay.Positions.Count || Positions.Any(pair =>
            !replay.Positions.TryGetValue(pair.Key, out var position) || pair.Value != position))
            throw new JsonException("Firm prefix positions do not reconcile");
    }
#endif
}

public sealed partial class DmEnterpriseState
{
    public DmFirmPrefixState Prefix { get; set; } = new();

    partial void ValidatePrefix(int committedMonth)
    {
        if (Prefix == null) throw new JsonException("Missing firm prefix state");
        if (OpenMonth == committedMonth)
        {
            Prefix.ValidateIncremental(committedMonth, EffectiveMonth);
            return;
        }
        Prefix.Validate(committedMonth);
        Prefix.ValidateClosedHistory(EffectiveMonth, committedMonth);
        if (Prefix.Receipts.Values.Any(row => row.From < EffectiveMonth - 1))
            throw new JsonException("Firm prefix predates enterprise activation");
    }
}
