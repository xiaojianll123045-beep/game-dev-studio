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

internal enum UploadPhase { Idle, Creating, Submitting, Success, Agreement, Failed }

// A single attempt, owned by its UI/command until completion. SteamManager pumps callbacks.
internal sealed class WorkshopUploadService : IDisposable
{
    internal const string AgreementUrl = "https://steamcommunity.com/sharedfiles/workshoplegalagreement";
    internal static string ItemUrl(ulong id) => $"https://steamcommunity.com/sharedfiles/filedetails/?id={id}";
    internal static bool ParseId(string text, out ulong id) => ulong.TryParse(text, NumberStyles.None,
        CultureInfo.InvariantCulture, out id) && id != 0 && id != ulong.MaxValue;

    private readonly WorkshopUploadSteam _api = new();
    private WorkshopBinding _binding;
    private WorkshopContent _content;
    private bool _draft;
    private double _idleSeconds;
    private (int Stage, ulong Done, ulong Total) _progress;
    internal ulong Id { get; private set; }
    internal UploadPhase Phase { get; private set; }
    internal string Message { get; private set; } = "";
    internal bool Busy => Phase is UploadPhase.Creating or UploadPhase.Submitting;
    internal int? Percent => _progress.Total > 0 ? (int)Math.Clamp(100d * _progress.Done / _progress.Total, 0, 100) : null;

    internal void Start(string folder, string explicitId, string stateRoot)
    {
        if (Phase != UploadPhase.Idle) return;
        try
        {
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
            if (!_api.Online) throw new InvalidOperationException(Loc.Tr("upload.offline"));
            _binding = new WorkshopBinding(stateRoot, _content.Folder);
            string state = _binding.Read();
            if (state != null)
            {
                bool draft = state.StartsWith("draft:", StringComparison.Ordinal);
                bool bound = state.StartsWith("item:", StringComparison.Ordinal);
                if ((draft || bound) && ParseId(state[(state.IndexOf(':') + 1)..], out ulong saved))
                {
                    if (Id == 0) Id = saved;
                    _draft = draft && Id == saved;
                }
                else if (Id == 0) throw new InvalidDataException(Loc.TrF("upload.unknown", _binding.StatePath));
            }
            if (Id != 0)
            {
                // Remember explicit recovery targets even if the following submit fails.
                if (state == null || state == "pending") _binding.Write($"item:{Id}");
                Submit();
                return;
            }
            _binding.Write("pending");
            Phase = UploadPhase.Creating;
            Message = Loc.Tr("upload.creating");
            if (!_api.Create(Created))
            {
                _binding.Clear(); // Invalid call handle: the SDK did not start the request.
                Fail(Loc.Tr("upload.no_call"));
            }
        }
        catch (Exception e) { Fail(e.Message); }
    }

    private void Created(WorkshopReply reply)
    {
        if (Phase != UploadPhase.Creating) return;
        try
        {
            if (reply.IoFailure) { Fail(Loc.TrF("upload.unknown", _binding.StatePath)); return; }
            if (reply.Id is not (0 or ulong.MaxValue))
            {
                Id = reply.Id;
                _draft = true;
                _binding.Write($"draft:{Id}"); // Retain any returned ID, including on legal/error paths.
            }
            if (reply.Code != EResult.k_EResultOK)
            {
                string message = ResultMessage(reply);
                if (Id == 0)
                {
                    // Only a definitive refusal is safe to retry as a new creation.
                    if (reply.Code is EResult.k_EResultAccessDenied or EResult.k_EResultInvalidParam or
                        EResult.k_EResultInsufficientPrivilege or EResult.k_EResultLimitExceeded or EResult.k_EResultBanned)
                        _binding.Clear();
                    else message += " " + Loc.TrF("upload.unknown", _binding.StatePath);
                }
                Finish(reply.NeedsAgreement ? UploadPhase.Agreement : UploadPhase.Failed, message);
                return;
            }
            if (Id == 0) { Fail(Loc.TrF("upload.unknown", _binding.StatePath)); return; }
            if (reply.NeedsAgreement) Finish(UploadPhase.Agreement, Loc.Tr("upload.agreement_needed"));
            else Submit();
        }
        catch (Exception e) { Fail(e.Message); }
    }

    private void Submit()
    {
        Phase = UploadPhase.Submitting;
        _idleSeconds = 0;
        Message = Loc.Tr("upload.submitting");
        _api.Submit(_content, Id, _draft, Submitted);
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
        if (!Busy) return;
        try
        {
            _idleSeconds += seconds;
            if (Phase == UploadPhase.Submitting)
            {
                var progress = _api.Progress();
                if (progress != _progress) { _progress = progress; _idleSeconds = 0; }
            }
            if (!_api.Online || _idleSeconds >= (Phase == UploadPhase.Creating ? 120 : 600))
                Fail(Phase == UploadPhase.Creating ? Loc.TrF("upload.unknown", _binding.StatePath) : Loc.Tr("upload.io"));
        }
        catch (Exception e) { Fail(e.Message); }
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
