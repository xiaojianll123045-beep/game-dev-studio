using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

internal sealed class WorldMapGeometry
{
    internal sealed record Region(string Id, Vector2 Anchor);

    private const string Asset = "world_map/world_map.json";
    private static readonly Lazy<WorldMapGeometry> Instance = new(ReadAsset);
    private readonly byte[] _regionIds;

    private WorldMapGeometry(int width, int height, byte[] regionIds, Region[] regions, Vector2[][] coastlines)
    {
        Width = width;
        Height = height;
        _regionIds = regionIds;
        Regions = Array.AsReadOnly(regions);
        Coastlines = Array.AsReadOnly(coastlines);
    }

    internal int Width { get; }
    internal int Height { get; }
    internal IReadOnlyList<Region> Regions { get; }
    internal IReadOnlyList<Vector2[]> Coastlines { get; }

    internal static WorldMapGeometry Load() => Instance.Value;

    internal Image CreateRegionIdImage() => Image.CreateFromData(Width, Height, false, Image.Format.L8, _regionIds);

    internal string HitTest(Vector2 normalized)
    {
        if (!float.IsFinite(normalized.X) || !float.IsFinite(normalized.Y) ||
            normalized.X < 0 || normalized.Y < 0 || normalized.X > 1 || normalized.Y > 1)
            return null;

        int x = Math.Min((int)(normalized.X * Width), Width - 1);
        int y = Math.Min((int)(normalized.Y * Height), Height - 1);
        byte id = _regionIds[y * Width + x];
        return id == 0 ? null : Regions[id - 1].Id;
    }

    private static WorldMapGeometry ReadAsset()
    {
        using var document = JsonDocument.Parse(LooseData.ReadText(Asset));
        var root = document.RootElement;
        int width = root.GetProperty("width").GetInt32();
        int height = root.GetProperty("height").GetInt32();
        if (width is < 1 or > 4096 || height is < 1 or > 4096)
            throw new InvalidDataException("Invalid world map dimensions.");

        var regions = root.GetProperty("regions").EnumerateArray().Select(entry =>
        {
            var anchor = entry.GetProperty("anchor");
            return new Region(entry.GetProperty("id").GetString(), new Vector2(anchor[0].GetSingle(), anchor[1].GetSingle()));
        }).ToArray();
        if (!regions.Select(region => region.Id).SequenceEqual(EconomicRegionCatalog.ActiveIds))
            throw new InvalidDataException("World map IDs are out of sync with the economic region catalog.");

        byte[] ids = Decode(root.GetProperty("regionBytes"), width * height);
        if (ids.Any(id => id > regions.Length))
            throw new InvalidDataException("Invalid world map region pixel.");

        int coastLength = root.GetProperty("coastLength").GetInt32();
        if (coastLength is < 0 or > 4 * 1024 * 1024)
            throw new InvalidDataException("Invalid world map coastline size.");
        var coastlines = ReadCoastlines(Decode(root.GetProperty("coastBytes"), coastLength));
        var map = new WorldMapGeometry(width, height, ids, regions, coastlines);
        if (regions.Any(region => map.HitTest(region.Anchor) != region.Id))
            throw new InvalidDataException("World map anchor lies outside its region.");
        return map;
    }

    private static byte[] Decode(JsonElement data, int size)
    {
        using var buffer = new MemoryStream(data.GetBytesFromBase64(), writable: false);
        using var zlib = new ZLibStream(buffer, CompressionMode.Decompress);
        byte[] decoded = new byte[size];
        zlib.ReadExactly(decoded);
        if (zlib.ReadByte() != -1)
            throw new InvalidDataException("World map payload exceeds the expected length.");
        return decoded;
    }

    private static Vector2[][] ReadCoastlines(byte[] bytes)
    {
        int offset = 0;
        var lines = new List<Vector2[]>();
        ushort ReadU16()
        {
            if (offset + sizeof(ushort) > bytes.Length)
                throw new InvalidDataException("Incomplete world map coastline.");
            ushort value = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset, sizeof(ushort)));
            offset += sizeof(ushort);
            return value;
        }

        while (offset < bytes.Length)
        {
            int count = ReadU16();
            if (count < 2 || count > (bytes.Length - offset) / (2 * sizeof(ushort)))
                throw new InvalidDataException("Invalid world map coastline vertex count.");
            var points = new Vector2[count];
            for (int i = 0; i < count; i++)
                points[i] = new Vector2(ReadU16() / 65535f, ReadU16() / 65535f);
            lines.Add(points);
        }
        return lines.ToArray();
    }
}
