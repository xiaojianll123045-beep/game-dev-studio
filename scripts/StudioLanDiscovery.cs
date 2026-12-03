using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

internal sealed class StudioLanDiscovery : IDisposable
{
    private const int Port = 42481;
    private static readonly string Query = $"GameTycoon/lobby/search/{StudioMultiplayer.Protocol}";
    private static readonly string Reply = $"GameTycoon/lobby/room/{StudioMultiplayer.Protocol}/";
    private readonly UdpClient _socket;
    private readonly byte[] _offer;
    private readonly long _until;
    private bool _repeated;
    internal bool Finished => _offer == null && Environment.TickCount64 > _until;

    private StudioLanDiscovery(UdpClient socket, byte[] offer = null)
    {
        _socket = socket;
        _offer = offer;
        _until = Environment.TickCount64 + 3300;
    }

    internal static StudioLanDiscovery Listen(int gamePort)
    {
        try { return new StudioLanDiscovery(new UdpClient(Port), Encoding.ASCII.GetBytes(Reply + gamePort.ToString(CultureInfo.InvariantCulture))); }
        catch (SocketException) { return null; }
    }

    internal static StudioLanDiscovery Search()
    {
        UdpClient socket = null;
        try
        {
            socket = new UdpClient(0) { EnableBroadcast = true };
            var discovery = new StudioLanDiscovery(socket);
            discovery.Broadcast();
            return discovery;
        }
        catch (SocketException) { socket?.Dispose(); return null; }
    }

    private void Broadcast()
    {
        byte[] packet = Encoding.ASCII.GetBytes(Query);
        _socket.Send(packet, packet.Length, new IPEndPoint(IPAddress.Broadcast, Port));
    }

    internal void Pump(HashSet<string> rooms = null)
    {
        try
        {
            if (_offer == null && !_repeated && Environment.TickCount64 >= _until - 2100)
            {
                _repeated = true;
                Broadcast();
            }
            for (int i = 0; i < 20 && _socket.Available > 0; i++)
            {
                IPEndPoint remote = new(IPAddress.Any, 0);
                byte[] packet = _socket.Receive(ref remote);
                if (packet.Length > 96) continue;
                string message = Encoding.ASCII.GetString(packet);
                if (_offer != null)
                {
                    if (message == Query) _socket.Send(_offer, _offer.Length, remote);
                }
                else if (rooms is { Count: < 16 } && message.StartsWith(Reply, StringComparison.Ordinal)
                    && int.TryParse(message.AsSpan(Reply.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int port)
                    && port is >= 1024 and <= 65535 && remote.Port == Port)
                    rooms.Add(new IPEndPoint(remote.Address, port).ToString());
            }
        }
        catch (SocketException) { /* Direct IP remains available if discovery is blocked. */ }
    }

    public void Dispose() => _socket.Dispose();
}
