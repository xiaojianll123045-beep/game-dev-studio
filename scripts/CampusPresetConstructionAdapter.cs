using Godot;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private int _presetDestinationSite, _presetExportSite;

    partial void AddCampusPresetDestination(Container row, ref PresetDestination target)
    {
        string region = target.Region, division = target.Division;
        var sites = Estate.Sites(region).Where(s => !s.StarterGarage && s.Division == division && !s.Let && s.Work == 0 && s.Layout.HostLease == null)
            .OrderBy(s => s.Id).ToArray();
        if (sites.Length == 0) { _presetDestinationSite = 0; return; }
        var picker = new OptionButton();
        Theme.StyleOptionButton(picker);
        picker.AddItem(Loc.Tr("campus_presets.action.buy_parcel"), 0);
        foreach (var site in sites) picker.AddItem(Loc.TrF("campus_presets.action.owned_parcel", site.Id), site.Id);
        picker.Select(Math.Max(0, picker.GetItemIndex(_presetDestinationSite)));
        target = target with { ConstructionSite = picker.GetSelectedId() };
        picker.ItemSelected += i => { _presetDestinationSite = picker.GetItemId((int)i); DrawCampusTools(); };
        row.AddChild(picker);
    }

    partial void InspectCampusPreset(CampusBlueprint package, PresetDestination target, CampusPresetStage[] stages, ref PresetQuote quote)
    {
        var drop = PresetDropArea(target);
        try { quote = new(SubmitPresetConstruction(package, target, stages, true, out _, out double rent), rent, drop); }
        catch (CampusPlanError error) { quote = new(0, 0, drop, PresetConstructionError(error)); }
    }

    partial void OrderCampusPreset(CampusBlueprint package, PresetDestination target, CampusPresetStage[] stages,
        ref bool applied, ref int focusFloor, ref string reason)
    {
        try {
            SubmitPresetConstruction(package, target, stages, false, out int siteId, out _);
            focusFloor = Estate.Floors.FirstOrDefault(f => f.TitleId == siteId)?.Id ?? 0;
            applied = true;
        }
        catch (CampusPlanError error) { reason = PresetConstructionError(error); }
    }

    private Rect2? PresetDropArea(PresetDestination target)
    {
        var site = Estate.Sites(target.Region).FirstOrDefault(s => s.Id == target.ConstructionSite);
        if (site != null)
        {
            float x = (float)site.Boundary.Min(p => p.X), z = (float)site.Boundary.Min(p => p.Z);
            return new Rect2(x, z, (float)site.Boundary.Max(p => p.X) - x, (float)site.Boundary.Max(p => p.Z) - z);
        }
        var zoning = CampusPackageERules.Current?.Zoning;
        return zoning == null ? null : new Rect2((float)zoning.MapMinX, (float)zoning.MapMinZ,
            (float)(zoning.MapMaxX - zoning.MapMinX), (float)(zoning.MapMaxZ - zoning.MapMinZ));
    }

    private double SubmitPresetConstruction(CampusBlueprint package, PresetDestination target, CampusPresetStage[] stages, bool preview, out int siteId, out double rent)
    {
        siteId = 0;
        rent = 0;
        EnsureCampusZoning(target.Region);
        var preset = package.Preset;
        bool lease = preset.Tenure == CampusPresetTenure.LeaseFitout;
        if (!lease && package.Scope != "WHOLE_BUILDING") throw new CampusPlanError("preset_scope");
        if (target.DropPoint is { } point && !(PresetDropArea(target)?.HasPoint(point) ?? false)) throw new CampusPlanError("boundary");
        if (!ConstructionOwner(target.Division, target.Region)) throw new CampusPlanError("owner");
        if (preset.Buildings.SelectMany(b => b.Floors).Any(f => f.Interior != null)) throw new CampusPlanError("preset_interior");
        var footprint = preset.Buildings.SelectMany(b => b.Floors.SelectMany(f => f.Outline)
            .Concat(preset.Canopies.Where(c => c.Building == b.Id).SelectMany(c => c.Outline)).Select(p => Offset(p, b.Origin))).ToArray();
        double minX = footprint.Min(p => p.X), maxX = footprint.Max(p => p.X);
        double minZ = footprint.Min(p => p.Z), maxZ = footprint.Max(p => p.Z);
        CampusTitle site;
        CampusLandRegister purchase = null;
        string location = PresetLocation(preset.Tags.Location);
        double across = maxX - minX, depth = maxZ - minZ;
        CampusPoint offset;
        int duration = stages.Sum(stage => BuildRules.StageMonths[(int)stage]);
        if (target.ConstructionSite == 0) {
            double right = (Estate.Construction?.Titles.AsEnumerable() ?? Enumerable.Empty<CampusTitle>()).Where(s => s.Region == target.Region)
                .SelectMany(s => s.Boundary).Concat(LegacyConstructionLots(target.Region).SelectMany(p => p)).Select(p => p.X).DefaultIfEmpty(0).Max();
            double left = target.DropPoint?.X ?? right + 4;
            double near = target.DropPoint?.Y ?? 0;
            if (lease) {
                var fitout = MakeConstructionPresetPlan(preset, new(left - minX, near - minZ), location);
                TagPresetLevels(fitout, null, package.Id);
                var floor = fitout.Levels.Single();
                double charge = SubmitConstructionLease(target.Region, location, target.Division, floor.Outline,
                    ActiveCampusTier, fitout, duration, preview, out site);
                if (preview) rent = (CampusBoundary.Area(floor.Outline) - floor.Voids.Sum(CampusBoundary.Area)) * ConstructionMarket(target.Region).Rent * BuildRules.Sites[location];
                siteId = site.Id;
                return charge;
            }
            CampusPoint[] lot;
            if (preset.Parcel is { } parcel) {
                offset = new(left - parcel.Min(p => p.X), near - parcel.Min(p => p.Z));
                lot = parcel.Select(p => Offset(p, offset)).ToArray();
            } else {
                if (preset.LotArea <= 0 || across * depth > preset.LotArea + .00001) throw new CampusPlanError("boundary");
                double width = Math.Sqrt(preset.LotArea * across / depth), lotDepth = preset.LotArea / width;
                lot = CampusBoundary.Box(left, near, width, lotDepth);
                offset = new(left + (width - across) / 2 - minX, near + (lotDepth - depth) / 2 - minZ);
            }
            site = PrepareConstructionSite(target.Region, location, target.Division, lot, ActiveCampusTier, out purchase);
        } else {
            site = Estate.Sites(target.Region).FirstOrDefault(s => s.Id == target.ConstructionSite && s.Division == target.Division);
            if (site == null || site.Let || site.Work != 0 || site.Layout.HostLease != null) throw new CampusPlanError("changed");
            if (target.DropPoint == null && site.Layout.Levels.Count != 0) throw new CampusPlanError("boundary");
            offset = target.DropPoint is { } dropPoint ? new(dropPoint.X - minX, dropPoint.Y - minZ) : new((site.Boundary.Min(p => p.X) + site.Boundary.Max(p => p.X) - minX - maxX) / 2,
                (site.Boundary.Min(p => p.Z) + site.Boundary.Max(p => p.Z) - minZ - maxZ) / 2);
        }
        var plan = MakeConstructionPresetPlan(preset, offset, site.Location, site.Layout);
        TagPresetLevels(plan, site.Layout, package.Id);
        double cost = SubmitConstructionCore(site, site.Layout, plan, preview, purchase, duration);
        siteId = site.Id;
        return cost;
    }

    private CampusBuildPlan MakeConstructionPresetPlan(CampusPresetConfiguration preset, CampusPoint offset, string location, CampusBuildPlan existing = null)
    {
        var plan = existing?.Copy() ?? new CampusBuildPlan();
        int existingBuildings = plan.Levels.Select(l => l.Building).DefaultIfEmpty().Max();
        int existingShafts = plan.Openings.Select(o => o.ShaftId).DefaultIfEmpty().Max();
        var rooms = new Dictionary<string, int>(StringComparer.Ordinal);
        var roomOrigins = new Dictionary<string, CampusPoint>(StringComparer.Ordinal);
        var shafts = new Dictionary<(string Building, string Transport), int>();
        var origins = preset.Buildings.ToDictionary(b => b.Id, b => Offset(offset, b.Origin));
        int buildingId = existingBuildings;
        foreach (var building in preset.Buildings) {
            buildingId++;
            var origin = origins[building.Id];
            CampusPoint Move(CampusPoint p) => Offset(p, origin);
            var floors = building.Floors.ToDictionary(f => f.Id, StringComparer.Ordinal);
            foreach (var floor in building.Floors.OrderBy(f => f.Level)) {
                double elevation = building.Floors.Where(f => floor.Level > 0 ? f.Level > 0 && f.Level < floor.Level : f.Level >= floor.Level && f.Level < 0)
                    .Sum(f => f.Height) * Math.Sign(floor.Level);
                if (Math.Abs(elevation - floor.Elevation) > .00001) throw new CampusPlanError("floor", floor.Id);
                int id = plan.NextLevel;
                int level = floor.Level > 0 ? floor.Level - 1 : floor.Level;
                if (preset.LeaseLevel is int hostLevel && preset.Tenure == CampusPresetTenure.LeaseFitout) level = hostLevel - 1;
                string wall = floor.Wall ?? (building.Material switch {
                    "blockwork" => "block", "glass" => "curtain", "engineered_timber" => "timber", _ => building.Material
                });
                string roof = floor.Roof ?? (building.Roof switch { "standard" => "flat", "green" => "green_roof", "demountable" => "flat", "saltbox" or "barn" => "pitched", _ => building.Roof });
                string structure = floor.Structure ?? (level < 0 ? "garage" : building.Floors.Length >= 8 ? "tower" : "slab");
                plan.Levels.Add(new(id, buildingId, level, floor.Height, floor.Outline.Select(Move).ToArray(), structure,
                    wall, floor.Glass ?? "single", floor.Window ?? (wall == "curtain" ? "full_height" : "casement"), roof) {
                    InsulationMm = floor.InsulationMm,
                    Voids = floor.Cutouts.Select(hole => hole.Select(Move).ToArray()).ToArray()
                });
                foreach (var zone in floor.Zones) {
                    int room = plan.NextSpace;
                    rooms.Add(zone.Id, room);
                    roomOrigins.Add(zone.Id, origin);
                    string kind = zone.Use switch {
                        "office" => "open_studio", "circulation" => "corridor", "mechanical" => "plant", "collaboration" => "small_meeting",
                        "research_lab" => preset.Devices.Any(d => d.Zone == zone.Id && d.CatalogId == "eda_suite") ? "eda_suite" : "scope_lab",
                        "machine_room" => "server", "acoustic_lab" => "recording", "workshop" => "prototype", "parking" when level < 0 && zone.Capacity == null => "underground_parking",
                        _ => zone.Use
                    };
                    var outline = zone.Outline.Select(Move).ToArray();
                    int units = zone.Capacity ?? (kind == "open_studio" ? Math.Max(1, (int)(CampusBoundary.Area(outline) / CR.SeatArea)) : zone.EquipmentUnits);
                    plan.Spaces.Add(new(room, id, kind, outline, units, zone.Surface ?? "concrete", zone.Ceiling ?? "exposed", zone.Color ?? "ivory") {
                        Cutouts = zone.Cutouts.Select(c => c.Select(Move).ToArray()).ToArray()
                    });
                }
                foreach (var door in floor.Doors)
                    plan.Openings.Add(new(plan.NextOpening, rooms[door.From], door.To == "outside" ? 0 : rooms[door.To], door.Kind, Move(door.At)));
            }
            foreach (var lift in building.Transport) {
                var stops = lift.Stops;
                string kind = lift.CatalogId switch { "stair_straight" => "straight", "stair_switchback" => "switchback", "vehicle_ramp" => "ramp", _ => lift.CatalogId };
                int shaft = 0;
                if (lift.ShaftId != 0 && (lift.ShaftId.HasValue || BuildRules.Lifts.Any(l => l.Id == kind))) {
                    var key = (building.Id, lift.ShaftId.HasValue ? $"shaft/{lift.ShaftId}" : $"transport/{lift.Id}");
                    if (!shafts.TryGetValue(key, out shaft)) {
                        shaft = checked(existingShafts + shafts.Count + 1);
                        shafts.Add(key, shaft);
                    }
                }
                for (int i = 1; i < stops.Length; i++) {
                    var first = stops[i - 1]; var second = stops[i];
                    if (first.At != second.At) throw new CampusPlanError("alignment", kind);
                    int Space(CampusPresetStop stop) {
                        var zone = floors[stop.Floor].Zones.FirstOrDefault(z => CampusBoundary.Inside(z.Outline, stop.At) &&
                            !z.Cutouts.Any(c => CampusBoundary.Inside(c, stop.At) || CampusBoundary.Rim(c, stop.At)));
                        return zone != null ? rooms[zone.Id] : throw new CampusPlanError("alignment", kind);
                    }
                    plan.Openings.Add(new(plan.NextOpening, Space(first), Space(second), kind, Move(first.At)) { ShaftId = shaft, PitDepthM = lift.PitDepthM });
                }
            }
            foreach (var system in building.Systems.Where(s => !s.ReserveOnly)) {
                string[] items = system.CatalogId switch {
                    "distribution_panel" or "natural_ventilation" => [], // Base services in the Chapter 8 shell.
                    "water_service" => ["water"], "basic_lighting" => ["incandescent"],
                    "mechanical_exhaust" or "dedicated_room_air" => ["exhaust"], "zoned_fresh_air" => ["exhaust", "filter"],
                    "basic_fire_alarm" or "central_fire_panel" => ["alarm_panel"], "network_distribution" => ["network"],
                    "backup_power" => ["ups", "generator"], _ => [system.CatalogId]
                };
                foreach (string item in items) AddTerminal(plan, rooms[system.HostZone], item);
            }
        }
        foreach (var canopy in preset.Canopies) {
            int block = checked(existingBuildings + Array.FindIndex(preset.Buildings, b => b.Id == canopy.Building) + 1);
            plan.Awnings.Add(new(checked(plan.Awnings.Select(a => a.Id).DefaultIfEmpty().Max() + 1), block, canopy.Outline.Select(p => Offset(p, origins[canopy.Building])).ToArray()));
        }
        foreach (var bridge in preset.Bridges) {
            int Landing(string block, string storey, CampusPoint at) {
                var floor = preset.Buildings.First(b => b.Id == block).Floors.First(f => f.Id == storey);
                var zone = floor.Zones.FirstOrDefault(z => CampusBoundary.Doorway(z.Outline, floor.Outline, at, bridge.Width));
                return zone != null ? rooms[zone.Id] : throw new CampusPlanError("bridge", storey);
            }
            plan.Openings.Add(new(plan.NextOpening, Landing(bridge.FromBuilding, bridge.FromFloor, bridge.From),
                Landing(bridge.ToBuilding, bridge.ToFloor, bridge.To), "skybridge", Offset(bridge.From, origins[bridge.FromBuilding]),
                Offset(bridge.To, origins[bridge.ToBuilding])) { Width = bridge.Width });
        }
        if (preset.Tenure == CampusPresetTenure.LeaseFitout) {
            var floor = plan.Levels.Single();
            var landing = plan.Spaces.FirstOrDefault(s => s.Kind == "corridor" && (preset.LeaseLanding == null ||
                rooms.TryGetValue(preset.LeaseLanding, out int id) && s.Id == id) && CampusBoundary.Edges(s.Outline)
                .Any(e => CampusFootprint.Shared(e.A, e.B, floor.Outline).Any())) ?? throw new CampusPlanError("lease");
            plan = plan with { HostLease = new(floor.Id, preset.LeaseHostStoreys.Value, landing.Id) };
        }
        foreach (var device in preset.Devices) {
            string kind = device.CatalogId switch { "research_bench" => "debug_terminal", "prototype_workbench" => "parts_cabinet", "eda_suite" => "build_rack", _ => device.CatalogId };
            AddTerminal(plan, rooms[device.Zone], kind, device.Tier, device.Units, device.At is { } at ? Offset(at, roomOrigins[device.Zone]) : null);
        }
        // Captured fitouts already list their installed equipment and exact door finishes.
        if (preset.Tenure == CampusPresetTenure.Existing || preset.LeaseLanding != null) return plan;
        var newRooms = rooms.Values.ToHashSet();
        foreach (var room in plan.Spaces.Where(s => newRooms.Contains(s.Id) && s.Kind == "server")) {
            foreach (string power in new[] { "ups", "generator" })
                if (!plan.Terminals.Any(t => t.Space == room.Id && t.Kind == power)) AddTerminal(plan, room.Id, power);
        }
        var safety = BuildRules.Requirements(IndustryYear, location);
        foreach (var room in plan.Spaces.Where(s => newRooms.Contains(s.Id) && BuildRules.Rooms.TryGetValue(s.Kind, out var type) && type.Staffed))
            MakeSafe(plan, room.Id, safety);
        return plan;
    }

    private static CampusPoint Offset(CampusPoint p, CampusPoint offset) => new(p.X + offset.X, p.Z + offset.Z);
    private static string PresetLocation(CampusPresetLocation location) => location switch {
        CampusPresetLocation.TechnologyPark => "tech_park", CampusPresetLocation.Downtown => "urban", _ => location.ToString().ToLowerInvariant()
    };
    private static string PresetConstructionError(CampusPlanError error)
    {
        string message = error.Message switch {
            "starter_garage" => Loc.Tr("campus_build.error.starter_garage"),
            "preset_scope" => Loc.Tr("campus_presets.reason.scope"),
            "preset_interior" => Loc.Tr("campus_presets.reason.legacy_interior"),
            "cash" => Loc.Tr("campus_presets.reason.cash"),
            "boundary" or "overlap" => Loc.Tr("campus_presets.reason.geometry"),
            "lift" or "alignment" => Loc.Tr("campus_presets.reason.lift"),
            "technology" => Loc.Tr("campus_presets.reason.technology"),
            _ => CText("blocked")
        };
        return string.IsNullOrWhiteSpace(error.Target) ? message : Loc.TrF("campus_presets.reason.with_target", message, error.Target);
    }

    partial void AddCampusPresetExports(Container row)
    {
        var body = row;
        var sites = Estate.Sites(_campusRegion).Where(s => s.Available && s.Layout.Levels.Count > 0)
            .OrderBy(s => s.Id).ToArray();
        if (sites.Length == 0) return;
        var actions = WorkspaceUi.Actions();
        body.AddChild(actions);
        var picker = new OptionButton();
        Theme.StyleOptionButton(picker);
        foreach (var site in sites) picker.AddItem(Loc.TrF("campus_presets.parcel_owner", site.Id, CampusOwnerName(site.Division)), site.Id);
        picker.Select(Math.Max(0, picker.GetItemIndex(_presetExportSite)));
        actions.AddChild(picker);
        var name = new LineEdit { PlaceholderText = Loc.Tr("campus_presets.name"), MaxLength = 120, CustomMinimumSize = new(170, 0) };
        actions.AddChild(name);
        picker.ItemSelected += i => _presetExportSite = picker.GetItemId((int)i);
        var save = WorkspaceUi.ActionButton(CText("savebp"), () => {
            var site = sites.First(s => s.Id == picker.GetSelectedId());
            if (!Estate.Sites(_campusRegion).Contains(site) || !site.Available) { Feedback(false, CText("blocked")); return; }
            try {
                var title = name.Text.Trim();
                if (title.Length == 0) title = Loc.TrF("campus_presets.parcel", site.Id);
                var preset = ExportConstructionLayout(site, title);
                string scope = preset.Tenure == CampusPresetTenure.LeaseFitout ? "SINGLE_FLOOR" : "WHOLE_BUILDING";
                var bp = new CampusBlueprint(CampusPresetData.Schema, scope, null, null) {
                    Id = Guid.NewGuid().ToString("N"), Author = Founder.CompanyName, Preset = preset
                };
                if (!ValidPresetPackage(bp)) throw new JsonException("Invalid campus construction export.");
                var payload = JsonSerializer.SerializeToUtf8Bytes(bp);
                if (payload.LongLength > MaxBlueprintBytes) throw new JsonException("Campus blueprint exceeds the package size limit.");
                string directory = ProjectSettings.GlobalizePath(CampusLibrary);
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, $"{site.Region}-{site.Id}-{scope}-{bp.Id}.campus_bp");
                System.IO.File.WriteAllBytes(path, payload);
                _blueprintPath = _campusPresetSelection = path;
                Feedback(true);
            } catch (CampusPlanError error) { Feedback(false, PresetConstructionError(error)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { Feedback(false); }
        });
        StudioSurfaces.ButtonSkin(save);
        actions.AddChild(save);
    }

    private CampusPresetConfiguration ExportConstructionLayout(CampusTitle site, string name)
    {
        var plan = site.Layout;
        var levels = plan.Levels.ToDictionary(f => f.Id);
        var spaces = plan.Spaces.ToDictionary(s => s.Id);
        string FloorId(int id) => $"F{id}";
        string SpaceId(int id) => $"R{id}";
        double Elevation(CampusLevelPlan floor) => plan.Levels.Where(f => f.Building == floor.Building &&
            f.Storey >= Math.Min(0, floor.Storey) && f.Storey < Math.Max(0, floor.Storey)).Sum(f => f.Height) * Math.Sign(floor.Storey);
        var buildings = plan.Levels.GroupBy(f => f.Building).OrderBy(g => g.Key).Select(g => {
            var floors = g.OrderBy(f => f.Storey).Select(f => new CampusPresetStorey(FloorId(f.Id), f.Storey >= 0 ? f.Storey + 1 : f.Storey,
                Elevation(f), f.Height, f.Outline, f.Voids,
                plan.Spaces.Where(s => s.Level == f.Id).Select(s => new CampusPresetZone(SpaceId(s.Id), s.Kind, s.Outline, s.Cutouts, 0) {
                    Capacity = s.Units, Surface = s.Surface, Ceiling = s.Ceiling, Color = s.Color
                }).ToArray(), plan.Openings.Where(e => spaces[e.From].Level == f.Id && CampusConstructionProjection.In(e.Kind, CampusConstructionProjection.Doors))
                    .Select(e => new CampusPresetDoor(SpaceId(e.From), e.To == 0 ? "outside" : SpaceId(e.To), e.At, e.Kind)).ToArray()) {
                    InsulationMm = f.InsulationMm, Structure = f.Structure, Wall = f.Wall, Glass = f.Glass, Window = f.Window, Roof = f.Roof
                }).ToArray();
            // An edge is directional. Two flights at the same coordinates can be separate installations.
            var transport = plan.Openings.Where(e => e.To != 0 && levels[spaces[e.From].Level].Building == g.Key &&
                e.Kind != "skybridge" && !CampusConstructionProjection.In(e.Kind, CampusConstructionProjection.Doors))
                .Select(e => new CampusPresetTransport($"T{e.Id}", e.Kind, [new(FloorId(spaces[e.From].Level), e.At),
                    new(FloorId(spaces[e.To].Level), e.At)]) { ShaftId = e.ShaftId, PitDepthM = e.PitDepthM }).ToArray();
            return new CampusPresetBuilding($"B{g.Key}", new(0, 0), "brick", "flat", floors, transport, []);
        }).ToArray();
        bool workshop = plan.Spaces.Any(s => s.Kind == "prototype");
        bool labs = plan.Spaces.Any(s => BuildRules.Rooms[s.Kind].Use == "Lab" && s.Kind != "prototype");
        var tags = new CampusPresetTags(site.Location switch {
            "tech_park" => CampusPresetLocation.TechnologyPark, "urban" => CampusPresetLocation.Downtown,
            "suburb" => CampusPresetLocation.Suburb, "town" => CampusPresetLocation.Town, _ => CampusPresetLocation.Rural
        }, Math.Clamp(IndustryYear / 10 * 10, 1960, 2030), buildings.Length > 1 ? CampusPresetScale.Campus :
            buildings[0].Floors.Length >= 4 ? CampusPresetScale.OfficeTower : CampusPresetScale.SmallBuilding,
            workshop ? labs ? CampusPresetUse.Mixed : CampusPresetUse.Hardware : labs ? CampusPresetUse.Research : CampusPresetUse.Office);
        var devices = plan.Terminals.Select((t, i) => new CampusPresetDevice($"D{i + 1}", t.Kind, SpaceId(t.Space), t.Count,
            CampusFacilityAccess.RequiredTechnology(spaces[t.Space].Kind), t.Tier) { At = t.At }).ToArray();
        var bridges = plan.Openings.Where(e => e.Kind == "skybridge").Select(e => {
            var from = levels[spaces[e.From].Level];
            var to = levels[spaces[e.To].Level];
            return new CampusPresetBridge($"B{from.Building}", FloorId(from.Id), e.At, $"B{to.Building}", FloorId(to.Id), e.Far.Value, e.Width);
        }).ToArray();
        var canopies = plan.Awnings.Select(a => new CampusPresetCanopy($"B{a.Building}", a.Outline)).ToArray();
        var lease = plan.HostLease;
        return new(name, name, tags, lease == null ? CampusPresetTenure.Existing : CampusPresetTenure.LeaseFitout,
            lease == null ? CampusBoundary.Area(site.Boundary) : 0, buildings, bridges, canopies, devices) {
            Parcel = lease == null ? site.Boundary : null, LeaseHostStoreys = lease?.HostStoreys,
            LeaseLevel = lease == null ? null : levels[lease.Level].Storey + 1,
            LeaseLanding = lease == null ? null : SpaceId(lease.LandingSpace)
        };
    }
}
