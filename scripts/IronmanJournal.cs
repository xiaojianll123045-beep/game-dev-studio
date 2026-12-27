using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// The journal owns ordinary .NET data only. No Godot objects cross the save thread boundary.
internal sealed class IronmanJournal(string directory, Action<JsonElement> validate)
{
    private const int Format = 1;
    // 数值稿 §9.2：增量达到体积、条数或时间阈值后重建。
    private const double SizeRatio = .40;
    private const int DeltaLimit = 400, SlowReplayLimit = 200;
    private static readonly TimeSpan MaxBaseAge = TimeSpan.FromMinutes(30);
    private const int TimingLimit = 2000; // 铁人秒级存档设计 §5.1
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal sealed record Snapshot(Dictionary<string, string> Sections, long Tick, string Mods, double CaptureMs);
    internal sealed record Recovery(string Json, bool Interrupted, long Tick, int Limit, string BasePath, Commit Record, string RecordPath, long? SavedAt = null);
    internal sealed record Entry(int Size, string Hash);
    internal sealed record Commit(int Format, long BaseGen, int BaseSize, string BaseHash, long BaseTime,
        long SavedAt, int Limit, List<Entry> Deltas);
    internal sealed record Result(bool Ok, bool Wrote, double CaptureMs, double SerializeMs, double DiskMs, string Error = null, long Tick = -1, long SavedAt = 0);
    private sealed record Baseline(string Path, byte[] Bytes, long Gen, long Tick, Dictionary<string, string> Sections);
    private sealed record LogEntry(string Time, double SnapshotMs, double SerializeMs, double DiskMs, bool Ok);

    private Dictionary<string, string> _saved;
    private Commit _record;
    private string _mods;
    private string _preservedBase, _preservedCommit;
    private int _limit = DeltaLimit;
    private int _timingLines = -1;

    private string At(string name) => Path.Combine(directory, name);
    private static string DeltaName(long gen, int seq) => FormattableString.Invariant($"delta_{gen}_{seq:D4}.json");
    private static bool IsJournalFile(string name)
    {
        if (name is "base.json.old" or "base.json.new" or "commit.prev" or "timing.log") return true;
        if (name.EndsWith(".tmp", StringComparison.Ordinal)) name = name[..^4];
        if (name is "base.json" or "commit.dat" or "meta.json") return true;
        if (!name.StartsWith("delta_", StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.Ordinal) || name.Length < 11) return false;
        var sequence = name.AsSpan(6, name.Length - 11);
        int separator = sequence.IndexOf('_');
        return separator > 0 &&
            long.TryParse(sequence[..separator], NumberStyles.None, CultureInfo.InvariantCulture, out long generation) && generation > 0 &&
            int.TryParse(sequence[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index > 0;
    }

    // The caller stops the active writer and verifies the save-library parent.
    internal static void DeleteDirectory(string directory)
    {
        var info = new DirectoryInfo(directory);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The ironman slot is a directory link.");
        var entries = info.GetFileSystemInfos();
        if (entries.Any(entry => !IsJournalFile(entry.Name) ||
                (entry.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) != 0))
            throw new IOException("The ironman slot contains an unexpected or protected entry.");
        foreach (var entry in entries) File.Delete(entry.FullName);
        Directory.Delete(directory, recursive: false);
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    internal static Dictionary<string, string> Split(JsonElement root) => root.EnumerateObject()
        .ToDictionary(p => p.Name, p => p.Value.GetRawText(), StringComparer.Ordinal);

    internal static bool HasMarker(JsonElement root) =>
        (root.TryGetProperty("meta", out var meta) && meta.ValueKind == JsonValueKind.Object && IsOn(meta)) || IsOn(root);

    private static bool IsOn(JsonElement element) => element.TryGetProperty("ironman", out var flag) &&
        flag.ValueKind == JsonValueKind.Object && flag.TryGetProperty("on", out var on) &&
        on.ValueKind == JsonValueKind.Number && on.TryGetInt32(out int value) && value == 1;

    private static string Group(string name) => name switch
    {
        "meta" or "employees" or "teams" or "projects" or "engines" or "officeComputers" or "studioDesktop" or "replaySimulation" => "A",
        "employeeDepartures" or "projectLinks" or "completed" or "techs" or "loan" or "news" or "studioInbox" or "triggeredEvents"
            or "crisisEvents" or "liveOps" or "achievements" or "competitors" or "rivalPipeline" or "rivalNews" or "aiResearch" => "B",
        _ => "C"
    };

    internal void Resume(Recovery point)
    {
        _record = point.Record;
        _preservedBase = point.BasePath;
        _preservedCommit = point.RecordPath;
        _limit = point.Limit;
        _saved = null; // 读档后的第一份快照重建基线。
    }

    internal Result Save(Snapshot snapshot, bool force)
    {
        var timer = Stopwatch.StartNew();
        double serialization = 0, disk = 0;
        bool wrote = false;
        bool rebuilding = false;
        try
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            bool rebuild = _saved == null || _mods != snapshot.Mods ||
                !string.Equals(_saved.GetValueOrDefault(SaveFileIO.FormatKey), snapshot.Sections.GetValueOrDefault(SaveFileIO.FormatKey), StringComparison.Ordinal) ||
                !string.Equals(_saved.GetValueOrDefault("__version"), snapshot.Sections.GetValueOrDefault("__version"), StringComparison.Ordinal) ||
                _record.Deltas.Count >= _limit || _record.Deltas.Sum(e => (long)e.Size) > _record.BaseSize * SizeRatio ||
                now - _record.BaseTime > MaxBaseAge.TotalMilliseconds;
            rebuilding = rebuild;
            var changed = snapshot.Sections.Where(section => !_saved.TryGetValue(section.Key, out var old) || old != section.Value);
            var updates = rebuild ? null : changed.ToArray();
            var removed = rebuild ? null : _saved.Keys.Where(key => !snapshot.Sections.ContainsKey(key)).ToArray();
            if (!rebuild && updates.Length == 0 && removed.Length == 0 && !force)
                return new Result(true, false, snapshot.CaptureMs, timer.Elapsed.TotalMilliseconds, 0, Tick: snapshot.Tick);

            var next = _record;
            byte[] payload = null;
            string payloadName = null;
            if (rebuild)
            {
                long gen = Math.Max(now, (_record?.BaseGen ?? 0) + 1);
                payload = SnapshotBytes(snapshot, gen);
                payloadName = "base.json";
                next = new Commit(Format, gen, payload.Length, Hash(payload), now, now, _limit, []);
            }
            else if (updates.Length > 0 || removed.Length > 0)
            {
                int seq = _record.Deltas.Count + 1;
                var body = ObjectBytes(writer =>
                {
                    writer.WriteNumber("format", Format);
                    writer.WriteNumber("baseGen", _record.BaseGen);
                    writer.WriteNumber("seq", seq);
                    writer.WriteNumber("prev", seq - 1);
                    writer.WriteNumber("tick", snapshot.Tick);
                    writer.WriteNumber("wallTime", now);
                    writer.WritePropertyName("sections");
                    writer.WriteStartObject();
                    foreach (var group in updates.GroupBy(pair => Group(pair.Key)))
                    {
                        writer.WritePropertyName(group.Key);
                        writer.WriteStartObject();
                        WriteSections(writer, group);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndObject();
                    writer.WritePropertyName("removed");
                    JsonSerializer.Serialize(writer, removed);
                });
                string hash = Hash(body);
                payload = Utf8.GetBytes(Utf8.GetString(body, 0, body.Length - 1) + ",\"hash\":\"" + hash + "\"}");
                payloadName = DeltaName(_record.BaseGen, seq);
                next = _record with { Deltas = [.. _record.Deltas, new Entry(payload.Length, hash)] };
            }
            next = next with { SavedAt = now };
            var commitBytes = JsonSerializer.SerializeToUtf8Bytes(next);
            // Store the display fields with the same commit timestamp. commit.dat remains authoritative.
            using var meta = JsonDocument.Parse(snapshot.Sections["meta"]);
            var metaBytes = JsonSerializer.SerializeToUtf8Bytes(new { ironman = true, generation = next.BaseGen,
                sequence = next.Deltas.Count, savedAt = now, header = meta.RootElement });
            serialization = timer.Elapsed.TotalMilliseconds;
            timer.Restart();

            Directory.CreateDirectory(directory);
            void PublishDisplayCache() => WriteAtomic(At("meta.json"), metaBytes);
            if (payload != null)
            {
                string backup = rebuild && _preservedBase == At("base.json") ? At("base.json.old") : null;
                WriteAtomic(At(payloadName), payload, backup, root =>
                {
                    if (validate != null)
                    {
                        if (rebuild) validate(root);
                        else
                        {
                            using var candidate = JsonDocument.Parse(SnapshotBytes(snapshot, next.BaseGen));
                            validate(candidate.RootElement);
                        }
                    }
                    // Publish the display cache only for a validated candidate, before the commit record.
                    PublishDisplayCache();
                });
                if (backup != null) _preservedBase = backup;
            }
            else PublishDisplayCache();
            string previous = !rebuild || _preservedCommit == At("commit.dat") ? At("commit.prev") : null;
            WriteAtomic(At("commit.dat"), commitBytes, previous);
            _record = next;
            _saved = snapshot.Sections;
            _mods = snapshot.Mods;
            _preservedBase = At("base.json");
            _preservedCommit = At("commit.dat");
            wrote = true;
            disk = timer.Elapsed.TotalMilliseconds;
            if (rebuild)
            {
                _timingLines = -1;
                Clean(next.BaseGen);
            }
            return new Result(true, true, snapshot.CaptureMs, serialization, disk, Tick: snapshot.Tick, SavedAt: now);
        }
        catch (Exception error)
        {
            if (rebuilding) _saved = null;
            disk = serialization > 0 ? timer.Elapsed.TotalMilliseconds : 0;
            return new Result(false, false, snapshot.CaptureMs, serialization, disk, error.Message, snapshot.Tick);
        }
        finally
        {
            if (wrote || disk > 0) TryLog(snapshot.CaptureMs, serialization, disk, wrote);
        }
    }

    private static void WriteAtomic(string target, byte[] bytes, string backup = null, Action<JsonElement> beforePublish = null)
    {
        string temp = target + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, System.IO.FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            var actual = ReadBytes(temp);
            if (!actual.AsSpan().SequenceEqual(bytes)) throw new InvalidDataException("Incomplete ironman write");
            using var doc = JsonDocument.Parse(actual);
            beforePublish?.Invoke(doc.RootElement);
            if (File.Exists(target)) File.Replace(temp, target, backup);
            else File.Move(temp, target);
        }
        finally { TryDelete(temp); }
    }

    private static byte[] ReadBytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static bool FileError(Exception error) => error is IOException or UnauthorizedAccessException or JsonException or
        InvalidOperationException or InvalidDataException or ArgumentException or FormatException or OverflowException or KeyNotFoundException;

    private static T TryRead<T>(Func<T> read) where T : class
    {
        try { return read(); }
        catch (Exception error) when (FileError(error)) { return null; }
    }

    private static Commit ReadCommit(string path)
    {
        var commit = TryRead(() => JsonSerializer.Deserialize<Commit>(ReadBytes(path)));
        return commit is { Format: Format, BaseGen: > 0, BaseSize: > 0, Deltas.Count: <= DeltaLimit } &&
            commit.Limit is DeltaLimit or SlowReplayLimit && commit.Deltas.All(e => e is { Size: > 0, Hash.Length: 64 }) ? commit : null;
    }

    private static Baseline ReadBase(string path) => TryRead(() =>
    {
        var bytes = ReadBytes(path);
        using var document = JsonDocument.Parse(bytes);
        var root = document.RootElement;
        var marker = root.GetProperty("ironman");
        if (!HasMarker(root) || marker.GetProperty("format").GetInt32() != Format) throw new InvalidDataException("Ironman baseline format");
        var sections = Split(root);
        sections.Remove("ironman");
        return new Baseline(path, bytes, marker.GetProperty("baseGen").GetInt64(), marker.GetProperty("saveTick").GetInt64(), sections);
    });

    internal static Recovery Recover(string directory, bool measure = false)
    {
        string basePath = Path.Combine(directory, "base.json"), oldBasePath = basePath + ".old";
        string commitPath = Path.Combine(directory, "commit.dat"), previousPath = Path.Combine(directory, "commit.prev");
        var current = ReadBase(basePath);
        var old = ReadBase(oldBasePath);
        var commit = ReadCommit(commitPath);
        var previous = ReadCommit(previousPath);
        if (current == null && old == null) throw new InvalidDataException("Missing or damaged ironman baseline");

        bool interrupted = false;
        Baseline baseline = null;
        Commit chosen = null;
        string recordPath = null;
        foreach (var pair in new[] { (Record: commit, Path: commitPath), (Record: previous, Path: previousPath) })
        {
            if (pair.Record == null) continue;
            baseline = new[] { current, old }.FirstOrDefault(b => b != null && b.Gen == pair.Record.BaseGen &&
                b.Bytes.Length == pair.Record.BaseSize && Hash(b.Bytes) == pair.Record.BaseHash);
            if (baseline == null) continue;
            chosen = pair.Record;
            recordPath = pair.Path;
            interrupted = recordPath != commitPath || baseline.Path != basePath;
            break;
        }
        if (baseline == null)
        {
            // Without usable records, prefer the latest baseline unless a record proves its bytes are corrupt.
            baseline = new[] { current, old }.FirstOrDefault(b => b != null &&
                !new[] { commit, previous }.Any(r => r != null && r.BaseGen == b.Gen &&
                    (r.BaseSize != b.Bytes.Length || r.BaseHash != Hash(b.Bytes))));
            if (baseline == null) throw new InvalidDataException("Damaged ironman baseline checksum");
            interrupted = File.Exists(commitPath) || File.Exists(previousPath);
        }

        var replay = Stopwatch.StartNew();
        long tick = baseline.Tick;
        long? savedAt = chosen?.BaseTime;
        int count = chosen?.Deltas.Count ?? DeltaLimit;
        int seq = 1;
        for (; seq <= count; seq++)
        {
            string path = Path.Combine(directory, DeltaName(baseline.Gen, seq));
            var expected = chosen?.Deltas[seq - 1];
            var delta = TryRead(() => ReadDelta(path, baseline.Gen, seq, tick, expected));
            if (delta == null)
            {
                interrupted |= expected != null || File.Exists(path);
                break;
            }
            foreach (var key in delta.Removed) baseline.Sections.Remove(key);
            foreach (var pair in delta.Sections) baseline.Sections[pair.Key] = pair.Value;
            tick = delta.Tick;
            savedAt = delta.WallTime;
        }
        var temporary = Directory.EnumerateFiles(directory, "delta_*.json.tmp")
            .Concat(new[] { basePath + ".tmp", commitPath + ".tmp", Path.Combine(directory, "meta.json.tmp") }
                .Where(File.Exists)).ToArray();
        interrupted |= File.Exists(Path.Combine(directory, DeltaName(baseline.Gen, seq))) || temporary.Length > 0;
        // Slot previews are read-only. A measured career load owns the slot and may clear abandoned writes.
        if (measure)
            foreach (var path in temporary) TryDelete(path);
        if (seq > count && chosen != null) savedAt = chosen.SavedAt;
        int limit = chosen?.Limit ?? DeltaLimit;
        if (measure && replay.Elapsed.TotalSeconds > 3) limit = SlowReplayLimit; // 数值稿 §9.2
        var marker = JsonSerializer.Serialize(new { on = 1, baseGen = baseline.Gen, format = Format, saveTick = tick });
        return new Recovery(Utf8.GetString(RootBytes(baseline.Sections.Append(new KeyValuePair<string, string>("ironman", marker)))),
            interrupted, tick, limit, baseline.Path, chosen, recordPath, savedAt);
    }

    private sealed record Delta(long Tick, Dictionary<string, string> Sections, string[] Removed, long WallTime);

    private static Delta ReadDelta(string path, long gen, int seq, long priorTick, Entry expected)
    {
        byte[] bytes = ReadBytes(path);
        const string suffixStart = ",\"hash\":\"";
        int suffixLength = suffixStart.Length + 64 + 2;
        if (bytes.Length <= suffixLength || expected != null && bytes.Length != expected.Size)
            throw new InvalidDataException("Ironman delta size");
        var text = Utf8.GetString(bytes);
        int start = text.Length - suffixLength;
        if (!text.AsSpan(start).StartsWith(suffixStart.AsSpan(), StringComparison.Ordinal)) throw new InvalidDataException("Missing ironman delta hash");
        string hash = text.Substring(start + suffixStart.Length, 64);
        if (Hash(Utf8.GetBytes(text[..start] + "}")) != hash || expected != null && expected.Hash != hash)
            throw new InvalidDataException("Ironman delta checksum");
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        long tick = root.GetProperty("tick").GetInt64();
        if (root.GetProperty("format").GetInt32() != Format || root.GetProperty("baseGen").GetInt64() != gen ||
            root.GetProperty("seq").GetInt32() != seq || root.GetProperty("prev").GetInt32() != seq - 1 || tick < priorTick)
            throw new InvalidDataException("Ironman delta chain");
        var sections = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in root.GetProperty("sections").EnumerateObject())
            foreach (var pair in group.Value.EnumerateObject())
            {
                if (Group(pair.Name) != group.Name || pair.Name == "ironman") throw new InvalidDataException("Unexpected ironman section");
                sections.Add(pair.Name, pair.Value.GetRawText());
            }
        string[] removed = root.GetProperty("removed").EnumerateArray().Select(v => v.GetString()).ToArray();
        if (removed.Any(key => key is null or "meta" or "__version" or SaveFileIO.FormatKey or "ironman")) throw new InvalidDataException("Required ironman section removed");
        return new Delta(tick, sections, removed, root.GetProperty("wallTime").GetInt64());
    }

    private static byte[] SnapshotBytes(Snapshot snapshot, long generation)
    {
        var marker = JsonSerializer.Serialize(new { on = 1, baseGen = generation, format = Format, saveTick = snapshot.Tick });
        return RootBytes(snapshot.Sections.Append(new KeyValuePair<string, string>("ironman", marker)));
    }

    private static byte[] RootBytes(IEnumerable<KeyValuePair<string, string>> sections) => ObjectBytes(writer => WriteSections(writer, sections));
    private static void WriteSections(Utf8JsonWriter writer, IEnumerable<KeyValuePair<string, string>> sections)
    {
        foreach (var pair in sections)
        {
            writer.WritePropertyName(pair.Key);
            writer.WriteRawValue(pair.Value, skipInputValidation: true);
        }
    }

    private static byte[] ObjectBytes(Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            body(writer);
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }

    private void Clean(long gen)
    {
        try
        {
            string prefix = FormattableString.Invariant($"delta_{gen}_");
            foreach (string path in Directory.EnumerateFiles(directory))
            {
                string name = Path.GetFileName(path);
                if (name.EndsWith(".tmp", StringComparison.Ordinal) || name == "base.json.new" ||
                    name.StartsWith("delta_", StringComparison.Ordinal) && !name.StartsWith(prefix, StringComparison.Ordinal)) TryDelete(path);
            }
        }
        catch (Exception error) when (FileError(error)) { }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (FileError(error)) { }
    }

    private void TryLog(double capture, double serialize, double disk, bool ok)
    {
        try
        {
            string path = At("timing.log");
            string header = FormattableString.Invariant($"baseBytes={_record?.BaseSize ?? 0} replayLimit={_limit}");
            if (_timingLines < 0)
            {
                var lines = File.Exists(path) ? File.ReadLines(path).Skip(1).TakeLast(TimingLimit - 2).ToArray() : [];
                File.WriteAllLines(path, new[] { header }.Concat(lines), Utf8);
                _timingLines = lines.Length + 1;
            }
            if (_timingLines >= TimingLimit)
            {
                var lines = File.ReadLines(path).Skip(1).TakeLast(TimingLimit - 2).ToArray();
                File.WriteAllLines(path, new[] { header }.Concat(lines), Utf8);
                _timingLines = lines.Length + 1;
            }
            var entry = new LogEntry(DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture), capture, serialize, disk, ok);
            File.AppendAllText(path, JsonSerializer.Serialize(entry) + "\n", Utf8);
            _timingLines++;
        }
        catch (Exception error) when (FileError(error)) { }
    }
}
