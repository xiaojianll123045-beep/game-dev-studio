using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal static class RecordCollection
{
    internal static readonly string[] TrackIds = { "casa_bossa_nova", "thinking_music" };
    private static readonly string[] Titles = { "Casa Bossa Nova", "Thinking Music" };
    private static readonly HashSet<string> RetiredPreviewIds = new(StringComparer.Ordinal) {
        "last_train", "window_seat", "paper_map", "salt_air", "blue_hour", "homebound"
    };
    private static readonly HashSet<string> Library = new(StringComparer.Ordinal);
    private static bool _loaded;
    private const string ProfilePath = "user://record_collection.json";
    internal static string Selected { get; private set; } = "";
    internal static string LastCollected { get; private set; } = "";
    internal static bool Complete => Count == TrackIds.Length;
    internal static int Count { get { LoadProfile(); return Library.Count; } }
    internal static string Title(string id) {
        int index = Array.IndexOf(TrackIds, id);
        if (index >= 0) return Titles[index];
        return Loc.CurrentLang == 0 ? "主菜单原曲" : Loc.Inline("Original menu theme");
    }
    internal static string PathFor(string id) {
        int index = Array.IndexOf(TrackIds, id);
        return index < 0 ? "res://assets/sounds/bgm_加载.wav" : $"res://assets/sounds/{Titles[index]}.mp3";
    }
    internal static bool Owns(string id) { LoadProfile(); return Library.Contains(id); }

    internal static void LoadProfile()
    {
        if (_loaded) return;
        _loaded = true;
        string path = ProjectSettings.GlobalizePath(ProfilePath);
        if (!File.Exists(path)) return;
        try {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            var records = ReadTracks(root.GetProperty("tracks"));
            string selected = root.GetProperty("selected").GetString() ?? "";
            Library.UnionWith(records);
            Selected = Library.Contains(selected) ? selected : "";
            if (root.TryGetProperty("lastCollected", out var last) && last.ValueKind == JsonValueKind.String && Library.Contains(last.GetString()))
                LastCollected = last.GetString();
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException) {
            GD.PushWarning($"Unable to read record collection: {e.Message}");
        }
    }

    internal static void RestoreFromStudioSaves()
    {
        if (Complete) return;
        foreach (var entry in StudioSaveLibrary.List().Where(entry => entry.Valid))
        {
            try
            {
                using var doc = SaveFileIO.Read(entry.Path);
                if (!doc.RootElement.TryGetProperty("recordShop", out var block)) continue;
                var records = GameManager.ReadRecordShop(block);
                Merge(records.library, records.lastCollected);
                if (Complete) break;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
                InvalidOperationException or FormatException or KeyNotFoundException)
            {
                GD.PushWarning($"Unable to read record collection from save: {error.Message}");
            }
        }
    }

    internal static void Merge(IEnumerable<string> tracks, string lastCollected = "")
    {
        LoadProfile();
        bool changed = false;
        foreach (string id in tracks) if (Array.IndexOf(TrackIds, id) >= 0) changed |= Library.Add(id);
        if ((changed || LastCollected.Length == 0) && Library.Contains(lastCollected) && LastCollected != lastCollected)
        {
            LastCollected = lastCollected;
            changed = true;
        }
        if (changed) SaveProfile(Selected);
    }

    internal static bool Select(string id)
    {
        LoadProfile();
        if (id == null || id.Length > 0 && !Library.Contains(id)) return false;
        if (!SaveProfile(id)) return false;
        Selected = id;
        return true;
    }

    private static bool SaveProfile(string selected)
    {
        string path = ProjectSettings.GlobalizePath(ProfilePath);
        string temp = path + ".tmp";
        try {
            File.WriteAllText(temp, JsonSerializer.Serialize(new { tracks = TrackIds.Where(Library.Contains), selected, lastCollected = LastCollected }));
            File.Move(temp, path, true);
            return true;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            GD.PushWarning($"Unable to save record collection: {e.Message}");
            return false;
        }
    }

    internal static HashSet<string> ReadTracks(JsonElement array)
    {
        var tracks = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in array.EnumerateArray()) {
            string id = value.GetString();
            if (RetiredPreviewIds.Contains(id)) continue;
            if (Array.IndexOf(TrackIds, id) < 0 || !tracks.Add(id)) throw new JsonException("Invalid record collection");
        }
        return tracks;
    }
}

public partial class GameManager
{
    internal const int RecordDrawPrice = 10_000_000;
    private Guid? _recordSeed;
    // Saving an untouched shop must not advance a campaign cursor. Use its private domain once the scene owns a seed.
    private Guid RecordSeed => _recordSeed ??= ReplayStreams is {} state
        ? RecordCampaignSeed(state)
        : Guid.NewGuid();
    private static Guid RecordCampaignSeed(IndustryReplayState state)
    {
        Span<byte> bytes = stackalloc byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(bytes, state.DomainSeed("record-shop/a"));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], state.DomainSeed("record-shop/b"));
        return new Guid(bytes);
    }
    private long _recordRounds;
    private HashSet<string> _playerRecords = new(), _rivalRecords = new();
    // Profile unlocks are shared by the menu. Draw receipts and the shelf in a replay use this slot's ownership.
    private bool ShopOwns(string track) => ReplayStreams != null ? _playerRecords.Contains(track) : RecordCollection.Owns(track);
    private int ShopCount => ReplayStreams != null ? _playerRecords.Count : RecordCollection.Count;
    private bool _drawingRecords;
    internal readonly record struct RecordRound(string Player, string Rival, bool PlayerNew, bool RivalNew);

    // Stable across reloads. Two independent samples with replacement; the opponent never takes a player's copy.
    private static (string player, string rival) RecordPair(Guid seed, long round)
    {
        byte[] bytes = SHA256.HashData(Encoding.ASCII.GetBytes(FormattableString.Invariant($"{seed:N}/{round}")));
        int index = 0, count = RecordCollection.TrackIds.Length;
        string NextTrack() {
            while (true) {
                if (index == bytes.Length) { bytes = SHA256.HashData(bytes); index = 0; }
                int n = bytes[index++];
                if (n < 256 - 256 % count) return RecordCollection.TrackIds[n % count];
            }
        }
        return (NextTrack(), NextTrack());
    }

    internal bool TryDrawRecords(out RecordRound result)
    {
        result = default;
        if (_drawingRecords || _recordRounds == long.MaxValue || _res.Money < RecordDrawPrice) return false;
        _drawingRecords = true;
        try {
            var (player, rival) = RecordPair(RecordSeed, _recordRounds);
            if (!_res.SpendMoney(RecordDrawPrice, "record_draw")) return false;
            _recordRounds++;
            bool newForPlayer = !ShopOwns(player);
            bool newForRival = _rivalRecords.Add(rival);
            _playerRecords.Add(player);
            RecordCollection.Merge(_playerRecords, newForPlayer ? player : "");
            result = new(player, rival, newForPlayer, newForRival);
            return true;
        } finally { _drawingRecords = false; }
    }

    private string SaveRecordShop() => JsonSerializer.Serialize(new {
        seed = RecordSeed, rounds = _recordRounds, player = _playerRecords, rival = _rivalRecords,
        // Mirror the profile library into regular game saves for cross-PC restore.
        library = RecordCollection.TrackIds.Where(RecordCollection.Owns),
        lastCollected = RecordCollection.LastCollected
    });
    internal static (Guid seed, long rounds, HashSet<string> player, HashSet<string> rival, HashSet<string> library, string lastCollected) ReadRecordShop(JsonElement block)
    {
        Guid seed = block.GetProperty("seed").GetGuid();
        long rounds = block.GetProperty("rounds").GetInt64();
        var player = RecordCollection.ReadTracks(block.GetProperty("player"));
        var rival = RecordCollection.ReadTracks(block.GetProperty("rival"));
        var library = RecordCollection.ReadTracks(block.GetProperty("library"));
        if (rounds < Math.Max(player.Count, rival.Count) || !player.IsSubsetOf(library)) throw new JsonException("Invalid record shop history");
        string lastCollected = block.TryGetProperty("lastCollected", out var last) && last.ValueKind == JsonValueKind.String
            && library.Contains(last.GetString()) ? last.GetString() : "";
        return (seed, rounds, player, rival, library, lastCollected);
    }
    private void RestoreRecordShop(JsonElement root)
    {
        if (root.TryGetProperty("recordShop", out var block)) {
            var data = ReadRecordShop(block);
            (_recordSeed, _recordRounds, _playerRecords, _rivalRecords) = (data.seed, data.rounds, data.player, data.rival);
            RecordCollection.Merge(data.library, data.lastCollected);
            return;
        }
        _recordSeed = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(root.GetRawText())).AsSpan(0, 16));
        _recordRounds = 0;
        _playerRecords.Clear();
        _rivalRecords.Clear();
    }
}
