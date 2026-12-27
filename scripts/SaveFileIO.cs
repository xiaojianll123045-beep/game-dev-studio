using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

internal static class SaveFileIO
{
    internal const int CurrentFormatVersion = 1;
    internal const string FormatKey = "saveFormatVersion";

#if DEBUG
    // Isolated QA only: prints ReadForLoad stage timings when explicitly enabled by environment or the existing probe switch.
    internal static bool TraceLoadStages => StudioSaveLibrary.MeasureRecoverySave ||
        string.Equals(System.Environment.GetEnvironmentVariable("GDT_LOAD_STAGE_TIMING"), "1", StringComparison.Ordinal);
#endif

    internal static int ReadFormatVersion(JsonElement root)
    {
        int version = 0; // Unversioned saves and the legacy __version field predate format 1.
        foreach (var field in root.EnumerateObject())
        {
            if (!field.NameEquals(FormatKey)) continue;
            if (version != 0 || field.Value.ValueKind != JsonValueKind.Number ||
                !field.Value.TryGetInt32(out version) || version < 1 || version > CurrentFormatVersion)
                throw new JsonException("Invalid, duplicate or unsupported save format version");
        }
        return version;
    }

    internal static FileStream OpenScratch(string folder) => new(
        Path.Combine(folder, Path.GetRandomFileName() + ".tmp"), FileMode.CreateNew,
        System.IO.FileAccess.ReadWrite, FileShare.None, 64 * 1024, FileOptions.DeleteOnClose);

    private static FileStream OpenSave(string path) => new(path, FileMode.Open, System.IO.FileAccess.Read,
        FileShare.Read | FileShare.Delete, 64 * 1024);

    private readonly record struct FileStamp(bool Exists, long Length, long WriteTicks);
    private static FileStamp CaptureStamp(string fullPath)
    {
        var file = new FileInfo(fullPath);
        return file.Exists ? new(true, file.Length, file.LastWriteTimeUtc.Ticks) : default;
    }

    private static readonly SavePayload.IndexPlan MarketIndex = new(["Cohorts"],
        ("Cohorts", new(["OpeningHouseholdsVersion"])));

    private static readonly SavePayload.IndexPlan CandidateIndex = new(null,
        ("industryCampaign", new(null,
            ("Replay", new(["Seed"])),
            ("Technology", new(["LastSettledMonth"])),
            ("Kernel", new(["DynamicMarket"], ("DynamicMarket", MarketIndex))),
            ("Hardware", new(["Engineering"],
                ("Engineering", new(["KernelLedgerVersion", "Researched"])))))));

    private static readonly SavePayload.IndexPlan MetadataIndex = new(
        ["meta", "founder", "ironman", "studioSaveDraft", "uiPreviousRecoverySlot",
            "Month", "MonthProgress", "Money", "TechDebt", "Inspiration", "CampaignStartYear", "CampaignKind",
            "business", "industryCampaign", FormatKey, "__version", "lastWorkMonth"],
        ("business", new(["throughDay", "calendarMonth", "calendarStart"])),
        ("industryCampaign", new(["Replay"], ("Replay", new(["Seed"])))));

    private static List<SavePayload.Member> ReadIndexedSnapshot(Stream source, Stream scratch, SavePayload.IndexPlan plan)
    {
        using var payload = SavePayload.OpenPayload(source);
        var members = SavePayload.IndexObject(payload, plan, scratch, native: true);
#if DEBUG
        VerifySaveIndex(scratch, plan, members, plan == CandidateIndex ? "read" : "metadata");
#endif
        return members;
    }
#if DEBUG
    private static void VerifySaveIndex(Stream scratch, SavePayload.IndexPlan plan, List<SavePayload.Member> members, string phase)
    {
        if (System.Environment.GetEnvironmentVariable("GDT_SAVE_INDEX") == "verify")
        {
            if (DmExposureDecision.ScanSave == null) throw new InvalidOperationException("Missing native save scanner");
            scratch.Position = 0;
            CompareIndex(members, SavePayload.IndexObject(scratch, plan));
            GD.Print($"SAVE INDEX PASS phase={phase} members={members.Count}");
            static void CompareIndex(List<SavePayload.Member> a, List<SavePayload.Member> b)
            {
                if (a?.Count != b?.Count) throw new InvalidDataException("Save index count mismatch");
                if (a == null) return;
                for (int i=0;i<a.Count;++i) {
                    if (a[i].Name != b[i].Name || a[i].Value != b[i].Value) throw new InvalidDataException("Save index mismatch: " + a[i].Name);
                    CompareIndex(a[i].Children,b[i].Children);
                }
            }
        }
    }
#endif

    internal static FileStream CaptureValidated(string target, Action<Stream> writeUtf8, Action afterCapture = null,
        Action<Action> validate = null, string[] rotationTargets = null)
    {
        string folder = Path.GetDirectoryName(target);
        var scratch = OpenScratch(folder);
        try
        {
#if DEBUG
            if (StudioSaveLibrary.MeasureRecoverySave)
            {
                using var sample = System.Diagnostics.Process.GetCurrentProcess();
                Godot.GD.Print($"SAVE BEGIN peak={sample.PeakWorkingSet64} rss={sample.WorkingSet64} managed={GC.GetTotalMemory(false)}");
            }
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            var pauseBeforeSave = GC.GetTotalPauseDuration();
#endif
            writeUtf8(scratch);
#if DEBUG
            if (StudioSaveLibrary.MeasureRecoverySave && validate == null)
            {
                StudioSaveLibrary.RecoveryBuildMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                validate = StudioSaveLibrary.MeasureValidation;
            }
#endif
            afterCapture?.Invoke();
            void Validate()
            {
#if DEBUG
                var stage = System.Diagnostics.Stopwatch.StartNew();
#endif
                using var save = ReadCandidate(scratch, folder);
#if DEBUG
                long candidateMs = stage.ElapsedMilliseconds;
#endif
                var decode = save.DecodeCampaign;
                if (decode != null && System.Environment.ProcessorCount >= 4 && scratch.Length >= 67108864)
                {
                    // Only immutable snapshot deserialization runs here. Game and cross-book checks stay on the scene thread.
                    var pending = System.Threading.Tasks.Task.Run(decode);
                    try
                    {
                        _ = ValidateSavedRegions(save.RootElement, out _, out _,
                            decodeCampaign: () => pending.GetAwaiter().GetResult(), recruitment: save.DecodeRecruitment);
                    }
                    finally
                    {
                        // The snapshot must outlive the worker even when an earlier region is invalid.
                        if (!pending.IsCompletedSuccessfully) pending.GetAwaiter().GetResult();
                    }
                }
                else _ = ValidateSavedRegions(save.RootElement, out _, out _, decodeCampaign: decode, recruitment: save.DecodeRecruitment);
#if DEBUG
                if (StudioSaveLibrary.MeasureRecoverySave) GD.Print($"SAVE CHECK prepare={candidateMs} regionsIncludingDecode={stage.ElapsedMilliseconds-candidateMs}");
#endif
            }
            void Check() { if (validate != null) validate(Validate); else Validate(); }
            if (rotationTargets != null) DeskSaveRotation.StageAndValidate(scratch, rotationTargets, Check);
            else Check();
#if DEBUG
            if (StudioSaveLibrary.MeasureRecoverySave) GD.Print($"SAVE GC pauseMs={(GC.GetTotalPauseDuration()-pauseBeforeSave).TotalMilliseconds:F1}");
#endif
            return scratch;
        }
        catch { scratch.Dispose(); throw; }
    }

    internal static void WriteAtomic(string path, Action<Stream> writeUtf8, Action afterCapture = null)
    {
        string target = StudioSaveLibrary.FullPath(path);
        using var snapshot = CaptureValidated(target, writeUtf8, afterCapture);
        WriteValidatedAbsolute(target, destination => CopySnapshot(snapshot, destination));
    }

    internal static void CopySnapshot(Stream snapshot, Stream destination)
    {
        snapshot.Position = 0;
        snapshot.CopyTo(destination, 64 * 1024);
    }

    internal static void WriteAtomic(string path, string json)
    {
        ValidateForWrite(json);
        WriteValidatedAbsolute(Path.GetFullPath(ProjectSettings.GlobalizePath(path)), json);
    }

    internal static void ValidateForWrite(string json)
    {
        // Keep full payload validation on the scene thread; it may use Godot-backed catalogs.
        using var doc = JsonDocument.Parse(json);
        ValidateSavedRegions(doc.RootElement, out _, out _);
    }

    // Only for already validated JSON, using a path resolved on the scene thread.
    internal static void WriteValidatedAbsolute(string target, string json) =>
        WriteAbsolute(target, stream => SavePayload.Write(stream, json));

    internal static void WriteValidatedAbsolute(string target, Action<Stream> writeUtf8) =>
        WriteAbsolute(target, stream => SavePayload.Write(stream, writeUtf8));

    private static void WriteAbsolute(string target, Action<Stream> writePayload)
    {
        string temp = Path.Combine(Path.GetDirectoryName(target), Path.GetRandomFileName() + ".tmp");
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.None))
            {
                created = true;
                writePayload(stream);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, target, overwrite: true); // same directory, also works for the first save
            created = false;
        }
        finally
        {
            if (created) File.Delete(temp);
        }
    }

    // Holds the compact load root and the original raw snapshot only while validation/load needs it.
    internal sealed class LoadData : IDisposable
    {
        private const int MaxReusableBytes = 128 * 1024 * 1024;
        private static byte[] spare;
        private byte[] leased;
        private readonly JsonDocument document;
        private readonly FileStream scratch;
        internal Func<IndustryCampaignData> DecodeCampaign { get; }
        internal Func<TalentMarket> DecodeRecruitment { get; init; }
        internal JsonElement OriginalRoot => document.RootElement;
        internal JsonElement RootElement { get; set; }
        internal LoadData(JsonDocument document, FileStream scratch = null, Func<IndustryCampaignData> decodeCampaign = null)
        {
            this.document = document;
            this.scratch = scratch;
            DecodeCampaign = decodeCampaign;
            RootElement = document.RootElement;
        }
        internal JsonDocument ReadOriginal()
        {
            if (scratch == null || DecodeCampaign == null) return null;
            scratch.Position = 0;
            return SavePayload.ReadDocument(scratch);
        }
        internal static LoadData ParseCompact(FileStream compact, FileStream owner, Func<IndustryCampaignData> decode, Func<TalentMarket> recruitment)
        {
            // Only pool internally produced, uncompressed roots. Never share a live document.
            if (compact.Length is < 8388608 or > 268435456 || compact.Length > SavePayload.MaxPayloadBytes)
                return new(SavePayload.ReadDocument(compact), owner, decode) { DecodeRecruitment = recruitment };
            int length = checked((int)compact.Length);
            var bytes = System.Threading.Interlocked.Exchange(ref spare, null);
            bool reused = bytes != null && bytes.Length >= length;
            if (!reused)
            {
                const int step = 32 * 1024 * 1024;
                int capacity = length > MaxReusableBytes ? length : (length + step - 1) & -step;
                bytes = GC.AllocateUninitializedArray<byte>(capacity);
            }
            compact.ReadExactly(bytes.AsSpan(0, length));
            if (!System.Text.Unicode.Utf8.IsValid(bytes.AsSpan(0, length)))
                throw new InvalidDataException("Invalid UTF-8 in save payload.");
#if DEBUG
            if (StudioSaveLibrary.MeasureRecoverySave) GD.Print($"ROOT BUFFER length={length} capacity={bytes.Length} reused={reused}");
#endif
            return new(JsonDocument.Parse(bytes.AsMemory(0, length)), owner, decode) { leased = bytes, DecodeRecruitment = recruitment };
        }

        public void Dispose()
        {
            document.Dispose();
            scratch?.Dispose();
            var bytes = System.Threading.Interlocked.Exchange(ref leased, null);
            // Do not retain a large root between months; it inflates the next save peak.
            if (bytes is { Length: <= MaxReusableBytes })
                System.Threading.Interlocked.CompareExchange(ref spare, bytes, null);
        }
    }

    private static LoadData OpenCandidate(string path, bool splitRecruitment = false)
    {
        if (StudioSaveLibrary.IsIronmanPath(path)) return new(Read(path));
        string fullPath = StudioSaveLibrary.FullPath(path);
        string folder = Path.GetDirectoryName(fullPath);
        using var source = OpenSave(fullPath);
        var scratch = OpenScratch(folder);
        try
        {
            var members = ReadIndexedSnapshot(source, scratch, CandidateIndex);
            var candidate = ReadCandidate(scratch, folder, members, takeOwnership: true, splitRecruitment: splitRecruitment);
            if (StudioSaveLibrary.B10IsAcquisitionCheckpoint(path) && GameManager.B10AcquisitionCheckpointFor(candidate.RootElement) != path)
            {
                candidate.Dispose();
                throw new InvalidDataException("Acquisition checkpoint belongs to a different career");
            }
            return candidate;
        }
        catch { scratch.Dispose(); throw; }
    }

    private static LoadData ReadCandidate(FileStream scratch, string folder)
    {
        if (scratch.Length > SavePayload.MaxPayloadBytes)
            throw new InvalidDataException("Save payload exceeds the UTF-8 size limit.");
        scratch.Position = 0;
#if DEBUG
        var scan = System.Diagnostics.Stopwatch.StartNew();
#endif
        var members = SavePayload.IndexObject(scratch, CandidateIndex, native: true);
#if DEBUG
        if (StudioSaveLibrary.MeasureRecoverySave) GD.Print($"SAVE INDEX ms={scan.ElapsedMilliseconds}");
        VerifySaveIndex(scratch, CandidateIndex, members, "capture");
#endif
        return ReadCandidate(scratch, folder, members);
    }

    private static LoadData ReadCandidate(FileStream scratch, string folder, List<SavePayload.Member> members, bool takeOwnership = false, bool splitRecruitment = false)
    {
        var campaign = Find(members, "industryCampaign");
        // Legacy region and pre-kernel migration code requires the complete source JSON.
        if (Find(members, "simulationRegionsVersion") == null || campaign is not { Children: { } industry, Value: var range } ||
            members.FindIndex(member => member.Name == "industryCampaign") !=
                members.FindLastIndex(member => member.Name == "industryCampaign") ||
            Find(industry, "Kernel") is not { Value.Kind: JsonTokenType.StartObject })
        {
            scratch.Position = 0;
            return new(SavePayload.ReadDocument(scratch), takeOwnership ? scratch : null);
        }
#if DEBUG
        if (!takeOwnership && System.Environment.GetEnvironmentVariable("GDT_MARKET_PHASE_TRACE") == "1")
        {
            GD.Print($"SAVE SIZE total={scratch.Length} campaign={range.Length}");
            foreach (var field in members) if (field.Value.Length >= 8388608) GD.Print($"SAVE ROOT {field.Name} bytes={field.Value.Length}");
            foreach (var field in industry) if (field.Value.Length >= 8388608) GD.Print($"SAVE INDUSTRY {field.Name} bytes={field.Value.Length}");
            if (Find(industry, "Kernel") is { Children: { } parts })
                foreach (var part in parts) GD.Print($"SAVE KERNEL {part.Name} bytes={part.Value.Length}");
            if (System.Environment.GetEnvironmentVariable("GDT_DM_GROWTH") == "1" &&
                Find(industry, "Kernel") is { Children: { } kernelParts } &&
                Find(kernelParts,"DynamicMarket") is { Value: var dmRange } && dmRange.Kind == JsonTokenType.StartObject)
            {
                void Sizes(SavePayload.Range block, string prefix, int depth) {
                    using var section = new CampusPersistence.Section(scratch.SafeFileHandle, block);
                    foreach (var item in SavePayload.IndexObject(section, new SavePayload.IndexPlan())) {
                        if (item.Value.Length < 200000) continue;
                        GD.Print($"DM SIZE {prefix}{item.Name} bytes={item.Value.Length}");
                        if (depth > 0 && item.Value.Kind == JsonTokenType.StartObject && item.Value.Length > 3000000)
                            Sizes(item.Value with { Offset = block.Offset + item.Value.Offset }, prefix+item.Name+".", depth-1);
                    }
                }
                Sizes(dmRange, "", 2);
            }
        }
#endif
        Func<TalentMarket> recruitment = null;
        using var compact = OpenScratch(folder);
        compact.WriteByte((byte)'{');
        bool first = true;
        foreach (var member in members)
        {
            if ((!takeOwnership || splitRecruitment) && member.Name == "recruitmentMarket" && member.Value.Kind == JsonTokenType.StartObject &&
                members.FindIndex(x => x.Name == member.Name) == members.FindLastIndex(x => x.Name == member.Name))
            {
                var handle = scratch.SafeFileHandle;
                TalentMarket loaded = null;
                recruitment = () =>
                {
                    if (loaded != null) return loaded;
                    using var section = new CampusPersistence.Section(handle, member.Value);
                    var market = TalentMarket.LoadSection(section);
                    if (takeOwnership) loaded = market;
                    return market;
                };
                continue;
            }
            SavePayload.WriteMemberPrefix(compact, member.Name, ref first);
            if (member.Name == "industryCampaign") WriteIndustryIndex(scratch, compact, industry);
            else SavePayload.CopyRange(scratch, compact, member.Value);
        }
        compact.WriteByte((byte)'}');
        compact.Position = 0;
        IndustryCampaignData Decode()
        {
#if DEBUG
            var decodeTime = System.Diagnostics.Stopwatch.StartNew();
#endif
            var decoded = CampusPersistence.ReadCampaign(scratch, range, industry, folder, validatingWrite: !takeOwnership);
#if DEBUG
            if (!takeOwnership && System.Environment.GetEnvironmentVariable("GDT_COMPARE_POLICY_WRITE") == "1" &&
                Find(industry, nameof(IndustryCampaignData.AiResearchPortfolioBook)) is { Value: var policyRange })
            {
                using var section = new CampusPersistence.Section(scratch.SafeFileHandle, policyRange);
                var expected = JsonSerializer.SerializeToUtf8Bytes(decoded.AiResearchPortfolioBook);
                var actual = new byte[checked((int)policyRange.Length)];
                section.ReadExactly(actual);
                if (!expected.AsSpan().SequenceEqual(actual)) throw new InvalidDataException("Policy write mismatch");
                GD.Print($"POLICY WRITE PASS bytes={actual.Length}");
            }
            if (!takeOwnership && StudioSaveLibrary.MeasureRecoverySave) GD.Print($"SAVE DECODE ms={decodeTime.ElapsedMilliseconds}");
#endif
            // Only our own scratch writes can reuse a prior proof. External reads always validate fully.
            if (!takeOwnership && decoded.AnnualHistory is { } history &&
                Find(industry, nameof(IndustryCampaignData.AnnualHistory)) is { Value: var raw })
            {
#if DEBUG
                if (history.WriteValidationDigest != null && System.Environment.GetEnvironmentVariable("GDT_VERIFY_HISTORY_HASH") == "1")
                {
                    using var original = new SavePayload.SegmentStream(scratch, raw.Offset, raw.Length);
                    if (history.WriteValidationDigest != Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(original)))
                        throw new InvalidDataException("Annual digest mismatch");
                    GD.Print($"HISTORY HASH PASS bytes={raw.Length}");
                }
#endif
                if (history.WriteValidationDigest != null) return decoded;
                using var bytes = new SavePayload.SegmentStream(scratch, raw.Offset, raw.Length);
                history.WriteValidationDigest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            }
            return decoded;
        }
        return LoadData.ParseCompact(compact, takeOwnership ? scratch : null, Decode, recruitment);
    }

    private static SavePayload.Member? Find(List<SavePayload.Member> members, string name)
    {
        for (int i = members.Count - 1; i >= 0; i--)
            if (members[i].Name == name) return members[i];
        return null;
    }

    private static void WriteIndustryIndex(Stream source, Stream target, List<SavePayload.Member> members)
    {
        target.WriteByte((byte)'{');
        bool first = true;
        foreach (var member in members)
        {
            // Preserved values and presence markers used by ReadIndustryCampaign and cross-book validation.
            switch (member.Name)
            {
                case "LastMonth": case "Replay": case nameof(IndustryCampaignData.BackgroundFormatVersion):
                    SavePayload.WriteMemberPrefix(target, member.Name, ref first);
                    if (member.Name == "Replay") WriteProjectedValue(source, target, member);
                    else SavePayload.CopyRange(source, target, member.Value);
                    break;
                case "Technology":
                    SavePayload.WriteMemberPrefix(target, member.Name, ref first);
                    // Legacy portfolio conversion reads the complete technology DTO when its own book is absent.
                    if (Find(members, "ResearchPortfolioBook") == null) SavePayload.CopyRange(source, target, member.Value);
                    else WriteProjectedValue(source, target, member);
                    break;
                case "Kernel": case "Hardware":
                    SavePayload.WriteMemberPrefix(target, member.Name, ref first);
                    WriteProjectedValue(source, target, member);
                    break;
                case "ResearchPortfolioBook": case "FirstMarketDeviceSaleMonth": case "MarketDeviceSales":
                case "MarketDeviceHistoryFromMonth": case "Internet": case "InternetMarket":
                case nameof(IndustryCampaignData.Background):
                    SavePayload.WriteMemberPrefix(target, member.Name, ref first);
                    target.Write("null"u8);
                    break;
            }
        }
        target.WriteByte((byte)'}');
    }

    private static void WriteProjectedValue(Stream source, Stream target, SavePayload.Member member)
    {
        if (member.Children == null)
        {
            SavePayload.CopyRange(source, target, member.Value);
            return;
        }

        target.WriteByte((byte)'{');
        bool first = true;
        // The previous property lookups used the last occurrence of a selected child.
        var children = new Dictionary<string, SavePayload.Member>(StringComparer.Ordinal);
        foreach (var child in member.Children) children[child.Name] = child;
        foreach (var child in children.Values)
        {
            SavePayload.WriteMemberPrefix(target, child.Name, ref first);
            WriteProjectedValue(source, target, child);
        }
        target.WriteByte((byte)'}');
    }

    internal static JsonDocument Read(string path)
    {
        if (StudioSaveLibrary.IsIronmanPath(path))
            return JsonDocument.Parse(IronmanJournal.Recover(StudioSaveLibrary.FullPath(path)).Json);
        using var stream = new FileStream(ProjectSettings.GlobalizePath(path), FileMode.Open,
            System.IO.FileAccess.Read, FileShare.Read | FileShare.Delete);
        var doc = SavePayload.ReadDocument(stream);
        if (StudioSaveLibrary.B10IsAcquisitionCheckpoint(path) && GameManager.B10AcquisitionCheckpointFor(doc.RootElement) != path) {
            doc.Dispose();
            throw new InvalidDataException("Acquisition checkpoint belongs to a different career");
        }
        return doc;
    }

    internal static JsonDocument ReadMetadata(string path)
    {
        if (StudioSaveLibrary.IsIronmanPath(path)) return Read(path);
        string fullPath = StudioSaveLibrary.FullPath(path);
        using var source = OpenSave(fullPath);
        var doc = ReadMetadataAbsolute(source, Path.GetDirectoryName(fullPath));
        if (StudioSaveLibrary.B10IsAcquisitionCheckpoint(path) && GameManager.B10AcquisitionCheckpointFor(doc.RootElement) != path)
        {
            doc.Dispose();
            throw new InvalidDataException("Acquisition checkpoint belongs to a different career");
        }
        return doc;
    }

    private static JsonDocument ReadMetadataAbsolute(Stream source, string folder)
    {
        using var scratch = OpenScratch(folder);
        var members = ReadIndexedSnapshot(source, scratch, MetadataIndex);
        using var metadata = new MemoryStream();
        metadata.WriteByte((byte)'{');
        bool first = true;
        foreach (var member in members)
        {
            SavePayload.WriteMemberPrefix(metadata, member.Name, ref first);
            WriteProjectedValue(scratch, metadata, member);
        }
        metadata.WriteByte((byte)'}');
        return JsonDocument.Parse(metadata.GetBuffer().AsMemory(0, checked((int)metadata.Length)));
    }

    // Both operations materialize a large second object graph. Reclaim the previous
    // graph before reserving its replacement on already crowded managed heaps.
    internal static void PrepareLargeSnapshot()
    {
        if (GC.GetTotalMemory(false) < 2500L * 1024 * 1024) return;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    internal static LoadData ReadForLoad(string path, out SavedStudioClock clock, out IndustryCampaignData industry, bool splitRecruitment = false)
    {
        PrepareLargeSnapshot();
#if DEBUG
        long loadTraceStart = TraceLoadStages ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
#endif
        string fullPath = StudioSaveLibrary.FullPath(path);
        var before = CaptureStamp(fullPath);
        var save = OpenCandidate(path, splitRecruitment);
#if DEBUG
        long loadTraceOpened = loadTraceStart != 0 ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        if (loadTraceStart != 0)
            GD.Print($"[LOAD-STAGE] path={path} bytes={before.Length} openCandidate ms={System.Diagnostics.Stopwatch.GetElapsedTime(loadTraceStart, loadTraceOpened).TotalMilliseconds:F1}");
#endif
        try
        {
            save.RootElement = LoadRootCore(save.OriginalRoot, out clock, out industry, save.DecodeCampaign, save.ReadOriginal, save.DecodeRecruitment);
#if DEBUG
            if (loadTraceStart != 0)
                GD.Print($"[LOAD-STAGE] path={path} bytes={before.Length} validate+decode ms={System.Diagnostics.Stopwatch.GetElapsedTime(loadTraceOpened).TotalMilliseconds:F1} total ms={System.Diagnostics.Stopwatch.GetElapsedTime(loadTraceStart).TotalMilliseconds:F1}");
#endif
            // The menu captures its handoff fingerprint after this method returns. Reject a file that
            // was atomically replaced or rewritten while the validated snapshot was being prepared.
            if (CaptureStamp(fullPath) != before) throw new IOException("Save changed while loading");
            return save;
        }
        catch { save.Dispose(); throw; }
    }

    // Version 1 also used the root itself for the slot header.
    private static (SavedStudioClock clock, float money, float debt) ValidateAndReadHeader(JsonElement root, out IndustryCampaignData industry, SavedStudioClock? savedClock = null, Func<IndustryCampaignData> decodeCampaign = null, Func<TalentMarket> recruitment = null)
    {
        // These lists are cleared by the loader. Reject wrong container types before touching live objects.
        foreach (var block in root.EnumerateObject())
        {
            if (block.Name is "employees" or "teams" or "projects" or "completed" or "engines" or "competitors")
            {
                if (block.Value.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException($"Expected array: {block.Name}");
                foreach (var item in block.Value.EnumerateArray())
                    if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"Invalid item: {block.Name}");
            }
        }
        var header = root.TryGetProperty("meta", out var meta) ? meta : root;
        var clock = savedClock ?? SavedStudioClock.Read(root);
        if (header.TryGetProperty("lastWorkMonth", out var lastWorkMonth)) lastWorkMonth.GetInt32();
        float Number(string key, float fallback)
        {
            float n = header.TryGetProperty(key, out var value) ? value.GetSingle() : fallback;
            return float.IsFinite(n) ? n : throw new InvalidDataException($"Invalid save header: {key}");
        }
        if (root.TryGetProperty("__version", out var version)) version.GetInt32();
        Number("Inspiration", 30);
        if (root.TryGetProperty("room", out var room)) RoomManager.ReadCampusPreset(room);
        industry = GameManager.ValidateSavePayload(root, clock, decodeCampaign, recruitment);
        _ = VictoryManager.ReadProgress(root); // Legacy block now validates only live business state.
        _ = IronmanAwardReceipt.Read(root, clock.Month);
        return (clock, Number("Money", 500000), Number("TechDebt", 0));
    }

    internal readonly record struct SaveInspection(bool Valid, bool Draft, string Summary, string Month);

    internal static bool TryGetSummary(string path, out string summary) => Inspect(path, out summary, out _);

    private static bool IsDraftRoot(string path, JsonElement root) =>
        path.StartsWith(StudioSaveLibrary.Folder, StringComparison.Ordinal) &&
        root.TryGetProperty("studioSaveDraft", out var marker) && marker.ValueKind == JsonValueKind.Number &&
        marker.TryGetInt32(out int version) && version == 1 && !root.TryGetProperty("meta", out _);

    // Cheap menu/list probe: the index still validates the complete JSON payload and gzip trailer,
    // but only the header slice is materialized. No campaign decode or region validation happens here.
    internal static SaveInspection InspectSummary(string path)
    {
        bool draft = false;
        string summary = null;
        string month = null;
        try
        {
            // Ironman recovery already owns a journal-specific integrity check; keep its original path.
            if (StudioSaveLibrary.IsIronmanPath(path))
            {
                bool ironmanValid = Inspect(path, out summary, out draft, out month);
                return new(ironmanValid, draft, summary, month);
            }
            using var doc = ReadMetadata(path);
            var root = doc.RootElement;
            if (IsDraftRoot(path, root))
            {
                draft = true;
                summary = Loc.Tr("menu.new_game");
                return new(false, true, summary, null);
            }
            if (IronmanJournal.HasMarker(root))
                throw new InvalidDataException("Open the ironman career directory");
            var savedClock = SavedStudioClock.Read(root);
            ValidateMetadataHeader(root);
            month = StudioSaveLibrary.FormatMonth(savedClock.Calendar, savedClock.Month);
            var (money, debt) = ReadHeaderMoneyDebt(root);
            string date = GameManager.FormatStudioDate(savedClock.Calendar, savedClock.Month, savedClock.Calendar.DayIndex(savedClock.Month, savedClock.Progress));
            summary = Loc.TrF("save.entry_fmt", date, money, debt);
            return new(true, false, summary, month);
        }
        catch (FileNotFoundException) { summary = Loc.Tr("save.empty"); }
        catch (DirectoryNotFoundException) { summary = Loc.Tr("save.empty"); }
        catch (Exception) { summary = Loc.Tr(StudioSaveLibrary.IsIronmanPath(path) ? "ironman.unplayable" : "save.corrupt"); }
        return new(false, draft, summary, month);
    }

    internal static bool TryInspectSummary(string path, out string summary, out bool draft, out string month)
    {
        var inspection = InspectSummary(path);
        summary = inspection.Summary;
        draft = inspection.Draft;
        month = inspection.Month;
        return inspection.Valid;
    }

    private static void ValidateMetadataHeader(JsonElement root)
    {
        ReadFormatVersion(root);
        var header = root.TryGetProperty("meta", out var meta) ? meta : root;
        if (header.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid save header");
        if (header.TryGetProperty("lastWorkMonth", out var lastWorkMonth)) lastWorkMonth.GetInt32();
        foreach (string key in new[] { "Inspiration", "Money", "TechDebt" })
        {
            if (!header.TryGetProperty(key, out var value)) continue;
            float number = value.GetSingle();
            if (!float.IsFinite(number)) throw new InvalidDataException($"Invalid save header: {key}");
        }
        if (root.TryGetProperty("__version", out var version)) version.GetInt32();
    }

    private static (float money, float debt) ReadHeaderMoneyDebt(JsonElement root)
    {
        var header = root.TryGetProperty("meta", out var meta) ? meta : root;
        float Number(string key, float fallback) => header.TryGetProperty(key, out var value) ? value.GetSingle() : fallback;
        return (Number("Money", 500000), Number("TechDebt", 0));
    }

    internal static bool Inspect(string path, out string summary, out bool draft) => Inspect(path, out summary, out draft, out _);

    internal static bool Inspect(string path, out string summary, out bool draft, out string month)
    {
        draft = false;
        month = null;
        try
        {
            using var doc = OpenCandidate(path);
            if (IsDraftRoot(path, doc.RootElement))
            {
                draft = true;
                summary = Loc.Tr("menu.new_game");
                return false;
            }
            if (IronmanJournal.HasMarker(doc.RootElement) && !StudioSaveLibrary.IsIronmanPath(path))
                throw new InvalidDataException("Open the ironman career directory");
            var savedClock = SavedStudioClock.Read(doc.RootElement);
            month = StudioSaveLibrary.FormatMonth(savedClock.Calendar, savedClock.Month);
            ValidateSavedRegions(doc.RootElement, out _, out var header, savedClock, doc.DecodeCampaign);
            var (clock, money, debt) = header;
            string date = GameManager.FormatStudioDate(clock.Calendar, clock.Month, clock.Calendar.DayIndex(clock.Month, clock.Progress));
            summary = Loc.TrF("save.entry_fmt", date, money, debt);
            return true;
        }
        catch (FileNotFoundException) { summary = Loc.Tr("save.empty"); }
        catch (DirectoryNotFoundException) { summary = Loc.Tr("save.empty"); }
        catch (Exception) { summary = Loc.Tr(StudioSaveLibrary.IsIronmanPath(path) ? "ironman.unplayable" : "save.corrupt"); }
        return false;
    }

    internal static JsonElement LoadRoot(JsonElement root, out SavedStudioClock clock, out IndustryCampaignData industry) =>
        LoadRootCore(root, out clock, out industry);

    private static JsonElement LoadRootCore(JsonElement root, out SavedStudioClock clock, out IndustryCampaignData industry,
        Func<IndustryCampaignData> decodeCampaign = null, Func<JsonDocument> readOriginal = null, Func<TalentMarket> recruitment = null)
    {
        var saved = root;
        root = ValidateSavedRegions(root, out industry, out var header, decodeCampaign: decodeCampaign, recruitment: recruitment);
        clock = header.clock;
        if (clock.Calendar.IsIndustry && industry.Replay == null)
        {
            using var original = readOriginal?.Invoke();
            industry.Replay = IndustryReplay.Migrate(CompleteLegacyRoot(original?.RootElement ?? saved));
        }
        return CompleteLegacyRoot(root);
    }

    private static JsonElement ValidateSavedRegions(JsonElement root, out IndustryCampaignData industry,
        out (SavedStudioClock clock, float money, float debt) header, SavedStudioClock? savedClock = null, Func<IndustryCampaignData> decodeCampaign = null, Func<TalentMarket> recruitment = null)
    {
        var clock = savedClock ?? SavedStudioClock.Read(root);
        root = LegacySimulationRegions.Upgrade(root, clock);
        header = ValidateAndReadHeader(root, out industry, clock, decodeCampaign, recruitment);
        if (!DmUnitIntegrationMigration.HasMarketBlock(root))
        {
            // Older saves can predate the entire market block. The synthesized DTO is legacy.
            industry.Kernel.DynamicMarket.Version = DmCoreState.LegacyVersion;
            industry.Kernel.DynamicMarket.UnitRulesVersion = 0;
            industry.Kernel.DynamicMarket.CountryUnits = null;
        }
        return root;
    }

    private static JsonElement CompleteLegacyRoot(JsonElement root)
    {
        bool flat = !root.TryGetProperty("meta", out _);
        bool needsStarterTechs = !root.TryGetProperty("techs", out _) &&
            (!root.TryGetProperty("engines", out var engines) || engines.GetArrayLength() == 0);
        if (!flat && !needsStarterTechs) return root;

        var legacy = JsonObject.Create(root);
        if (flat)
        {
            var meta = new JsonObject();
            foreach (var pair in legacy)
                if (pair.Value is JsonValue) meta[pair.Key] = pair.Value.DeepClone();
            legacy["meta"] = meta;
        }
        if (needsStarterTechs)
            legacy["techs"] = new JsonObject { ["researched"] = new JsonArray(), ["progress"] = new JsonArray() };
        return JsonSerializer.SerializeToElement(legacy);
    }
}
