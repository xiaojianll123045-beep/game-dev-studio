using Godot;

public partial class StudioRoom : Node
{
    public static Vector2I BuildGridSize(HouseTier tier)
    {
        var size = HouseData.Data[tier].Size;
        return new(Mathf.FloorToInt(size.X - 1), Mathf.FloorToInt(size.Z - 1));
    }
}
