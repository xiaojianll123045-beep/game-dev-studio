using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Map = Godot.Collections.Dictionary;

internal static class DlcEntitlements
{
    private sealed record Product(string Id, uint AppId, string Tier, string[] Grants);
    private static Dictionary<string, Product> _products;
    private static HashSet<string> _owned = new(StringComparer.Ordinal);
    private static HashSet<string> _preview = new(StringComparer.Ordinal);

    private static Dictionary<string, Product> Products => _products ??= LoadProducts();
    private static Dictionary<string, Product> LoadProducts()
    {
        var products = ReadProducts();
        foreach (var product in products.Values.Where(p => p.AppId == 0))
            DlcManager.LogModError($"DLC {product.Id}: invalid or missing res://scripts/dlc_products.json or AppId=0; verify game files.");
        return products;
    }
    internal static bool Configured(string sku) => Known(sku) && Products[sku].AppId != 0;
    private static bool _steamReady;
    private static Dictionary<string, Product> ReadProducts()
    {
        // Preserve the official SKU reservations even if the export omitted the table.
        // App IDs intentionally remain zero here: only the shipped res:// table can grant licenses.
        var fallback = new Dictionary<string, Product>(StringComparer.Ordinal)
        {
            ["developer_supporter_basic"] = new("developer_supporter_basic", 0, "basic", []),
            ["developer_supporter_deluxe"] = new("developer_supporter_deluxe", 0, "deluxe", ["developer_supporter_basic"]),
        };
        const string path = "res://scripts/dlc_products.json";
        try
        {
            using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (file == null || file.GetLength() > 32768) return fallback;
            using var doc = JsonDocument.Parse(file.GetAsText());
            var result = new Dictionary<string, Product>(StringComparer.Ordinal);
            foreach (var item in doc.RootElement.GetProperty("products").EnumerateArray())
            {
                var id = item.GetProperty("id").GetString();
                uint appId = item.GetProperty("AppId").GetUInt32();
                var tier = item.GetProperty("tier").GetString();
                var grants = item.GetProperty("grants").EnumerateArray().Select(row => row.GetString()).ToArray();
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(tier) || appId == 4960250 || result.Count >= 64)
                    return fallback;
                result.Add(id, new(id, appId, tier, grants));
            }
            if (!fallback.Keys.All(result.ContainsKey) || result.Values.Any(p => p.Grants.Any(g => g == null || !result.ContainsKey(g))) ||
                result.Values.Where(p => p.AppId != 0).GroupBy(p => p.AppId).Any(group => group.Count() != 1))
                return fallback;
            return result;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[DLC] Product table invalid; Steam DLC licenses denied: {ex.Message}");
            return fallback;
        }
    }

    internal static bool Known(string sku) => !string.IsNullOrEmpty(sku) && Products.ContainsKey(sku);
    internal static bool Allowed(string sku) => Known(sku) && (_owned.Contains(sku) || _preview.Contains(sku));

    internal static bool Recheck()
    {
        var owned = new HashSet<string>(StringComparer.Ordinal);
        var preview = new HashSet<string>(StringComparer.Ordinal);
        foreach (var product in Products.Values)
            if (SteamManager.IsDlcInstalled(product.AppId)) AddGrants(owned, product);
#if TOOLS
        // Session-only opt-in: Godot user arguments after --, e.g. --dlc-preview=developer_supporter_deluxe.
        if (OS.HasFeature("editor"))
            foreach (var arg in OS.GetCmdlineUserArgs())
            {
                const string prefix = "--dlc-preview=";
                if (arg.StartsWith(prefix, StringComparison.Ordinal) && Products.TryGetValue(arg[prefix.Length..], out var product))
                    AddGrants(preview, product);
            }
#endif
        bool changed = _steamReady != SteamManager.Initialized || !_owned.SetEquals(owned) || !_preview.SetEquals(preview);
        _steamReady = SteamManager.Initialized;
        _owned = owned;
        _preview = preview;
        return changed;
    }

    private static void AddGrants(HashSet<string> dest, Product product)
    {
        if (!dest.Add(product.Id)) return;
        foreach (var id in product.Grants) AddGrants(dest, Products[id]);
    }

    internal static Map State(string sku)
    {
        bool known = Known(sku);
        bool owned = known && _owned.Contains(sku);
        bool preview = known && !owned && _preview.Contains(sku);
        return new() { ["owned"] = owned, ["content_ready"] = (owned || preview) && DlcManager.VisualContentReady(sku),
            ["preview"] = preview, ["tier"] = known ? Products[sku].Tier : "" };
    }
}
