using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

[JsonConverter(typeof(JsonStringEnumConverter<CampusPresetLocation>))]
public enum CampusPresetLocation { Rural, Town, Suburb, Downtown, TechnologyPark }
[JsonConverter(typeof(JsonStringEnumConverter<CampusPresetScale>))]
public enum CampusPresetScale { Garage, SmallBuilding, OfficeTower, Campus }
[JsonConverter(typeof(JsonStringEnumConverter<CampusPresetUse>))]
public enum CampusPresetUse { Office, Research, Hardware, Mixed }
[JsonConverter(typeof(JsonStringEnumConverter<CampusPresetTenure>))]
public enum CampusPresetTenure { NewBuild, Conversion, LeaseFitout, Existing }
[JsonConverter(typeof(JsonStringEnumConverter<CampusPresetStage>))]
public enum CampusPresetStage { Foundation, Structure, Fitout }

public sealed record CampusPresetTags(CampusPresetLocation Location, int StyleDecade, CampusPresetScale Scale, CampusPresetUse Use);
public sealed record CampusPresetZone(string Id, string Use, CampusPoint[] Outline, CampusPoint[][] Cutouts, int EquipmentUnits)
{
    public string Surface { get; init; }
    public string Ceiling { get; init; }
    public string Color { get; init; }
    public int? Capacity { get; init; }
}
public sealed record CampusPresetDoor(string From, string To, CampusPoint At, string Kind = "single_door");
public sealed record CampusPresetStorey(string Id, int Level, double Elevation, double Height,
    CampusPoint[] Outline, CampusPoint[][] Cutouts, CampusPresetZone[] Zones, CampusPresetDoor[] Doors)
{
    public double InsulationMm { get; init; }
    public CampusInterior Interior { get; init; }
    public string Structure { get; init; }
    public string Wall { get; init; }
    public string Glass { get; init; }
    public string Window { get; init; }
    public string Roof { get; init; }
}
public sealed record CampusPresetStop(string Floor, CampusPoint At);
public sealed record CampusPresetTransport(string Id, string CatalogId, CampusPresetStop[] Stops)
{
    // Exported edges sharing a shaft retain its stops and single equipment charge.
    public int? ShaftId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? PitDepthM { get; init; }
}
public sealed record CampusPresetDevice(string Id, string CatalogId, string Zone, int Units, string RequiredTechnology = null, int Tier = 0)
{
    public CampusPoint? At { get; init; }
}
public sealed record CampusPresetSystem(string Id, string CatalogId, string HostZone, string[] ServiceFloors, bool ReserveOnly = false,
    string RequiredTechnology = null);
public sealed record CampusPresetBuilding(string Id, CampusPoint Origin, string Material, string Roof,
    CampusPresetStorey[] Floors, CampusPresetTransport[] Transport, CampusPresetSystem[] Systems);
public sealed record CampusPresetBridge(string FromBuilding, string FromFloor, CampusPoint From,
    string ToBuilding, string ToFloor, CampusPoint To, double Width);
public sealed record CampusPresetCanopy(string Building, CampusPoint[] Outline);
public sealed record CampusPresetConfiguration(string NameZh, string NameEn, CampusPresetTags Tags, CampusPresetTenure Tenure,
    double LotArea, CampusPresetBuilding[] Buildings, CampusPresetBridge[] Bridges, CampusPresetCanopy[] Canopies,
    CampusPresetDevice[] Devices)
{
    public CampusPoint[] Parcel { get; init; }
    public string LeaseLanding { get; init; }
    public int? LeaseLevel { get; init; }
    public int? LeaseHostStoreys { get; init; }

    internal IEnumerable<CampusPresetStage> Stages(string scope) => (scope, Tenure) switch {
        (_, CampusPresetTenure.LeaseFitout) or ("SINGLE_ROOM" or "SINGLE_FLOOR", _) => [CampusPresetStage.Fitout],
        (_, CampusPresetTenure.Conversion) => [CampusPresetStage.Structure, CampusPresetStage.Fitout],
        _ => [CampusPresetStage.Foundation, CampusPresetStage.Structure, CampusPresetStage.Fitout]
    };

    internal bool Valid(string scope)
    {
        if (string.IsNullOrWhiteSpace(NameEn) || Tags == null || !Enum.IsDefined(Tags.Location) ||
            !Enum.IsDefined(Tags.Scale) || !Enum.IsDefined(Tags.Use) || Tags.StyleDecade is < 1960 or > 2030 ||
            Tags.StyleDecade % 10 != 0 || !Enum.IsDefined(Tenure) || !double.IsFinite(LotArea) || LotArea < 0 ||
            Buildings is not { Length: > 0 and <= 16 } || Bridges == null || Canopies == null || Devices == null)
            return false;
        if (scope is not ("SINGLE_ROOM" or "SINGLE_FLOOR" or "WHOLE_BUILDING") ||
            (scope != "WHOLE_BUILDING" && (Buildings.Length != 1 || Buildings[0]?.Floors?.Length != 1))) return false;
        if (Tenure == CampusPresetTenure.LeaseFitout && (scope != "SINGLE_FLOOR" || LotArea != 0 ||
            !(LeaseLevel is >= 1 && LeaseHostStoreys is >= 1 && LeaseLevel <= LeaseHostStoreys))) return false;
        if (Parcel != null && (Tenure == CampusPresetTenure.LeaseFitout || !Polygon(Parcel))) return false;
        if (!DistinctIds(Buildings, b => b.Id)) return false;
        var zones = new HashSet<string>(StringComparer.Ordinal);
        var floors = new Dictionary<(string Building, string Floor), CampusPresetStorey>();
        foreach (var building in Buildings) {
            if (!Point(building.Origin) || string.IsNullOrWhiteSpace(building.Material) || string.IsNullOrWhiteSpace(building.Roof) ||
                building.Floors is not { Length: > 0 and <= 256 } || building.Transport == null || building.Systems == null ||
                !DistinctIds(building.Floors, f => f.Id) || building.Floors.Select(f => f.Level).Distinct().Count() != building.Floors.Length)
                return false;
            var storeys = building.Floors.ToDictionary(f => f.Id, StringComparer.Ordinal);
            var buildingZones = new HashSet<string>(StringComparer.Ordinal);
            foreach (var floor in building.Floors) {
                if (floor.Level == 0 || !double.IsFinite(floor.InsulationMm) || floor.InsulationMm < 0 || !double.IsFinite(floor.Elevation) || !double.IsFinite(floor.Height) || floor.Height <= 0 ||
                    !Polygon(floor.Outline) || !Polygons(floor.Cutouts) || floor.Zones == null || floor.Doors == null ||
                    !DistinctIds(floor.Zones, z => z.Id)) return false;
                var localZones = floor.Zones.Select(z => z.Id).ToHashSet(StringComparer.Ordinal);
                if (floor.Zones.Any(z => z.Id == "outside" || !zones.Add(z.Id) || !buildingZones.Add(z.Id) ||
                    string.IsNullOrWhiteSpace(z.Use) || z.EquipmentUnits < 0 || z.Capacity is < 0 || !Polygon(z.Outline) || !Polygons(z.Cutouts))) return false;
                if (floor.Doors.Any(d => d == null || d.From == null || d.To == null || d.From == d.To || !Point(d.At) ||
                    !localZones.Contains(d.From) || (d.To != "outside" && !localZones.Contains(d.To)))) return false;
                floors.Add((building.Id, floor.Id), floor);
            }
            if (!DistinctIds(building.Transport, t => t.Id) || building.Transport.Any(t => t.ShaftId is < 0 || t.PitDepthM is double pit && (!double.IsFinite(pit) || pit < 0) || string.IsNullOrWhiteSpace(t.CatalogId) ||
                t.Stops is not { Length: >= 2 } || t.Stops.Any(s => s?.Floor == null || !storeys.ContainsKey(s.Floor) || !Point(s.At)) ||
                t.Stops.Select(s => s.Floor).Distinct(StringComparer.Ordinal).Count() != t.Stops.Length)) return false;
            if (!DistinctIds(building.Systems, s => s.Id) || building.Systems.Any(s => string.IsNullOrWhiteSpace(s.CatalogId) ||
                s.HostZone == null || !buildingZones.Contains(s.HostZone) || s.ServiceFloors is not { Length: > 0 } ||
                s.ServiceFloors.Any(id => id == null || !storeys.ContainsKey(id)))) return false;
        }
        return (scope != "SINGLE_ROOM" || zones.Count == 1) && DistinctIds(Devices, d => d.Id) &&
            Devices.All(d => !string.IsNullOrWhiteSpace(d.CatalogId) && d.Zone != null && zones.Contains(d.Zone) && d.Units > 0 && d.Tier >= 0 && (d.At == null || Point(d.At.Value))) &&
            Bridges.All(b => b != null && b.FromBuilding != b.ToBuilding &&
                floors.TryGetValue((b.FromBuilding, b.FromFloor), out var from) && floors.TryGetValue((b.ToBuilding, b.ToFloor), out var to) &&
                Math.Abs(from.Elevation - to.Elevation) < .00001 && Point(b.From) && Point(b.To) && double.IsFinite(b.Width) && b.Width > 0) &&
            Canopies.All(c => c != null && Buildings.Any(b => b.Id == c.Building) && Polygon(c.Outline));
    }

    private static bool DistinctIds<T>(T[] rows, Func<T, string> id) where T : class
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return rows.All(row => row != null && !string.IsNullOrWhiteSpace(id(row)) && seen.Add(id(row)));
    }

    private static bool Point(CampusPoint point) => double.IsFinite(point.X) && double.IsFinite(point.Z);
    private static bool Polygon(CampusPoint[] points) => points is { Length: >= 3 and <= 256 } &&
        points.All(Point) && points.Distinct().Count() == points.Length && CampusFootprint.Area(points) is > .01 and < double.PositiveInfinity;
    private static bool Polygons(CampusPoint[][] polygons) => polygons != null && polygons.All(Polygon);
}
