using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godot;
using Environment = System.Environment;

internal enum HostHandoffState { Idle, Saving, LocalFailure, GuestUnconfirmed }

public partial class StudioMultiplayer
{
    private const string HandoffPrefix = "office_online_handoff_";
    private const long HandoffTimeout = 60_000;
    private const long HandoffAckRetry = 5_000;
    private const long HandoffInputTimeout = 10_000;
    private const long HandoffPulseInterval = 3_000;
    private static readonly UTF8Encoding HandoffEncoding = new(false, true);

    private sealed class HandoffPeer
    {
        internal int Offset;
        internal long AwaitingSince;
        internal bool Sent, Stored;
    }

    private sealed record HandoffExit(string Campaign, OfficeFrame Frame, Dictionary<ulong, HandoffPeer> Peers,
        long Deadline, bool WasPaused)
    {
        internal bool Rejected;
    }

    private HandoffExit _hostHandoff;
    private OfficeAssembly _handoffInput;
    private Action _afterHostLeave;
    internal HostHandoffState HandoffState { get; private set; }
    internal event Action HandoffChanged;
    internal bool CanHandOffCareer => OfficeGame is { HasIndustryCampaign: true, Founder.HasCreated: true };

    private void SetHandoffState(HostHandoffState state)
    {
        if (HandoffState == state) return;
        HandoffState = state;
        HandoffChanged?.Invoke();
    }

    internal void StayAfterHandoffFailure()
    {
        if (HandoffState is not (HostHandoffState.LocalFailure or HostHandoffState.GuestUnconfirmed)) return;
        ClearFailureFeedback();
        _afterHostLeave = null;
        SetHandoffState(HostHandoffState.Idle);
        Changed?.Invoke();
    }

    internal void RetryHostHandoff()
    {
        if (HandoffState is not (HostHandoffState.LocalFailure or HostHandoffState.GuestUnconfirmed)) return;
        if (!CanHandOffCareer) { StayAfterHandoffFailure(); return; }
        ClearFailureFeedback();
        StartHostHandoff(OfficeGame);
    }

    private void ClearFailureFeedback()
    {
        if (OfficeNotice == "save_failed") OfficeNotice = null;
        if (Status == "send_failed") Status = null;
    }

    internal static string HostHandoffSavePath(string campaign) =>
        $"user://{HandoffPrefix}{Guid.ParseExact(campaign, "N"):N}.json";

    internal static IEnumerable<string> HostHandoffSaves() => DirAccess.GetFilesAt("user://")
        .Where(name => name.Length == HandoffPrefix.Length + 37 && name.StartsWith(HandoffPrefix, StringComparison.Ordinal) &&
            name.EndsWith(".json", StringComparison.Ordinal) && Guid.TryParseExact(name[HandoffPrefix.Length..^5], "N", out _))
        .Select(name => "user://" + name);

    internal bool TryLeaveHostCareer(Action afterLeave = null)
    {
        if (HandoffState != HostHandoffState.Idle) return true;
        if (!CanHandOffCareer) return false;
        _afterHostLeave = afterLeave;
        StartHostHandoff(OfficeGame);
        return true;
    }

    private void StartHostHandoff(GameManager game)
    {
        SetHandoffState(HostHandoffState.Saving);
        try
        {
            if (!game.CheckpointOffice()) throw new InvalidOperationException("The career checkpoint could not be written.");
            var peers = State.Players.Where(p => p.Id != LocalId && p.Connected && _lastSeen.ContainsKey(p.Id))
                .ToDictionary(p => p.Id, _ => new HandoffPeer());
            if (peers.Count != 0)
            {
                var book = game.OfficeLedger;
                // Acknowledgements apply to the roster and checkpoint captured for this exit.
                var bytes = ReadHandoffSave(GlobalSettings.GetAutoSavePath());
                var frame = OfficeFrame.Pack(book.Revision, 0, bytes);
                var tree = GetTree();
                _hostHandoff = new(book.Campaign, frame, peers, Environment.TickCount64 + HandoffTimeout, tree.Paused);
                tree.Paused = true;
                return;
            }
        }
        catch (Exception error)
        {
            FailHostHandoff(error.Message, HostHandoffState.LocalFailure);
            return;
        }

        CompleteHostHandoff();
    }

    private void CompleteHostHandoff()
    {
        var afterLeave = _afterHostLeave;
        CloseRoom(null, notify: true);
        afterLeave?.Invoke();
    }

    private bool PumpHostHandoff(long now)
    {
        if (_handoffInput != null && now - _handoffInput.Last > HandoffInputTimeout) _handoffInput = null;
        if (_hostHandoff is not { } handoff) return false;

        if (handoff.Peers.Values.All(peer => peer.Stored))
        {
            CompleteHostHandoff();
            return true;
        }
        if (handoff.Rejected || now >= handoff.Deadline || handoff.Peers.Any(p => !p.Value.Stored && !_lastSeen.ContainsKey(p.Key)))
        {
            FailHostHandoff("A guest did not confirm the saved career.");
            return true;
        }

        if (now >= _nextPulse)
        {
            _nextPulse = now + HandoffPulseInterval;
            foreach (ulong peer in _lastSeen.Keys) Send(peer, StudioMessageKind.Ping);
        }

        foreach (var (peer, link) in handoff.Peers)
        {
            if (link.Stored) continue;
            if (link.AwaitingSince != 0)
            {
                if (now - link.AwaitingSince < HandoffAckRetry) continue;
                link.AwaitingSince = 0;
                link.Offset = 0;
            }
            var frame = handoff.Frame;
            for (int sent = 0; sent < 4 && link.Offset < frame.Bytes.Length; sent++)
            {
                int size = Math.Min(OfficeFrame.Chunk, frame.Bytes.Length - link.Offset);
                var chunk = frame.Bytes.AsSpan(link.Offset, size).ToArray();
                if (!OfficeSend(peer, new(OfficeWireKind.HandoffChunk, frame.Revision, Index: link.Offset / OfficeFrame.Chunk,
                    Size: frame.Bytes.Length, Digest: frame.Digest, Bytes: chunk, Id: handoff.Campaign))) break;
                link.Offset += size;
            }
            if (link.Offset == frame.Bytes.Length)
            {
                link.Sent = true;
                link.AwaitingSince = now;
            }
        }
        return true;
    }

    private void ClearHostHandoff()
    {
        _afterHostLeave = null;
        _handoffInput = null;
        ReleaseHandoffPause();
        SetHandoffState(HostHandoffState.Idle);
    }

    private void ReleaseHandoffPause()
    {
        if (_hostHandoff is not { } handoff) return;
        _hostHandoff = null;
        GetTree().Paused = handoff.WasPaused;
    }

    private void FailHostHandoff(string error, HostHandoffState failure = HostHandoffState.GuestUnconfirmed)
    {
        ReleaseHandoffPause();
        GD.PushWarning($"[Multiplayer] Career handoff failed. Retry leaving the room. {error}");
        OfficeNotice = "save_failed";
        SetHandoffState(failure);
        SetStatus("send_failed");
    }

    private void ReceiveHostHandoffReply(ulong peer, OfficePacket p)
    {
        if (_hostHandoff is not { } handoff || p is not { Schema: 1, Kind: OfficeWireKind.HandoffStored or OfficeWireKind.HandoffFailed } ||
            !handoff.Peers.TryGetValue(peer, out var link) || link.Stored || !link.Sent ||
            p.Id != handoff.Campaign || p.Revision != handoff.Frame.Revision || p.Digest != handoff.Frame.Digest) return;
        if (p.Kind == OfficeWireKind.HandoffStored) link.Stored = true;
        else handoff.Rejected = true;
    }

    private bool ReceiveHostHandoffChunk(OfficePacket p)
    {
        if (p?.Kind != OfficeWireKind.HandoffChunk) return false;
        if (p is not { Schema: 1, Revision: > 0, Base: 0, Size: > 0 and <= OfficeFrame.MaxPacked, Digest.Length: 64, Bytes: not null } ||
            !Guid.TryParseExact(p.Id, "N", out _) || (SharedOffice is { } view && (view.Clock.Campaign != p.Id || view.Clock.Revision > p.Revision)) ||
            p.Index < 0 || p.Index > (p.Size - 1) / OfficeFrame.Chunk ||
            p.Bytes.Length != Math.Min(OfficeFrame.Chunk, p.Size - p.Index * OfficeFrame.Chunk)) return true;

        if (p.Index == 0) _handoffInput = new(p);
        var input = _handoffInput;
        if (input == null || input.Offset != p.Index * OfficeFrame.Chunk || input.Header.Id != p.Id ||
            input.Header.Revision != p.Revision || input.Header.Size != p.Size || input.Header.Digest != p.Digest) return true;
        p.Bytes.CopyTo(input.Data, input.Offset);
        input.Offset += p.Bytes.Length;
        input.Last = Environment.TickCount64;
        if (input.Offset != p.Size) return true;
        _handoffInput = null;

        var reply = OfficeWireKind.HandoffStored;
        try
        {
            if (Convert.ToHexString(SHA256.HashData(input.Data)) != p.Digest) throw new InvalidDataException("Career digest mismatch.");
            StoreHostHandoff(p, OfficeFrame.UnpackRaw(input.Data));
        }
        catch (Exception error)
        {
            GD.PushWarning($"[Multiplayer] Could not store the host career: {error.Message}");
            reply = OfficeWireKind.HandoffFailed;
        }
        OfficeSend(HostId, new(reply, p.Revision, Digest: p.Digest, Id: p.Id));
        return true;
    }

    private void StoreHostHandoff(OfficePacket packet, ReadOnlyMemory<byte> bytes)
    {
        string json = HandoffEncoding.GetString(bytes.Span);
        using var document = JsonDocument.Parse(bytes);
        SaveFileIO.LoadRoot(document.RootElement, out var clock, out var industry);
        if (!clock.Calendar.IsIndustry || industry.NetworkCareer is not { } book || book.Campaign != packet.Id ||
            book.Revision != packet.Revision || (SharedOffice is { } view && view.Clock.Month > clock.Month))
            throw new InvalidDataException("The career checkpoint does not match the handoff.");

        string path = HostHandoffSavePath(book.Campaign);
        if (Godot.FileAccess.FileExists(path))
        {
            var previous = ReadHandoffSave(path);
            if (bytes.Span.SequenceEqual(previous)) return;
            using var stored = JsonDocument.Parse(previous);
            SaveFileIO.LoadRoot(stored.RootElement, out var previousClock, out var previousIndustry);
            if (previousIndustry.NetworkCareer is not { } previousBook || previousBook.Campaign != book.Campaign ||
                previousBook.Revision >= book.Revision || previousClock.Month > clock.Month)
                throw new InvalidDataException("A different career checkpoint already occupies the recovery file.");
        }
        SaveFileIO.WriteAtomic(path, json);
    }

    private static byte[] ReadHandoffSave(string path)
    {
        using var stream = new FileStream(ProjectSettings.GlobalizePath(path), FileMode.Open, System.IO.FileAccess.Read, FileShare.Read);
        // The network frame still carries the original UTF-8 JSON, independent of disk compression.
        var bytes = SavePayload.ReadBytes(stream, OfficeFrame.MaxRaw);
        if (bytes.Length == 0) throw new InvalidDataException("Empty career checkpoint.");
        return bytes;
    }
}
