using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using IOFile = System.IO.File;

internal static partial class StudioSaveLibrary
{
    internal const string Folder = "user://studios/";
    internal static string ActivePath { get; set; }
    internal static readonly Dictionary<string, long> LastOpened = new();
    // Full validation is deliberately lazy for the picker. A candidate that failed that one full read is marked
    // unreadable for the rest of this menu visit; replacing the file invalidates the mark, and StartMenu clears it.
    private static readonly Dictionary<string, (long Length, long Ticks)> Rejected = new(StringComparer.OrdinalIgnoreCase);
    internal static string AutoName = "";
    internal sealed record Entry(string Path, string Name, int Slot, long Time, bool Draft, bool Valid, string Summary, string Month);

    private sealed record Candidate(string Path, string Name, int Slot, long Modified, long Opened, int RecoveryIndex)
    {
        internal long Time => Math.Max(Modified, Opened);
    }

    internal static string[] RecoveryPaths()
    {
        string latest = GlobalSettings.GetAutoSavePath();
        return [latest, latest.Insert(latest.Length - 5, ".2"), latest.Insert(latest.Length - 5, ".3")];
    }
    internal static string FullPath(string path) => Path.GetFullPath(ProjectSettings.GlobalizePath(path));
    internal static bool IsRecovery(string path) => path != null && RecoveryPaths().Any(p =>
        string.Equals(FullPath(p), FullPath(path), StringComparison.OrdinalIgnoreCase));

    private sealed record RecoveryWrite(FileStream Snapshot, string[] Paths, string[] Targets, Action OnCommitted);
    // Only the scene thread owns queue state and publishes completions. The worker owns the validated snapshot and absolute paths.
    private static RecoveryWrite _recoveryInFlight, _recoveryQueued;
    private static Task _recoveryTask;
    internal static bool RecoveryWritePending => _recoveryTask != null;

    private static string[] CheckRecoveryTargets(string[] recovery)
    {
        var targets = recovery.Select(FullPath).ToArray();
        if (ActivePath != null && targets.Contains(FullPath(ActivePath), StringComparer.OrdinalIgnoreCase))
            throw new IOException("Recovery path collides with the working file.");
        return targets;
    }

    internal static void WriteRecovery(string json)
    {
        DrainRecoveryWrites();
        var recovery = RecoveryPaths();
        var targets = CheckRecoveryTargets(recovery);
        SaveFileIO.ValidateForWrite(json);
        DeskSaveRotation.WriteValidated(json, targets[0], targets[1], targets[2]);
        ClearRecoveryHistory(recovery);
    }

    internal static void WriteRecovery(Action<Stream> capture, Action afterCapture = null)
    {
        DrainRecoveryWrites();
        var recovery = RecoveryPaths();
        var targets = CheckRecoveryTargets(recovery);
        bool stage = System.Environment.ProcessorCount >= 4;
        using var snapshot = SaveFileIO.CaptureValidated(targets[0], capture, afterCapture, rotationTargets: stage ? targets : null);
        if (!stage) DeskSaveRotation.WriteValidated(snapshot, targets[0], targets[1], targets[2]);
        ClearRecoveryHistory(recovery);
    }

#if DEBUG
    // Latest automatic save sample; enabled and read by the scene-thread performance probe only.
    internal static bool MeasureRecoverySave { get; set; }
    internal static Action<string> RecoveryWriteCompleted { get; set; }
    internal static bool MeasuringRecoveryValidation { get; private set; }
    internal static double RecoveryBuildMs { get; set; }
    internal static double RecoveryValidateMs { get; private set; }
    internal static double RecoveryWorldTechDecodeMs { get; set; }
    internal static double RecoveryWorldTechReadMs { get; set; }
    internal static double RecoveryCampaignJoinMs { get; set; }
    internal static double RecoveryCampaignReadMs { get; set; }
#endif

    internal static void QueueRecoveryWrite(string path, Action<Stream> capture, Action onCommitted)
    {
        if (GlobalSettings.MultiplayerCareerSaves) throw new InvalidOperationException("Multiplayer recovery must remain synchronous.");
        var recovery = RecoveryPaths();
        if (!SamePath(path, recovery[0])) throw new IOException("Recovery path changed during snapshot capture.");
        var targets = CheckRecoveryTargets(recovery);
        bool stage = _recoveryTask == null && System.Environment.ProcessorCount >= 4;
        var snapshot = SaveFileIO.CaptureValidated(targets[0], capture,
            () => { if (!SamePath(path, RecoveryPaths()[0])) throw new IOException("Recovery path changed during snapshot capture."); },
            MeasureValidation, stage ? targets : null);
        if (stage)
        {
            snapshot.Dispose();
            _recoveryInFlight = new RecoveryWrite(snapshot, recovery, targets, onCommitted);
            _recoveryTask = Task.CompletedTask;
            return;
        }
        try
        {
            // A path change is a boundary: finish the original ring before scheduling a different one.
            if (_recoveryInFlight != null && !string.Equals(_recoveryInFlight.Targets[0], targets[0], StringComparison.OrdinalIgnoreCase))
                DrainRecoveryWrites();
            PumpRecoveryWrites();
            var write = new RecoveryWrite(snapshot, recovery, targets, onCommitted);
            if (_recoveryTask == null) StartRecoveryWrite(write);
            else
            {
                _recoveryQueued?.Snapshot.Dispose();
                _recoveryQueued = write;
            }
        }
        catch { snapshot.Dispose(); throw; }
    }

    internal static void MeasureValidation(Action validate)
    {
#if DEBUG
        if (MeasureRecoverySave)
        {
            RecoveryWorldTechDecodeMs = RecoveryWorldTechReadMs = 0;
            RecoveryCampaignJoinMs = RecoveryCampaignReadMs = 0;
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            long initialPeak = process.PeakWorkingSet64;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            MeasuringRecoveryValidation = true;
            try { validate(); }
            finally
            {
                MeasuringRecoveryValidation = false;
                RecoveryValidateMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                process.Refresh();
                Godot.GD.Print($"SAVE MEMORY preValidation={initialPeak} postValidation={process.PeakWorkingSet64} rss={process.WorkingSet64}");
            }
        }
        else
#endif
            validate();
    }

    private static void StartRecoveryWrite(RecoveryWrite write)
    {
        var snapshot = write.Snapshot;
        string latest = write.Targets[0], second = write.Targets[1], third = write.Targets[2];
        _recoveryTask = Task.Run(() =>
        {
            using (snapshot) DeskSaveRotation.WriteValidated(snapshot, latest, second, third);
        });
        _recoveryInFlight = write;
    }

    internal static void PumpRecoveryWrites()
    {
        if (_recoveryTask is { IsCompleted: true }) FinishRecoveryWrite();
    }

    internal static void DrainRecoveryWrites()
    {
        // Boundary only (manual save, load, delete or leave), never the ordinary frame path.
        // The worker does not marshal any continuations to this thread, so waiting here cannot deadlock it.
        while (_recoveryTask != null) FinishRecoveryWrite();
    }

    private static void FinishRecoveryWrite()
    {
        var finished = _recoveryInFlight;
        try
        {
            _recoveryTask.GetAwaiter().GetResult();
            ClearRecoveryHistory(finished.Paths);
            finished.OnCommitted?.Invoke();
#if DEBUG
            RecoveryWriteCompleted?.Invoke(finished.Paths[0]);
#endif
        }
        catch (Exception ex) { GD.PrintErr($"[SAVE] {finished.Paths[0]}: {ex.Message}"); }
        finally
        {
            _recoveryInFlight = null;
            _recoveryTask = null;
            if (_recoveryQueued is { } queued)
            {
                _recoveryQueued = null;
                StartRecoveryWrite(queued);
            }
        }
    }

    private static void ClearRecoveryHistory(string[] recovery)
    {
        // Rotation can replace any recovery path with a different snapshot.
        bool clearedOpenHistory = false;
        foreach (var path in recovery) clearedOpenHistory |= LastOpened.Remove(path);
        if (clearedOpenHistory) GlobalSettings.Save();
    }

    internal static bool SamePath(string left, string right) => left != null && right != null &&
        string.Equals(FullPath(left), FullPath(right), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    internal static void ClearRejected() => Rejected.Clear();

    internal static void MarkUnreadable(string path)
    {
        if (path == null || IsIronmanPath(path)) return;
        try
        {
            string full = FullPath(path);
            var file = new FileInfo(full);
            if (file.Exists) Rejected[full] = (file.Length, file.LastWriteTimeUtc.Ticks);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
    }

    private static bool IsRejected(string path)
    {
        if (path == null) return false;
        try
        {
            string full = FullPath(path);
            if (!Rejected.TryGetValue(full, out var stamp)) return false;
            var file = new FileInfo(full);
            if (file.Exists && file.Length == stamp.Length && file.LastWriteTimeUtc.Ticks == stamp.Ticks) return true;
            Rejected.Remove(full);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return false;
    }

    internal static string FormatMonth(StudioCalendar calendar, int month) =>
        Loc.TrF("interface.save.career_month", calendar.YearAt(month), month % 12 + 1);

    internal static Entry Find(string path)
    {
        if (path == null) return null;
        var candidate = Files().FirstOrDefault(file => SamePath(file.Path, path));
        return candidate == null ? null : Inspect(candidate);
    }

    internal static void Delete(Entry entry)
    {
        DrainRecoveryWrites();
        if (!Files().Any(file => file.Path == entry.Path && file.Slot == entry.Slot)) throw new FileNotFoundException();
        string target = FullPath(entry.Path);
        if (SamePath(entry.Path, "user://settings_dev.json")) throw new IOException("The target is the settings file.");
        if (entry.Path.StartsWith(Folder, StringComparison.Ordinal) &&
            (IOFile.GetAttributes(FullPath(Folder)) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The save library is a directory link.");
        B10DeleteRelatedCheckpoint(entry.Path);
        if (IsIronmanPath(entry.Path)) IronmanJournal.DeleteDirectory(target);
        else if (entry.Slot == 0) DeskSaveRotation.Delete(target, FullPath(RecoveryPaths()[0]));
        else IOFile.Delete(target);
        LastOpened.Remove(entry.Path);
        if (SamePath(ActivePath, entry.Path)) ActivePath = null;
        if (!GlobalSettings.MultiplayerCareerSaves && (entry.Slot != 0 || SamePath(entry.Path, RecoveryPaths()[0])))
            GlobalSettings.ForgetPlayedSave(entry.Path, entry.Slot);
        GlobalSettings.Save();
    }

    private static IEnumerable<Candidate> LegacyFiles()
    {
        var recovery = RecoveryPaths();
        for (int i = 0; i < recovery.Length; i++)
        {
            if (!Godot.FileAccess.FileExists(recovery[i])) continue;
            string name = string.IsNullOrEmpty(AutoName) ? Loc.Tr("set.autosave_slot") : AutoName;
            yield return Describe(recovery[i], i == 0 ? name : $"{name} ({i + 1})", 0, i);
        }
        for (int slot = 1; slot <= 5; slot++)
        {
            var path = GlobalSettings.GetSlotReadPath(slot);
            if (Godot.FileAccess.FileExists(path)) yield return Describe(path, GlobalSettings.GetSaveSlotName(slot), slot);
        }
    }

    private static Candidate Describe(string path, string name, int slot, int recoveryIndex = -1)
    {
        string target = FullPath(path);
        long modified = IsIronmanPath(path) ? Directory.GetLastWriteTimeUtc(target).Ticks : IOFile.GetLastWriteTimeUtc(target).Ticks;
        return new Candidate(path, name, slot, modified, LastOpened.GetValueOrDefault(path), recoveryIndex);
    }

    private static IEnumerable<Candidate> Files()
    {
        if (GlobalSettings.MultiplayerCareerSaves) return LegacyFiles().Concat(StudioMultiplayer.HostHandoffSaves()
                .Select(path => Describe(path, Path.GetFileNameWithoutExtension(path), -1)))
            .OrderByDescending(file => file.Time);
        var named = DirAccess.DirExistsAbsolute(Folder) ? DirAccess.GetFilesAt(Folder) : Array.Empty<string>();
        var ironman = DirAccess.DirExistsAbsolute(Folder) ? DirAccess.GetDirectoriesAt(Folder) : Array.Empty<string>();
        return LegacyFiles().Concat(ironman.Where(name => IsIronmanPath(Folder + name))
                .Select(name => Describe(Folder + name, name[IronmanPrefix.Length..], -1)))
            .Concat(named.Where(file => file.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                .Select(file => Describe(Folder + file, Path.GetFileNameWithoutExtension(file), -1)))
            .Concat(named.Select(file => Folder + file).Where(B10IsAcquisitionCheckpoint)
                .Select(path => Describe(path, B10AcquisitionSaveName(path), -1)))
            .OrderByDescending(file => file.Time).ThenBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(file => file.Path, StringComparer.Ordinal);
    }

    internal static List<Entry> List() => Files().Select(Inspect).ToList();

    private static Entry Inspect(Candidate file)
    {
        if (IsRejected(file.Path))
        {
            string rejected = Loc.Tr(IsIronmanPath(file.Path) ? "ironman.unplayable" : "save.corrupt");
            return new Entry(file.Path, file.Name, file.Slot, file.Time, false, false, rejected, null);
        }
        // The picker lists every candidate. Only parse the metadata header here; the chosen
        // career is fully validated once by SaveFileIO.ReadForLoad before it is opened.
        bool valid = SaveFileIO.TryInspectSummary(file.Path, out string summary, out bool draft, out string month);
        if (IsIronmanPath(file.Path)) summary = Loc.TrF("ironman.entry", summary);
        return new Entry(file.Path, file.Name, file.Slot, file.Time, draft, valid, summary, month);
    }

    private static string LatestAcquisitionCheckpoint()
    {
        if (GlobalSettings.MultiplayerCareerSaves || !DirAccess.DirExistsAbsolute(Folder)) return null;
        return DirAccess.GetFilesAt(Folder)
            .Select(file => Folder + file).Where(B10IsAcquisitionCheckpoint)
            .Select(path => Describe(path, "", -1))
            .OrderByDescending(file => file.Time).Select(file => file.Path)
            .FirstOrDefault(path => !IsRejected(path) && SaveFileIO.TryInspectSummary(path, out _, out _, out _));
    }

    internal static string FindLatestPlayable() => FindLatestPlayable(path => SaveFileIO.TryInspectSummary(path, out _, out _, out _));

    private static Candidate[] OrderedPlayableCandidates(out string named, out bool pinnedIronman)
    {
        var candidates = Files().ToArray();
        // Lambdas/local functions cannot capture an out parameter; snapshot it into a normal local first.
        string namedPath = GlobalSettings.LastNamedSave;
        named = namedPath;
        pinnedIronman = false;
        if (IsIronmanPath(namedPath) && candidates.Any(file => file.Path == namedPath))
        {
            pinnedIronman = true;
            return new[] { candidates.First(file => file.Path == namedPath) };
        }

        var latest = candidates.FirstOrDefault(file => file.RecoveryIndex == 0);
        long RecoveryTime(Candidate file) => file.RecoveryIndex > 0 && latest != null
            ? Math.Min(file.Modified, latest.Modified) : file.Modified;
        var openedRecovery = candidates.Where(file => file.RecoveryIndex > 0 && file.Opened > 0 &&
                file.Opened >= file.Modified && (latest == null || file.Opened > latest.Time))
            .MaxBy(file => file.Opened);
        int previousIndex = 0;
        var backups = candidates.Where(file => file.RecoveryIndex > 0).ToArray();
        if (latest != null && backups.Length == 2 && RecoveryTime(backups[0]) == RecoveryTime(backups[1]))
            previousIndex = PreviousRecoveryIndex(latest.Path);

        int Preference(Candidate file)
        {
            if (namedPath.Length > 0) return file.Path == namedPath ? 2 : 0;
            if (file.Slot < 0 || file.Slot != GlobalSettings.LastPlayedSlot) return 0;
            if (file == openedRecovery) return 3;
            return file.RecoveryIndex <= 0 ? 2 : 0;
        }

        return candidates.Where(file => !B10IsAcquisitionCheckpoint(file.Path) || file.Path == namedPath)
            .OrderByDescending(Preference)
            .ThenByDescending(RecoveryTime)
            .ThenBy(file => file.RecoveryIndex == 0 ? 0 : previousIndex != 0 && file.RecoveryIndex == previousIndex ? 1 : 2)
            .ToArray();
    }

    internal static string FindLatestPlayable(Func<string, bool> accept)
    {
        var ordered = OrderedPlayableCandidates(out _, out bool pinnedIronman);
        if (pinnedIronman) return ordered[0].Path; // Continue must surface a broken active ironman career.
        foreach (var file in ordered)
            if (!IsRejected(file.Path) && accept(file.Path)) return file.Path;
        return LatestAcquisitionCheckpoint();
    }

    // Continue preference order, including the acquisition-checkpoint fallback at the end. The caller tries
    // each path with one full SaveFileIO.ReadForLoad and stops at the first valid career, so a corrupt newest
    // save still falls back to older saves and recovery backups exactly as the former accept loop did.
    internal static string[] PlayableCandidatePaths(out bool pinnedIronman)
    {
        var ordered = OrderedPlayableCandidates(out _, out pinnedIronman);
        if (pinnedIronman) return new[] { ordered[0].Path };
        var paths = ordered.Select(file => file.Path).Where(path => !IsRejected(path)).ToList();
        string checkpoint = LatestAcquisitionCheckpoint();
        if (checkpoint != null && !paths.Contains(checkpoint)) paths.Add(checkpoint);
        return paths.ToArray();
    }

    private static int PreviousRecoveryIndex(string path)
    {
        try
        {
            using var save = new FileStream(FullPath(path), FileMode.Open, System.IO.FileAccess.Read, FileShare.Read | FileShare.Delete);
            int slot = SavePayload.ReadRootInt32(save, "uiPreviousRecoverySlot");
            if (slot is 1 or 2) return slot;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) { }
        return 0;
    }

    private const string IronmanPrefix = "ironman_";
    internal static bool IsIronmanPath(string path)
    {
        if (path == null || !path.StartsWith(Folder + IronmanPrefix, StringComparison.Ordinal)) return false;
        string name = path[(Folder.Length + IronmanPrefix.Length)..];
        return name.Length != 0 && name.IndexOfAny(new[] { '/', '\\', ':' }) < 0 && !name.EndsWith('.') && !name.EndsWith(' ') && !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
    }

    internal static void CleanEmptyIronmanDrafts()
    {
        if (!DirAccess.DirExistsAbsolute(Folder)) return;
        string root = FullPath(Folder);
        try
        {
            if ((IOFile.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) return;
        }
        catch (IOException) { return; }
        catch (UnauthorizedAccessException) { return; }
        foreach (string name in DirAccess.GetDirectoriesAt(Folder))
        {
            string path = Folder + name;
            if (!IsIronmanPath(path)) continue;
            string directory = FullPath(path);
            try
            {
                // Keep interrupted journals available for inspection and explicit deletion.
                if ((IOFile.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
                    Directory.EnumerateFileSystemEntries(directory).Any()) continue;
                Directory.Delete(directory, recursive: false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static string CreateIronman(string draft)
    {
        string title = draft != null && draft.StartsWith(Folder, StringComparison.Ordinal)
            ? Path.GetFileNameWithoutExtension(draft) : Loc.Tr("home.new_file");
        Directory.CreateDirectory(FullPath(Folder));
        var existingNames = Files().Where(file => file.Path != draft).Select(file => file.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int count = 1; ; count++)
        {
            string name = count == 1 ? title : $"{title} ({count})";
            if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
            string candidate = Folder + IronmanPrefix + name;
            if (existingNames.Contains(name) || Directory.Exists(FullPath(candidate))) continue;
            Directory.CreateDirectory(FullPath(candidate));
            try
            {
                if (draft != null && !IsIronmanPath(draft) && SaveFileIO.Inspect(draft, out _, out bool pending) == false && pending)
                    IOFile.Delete(FullPath(draft));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return candidate;
        }
    }

    internal static string Create()
    {
        string title = Loc.Tr("home.new_file");
        string dir = ProjectSettings.GlobalizePath(Folder);
        Directory.CreateDirectory(dir);
        var legacyNames = LegacyFiles().Select(file => file.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int count = 1; ; count++)
        {
            string name = count == 1 ? title : $"{title} ({count})";
            if (legacyNames.Contains(name)) continue;
            string file = name + ".json";
            string path = Path.Combine(dir, file);
            FileStream stream;
            try { stream = new FileStream(path, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.None); }
            catch (IOException) when (IOFile.Exists(path)) { continue; }
            try { using (stream) stream.Write("{\"studioSaveDraft\":1}"u8); }
            catch (IOException) { IOFile.Delete(path); throw; }
            return Folder + file;
        }
    }

    internal static string Rename(Entry entry, string name)
    {
        if (B10IsAcquisitionCheckpoint(entry.Path)) throw new ArgumentException();
        name = name.Trim();
        if (name == entry.Name) return entry.Path;
        if (name.Length is 0 or > 120 || name.EndsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.IndexOfAny("/\\:*?\"<>|".ToCharArray()) >= 0 || name.Any(char.IsControl) ||
            System.Text.RegularExpressions.Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            throw new ArgumentException();
        if (Files().Any(other => other.Path != entry.Path && string.Equals(name, other.Name, StringComparison.OrdinalIgnoreCase))) throw new IOException();
        string destination = entry.Path;
        if (entry.Slot == -1)
        {
            if (IsIronmanPath(entry.Path))
            {
                if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException();
                destination = Folder + IronmanPrefix + name;
                Directory.Move(FullPath(entry.Path), FullPath(destination));
            }
            else
            {
                destination = Folder + name + ".json";
                IOFile.Move(FullPath(entry.Path), FullPath(destination));
            }
            if (LastOpened.Remove(entry.Path, out long time)) LastOpened[destination] = time;
            if (ActivePath == entry.Path) ActivePath = destination;
            GlobalSettings.RenamePlayedSave(entry.Path, destination);
        }
        else if (entry.Slot == 0) AutoName = name;
        else GlobalSettings.SetSaveSlotName(entry.Slot, name);
        GlobalSettings.Save();
        return destination;
    }

    internal static void RecordOpen(string path)
    {
        LastOpened[path] = DateTime.UtcNow.Ticks;
        GlobalSettings.Save();
    }
}
