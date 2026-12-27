using System.Globalization;
using Godot;

public partial class StudioMultiplayerModApi : Node
{
    private StudioMultiplayer _room;
    private StudioMultiplayerMods _sync;
    internal Node Entry { get; private set; }
    internal string ModId { get; private set; }
    internal string Version { get; private set; }

    internal void Init(StudioMultiplayer room, StudioMultiplayerMods sync, Node entry, string id, string version)
    {
        _room = room;
        _sync = sync;
        Entry = entry;
        ModId = id;
        Version = version;
    }

    internal static string PeerId(ulong peer) => peer == 0 ? "" : peer.ToString(CultureInfo.InvariantCulture);
    internal void Notify(string method, params Variant[] args)
    {
        if (IsInstanceValid(Entry) && !Entry.IsQueuedForDeletion() && Entry.HasMethod(method)) Entry.Call(method, args);
    }

    public bool register_channel(string channel, int schema) => _sync?.Register(this, channel, schema) == true;
    public bool is_host() => _room?.IsHost == true;
    public string local_peer_id() => PeerId(_room?.LocalId ?? 0);
    public string host_peer_id() => PeerId(_room?.HostId ?? 0);
    public string get_state(string channel) => channel == null ? "" : _sync?.Read(this, channel) ?? "";
    public bool set_state(string channel, string json) => _sync?.Set(this, channel, json) == true;
    public bool send_request(string channel, string json) => _sync?.Request(this, channel, json) == true;

    public string company_for_peer(string peerId) =>
        ulong.TryParse(peerId, NumberStyles.None, CultureInfo.InvariantCulture, out var peer)
            ? _room?.CompanyForPeer(peer) ?? "" : "";

    public Godot.Collections.Dictionary get_company_context()
    {
        if (_room?.SharedOffice is not { } view || !_room.OfficeSeatSnapshotReady) return new();
        var companies = new Godot.Collections.Array<Godot.Collections.Dictionary>();
        foreach (var firm in view.Desk.Companies)
            companies.Add(new Godot.Collections.Dictionary { ["id"] = firm.Id, ["name"] = firm.Name,
                ["parent_id"] = firm.ParentId ?? "" });
        return new() { ["schema"] = 1, ["campaign"] = view.Clock.Campaign, ["revision"] = view.Clock.Revision,
            ["month"] = view.Clock.Month, ["self"] = _room.OfficeSelf, ["companies"] = companies };
    }

    public Godot.Collections.Dictionary get_room_info()
    {
        var state = _room?.State;
        if (state == null) return new();
        var peers = new Godot.Collections.Array<string>();
        foreach (var p in state.Players)
            if (p.Connected) peers.Add(PeerId(p.Id));
        return new() { ["round"] = state.Round, ["rounds"] = state.Length,
            ["mode"] = state.Mode.ToString().ToLowerInvariant(), ["phase"] = state.Phase.ToString().ToLowerInvariant(), ["peers"] = peers };
    }
}
