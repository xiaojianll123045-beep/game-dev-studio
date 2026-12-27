using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public static partial class DmCohortService
{
    public static void PromotePendingSavings(DmCohortLayer layer)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(layer.HardwareSavingsPendingMinor);
        ArgumentOutOfRangeException.ThrowIfNegative(layer.HardwareSavingsDeferredRefundMinor);
        layer.HardwareSavingsMinor = checked(layer.HardwareSavingsMinor + layer.HardwareSavingsPendingMinor);
        layer.HardwareSavingsPendingMinor = layer.HardwareSavingsDeferredRefundMinor;
        layer.HardwareSavingsDeferredRefundMinor = 0;
    }

    public static void PackSavings(DmCohortState state)
    {
        ValidateSavingsSlots(state);
        var arena = new System.Buffers.ArrayBufferWriter<byte>(4096);
        using var writer = new Utf8JsonWriter(arena);
        int[] offsets = new int[33], ids = new int[32];
        var updates = state.Groups.Where(group => group.SavingsBuckets == null)
            .Select(group =>
            {
                if (group.Layers.Count > ids.Length)
                {
                    ids = new int[Math.Max(group.Layers.Count, ids.Length * 2)];
                    offsets = new int[ids.Length + 1];
                }
                var buckets = PackSavingsGroup(group, arena, writer, offsets, ids);
                if (SavingsLedger(group.Layers) != SavingsLedger(buckets))
                    throw new InvalidOperationException($"Cohort savings packing changed household balances in {group.Id}");
                return (Group: group, Buckets: buckets);
            }).ToArray();
        foreach (var (group, buckets) in updates)
        {
            group.SavingsBuckets = buckets;
            group.Layers = new();
        }
    }

    public static void MaterializeSavings(DmCohortState state)
    {
        if (!state.Groups.Any(group => group.SavingsBuckets != null)) return;
        ValidateSavingsSlots(state);
        var updates = state.Groups.Where(group => group.SavingsBuckets != null)
            .Select(group => (Group: group, Layers: ReadExactLayers(group).ToList())).ToArray();
        foreach (var (group, layers) in updates)
        {
            group.Layers = layers;
            group.SavingsBuckets = null;
        }
    }

    // Detached projections for archived groups. MaterializeSavings is required before mutating an archived group.
    public static IEnumerable<DmCohortLayer> ReadExactLayers(DmCohortGroup group)
    {
        if (group.SavingsBuckets == null) return group.Layers;
        return PackedRuns(group).OrderBy(row => row.Run.LayerId, Ordinal)
            .Select(row => UnpackSavingsRun(row.Profile, row.Cell, row.Run));
    }

    private static IEnumerable<(DmSavingsProfile Profile, DmSavingsCell Cell, DmSavingsRun Run)> PackedRuns(DmCohortGroup group)
    {
        foreach (var bucket in group.SavingsBuckets)
        foreach (var cell in bucket.Cells)
        foreach (var run in cell.Runs)
            yield return (bucket.Profile, cell, run);
    }

    private static bool HasScalarSavingsProfile(DmCohortLayer layer) => layer.HardwareSavingTargetId == null &&
        !layer.HasDevices && !layer.HasEntitlements && !layer.HasUnverifiedLicenseIds &&
        !layer.HasCategories && !layer.HasProducts && !layer.HasMemorySummaries &&
        !layer.HasHistory && !layer.HasHistoryClusters;

    // Compare canonical UTF-8 in full. Hash collisions cannot merge distinct profiles.
    private readonly struct SavingsProfileKey(byte[] bytes) : IEquatable<SavingsProfileKey>
    {
        private readonly byte[] data = bytes;
        public bool Equals(SavingsProfileKey other) => data.AsSpan().SequenceEqual(other.data);
        public override bool Equals(object obj) => obj is SavingsProfileKey other && Equals(other);
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.AddBytes(data);
            return hash.ToHashCode();
        }
    }

#if DEBUG
    private static readonly bool SavingsPackingReference = Environment.GetEnvironmentVariable("GDT_REFERENCE_PACKING") == "1";
#endif
    private static List<DmSavingsBucket> PackSavingsGroup(DmCohortGroup group, System.Buffers.ArrayBufferWriter<byte> arena,
        Utf8JsonWriter writer, int[] offsets, int[] ids)
    {
        if (DmExposureDecision.GroupProfiles is not {} batch || group.Layers.Count < 2) return PackSavingsReference(group);
        var rows = group.Layers.OrderBy(x => x.Id, Ordinal).ToArray();
        arena.ResetWrittenCount();
        for (int i=0; i<rows.Length; i++)
        {
            var row = rows[i];
            writer.Reset(arena);
            writer.WriteStartArray();
            writer.WriteNumberValue(row.TimeMinutes); writer.WriteNumberValue(row.Attention);
            writer.WriteNumberValue(row.HardwareSavingIntentMonth); writer.WriteStringValue(row.HardwareSavingTargetId);
            writer.WriteBooleanValue(row.DevicesComplete); writer.WriteBooleanValue(row.RightsComplete);
            if (!HasScalarSavingsProfile(row))
            {
                if (row.HasDevices) JsonSerializer.Serialize(writer, row.Devices.OrderBy(x => x.Key, Ordinal)); else writer.WriteNullValue();
                if (row.HasEntitlements) JsonSerializer.Serialize(writer, row.Entitlements.OrderBy(x => x.Key, Ordinal).Select(x => CopySavingsRightPair(x))); else writer.WriteNullValue();
                if (row.HasUnverifiedLicenseIds) JsonSerializer.Serialize(writer, row.UnverifiedLicenseIds.Order(Ordinal)); else writer.WriteNullValue();
                if (row.HasCategories) JsonSerializer.Serialize(writer, row.Categories.OrderBy(x => x.Key, Ordinal)); else writer.WriteNullValue();
                if (row.HasProducts) JsonSerializer.Serialize(writer, row.Products.OrderBy(x => x.Key, Ordinal)); else writer.WriteNullValue();
                if (row.HasMemorySummaries) JsonSerializer.Serialize(writer, row.MemorySummaries); else writer.WriteNullValue();
                if (row.HasHistory) JsonSerializer.Serialize(writer, row.History.OrderBy(x => x.Key, Ordinal)); else writer.WriteNullValue();
                if (row.HasHistoryClusters) JsonSerializer.Serialize(writer, row.HistoryClusters); else writer.WriteNullValue();
            }
            writer.WriteEndArray(); writer.Flush();
            offsets[i+1] = arena.WrittenCount;
        }
        int n = batch(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(arena.WrittenSpan), arena.WrittenCount, ref offsets[0], rows.Length, ref ids[0]);
        if (n <= 0 || n > rows.Length) throw new InvalidOperationException("Invalid savings profile count");
        var grouped = new List<DmCohortLayer>[n];
        for (int i=0; i<rows.Length; i++) (grouped[ids[i]] ??= new()).Add(rows[i]);
        bool reference = false;
#if DEBUG
        reference = SavingsPackingReference;
#endif
        var result = BuildSavingsBuckets(grouped.Select(g => (CopySavingsProfile(g[0]), g)), n, reference);
        if (DmExposureDecision.VerifySlices && !JsonSerializer.SerializeToUtf8Bytes(result).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(PackSavingsReference(group))))
            throw new InvalidOperationException("Savings profile mismatch " + group.Id);
        return result;
    }

    private static KeyValuePair<string, DmCohortEntitlement> CopySavingsRightPair(KeyValuePair<string, DmCohortEntitlement> pair) =>
        new(pair.Key, pair.Value.RenewalTerms.Count < 2 ? pair.Value : CopySavingsRight(pair.Value));

    private static List<DmSavingsBucket> PackSavingsReference(DmCohortGroup group)
    {
        var profiles = new Dictionary<(int TimeMinutes, int Attention, int IntentMonth, bool DevicesComplete, bool RightsComplete, SavingsProfileKey Json),
            (DmSavingsProfile Profile, List<DmCohortLayer> Layers)>();
        foreach (var layer in group.Layers.OrderBy(row => row.Id, Ordinal))
        {
            // A null target and empty collections serialize identically for all scalar profiles.
            // Keep the canonical JSON key for other profiles, including floating-point memory and arbitrary strings.
            var profile = HasScalarSavingsProfile(layer) ? null : CopySavingsProfile(layer);
            var key = (layer.TimeMinutes, layer.Attention, layer.HardwareSavingIntentMonth, layer.DevicesComplete, layer.RightsComplete,
                profile == null ? default(SavingsProfileKey) : new SavingsProfileKey(JsonSerializer.SerializeToUtf8Bytes(profile)));
            if (!profiles.TryGetValue(key, out var entry))
                profiles.Add(key, entry = (profile ?? CopySavingsProfile(layer), new()));
            entry.Layers.Add(layer);
        }
        return BuildSavingsBuckets(profiles.Values, profiles.Count, reference: true);
    }

    private static List<DmSavingsBucket> BuildSavingsBuckets(IEnumerable<(DmSavingsProfile Profile, List<DmCohortLayer> Layers)> profiles, int count, bool reference = false)
    {
        var buckets = new List<DmSavingsBucket>(count);
        foreach (var (profile, layers) in profiles)
        {
            if (layers.Count == 1)
            {
                var layer = layers[0];
                var run = PackHouseholdRun(layer, reference);
                var balance = new DmSavingsCell(layer.WalletMinor, layer.LockedMinor, layer.HardwareSavingsMinor,
                    layer.HardwareSavingsPendingMinor, layer.HardwareSavingsDeferredRefundMinor, layer.HardwareSavingRoomMinor,
                    layer.CashByUse, [run], layer.OrdinaryRefundCarry);
                buckets.Add(new(profile, [balance]));
                continue;
            }
            // Input is ordered by layer ID. Unique savings imply unique balance keys,
            // so sorting on savings alone reproduces both GroupBy and its tie breaker.
            if (!reference && TryPackDistinctSavings(layers, out var direct))
            {
                buckets.Add(new(profile, direct));
                continue;
            }
            var cells = layers.GroupBy(layer => (layer.WalletMinor, layer.LockedMinor, layer.HardwareSavingsMinor,
                layer.HardwareSavingsPendingMinor, layer.HardwareSavingsDeferredRefundMinor, layer.HardwareSavingRoomMinor,
                layer.CashByUse, layer.OrdinaryRefundCarry))
                .OrderBy(cell => cell.Key.HardwareSavingsMinor).ThenBy(cell => cell.First().Id, Ordinal)
                .Select(cell => new DmSavingsCell(cell.Key.WalletMinor, cell.Key.LockedMinor, cell.Key.HardwareSavingsMinor,
                    cell.Key.HardwareSavingsPendingMinor, cell.Key.HardwareSavingsDeferredRefundMinor, cell.Key.HardwareSavingRoomMinor,
                    cell.Key.CashByUse, PackSavingsRuns(profile, cell, reference), cell.Key.OrdinaryRefundCarry))
                .ToList();
            buckets.Add(new(profile, cells));
        }
        return buckets;
    }

#if DEBUG
    internal static void CheckSavingsPacking()
    {
        int cases = 0;
        long baseline = 0, optimized = 0;
        for (int spans = 0; spans <= 2; spans++)
        for (int size = 1; size <= 64; size++)
        for (int mode = 0; mode < 5; mode++)
        {
            var layers = new List<DmCohortLayer>();
            for (int i = 0; i < size; i++)
            {
                long savings = mode switch { 0 => i, 1 => size - i, 2 => i / 2, 3 => i % 3, _ => (i * 37) % size };
                var layer = new DmCohortLayer { Id = $"test-{i:D3}", Count = 2, WalletMinor = 100,
                    LockedMinor = 1, HardwareSavingsMinor = savings, HardwareSavingsPendingMinor = mode == 3 ? i : 0 };
                if (spans == 1) layer.HouseholdSpans.Add(new("test", 2L * i, 2));
                if (spans == 2) { layer.HouseholdSpans.Add(new("a", i, 1)); layer.HouseholdSpans.Add(new("b", i, 1)); }
                layers.Add(layer);
            }
            var input = new[] { (new DmSavingsProfile(), layers) };
            long start = GC.GetAllocatedBytesForCurrentThread();
            var expected = BuildSavingsBuckets(input, 1, reference: true);
            long middle = GC.GetAllocatedBytesForCurrentThread();
            var actual = BuildSavingsBuckets(input, 1);
            baseline += middle - start;
            optimized += GC.GetAllocatedBytesForCurrentThread() - middle;
            if (!JsonSerializer.SerializeToUtf8Bytes(expected).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(actual)))
                throw new InvalidOperationException($"Savings packing mismatch {size}/{mode}");
            if (SavingsLedger(layers) != SavingsLedger(actual)) throw new InvalidOperationException("Savings ledger mismatch");
            ValidateSavingsSlots(new() { Groups = [new() { SavingsBuckets = actual }] });
            cases++;
        }
        CheckSlotValidation();
        CheckSpanMerge();
        CheckValidationReuse();
        Godot.GD.Print($"SAVINGS PACK PASS cases={cases} referenceBytes={baseline} optimizedBytes={optimized}");
    }

    private static void CheckSpanMerge()
    {
        var layers = new List<DmCohortLayer>();
        for (int i = 4095; i >= 0; i--)
        {
            var layer = new DmCohortLayer { Id = $"layer{i}", Count = 2 };
            layer.HouseholdSpans.Add(new("a", i, 1));
            layer.HouseholdSpans.Add(new("b", 2L * i, 1));
            layers.Add(layer);
        }
        var profile = new DmSavingsProfile();
        long start = GC.GetAllocatedBytesForCurrentThread();
        var expected = PackSavingsRuns(profile, layers, true);
        long middle = GC.GetAllocatedBytesForCurrentThread();
        var actual = PackSavingsRuns(profile, layers, false);
        long end = GC.GetAllocatedBytesForCurrentThread();
        if (actual.Count != 1 || actual[0].Count != 8192 || actual[0].Households.Count != 4097 ||
            !expected[0].Households.SequenceEqual(actual[0].Households)) throw new InvalidOperationException("Span merge mismatch");
        Godot.GD.Print($"SPAN MERGE PASS inputs=8192 outputs=4097 referenceBytes={middle-start} optimizedBytes={end-middle}");
    }

    private static void CheckValidationReuse()
    {
        var sample = new DmSavingsRun("test", "", "", new());
        if (sample.Count != 0) throw new InvalidOperationException("Empty run count");
        sample.Households.Add(new("a", 0, 3));
        if (sample.Count != 3) throw new InvalidOperationException("Single run count");
        sample.Households.Add(new("b", 0, long.MaxValue - 3));
        if (sample.Count != long.MaxValue) throw new InvalidOperationException("Multi run count");
        sample.Households.Add(new("c", 0, 1));
        try { _ = sample.Count; throw new InvalidOperationException("Run overflow accepted"); }
        catch (OverflowException) { }
        Godot.GD.Print("RUN COUNT PASS empty=1 single=1 multi=1 overflow=1");
        var group = new DmCohortGroup { Id = "g", EconomyId = "e", ClassId = "c", SavingsBuckets = new() };
        for (int b = 0; b < 16; b++)
        {
            var bucket = new DmSavingsBucket(new() { Attention = b }, new());
            group.SavingsBuckets.Add(bucket);
            for (int i = 0; i < 512; i++)
            {
                int id = b * 512 + i;
                bucket.Cells.Add(new(i + 10, i, id, i % 3, i % 7, i % 11, null,
                    [new($"run{id}", "parent", "root", [new("source", id, 1)])]));
            }
        }
        var state = new DmCohortState { Groups = [group] };
        group.SavingsBuckets[0].Profile.Devices.Add("device", new("device", "platform"));
        Validate(state, 1);
        var lastDevices = group.SavingsBuckets[^1].Profile.Devices;
        lastDevices.Add("bad", new("bad", "platform", SystemMajor: -1));
        try { Validate(state, 1); throw new InvalidOperationException("Invalid device accepted"); }
        catch (JsonException ex) when (ex.Message == "Invalid cohort layer") { }
        lastDevices["bad"] = new("bad", "platform") { OpeningSourceId = "bad", OpeningPurchaseMonth = 0 };
        try { Validate(state, 1); throw new InvalidOperationException("Unknown opening source accepted"); }
        catch (JsonException ex) when (ex.Message == "Invalid opening device provenance") { }
        lastDevices.Clear();
        var summaries = group.SavingsBuckets[^1].Profile.MemorySummaries;
        summaries.Add(new("category", "series", 2, .5));
        try { Validate(state, 1); throw new InvalidOperationException("Future memory accepted"); }
        catch (JsonException ex) when (ex.Message == "Invalid cohort layer") { }
        summaries[0] = new("category", "series", 1, 1.5);
        try { Validate(state, 1); throw new InvalidOperationException("Invalid recall accepted"); }
        catch (JsonException ex) when (ex.Message == "Invalid cohort layer") { }
        summaries[0] = new("category", "series", 1, .5);
        Validate(state, 1);
        Godot.GD.Print("PROFILE MEMORY PASS future=1 invalidRecall=1 valid=1");
        var historyBucket = group.SavingsBuckets[^1];
        var firstRun = historyBucket.Cells[0].Runs[0];
        var originalSpan = firstRun.Households[0];
        firstRun.Households[0] = new("larger", 0, 2);
        var history = historyBucket.Profile;
        void RejectHistory()
        {
            try { Validate(state, 1); throw new InvalidOperationException("Invalid shared history accepted"); }
            catch (JsonException ex) when (ex.Message == "Invalid cohort layer") { }
        }
        history.History.Add("a", 2);
        RejectHistory();
        history.History["a"] = 1;
        history.HistoryClusters.Add(new("cluster", [new("bucket", 2, ["b"])]));
        RejectHistory();
        history.HistoryClusters[0].Buckets[0] = new("bucket", 1, ["a"]);
        RejectHistory();
        history.HistoryClusters[0].Buckets[0] = new("bucket", 1, ["b"]);
        firstRun.Households[0] = originalSpan;
        Validate(state, 1);
        Godot.GD.Print("HISTORY PASS smallerRun=2 duplicate=1 valid=1");
        Godot.GD.Print("DEVICE CHECK PASS invalidMajor=1 unknownSource=1");
        var expected = new DmCohortLayer[8192];
        int filled = 0;
        long start = GC.GetAllocatedBytesForCurrentThread();
        foreach (var row in PackedRuns(group))
            expected[filled++] = UnpackSavingsRun(row.Profile, row.Cell, row.Run, true);
        long middle = GC.GetAllocatedBytesForCurrentThread();
        int count = 0;
        foreach (var layer in ValidationLayers(group))
        {
            var old = expected[count++];
            if (old.Id != layer.Id || old.Count != layer.Count || old.Attention != layer.Attention ||
                old.HouseholdSpans != layer.HouseholdSpans || old.WalletMinor != layer.WalletMinor || old.LockedMinor != layer.LockedMinor ||
                old.HardwareSavingsMinor != layer.HardwareSavingsMinor || old.HardwareSavingsPendingMinor != layer.HardwareSavingsPendingMinor ||
                old.HardwareSavingsDeferredRefundMinor != layer.HardwareSavingsDeferredRefundMinor || old.HardwareSavingRoomMinor != layer.HardwareSavingRoomMinor)
                throw new InvalidOperationException("Validation row mismatch");
        }
        long end = GC.GetAllocatedBytesForCurrentThread();
        if (count != expected.Length) throw new InvalidOperationException("Missing validation rows");
        var cells = group.SavingsBuckets[^1].Cells;
        cells[^1] = cells[^1] with { WalletMinor = -1 };
        try { Validate(state, 1); throw new InvalidOperationException("Corrupt wallet accepted"); }
        catch (JsonException) { }
        Godot.GD.Print($"VALIDATION ROW PASS rows={count} referenceBytes={middle-start} optimizedBytes={end-middle} rejected=1");
    }

    private static void CheckSlotValidation()
    {
        var state = new DmCohortState();
        var rows = new List<DmCohortLayer>();
        for (int i = 4095; i >= 0; i--)
        {
            var row = new DmCohortLayer { Id = $"slot-{i}", Count = 2, WalletMinor = 5 };
            row.HouseholdSpans.Add(new("source", 2L * i, 2));
            rows.Add(row);
        }
        state.Groups.Add(new() { Layers = rows });
        var probe = new DmCohortLayer { Id = "other", Count = 2 };
        probe.HouseholdSpans.Add(new("another", 0, 2));
        state.Groups.Add(new() { Layers = [probe] });
        ValidateSavingsSlotsReference(state); ValidateSavingsSlots(state);
        long start = GC.GetAllocatedBytesForCurrentThread();
        ValidateSavingsSlotsReference(state);
        long mid = GC.GetAllocatedBytesForCurrentThread();
        ValidateSavingsSlots(state);
        long end = GC.GetAllocatedBytesForCurrentThread();
        void Reject(string message)
        {
            try { ValidateSavingsSlots(state); }
            catch (JsonException ex) when (ex.Message == message) { return; }
            throw new InvalidOperationException("Invalid slot accepted: " + message);
        }
        probe.Id = rows[0].Id;
        Reject("Duplicate cohort working layer ID");
        probe.Id = "other";
        probe.HouseholdSpans[0] = new("source", 1, 2);
        Reject("Overlapping cohort household slots");
        Godot.GD.Print($"SAVINGS SLOTS PASS count=4097 rejected=2 referenceBytes={mid-start} optimizedBytes={end-mid}");
    }
#endif

    private static bool TryPackDistinctSavings(List<DmCohortLayer> layers, out List<DmSavingsCell> cells)
    {
        cells = null;
        bool ordered = true;
        for (int i = 1; i < layers.Count; i++)
        {
            long previous = layers[i-1].HardwareSavingsMinor, current = layers[i].HardwareSavingsMinor;
            if (previous == current) return false;
            if (previous > current) ordered = false;
        }
        DmCohortLayer[] sorted = null;
        if (!ordered)
        {
            sorted = layers.ToArray();
            Array.Sort(sorted, static (a, b) => a.HardwareSavingsMinor.CompareTo(b.HardwareSavingsMinor));
            for (int i = 1; i < sorted.Length; i++)
                if (sorted[i-1].HardwareSavingsMinor == sorted[i].HardwareSavingsMinor) return false;
        }
        cells = new(layers.Count);
        for (int i = 0; i < layers.Count; i++)
        {
            var row = sorted == null ? layers[i] : sorted[i];
            var run = PackHouseholdRun(row, false);
            cells.Add(new(row.WalletMinor, row.LockedMinor, row.HardwareSavingsMinor, row.HardwareSavingsPendingMinor,
                row.HardwareSavingsDeferredRefundMinor, row.HardwareSavingRoomMinor, row.CashByUse, [run], row.OrdinaryRefundCarry));
        }
        return true;
    }

    private static DmSavingsRun PackHouseholdRun(DmCohortLayer layer, bool reference)
    {
        List<DmCountryHouseholdSpan> spans = reference ? DmCountryUnits.Households(layer).ToList()
            : layer.HouseholdSpans is { Count: > 0 } source ? new(source) : [new(layer.Id, 0, layer.Count)];
        return new(layer.Id, layer.ParentId, layer.RootId, spans);
    }

    private static List<DmSavingsRun> PackSavingsRuns(DmSavingsProfile profile, IEnumerable<DmCohortLayer> layers, bool reference)
    {
        var runs = layers.Select(layer => PackHouseholdRun(layer, reference)).ToList();
        // Unverified ownership counters may represent different fractions in different layers.
        if (runs.Count == 1 || profile.History.Count != 0 || profile.HistoryClusters.Count != 0) return runs;
        List<DmCountryHouseholdSpan> spans;
        if (reference)
        {
            spans = new List<DmCountryHouseholdSpan>();
            foreach (var span in runs.SelectMany(run => run.Households).OrderBy(span => span.SourceId, Ordinal).ThenBy(span => span.Start))
            {
                if (spans.Count > 0 && spans[^1].SourceId == span.SourceId && spans[^1].End == span.Start)
                    spans[^1] = spans[^1] with { Count = checked(spans[^1].Count + span.Count) };
                else spans.Add(span);
            }
        }
        else
        {
            spans = new(runs.Sum(run => run.Households.Count));
            foreach (var run in runs) spans.AddRange(run.Households);
            spans.Sort(static (a, b) => {
                int source = string.CompareOrdinal(a.SourceId, b.SourceId);
                return source != 0 ? source : a.Start.CompareTo(b.Start);
            });
            int written = 0;
            for (int i = 0; i < spans.Count;)
            {
                var first = spans[i++];
                long end = first.End;
                while (i < spans.Count && spans[i].SourceId == first.SourceId && spans[i].Start == end)
                    end = spans[i++].End;
                spans[written++] = end == first.End ? first : first with { Count = checked(end - first.Start) };
            }
            spans.RemoveRange(written, spans.Count - written);
            if (written < spans.Capacity / 2) spans.Capacity = written;
        }
        string id = StableId(Key("dm.cohort.savings.merge.v1", runs[0].LayerId));
        string root = HasId(runs[0].RootId) && runs.All(run => run.RootId == runs[0].RootId) ? runs[0].RootId : id;
        return [new(id, "", root, spans)];
    }

    private ref struct LedgerBuffer
    {
        private readonly Span<long> rows, sums;
        private int used;
        private SavingsLedgerTotals check;
        public LedgerBuffer(Span<long> data, Span<long> output)
        {
            rows = data; sums = output; sums.Clear(); used = 0; check = default;
        }
        private void Flush()
        {
            if (used == 0) return;
            if (DmExposureDecision.Ledger(ref rows[0], used, ref sums[0]) != 1) throw new OverflowException("Savings ledger overflow");
            used = 0;
        }
        public void Add(long count, long wallet, long locked, long savings, long pending, long deferred,
            DmUnitCashWallet? cash, DmUnitCashWallet? refund)
        {
            if (DmExposureDecision.Ledger == null || DmExposureDecision.VerifySlices)
                check.Add(count, wallet, locked, savings, pending, deferred, cash, refund);
            if (DmExposureDecision.Ledger == null) return;
            var r = rows.Slice(14 * used++, 14);
            r[0]=count; r[1]=wallet; r[2]=locked; r[3]=savings; r[4]=pending; r[5]=deferred;
            var c = cash.GetValueOrDefault(); var f = refund.GetValueOrDefault();
            r[6]=c.Games; r[7]=c.Hardware; r[8]=c.Software; r[9]=c.Services;
            r[10]=f.Games; r[11]=f.Hardware; r[12]=f.Software; r[13]=f.Services;
            if (used == 64) Flush();
        }
        public SavingsLedgerTotals Finish()
        {
            if (DmExposureDecision.Ledger == null) return check;
            Flush();
            var s = System.Runtime.InteropServices.MemoryMarshal.Cast<long, Int128>(sums[1..]);
            var result = new SavingsLedgerTotals(sums[0], s[0],s[1],s[2],s[3],s[4],s[5],s[6],s[7],s[8],s[9],s[10],s[11],s[12]);
            if (DmExposureDecision.VerifySlices && result != check) throw new InvalidOperationException("Native ledger mismatch");
            return result;
        }
    }

    private static SavingsLedgerTotals SavingsLedger(IEnumerable<DmCohortLayer> layers)
    {
        var total = new LedgerBuffer(stackalloc long[64 * 14], stackalloc long[27]);
        foreach (var layer in layers)
            total.Add(layer.Count, layer.WalletMinor, layer.LockedMinor, layer.HardwareSavingsMinor,
                layer.HardwareSavingsPendingMinor, layer.HardwareSavingsDeferredRefundMinor, layer.CashByUse, layer.OrdinaryRefundCarry);
        return total.Finish();
    }

    private static SavingsLedgerTotals SavingsLedger(IEnumerable<DmSavingsBucket> buckets)
    {
        var total = new LedgerBuffer(stackalloc long[64 * 14], stackalloc long[27]);
        foreach (var cell in buckets.SelectMany(bucket => bucket.Cells))
            total.Add(cell.Runs.Sum(run => run.Count), cell.WalletMinor, cell.LockedMinor, cell.SavingsMinor,
                cell.PendingMinor, cell.DeferredRefundMinor, cell.CashByUse, cell.OrdinaryRefundCarry);
        return total.Finish();
    }

    private record struct SavingsLedgerTotals(long Count, Int128 Wallet, Int128 Locked, Int128 Savings, Int128 Pending,
        Int128 Deferred, Int128 Games, Int128 Hardware, Int128 Software, Int128 Services,
        Int128 RefundGames, Int128 RefundHardware, Int128 RefundSoftware, Int128 RefundServices)
    {
        public void Add(long count, long wallet, long locked, long savings, long pending, long deferred,
            DmUnitCashWallet? cash, DmUnitCashWallet? refundCarry)
        {
            checked
            {
                Count += count;
                Wallet += (Int128)wallet * count;
                Locked += (Int128)locked * count;
                Savings += (Int128)savings * count;
                Pending += (Int128)pending * count;
                Deferred += (Int128)deferred * count;
                if (refundCarry is { } refund)
                {
                    RefundGames += (Int128)refund.Games * count;
                    RefundHardware += (Int128)refund.Hardware * count;
                    RefundSoftware += (Int128)refund.Software * count;
                    RefundServices += (Int128)refund.Services * count;
                }
                if (cash is not { } use) return;
                Games += (Int128)use.Games * count;
                Hardware += (Int128)use.Hardware * count;
                Software += (Int128)use.Software * count;
                Services += (Int128)use.Services * count;
            }
        }
    }

    private static Dictionary<string, T> OrderedSavingsMap<T>(Dictionary<string, T> source, Func<T, T> copy) =>
        source is { Count: 0 } ? new(Ordinal) :
            source.OrderBy(row => row.Key, Ordinal).ToDictionary(row => row.Key, row => copy(row.Value), Ordinal);

    private static DmCohortEntitlement CopySavingsRight(DmCohortEntitlement right) =>
        right with { RenewalTerms = OrderedSavingsMap(right.RenewalTerms, value => value) };

    private static List<DmCohortHistoryCluster> CopySavingsHistory(List<DmCohortHistoryCluster> source) =>
        source.Select(cluster => cluster with
        {
            Buckets = cluster.Buckets.Select(bucket => bucket with { SkuIds = new(bucket.SkuIds) }).ToList()
        }).ToList();

    private static DmSavingsProfile CopySavingsProfile(DmCohortLayer layer) => new()
    {
        TimeMinutes = layer.TimeMinutes, Attention = layer.Attention,
        SavingIntentMonth = layer.HardwareSavingIntentMonth, SavingTargetId = layer.HardwareSavingTargetId,
        DevicesComplete = layer.DevicesComplete, RightsComplete = layer.RightsComplete,
        Devices = OrderedSavingsMap(layer.Devices, device => device), Entitlements = OrderedSavingsMap(layer.Entitlements, CopySavingsRight),
        UnverifiedLicenseIds = layer.UnverifiedLicenseIds.OrderBy(id => id, Ordinal).ToList(),
        Categories = OrderedSavingsMap(layer.Categories, value => value with { }),
        Products = OrderedSavingsMap(layer.Products, value => value with { }),
        MemorySummaries = new(layer.MemorySummaries), History = OrderedSavingsMap(layer.History, value => value),
        HistoryClusters = CopySavingsHistory(layer.HistoryClusters)
    };

    // Validation only. Borrow the archived collections without exposing them to mutable callers.
    private static IEnumerable<DmCohortLayer> ValidationLayers(DmCohortGroup group)
    {
        if (group.SavingsBuckets == null)
        {
            foreach (var original in group.Layers) yield return original;
            yield break;
        }
        // The validator consumes each row synchronously. Never retain this view across MoveNext.
        foreach (var bucket in group.SavingsBuckets)
        {
            DmCohortLayer view = null;
            foreach (var cell in bucket.Cells)
            foreach (var run in cell.Runs)
            {
                if (view == null) view = UnpackSavingsRun(bucket.Profile, cell, run, borrow: true);
                else
                {
                    view.Id = run.LayerId; view.ParentId = run.ParentId; view.RootId = run.RootId;
                    view.Count = run.Count; view.HouseholdSpans = run.Households;
                    view.WalletMinor = cell.WalletMinor; view.LockedMinor = cell.LockedMinor;
                    view.HardwareSavingsMinor = cell.SavingsMinor; view.HardwareSavingsPendingMinor = cell.PendingMinor;
                    view.HardwareSavingsDeferredRefundMinor = cell.DeferredRefundMinor;
                    view.HardwareSavingRoomMinor = cell.SavingRoomMinor;
                    view.CashByUse = cell.CashByUse; view.OrdinaryRefundCarry = cell.OrdinaryRefundCarry;
                }
                yield return view;
            }
        }
    }

    private static DmCohortLayer UnpackSavingsRun(DmSavingsProfile profile, DmSavingsCell cell, DmSavingsRun run, bool borrow = false)
    {
        var layer = new DmCohortLayer
        {
            Id = run.LayerId, RootId = run.RootId, ParentId = run.ParentId, Count = run.Count, HouseholdSpans = borrow ? run.Households : new(run.Households),
            WalletMinor = cell.WalletMinor, LockedMinor = cell.LockedMinor, HardwareSavingsMinor = cell.SavingsMinor,
            HardwareSavingsPendingMinor = cell.PendingMinor, HardwareSavingRoomMinor = cell.SavingRoomMinor, CashByUse = cell.CashByUse,
            HardwareSavingsDeferredRefundMinor = cell.DeferredRefundMinor,
            OrdinaryRefundCarry = cell.OrdinaryRefundCarry,
            TimeMinutes = profile.TimeMinutes, Attention = profile.Attention,
            HardwareSavingIntentMonth = profile.SavingIntentMonth, HardwareSavingTargetId = profile.SavingTargetId,
            DevicesComplete = profile.DevicesComplete, RightsComplete = profile.RightsComplete,
        };
        // Keep empty collections lazy. Each mutable layer still owns its nonempty copies.
        if (profile.Devices.Count != 0) layer.Devices = borrow ? profile.Devices : new(profile.Devices, Ordinal);
        if (profile.Entitlements.Count != 0) layer.Entitlements = borrow ? profile.Entitlements : OrderedSavingsMap(profile.Entitlements, CopySavingsRight);
        if (profile.UnverifiedLicenseIds.Count != 0) layer.UnverifiedLicenseIds = new(profile.UnverifiedLicenseIds, Ordinal);
        if (profile.Categories.Count != 0) layer.Categories = borrow ? profile.Categories : OrderedSavingsMap(profile.Categories, value => value with { });
        if (profile.Products.Count != 0) layer.Products = borrow ? profile.Products : OrderedSavingsMap(profile.Products, value => value with { });
        if (profile.MemorySummaries.Count != 0) layer.MemorySummaries = borrow ? profile.MemorySummaries : new(profile.MemorySummaries);
        if (profile.History.Count != 0) layer.History = borrow ? profile.History : new(profile.History, Ordinal);
        if (profile.HistoryClusters.Count != 0) layer.HistoryClusters = borrow ? profile.HistoryClusters : CopySavingsHistory(profile.HistoryClusters);
        return layer;
    }

    private static bool ValidSavingsSpan(DmCountryHouseholdSpan span) => span != null && HasId(span.SourceId) &&
        span.Start >= 0 && span.Count > 0 && span.Start <= long.MaxValue - span.Count;

    private static bool ValidCashByUse(DmUnitCashWallet? cash, long unlocked) => cash is not { } use ||
        use.Games >= 0 && use.Hardware >= 0 && use.Software >= 0 && use.Services >= 0 &&
        (Int128)use.Games + use.Hardware + use.Software + use.Services == unlocked;

    private static bool ValidOrdinaryRefundCarry(DmUnitCashWallet? carry) => carry is not { } refund ||
        refund.Games >= 0 && refund.Hardware >= 0 && refund.Software >= 0 && refund.Services >= 0 &&
        (Int128)refund.Games + refund.Hardware + refund.Software + refund.Services <= long.MaxValue;

    public static void ValidateSavings(DmCohortGroup group)
    {
        if (group.Layers == null || (group.SavingsBuckets == null ? group.Layers.Count == 0 : group.Layers.Count != 0))
            throw new JsonException("Invalid cohort savings ownership");
        if (group.SavingsBuckets == null)
        {
            if (group.Layers.Any(layer => layer == null || layer.Count <= 0 || !DmCountryUnits.ValidHouseholds(layer) ||
                layer.LockedMinor < 0 || layer.WalletMinor < layer.LockedMinor || layer.HardwareSavingsMinor < 0 ||
                layer.HardwareSavingRoomMinor < 0 || layer.HardwareSavingsPendingMinor < 0 || layer.HardwareSavingsDeferredRefundMinor < 0 ||
                !ValidCashByUse(layer.CashByUse, layer.AvailableMinor) || !ValidOrdinaryRefundCarry(layer.OrdinaryRefundCarry)))
                throw new JsonException("Invalid cohort household slot or pending savings");
            return;
        }
        if (group.SavingsBuckets.Count == 0) throw new JsonException("Empty cohort savings archive");
        foreach (var bucket in group.SavingsBuckets)
        {
            if (bucket?.Profile is not { } profile || bucket.Cells is not { Count: > 0 } || profile.Devices == null ||
                profile.Entitlements == null || profile.Entitlements.Values.Any(right => right?.RenewalTerms == null) ||
                profile.UnverifiedLicenseIds == null || profile.UnverifiedLicenseIds.Count != profile.UnverifiedLicenseIds.Distinct(Ordinal).Count() ||
                profile.Categories == null || profile.Products == null || profile.MemorySummaries == null || profile.History == null ||
                profile.HistoryClusters == null || profile.HistoryClusters.Any(cluster => cluster?.Buckets == null ||
                    cluster.Buckets.Any(historyBucket => historyBucket?.SkuIds == null)))
                throw new JsonException("Invalid cohort savings profile");
            foreach (var cell in bucket.Cells)
            {
                if (cell == null || cell.WalletMinor < cell.LockedMinor || cell.LockedMinor < 0 || cell.SavingsMinor < 0 ||
                    cell.PendingMinor < 0 || cell.DeferredRefundMinor < 0 || cell.SavingRoomMinor < 0 ||
                    !ValidCashByUse(cell.CashByUse, cell.WalletMinor - cell.LockedMinor) || !ValidOrdinaryRefundCarry(cell.OrdinaryRefundCarry) ||
                    cell.Runs is not { Count: > 0 } ||
                    cell.Runs.Any(run => run == null || !HasId(run.LayerId) || run.Households is not { Count: > 0 } || run.Households.Any(span => !ValidSavingsSpan(span))))
                    throw new JsonException("Invalid cohort savings balance cell");
            }
        }
    }

    public static void ValidateSavingsSlots(DmCohortState state)
    {
        var slots = new List<DmCountryHouseholdSpan>();
        var layerIds = new HashSet<string>(Ordinal);
        void Add(string id, IReadOnlyList<DmCountryHouseholdSpan> spans)
        {
            if (!HasId(id) || !layerIds.Add(id)) throw new JsonException("Duplicate cohort working layer ID");
            slots.AddRange(spans);
        }
        foreach (var group in state.Groups)
        {
            ValidateSavings(group);
            if (group.SavingsBuckets == null)
            {
                foreach (var layer in group.Layers) Add(layer.Id, DmCountryUnits.Households(layer));
                continue;
            }
            foreach (var bucket in group.SavingsBuckets)
            foreach (var cell in bucket.Cells)
                foreach (var run in cell.Runs) Add(run.LayerId, run.Households);
        }
        CheckSavingsOverlap(slots);
    }

    private static void CheckSavingsOverlap(List<DmCountryHouseholdSpan> slots)
    {
        // Sort only the temporary references. Equal starts in one source always overlap.
        slots.Sort(static (a, b) => {
            int source = string.CompareOrdinal(a.SourceId, b.SourceId);
            return source != 0 ? source : a.Start.CompareTo(b.Start);
        });
        for (int i = 1; i < slots.Count; i++)
            if (slots[i-1].SourceId == slots[i].SourceId && slots[i-1].End > slots[i].Start)
                throw new JsonException("Overlapping cohort household slots");
    }
#if DEBUG
    private static void ValidateSavingsSlotsReference(DmCohortState state)
    {
        var slots = new List<DmCountryHouseholdSpan>();
        var layerIds = new HashSet<string>(Ordinal);
        foreach (var group in state.Groups)
        {
            ValidateSavings(group);
            IEnumerable<(string Id, IReadOnlyList<DmCountryHouseholdSpan> Households)> runs = group.SavingsBuckets == null
                ? group.Layers.Select(layer => (layer.Id, DmCountryUnits.Households(layer)))
                : PackedRuns(group).Select(row => (row.Run.LayerId, (IReadOnlyList<DmCountryHouseholdSpan>)row.Run.Households));
            foreach (var (id, households) in runs)
            {
                if (!HasId(id) || !layerIds.Add(id)) throw new JsonException("Duplicate cohort working layer ID");
                slots.AddRange(households);
            }
        }
        DmCountryHouseholdSpan previous = null;
        foreach (var slot in slots.OrderBy(slot => slot.SourceId, Ordinal).ThenBy(slot => slot.Start))
        {
            if (previous?.SourceId == slot.SourceId && previous.End > slot.Start)
                throw new JsonException("Overlapping cohort household slots");
            previous = slot;
        }
    }
#endif
}
