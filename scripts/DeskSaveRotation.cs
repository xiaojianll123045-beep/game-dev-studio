using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class DeskSaveRotation
{
    private const string HistorySlot = "uiPreviousRecoverySlot";

    private static FileStream LockLatest(string path) => new(path + ".lock", FileMode.OpenOrCreate,
        System.IO.FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);

    internal static void Delete(string path, string latest)
    {
        using var guard = LockLatest(latest);
        File.Delete(path);
    }

    // The latest file and its previous generation are committed by the same filesystem replacement.
    // Store the ring position inside that commit so identical file timestamps cannot lose a generation.
    internal static void WriteValidated(string json, string latest, string second, string third)
    {
        using var guard = LockLatest(latest);
        if (!File.Exists(latest)) { SaveFileIO.WriteValidatedAbsolute(latest, json); return; }
        int previousSlot = PreviousSlot(latest, out bool intact);
        if (!intact) { SaveFileIO.WriteValidatedAbsolute(latest, json); return; }
        int nextSlot = NextSlot(second, third, previousSlot);
        var snapshot = JsonNode.Parse(json).AsObject();
        snapshot[HistorySlot] = nextSlot;
        Replace(latest, second, third, nextSlot, staged => SaveFileIO.WriteValidatedAbsolute(staged, snapshot.ToJsonString()));
    }

    internal static void StageAndValidate(FileStream snapshot, string[] targets, Action validate)
    {
        string latest = targets[0], second = targets[1], third = targets[2];
        using var guard = LockLatest(latest);
        snapshot.Flush();
        long length = snapshot.Length;
        var handle = snapshot.SafeFileHandle;
        string staged = Path.Combine(Path.GetDirectoryName(latest), Path.GetRandomFileName());
        int slot = 0;
#if DEBUG
        if (StudioSaveLibrary.MeasureRecoverySave) Godot.GD.Print("STAGE START");
#endif
        try
        {
            var compress = System.Threading.Tasks.Task.Run(() =>
            {
                if (File.Exists(latest))
                {
                    int previous = PreviousSlot(latest, out bool intact);
                    if (intact) slot = NextSlot(second, third, previous);
                }
                SaveFileIO.WriteValidatedAbsolute(staged, destination =>
                {
                    using var content = new CampusPersistence.Section(handle, new(0, slot == 0 ? length : length - 1, JsonTokenType.StartObject));
                    content.CopyTo(destination, 65536);
                    if (slot == 0) return;
                    ReadOnlySpan<byte> marker = slot == 1 ? ",\"uiPreviousRecoverySlot\":1}"u8 : ",\"uiPreviousRecoverySlot\":2}"u8;
                    if (length - 1 + marker.Length > SavePayload.MaxPayloadBytes) throw new InvalidDataException("Rotated payload too large");
                    Span<byte> last = stackalloc byte[1];
                    if (RandomAccess.Read(handle, last, length - 1) != 1 || last[0] != (byte)'}') throw new InvalidDataException("Invalid snapshot terminator");
                    destination.Write(marker);
                });
            });
            try { validate(); }
            finally { compress.GetAwaiter().GetResult(); }
            if (slot == 0) File.Move(staged, latest, overwrite: true);
            else File.Replace(staged, latest, slot == 1 ? second : third);
        }
        finally { if (File.Exists(staged)) File.Delete(staged); }
    }

    internal static void WriteValidated(FileStream snapshot, string latest, string second, string third)
    {
        using var guard = LockLatest(latest);
        int previousSlot = 0;
        bool intact = false;
        if (File.Exists(latest)) previousSlot = PreviousSlot(latest, out intact);
        if (!intact)
        {
            SaveFileIO.WriteValidatedAbsolute(latest, destination => SaveFileIO.CopySnapshot(snapshot, destination));
            return;
        }
        int nextSlot = NextSlot(second, third, previousSlot);
        Replace(latest, second, third, nextSlot, staged => SaveFileIO.WriteValidatedAbsolute(staged, destination =>
        {
            ReadOnlySpan<byte> marker = nextSlot == 1 ? ",\"uiPreviousRecoverySlot\":1}"u8 : ",\"uiPreviousRecoverySlot\":2}"u8;
            if (snapshot.Length - 1 + marker.Length > SavePayload.MaxPayloadBytes)
                throw new InvalidDataException("Save payload exceeds the UTF-8 size limit after rotation marker");
            // Capture writes the root terminator as its final byte. Keep the ring marker in the same atomic commit.
            snapshot.Position = snapshot.Length - 1;
            if (snapshot.ReadByte() != (byte)'}') throw new InvalidDataException("Unexpected end of save snapshot");
            using var content = new SavePayload.SegmentStream(snapshot, 0, snapshot.Length - 1);
            content.CopyTo(destination, 64 * 1024);
            destination.Write(marker);
        }));
    }

    private static int PreviousSlot(string latest, out bool intact)
    {
        intact = false;
        int previousSlot = 0;
        try
        {
            using var stream = new FileStream(latest, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read | FileShare.Delete);
#if DEBUG
            bool compare = Environment.GetEnvironmentVariable("GDT_COMPARE_ROTATION") == "1" && SteamManager.QaIsolationActive;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            previousSlot = SavePayload.ReadRootInt32(stream, HistorySlot);
#if DEBUG
            if (compare)
            {
                double nativeMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                stream.Position = 0;
                start = System.Diagnostics.Stopwatch.GetTimestamp();
                int managed = SavePayload.ReadRootInt32(stream, HistorySlot, native: false);
                double managedMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (managed != previousSlot) throw new InvalidOperationException("Rotation scanner mismatch");
                Godot.GD.Print($"ROTATION MATCH native={DmExposureDecision.ScanSave != null} slot={managed} bytes={stream.Length} nativeMs={nativeMs:F1} managedMs={managedMs:F1}");
            }
#endif
            intact = true;
        }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            // Preserve both good historical slots when the latest file is damaged.
        }
        return previousSlot;
    }

    private static int NextSlot(string second, string third, int previousSlot) =>
        !File.Exists(second) ? 1 : !File.Exists(third) ? 2 : previousSlot == 1 ? 2 : 1;

    private static void Replace(string latest, string second, string third, int nextSlot, Action<string> write)
    {
        string staged = Path.Combine(Path.GetDirectoryName(latest), Path.GetRandomFileName());
        try
        {
            write(staged);
            File.Replace(staged, latest, nextSlot == 1 ? second : third);
        }
        finally { if (File.Exists(staged)) File.Delete(staged); }
    }
}
