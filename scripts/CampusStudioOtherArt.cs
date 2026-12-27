using Godot;
using System;

internal partial class CampusView
{
    // Metres, finished floor centre. Local +Z is front; topology turns clockwise on the XZ map.
    public static Transform3D StudioModulePose(Vector3 centre, int clockwiseQuarterTurns) =>
        new(new Basis(Vector3.Up, -(clockwiseQuarterTurns & 3) * Mathf.Pi / 2), centre);

    public static Vector3 StudioLocalToWorld(Transform3D moduleTransform, Vector3 local) => moduleTransform * local;
    public static Vector3 StudioWorldToLocal(Transform3D moduleTransform, Vector3 world) => moduleTransform.AffineInverse() * world;

    // Chair and approach are M09 root positions, not floor projections. All five themes share this rig.
    public static (Vector3 DeskPos, float DeskYawDeg, Vector3 ChairPos, Vector3 ApproachPos)[] GetLocalSeatAnchors(BonusRoom kind)
    {
        var result = new (Vector3, float, Vector3, Vector3)[5];
        for (int i = 0; i < result.Length; ++i)
        {
            var s = StudioLocalSeat(i + 1);
            result[i] = (s.Desk, Mathf.RadToDeg(s.Yaw), s.Chair, s.Approach);
        }
        return result;
    }

    // x,z are the centre in the current floor frame. A continuous backing under every inlay
    // prevents cracks; seams are physical gaps between tiles, not overlapping coplanar faces.
    public void DrawStudioFloor(BonusRoom kind, float x, float z, float w, float d)
    {
        if (w <= 0 || d <= 0) return;
        var p = StudioColors(kind);
        bool metal = kind == BonusRoom.ServerRoom, carpet = kind == BonusRoom.AudioLab;
        Box(x, -.025f, z, w, .034f, d, metal ? "43556c" : carpet ? "232339" : "ac7957");
        int cols = Mathf.CeilToInt(w / (metal || carpet ? 1f : 1.5f));
        int rows = Mathf.CeilToInt(d / (metal || carpet ? 1f : .5f));
        float dx = w / cols, dz = d / rows;
        string alternate = kind switch
        {
            BonusRoom.AudioLab => "45415f", BonusRoom.ServerRoom => "899baa",
            BonusRoom.Lounge => "f2ce97", BonusRoom.MeetingRoom => "c9a37a", _ => "f3cc98"
        };
        for (int j = 0; j < rows; j++)
        for (int i = 0; i < cols; i++)
        {
            float cx = x - w / 2 + dx * (i + .5f), cz = z - d / 2 + dz * (j + .5f);
            Box(cx, -.004f, cz, dx * .991f, .008f, dz * .987f, (i + j) % 2 == 0 ? p.Floor : alternate);
            if (metal && (i == 0 || i == cols - 1))
                for (int k = -1; k <= 1; k++) Box(cx, .001f, cz + k * dz * .12f, dx * .56f, .002f, dz * .046f, "41546a");
        }
        if (kind == BonusRoom.ArtStudio)
            for (int i = 0; i < 6; i++) Box(x + (i - 2.5f) * w / 6, .001f, z, w * .162f, .002f, d * .12f, StudioPigments[i]);
        if (carpet || kind == BonusRoom.MeetingRoom)
            for (int s = -1; s <= 1; s += 2) Box(x + s * w * .105f, .001f, z, w * .008f, .002f, d, p.Trim);
    }

    // Submit canonical segments once; omit host walls and open seams. Outward = (-dz, dx).
    // doorCenter is distance from a in metres. A pre-split door uses doorWidth = segment length.
    public void DrawStudioWallSegment(BonusRoom kind, Vector3 a, Vector3 b, bool sharedDiff,
        BonusRoom otherKind, bool hasDoor, float doorCenter, float doorWidth)
    {
        var from = new Vector2(a.X, a.Z);
        var delta = new Vector2(b.X - a.X, b.Z - a.Z);
        float length = delta.Length();
        if (length < .01f) return;
        var along = delta / length;
        var outward = new Vector2(-along.Y, along.X);
        var floor = _frame * At(0, a.Y, 0);
        void Panel(float start, float end, bool door) => StudioWallArt(floor, from + along * start,
            from + along * end, outward, kind, sharedDiff ? otherKind : null, door, true, sharedDiff);
        if (!hasDoor || doorWidth <= 0) { Panel(0, length, false); return; }
        float width = Math.Min(doorWidth, length);
        float left = Math.Clamp(doorCenter - width / 2, 0, length - width);
        Panel(0, left, false);
        Panel(left, left + width, true);
        Panel(left + width, length, false);
    }

    // The cached preview has all devices installed; production uses actual seat masks.
    public void DrawStudioModuleInterior(BonusRoom kind, Transform3D moduleTransform, int openEdgeMask, bool activeOccupied)
    {
        const int all = (1 << IndoorStudioSpec.Capacity) - 1;
        BuildStudioTheme(moduleTransform, kind, openEdgeMask, 0, all, activeOccupied ? all : 0);
    }
}
