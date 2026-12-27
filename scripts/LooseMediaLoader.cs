using Godot;
using System.IO;

public partial class LooseMediaLoader : ResourceFormatLoader
{
    public override string[] _GetRecognizedExtensions() => ["png", "svg", "wav", "mp3", "ttf"];
    public override string _GetResourceType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".ttf" => "FontFile", ".wav" => "AudioStreamWAV", ".mp3" => "AudioStreamMP3",
        ".png" or ".svg" => "ImageTexture", _ => ""
    };
    public override bool _HandlesType(StringName type) => type == "Resource" ||
        ClassDB.IsParentClass("ImageTexture", type) || ClassDB.IsParentClass("FontFile", type) ||
        ClassDB.IsParentClass("AudioStreamWAV", type) || ClassDB.IsParentClass("AudioStreamMP3", type);
    public override Variant _Load(string path, string originalPath, bool useSubThreads, int cacheMode)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".ttf":
                var font = new FontFile();
                if (font.LoadDynamicFont(path) == Error.Ok) return font;
                font.Dispose();
                return (int)Error.FileCorrupt;
            case ".mp3": return AudioStreamMP3.LoadFromFile(path);
            case ".wav": return AudioStreamWav.LoadFromFile(path);
            default:
                using (var image = Image.LoadFromFile(path))
                {
                    if (image == null || image.IsEmpty()) return (int)Error.FileCorrupt;
                    return ImageTexture.CreateFromImage(image);
                }
        }
    }
}