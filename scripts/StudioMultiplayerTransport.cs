using System;
using Godot;

internal interface IStudioRoomTransport : IDisposable
{
    ulong LocalId { get; }
    ulong HostId { get; }
    string Address { get; }
    string Kind { get; }
    bool Connected { get; }
    event Action Opened;
    event Action<ulong, byte[]> Received;
    event Action<ulong> PeerLeft;
    event Action<string> Failed;
    void Pump();
    bool Send(ulong target, byte[] bytes);
    void SetJoinable(bool joinable);
}

internal sealed class StudioLanTransport : IStudioRoomTransport
{
    internal const int DefaultPort = 42480;
    private readonly ENetMultiplayerPeer _peer = new();
    private readonly bool _host;
    private readonly StudioLanDiscovery _beacon;
    private bool _joinable = true;
    public ulong LocalId => (ulong)_peer.GetUniqueId();
    public ulong HostId => 1;
    public string Address { get; }
    public string Kind => "lan";
    public bool Connected { get; private set; }
    public event Action Opened;
    public event Action<ulong, byte[]> Received;
    public event Action<ulong> PeerLeft;
    public event Action<string> Failed;

    internal StudioLanTransport(bool host, string address, int port)
    {
        _host = host;
        Address = (host ? LanAddress() : address) + ":" + port;
        Error result = host ? _peer.CreateServer(port, StudioMultiplayerMatch.Capacity - 1) : _peer.CreateClient(address, port);
        if (result != Error.Ok)
        {
            _peer.Dispose();
            throw new InvalidOperationException(result.ToString());
        }
        _beacon = host ? StudioLanDiscovery.Listen(port) : null;
        _peer.TransferMode = MultiplayerPeer.TransferModeEnum.Reliable;
        _peer.PeerDisconnected += id =>
        {
            if (!_host && id == 1) Failed?.Invoke("host_left");
            else PeerLeft?.Invoke((ulong)id);
        };
    }

    private static string LanAddress()
    {
        foreach (string address in IP.GetLocalAddresses())
            if (System.Net.IPAddress.TryParse(address, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                && !System.Net.IPAddress.IsLoopback(ip) && !address.StartsWith("169.254.", StringComparison.Ordinal)) return address;
        return "127.0.0.1";
    }

    public void Pump()
    {
        if (_joinable) _beacon?.Pump();
        _peer.Poll();
        var status = _peer.GetConnectionStatus();
        if (!Connected && status == MultiplayerPeer.ConnectionStatus.Connected)
        {
            Connected = true;
            Opened?.Invoke();
        }
        else if (status == MultiplayerPeer.ConnectionStatus.Disconnected)
        {
            Failed?.Invoke(Connected ? "host_left" : "connect_failed");
            return;
        }
        for (int i = 0; i < 32 && _peer.GetAvailablePacketCount() > 0; ++i)
        {
            int sender = _peer.GetPacketPeer();
            byte[] packet = _peer.GetPacket();
            if (sender > 0 && packet.Length <= StudioMultiplayer.MaxPacket) Received?.Invoke((ulong)sender, packet);
        }
    }

    public bool Send(ulong target, byte[] bytes)
    {
        if (!Connected || target == 0 || target > int.MaxValue) return false;
        _peer.SetTargetPeer((int)target);
        return _peer.PutPacket(bytes) == Error.Ok;
    }

    public void SetJoinable(bool joinable)
    {
        if (!_host || _joinable == joinable) return;
        _joinable = joinable;
        _peer.RefuseNewConnections = !joinable;
    }

    public void Dispose()
    {
        Connected = false;
        _beacon?.Dispose();
        _peer.Close();
        _peer.Dispose();
    }
}
