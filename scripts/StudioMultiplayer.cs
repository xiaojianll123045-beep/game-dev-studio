using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using Steamworks;
using Environment = System.Environment;

internal enum StudioMessageKind { Hello, Ready, Plan, Snapshot, Rejected, Leave, Ping, Reserve, ModState, ModRequest, Office, Career }

internal sealed class StudioMessage
{
    public int Version { get; set; }
    public StudioMessageKind Kind { get; set; }
    public string Room { get; set; }
    public string Name { get; set; }
    public int Round { get; set; }
    public int Choice { get; set; }
    public int TimeLeft { get; set; }
    public StudioPlan Plan { get; set; }
    public StudioMatchState State { get; set; }
    public StudioDlcVersions Dlc { get; set; }
    public StudioCareerPresence Office { get; set; }
    public OfficePacket Career { get; set; }
    public int MusicMs { get; set; }
    public StudioModPacket Extension { get; set; }
    public StudioModChannel[] ModChannels { get; set; }
}

public partial class StudioMultiplayer : Node
{
    internal const int Protocol = 6;
    internal const int MaxPacket = 24 * 1024;
    private const long HandshakeTimeout = 15000;
    private const long PlanningTime = 90000;
    private IStudioRoomTransport _transport;
    private StudioMultiplayerMatch _match;
    private StudioMultiplayerMods _mods;
    private StudioDlcVersions _localDlc = new();
    private long _musicSince;
    private string _sereneFolder;
    private AudioStreamMP3 _roomMusic;
    private int _cachedTrack;
    internal const string SereneDlcId = "serene_music";
    private StudioLanDiscovery _search;
    private readonly HashSet<string> _lanRooms = new(StringComparer.Ordinal);
    private Callback<GameLobbyJoinRequested_t> _invite;
    private readonly Dictionary<ulong, long> _lastSeen = new();
    private long _openedAt, _lastHost, _nextPulse, _roundEnds;
    private string _peerName, _failure, _room;
    private bool _hosting, _joinable;
    internal static StudioMultiplayer Instance { get; private set; }
    internal StudioMatchState State { get; private set; }
    internal string Status { get; private set; }
    internal bool InRoom => _transport != null;
    internal bool IsHost => _hosting;
    internal bool CanStart => _match?.CanStart(LocalId) == true;
    internal ulong LocalId => _transport?.LocalId ?? 0;
    internal ulong HostId => _transport?.HostId ?? 0;
    internal string Address => _transport?.Address ?? "";
    internal string Kind => _transport?.Kind ?? "";
    internal IReadOnlyCollection<string> LanRooms => _lanRooms;
    internal bool Searching => _search != null;
    internal int SecondsLeft => (int)Math.Max(0, (_roundEnds - Environment.TickCount64 + 999) / 1000);
    internal bool CanEnableGovernance => _match?.CanEnableGovernance == true;
    internal bool CanSelectSerene => IsHost && _localDlc.Serene.Length != 0;
    internal bool CanHearSerene => State?.Players.FirstOrDefault(p => p.Id == HostId)?.Dlc.Serene is { Length: > 0 } version
        && version == _localDlc.Serene;
    internal double MusicPosition => State?.SereneTrack > 0 ? Math.Max(0, Environment.TickCount64 - _musicSince) / 1000.0 : 0;
    internal ulong PendingInvite { get; private set; }
    internal event Action Changed;

    public override void _Ready()
    {
        Instance = this;
        ProcessMode = ProcessModeEnum.Always;
        var args = OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).ToArray();
        int flag = Array.IndexOf(args, "+connect_lobby");
        if (flag >= 0 && flag + 1 < args.Length && ulong.TryParse(args[flag + 1], out ulong lobby)) PendingInvite = lobby;
    }

    public override void _Process(double delta)
    {
        if (_invite == null && SteamManager.Initialized)
        {
            _invite = Callback<GameLobbyJoinRequested_t>.Create(request => QueueInvite(request.m_steamIDLobby.m_SteamID));
            SteamNetworkingUtils.InitRelayNetworkAccess();
        }
        if (_search != null)
        {
            int found = _lanRooms.Count;
            _search.Pump(_lanRooms);
            if (_search.Finished)
            {
                StopLanSearch();
                SetStatus(_lanRooms.Count == 0 ? "no_lan_rooms" : null);
            }
            else if (found != _lanRooms.Count) Changed?.Invoke();
        }
        if (_transport == null) return;
        try { _transport.Pump(); }
        catch (Exception error) { GD.PushWarning($"[Multiplayer] {error.Message}"); _failure = "connect_failed"; }
        if (_failure != null)
        {
            if (_hostHandoff != null)
            {
                string failure = _failure;
                _failure = null;
                FailHostHandoff(failure);
            }
            else Leave(_failure, notify: false);
            return;
        }
        long now = Environment.TickCount64;
        int timeout = State?.Phase == StudioMatchPhase.Office ? 90000 : 20000;
        if (!_hosting && (State == null ? now - _openedAt > HandshakeTimeout : now - _lastHost > timeout))
        {
            Leave(State == null ? "connect_failed" : "host_left", notify: false);
            return;
        }
        if (_hosting && State == null && now - _openedAt > HandshakeTimeout) { Leave("connect_failed"); return; }
        if (State?.Phase == StudioMatchPhase.Office) {
            if (PumpHostHandoff(now)) return;
            PumpOffice(now);
            if (_transport == null) return;
        }
        if (_hosting && State?.Phase == StudioMatchPhase.Office && now >= _nextOfficeUpdate)
        {
            _nextOfficeUpdate = now + 1000;
            if (GetTree().CurrentScene is GameManager game && game.NetworkPresence() is { } office)
                UpdateOffice(office);
        }
        if (_hosting && State?.Phase == StudioMatchPhase.Planning && now >= _roundEnds && _match.SettleOverdueRound()) Publish();
        if (now < _nextPulse || !_transport.Connected) return;
        _nextPulse = now + 3000;
        if (_hosting && State != null)
        {
            foreach (var stale in _lastSeen.Where(peer => now - peer.Value > timeout).Select(peer => peer.Key).ToArray()) RemovePeer(stale);
            foreach (var peer in _lastSeen.Keys)
            {
                Send(peer, StudioMessageKind.Ping);
                _mods?.RetryPending(peer);
            }
        }
        else if (!_hosting && State != null) Send(HostId, StudioMessageKind.Ping);
        else if (!_hosting) Send(HostId, StudioMessageKind.Hello, name: _peerName);
    }

    private void QueueInvite(ulong lobby)
    {
        if (InRoom && Kind == "steam" && Address == lobby.ToString()) return;
        PendingInvite = lobby;
        Changed?.Invoke();
    }

    internal void DismissInvite() { PendingInvite = 0; Changed?.Invoke(); }

    internal void SearchLan()
    {
        StopLanSearch();
        _lanRooms.Clear();
        _search = StudioLanDiscovery.Search();
        SetStatus(_search == null ? "no_lan_rooms" : null);
    }

    internal void StopLanSearch()
    {
        _search?.Dispose();
        _search = null;
    }

    internal void InviteFriends() => (_transport as StudioSteamTransport)?.Invite();

    internal void OpenLan(bool host, string name, string address, int port)
        => Open(host, name, () => new StudioLanTransport(host, address, port));

    internal void OpenSteam(bool host, string name, ulong lobby)
    {
        if (!SteamManager.Initialized) { SetStatus("steam_unavailable"); return; }
        if (!host && (lobby == 0 || !new CSteamID(lobby).IsLobby())) { SetStatus("invalid_lobby"); return; }
        Open(host, name, () => new StudioSteamTransport(host, lobby));
    }

    private void Open(bool host, string name, Func<IStudioRoomTransport> create)
    {
        if (InRoom) return;
        StopLanSearch();
        _lanRooms.Clear();
        try { _transport = create(); }
        catch (Exception error) { GD.PushWarning($"[Multiplayer] {error.Message}"); SetStatus(host ? "host_failed" : "connect_failed"); return; }
        _hosting = host;
        _joinable = true;
        _peerName = SanitizeName(string.IsNullOrWhiteSpace(name) && SteamManager.Initialized ? SteamFriends.GetPersonaName() : name);
        _openedAt = Environment.TickCount64;
        _nextPulse = _openedAt + 3000;
        _transport.Opened += OnOpened;
        _transport.Received += OnReceived;
        _transport.PeerLeft += RemovePeer;
        _transport.Failed += reason => _failure ??= reason;
        DetectDlc();
        _mods = new StudioMultiplayerMods(this);
        _mods.Load();
        SetStatus(host ? "creating" : "joining");
    }

    private void DetectDlc()
    {
        if (!DlcManager.HasScanned) DlcManager.ScanAll();
        var enabled = DlcManager.Loaded.Where(d => DlcManager.IsDlcEnabled(d.Id));
        var governance = enabled.FirstOrDefault(d => d.Id == GameManager.CorporateDlcId && d.LoadedScript != null);
        var serene = enabled.FirstOrDefault(d => d.Id == SereneDlcId && Enumerable.Range(1, 4)
            .All(track => FileAccess.FileExists($"{d.Folder}/assets/{track}.mp3")));
        _sereneFolder = serene?.Folder;
        var versions = new StudioDlcVersions(governance?.Version ?? "", serene?.Version ?? "");
        _localDlc = versions.Valid ? versions : new();
    }

    internal AudioStreamMP3 RoomMusic()
    {
        int track = State?.SereneTrack ?? 0;
        if (track == 0 || !CanHearSerene) return null;
        if (_cachedTrack == track) return _roomMusic;
        _cachedTrack = track;
        _roomMusic = AudioStreamMP3.LoadFromFile($"{_sereneFolder}/assets/{track}.mp3");
        if (_roomMusic != null) _roomMusic.Loop = true;
        return _roomMusic;
    }

    private static string SanitizeName(string name)
    {
        string clean = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return GameTitles.LimitName(clean, 28);
    }

    private string JoinName(string supplied)
    {
        if (!string.IsNullOrEmpty(supplied)) return supplied;
        for (int seat = 1; ; seat++)
        {
            string name = Loc.TrF("multiplayer.office_seat", seat);
            if (!_match.State.Players.Any(p => p.Name == name)) return name;
        }
    }

    private void OnOpened()
    {
        if (!_hosting) { Send(HostId, StudioMessageKind.Hello, name: _peerName); return; }
        _room = Guid.NewGuid().ToString("N");
        _match = new StudioMultiplayerMatch(Random.Shared.Next());
        _match.Add(LocalId, JoinName(_peerName), _localDlc);
        Publish();
    }

    internal void Leave(string reason = null, bool notify = true, Action afterLeave = null)
    {
        if (notify && reason == null && TryLeaveHostCareer(afterLeave)) return;
        CloseRoom(reason, notify);
        afterLeave?.Invoke();
    }

    private void CloseRoom(string reason, bool notify)
    {
        if (!_hosting && State?.Phase == StudioMatchPhase.Office && IsInsideTree() &&
            GetTree().CurrentScene is GameManager guestScene)
        {
            Callable.From(() => {
                if (!IsInsideTree() || State != null || !IsInstanceValid(guestScene) || GetTree().CurrentScene != guestScene) return;
                GetTree().Paused = false;
                GetTree().ChangeSceneToFile("res://scenes/menu.tscn");
            }).CallDeferred();
        }
        var previous = _transport;
        if (notify && previous?.Connected == true)
        {
            if (_hosting) { foreach (var id in _lastSeen.Keys) Send(id, StudioMessageKind.Leave); }
            else Send(HostId, StudioMessageKind.Leave);
        }
        _transport = null;
        _match = null;
        _hosting = false;
        State = null;
        _failure = null;
        _room = null;
        ClearHostHandoff();
        ClearOfficeSession();
        _lastSeen.Clear();
        _nextOfficeUpdate = 0;
        _lastOffice = null;
        _roundEnds = 0;
        _mods?.End();
        _mods = null;
        _musicSince = 0;
        _roomMusic = null;
        _cachedTrack = 0;
        _sereneFolder = null;
        previous?.Dispose();
        SetStatus(reason);
    }

    internal void Configure(StudioMatchMode mode, int rounds) { if (_match?.Configure(mode, rounds) == true) Publish(); }
    internal void SetGovernance(bool enabled) { if (_match?.SetGovernance(enabled) == true) Publish(); }
    internal void SetSereneTrack(int track)
    {
        if (_match?.SetSereneTrack(track) != true) return;
        _musicSince = Environment.TickCount64;
        Publish();
    }

    internal void StartMatch()
    {
        if (_match?.Start(LocalId) != true) return;
        _roundEnds = Environment.TickCount64 + PlanningTime;
        Publish();
    }
    internal void Advance()
    {
        if (_match?.Advance() != true) return;
        _roundEnds = Environment.TickCount64 + PlanningTime;
        Publish();
    }

    internal void Ready()
    {
        if (_hosting || State?.Phase != StudioMatchPhase.Lobby) return;
        bool ready = State.Players.First(p => p.Id == LocalId).Ready;
        if (!Send(HostId, StudioMessageKind.Ready, choice: ready ? 2 : 1)) SetStatus("send_failed");
    }

    internal void Submit(StudioPlan plan)
    {
        if (State?.Phase != StudioMatchPhase.Planning || State.Players.Any(p => p.Id == LocalId && p.Ready)) return;
        if (_hosting)
        {
            if (_match.Submit(LocalId, State.Round, plan)) Publish();
            else SetStatus("invalid_plan");
        }
        else if (!Send(HostId, StudioMessageKind.Plan, plan: plan, round: State.Round)) SetStatus("send_failed");
    }

    internal void Reserve(int genre)
    {
        if (State?.Phase != StudioMatchPhase.Planning) return;
        if (_hosting)
        {
            if (_match.Reserve(LocalId, State.Round, genre)) Publish();
        }
        else if (!Send(HostId, StudioMessageKind.Reserve, round: State.Round, choice: genre)) SetStatus("send_failed");
    }

    internal bool SendMod(ulong target, StudioMessageKind kind, StudioModPacket packet) => Send(target, kind, extension: packet);

    private bool Send(ulong target, StudioMessageKind kind, string name = null, StudioPlan plan = null, int round = 0,
        StudioMatchState state = null, int choice = 0, StudioModPacket extension = null, StudioCareerPresence office = null, OfficePacket career = null)
        => _transport?.Send(target, JsonSerializer.SerializeToUtf8Bytes(new StudioMessage
        {
            Version = Protocol, Kind = kind, Room = _room, Name = name, Plan = plan, Round = round, State = kind == StudioMessageKind.Snapshot ? _match?.Observe(target) : state, Choice = choice,
            TimeLeft = _hosting ? SecondsLeft : 0, Dlc = kind == StudioMessageKind.Hello ? _localDlc : null,
            MusicMs = _hosting && State?.SereneTrack > 0 ? (int)Math.Clamp(Environment.TickCount64 - _musicSince, 0, int.MaxValue) : 0,
            Career = career, Office = office?.PublicView(), Extension = extension, ModChannels = kind is StudioMessageKind.Hello or StudioMessageKind.Snapshot ? _mods?.Advertise() : null
        })) == true;

    private void Publish()
    {
        State = _match.State;
        bool joinable = State.Phase is StudioMatchPhase.Lobby or StudioMatchPhase.Office
            && State.Players.Count < StudioMultiplayerMatch.Capacity;
        if (_joinable != joinable)
        {
            _transport.SetJoinable(joinable);
            _joinable = joinable;
        }
        foreach (var player in State.Players)
            if (player.Connected && player.Id != LocalId) Send(player.Id, StudioMessageKind.Snapshot, state: State);
        _mods?.ObserveRoom();
        SetStatus(null);
    }

    private void OnReceived(ulong sender, byte[] data)
    {
        if (data == null || data.Length == 0 || data.Length > MaxPacket || sender == 0 || !_hosting && sender != HostId) return;
        StudioMessage msg;
        try { msg = JsonSerializer.Deserialize<StudioMessage>(data); }
        catch (JsonException) { return; }
        if (msg == null) return;
        if (_hosting) HandleClient(sender, msg);
        else HandleHost(msg);
    }

    private void HandleClient(ulong peer, StudioMessage msg)
    {
        if (msg.Kind == StudioMessageKind.Hello && _match != null)
        {
            if (_hostHandoff != null)
            {
                if (!_lastSeen.ContainsKey(peer)) Send(peer, StudioMessageKind.Rejected);
                return;
            }
            if (msg.Version != Protocol || (!_lastSeen.ContainsKey(peer) && !_match.Add(peer, JoinName(SanitizeName(msg.Name)), msg.Dlc)))
                Send(peer, StudioMessageKind.Rejected);
            else if (_lastSeen.TryAdd(peer, Environment.TickCount64))
            {
                _mods?.ObserveChannels(peer, msg.ModChannels);
                Publish();
            }
            else Send(peer, StudioMessageKind.Snapshot, state: State);
            if (_lastSeen.ContainsKey(peer)) _mods?.ReplayTo(peer);
            return;
        }
        if (!_lastSeen.ContainsKey(peer) || msg.Version != Protocol || msg.Room != _room) return;
        _lastSeen[peer] = Environment.TickCount64;
        if (_hostHandoff != null && msg.Kind != StudioMessageKind.Leave)
        {
            if (msg.Kind == StudioMessageKind.Career) ReceiveHostHandoffReply(peer, msg.Career);
            return;
        }
        switch (msg.Kind)
        {
            case StudioMessageKind.Career:
                if (State.Phase == StudioMatchPhase.Office && _match.Find(peer)?.Connected == true) ReceiveOfficeClient(peer,msg.Career);
                break;
            case StudioMessageKind.Ready:
                // Older guests use choice 0 to toggle readiness.
                if (msg.Choice is >= 0 and <= 2 && _match.Ready(peer, msg.Choice == 0 ? null : msg.Choice == 1)) Publish();
                break;
            case StudioMessageKind.Plan:
                if (msg.Round != State.Round || _match.Find(peer)?.Ready == true) break;
                if (_match.Submit(peer, msg.Round, msg.Plan)) Publish();
                else Send(peer, StudioMessageKind.Rejected, name: "invalid_plan");
                break;
            case StudioMessageKind.Reserve: if (_match.Reserve(peer, msg.Round, msg.Choice)) Publish(); break;
            case StudioMessageKind.ModRequest: _mods?.Receive(peer, msg.Extension, request: true); break;
            case StudioMessageKind.Leave: RemovePeer(peer); break;
        }
    }

    private void HandleHost(StudioMessage msg)
    {
        if (msg.Kind == StudioMessageKind.Rejected)
        {
            if (State == null) _failure = msg.Version == Protocol ? "room_closed" : "incompatible";
            else if (msg.Room == _room) SetStatus("invalid_plan");
            return;
        }
        if (msg.Version != Protocol) { _failure = "incompatible"; return; }
        if (State == null)
        {
            if (msg.Kind != StudioMessageKind.Snapshot || msg.Room?.Length != 32) return;
        }
        else if (msg.Room != _room) return;
        _lastHost = Environment.TickCount64;
        if (msg.Kind == StudioMessageKind.Leave) { _failure = "host_left"; return; }
        if (msg.Kind == StudioMessageKind.Career) {
            if (State?.Phase == StudioMatchPhase.Office && !ReceiveHostHandoffChunk(msg.Career)) ReceiveOfficeHost(msg.Career);
            return;
        }
        if (msg.Kind == StudioMessageKind.ModState) { _mods?.Receive(HostId, msg.Extension, request: false); return; }
        if (msg.Kind == StudioMessageKind.Ping)
        {
            if (State?.Phase == StudioMatchPhase.Planning)
                _roundEnds = Math.Min(_roundEnds, Environment.TickCount64 + Math.Clamp(msg.TimeLeft, 0, 90) * 1000L);
            _musicSince = _musicSince == 0 || State?.SereneTrack == 0 ? 0 : Environment.TickCount64 - Math.Max(0, msg.MusicMs);
            return;
        }
        if (msg.Kind != StudioMessageKind.Snapshot || !ValidState(msg.State)) return;
        if (msg.State.Players[0].Id != HostId || !msg.State.Players.Any(p => p.Id == LocalId && p.Connected && p.Dlc == _localDlc))
        {
            _failure = "room_closed";
            return;
        }
        _room = msg.Room;
        State = msg.State;
        _musicSince = State.SereneTrack == 0 ? 0 : Environment.TickCount64 - Math.Max(0, msg.MusicMs);
        _roundEnds = Environment.TickCount64 + Math.Clamp(msg.TimeLeft, 0, 90) * 1000L;
        _mods?.ObserveChannels(HostId, msg.ModChannels);
        _mods?.ObserveRoom();
        SetStatus(null);
    }

    private static bool ValidState(StudioMatchState state) => state != null && Enum.IsDefined(state.Mode) && Enum.IsDefined(state.Phase)
        && StudioMultiplayerMatch.RoundCounts.Contains(state.Length) && state.Round >= 0 && state.Round <= state.Length
        && state.Players is { Count: >= 1 and <= StudioMultiplayerMatch.Capacity }
        && (state.Phase != StudioMatchPhase.Office || state.Mode == StudioMatchMode.Career)
        && state.Players.All(p => (p?.Office == null || p.Office.Valid) && p?.Name is { Length: > 0 and <= 56 } && p.Reservation is >= -1 and < 5
            && p.Dlc?.Valid == true && p.Subsidiaries is >= 0 and <= 3) && state.History is { Count: <= 8 }
        && (!state.Governance || state.Players[0].Dlc.Governance.Length > 0 && state.Players.All(p => p.Dlc.Governance == state.Players[0].Dlc.Governance))
        && state.SereneTrack is >= 0 and <= 4 && (state.SereneTrack == 0 || state.Players[0].Dlc.Serene.Length > 0)
        && state.History.All(row => row is { Length: <= StudioMultiplayerMatch.Capacity }
            && row.All(release => release?.Name is { Length: > 0 and <= 56 } && release.Plan is { Genre: >= 0 and < 5, Focus: >= 0 and < 4, Budget: >= 0 and < 3 } && Enum.IsDefined(release.Plan.Group)
                && release.Dividends is >= 0 and <= 36))
        && (state.Phase is StudioMatchPhase.Lobby or StudioMatchPhase.Office || state.Market is { Trend: >= 0 and < 5, Bonus: >= 0 and < 5, Focus: >= 0 and < 4, Event: >= 0 and < 4 })
        && state.Players.Select(p => p.Id).Distinct().Count() == state.Players.Count;

    private void RemovePeer(ulong id)
    {
        DropOfficePeer(id);
        _lastSeen.Remove(id);
        _mods?.PeerLeft(id);
        if (_match?.Remove(id) == true) Publish();
    }

    internal void ReportStatus(string status) => SetStatus(status);

    private void SetStatus(string status) { Status = status; Changed?.Invoke(); }

    public override void _ExitTree()
    {
        StopLanSearch();
        Leave(notify: false);
        _invite?.Dispose();
        Instance = null;
    }
}
