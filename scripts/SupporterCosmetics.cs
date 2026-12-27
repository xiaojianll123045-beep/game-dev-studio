using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

// Loose packages must also work next to an exported executable, without Godot import metadata.
internal static class SupporterCosmetics
{
    internal const string Wardrobe = "supporter_wardrobe", LaunchNight = "supporter_launch_night";
    internal const string FurniturePrefix = "launch_night_";
    internal sealed record Asset(string Id, JsonElement Names, string Category, string Folder)
    {
        internal string DisplayName => NameFor(Loc.CurrentLangCode);
        internal string NameFor(string language)
        {
            foreach (string code in DlcText.Languages(language))
                if (DlcText.Field(Names, DlcText.RowLanguage(code)) is string name) return name;
            return Id;
        }

        internal Texture2D Icon;
        internal Image ReadIcon()
        {
            using var file = FileAccess.Open($"{Folder}/icons/{Id}.png", FileAccess.ModeFlags.Read);
            if (file == null) return null;
            var image = new Image();
            if (image.LoadPngFromBuffer(file.GetBuffer((long)file.GetLength())) == Error.Ok) return image;
            image.Dispose();
            return null;
        }
    }
    private static readonly Dictionary<string, Asset> Assets = new(StringComparer.Ordinal);
    internal static IReadOnlyList<OfficeItem> Furniture { get; private set; } = Array.Empty<OfficeItem>();
    private static Asset[] _outfits = Array.Empty<Asset>();
    internal static Asset OutfitAt(int rosterIndex) => rosterIndex >= 0 && _outfits.Length > 0 ? _outfits[rosterIndex % _outfits.Length] : null;
    internal static bool IsPack(string id) => id is Wardrobe or LaunchNight;
    internal static bool IsOutfitId(string id) => InRange(id, 'P', 28);
    private static bool InRange(string id, char prefix, int max) => id?.Length == 3 && id[0] == prefix &&
        char.IsAsciiDigit(id[1]) && char.IsAsciiDigit(id[2]) && int.TryParse(id.AsSpan(1), out int number) && number >= 1 && number <= max;

    internal static void Refresh()
    {
        Assets.Clear();
        var furniture = new List<OfficeItem>();
        foreach (var dlc in DlcManager.Loaded.Where(d => IsPack(d.Id) && DlcManager.IsDlcEnabled(d.Id)))
        {
            try
            {
                using var doc = JsonDocument.Parse(FileAccess.GetFileAsString(DlcManager.CatalogPath(dlc)));
                foreach (var row in doc.RootElement.EnumerateArray())
                {
                    string id = row.GetProperty("id").GetString(), category = row.GetProperty("category").GetString();
                    bool outfit = category == "outfit" && IsOutfitId(id);
                    if (dlc.Id == Wardrobe && !InRange(id, 'P', 16)) continue;
                    if (!outfit && !InRange(id, 'B', 16) && !InRange(id, 'D', 48)) continue;
                    var asset = new Asset(id, row.Clone(), category, dlc.Folder);
                    if (!Assets.TryAdd(id, asset) || outfit) continue;
                    furniture.Add(new OfficeItem(FurniturePrefix + id, FurniturePrefix + category, asset.NameFor("zh"), asset.NameFor("en"), 0, OfficeEffect.None, 0)
                    { CatalogAsset = asset });
                }
            }
            catch (Exception e) { GD.PushWarning($"Could not read cosmetic pack {dlc.Id}: {e.Message}"); }
        }
        _outfits = Assets.Values.Where(a => a.Category == "outfit").OrderBy(a => a.Id, StringComparer.Ordinal).ToArray();
        Furniture = furniture.AsReadOnly();
    }

    internal static bool IsDecoration(string key) => key != null && key.StartsWith(FurniturePrefix, StringComparison.Ordinal) &&
        (InRange(key[FurniturePrefix.Length..], 'B', 16) || InRange(key[FurniturePrefix.Length..], 'D', 48));
    internal static Asset Get(string id) => id == null ? null : Assets.GetValueOrDefault(id);
    internal static OfficeItem FindDecoration(string key) => Furniture.FirstOrDefault(item => item.Id == key);
    internal static OfficeItem Unavailable(string key) => new(key, "", "已停用的首发之夜装饰", "Inactive Launch Night decoration", 0, OfficeEffect.None, 0);

    internal static Texture2D Thumbnail(Asset asset)
    {
        if (asset == null) return null;
        if (asset.Icon != null) return asset.Icon;
        using var image = asset.ReadIcon();
        if (image == null || image.IsEmpty()) return null;
        return asset.Icon = ImageTexture.CreateFromImage(image);
    }
}
