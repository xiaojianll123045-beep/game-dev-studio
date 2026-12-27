using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// Only decoded pixels from enabled loose mods are kept for the current session.
internal static class EmployeePortraitMods
{
    private sealed record Portrait(Image Pixels, Texture2D Texture, string Name);
    private static readonly Dictionary<string, Portrait> Slots = new(StringComparer.Ordinal);
    private const int MaxBytes = 2 * 1024 * 1024, MaxSide = 512;

    internal static void Clear() => Slots.Clear();

    internal static void Apply(ModManifest mod)
    {
        foreach (var (slot, relative) in mod.EmployeePortraits)
        {
            if (slot is not ("default" or "founder")) continue;
            try
            {
                var pixels = ReadPng(mod.Folder, relative);
                Slots[slot] = new Portrait(pixels, ImageTexture.CreateFromImage(pixels), mod.Name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or NotSupportedException)
            {
                ModManager.LoadErrors.Add($"[{mod.Name}] employee_portraits.{slot}: {ex.Message}");
            }
        }
    }

    private static Image ReadPng(string folder, string relative)
    {
        if (string.IsNullOrEmpty(relative) || !relative.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Expected a relative PNG path.");
        string path = ProjectSettings.GlobalizePath(folder);
        foreach (var part in relative.Replace('\\', '/').Split('/'))
        {
            if (part.Length == 0 || part.StartsWith('.') || part.EndsWith('.') || part.EndsWith(' ') ||
                part.Any(c => !(char.IsLetterOrDigit(c) || c is ' ' or '_' or '-' or '.')) ||
                System.Text.RegularExpressions.Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|(?:COM|LPT)[0-9¹²³])(?:\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                throw new InvalidDataException("Invalid PNG path component.");
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked paths are unsupported.");
            path = Path.Combine(path, part);
        }
        if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new InvalidDataException("Expected a regular PNG file.");
        using var stream = File.OpenRead(path);
        if (stream.Length is < 33 or > MaxBytes) throw new InvalidDataException("PNG size out of bounds.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (!bytes.AsSpan(0, 8).SequenceEqual(new byte[] {137, 80, 78, 71, 13, 10, 26, 10}) ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(8)) != 13 || !bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16)) is 0 or > MaxSide ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20)) is 0 or > MaxSide)
            throw new InvalidDataException("Invalid PNG header or dimensions.");
        var image = new Image();
        if (image.LoadPngFromBuffer(bytes) == Error.Ok) return image;
        image.Dispose();
        throw new InvalidDataException("Invalid PNG image data.");
    }

    private static Portrait Override(Employee employee) =>
        employee.IsFounder && Slots.TryGetValue("founder", out var portrait) ? portrait : Slots.GetValueOrDefault("default");

    internal static Texture2D Texture(Employee employee, int index) =>
        Override(employee)?.Texture ?? SupporterCosmetics.Thumbnail(SupporterCosmetics.OutfitAt(index));
    internal static string Caption(Employee employee, int index) =>
        Override(employee)?.Name ?? SupporterCosmetics.OutfitAt(index)?.DisplayName;
    internal static Image ReadImage(Employee employee, int index) => Override(employee) is { } portrait
        ? (Image)portrait.Pixels.Duplicate() : SupporterCosmetics.OutfitAt(index)?.ReadIcon();
}
