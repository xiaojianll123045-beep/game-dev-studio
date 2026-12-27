using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

public partial class RoomManager
{
    // Old utility tiles are purchase receipts, not physical desks or salable equipment.
    internal void ConsumeLegacyStudioTiles()
    {
        foreach (var pair in _furniture.ToArray())
            if (OfficeFurniture.ExtraRoom(pair.Value.Id) is { } type)
            {
                PurchasedBonusRooms.Add(type);
                _furniture.Remove(pair.Key);
            }
    }
}

public partial class GameManager
{
    private void AppendStudioSave(StringBuilder sb)
    {
        sb.Append(",\"IndoorStudioLayout\":1,\"LastStudioId\":").Append(_studioOrdinal)
            .Append(",\"IndoorStudioModules\":").Append(JsonSerializer.Serialize(StudioModules))
            .Append(",\"IndoorStudioGroups\":").Append(JsonSerializer.Serialize(StudioClusters))
            .Append(",\"StudioBenefits\":").Append(SerializeStudioBenefits());
    }

    private void ResetIndoorStudios()
    {
        StudioModules.Clear();
        StudioClusters.Clear();
        _studioOrdinal = 0;
        StudioRevision++;
        LoadStudioBenefits(default);
    }

    private static IEnumerable<T> StudioRecords<T>(JsonElement array) where T : class
    {
        if (array.ValueKind != JsonValueKind.Array) yield break;
        foreach (var item in array.EnumerateArray())
        {
            T value;
            try { value = item.Deserialize<T>(); }
            catch (JsonException) { continue; }
            if (value != null) yield return value;
        }
    }

    // Called after ReplayHouse supplies legacy desks, before the first real workplace rebuild.
    private void RestoreIndoorStudios(JsonElement room)
    {
        LoadStudioBenefits(room);
        var rooms = WorkplaceFloors.SelectMany(f => f.Rooms).Select(r => r.WorkplaceRoomId).Where(id => id > 0).ToHashSet();
        int next = Math.Max(_workplace?.NextRoom ?? 1, rooms.DefaultIfEmpty(0).Max() + 1);
        if (room.ValueKind == JsonValueKind.Object && room.TryGetProperty("IndoorStudioModules", out var saved) &&
            saved.ValueKind == JsonValueKind.Array)
        {
            if (room.TryGetProperty("LastStudioId", out var last) && last.ValueKind == JsonValueKind.Number &&
                last.TryGetInt32(out int ordinal) && ordinal is >= 0 and < int.MaxValue) _studioOrdinal = ordinal;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var module in StudioRecords<IndoorStudioModule>(saved))
            {
                if (!BonusRoomData.Data.ContainsKey(module.Type) || string.IsNullOrWhiteSpace(module.ModuleId) ||
                    !ids.Add(module.ModuleId)) continue;
                int roomId = module.WorkplaceRoomId;
                if (roomId is <= 0 or >= int.MaxValue || !rooms.Add(roomId))
                {
                    roomId = next++;
                    rooms.Add(roomId);
                }
                next = Math.Max(next, roomId + 1);
                bool pending = module.PendingPlacement || module.FloorId < 1 || module.QuarterTurns is < 0 or > 3 ||
                    module.HostKind != (module.FloorId == 1 ? "office" : "campus") ||
                    StudioModules.Any(m => !m.PendingPlacement && m.FloorId == module.FloorId && m.Bounds.Intersects(module.Bounds)) ||
                    !string.IsNullOrEmpty(StudioPlacementError(module));
                StudioModules.Add(module with { WorkplaceRoomId = roomId, PendingPlacement = pending });
            }
            while (_studioOrdinal < int.MaxValue && ids.Contains(NextStudioId)) _studioOrdinal++;
            if (room.TryGetProperty("IndoorStudioGroups", out var groups))
                foreach (var group in StudioRecords<IndoorStudioCluster>(groups))
                {
                    if (group.ModuleIds == null || group.OrderedTeams == null || string.IsNullOrEmpty(group.ClusterId)) continue;
                    var members = StudioModules.Where(m => !m.PendingPlacement && m.FloorId == group.FloorId &&
                        m.Type == group.Type && group.ModuleIds.Contains(m.ModuleId)).Select(m => m.ModuleId).ToArray();
                    if (members.Length == 0) continue;
                    StudioClusters.Add(group with { ModuleIds = members, OrderedTeams = group.OrderedTeams
                        .Where(a => a != null && !string.IsNullOrWhiteSpace(a.TeamDesktopId)).ToArray() });
                }
            foreach (int floorId in StudioModules.Where(m => !m.PendingPlacement).Select(m => m.FloorId).Distinct().ToArray())
            {
                var floor = StudioTopology(floorId, StudioModules.Where(m => m.FloorId == floorId && !m.PendingPlacement).ToArray());
                if (!AccessibleStudios(floor))
                {
                    var unreachable = floor.Clusters.Where(c => !floor.WallSegments.Any(w => w.Kind == StudioWallKind.Door &&
                        c.ModuleIds.Contains(w.ModuleId))).SelectMany(c => c.ModuleIds).ToHashSet();
                    for (int i = 0; i < StudioModules.Count; ++i)
                        if (unreachable.Contains(StudioModules[i].ModuleId)) StudioModules[i] = StudioModules[i] with { PendingPlacement = true };
                    floor = StudioTopology(floorId, floor.Modules.Where(m => !unreachable.Contains(m.ModuleId)).ToArray());
                }
                ReplaceStudioGroups(floor);
            }
        }
        else
        {
            // Old saves held one paid entitlement per type. Do not charge, trigger hooks,
            // move ordinary furniture or grant an unassigned productivity multiplier.
            foreach (var type in _roomMgr.PurchasedBonusRooms.OrderBy(t => (int)t))
            {
                var pending = new IndoorStudioModule(NextStudioId, type, "office", 1, 0, 0, 0, 0, next++, GameMonth, true);
                _studioOrdinal++;
                StudioModules.Add(pending);
                foreach (var candidate in StudioPlacementCandidates(pending))
                {
                    var active = candidate with { PendingPlacement = false };
                    if (StudioModules.Any(m => !m.PendingPlacement && m.FloorId == active.FloorId && m.Bounds.Intersects(active.Bounds)) ||
                        !string.IsNullOrEmpty(StudioPlacementError(active))) continue;
                    var floor = StudioTopology(active.FloorId, StudioModules.Where(m => !m.PendingPlacement && m.FloorId == active.FloorId)
                        .Append(active).ToArray());
                    if (!AccessibleStudios(floor)) continue;
                    StudioModules[^1] = active;
                    ReplaceStudioGroups(floor);
                    break;
                }
            }
        }
        if (_workplace != null) _workplace.NextRoom = next;
        _roomMgr.StudioInventoryChanged();
        RegisterStudioLayoutGuard();
    }
}
