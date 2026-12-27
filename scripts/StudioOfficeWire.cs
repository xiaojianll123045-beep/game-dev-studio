using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

internal enum OfficeWireKind { RequestBaseline, Chunk, Ack, Command, Reply, Seat, HandoffChunk, HandoffStored, HandoffFailed, LanChallenge, LanProof, CompanyName }
internal sealed record OfficePacket(OfficeWireKind Kind, long Revision = 0, long Base = 0, int Index = 0, int Size = 0,
    string Digest = null, byte[] Bytes = null, OfficeRequest Command = null, string Id = null, string Value = null, int Schema = 1);
internal sealed record OfficeFrame(long Revision,long Base,byte[] Bytes,string Digest)
{
    internal const int Chunk = 10 * 1024, MaxPacked = 16 * 1024 * 1024, MaxRaw = 64 * 1024 * 1024;
    internal static OfficeFrame Pack(long revision,long basis,Dictionary<string,JsonElement> data) =>
        Pack(revision,basis,JsonSerializer.SerializeToUtf8Bytes(data));

    internal static OfficeFrame Pack(long revision,long basis,byte[] raw)
    {
        if (raw.Length > MaxRaw) throw new InvalidDataException("Room snapshot exceeds uncompressed limit");
        using var stream = new MemoryStream();
        using (var writer = new BrotliStream(stream,CompressionLevel.Fastest,true)) writer.Write(raw);
        if (stream.Length > MaxPacked) throw new InvalidDataException("Room snapshot exceeds transfer limit");
        var bytes = stream.ToArray();
        return new(revision,basis,bytes,Convert.ToHexString(SHA256.HashData(bytes)));
    }
    internal static Dictionary<string,JsonElement> Unpack(byte[] bytes) =>
        JsonSerializer.Deserialize<Dictionary<string,JsonElement>>(UnpackRaw(bytes).Span) ?? throw new JsonException();

    internal static ReadOnlyMemory<byte> UnpackRaw(byte[] bytes)
    {
        using var input = new MemoryStream(bytes,false);
        using var reader = new BrotliStream(input,CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[32768];
        int n;
        while ((n = reader.Read(buffer)) != 0) {
            if (output.Length + n > MaxRaw) throw new InvalidDataException("Uncompressed room snapshot exceeds limit");
            output.Write(buffer,0,n);
        }
        return output.GetBuffer().AsMemory(0,(int)output.Length);
    }
}
internal sealed class OfficeView
{
    internal readonly Dictionary<string,JsonElement> Sections;
    internal readonly OfficeClock Clock;
    internal readonly OfficeDeskState Desk;
    internal readonly WorldTechState Technology;
    internal OfficeView(Dictionary<string,JsonElement> sections, long revision,OfficeView previous = null)
    {
        Sections = sections;
        var clock = sections["clock"].Deserialize<OfficeClock>();
        Clock = clock == null ? null : clock with {
            Region = EconomicRegionCatalog.ResolveRegion(clock.Region ?? "NA", clock.Economy),
            FoundingRegion = clock.FoundingRegion == null ? null : EconomicRegionCatalog.ResolveRegion(clock.FoundingRegion, clock.FoundingEconomy)
        };
        if (Clock is not {Schema:1,Month: >= 0} || Clock.Revision != revision || !Guid.TryParseExact(Clock.Campaign,"N",out _) ||
            !WorldOpening.Years.Contains(Clock.OriginYear) || !EconomicRegionCatalog.IsActive(Clock.Region) ||
            Clock.Economy != null && !CareerOpening.ValidEconomy(Clock.Region ?? "NA", Clock.Economy) ||
            clock.FoundingRegion != null && !EconomicRegionCatalog.IsActive(Clock.FoundingRegion) ||
            Clock.FoundingEconomy != null && !CareerOpening.ValidEconomy(Clock.FoundingRegion, Clock.FoundingEconomy) ||
            previous != null && (Clock.Campaign != previous.Clock.Campaign || Clock.Month < previous.Clock.Month ||
                Clock.OriginYear != previous.Clock.OriginYear || Clock.FoundingRegion != previous.Clock.FoundingRegion ||
                Clock.FoundingEconomy != previous.Clock.FoundingEconomy)) throw new InvalidDataException("Invalid office clock");
        foreach (string section in new[]{"rules","catalog","technology","desk","economy","studios","regionalEconomy"})
            if (!sections.ContainsKey(section)) throw new InvalidDataException("Incomplete office baseline");
        Desk = sections["desk"].Deserialize<OfficeDeskState>();
        if (Desk?.Companies is not { Length: > 0 } || Desk.Works == null || Desk.Prices == null || Desk.PortResearch == null || Desk.Deals == null || Desk.Results == null || Desk.Pending == null) throw new JsonException("Invalid room desk");
        var catalog = sections["catalog"].Deserialize<Dictionary<string,string[]>>() ?? throw new JsonException("Missing host technology catalog");
        Technology = previous != null && sections["technology"].Equals(previous.Sections["technology"]) && sections["catalog"].Equals(previous.Sections["catalog"]) ? previous.Technology :
            WorldTechState.FromSave(sections["technology"],id => catalog.GetValueOrDefault(id));
    }
}
public partial class StudioMultiplayer
{
    private sealed class OfficeLink { internal long Ack, WaitingSince, LastPull; internal OfficeFrame Frame; internal int Offset; internal string Viewer; internal byte[] LanChallenge; internal string LanOwner; internal long NextLanAttempt; internal string CompanyName; internal bool NeedsName; }
    private sealed class OfficeAssembly(OfficePacket first) {
        internal readonly OfficePacket Header = first with { Bytes = null };
        internal readonly byte[] Data = new byte[first.Size];
        internal int Offset;
        internal long Last = System.Environment.TickCount64;
    }
    private readonly Dictionary<ulong,OfficeLink> _officeLinks = new();
    private readonly Dictionary<ulong,string> _officeSeats = new();
    private Dictionary<string,JsonElement> _officeSaved;
    internal void StageOfficePublication(Dictionary<string,JsonElement> sections) => _officeSaved = sections;
    private OfficeAssembly _officeInput;
    private long _officeRetry, _officePull;
    internal OfficeView SharedOffice { get; private set; }
    internal string OfficeSelf { get; private set; }
    internal string OfficeNotice { get; private set; }
    private OfficeRequest _officePending;
    private long _officeSent;
    private GameManager OfficeGame => IsHost && State?.Phase == StudioMatchPhase.Office ? GetTree().CurrentScene as GameManager : null;
    private bool OfficeSend(ulong peer,OfficePacket packet) => Send(peer,StudioMessageKind.Career,career:packet);
    private void DropOfficePeer(ulong id) { _officeLinks.Remove(id); _officeSeats.Remove(id); }
    private void ClearOfficeSession()
    {
        _officeLinks.Clear(); _officeSeats.Clear(); _officeInput = null; _officeSaved = null;
        SharedOffice = null; OfficeSelf = OfficeNotice = null; _officePending = null; _officeRetry = _officePull = 0;
    }
    private string OfficePrincipal(ulong peer) => Kind != "steam" || OfficeGame?.OfficeLedger is not {} book ? null :
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(FormattableString.Invariant($"{book.Campaign}/steam/{peer}"))));
    internal bool OfficeSeatFree(ulong peer,string id) => Kind != "lan" && !_officeSeats.ContainsValue(id) && OfficeGame?.OfficeLedger?.Firms.GetValueOrDefault(id) is {} f && f.LanOwner == null &&
        (f.SteamOwner == null || f.SteamOwner == OfficePrincipal(peer));
    internal bool HasOfficeSeat(ulong peer) => _officeSeats.ContainsKey(peer);
    internal void RetryOfficeName(string name)
    {
        if (!IsHost && OfficeSelf == null && OfficeNotice == "duplicate_name" && !string.IsNullOrWhiteSpace(name))
            OfficeSend(HostId,new(OfficeWireKind.CompanyName,Value:name.Trim()));
    }
    private string RegisterOfficeFirm(GameManager game, ulong peer, string fallback, string steamOwner, string lanOwner = null)
    {
        if (!_officeLinks.TryGetValue(peer,out var link)) _officeLinks[peer] = link = new();
        string name = link.CompanyName ?? fallback;
        if (!game.OfficeNameTaken(name)) return game.AddOfficeFirm(name,steamOwner,lanOwner);
        if (!link.NeedsName) link.NeedsName = OfficeSend(peer,new(OfficeWireKind.Reply,Value:"duplicate_name"));
        return null;
    }
    internal void BindOfficeSeat(ulong peer,string id)
    {
        if (Kind == "lan" || OfficeGame is not {} game || !game.OfficeBoundary || SharedOffice == null || peer == HostId || !_lastSeen.ContainsKey(peer) ||
            _match.Find(peer) is not {Connected:true} p || _officeSeats.ContainsKey(peer)) return;
        string principal = OfficePrincipal(peer);
        var owned = principal == null ? null : game.OfficeLedger.Firms.Values.SingleOrDefault(f => f.SteamOwner == principal);
        if (owned != null && id != owned.Id) return;
        id ??= RegisterOfficeFirm(game,peer,p.Name,principal);
        if (id == null || !OfficeSeatFree(peer,id) || !game.ClaimOfficeFirm(id,principal)) return;
        _officeSeats.Add(peer,id);
        OfficeSend(peer,new(OfficeWireKind.Seat,Value:id)); Changed?.Invoke();
    }
    private void PumpOffice(long now)
    {
        if (!_hosting) {
            if (_officeInput != null && now - _officeInput.Last > 10000) RequestOfficeBaseline(now);
            if (_officeInput == null && SharedOffice == null && now >= _officePull) RequestOfficeBaseline(now);
            if (_officePending != null && now - _officeSent > 3000) {
                OfficeSend(HostId,new(OfficeWireKind.Command,Command:_officePending)); _officeSent = now;
            }
            return;
        }
        if (OfficeGame is not {} game) return;
        if (!game.HasIndustryCampaign && game.Founder?.HasCreated == true) { Leave("incompatible"); return; }
        if (!game.OfficeBoundary || now < _officeRetry) return;
        try {
            bool changed = false;
            if (Kind == "lan" && game.OfficeLedger != null) AssignLanOfficeSeats(game,now);
            if (_officeSaved == null || game.OfficeNeedsSave || _officeSaved["technology"].GetProperty("evidence").GetArrayLength() != game.OfficeTechnologyCount) {
                if (!game.CheckpointOffice()) { OfficeNotice = "save_failed"; _officeRetry = now + 3000; Changed?.Invoke(); return; }
            }
            if (SharedOffice?.Clock.Revision != game.OfficeLedger.Revision) {
                long rev = game.OfficeLedger.Revision;
                var sections = GameManager.ObserveOfficeSections(_officeSaved, GameManager.PlayerTechCompany);
                SharedOffice = new OfficeView(sections, rev);
                OfficeSelf = GameManager.PlayerTechCompany;
                changed = true;
            }
            foreach (var peer in _lastSeen.Keys.ToArray()) {
                if (!_officeSeats.ContainsKey(peer) && OfficePrincipal(peer) is {} principal &&
                    game.OfficeLedger.Firms.Values.FirstOrDefault(f => f.SteamOwner == principal) is {} owned) BindOfficeSeat(peer,owned.Id);
                SendOfficeFrame(peer,now);
                if (Kind == "lan") SendLanOfficeChallenge(peer,now);
            }
            if (OfficeNotice is "save_failed" or "snapshot_failed") {
                OfficeNotice = null;
                _officeRetry = 0;
                changed = true;
            }
            if (changed) Changed?.Invoke();
        } catch (Exception e) when (e is InvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException or OverflowException) {
            Godot.GD.PushWarning("[Multiplayer career] " + e.Message); OfficeNotice = "snapshot_failed"; _officeRetry = now + 5000; Changed?.Invoke();
        }
    }
    private void SendOfficeFrame(ulong peer,long now)
    {
        if (!_officeLinks.TryGetValue(peer,out var link)) _officeLinks[peer] = link = new();
        string viewer = _officeSeats.GetValueOrDefault(peer);
        if (link.Viewer != viewer) {
            link.Viewer = viewer;
            link.Frame = null;
            link.Ack = 0;
        }
        if (link.Frame == null) {
            long revision = SharedOffice.Clock.Revision;
            if (link.Ack == revision) return;
            link.Frame = OfficeFrame.Pack(revision, 0, GameManager.ObserveOfficeSections(_officeSaved, viewer));
            link.Offset = 0; link.WaitingSince = 0;
            if (Kind != "lan" && _officeSeats.TryGetValue(peer,out var self)) OfficeSend(peer,new(OfficeWireKind.Seat,Value:self));
        }
        var frame = link.Frame;
        if (link.WaitingSince != 0) {
            if (now - link.WaitingSince > 15000) { link.Ack = 0; link.Frame = null; }
            return;
        }
        for (int n = 0; n < 4 && link.Offset < frame.Bytes.Length; n++) {
            int size = Math.Min(OfficeFrame.Chunk,frame.Bytes.Length-link.Offset);
            var part = frame.Bytes.AsSpan(link.Offset,size).ToArray();
            if (!OfficeSend(peer,new(OfficeWireKind.Chunk,frame.Revision,frame.Base,link.Offset/OfficeFrame.Chunk,frame.Bytes.Length,frame.Digest,part))) return;
            link.Offset += size;
        }
        if (link.Offset == frame.Bytes.Length) link.WaitingSince = now;
    }
    private void RequestOfficeBaseline(long now)
    {
        _officeInput = null;
        if (now < _officePull) return;
        _officePull = now + 2000;
        OfficeSend(HostId,new(OfficeWireKind.RequestBaseline));
    }
    private void ReceiveOfficeClient(ulong peer,OfficePacket p)
    {
        if (p is not {Schema:1} || OfficeGame is not {} game) return;
        if (!_officeLinks.TryGetValue(peer,out var link)) _officeLinks[peer] = link = new();
        long now = System.Environment.TickCount64;
        switch (p.Kind) {
            case OfficeWireKind.CompanyName when link.NeedsName && !_officeSeats.ContainsKey(peer) &&
                game.OfficeBoundary && StudioCareerPresence.DisplayText(p.Value) && !string.IsNullOrWhiteSpace(p.Value):
                link.CompanyName = p.Value.Trim();
                link.NeedsName = false;
                if (Kind == "lan") link.NextLanAttempt = 0;
                else BindOfficeSeat(peer,null);
                break;
            case OfficeWireKind.LanProof when Kind == "lan":
                ReceiveLanOfficeProof(game,peer,link,p); break;
            case OfficeWireKind.RequestBaseline when now >= link.LastPull + 1000:
                link.LastPull = now; link.Ack = 0; link.Frame = null; break;
            case OfficeWireKind.Ack when link.Frame is {} f && link.WaitingSince != 0 && p.Revision == f.Revision && p.Digest == f.Digest:
                link.Ack = p.Revision; link.Frame = null; break;
            case OfficeWireKind.Command when p.Command?.Valid == true:
                string result = _officeSeats.TryGetValue(peer,out string actor) ? game.QueueOffice(_room,actor,p.Command,link.Ack) : "unassigned";
                OfficeSend(peer,new(OfficeWireKind.Reply,Id:p.Command.Id,Value:result)); break;
        }
    }
    private void ReceiveOfficeHost(OfficePacket p)
    {
        if (p is not {Schema:1}) return;
        if (p.Kind == OfficeWireKind.LanChallenge) { if (Kind == "lan") AnswerLanOfficeChallenge(p); return; }
        if (p.Kind == OfficeWireKind.Seat) {
            if (Kind == "lan" && (SharedOffice == null || p.Id != SharedOffice.Clock.Campaign ||
                !SharedOffice.Desk.Companies.Any(f => f.Id == p.Value && f.Id != GameManager.PlayerTechCompany))) return;
            if (OfficeSelf != p.Value) {
                OfficeSelf = p.Value;
                if (OfficeNotice == "duplicate_name" || Kind == "lan" && OfficeNotice == "save_failed") OfficeNotice = null;
                Changed?.Invoke();
            }
            return;
        }
        if (p.Kind == OfficeWireKind.Reply) {
            if (p.Id == null && p.Value == "duplicate_name" && OfficeSelf == null) { OfficeNotice = p.Value; Changed?.Invoke(); return; }
            if (_officePending != null && p.Id == _officePending.Id) { _officePending = null; OfficeNotice = p.Value; Changed?.Invoke(); }
            return;
        }
        if (p.Kind != OfficeWireKind.Chunk) return;
        long now = System.Environment.TickCount64;
        if (p.Size is <= 0 or > OfficeFrame.MaxPacked || p.Revision <= 0 || p.Base < 0 || p.Digest?.Length != 64 || p.Bytes == null ||
            p.Index < 0 || p.Index > (p.Size-1)/OfficeFrame.Chunk || p.Bytes.Length != Math.Min(OfficeFrame.Chunk,p.Size-p.Index*OfficeFrame.Chunk)) { RequestOfficeBaseline(now); return; }
        if (p.Index == 0) {
            if (p.Base != 0 && (SharedOffice?.Clock.Revision != p.Base || p.Revision != p.Base + 1) || p.Revision < (SharedOffice?.Clock.Revision ?? 0)) { RequestOfficeBaseline(now); return; }
            _officeInput = new(p);
        }
        var a = _officeInput;
        if (a == null || a.Offset != p.Index * OfficeFrame.Chunk || a.Header.Revision != p.Revision || a.Header.Digest != p.Digest || a.Header.Size != p.Size || a.Header.Base != p.Base) { RequestOfficeBaseline(now); return; }
        p.Bytes.CopyTo(a.Data,a.Offset); a.Offset += p.Bytes.Length; a.Last = now;
        if (a.Offset < p.Size) return;
        _officeInput = null;
        try {
            if (Convert.ToHexString(SHA256.HashData(a.Data)) != p.Digest) throw new InvalidDataException("Room snapshot digest mismatch");
            var data = OfficeFrame.Unpack(a.Data);
            if (p.Base != 0) foreach (var old in SharedOffice.Sections) data.TryAdd(old.Key,old.Value);
            var view = new OfficeView(data,p.Revision,p.Base == 0 ? null : SharedOffice);
            SharedOffice = view; OfficeSend(HostId,new(OfficeWireKind.Ack,p.Revision,Digest:p.Digest)); Changed?.Invoke();
        } catch (Exception e) when (e is JsonException or InvalidDataException or InvalidOperationException or KeyNotFoundException or ArgumentException) { RequestOfficeBaseline(now); }
    }
    internal string CompanyForPeer(ulong peer)
    {
        if (peer == 0 || State?.Phase != StudioMatchPhase.Office || SharedOffice == null ||
            !State.Players.Any(p => p.Id == peer && p.Connected)) return "";
        if (peer == LocalId) return OfficeSeatSnapshotReady ? OfficeSelf : "";
        return IsHost && _officeSeats.TryGetValue(peer, out var id) ? id : "";
    }

    internal bool OfficeSeatSnapshotReady => OfficeSelf != null &&
        SharedOffice?.Desk.Companies.Any(company => company.Id == OfficeSelf && company.Cash.HasValue) == true;
    internal bool CanSubmitOfficeProject => !_hosting && SharedOffice?.Desk.Planning != null && OfficeSeatSnapshotReady && _officePending == null;
    internal bool SubmitOfficeProject(string name, GameGenre genre, GameTheme theme, int months) =>
        CanSubmitOfficeProject && SendOfficeRequest(new(Guid.NewGuid().ToString("N"), SharedOffice.Clock.Revision,
            OfficeVerb.StartProject,"","",0,Plan:new(name?.Trim(),genre,theme,months)));
    internal bool SubmitOfficePublication(string id) => CanSubmitOfficeProject && SendOfficeRequest(
        new(Guid.NewGuid().ToString("N"), SharedOffice.Clock.Revision,OfficeVerb.PublishProject,"",id,0));

    internal void SubmitOffice(OfficeVerb verb,string target,string item,int amount)
    {
        if (!OfficeSeatSnapshotReady || _officePending != null) return;
        long limit = 0;
        string research = null;
        if (verb is OfficeVerb.ListWork or OfficeVerb.Joint or OfficeVerb.Bid) {
            var work = SharedOffice.Desk.Works.FirstOrDefault(w => w.Id == item);
            if (work == null) return;
            limit = verb == OfficeVerb.ListWork ? work.Cost : work.Cost - work.MaxFee + amount;
            if (verb != OfficeVerb.ListWork) {
                research = SharedOffice.Desk.PortResearch.FirstOrDefault(id => !SharedOffice.Technology.CanUse(OfficeSelf,id) && !SharedOffice.Technology.CanUse(target,id));
                if (research == null) { OfficeNotice = "unavailable"; Changed?.Invoke(); return; }
            }
        }
        SendOfficeRequest(new(Guid.NewGuid().ToString("N"),SharedOffice.Clock.Revision,verb,target,item,amount,limit,research));
    }
    private bool SendOfficeRequest(OfficeRequest q)
    {
        if (!q.Valid) return false;
        if (_hosting) OfficeNotice = OfficeGame?.QueueOffice(_room,GameManager.PlayerTechCompany,q);
        else { _officePending = q; _officeSent = System.Environment.TickCount64; OfficeSend(HostId,new(OfficeWireKind.Command,Command:q)); }
        Changed?.Invoke();
        return true;
    }
}
