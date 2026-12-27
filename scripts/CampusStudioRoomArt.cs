using Godot;
using System;

// Local origin = centre of the finished floor. X +/-3, Z +/-2.5. Positive Z is the preferred door.
// The two through-aisles are kept clear even when all four boundaries open into neighbours.
internal readonly record struct StudioArtSeat(Vector3 Desk, Vector3 Chair, Vector3 Approach, float Yaw);

internal partial class CampusView
{
    // Edge bits in clockwise order starting at the rear: -Z, +X, +Z, -X.
    internal const int StudioNorth = 1, StudioEast = 2, StudioSouth = 4, StudioWest = 8;
    // Public art indices are zero-based. WorkplaceSeat numbers are one-based.
    public static Vector3 GetSeatLocalPos(BonusRoom kind, int seatIndex) => StudioLocalSeat(seatIndex + 1).Chair;
    public static float GetSeatLocalYaw(BonusRoom kind, int seatIndex) => StudioLocalSeat(seatIndex + 1).Yaw;
    public static Vector3 GetSeatApproachLocalPos(BonusRoom kind, int seatIndex) => StudioLocalSeat(seatIndex + 1).Approach;
    internal static StudioArtSeat StudioLocalSeat(int number)
    {
        float x = number switch { 1 => -2.27f, 2 => -1.22f, 3 => 1.22f, 4 => -1.22f, 5 => 1.22f,
            _ => throw new ArgumentOutOfRangeException(nameof(number)) };
        float side = number <= 3 ? -1 : 1;
        // Chair top .46; the seated M09 root lies .25 above it. Approach is on the cross aisle.
        return new(new(x, 0, side * 1.84f), new(x, .71f, side * 1.14f), new(x, .779f, side * .41f), side < 0 ? 0 : Mathf.Pi);
    }

    private readonly record struct StudioFinish(string Floor, string Case, string Trim, string Lamp, string Fabric);
    private static StudioFinish StudioColors(BonusRoom type) => type switch
    {
        BonusRoom.AudioLab => new("37354c", "724335", "ad78ee", "54f9ec", "363143"),
        BonusRoom.ArtStudio => new("f5deb4", "f8efdb", "ee7353", "ffe49c", "317e89"),
        BonusRoom.ServerRoom => new("73879c", "243750", "3587c5", "43f5fb", "253048"),
        BonusRoom.MeetingRoom => new("d5b993", "774735", "dca659", "ffdf88", "295851"),
        _ => new("e3b986", "c18850", "548856", "ffd47c", "679571")
    };
    private static readonly string[] StudioPigments = ["ea5760", "ffae45", "ffda69", "48b696", "368fc8", "7858bb"];

    // All parts enter CampusArchitecture's form batches. No model resources or nodes per desk.
    private void StudioUnitArt(Transform3D pose, BonusRoom type, int openEdgeMask, int equippedMask, int presentMask)
    {
        var saved = _frame;
        try
        {
            _frame = pose;
            var p = StudioColors(type);
            bool live = presentMask != 0;
            string lamp = live ? p.Lamp : "726e64";
            for (int i = 1; i <= 5; ++i)
            {
                var seat = StudioLocalSeat(i);
                _frame = pose * new Transform3D(new Basis(Vector3.Up, seat.Yaw), seat.Desk);
                StudioWorktop(type, p, (equippedMask & (1 << (i - 1))) != 0, (presentMask & (1 << (i - 1))) != 0);
            }
            _frame = pose;
            switch (type)
            {
                case BonusRoom.AudioLab: StudioMixRoom(lamp); break;
                case BonusRoom.ArtStudio: StudioArtRoom(live); break;
                case BonusRoom.ServerRoom: StudioMachineRoom(lamp); break;
                case BonusRoom.MeetingRoom: StudioBoardroom(lamp); break;
                case BonusRoom.Lounge: StudioCafe(lamp); break;
            }
            // Wall-mounted focal feature: never leave a suspended panel over an open seam.
            if ((openEdgeMask & StudioNorth) == 0)
            {
                _frame = pose * At(-1.70f, 0, -2.345f);
                StudioFeature(type, lamp);
            }
        }
        finally { _frame = saved; }
    }

    private void StudioWorktop(BonusRoom type, StudioFinish p, bool equipped, bool active)
    {
        bool lounge = type == BonusRoom.Lounge, art = type == BonusRoom.ArtStudio;
        bool meeting = type == BonusRoom.MeetingRoom;
        string screen = active ? p.Lamp : "354658";
        string surface = type == BonusRoom.ServerRoom ? "45556d" : p.Case;
        Bevel(0, .716f, 0, 1.01f, .078f, .65f, surface);
        Box(0, .667f, .28f, .93f, .023f, .044f, active ? p.Lamp : p.Trim);
        for (int s = -1; s <= 1; s += 2)
        {
            Bevel(s * .433f, .34f, 0, .056f, .68f, .52f, meeting ? p.Trim : "414752");
            if (lounge) Bevel(s * .266f, .49f, .70f, .07f, .27f, .49f, p.Fabric);
        }
        Disc(0, .045f, .70f, .43f, .09f, .43f, "39434c");
        Disc(0, .223f, .70f, .093f, .30f, .093f, "767b7c");
        Bevel(0, .398f, .70f, .48f, .124f, .45f, p.Fabric);
        Bevel(0, .636f, .936f, .46f, .50f, .076f, p.Fabric);
        Bevel(0, .813f, .981f, .39f, .057f, .022f, p.Trim);
        if (equipped)
        {
            float tilt = art ? -46 : meeting || lounge ? -15 : -5;
            float y = art ? .938f : meeting || lounge ? .927f : 1.047f;
            float w = art ? .70f : meeting || lounge ? .45f : .61f;
            float h = art ? .405f : meeting || lounge ? .293f : .36f;
            var saved = _frame;
            if (!art && !meeting && !lounge) Box(0, .835f, -.14f, .09f, .16f, .055f, "41434c");
            _frame *= new Transform3D(new Basis(Vector3.Right, Mathf.DegToRad(tilt)), new(0, y, -.098f));
            Piece(Form.Bevel, 0, 0, 0, w, h, .045f, "202732");
            Box(0, 0, .025f, w - .045f, h - .045f, .009f, screen);
            if (active)
            {
                for (int i = 0; i < 4; i++) Box((i - 1.5f) * w * .19f, -.018f, .032f,
                    w * .14f, h * (.3f + (i * 7 % 3) * .14f), .004f, art ? StudioPigments[i] : "24617b");
            }
            _frame = saved;
            Box(0, .77f, .191f, .39f, .026f, .144f, "333840");
            Bevel(.277f, .78f, .193f, .066f, .042f, .091f, "dadcd7");
        }
        else
        {
            Box(-.043f, .767f, .048f, .32f, .022f, .366f, "efdfb6", -9);
            Box(.136f, .781f, .066f, .018f, .016f, .224f, p.Trim, 8);
        }
        if (type == BonusRoom.AudioLab)
        {
            // Padded ear cups on an arched desktop stand.
            for (int s = -1; s <= 1; s += 2)
            {
                Bevel(-.406f + s * .062f, .84f, .126f, .048f, .13f, .102f, "1f2231");
                Piece(Form.Block, -.406f + s * .049f, .932f, .126f, .019f, .105f, .023f, p.Trim, 0, 0, s * 18);
            }
            Box(-.406f, .98f, .126f, .08f, .018f, .023f, p.Trim);
        }
        if (art)
        {
            Disc(-.423f, .827f, .095f, .103f, .14f, .103f, "c06840");
            for (int i = 0; i < 3; ++i) Box(-.449f + .026f * i, .945f, .095f, .017f, .16f, .017f, StudioPigments[i + 2]);
        }
        if (lounge || meeting) Disc(.405f, .82f, .047f, .105f, .13f, .105f, "fff2da");
    }

    // Submit each canonical wall segment ONCE. Skip HostWall and OpenSeam at the caller.
    // Outward identifies which face belongs to owner; the neighbour has an independent finish.
    private void StudioWallArt(Transform3D floor, Vector2 from, Vector2 to, Vector2 outward, BonusRoom owner,
        BonusRoom? neighbour, bool door, bool live, bool neighbourLive = false)
    {
        float len = from.DistanceTo(to);
        if (len < .01f) return;
        var saved = _frame;
        try
        {
            var mid = (from + to) * .5f;
            float yaw = Mathf.RadToDeg(Mathf.Atan2(outward.X, outward.Y));
            _frame = floor * At(mid.X, 0, mid.Y, yaw);
            var p = StudioColors(owner);
            if (door)
            {
                // The posts sit outside the clear aperture. A sliding glass leaf is parked in its jamb.
                for (int s = -1; s <= 1; s += 2)
                {
                    Box(s * (len / 2 + .032f), 1.05f, 0, .064f, 2.10f, .146f, p.Case);
                    Box(s * (len / 2 + .032f), 1.08f, .078f, .028f, 1.95f, .012f, live ? p.Lamp : p.Trim);
                }
                Bevel(0, 2.129f, 0, len + .133f, .121f, .153f, p.Case);
                Box(0, 2.136f, .08f, len * .72f, .043f, .018f, live ? p.Lamp : p.Trim);
                // Telescoping leaves retract along the lintel, leaving the centre walkable.
                for (int s = -1; s <= 1; s += 2)
                {
                    float x = s * len * .435f;
                    Piece(Form.DisplayGlass, x, 1.048f, 0, len * .13f, 2.04f, .023f, "aadae1");
                    Box(x, 1.062f, 0, len * .13f, .074f, .031f, p.Trim);
                    Bevel(s * len * .38f, 1.062f, .036f, .024f, .312f, .044f, "c5d9da");
                }
                return;
            }
            float width = len - .003f;
            Box(0, .355f, 0, width, .71f, .075f, p.Case);
            Piece(Form.DisplayGlass, 0, 1.409f, 0, width, 1.398f, .025f, "94c9ce");
            Box(0, 2.133f, 0, width, .052f, .069f, p.Case);
            int count = Math.Max(1, (int)Math.Ceiling(len / 1.36f));
            if (len > .1f) for (int i = 0; i < count; i++)
                Box(-len / 2 + .024f + i * len / count, 1.403f, 0, .041f, 1.39f, .049f, p.Trim);
            StudioWallFinish(owner, width, -1, live);
            if (neighbour.HasValue) StudioWallFinish(neighbour.Value, width, 1, neighbourLive);
        }
        finally { _frame = saved; }
    }

    private void StudioWallFinish(BonusRoom type, float width, int face, bool live)
    {
        if (width < .085f) return;
        var p = StudioColors(type);
        Box(0, .362f, face * .048f, width - .01f, .636f, .019f, p.Case);
        Box(0, .702f, face * .056f, width - .01f, .037f, .039f, live ? p.Lamp : p.Trim);
        if (type == BonusRoom.AudioLab)
        {
            int n = Math.Max(1, (int)(width / .183f));
            for (int i = 0; i < n; ++i)
                Piece(Form.Wedge, width * ((i + .5f) / n - .5f), .378f, face * .091f, width / n * .936f,
                    .065f, .517f, i % 2 == 0 ? "232536" : "363646", 0, face * 90, 0);
        }
        else if (type == BonusRoom.ServerRoom)
        {
            for (int i = 0; i < 4; ++i) Box(0, .138f + .136f * i, face * .064f, width - .042f, .063f, .012f, "111f34");
        }
        else if (width > .25f)
        {
            int n = Math.Max(1, (int)(width / .427f));
            for (int i = 0; i < n; ++i) Box(width * ((i + .5f) / n - .5f), .36f, face * .064f, .034f, .57f, .012f, p.Trim);
        }
    }

    // A preview borrows form meshes, never their materials. Capture only the newly appended poses,
    // then roll the scratch batches back. Reuse this root across every pointer motion and rotation.
    private sealed class StudioArtGhost
    {
        internal readonly Node3D Root = new() { Name = "IndoorStudioGhost" };
        private readonly StandardMaterial3D _tint = new()
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            RenderPriority = 5
        };
        internal void SetValid(bool valid, bool merging = false) => _tint.AlbedoColor = valid && merging ? new Color(.28f, .92f, .97f, .41f) : valid ? new Color(.23f, .94f, .57f, .36f) : new Color(1, .245f, .31f, .39f);
        internal void Add(MultiMesh batch) => Root.AddChild(new MultiMeshInstance3D
        {
            Multimesh = batch, MaterialOverride = _tint, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
    }
}
