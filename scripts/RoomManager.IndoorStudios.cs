using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class RoomManager
{
    private IEnumerable<BonusRoom> RentedStudios => _gm == null ? PurchasedBonusRooms :
        _gm.StudioModules.Where(m => !m.PendingPlacement).Select(m => m.Type);

    internal void StudioInventoryChanged()
    {
        _lastOfficeEdit = null;
        PurchasedBonusRooms.Clear();
        PurchasedBonusRooms.UnionWith(_gm.StudioModules.Select(m => m.Type));
        UpdateTotalRent();
    }
}

public partial class GameManager
{
    internal List<IndoorStudioModule> StudioModules { get; } = new();
    internal List<IndoorStudioCluster> StudioClusters { get; } = new();
    internal long StudioRevision { get; private set; }
    internal event Action StudioChanged;
    private bool _editingStudios;
    private int _studioOrdinal;

    // Module identities come from a monotonic persisted counter. Hovering never advances it
    // or consumes a game RNG stream. Cluster anchors are module IDs, not array positions.
    private string NextStudioId => FormattableString.Invariant($"studio-{(long)_studioOrdinal + 1:D10}");
    private int StudioOccupancy(string teamId, string moduleId)
    {
        var module = StudioModules.Find(m => m.ModuleId == moduleId);
        if (module == null || _workplace == null) return 0;
        int count = 0;
        for (int i = 1; i <= IndoorStudioModule.Capacity; ++i)
            if (_workOccupants.TryGetValue(module.Seat(i), out int employee) &&
                _workplace.People.GetValueOrDefault(employee)?.Team == teamId) count++;
        return count;
    }

    private StudioFloorSnapshot StudioTopology(int floorId, IndoorStudioModule[] modules, string movingId = null) =>
        IndoorStudioTopology.Build(floorId, modules, StudioClusters.Where(c => c.FloorId == floorId).ToArray(),
            StudioRevision, (p, normal) => StudioHostWall(floorId, p, normal),
            area => StudioDoorClear(floorId, area), StudioOccupancy, movingId);

    internal StudioFloorSnapshot GetStudioFloorSnapshot(int floorId)
    {
        var modules = StudioModules.Where(m => m.FloorId == floorId && !m.PendingPlacement).ToArray();
        if (modules.Length == 0) return new(floorId, [], [], [], [], StudioRevision);
        return StudioTopology(floorId, modules) with { Seats = StudioSeats(floorId) };
    }

    private static bool AccessibleStudios(StudioFloorSnapshot floor) => floor.Clusters.All(c =>
        floor.WallSegments.Any(w => w.Kind == StudioWallKind.Door && c.ModuleIds.Contains(w.ModuleId)));

    internal StudioPlacementPreview PreviewStudioEdit(StudioPlacementRequest request)
    {
        var original = StudioModules.Find(m => m.ModuleId == request.ModuleId);
        int floorId = request.FloorId;
        var module = new IndoorStudioModule(original?.ModuleId ?? NextStudioId, request.Type, request.HostKind,
            floorId, request.SpaceId, request.GridX, request.GridZ, request.QuarterTurns,
            original?.WorkplaceRoomId ?? _workplace?.NextRoom ?? 1, original?.BuiltMonth ?? GameMonth);
        StudioPlacementPreview Block(string message) => new(false, message, GetStudioFloorSnapshot(floorId), module);
        if (!BonusRoomData.Data.ContainsKey(request.Type) || floorId < 1 || request.QuarterTurns is < 0 or > 3 ||
            request.HostKind != (floorId == 1 ? "office" : "campus") ||
            (request.ModuleId != null && original == null) || (request.Demolish && original is not { PendingPlacement: false }) ||
            (original != null && (original.Type != request.Type || (!original.PendingPlacement && original.FloorId != floorId))))
            return Block(Loc.Tr("indoor_studio.indoor_only"));
        var modules = StudioModules.Where(m => !m.PendingPlacement && m.FloorId == floorId && m != original).ToList();
        if (!request.Demolish)
        {
            if (modules.Any(m => m.Bounds.Intersects(module.Bounds))) return Block(Loc.Tr("indoor_studio.obstructed"));
            if (StudioPlacementError(module) is { Length: > 0 } error) return Block(error);
            if (StudioGeometryValidator?.Invoke(module) == false) return Block(Loc.Tr("indoor_studio.obstructed"));
            modules.Add(module);
        }
        else module = original;
        var floor = StudioTopology(floorId, modules.ToArray(), request.Demolish ? null : original?.ModuleId);
        if (!AccessibleStudios(floor) || StudioRouteValidator?.Invoke(floor) == false) return Block(Loc.Tr(original is { PendingPlacement: false }
            ? "indoor_studio.split_no_access" : "indoor_studio.door_blocked"));
        if (original is { PendingPlacement: false })
        {
            int missing = StudioRelocationShortage(StudioClusters.Where(c => c.FloorId != floorId).Concat(floor.Clusters));
            if (missing > 0) return Block(Loc.TrF("indoor_studio.missing_seats_fmt", missing));
        }
        var group = floor.Clusters.FirstOrDefault(c => c.ModuleIds.Contains(module.ModuleId));
        string message = group is { ModuleIds.Length: > 1 } ? Loc.TrF("indoor_studio.merge_preview_fmt", group.Capacity) :
            floor.WallSegments.Any(w => w.Kind == StudioWallKind.Shared && (w.ModuleId == module.ModuleId || w.OtherModuleId == module.ModuleId))
            ? Loc.Tr("indoor_studio.shared_wall") : Loc.Tr("indoor_studio.valid");
        return new(true, message, floor, module);
    }

    internal StudioCommandResult TryCommitStudioEdit(StudioPlacementRequest request, long expectedRevision)
    {
        StudioCommandResult Rejected() => new(false, Loc.Tr("indoor_studio.obstructed"));
        if (_editingStudios || ModDecisionReadOnly || _loadingWorkplace || _workplace == null || expectedRevision != StudioRevision)
            return Rejected();
        _editingStudios = true;
        try
        {
            bool buying = request.ModuleId == null;
            if (buying)
            {
                if (_workplace.NextRoom == int.MaxValue || _studioOrdinal == int.MaxValue) return Rejected();
                ModAPI.FireHooks(ModAPI.GameHook.BeforeOfficeUpgrade);
                if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeOfficeUpgrade) || ModDecisionReadOnly || expectedRevision != StudioRevision)
                    return Rejected();
            }
            // Do not trust a cached green preview, including after mod hooks or a furniture move.
            var preview = PreviewStudioEdit(request);
            if (!preview.Valid) return new(false, preview.Message);
            var module = preview.Module;
            if (buying)
            {
                if (!_res.SpendMoney(BonusRoomData.Data[module.Type].Cost, "office_room"))
                    return new(false, Loc.Tr("ui.insufficient_funds"));
                _studioOrdinal++;
                _workplace.NextRoom++;
            }
            if (request.Demolish && !RemoveStudioDevices(module)) return Rejected();
            StudioModules.RemoveAll(m => m.ModuleId == module.ModuleId);
            if (!request.Demolish) StudioModules.Add(module);
            ReplaceStudioGroups(preview.Floor);
            _roomMgr.StudioInventoryChanged();
            WorkplaceInventoryChanged();
            _roomMgr.RefreshNameplates();
            if (buying) ModAPI.FireHooks(ModAPI.GameHook.AfterOfficeUpgrade);
            return new(true, preview.Message, module.ModuleId);
        }
        finally { _editingStudios = false; }
    }

    private void ReplaceStudioGroups(StudioFloorSnapshot floor)
    {
        StudioClusters.RemoveAll(c => c.FloorId == floor.FloorId);
        StudioClusters.AddRange(floor.Clusters);
    }

    // Compatibility for the legacy ModAPI, never a second abstract purchase path.
    internal bool BuyFirstAvailableStudio(BonusRoom type)
    {
        if (_loadingWorkplace || _workplace == null || _editingStudios || ModDecisionReadOnly || !BonusRoomData.Data.ContainsKey(type)) return false;
        var template = new IndoorStudioModule(NextStudioId, type, "office", 1, 0, 0, 0, 0, _workplace.NextRoom, GameMonth);
        foreach (var m in StudioPlacementCandidates(template))
        {
            var request = new StudioPlacementRequest(type, m.HostKind, m.FloorId, m.SpaceId, m.GridX, m.GridZ, m.QuarterTurns);
            if (PreviewStudioEdit(request).Valid) return TryCommitStudioEdit(request, StudioRevision).Success;
        }
        return false;
    }

    // index is the desired final index, -1 removes the team. The entire move, including
    // a transfer away from a different studio, produces one workplace reconciliation.
    internal IndoorStudioCluster GetStudioCluster(string clusterOrModuleId) => StudioClusters.Find(c =>
        c.ClusterId == clusterOrModuleId || c.ModuleIds.Contains(clusterOrModuleId));

    internal IndoorStudioCluster[] GetStudioRoomSnapshots(int? floorId = null) => StudioClusters
        .Where(c => !floorId.HasValue || c.FloorId == floorId.Value)
        .Select(c => c with { ModuleIds = c.ModuleIds.ToArray(), OrderedTeams = c.OrderedTeams.ToArray() }).ToArray();

    internal StudioTeamEditPreview PreviewStudioTeamEdit(string clusterId, string teamId, int index)
    {
        StudioTeamEditPreview Invalid() => new(false, StudioRevision, [], 0);
        if (_editingStudios || ModDecisionReadOnly || _loadingWorkplace || _workplace == null ||
            !_teamMgr.Teams.Any(t => t.DesktopId == teamId) || index < -1) return Invalid();
        var target = GetStudioCluster(clusterId);
        if (target == null) return Invalid();
        var assigned = target.OrderedTeams.FirstOrDefault(a => a.TeamDesktopId == teamId);
        if (index < 0 && assigned == null) return Invalid();
        var proposed = StudioClusters.ToArray();
        for (int i = 0; i < StudioClusters.Count; i++)
        {
            var cluster = StudioClusters[i];
            var list = cluster.OrderedTeams.Where(a => a.TeamDesktopId != teamId).ToList();
            if (cluster == target && index >= 0)
                list.Insert(Math.Min(index, list.Count), assigned ?? new StudioTeamAssignment(teamId, target.ModuleIds[0]));
            if (!list.SequenceEqual(cluster.OrderedTeams)) proposed[i] = cluster with { OrderedTeams = list.ToArray() };
        }
        int missing = StudioRelocationShortage(proposed);
        return new(missing == 0, StudioRevision, proposed, missing);
    }

    internal bool EditStudioTeam(string clusterId, string teamId, int index, long expectedRevision) =>
        TryCommitStudioTeamEdit(clusterId, teamId, index, expectedRevision);

    internal bool TryCommitStudioTeamEdit(string clusterId, string teamId, int index, long expectedRevision)
    {
        if (expectedRevision != StudioRevision) return false;
        var preview = PreviewStudioTeamEdit(clusterId, teamId, index);
        if (!preview.Valid)
        {
            if (preview.MissingSeats > 0)
                ShowToast(Loc.Tr("indoor_studio.manage"), Loc.TrF("indoor_studio.missing_seats_fmt", preview.MissingSeats), DeskGold);
            return false;
        }
        StudioClusters.Clear();
        StudioClusters.AddRange(preview.Groups);
        WorkplaceInventoryChanged();
        _roomMgr.RefreshNameplates();
        return true;
    }

    private void PruneStudioTeams()
    {
        if (StudioClusters.Count == 0) return;
        var valid = _teamMgr.Teams.Select(t => t.DesktopId).ToHashSet(StringComparer.Ordinal);
        for (int i = 0; i < StudioClusters.Count; ++i)
        {
            var group = StudioClusters[i];
            var active = group.OrderedTeams.Where(a => valid.Remove(a.TeamDesktopId)).ToArray();
            if (active.Length != group.OrderedTeams.Length) StudioClusters[i] = group with { OrderedTeams = active };
        }
    }

    private void NotifyStudioRosterChanged()
    {
        RegisterStudioLayoutGuard();
        StudioRevision++;
        if (!_loadingWorkplace) StudioChanged?.Invoke();
    }
}
