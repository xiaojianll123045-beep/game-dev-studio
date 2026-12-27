using Godot;
using System.Linq;
using System.Text.Json.Serialization;
internal sealed record StudioTeamAssignment(string TeamDesktopId, string AnchorModuleId);
internal sealed record IndoorStudioCluster(string ClusterId, BonusRoom Type, int FloorId, string[] ModuleIds,
    StudioTeamAssignment[] OrderedTeams)
{
    [JsonIgnore] public int Capacity => ModuleIds.Length * IndoorStudioModule.Capacity;
}
internal enum StudioWallKind { Perimeter, SharedPartition, OpenSeam, HostWall, Door, Shared = SharedPartition }
internal sealed record StudioWallSegment(Vector2 From, Vector2 To, Vector2 Outward, StudioWallKind Kind,
    string ModuleId, string OtherModuleId = null);
internal static class IndoorStudioSpec
{
    public const float Width = IndoorStudioModule.WidthHalfUnits * .5f, Depth = IndoorStudioModule.DepthHalfUnits * .5f;
    public const int Capacity = IndoorStudioModule.Capacity;
    public const float MergeLength = 1.2f, DoorWidth = IndoorStudioModule.DoorWidth, DoorClearance = IndoorStudioModule.DoorClearance;
    // Floor-local X/Z and Godot Y rotation, in radians. Seat 1..3 face -Z, 4..5 face +Z.
    internal static (Vector2 Position, float Yaw) SeatPose(IndoorStudioModule module, int slot)
    {
        var seat = CampusView.StudioLocalSeat(slot);
        var offset = new Vector2(seat.Chair.X, seat.Chair.Z);
        float angle = module.QuarterTurns * Mathf.Pi * .5f;
        return (module.Bounds.GetCenter() + offset.Rotated(angle), seat.Yaw - angle);
    }
}
internal sealed record StudioSeatSnapshot(string ModuleId, int Number, WorkplaceSeat Seat, int? EmployeeId, bool Equipped, bool Present)
{
    public string Socket => System.FormattableString.Invariant($"indoor-studio/{ModuleId}/{Number}");
    public bool HasComputer => Equipped;
    public Vector2 LocalPos { get; init; }
    public float Yaw { get; init; }
}
internal sealed record StudioFloorSnapshot(int FloorId, IndoorStudioModule[] Modules, IndoorStudioCluster[] Clusters,
    StudioWallSegment[] WallSegments, StudioSeatSnapshot[] Seats, long Revision)
{
    public Rect2[] ReservedFootprints => Modules.Where(m => !m.PendingPlacement).Select(m => m.Bounds).ToArray();
    // Filter the authoritative segments, never reconstruct topology in the renderer.
    public StudioDoorSegment[] DoorSegments => WallSegments.Where(w => w.Kind == StudioWallKind.Door)
        .Select(w => new StudioDoorSegment(w.From, w.To, w.Outward, w.ModuleId)).ToArray();
    public StudioOpenEdge[] OpenSharedEdges => WallSegments.Where(w => w.Kind == StudioWallKind.OpenSeam)
        .Select(w => new StudioOpenEdge(w.From, w.To, w.ModuleId, w.OtherModuleId)).ToArray();
}
internal sealed record StudioDoorSegment(Vector2 From, Vector2 To, Vector2 Outward, string ModuleId);
internal sealed record StudioOpenEdge(Vector2 From, Vector2 To, string ModuleId, string OtherModuleId);
internal sealed record StudioPlacementRequest(BonusRoom Type, string HostKind, int FloorId, int SpaceId,
    int GridX, int GridZ, int QuarterTurns, string ModuleId = null, bool Demolish = false);
internal sealed record StudioPlacementPreview(bool Valid, string Message, StudioFloorSnapshot Floor, IndoorStudioModule Module);
internal sealed record StudioCommandResult(bool Success, string Message, string ModuleId = null);
internal sealed record StudioTeamEditPreview(bool Valid, long Revision, IndoorStudioCluster[] Groups, int MissingSeats);
internal sealed record StudioRosterPreview(string TeamDesktopId, int Occupied, int Equipped, int Overflow);

// Optional scene adapters. Validators may veto edits, never bypass the persistent floor checks.
public partial class GameManager
{
    internal System.Func<IndoorStudioModule, bool> StudioGeometryValidator { get; set; }
    internal System.Func<StudioFloorSnapshot, bool> StudioRouteValidator { get; set; }
    internal event System.Action<BonusRoom, string> StudioPlacementRequested;

    internal bool BeginIndoorStudioPlacement(BonusRoom type, string pendingModuleId = null)
    {
        if (ModDecisionReadOnly || _loadingWorkplace || !BonusRoomData.Data.ContainsKey(type)) return false;
        if (pendingModuleId != null && !StudioModules.Any(m => m.ModuleId == pendingModuleId && m.Type == type)) return false;
        if (StudioPlacementRequested != null) StudioPlacementRequested(type, pendingModuleId);
        else if (pendingModuleId != null && StudioMoveRequested != null) StudioMoveRequested(pendingModuleId);
        else return false;
        return true;
    }
}
