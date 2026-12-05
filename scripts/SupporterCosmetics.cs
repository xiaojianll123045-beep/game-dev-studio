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

        internal PackedScene Scene;
        internal Texture2D Icon;
    }
    private static readonly Dictionary<string, Asset> Assets = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Script> PoseScripts = new();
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
        PoseScripts.Clear();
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
                    if (!FileAccess.FileExists($"{dlc.Folder}/models/{id}.glb")) continue;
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
        using var image = Image.LoadFromFile($"{asset.Folder}/icons/{asset.Id}.png");
        if (image == null || image.IsEmpty()) return null;
        return asset.Icon = ImageTexture.CreateFromImage(image);
    }

    internal static Node3D Instantiate(Asset asset)
    {
        if (asset == null) return null;
        if (asset.Scene == null)
        {
            using var document = new GltfDocument();
            using var state = new GltfState();
            if (document.AppendFromBuffer(FileAccess.GetFileAsBytes($"{asset.Folder}/models/{asset.Id}.glb"), asset.Folder, state) != Error.Ok) return null;
            var prototype = document.GenerateScene(state);
            if (prototype == null) return null;
            var packed = new PackedScene();
            var err = packed.Pack(prototype);
            prototype.Free();
            if (err != Error.Ok) return null;
            asset.Scene = packed;
        }
        return asset.Scene.Instantiate<Node3D>();
    }

    internal static Node3D SeatedOutfit(string id)
    {
        var asset = Get(id);
        if (asset?.Category != "outfit") return null;
        if (!PoseScripts.TryGetValue(asset.Folder, out var script))
        {
            script = ResourceLoader.Load<Script>(asset.Folder + "/wardrobe.gd");
            PoseScripts[asset.Folder] = script;
        }
        if (script == null) return null;
        var model = Instantiate(asset);
        if (model != null && script.Call("seat_at_desk", model).AsBool()) return model;
        model?.Free();
        return null;
    }

    internal static Node3D DecorationModel(string id)
    {
        var asset = Get(id[FurniturePrefix.Length..]);
        var model = Instantiate(asset);
        var root = new Node3D { Name = id };
        if (model != null)
        {
            // Exhibit sets are built on four-metre display plinths. Each office tile is one metre.
            if (asset.Category == "exhibit") model.Scale = Vector3.One * .235f;
            root.AddChild(model);
        }
        else
        {
            root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new(.52f,.035f,.52f) }, Position = new(0,.0175f,0),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("858786") } });
        }
        return root;
    }
}
