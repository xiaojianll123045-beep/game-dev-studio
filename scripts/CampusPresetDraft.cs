using System;
using System.Collections.Generic;
using System.Linq;

internal static class CampusPresetDraft
{
    internal static CampusPresetConfiguration ChangeStoreys(CampusPresetConfiguration draft, string id, int count)
    {
        var building = draft.Buildings.Single(b => b.Id == id);
        int existing = building.Floors.Count(f => f.Level > 0);
        if (count < 1 || count + building.Floors.Length - existing > 256 || existing == 0) throw new CampusPlanError("floor");
        var floors = building.Floors.OrderBy(f => f.Level).ToList();
        var transport = building.Transport.ToList();
        if (count < existing)
        {
            var keep = floors.Where(f => f.Level < 0).Concat(floors.Where(f => f.Level > 0).Take(count)).ToHashSet();
            floors.RemoveAll(f => !keep.Contains(f));
        }
        while (floors.Count(f => f.Level > 0) < count)
        {
            var top = floors[^1];
            string floorId = NewId();
            var rooms = top.Zones.ToDictionary(z => z.Id, _ => NewId(), StringComparer.Ordinal);
            var above = top with { Id = floorId, Level = top.Level + 1, Elevation = top.Elevation + top.Height,
                Zones = top.Zones.Select(z => z with { Id = rooms[z.Id] }).ToArray(),
                Doors = top.Doors.Where(d => d.To != "outside").Select(d => d with { From = rooms[d.From], To = rooms[d.To] }).ToArray(),
                Interior = null };
            floors.Add(above);
            var stair = transport.FirstOrDefault(t => IsStair(t.CatalogId) && t.Stops.Any(s => s.Floor == top.Id));
            if (stair != null)
            {
                var landing = stair.Stops.First(s => s.Floor == top.Id);
                transport.Add(stair with { Id = NewId(), Stops = [landing, landing with { Floor = above.Id }] });
            }
            else
            {
                // Separate stair per added storey. The constructed shaft is priced and checked by the normal compiler.
                var landingRoom = top.Zones.FirstOrDefault(z => z.Use is "circulation" or "corridor") ?? top.Zones.FirstOrDefault();
                if (landingRoom == null) throw new CampusPlanError("alignment", top.Id);
                var landing = new CampusPoint(landingRoom.Outline.Average(p => p.X), landingRoom.Outline.Average(p => p.Z));
                transport.Add(new(NewId(), "stair_straight", [new(top.Id, landing), new(above.Id, landing)]));
            }
        }
        var changed = building with { Floors = floors.ToArray(), Transport = transport.ToArray() };
        var cleaned = Clean(draft with { Buildings = draft.Buildings.Select(b => b.Id == id ? changed : b).ToArray() });
        if (count >= existing) return cleaned;
        return cleaned with { Buildings = cleaned.Buildings.Select(b => b.Id != id ? b : b with {
            Floors = CampusPresetData.FitLiftClearances(b.Floors, b.Transport)
        }).ToArray() };
    }

    internal static CampusPresetConfiguration RemoveBuilding(CampusPresetConfiguration draft, string id)
    {
        if (draft.Buildings.Length <= 1) throw new CampusPlanError("floor");
        return Clean(draft with { Buildings = draft.Buildings.Where(b => b.Id != id).ToArray() });
    }

    internal static CampusPresetConfiguration ChangeUse(CampusPresetConfiguration draft, string room, string use) => draft with {
        Buildings = draft.Buildings.Select(b => b with { Floors = b.Floors.Select(f => f with {
            Zones = f.Zones.Select(z => z.Id != room ? z : z with { Use = use, Capacity = null, EquipmentUnits = 0 }).ToArray()
        }).ToArray() }).ToArray()
    };

    private static CampusPresetConfiguration Clean(CampusPresetConfiguration draft)
    {
        var floors = draft.Buildings.SelectMany(b => b.Floors.Select(f => (Building: b.Id, Floor: f.Id))).ToHashSet();
        var rooms = draft.Buildings.SelectMany(b => b.Floors).SelectMany(f => f.Zones).Select(z => z.Id).ToHashSet(StringComparer.Ordinal);
        return draft with {
            Buildings = draft.Buildings.Select(b => {
                var ids = b.Floors.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
                return b with {
                    Transport = b.Transport.Select(t => t with { Stops = t.Stops.Where(s => ids.Contains(s.Floor)).ToArray() })
                        .Where(t => t.Stops.Length >= 2).ToArray(),
                    Systems = b.Systems.Where(s => rooms.Contains(s.HostZone)).Select(s => s with {
                        ServiceFloors = s.ServiceFloors.Where(ids.Contains).ToArray() }).Where(s => s.ServiceFloors.Length > 0).ToArray()
                };
            }).ToArray(),
            Bridges = draft.Bridges.Where(b => floors.Contains((b.FromBuilding, b.FromFloor)) && floors.Contains((b.ToBuilding, b.ToFloor))).ToArray(),
            Canopies = draft.Canopies.Where(c => draft.Buildings.Any(b => b.Id == c.Building)).ToArray(),
            Devices = draft.Devices.Where(d => rooms.Contains(d.Zone)).ToArray()
        };
    }

    private static bool IsStair(string id) => id is "stair_straight" or "stair_switchback" or "straight" or "switchback" or "spiral" or "fire_stair";
    private static string NewId() => Guid.NewGuid().ToString("N");
}
