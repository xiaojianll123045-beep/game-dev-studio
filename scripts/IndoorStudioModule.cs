using Godot;
using System.Text.Json.Serialization;

// Floor-local x/z in metres; integer grid coordinates are half metres.
internal sealed record IndoorStudioModule(string ModuleId, BonusRoom Type, string HostKind, int FloorId,
    int SpaceId, int GridX, int GridZ, int QuarterTurns, int WorkplaceRoomId, int BuiltMonth, bool PendingPlacement = false)
{
    public const int WidthHalfUnits = 12, DepthHalfUnits = 10, Capacity = 5;
    public const float DoorWidth = 1.2f, DoorClearance = 1.2f;
    [JsonIgnore] public int LocalXmm => GridX * 500;
    [JsonIgnore] public int LocalZmm => GridZ * 500;
    [JsonIgnore] public int Facing => QuarterTurns;
    [JsonIgnore] public Rect2 Bounds => new(GridX * .5f, GridZ * .5f,
        QuarterTurns % 2 == 0 ? 6 : 5, QuarterTurns % 2 == 0 ? 5 : 6);
    public WorkplaceSeat Seat(int number) => new(FloorId, WorkplaceRoomId, number);
}
