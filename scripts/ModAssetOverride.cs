using Godot;
using System;
using System.Collections.Generic;
using System.IO;

/// <summary>Loose artwork and sound from applied mods, in the same order as their data overrides.</summary>
public static class ModAssetOverride
{
    private static readonly Dictionary<string, string> Paths = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Resource> Cache = new(StringComparer.Ordinal);
    private static readonly List<ModManifest> Applied = new();
    private static readonly HashSet<string> Media = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".svg", ".wav", ".ogg", ".mp3" };

    internal static void Clear() { Applied.Clear(); Cache.Clear(); Paths.Clear(); }
    internal static void Apply(ModManifest mod)
    {
        Applied.Add(mod);
        Index(mod.Folder + "/assets", "");
    }
    private static void Index(string folder, string prefix)
    {
        using var directory = DirAccess.Open(folder);
        if (directory == null) return;
        foreach (string child in directory.GetDirectories())
            if (!child.StartsWith('.') && !directory.IsLink(child)) Index(folder + "/" + child, prefix + child + "/");
        foreach (string file in directory.GetFiles())
        {
            if (!Media.Contains(Path.GetExtension(file)) || directory.IsLink(file)) continue;
            string relative = prefix + file;
            string key = relative.StartsWith("assets/", StringComparison.Ordinal) ? "res://" + relative : "res://assets/" + relative;
            Paths[key] = folder + "/" + file;
            Cache.Remove(key);
        }
    }
    public static void Initialize() => Refresh();
    public static void Refresh()
    {
        Paths.Clear(); Cache.Clear();
        foreach (var mod in Applied) Index(mod.Folder + "/assets", "");
    }
    public static bool HasOverride(string resPath) => Paths.ContainsKey(resPath);
    public static string GetOverridePath(string resPath) => Paths.GetValueOrDefault(resPath);
    public static T Load<T>(string resPath) where T : class
    {
        if (Paths.TryGetValue(resPath, out var path))
        {
            if (!Cache.TryGetValue(resPath, out var media)) Cache[resPath] = media = Decode(path);
            if (media is T typed) return typed;
        }
        return ResourceLoader.Exists(resPath) ? ResourceLoader.Load<T>(resPath) : null;
    }
    private static Resource Decode(string path)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".mp3": return AudioStreamMP3.LoadFromFile(path);
            case ".ogg": return AudioStreamOggVorbis.LoadFromFile(path);
            case ".wav": return AudioStreamWav.LoadFromFile(path);
            default:
                using (var image = Image.LoadFromFile(path))
                    return image != null && !image.IsEmpty() ? ImageTexture.CreateFromImage(image) : null;
        }
    }
}
