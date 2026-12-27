using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

// Canonical save projection. Keep arrays in simulation order, references, future RNG positions,
// private finances and the entire kernel. Only display fields with a separately identified owner are omitted.
internal sealed class IndustryReplayWorld
{
    private readonly Dictionary<string, string> studios = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> labels = new(StringComparer.Ordinal);
    private const int PathCacheLimit = 4096;
    private const int ObjectScratchLimit = 128;
    private readonly Dictionary<(string Parent, string Name), string> paths = new();
    private readonly List<List<ReplayProperty>> objectScratch = new();
    private int objectDepth;
#if DEBUG
    private readonly bool referenceTraversal = SteamManager.QaIsolationActive &&
        Environment.GetEnvironmentVariable("GDT_REPLAY_HASH_REFERENCE") == "1";
#endif

    private readonly record struct ReplayProperty(JsonProperty Property, string Name, string Key, int Index);
    private static readonly Comparison<ReplayProperty> PropertyOrder = static (left, right) =>
    {
        int order = StringComparer.Ordinal.Compare(left.Key, right.Key);
        return order != 0 ? order : left.Index.CompareTo(right.Index);
    };

    internal static string Hash(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return Hash(doc.RootElement);
    }

    internal static string Hash(Action<Stream> writeUtf8)
    {
        using var input = new ReplayJsonBuffer();
        writeUtf8(input);
        // JsonDocument may consolidate multi-segment input. Keep the rented pages alive
        // through disposal as the single-segment path can borrow the buffer directly.
        using var doc = JsonDocument.Parse(input.Sequence);
        return Hash(doc.RootElement);
    }

    private static string Hash(JsonElement root)
    {
        using var hash = SHA256.Create();
        using var sink = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
        WriteCanonical(root, sink);
        sink.FlushFinalBlock();
        return Convert.ToHexString(hash.Hash);
    }

    internal static byte[] Canonical(string json)
    {
        using var doc = JsonDocument.Parse(json);
        using var output = new MemoryStream();
        WriteCanonical(doc.RootElement, output);
        return output.ToArray();
    }

#if DEBUG
    internal static void WriteCanonical(Action<Stream> writeUtf8, Stream output)
    {
        using var input = new ReplayJsonBuffer();
        writeUtf8(input);
        using var doc = JsonDocument.Parse(input.Sequence);
        WriteCanonical(doc.RootElement, output);
    }
#endif

    private static void WriteCanonical(JsonElement root, Stream output)
    {
        var world = new IndustryReplayWorld(root);
        using var writer = new Utf8JsonWriter(output);
        world.Write(writer, root, "", survey: "Root");
    }

    private sealed class ReplayJsonBuffer : Stream
    {
        private sealed class Page : ReadOnlySequenceSegment<byte>
        {
            internal readonly byte[] Bytes = ArrayPool<byte>.Shared.Rent(ChunkSize);
            internal Page(long start) => RunningIndex = start;
            internal void Publish(int count) => Memory = Bytes.AsMemory(0, count);
            internal Page Append(int count)
            {
                Publish(count);
                var next = new Page(RunningIndex + count);
                Next = next;
                return next;
            }
            internal Page Following => (Page)Next;
        }

        private const int ChunkSize = 64 * 1024;
        private Page first, last;
        private int used;
        private bool disposed;

        internal ReadOnlySequence<byte> Sequence
        {
            get
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (last == null) return ReadOnlySequence<byte>.Empty;
                last.Publish(used);
                return new ReadOnlySequence<byte>(first, 0, last, used);
            }
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => !disposed;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> source)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            while (!source.IsEmpty)
            {
                if (last == null) first = last = new Page(0);
                else if (used == ChunkSize)
                {
                    last = last.Append(used);
                    used = 0;
                }
                int count = Math.Min(source.Length, ChunkSize - used);
                source[..count].CopyTo(last.Bytes.AsSpan(used));
                used += count;
                source = source[count..];
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                for (Page page = first; page != null; page = page.Following)
                    ArrayPool<byte>.Shared.Return(page.Bytes, clearArray: true);
                first = last = null;
            }
            base.Dispose(disposing);
        }
    }
    private IndustryReplayWorld(JsonElement root)
    {
        if (root.TryGetProperty("industryCampaign", out var campaign)) {
            if (campaign.TryGetProperty("Replay", out var replay) && replay.ValueKind == JsonValueKind.Object && replay.TryGetProperty("StudioKeys", out var keys))
                foreach (var entry in keys.EnumerateObject()) studios.Add(entry.Name, entry.Value.GetString());
            if (campaign.TryGetProperty("Rivals", out var rivals) && rivals.TryGetProperty("Scientists", out var scientists)) {
                int seat = 0;
                foreach (var s in scientists.EnumerateArray()) {
                    labels.TryAdd(s.GetProperty("Name").GetString(), FormattableString.Invariant($"scientist/{seat}/{s.GetProperty("Generation").GetInt32()}"));
                    seat++;
                }
            }
        }
        if (root.TryGetProperty("competitors", out var companies)) {
            foreach (var company in companies.EnumerateArray()) {
                string studio = Studio(company.GetProperty("name").GetString());
                int index = 0;
                foreach (var r in company.GetProperty("releases").EnumerateArray())
                    labels.TryAdd(r.GetProperty("n").GetString(), FormattableString.Invariant($"shipped/{studio}/{index++}"));
            }
        }
        if (root.TryGetProperty("rivalPipeline", out var pipeline) && pipeline.ValueKind == JsonValueKind.Object && pipeline.TryGetProperty("Games", out var queue))
            foreach (var game in queue.EnumerateArray())
                labels.TryAdd(game.GetProperty("Title").GetString(), FormattableString.Invariant($"scheduled/{Studio(game.GetProperty("Studio").GetString())}/{game.GetProperty("WorkSerial").GetInt64()}"));
    }
    private string Studio(string name) => studios.GetValueOrDefault(name, name);

    private string ChildPath(string path, string name)
    {
#if DEBUG
        if (referenceTraversal) return path + "/" + name;
#endif
        var key = (path, name);
        if (paths.TryGetValue(key, out var child)) return child;
        child = path + "/" + name;
        if (paths.Count < PathCacheLimit) paths.Add(key, child);
        return child;
    }

    // Each recursive object gets its own reusable list. Wide dictionaries use the stable LINQ sort.
    private List<ReplayProperty> SortProperties(JsonElement node, bool literal)
    {
#if DEBUG
        if (referenceTraversal) return null;
#endif
        if (objectDepth == objectScratch.Count) objectScratch.Add(new());
        var properties = objectScratch[objectDepth];
        foreach (var property in node.EnumerateObject())
        {
            if (properties.Count == ObjectScratchLimit)
            {
                properties.Clear();
                return null;
            }
            string name = property.Name;
            properties.Add(new(property, name, literal ? name : Studio(name), properties.Count));
        }
        properties.Sort(PropertyOrder);
        return properties;
    }
    private string Reference(string value, string path)
    {
        if (studios.TryGetValue(value, out var studio)) return studio;
        if (labels.TryGetValue(value, out var label)) return label;
        if (path is "/industryCampaign/Rivals/Firms/[]/Teardowns/[]" or "/industryCampaign/Rivals/Firms/[]/Diffusion/[]/Source" or "/industryCampaign/Rivals/Reports/[]/Evidence") {
            int split = value.LastIndexOf('/');
            if (split > 0 && studios.TryGetValue(value[..split], out var owner)) return owner + value[split..];
        }
        int date = value.LastIndexOf(" (", StringComparison.Ordinal);
        if (date > 0 && studios.TryGetValue(value[..date], out var maker)) return maker + value[date..];
        if (path == "/industryCampaign/Milestones/[]/Id" && value.LastIndexOf('/') is int slash && slash >= 0)
            return value[..(slash + 1)] + Studio(value[(slash + 1)..]);
        string key = path switch {
            "/employees/[]/name" => "person.founder_name",
            "/employees/[]/teamName" or "/teams/[]/name" => "team.initial",
            "/engines/[]/name" or "/projects/[]/engine" or "/completed/[]/engine" or "/teams/[]/project/engine" => "devmenu.starter_engine", _ => null };
        if (key != null && Enumerable.Range(0, Loc.LangNames.Length).Any(i => Loc.TrForLanguage(i, key) == value)) return key;
        return value;
    }
    private static bool DisplayField(string path) => path is
        "/industryCampaign/" + CampusAwardEvidence.SaveKey or CampusPersistence.ReplayLayoutPath or "/industryCampaign/campus_spatial_summary_sim/Construction/Titles/[]/Layout" or "/projects/[]/log" or "/completed/[]/log" or "/teams/[]/project/log"
        // Inline saves stored parcel placement and corridor geometry on each floor.
        or CampusPersistence.ReplayFloorPath + "/" + nameof(CampusFloor.Parcel)
        or CampusPersistence.ReplayFloorPath + "/" + nameof(CampusFloor.Corridors)
        or "/projects/[]/continuation/AutoTagline" or "/completed/[]/continuation/AutoTagline" or "/teams/[]/project/continuation/AutoTagline"
        or "/projects/[]/continuation/GameCoverStyle" or "/completed/[]/continuation/GameCoverStyle" or "/teams/[]/project/continuation/GameCoverStyle"
        or "/studioDesktop/WindowBounds" or "/studioDesktop/OfficeBounds" or "/studioDesktop/OfficeOpen" or "/studioDesktop/OfficeVisible"
        or "/studioDesktop/CompactOffice" or "/studioDesktop/Sort" or "/studioDesktop/Descending" or "/studioDesktop/Tiles"
        or "/recordShop/library" or "/recordShop/lastCollected" or "/studioLegacy/PlaySeconds"
        or "/tutorial/SeenPages" or "/tutorial/PageGuidesEnabled" or "/rivalNews/[]/Headline" or "/rivalNews/[]/Detail"
        or "/outsourceOffers/[]/Name" or "/outsourceOffers/[]/Description" or "/replaySimulation/Contracts/[]/Name"
        or "/replaySimulation/Trends/Trends/[]/Description" or "/replaySimulation/Trends/Trends/[]/Name" or "/replaySimulation/Trends/History"
        or "/replaySimulation/Fragments/[]/EffectDesc" or "/replaySimulation/Fragments/[]/Name" or "/replaySimulation/Fragments/[]/Source"
        // Display text that used to leak into the canonical world hash. Inbox copy, milestone
        // names and chronicle labels are presentation only and must never affect replay hashes.
        or "/studioNotificationState" or "/studioInbox/[]/Title" or "/studioInbox/[]/Message"
        or "/studioInbox/[]/Announced" or "/studioInbox/[]/Open"
        or "/industryCampaign/Milestones/[]/Names" or "/industryCampaign/RuntimeFee/Published"
        or "/industryCampaign/RuntimeFee/CommercialVerified"
        or "/industryCampaign/StudioActions/[]/Title/Name"
        or "/industryCampaign/Frontiers/SignedHighlights/[]/Names";

    // Chronicle entries are keyed by stable IDs. Keep all evidence and any
    // identically named property outside an entry's immediate presentation fields.
    private static bool ChronicleLabel(string property) => property is "Name" or "CompanyName" or "RelatedName";

    private const string UnitMarketPath = DmUnitIntegrationMigration.MarketPath;
    private const string UnitCountryPath = UnitMarketPath + "/" + nameof(DmCoreState.CountryUnits);
    private const string UnitEnterprisePath = UnitMarketPath + "/" + nameof(DmCoreState.Enterprise);
    private const string GenreArrivalPath = UnitMarketPath + "/" + nameof(DmCoreState.Genre) + "/" + nameof(DmGenreState.Arrivals);

    private static string SurveyChild(string parent, string name) => parent switch
    {
        "Root" when name == "industryCampaign" => "Campaign",
        "Campaign" when name == nameof(IndustryCampaignData.Kernel) => "Kernel",
        "Kernel" when name == nameof(IndustryKernelState.DynamicMarket) => "Market",
        "Market" when name is nameof(DmCoreState.Business) or nameof(DmCoreState.Survey) => name,
        "Business/Interviews" or "Business/InterviewAuthorizations" => "Interview",
        "Survey/Departments" => "Department",
        "Survey/Contracts" => "Contract",
        "Survey/Reports" => "Report",
        "Business" when name is "Interviews" or "InterviewAuthorizations" or "InterviewAuthorizationSequence" => "Business/" + name,
        "Survey" when name is "Departments" or "Contracts" or "Reports" or "RecentSamples" or
            "CheckoutResponses" or "CheckoutResponseSequence" or "CheckoutContacts" => "Survey/" + name,
        "Department" when name == "InternalSamples" => "Department/InternalSamples",
        "Contract" when name == "Periods" => "Contract/Periods",
        "Period" when name == "Samples" => "Period/Samples",
        "Report" when name == "Samples" => "Report/Samples",
        "Interview" when name is "Authorization" or "FromMonth" or "RevokedMonth" => "Interview/" + name,
        "Sample" when name == "InterviewAuthorization" => "Sample/InterviewAuthorization",
        _ => null
    };

    private static bool EmptySurveyField(string field, JsonElement value) => field switch
    {
        "Business/InterviewAuthorizations" or "Survey/CheckoutResponses" =>
            value.ValueKind == JsonValueKind.Object && !value.EnumerateObject().MoveNext(),
        "Survey/CheckoutContacts" => value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 0,
        "Business/InterviewAuthorizationSequence" or "Survey/CheckoutResponseSequence" =>
            value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long sequence) && sequence == 0,
        "Interview/Authorization" or "Interview/FromMonth" or "Interview/RevokedMonth" or "Sample/InterviewAuthorization" =>
            value.ValueKind == JsonValueKind.Null,
        _ => false
    };

    private void Write(Utf8JsonWriter writer, JsonElement node, string path, bool chronicleEntry = false, string survey = null)
    {
        if (writer.BytesPending >= 64 * 1024) writer.Flush();
        if (path == GenreArrivalPath && node.ValueKind == JsonValueKind.Object && node.TryGetProperty("Version", out _))
        {
            WriteGenreArrivals(writer, DmGenreArrivalArchive.ReadWire(node));
            return;
        }
        if (path == UnitEnterprisePath)
        {
            WriteLiteral(writer, node, nameof(DmEnterpriseState.Migration));
            return;
        }
        if (path is UnitCountryPath or
            UnitMarketPath + "/Cohorts/Groups/[]/Layers/[]/HouseholdSpans" or
            UnitMarketPath + "/Cohorts/Groups/[]/SavingsBuckets/[]/Cells/[]/Runs/[]/Households" ||
            path.StartsWith(UnitMarketPath + "/Retail/Receipts/", StringComparison.Ordinal) &&
            path.EndsWith("/Payers", StringComparison.Ordinal))
        {
            WriteLiteral(writer, node);
            return;
        }
        if (node.ValueKind == JsonValueKind.Object) {
            // beta1 stored each room's footprint inline. Project it to the same record as a new save.
            if (path == CampusPersistence.ReplayRoomPath && node.TryGetProperty(nameof(CampusRoom.Width), out _))
                node = CampusPersistence.LegacyRoomSummary(node);
            writer.WriteStartObject();
            var sorted = SortProperties(node, literal: false);
            objectDepth++;
            try
            {
                if (sorted != null)
                    foreach (var item in sorted) WriteProperty(item.Property, item.Name, item.Key);
                else
                    foreach (var property in node.EnumerateObject().OrderBy(p => Studio(p.Name), StringComparer.Ordinal))
                    {
                        string name = property.Name;
                        WriteProperty(property, name, Studio(name));
                    }
            }
            finally
            {
                objectDepth--;
                sorted?.Clear();
            }
            writer.WriteEndObject();

            void WriteProperty(JsonProperty p, string name, string key)
            {
                string child = ChildPath(path, name);
                if (child == UnitMarketPath + "/" + nameof(DmCoreState.UnitMigration)) return;
                // Use structural roles so arbitrary dictionary IDs cannot impersonate save paths.
                string surveyChild = SurveyChild(survey, name);
                if (EmptySurveyField(surveyChild, p.Value)) return;
                if (DisplayField(child) || chronicleEntry && ChronicleLabel(name)) return;
                // These inbox entries only reopen reminders. Petition and post state is saved separately.
                if (path == "/studioEventMonths" &&
                    (name == "fan-petition" || name.StartsWith("social:", StringComparison.Ordinal))) return;
                writer.WritePropertyName(key);
                if (child == "/studioDesktop/Items/[]/Text" && node.GetProperty("Id").GetString() == "boot") {
                    // Session starts and their real-world times live in the desktop diagnostic log.
                    writer.WriteNullValue();
                } else if (child.StartsWith("/studioDesktop/", StringComparison.Ordinal) && p.Value.ValueKind == JsonValueKind.String) {
                    writer.WriteStringValue(p.Value.GetString()); // Player names, paths and contents are literal.
                } else if (child is "/employees/[]/name" or "/talentDraft/candidates/[]/name" && node.GetProperty("id").GetInt32() > 1) {
                    writer.WriteStringValue("employee/" + node.GetProperty("id").GetRawText());
                } else if (child == "/studioInbox/[]/Notice/People/[]/Name" && node.GetProperty("Id").GetInt32() > 1) {
                    writer.WriteStringValue("employee/" + node.GetProperty("Id").GetRawText());
                } else if (child == "/employeeDepartures/[]/Name" && node.GetProperty("Id").GetInt32() > 1) {
                    writer.WriteStringValue("employee/" + node.GetProperty("Id").GetRawText());
                } else Write(writer, p.Value, child, path == "/industryCampaign/Chronicle/Entries", surveyChild);
            }
        } else if (node.ValueKind == JsonValueKind.Array) {
            writer.WriteStartArray();
            string surveyItem = survey switch
            {
                "Contract/Periods" => "Period",
                "Survey/RecentSamples" or "Department/InternalSamples" or "Period/Samples" or "Report/Samples" => "Sample",
                _ => null
            };
            var items = node.EnumerateArray();
            string itemPath = ChildPath(path, "[]");
            if (path is "/employees/[]/skills" or "/employeeDepartures/[]/skills" or "/talentDraft/candidates/[]/skills")
                foreach (var item in items.OrderBy(item => item.GetProperty("type").GetInt32()))
                    Write(writer, item, itemPath, survey: surveyItem);
            else
                foreach (var item in items) Write(writer, item, itemPath, survey: surveyItem);
            writer.WriteEndArray();
        } else if (node.ValueKind == JsonValueKind.String) writer.WriteStringValue(Reference(node.GetString(), path));
        else node.WriteTo(writer);
    }

    private void WriteGenreArrivals(Utf8JsonWriter writer, DmGenreArrivalArchive archive)
    {
        writer.WriteStartObject();
        var months = archive.Months.Select(month => (Month: month, Key: month.ToString(CultureInfo.InvariantCulture)));
        foreach (var (month, key) in months.OrderBy(entry => Studio(entry.Key), StringComparer.Ordinal))
        {
            writer.WriteStartArray(Studio(key));
            string rowPath = GenreArrivalPath + "/" + key + "/[]";
            foreach (var row in archive.ReadRows(month))
            {
                Write(writer, JsonSerializer.SerializeToElement(row), rowPath);
                if (writer.BytesPending >= 64 * 1024) writer.Flush();
            }
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }

    // Permanent household and country keys must not be rewritten as localized studio names.
    private void WriteLiteral(Utf8JsonWriter writer, JsonElement node, string exclude = null)
    {
        if (writer.BytesPending >= 64 * 1024) writer.Flush();
        if (node.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject();
            var sorted = SortProperties(node, literal: true);
            objectDepth++;
            try
            {
                if (sorted != null)
                    foreach (var item in sorted) WriteProperty(item.Property, item.Name);
                else
                    foreach (var property in node.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                        WriteProperty(property, property.Name);
            }
            finally
            {
                objectDepth--;
                sorted?.Clear();
            }
            writer.WriteEndObject();

            void WriteProperty(JsonProperty property, string name)
            {
                if (name == exclude) return;
                writer.WritePropertyName(name);
                WriteLiteral(writer, property.Value);
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            writer.WriteStartArray();
            foreach (var item in node.EnumerateArray()) WriteLiteral(writer, item);
            writer.WriteEndArray();
        }
        else node.WriteTo(writer);
    }
}
