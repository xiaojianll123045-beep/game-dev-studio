using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

internal sealed record CampusZoningBand(string Location, double MinX, double MaxX, double MaxHeight, double MortgageLimit);
internal sealed record CampusZoningLayout(double MapMinX, double MapMaxX, double MapMinZ, double MapMaxZ, CampusZoningBand[] Bands)
{
    internal CampusZone[] Zones() => Bands.Select(band => new CampusZone(band.Location,
        CampusBoundary.Box(band.MinX, MapMinZ, band.MaxX - band.MinX, MapMaxZ - MapMinZ))).ToArray();
}
internal sealed record CampusPackageERules(CampusZoningLayout Zoning, Dictionary<string, CampusLiftInstallationRule> Lifts,
    CampusLiftTrafficRules Traffic)
{
    private const string Path = "res://scripts/campus_package_e_rules.json";
    private static readonly Lazy<CampusPackageERules> Configuration = new(() =>
        JsonSerializer.Deserialize<CampusPackageERules>(Godot.FileAccess.GetFileAsString(Path), CampusBuildRules.Json)
        ?? throw new JsonException("Missing campus building and lift rules"));
    internal static CampusPackageERules Current => Configuration.Value;
}

public partial class GameManager
{
    private static void EnsureCampusZoning(string region)
    {
        if (CampusPackageERules.Current?.Zoning is not { } zoning) return;
        if (ConstructionZones(region).Length == 0) ConstructionPolicy.Zones[region] = zoning.Zones();
        foreach (var band in zoning.Bands)
            ConstructionPolicy.ZoneLimits.TryAdd(band.Location, new(band.MaxHeight, null, band.MortgageLimit));
    }
}
