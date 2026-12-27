using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Godot;
using Steamworks;

internal sealed record WorkshopContent(string Folder, string Title, string Description, string Preview)
{
    internal static WorkshopContent Read(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidDataException(Loc.Tr("upload.folder"));
        var root = new DirectoryInfo(Path.GetFullPath(path));
        string folder = Path.TrimEndingDirectorySeparator(root.FullName);
        if (!root.Exists || root.Parent == null || !File.Exists(Path.Combine(folder, "mod.json")))
            throw new InvalidDataException(Loc.Tr("upload.manifest"));
        // Steam uploads the entire directory. Refuse links and subscription caches before CreateItem.
        for (var dir = root; dir != null; dir = dir.Parent)
        {
            RejectLink(dir);
            if (dir.Name.Equals("content", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(dir.Parent?.Name, "workshop", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Loc.Tr("upload.subscription"));
        }
        foreach (var entry in root.EnumerateFileSystemInfos("*", SearchOption.AllDirectories)) RejectLink(entry);
        var mod = ModManifest.Load(folder.Replace('\\', '/'));
        if (mod == null) throw new InvalidDataException(Loc.Tr("upload.manifest"));
        string title = string.IsNullOrWhiteSpace(mod.Name) ? root.Name : mod.Name;
        if (title.Contains('\0') || mod.Description.Contains('\0') ||
            Encoding.UTF8.GetByteCount(title) >= Constants.k_cchPublishedDocumentTitleMax ||
            Encoding.UTF8.GetByteCount(mod.Description) >= Constants.k_cchPublishedDocumentDescriptionMax)
            throw new InvalidDataException(Loc.Tr("upload.metadata"));
        foreach (string name in new[] { "preview.png", "preview.jpg" })
        {
            var file = new FileInfo(Path.Combine(folder, name));
            if (!file.Exists) continue;
            if (file.Length is <= 0 or >= 1048576) throw new InvalidDataException(Loc.Tr("upload.preview"));
            return new(folder, title, mod.Description, file.FullName);
        }
        return new(folder, title, mod.Description, null);
    }

    private static void RejectLink(FileSystemInfo entry)
    {
        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException(Loc.TrF("upload.link", entry.FullName));
    }
}

// One journal per physical source directory, outside uploaded content. A separate lock file
// stays locked through both callbacks, including across processes. The journal is atomically replaced.
internal sealed class WorkshopBinding : IDisposable
{
    private readonly FileStream _lock;
    internal string StatePath { get; }

    internal WorkshopBinding(string stateRoot, string folder)
    {
        Directory.CreateDirectory(stateRoot);
        string key = OperatingSystem.IsWindows() ? folder.ToUpperInvariant() : folder;
        StatePath = Path.Combine(stateRoot, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".state");
        try { _lock = File.Open(StatePath + ".lock", FileMode.OpenOrCreate, System.IO.FileAccess.Write, FileShare.None); }
        catch (IOException e) { throw new IOException(Loc.TrF("upload.lock", e.Message), e); }
    }

    internal string Read()
    {
        try { return File.ReadAllText(StatePath); }
        catch (FileNotFoundException) { return null; }
    }

    internal void Write(string value)
    {
        string tmp = StatePath + ".tmp";
        using (var file = File.Create(tmp))
        {
            file.Write(Encoding.UTF8.GetBytes(value));
            file.Flush(flushToDisk: true);
        }
        File.Move(tmp, StatePath, overwrite: true);
    }

    internal void Clear() => File.Delete(StatePath);
    public void Dispose() => _lock.Dispose();
}

internal record struct WorkshopReply(EResult Code, bool IoFailure, ulong Id, bool NeedsAgreement);

internal enum UploadPhase { Idle, Creating, Submitting, Success, Agreement, Failed, Cancelled, ReadyToSubmit }
internal enum WorkshopVisibility { Private, FriendsOnly, Public }
internal enum WorkshopCancelResult { Requested, AlreadySubmitting, NotActive }

// One attempt per instance. Its owner and SteamManager's callback pump use the game thread.
internal sealed class WorkshopUploadService : IDisposable
{
    internal const string AgreementUrl = "https://steamcommunity.com/sharedfiles/workshoplegalagreement";
    internal static string ItemUrl(ulong id) => $"https://steamcommunity.com/sharedfiles/filedetails/?id={id}";
    internal static bool ParseId(string text, out ulong id) => ulong.TryParse(text, NumberStyles.None,
        CultureInfo.InvariantCulture, out id) && id != 0 && id != ulong.MaxValue;

    private readonly WorkshopUploadSteam _api = new();
    private WorkshopBinding _binding;
    private WorkshopContent _content;
    private WorkshopVisibility? _visibility;
    private bool _rememberTarget;
    private double _idleSeconds;
    private double _transferSeconds;
    private ulong _transferStart;
    private (int Stage, ulong Done, ulong Total) _progress;
    internal ulong Id { get; private set; }
    internal UploadPhase Phase { get; private set; }
    internal string Message { get; private set; } = "";
    internal bool Busy => Phase is UploadPhase.ReadyToSubmit or UploadPhase.Creating or UploadPhase.Submitting;
    internal bool IsCancellationRequested { get; private set; }
    internal EItemUpdateStatus ProgressStage => (EItemUpdateStatus)_progress.Stage;
    internal int? Percent => _progress.Total > 0 ? (int)Math.Clamp(100d * _progress.Done / _progress.Total, 0, 100) : null;

    internal int? EstimatedStageSeconds => EstimateStageSeconds(_progress.Done, _progress.Total, _transferStart, _transferSeconds);

    internal static int? EstimateStageSeconds(ulong done, ulong total, ulong start, double elapsed) =>
        elapsed >= 1 && done > start && total >= done
            ? (int)Math.Clamp(Math.Ceiling((total - done) * elapsed / (done - start)), 1, int.MaxValue)
            : null;

    internal void Start(string folder, string explicitId, string stateRoot) =>
        Start(folder, explicitId, stateRoot, null);

    internal void Start(string folder, string explicitId, string stateRoot,
        WorkshopVisibility? visibility = null, bool waitForConfirmation = false)
    {
        if (Phase != UploadPhase.Idle) return;
        try
        {
            if (visibility.HasValue && !Enum.IsDefined(visibility.Value))
                throw new InvalidDataException(Loc.TrF("upload.rejected", nameof(SteamUGC.SetItemVisibility)));
            _visibility = visibility;
            if (!string.IsNullOrEmpty(explicitId))
            {
                if (!ParseId(explicitId, out ulong parsed)) throw new InvalidDataException(Loc.Tr("upload.bad_id"));
                Id = parsed;
            }
            _content = WorkshopContent.Read(folder);
            string relativeState = Path.GetRelativePath(_content.Folder, stateRoot);
            if (!Path.IsPathRooted(relativeState) && relativeState != ".." &&
                !relativeState.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidDataException(Loc.Tr("upload.manifest"));
            _binding = new WorkshopBinding(stateRoot, _content.Folder);
            string state = _binding.Read();
            if (state != null)
            {
                bool draft = state.StartsWith("draft:", StringComparison.Ordinal);
                bool bound = state.StartsWith("item:", StringComparison.Ordinal);
                if ((draft || bound) && ParseId(state[(state.IndexOf(':') + 1)..], out ulong saved))
                {
                    if (Id == 0) Id = saved;
                }
                else if (Id == 0) throw new InvalidDataException(Loc.TrF("upload.unknown", _binding.StatePath));
            }
            _rememberTarget = Id != 0 && (state == null || state == "pending");
            if (waitForConfirmation)
            {
                Phase = UploadPhase.ReadyToSubmit;
                Message = Loc.Tr("upload.ready_to_submit");
            }
            else BeginUpload();
        }
        catch (Exception e) { Fail(e.Message); }
    }

    internal bool Confirm()
    {
        if (Phase != UploadPhase.ReadyToSubmit) return false;
        try
        {
            // The source directory may have changed while the player reviewed it.
            _content = WorkshopContent.Read(_content.Folder);
            BeginUpload();
        }
        catch (Exception e) { Fail(e.Message); }
        return true;
    }

    private void BeginUpload()
    {
        if (!_api.Online) throw new InvalidOperationException(Loc.Tr("upload.offline"));
        if (Id != 0)
        {
            // Remember explicit recovery targets even if the following submit fails.
            if (_rememberTarget) _binding.Write($"item:{Id}");
            Submit();
            return;
        }
        _visibility ??= WorkshopVisibility.Public; // Preserve the original default for first-time uploads.
        _binding.Write("pending");
        Phase = UploadPhase.Creating;
        Message = Loc.Tr("upload.creating");
        if (!_api.Create(Created))
        {
            _binding.Clear(); // Invalid call handle: the SDK did not start the request.
            Fail(Loc.Tr("upload.no_call"));
        }
    }

    internal WorkshopCancelResult Cancel()
    {
        // Steam has no API to stop a SubmitItemUpdate that was already sent.
        if (Phase == UploadPhase.Submitting) return WorkshopCancelResult.AlreadySubmitting;
        if (Phase is not (UploadPhase.ReadyToSubmit or UploadPhase.Creating))
            return WorkshopCancelResult.NotActive;

        IsCancellationRequested = true;
        if (Phase == UploadPhase.ReadyToSubmit) Finish(UploadPhase.Cancelled, Loc.Tr("upload.cancelled"));
        // Keep receiving CreateItem's result so a retry can reuse the resulting ID.
        else Message = Loc.Tr("upload.cancel_pending");
        return WorkshopCancelResult.Requested;
    }

    private void Created(WorkshopReply reply)
    {
        if (Phase != UploadPhase.Creating) return;
        try
        {
            if (reply.IoFailure) { FinishUnconfirmedCreation(); return; }
            if (reply.Id is not (0 or ulong.MaxValue))
            {
                Id = reply.Id;
                _binding.Write($"draft:{Id}"); // Retain any returned ID, including on legal/error paths.
            }
            // Only a definitive refusal is safe to retry as a new creation.
            bool refused = Id == 0 && reply.Code is (EResult.k_EResultAccessDenied or EResult.k_EResultInvalidParam or
                EResult.k_EResultInsufficientPrivilege or EResult.k_EResultLimitExceeded or EResult.k_EResultBanned);
            if (refused) _binding.Clear();

            if (IsCancellationRequested)
            {
                if (Id == 0 && !refused) FinishUnconfirmedCreation();
                else Finish(UploadPhase.Cancelled, Loc.Tr("upload.cancelled"));
                return;
            }
            if (reply.Code != EResult.k_EResultOK)
            {
                string message = ResultMessage(reply);
                if (Id == 0 && !refused) message += " " + Loc.TrF("upload.unknown", _binding.StatePath);
                Finish(reply.NeedsAgreement ? UploadPhase.Agreement : UploadPhase.Failed, message);
                return;
            }
            if (Id == 0) { FinishUnconfirmedCreation(); return; }
            if (reply.NeedsAgreement) Finish(UploadPhase.Agreement, Loc.Tr("upload.agreement_needed"));
            else if (!_api.Online) Fail(Loc.Tr("upload.offline")); // Keep the reported draft ID for a later retry.
            else Submit();
        }
        catch (Exception e) { Fail(e.Message); }
    }

    private void Submit()
    {
        Phase = UploadPhase.Submitting;
        _idleSeconds = 0;
        Message = Loc.Tr("upload.submitting");
        _api.Submit(_content, Id, _visibility, Submitted);
    }

    private void Submitted(WorkshopReply reply)
    {
        if (Phase != UploadPhase.Submitting) return;
        try
        {
            if (reply.IoFailure) { Fail(Loc.Tr("upload.io")); return; }
            if (reply.Id != 0 && reply.Id != Id) { Fail(Loc.Tr("upload.wrong_item")); return; }
            if (reply.Code == EResult.k_EResultOK)
                _binding.Write($"item:{Id}");
            var phase = reply.NeedsAgreement ? UploadPhase.Agreement :
                reply.Code == EResult.k_EResultOK ? UploadPhase.Success : UploadPhase.Failed;
            Finish(phase, ResultMessage(reply));
        }
        catch (Exception e) { Fail(e.Message); }
    }

    private static string ResultMessage(WorkshopReply reply)
    {
        string result = reply.Code == EResult.k_EResultOK ? Loc.Tr("upload.success") : Loc.TrF("upload.result", reply.Code);
        return reply.NeedsAgreement ? result + " " + Loc.Tr("upload.agreement_needed") : result;
    }

    internal void Tick(double seconds)
    {
        if (Phase is not (UploadPhase.Creating or UploadPhase.Submitting)) return;
        try
        {
            _idleSeconds += seconds;
            if (Phase == UploadPhase.Creating)
            {
                if (_idleSeconds >= 120 || (!IsCancellationRequested && !_api.Online))
                    FinishUnconfirmedCreation();
                return;
            }
            if (!_api.Online)
            {
                Fail(Loc.Tr("upload.io"));
                return;
            }
            var progress = _api.Progress();
            if (progress.Item1 != _progress.Stage || progress.Item3 != _progress.Total || progress.Item2 < _progress.Done)
            {
                _transferStart = progress.Item2;
                _transferSeconds = 0;
            }
            else _transferSeconds += seconds;
            if (progress != _progress) { _progress = progress; _idleSeconds = 0; }
            if (_idleSeconds >= 600) Fail(Loc.Tr("upload.io"));
        }
        catch (Exception e) { Fail(e.Message); }
    }

    private void FinishUnconfirmedCreation()
    {
        string message = Loc.TrF("upload.unknown", _binding.StatePath);
        if (IsCancellationRequested) Finish(UploadPhase.Cancelled, Loc.Tr("upload.cancelled") + " " + message);
        else Fail(message);
    }

    private void Fail(string message) => Finish(UploadPhase.Failed, message);
    private void Finish(UploadPhase phase, string message)
    {
        Phase = phase;
        Message = message;
        Dispose();
    }

    public void Dispose()
    {
        if (Busy) Phase = UploadPhase.Failed;
        _api.Dispose();
        _binding?.Dispose();
        _binding = null;
    }
}
