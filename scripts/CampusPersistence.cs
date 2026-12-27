using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

// The simulation owns each installation and its accounts. The scene owns its footprint,
// addressed by floor ID and installation ordinal (the same order used by furniture references).
internal static class CampusPersistence
{
    private const string SummaryKey = "campus_spatial_summary_sim";
    private const string LayoutKey = "campus_3d_scene_layout_cosmetic";
    internal const string ReplayLayoutPath = "/industryCampaign/" + LayoutKey;
    internal const string ReplayFloorPath = "/industryCampaign/" + SummaryKey + "/Floors/[]";
    internal const string ReplayRoomPath = ReplayFloorPath + "/Rooms/[]/Room";

    private sealed record RoomSummary(CampusUse Use, int Units, bool Door, [property: JsonPropertyName("area")] int Area)
    {
        [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string RequiredTech {get;init;}
        internal static RoomSummary From(CampusRoom room) => new(room.Use, room.Units, room.Door, room.Area){RequiredTech=CampusFacilityAccess.RequiredTechnology(room.FacilityId)};
    }

    private sealed record Footprint(int X, int Z, int Width, int Depth, CampusPoint[] Outline = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string FacilityId = null)
    {
        internal static Footprint From(CampusRoom room) => new(room.X, room.Z, room.Width, room.Depth, room.Outline, room.FacilityId);

        internal CampusRoom Restore(RoomSummary summary)
        {
            var room = new CampusRoom(summary.Use, X, Z, Width, Depth, summary.Units, summary.Door, Outline) { FacilityId = FacilityId };
            if (FacilityId != null && CampusFacilityCatalog.Find(FacilityId)?.Use != summary.Use)
                throw new JsonException("Unknown or incompatible campus facility");
            if(summary.RequiredTech!=null && summary.RequiredTech!=CampusFacilityAccess.RequiredTechnology(FacilityId))throw new JsonException("Campus facility access disagrees with summary");
            if (room.Area != summary.Area) throw new JsonException("Campus room area disagrees with its footprint");
            return room;
        }
    }

    private sealed record SceneLayout(int Version, Dictionary<int, Footprint[]> Rooms, Dictionary<int, CampusInterior> Interiors,
        Dictionary<int,int> Parcels=null, Dictionary<int,CampusCorridor[]> Corridors=null);
    private static readonly JsonSerializerOptions RequiredFields = new() { RespectRequiredConstructorParameters = true };
    private static readonly JsonSerializerOptions SummaryFields = new(RequiredFields) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    private static readonly JsonSerializerOptions CampaignJson = CampaignOptions(true);
    private static readonly JsonSerializerOptions ReplayJson = CampaignOptions(false);
    private static volatile JsonSerializerOptions _warmedCampaignJson, _warmedCampaignReadJson;

    private sealed class CampaignStrings : System.Text.Json.Serialization.JsonConverter<string>
    {
        // Bounded direct map. Compare the complete decoded text before reusing a reference.
        private readonly string[] slots = new string[16384];
        private string Decode(ref Utf8JsonReader reader)
        {
            if (reader.HasValueSequence || reader.ValueSpan.Length is 0 or > 96) return reader.GetString();
            var bytes = reader.ValueSpan;
            int slot = ((bytes.Length * 397) ^ (bytes[0] * 131) ^ (bytes[^1] * 31) ^ (bytes[bytes.Length / 2] * 17)) & 16383;
            var prior = System.Threading.Volatile.Read(ref slots[slot]);
            if (prior != null && reader.ValueTextEquals(prior.AsSpan())) return prior;
            var value = reader.GetString();
            System.Threading.Volatile.Write(ref slots[slot], value);
            return value;
        }
        public override string Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String ? Decode(ref reader) : throw new JsonException();
        public override string ReadAsPropertyName(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => Decode(ref reader);
        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
        public override void WriteAsPropertyName(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WritePropertyName(value);
    }
    private static int _campaignWarmupStarted;

    private sealed class VectorReader : System.Text.Json.Serialization.JsonConverter<DmFirmPrefixVector>
    {
        public override DmFirmPrefixVector Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => ReadVector(ref reader);
        internal static DmFirmPrefixVector ReadVector(ref Utf8JsonReader reader)
        {
            if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException();
            long revenue = 0, profit = 0, cash = 0;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName) {
                if (reader.ValueTextEquals("Revenue"u8)) { reader.Read(); revenue = reader.GetInt64(); }
                else if (reader.ValueTextEquals("Profit"u8)) { reader.Read(); profit = reader.GetInt64(); }
                else if (reader.ValueTextEquals("Cash"u8)) { reader.Read(); cash = reader.GetInt64(); }
                else reader.Skip();
            }
            if (reader.TokenType != JsonTokenType.EndObject) throw new JsonException();
            return new(revenue, profit, cash);
        }
        public override void Write(Utf8JsonWriter writer, DmFirmPrefixVector value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("Revenue", value.Revenue);
            writer.WriteNumber("Profit", value.Profit);
            writer.WriteNumber("Cash", value.Cash);
            writer.WriteEndObject();
        }
    }
    private sealed class CurveReader : System.Text.Json.Serialization.JsonConverter<DmFirmPrefixCurve>
    {
        private readonly record struct Fields(string Version, int Origin, DmFirmPrefixVector MonthlyRate);
        private readonly DmFirmPrefixCurve[] slots = new DmFirmPrefixCurve[4096];
        public override DmFirmPrefixCurve Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException();
            string version = null; int origin = 0; DmFirmPrefixVector rate = default;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName) {
                if (reader.ValueTextEquals("Version"u8)) { reader.Read(); version = reader.GetString(); }
                else if (reader.ValueTextEquals("Origin"u8)) { reader.Read(); origin = reader.GetInt32(); }
                else if (reader.ValueTextEquals("MonthlyRate"u8)) {
                    if (!reader.Read()) throw new JsonException();
                    rate = VectorReader.ReadVector(ref reader);
                } else reader.Skip();
            }
            if (reader.TokenType != JsonTokenType.EndObject) throw new JsonException();
            var fields = new Fields(version, origin, rate);
            if (fields.Version is not { Length: <= 128 }) return new(fields.Version, fields.Origin, fields.MonthlyRate);
            ref var slot = ref slots[fields.GetHashCode() & (slots.Length - 1)];
            var hit = System.Threading.Volatile.Read(ref slot);
            if (hit != null && hit.Version == fields.Version && hit.Origin == fields.Origin && hit.MonthlyRate == fields.MonthlyRate) return hit;
            var curve = new DmFirmPrefixCurve(fields.Version, fields.Origin, fields.MonthlyRate);
            System.Threading.Volatile.Write(ref slot, curve);
            return curve;
        }
        public override void Write(Utf8JsonWriter writer, DmFirmPrefixCurve value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, new Fields(value.Version, value.Origin, value.MonthlyRate), options);
    }
#if DEBUG
    internal static JsonSerializerOptions ReceiptReadOptions => CampaignReadOptions.Value;
#endif
    private static readonly Lazy<JsonSerializerOptions> CampaignReadOptions = new(() =>
    {
        var options = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        options.Converters.Add(new CampaignStrings());
        options.Converters.Add(new CurveReader());
        options.Converters.Add(new VectorReader());
#if DEBUG
        DmFirmPrefixState.AddPackedReceiptTest(options);
#endif
        options.MakeReadOnly();
        return options;
    });
    internal static void WarmCampaignMetadata()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("DSH_SKIP_SAVE_METADATA_WARMUP") == "1") return;
#endif
        if (System.Threading.Interlocked.Exchange(ref _campaignWarmupStarted, 1) != 0) return;
        bool warmReadMetadata = true;
#if DEBUG
        warmReadMetadata = Environment.GetEnvironmentVariable("DSH_SKIP_SAVE_READ_METADATA_WARMUP") != "1";
#endif
        // Only resolve type metadata for a private options instance. No campaign instance, getters,
        // converters' Read/Write methods or Godot services are called. If a save happens first,
        // its ordinary options are independent: it never waits for the warmup.
        try
        {
            var worker = new System.Threading.Thread(() =>
            {
                try
                {
                    var options = CampaignOptions(true);
                    options.MakeReadOnly();
                    options.GetTypeInfo(typeof(IndustryCampaignData));
                    _warmedCampaignJson = options;
                }
                catch (Exception) { /* Optional warmup: a real save still uses its normal path. */ }

                if (!warmReadMetadata) return;
                try
                {
                    // Match the default read contract, but isolate the cache from live serializers.
                    // GetTypeInfo does not instantiate the DTOs or run their deserialization callbacks.
                    var options = CampaignReadOptions.Value;
                    options.GetTypeInfo(typeof(IndustryCampaignData));
                    _warmedCampaignReadJson = options;
                }
                catch (Exception) { /* Read and validation still use the default contract. */ }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal };
            worker.Start();
        }
        catch (Exception) { /* A failed startup must not affect the career. */ }
    }

#if DEBUG
    internal static bool CampaignMetadataWarmed => _warmedCampaignJson != null;
    internal static bool CampaignReadMetadataWarmed => _warmedCampaignReadJson != null;
#endif
    private static JsonSerializerOptions CampaignOptions(bool includeLayout)
    {
        var options = new JsonSerializerOptions {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { info => ConfigureCampaign(info, includeLayout) } }
        };
#if DEBUG
        if (includeLayout) DmFirmPrefixState.AddPackedReceiptTest(options);
#endif
        return options;
    }

#if DEBUG
    internal static void CheckRiskDefaults()
    {
        var risk = new DmFirmRiskState();
        for (int i = 0; i < 4096; i++) {
            var due = new DmFirmHardDue($"due/{i}", new(i, "USD"), new(3, 1), 1, 10m, "rent");
            risk.Receipts.Add(due.Id, new(due, new(15.5m, i % 2 == 0 ? 0m : 0.01m, "bank"), i % 3 == 0 ? 0.00m : 0m, due.At));
        }
        var original = JsonSerializer.SerializeToUtf8Bytes(risk, ReplayJson);
        var compact = JsonSerializer.SerializeToUtf8Bytes(risk, CampaignJson);
        foreach (var bytes in new[] { original, compact }) {
            var copy = JsonSerializer.Deserialize<DmFirmRiskState>(bytes, CampaignReadOptions.Value);
            copy.Validate(3);
            if (!original.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(copy, ReplayJson))) throw new JsonException("Risk replay differs");
            copy.Receipts["due/1"] = copy.Receipts["due/1"] with { Unpaid = 11m };
            try { copy.Validate(3); throw new InvalidOperationException("Invalid arrears accepted"); } catch (JsonException) { }
        }
        Godot.GD.Print($"RISK DEFAULT PASS old={original.Length} compact={compact.Length}");
    }
#endif
    private static bool KeepRiskAmount(object _, object value)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits((decimal)value, bits);
        return (bits[0] | bits[1] | bits[2] | bits[3]) != 0;
    }

    private static void ConfigureCampaign(JsonTypeInfo info, bool includeLayout)
    {
        // Keep replay JSON unchanged. Missing optional fields use the record constructor defaults.
        if (includeLayout && (info.Type == typeof(DmFirmCashEvidence) || info.Type == typeof(DmFirmHardReceipt)))
            foreach (var field in info.Properties)
                if (field.Name is nameof(DmFirmCashEvidence.Restricted) or nameof(DmFirmHardReceipt.Unpaid))
                    field.ShouldSerialize = KeepRiskAmount;
        if (includeLayout && info.Type == typeof(DmSurveySample)) {
            foreach (var field in info.Properties) {
                switch (field.Name) {
                    case nameof(DmSurveySample.Weight):
                        field.ShouldSerialize = static (_, value) => (double)value != 1d; break;
                    case nameof(DmSurveySample.ClusterCorrelation):
                    case nameof(DmSurveySample.PopulationWeight):
                        field.ShouldSerialize = static (_, value) => BitConverter.DoubleToInt64Bits((double)value) != 0; break;
                    case nameof(DmSurveySample.RepresentativeFrame):
                    case nameof(DmSurveySample.MayPublish):
                        field.ShouldSerialize = static (_, value) => (bool)value; break;
                    case nameof(DmSurveySample.Category): case nameof(DmSurveySample.Platform):
                    case nameof(DmSurveySample.Audience): case nameof(DmSurveySample.AuthorizedCompany):
                    case nameof(DmSurveySample.Stratum): case nameof(DmSurveySample.GeographyVersion):
                    case nameof(DmSurveySample.AuthorizedContract): case nameof(DmSurveySample.InterviewAuthorization):
                        field.ShouldSerialize = static (_, value) => value != null; break;
                }
            }
        }
        if(info.Type==typeof(CampusTitle) && !includeLayout){
            info.Properties.Remove(info.Properties.Single(p=>p.Name==nameof(CampusTitle.Layout)));
        } else if(info.Type==typeof(CampusFloor)){
            foreach(string field in new[]{nameof(CampusFloor.Parcel),nameof(CampusFloor.Corridors)})info.Properties.Remove(info.Properties.Single(p=>p.Name==field));
        } else if (info.Type == typeof(CampusInstallation)) {
            info.Properties.Single(p => p.Name == nameof(CampusInstallation.Room)).CustomConverter = new SummaryWriter();
        } else if (info.Type == typeof(IndustryCampaignData)) {
            info.Properties.Remove(info.Properties.Single(p => p.Name == LayoutKey));
            if (!includeLayout) return;
            // Preserve the wire name, position and empty-book omission without a JsonElement copy.
            const string book = nameof(IndustryCampaignData.AiResearchPortfolioBook);
            int index = info.Properties.IndexOf(info.Properties.Single(p => p.Name == book));
            var policies = info.CreateJsonPropertyInfo(typeof(System.Collections.Immutable.ImmutableSortedDictionary<int, ResearchPortfolio.ResearchPolicy>), book);
            policies.Get = static value => ((IndustryCampaignData)value).AiResearchPolicies;
            policies.ShouldSerialize = static (value, _) => ((IndustryCampaignData)value).AiResearchPolicies.Count != 0;
            info.Properties[index] = policies;
            var property = info.CreateJsonPropertyInfo(typeof(SceneLayout), LayoutKey);
            property.Get = value => {
                var state = (IndustryCampaignData)value;
                var shapes = state.Campus.Floors.Where(f => f.Rooms.Count > 0)
                    .ToDictionary(f => f.Id, f => f.Rooms.Select(i => Footprint.From(i.Room)).ToArray());
                return new SceneLayout(1, shapes, state.CampusInteriors,
                    state.Campus.Floors.Where(f=>f.Parcel.HasValue).ToDictionary(f=>f.Id,f=>f.Parcel.Value),
                    state.Campus.Floors.Where(f=>f.Corridors.Count>0).ToDictionary(f=>f.Id,f=>f.Corridors.ToArray()));
            };
            info.Properties.Add(property);
        }
    }

    private sealed class SummaryWriter : JsonConverter<CampusRoom>
    {
        public override void Write(Utf8JsonWriter writer, CampusRoom room, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, RoomSummary.From(room));
        public override CampusRoom Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            throw new NotSupportedException("Restoring an installation requires its scene footprint");
    }

    internal static JsonElement LegacyRoomSummary(JsonElement room) => JsonSerializer.SerializeToElement(RoomSummary.From(room.Deserialize<CampusRoom>()));
    internal static string WriteCampaign(IndustryCampaignData campaign, bool includeLayout = true) =>
        JsonSerializer.Serialize(campaign, includeLayout ? _warmedCampaignJson ?? CampaignJson : ReplayJson);

    internal static void WriteCampaignUtf8(System.IO.Stream destination, IndustryCampaignData campaign, bool includeLayout) =>
        JsonSerializer.Serialize(destination, campaign, includeLayout ? _warmedCampaignJson ?? CampaignJson : ReplayJson);

    // Present the two reconstructed campus members in place without copying the rest of the campaign.
    // Workers read immutable, indexed objects without changing the campaign stream cursor.
    internal sealed class Section(Microsoft.Win32.SafeHandles.SafeFileHandle handle, SavePayload.Range range,
        System.Security.Cryptography.IncrementalHash digest = null) : SavePayload.ReadOnlyStream
    {
        private long consumed;
        internal bool Complete => consumed == range.Length;
        public override int Read(Span<byte> buffer)
        {
            if (consumed == range.Length || buffer.IsEmpty) return 0;
            int size = (int)Math.Min(buffer.Length, range.Length - consumed);
            int read = RandomAccess.Read(handle, buffer[..size], checked(range.Offset + consumed));
            if (read == 0) throw new EndOfStreamException();
            digest?.AppendData(buffer[..read]);
            consumed += read;
            return read;
        }
    }

    private sealed class CampusReadStream : Stream
    {
        private readonly Stream source;
        private readonly long end;
        private readonly (SavePayload.Range Range, byte[] Data)[] edits;
        private int edit, offset;
#if DEBUG
        internal IReadOnlyList<SavePayload.Member> TraceMembers;
        private long lastBytes, lastPosition;
        private int largestBuffer;
        internal void SampleRead(int capacity)
        {
            if (TraceMembers == null) return;
            long now = GC.GetAllocatedBytesForCurrentThread();
            long delta = lastBytes == 0 ? 0 : now - lastBytes;
            if (delta >= 4_194_304 || capacity > largestBuffer && capacity >= 1_048_576) {
                string field = "end";
                foreach (var m in TraceMembers)
                    if (lastPosition >= m.Value.Offset && lastPosition - m.Value.Offset < m.Value.Length) { field = m.Name; break; }
                Godot.GD.Print($"SAVE BURST field={field} allocated={delta} buffer={capacity} offset={lastPosition}");
            }
            largestBuffer = Math.Max(largestBuffer, capacity);
            lastBytes = now; lastPosition = source.Position;
        }
#endif
        internal System.Security.Cryptography.IncrementalHash HistoryHash { get; init; }
        internal SavePayload.Range HistoryRange { get; init; }
        internal long HashedBytes { get; private set; }
        public CampusReadStream(Stream source, SavePayload.Range range,
            (SavePayload.Range Range, byte[] Data)[] replacements)
        {
            this.source = source;
            source.Position = range.Offset;
            end = checked(range.Offset + range.Length);
            edits = replacements;
            Array.Sort(edits, (a, b) => a.Range.Offset.CompareTo(b.Range.Offset));
            long cursor = range.Offset;
            foreach (var part in edits)
            {
                if (part.Range.Offset < cursor || part.Range.Length <= 0 || (cursor = checked(part.Range.Offset + part.Range.Length)) > end)
                    throw new JsonException("Invalid campus segments");
            }
        }
        public override int Read(Span<byte> buffer)
        {
#if DEBUG
            if (TraceMembers != null) SampleRead(buffer.Length);
#endif
            if (buffer.IsEmpty || source.Position == end) return 0;
            long limit = edit < edits.Length ? edits[edit].Range.Offset : end;
            if (source.Position < limit)
            {
                long start = source.Position;
                int count = source.Read(buffer[..(int)Math.Min(buffer.Length, limit - start)]);
                if (HistoryHash != null) {
                    long left = Math.Max(start, HistoryRange.Offset);
                    long right = Math.Min(start + count, checked(HistoryRange.Offset + HistoryRange.Length));
                    if (right > left) {
                        HistoryHash.AppendData(buffer.Slice((int)(left - start), (int)(right - left)));
                        HashedBytes += right - left;
                    }
                }
                return count > 0 ? count : throw new EndOfStreamException();
            }
            var part = edits[edit];
            int size = Math.Min(buffer.Length, part.Data.Length - offset);
            part.Data.AsSpan(offset, size).CopyTo(buffer);
            offset += size;
            if (offset == part.Data.Length)
            {
                source.Position = part.Range.Offset + part.Range.Length;
                offset = 0;
                edit++;
            }
            return size;
        }
        public override int Read(byte[] buffer, int start, int count) => Read(buffer.AsSpan(start, count));
        public override bool CanRead => true;
        public override bool CanWrite => false;
        public override bool CanSeek => false;
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Length => throw new NotSupportedException();
        public override void Flush() { }
        public override void Write(byte[] buffer, int start, int count) => throw new NotSupportedException();
        public override long Seek(long position, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private static bool LargeDecodeAllowed(long bytes, long workingSet, int cores) =>
        bytes is >= 700_000_000 and < 950_000_000 && cores >= 6 && workingSet is > 0 and <= 3_489_660_928L;
#if DEBUG
    internal static void CheckDecodeBudget()
    {
        if (!LargeDecodeAllowed(700_000_000, 3_489_660_928L, 6) || !LargeDecodeAllowed(910_005_916, 3_300_000_000L, 12) ||
            LargeDecodeAllowed(950_000_000, 1, 12) || LargeDecodeAllowed(910_005_916, 3_489_660_929L, 12) ||
            LargeDecodeAllowed(736_901_993, 0, 12) || LargeDecodeAllowed(736_901_993, 1, 4))
            throw new InvalidOperationException("Large save decode budget");
        Godot.GD.Print("SAVE BUDGET PASS cases=6");
    }
#endif
    // Reattach only the split campus subtree. All other campaign data goes directly
    // from indexed byte ranges to the streaming deserializer, without a campaign DOM.
    internal static IndustryCampaignData ReadCampaign(Stream source, SavePayload.Range range,
        IReadOnlyList<SavePayload.Member> members, string folder, bool validatingWrite = false)
    {
        var byName = new Dictionary<string, SavePayload.Range>(StringComparer.Ordinal);
        foreach (var member in members)
            if (!byName.TryAdd(member.Name, member.Value)) throw new JsonException("Duplicate industry campaign property");
        if (!byName.TryGetValue(LayoutKey, out var layout) || layout.Kind != JsonTokenType.StartObject)
        {
            using var original = new SavePayload.SegmentStream(source, range.Offset, range.Length);
            return JsonSerializer.Deserialize<IndustryCampaignData>(original, _warmedCampaignReadJson) ?? throw new JsonException("Null industry campaign");
        }
#if DEBUG
        long joinStart = StudioSaveLibrary.MeasuringRecoveryValidation ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
#endif
        using var sceneDoc = SavePayload.ReadElement(source, layout);
        var scene = sceneDoc.RootElement;
        if (!scene.TryGetProperty(nameof(SceneLayout.Version), out var version))
        {
            using var original = new SavePayload.SegmentStream(source, range.Offset, range.Length);
            return JsonSerializer.Deserialize<IndustryCampaignData>(original, _warmedCampaignReadJson) ?? throw new JsonException("Null industry campaign");
        }
        if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number != 1 ||
            !scene.TryGetProperty(nameof(SceneLayout.Rooms), out var rooms) || rooms.ValueKind != JsonValueKind.Object ||
            !scene.TryGetProperty(nameof(SceneLayout.Interiors), out var interiors) || interiors.ValueKind != JsonValueKind.Object)
            throw new JsonException("Invalid campus layout");
        if (!byName.TryGetValue(SummaryKey, out var summary) || summary.Kind != JsonTokenType.StartObject)
            throw new JsonException("Missing campus estate");
        using var summaryDoc = SavePayload.ReadElement(source, summary);
        var estate = JoinCampus(summaryDoc.RootElement, scene, rooms);
        var edits = new List<(SavePayload.Range Range, byte[] Data)>
        {
            (summary, JsonSerializer.SerializeToUtf8Bytes(estate)), (layout, JsonSerializer.SerializeToUtf8Bytes(interiors))
        };
        var options = _warmedCampaignReadJson ?? CampaignReadOptions.Value;
#if DEBUG
        if (StudioSaveLibrary.MeasureRecoverySave) Godot.GD.Print($"SAVE STRINGS active={options.GetConverter(typeof(string)) is CampaignStrings}");
#endif
        var file = source as FileStream;
        byName.TryGetValue(nameof(IndustryCampaignData.Population), out var population);
        byName.TryGetValue(nameof(IndustryCampaignData.AnnualHistory), out var history);
        long rss = source.Length >= 700_000_000 ? Environment.WorkingSet : 0;
        bool largePair = LargeDecodeAllowed(source.Length, rss, Environment.ProcessorCount);
        bool parallel = file != null && (source.Length < 700_000_000 || largePair) && Environment.ProcessorCount >= 4 &&
            population.Kind == JsonTokenType.StartObject && history.Kind == JsonTokenType.StartObject &&
            population.Length >= 4194304 && history.Length >= 4194304;
        byName.TryGetValue(nameof(IndustryCampaignData.Kernel), out var kernel);
        bool splitKernel = parallel && !largePair && Environment.ProcessorCount >= 6 && kernel.Kind == JsonTokenType.StartObject && kernel.Length >= 16777216;
#if DEBUG
        if (StudioSaveLibrary.MeasureRecoverySave) Godot.GD.Print($"SAVE RANGE total={source.Length} campaign={range.Length} population={population.Length} kernel={kernel.Length} history={history.Length} parallel={parallel} splitKernel={splitKernel} rss={rss}");
#endif
        if (splitKernel) edits.Add((kernel, "null"u8.ToArray()));
        if (parallel)
        {
            edits.Add((population, "null"u8.ToArray()));
            edits.Add((history, "null"u8.ToArray()));
        }
        bool splitPolicies = byName.TryGetValue(nameof(IndustryCampaignData.AiResearchPortfolioBook), out var policies)
            && file != null && policies.Kind == JsonTokenType.StartObject && policies.Length >= 1048576;
        if (splitPolicies) edits.Add((policies, "null"u8.ToArray()));
        using var serialHash = validatingWrite && !parallel && history.Kind == JsonTokenType.StartObject
            ? System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256) : null;
        using var joined = new CampusReadStream(source, range, edits.ToArray()) { HistoryHash = serialHash, HistoryRange = history };
#if DEBUG
        if (Environment.GetEnvironmentVariable("GDT_TRACE_SAVE_BURST") == "1") joined.TraceMembers = members;
        long readStart = joinStart != 0 ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        if (readStart != 0) StudioSaveLibrary.RecoveryCampaignJoinMs = System.Diagnostics.Stopwatch.GetElapsedTime(joinStart, readStart).TotalMilliseconds;
        double mainMs = 0, populationMs = 0, historyMs = 0, kernelMs = 0;
        long mainBytes = 0, populationBytes = 0, historyBytes = 0, kernelBytes = 0;
#endif
        IndustryCampaignData ReadMain()
        {
#if DEBUG
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            long before = System.GC.GetAllocatedBytesForCurrentThread();
#endif
            var main = JsonSerializer.Deserialize<IndustryCampaignData>(joined, options) ?? throw new JsonException("Null industry campaign");
            if (splitPolicies) {
                using var section = new Section(file.SafeFileHandle, policies);
                main.ReadAiPolicySection(section);
            }
#if DEBUG
            mainBytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
            joined.SampleRead(0);
            mainMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
#endif
            return main;
        }
        IndustryCampaignData restored;
        if (!parallel) {
            restored = ReadMain();
            if (serialHash != null && joined.HashedBytes == history.Length && restored.AnnualHistory is { } annual)
                annual.WriteValidationDigest = Convert.ToHexString(serialHash.GetHashAndReset());
        }
        else
        {
            var handle = file.SafeFileHandle;
            T ReadPart<T>(SavePayload.Range part) where T : class
            {
                using var digest = validatingWrite && typeof(T) == typeof(WorldAnnualHistoryState)
                    ? System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256) : null;
                using var section = new Section(handle, part, digest);
#if DEBUG
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                long before = System.GC.GetAllocatedBytesForCurrentThread();
#endif
                var result = JsonSerializer.Deserialize<T>(section, options) ?? throw new JsonException("Null campaign section");
                if (digest != null && section.Complete && result is WorldAnnualHistoryState annual)
                    annual.WriteValidationDigest = Convert.ToHexString(digest.GetHashAndReset());
#if DEBUG
                long bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
                double ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (typeof(T) == typeof(IndustryKernelState)) (kernelMs, kernelBytes) = (ms, bytes);
                else if (typeof(T) == typeof(IndustryCompetitorPopulation)) (populationMs, populationBytes) = (ms, bytes);
                else (historyMs, historyBytes) = (ms, bytes);
#endif
                return result;
            }
            // Keep the two large object graphs on one worker to limit concurrent allocation.
            var other = System.Threading.Tasks.Task.Run(() => (Population: ReadPart<IndustryCompetitorPopulation>(population),
                History: ReadPart<WorldAnnualHistoryState>(history)));
            try
            {
                var kernelRead = splitKernel ? System.Threading.Tasks.Task.Run(() => ReadPart<IndustryKernelState>(kernel)) : null;
                try { restored = ReadMain(); }
                finally { kernelRead?.GetAwaiter().GetResult(); }
                if (kernelRead != null) restored.Kernel = kernelRead.Result;
            }
            finally { other.GetAwaiter().GetResult(); }
            restored.Population = other.Result.Population;
            restored.AnnualHistory = other.Result.History;
        }
#if DEBUG
        if (readStart != 0) StudioSaveLibrary.RecoveryCampaignReadMs = System.Diagnostics.Stopwatch.GetElapsedTime(readStart).TotalMilliseconds;
        if (readStart != 0) Godot.GD.Print($"SAVE DECODE mainMs={mainMs:F1} populationMs={populationMs:F1} historyMs={historyMs:F1} kernelMs={kernelMs:F1} bytes={source.Length} historyBytes={history.Length} cores={Environment.ProcessorCount}");
        if (readStart != 0) Godot.GD.Print($"SAVE ALLOC main={mainBytes} population={populationBytes} history={historyBytes} kernel={kernelBytes}");
#endif
        return restored;
    }

    internal static IndustryCampaignData ReadCampaign(JsonElement node)
    {
        if (!node.TryGetProperty(LayoutKey, out var scene) || scene.ValueKind != JsonValueKind.Object || !scene.TryGetProperty(nameof(SceneLayout.Version), out var version))
            return node.Deserialize<IndustryCampaignData>() ?? throw new JsonException("Null industry campaign");

#if DEBUG
        long joinStart = StudioSaveLibrary.MeasuringRecoveryValidation ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
#endif
        if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number != 1 ||
            !scene.TryGetProperty(nameof(SceneLayout.Rooms), out var rooms) || rooms.ValueKind != JsonValueKind.Object ||
            !scene.TryGetProperty(nameof(SceneLayout.Interiors), out var interiors) || interiors.ValueKind != JsonValueKind.Object)
            throw new JsonException("Invalid campus layout");
        if (!node.TryGetProperty(SummaryKey, out var sim) || sim.ValueKind != JsonValueKind.Object) throw new JsonException("Missing campus estate");
        var estate = JoinCampus(sim, scene, rooms);
        // Join before normal deserialization so validation callbacks see the complete estate and scene.
#if DEBUG
        if (MonthTiming.UseBaseline)
        {
            var baseline = JsonObject.Create(node);
            baseline[SummaryKey] = estate;
            baseline[LayoutKey] = JsonObject.Create(interiors);
            long baselineReadStart = joinStart != 0 ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            if (baselineReadStart != 0) StudioSaveLibrary.RecoveryCampaignJoinMs = System.Diagnostics.Stopwatch.GetElapsedTime(joinStart, baselineReadStart).TotalMilliseconds;
            var baselineRestored = baseline.Deserialize<IndustryCampaignData>(_warmedCampaignReadJson);
            if (baselineReadStart != 0) StudioSaveLibrary.RecoveryCampaignReadMs = System.Diagnostics.Stopwatch.GetElapsedTime(baselineReadStart).TotalMilliseconds;
            return baselineRestored;
        }
#endif
        var campaign = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(campaign))
        {
            writer.WriteStartObject();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in node.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new JsonException("Duplicate industry campaign property");
                if (property.NameEquals(SummaryKey))
                {
                    writer.WritePropertyName(SummaryKey);
                    estate.WriteTo(writer);
                }
                else if (property.NameEquals(LayoutKey))
                {
                    writer.WritePropertyName(LayoutKey);
                    interiors.WriteTo(writer);
                }
                else property.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
#if DEBUG
        long readStart = joinStart != 0 ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        if (readStart != 0) StudioSaveLibrary.RecoveryCampaignJoinMs = System.Diagnostics.Stopwatch.GetElapsedTime(joinStart, readStart).TotalMilliseconds;
#endif
        var restored = JsonSerializer.Deserialize<IndustryCampaignData>(campaign.WrittenSpan, _warmedCampaignReadJson);
#if DEBUG
        if (readStart != 0) StudioSaveLibrary.RecoveryCampaignReadMs = System.Diagnostics.Stopwatch.GetElapsedTime(readStart).TotalMilliseconds;
#endif
        return restored;
    }

    private static JsonObject JoinCampus(JsonElement sim, JsonElement scene, JsonElement rooms)
    {
        var footprints = rooms.Deserialize<Dictionary<int, Footprint[]>>(SummaryFields);
        var parcels=scene.TryGetProperty(nameof(SceneLayout.Parcels),out var p)?p.Deserialize<Dictionary<int,int>>()??throw new JsonException("Missing parcels"):new();
        var corridors=scene.TryGetProperty(nameof(SceneLayout.Corridors),out var c)?c.Deserialize<Dictionary<int,CampusCorridor[]>>(RequiredFields)??throw new JsonException("Missing corridors"):new();
        var estate = JsonObject.Create(sim);
        if (estate[nameof(CampusEstate.Floors)] is not JsonArray floors) throw new JsonException("Missing campus floors");
        foreach (var floor in floors) {
            if (floor?[nameof(CampusFloor.Id)] == null || floor[nameof(CampusFloor.Rooms)] is not JsonArray installations)
                throw new JsonException("Missing campus installations");
            int id = (int)floor[nameof(CampusFloor.Id)];
            if(parcels.Remove(id,out int parcel))floor[nameof(CampusFloor.Parcel)]=parcel;
            if(corridors.Remove(id,out var paths))floor[nameof(CampusFloor.Corridors)]=JsonSerializer.SerializeToNode(paths);
            if (!footprints.Remove(id, out var shapes)) shapes = Array.Empty<Footprint>();
            if (shapes == null || shapes.Length != installations.Count) throw new JsonException("Campus footprint count disagrees with installations");
            for (int i = 0; i < installations.Count; i++) {
                var installation = installations[i];
                var summary = installation?[nameof(CampusInstallation.Room)]?.Deserialize<RoomSummary>(SummaryFields);
                if (summary == null || shapes[i] == null) throw new JsonException("Missing campus room or footprint");
                installation[nameof(CampusInstallation.Room)] = JsonSerializer.SerializeToNode(shapes[i].Restore(summary));
            }
        }
        if (footprints.Count != 0 || parcels.Count!=0 || corridors.Count!=0) throw new JsonException("Campus footprint references an unknown floor");
        return estate;
    }
}
