using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Godot;

internal sealed record StudioModChannel(string Mod, string Version, string Channel, int Schema);
internal sealed record StudioModPacket(StudioModChannel Route, string Json);

internal sealed class StudioMultiplayerMods
{
    private const int MaxChannels = 12;
    private const int MaxModChannels = 4;
    private readonly StudioMultiplayer _room;
    private readonly Dictionary<string, StudioMultiplayerModApi> _mods = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Mod, string Name), Channel> _channels = new();
    private readonly Dictionary<ulong, HashSet<StudioModChannel>> _remote = new();
    private readonly HashSet<(ulong Peer, StudioModChannel Route)> _unsent = new();
    private readonly Dictionary<ulong, (long Window, int Count)> _requests = new();
    private bool _connected;
    private StudioMultiplayerModApi _registering;

    private sealed class Channel(int schema)
    {
        public int Schema { get; } = schema;
        public string Json { get; set; } = "";
        public long NextWrite { get; set; }
    }

    internal StudioMultiplayerMods(StudioMultiplayer room) => _room = room;

    internal void Load()
    {
        foreach (var mod in ModManager.MultiplayerMods().Take(MaxChannels))
        {
            if (!ValidToken(mod.Id, 80) || !ValidToken(mod.Version, 32)) continue;
            var script = ResourceLoader.Load<GDScript>(mod.MultiplayerEntry, cacheMode: ResourceLoader.CacheMode.IgnoreDeep);
            if (script == null) continue;
            var entry = new Node { Name = "RoomMod_" + mod.Id };
            entry.SetScript(script);
            if (!entry.HasMethod("OnMultiplayerLoad")) { entry.Free(); continue; }
            var api = new StudioMultiplayerModApi();
            api.Init(_room, this, entry, mod.Id, mod.Version);
            _mods.Add(mod.Id, api);
            entry.AddChild(api);
            _room.AddChild(entry);
            _registering = api;
            try { entry.Call("OnMultiplayerLoad", api); }
            finally { _registering = null; }
        }
    }

    internal bool Register(StudioMultiplayerModApi api, string name, int schema) => _registering == api
        && ValidToken(name, 32) && schema is >= 1 and <= 65535 && _channels.Count < MaxChannels
        && _channels.Keys.Count(key => key.Mod == api.ModId) < MaxModChannels
        && _channels.TryAdd((api.ModId, name), new Channel(schema));

    internal StudioModChannel[] Advertise() => _channels.Select(pair =>
        new StudioModChannel(pair.Key.Mod, _mods[pair.Key.Mod].Version, pair.Key.Name, pair.Value.Schema)).ToArray();

    internal void ObserveChannels(ulong peer, StudioModChannel[] channels)
    {
        if (channels is not { Length: <= MaxChannels }) return;
        var matching = new HashSet<StudioModChannel>();
        foreach (var channel in channels)
            if (channel != null && ValidToken(channel.Mod, 80) && ValidToken(channel.Channel, 32)
                && _mods.TryGetValue(channel.Mod, out var api) && channel.Version == api.Version
                && _channels.TryGetValue((channel.Mod, channel.Channel), out var local) && channel.Schema == local.Schema)
                matching.Add(channel);
        _remote[peer] = matching;
    }

    private bool Matches(ulong peer, StudioModChannel channel) => _remote.TryGetValue(peer, out var available) && available.Contains(channel);

    internal void ObserveRoom()
    {
        bool first = !_connected;
        _connected = true;
        foreach (var api in _mods.Values)
        {
            if (first) api.Notify("OnMultiplayerConnected");
            api.Notify("OnMultiplayerRoomChanged");
        }
    }

    internal void End()
    {
        _connected = false;
        foreach (var api in _mods.Values)
        {
            api.Notify("OnMultiplayerClosed");
            api.Entry.QueueFree();
        }
        _mods.Clear();
        _channels.Clear();
        _remote.Clear();
        _unsent.Clear();
        _requests.Clear();
    }

    internal void PeerLeft(ulong peer)
    {
        _remote.Remove(peer);
        _unsent.RemoveWhere(item => item.Peer == peer);
        _requests.Remove(peer);
    }

    internal void ReplayTo(ulong peer)
    {
        if (!_remote.TryGetValue(peer, out var routes)) return;
        foreach (var route in routes)
            if (_channels[(route.Mod, route.Channel)].Json.Length > 0) Deliver(peer, route);
    }

    internal void RetryPending(ulong peer)
    {
        foreach (var item in _unsent.Where(item => item.Peer == peer).ToArray()) Deliver(peer, item.Route);
    }

    private void Deliver(ulong peer, StudioModChannel route)
    {
        var packet = new StudioModPacket(route, _channels[(route.Mod, route.Channel)].Json);
        if (_room.SendMod(peer, StudioMessageKind.ModState, packet)) _unsent.Remove((peer, route));
        else _unsent.Add((peer, route));
    }

    internal string Read(StudioMultiplayerModApi api, string name) => _channels.GetValueOrDefault((api.ModId, name))?.Json ?? "";

    internal bool Set(StudioMultiplayerModApi api, string name, string json)
    {
        if (!_connected || !_room.IsHost || !_channels.TryGetValue((api.ModId, name), out var channel) || !ValidJson(json)) return false;
        if (json == channel.Json) return true;
        long now = System.Environment.TickCount64;
        if (now < channel.NextWrite) return false;
        channel.NextWrite = now + 125;
        channel.Json = json;
        var route = new StudioModChannel(api.ModId, api.Version, name, channel.Schema);
        foreach (var peer in _room.State.Players)
            if (peer.Connected && peer.Id != _room.LocalId && Matches(peer.Id, route)) Deliver(peer.Id, route);
        api.Notify("OnMultiplayerState", name, json);
        return true;
    }

    internal bool Request(StudioMultiplayerModApi api, string name, string json)
    {
        long now = System.Environment.TickCount64;
        if (!_connected || _room.IsHost || !_channels.TryGetValue((api.ModId, name), out var channel) || now < channel.NextWrite || !ValidJson(json)) return false;
        var route = new StudioModChannel(api.ModId, api.Version, name, channel.Schema);
        if (!Matches(_room.HostId, route) || !_room.SendMod(_room.HostId, StudioMessageKind.ModRequest, new(route, json))) return false;
        channel.NextWrite = now + 125;
        return true;
    }

    internal void Receive(ulong peer, StudioModPacket packet, bool request)
    {
        if (!_connected || packet?.Route is not { } route || !Matches(peer, route)) return;
        var api = _mods[route.Mod];
        var channel = _channels[(route.Mod, route.Channel)];
        if (request)
        {
            long now = System.Environment.TickCount64;
            var limit = _requests.GetValueOrDefault(peer);
            if (now >= limit.Window) limit = (now + 1000, 0);
            if (limit.Count >= 8) return;
            _requests[peer] = (limit.Window, limit.Count + 1);
        }
        if (!ValidJson(packet.Json)) return;
        if (request) api.Notify("OnMultiplayerRequest", StudioMultiplayerModApi.PeerId(peer), route.Channel, packet.Json);
        else if (packet.Json != channel.Json)
        {
            channel.Json = packet.Json;
            api.Notify("OnMultiplayerState", route.Channel, packet.Json);
        }
    }

    private static bool ValidToken(string text, int max) => text != null && text.Length > 0 && text.Length <= max
        && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');

    private static bool ValidJson(string text)
    {
        if (text == null || text.Length is < 2 or > 1024 || Encoding.UTF8.GetByteCount(text) > 1024) return false;
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 12 });
            return doc.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException) { return false; }
    }
}
