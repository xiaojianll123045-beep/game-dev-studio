using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Steamworks;

internal sealed class StudioSteamTransport : IStudioRoomTransport
{
    private const int Channel = 76;
    private const string RoomKey = "studio_multiplayer";
    private const string OwnerKey = "studio_host";
    private readonly HashSet<ulong> _members = new();
    private readonly IntPtr[] _packets = new IntPtr[16];
    private readonly Callback<SteamNetworkingMessagesSessionRequest_t> _sessionRequest;
    private readonly CallResult<LobbyCreated_t> _create;
    private readonly CallResult<LobbyEnter_t> _enter;
    private CSteamID _lobby;
    private bool _waiting = true;
    private bool _disposed;
    private long _refreshAt;

    public ulong LocalId { get; }
    public ulong HostId { get; private set; }
    public string Address => _lobby.m_SteamID.ToString(CultureInfo.InvariantCulture);
    public string Kind => "steam";
    public bool Connected { get; private set; }
    public event Action Opened;
    public event Action<ulong, byte[]> Received;
    public event Action<ulong> PeerLeft;
    public event Action<string> Failed;

    internal StudioSteamTransport(bool host, ulong lobby)
    {
        LocalId = SteamUser.GetSteamID().m_SteamID;
        _sessionRequest = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(AllowSession);
        _create = CallResult<LobbyCreated_t>.Create(OnCreated);
        _enter = CallResult<LobbyEnter_t>.Create(OnEntered);
        var request = host ? SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, StudioMultiplayerMatch.Capacity)
            : SteamMatchmaking.JoinLobby(new CSteamID(lobby));
        if (request == SteamAPICall_t.Invalid)
        {
            _waiting = false;
            Dispose();
            throw new InvalidOperationException("Steam lobby request failed.");
        }
        if (host) _create.Set(request);
        else _enter.Set(request);
    }

    private void OnCreated(LobbyCreated_t response, bool failed)
    {
        _waiting = false;
        if (!failed && response.m_eResult == EResult.k_EResultOK)
        {
            _lobby = new CSteamID(response.m_ulSteamIDLobby);
            HostId = LocalId;
            if (!_disposed && SteamMatchmaking.SetLobbyData(_lobby, OwnerKey, LocalId.ToString(CultureInfo.InvariantCulture))
                && SteamMatchmaking.SetLobbyData(_lobby, RoomKey, StudioMultiplayer.Protocol.ToString(CultureInfo.InvariantCulture)))
            {
                Enter();
                return;
            }
        }
        FinishRequest("connect_failed");
    }

    private void OnEntered(LobbyEnter_t response, bool failed)
    {
        _waiting = false;
        if (!failed && response.m_EChatRoomEnterResponse == (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
        {
            _lobby = new CSteamID(response.m_ulSteamIDLobby);
            HostId = SteamMatchmaking.GetLobbyOwner(_lobby).m_SteamID;
            if (!_disposed && HostId != 0 && SteamMatchmaking.GetLobbyData(_lobby, OwnerKey) == HostId.ToString(CultureInfo.InvariantCulture)
                && SteamMatchmaking.GetLobbyData(_lobby, RoomKey) == StudioMultiplayer.Protocol.ToString(CultureInfo.InvariantCulture))
            {
                Enter();
                return;
            }
            FinishRequest("incompatible");
            return;
        }
        FinishRequest("connect_failed");
    }

    private void FinishRequest(string error)
    {
        if (_disposed) EndLobby();
        else Failed?.Invoke(error);
    }

    private void Enter()
    {
        Connected = true;
        RefreshMembers();
        Opened?.Invoke();
    }

    private IEnumerable<ulong> LobbyMembers()
    {
        for (int i = 0, count = SteamMatchmaking.GetNumLobbyMembers(_lobby); i < count; i++)
            yield return SteamMatchmaking.GetLobbyMemberByIndex(_lobby, i).m_SteamID;
    }

    private bool InRoom(ulong id) => Connected && id != LocalId && (LocalId == HostId || HostId == id) && LobbyMembers().Contains(id);

    private void AllowSession(SteamNetworkingMessagesSessionRequest_t request)
    {
        var identity = request.m_identityRemote;
        if (InRoom(identity.GetSteamID64())) SteamNetworkingMessages.AcceptSessionWithUser(ref identity);
    }

    private static SteamNetworkingIdentity Identity(ulong id)
    {
        var identity = new SteamNetworkingIdentity();
        identity.SetSteamID64(id);
        return identity;
    }

    private void RefreshMembers()
    {
        if (SteamMatchmaking.GetLobbyOwner(_lobby).m_SteamID != HostId)
        {
            Failed?.Invoke("host_left");
            return;
        }
        var current = LobbyMembers().ToHashSet();
        if (!current.Contains(LocalId))
        {
            Failed?.Invoke("host_left");
            return;
        }
        foreach (var departed in _members.Except(current))
        {
            var identity = Identity(departed);
            SteamNetworkingMessages.CloseSessionWithUser(ref identity);
            PeerLeft?.Invoke(departed);
        }
        // The first session request can arrive before Steam updates the lobby member list.
        foreach (ulong joined in current.Except(_members).Where(id => id != LocalId && (LocalId == HostId || id == HostId)))
        {
            var identity = Identity(joined);
            SteamNetworkingMessages.AcceptSessionWithUser(ref identity);
        }
        _members.Clear();
        _members.UnionWith(current.Where(id => id != LocalId));
    }

    public void Pump()
    {
        if (!Connected || _disposed) return;
        long now = Environment.TickCount64;
        if (now >= _refreshAt) { _refreshAt = now + 750; RefreshMembers(); }
        int count = SteamNetworkingMessages.ReceiveMessagesOnChannel(Channel, _packets, _packets.Length);
        for (int i = 0; i < count; i++)
        {
            IntPtr ptr = _packets[i];
            try
            {
                var packet = SteamNetworkingMessage_t.FromIntPtr(ptr);
                ulong sender = packet.m_identityPeer.GetSteamID64();
                if (!InRoom(sender) || packet.m_cbSize <= 0 || packet.m_cbSize > StudioMultiplayer.MaxPacket) continue;
                byte[] bytes = new byte[packet.m_cbSize];
                Marshal.Copy(packet.m_pData, bytes, 0, bytes.Length);
                Received?.Invoke(sender, bytes);
            }
            finally { SteamNetworkingMessage_t.Release(ptr); }
        }
    }

    public bool Send(ulong target, byte[] bytes)
    {
        if (!InRoom(target)) return false;
        var identity = Identity(target);
        var buffer = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            const int flags = Constants.k_nSteamNetworkingSend_Reliable | Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession;
            return SteamNetworkingMessages.SendMessageToUser(ref identity, buffer.AddrOfPinnedObject(), (uint)bytes.Length, flags, Channel) == EResult.k_EResultOK;
        }
        finally { buffer.Free(); }
    }

    public void SetJoinable(bool joinable)
    {
        if (Connected && LocalId == HostId) SteamMatchmaking.SetLobbyJoinable(_lobby, joinable);
    }

    public void Invite() { if (Connected) SteamFriends.ActivateGameOverlayInviteDialog(_lobby); }

    private void EndLobby()
    {
        foreach (ulong id in _members)
        {
            var identity = Identity(id);
            SteamNetworkingMessages.CloseSessionWithUser(ref identity);
        }
        _members.Clear();
        if (_lobby != CSteamID.Nil) SteamMatchmaking.LeaveLobby(_lobby);
        _lobby = CSteamID.Nil;
        _create.Dispose();
        _enter.Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Connected = false;
        _sessionRequest.Dispose();
        // A canceled request can still complete and enter a lobby on Steam's side.
        if (!_waiting && SteamManager.Initialized) EndLobby();
    }
}
