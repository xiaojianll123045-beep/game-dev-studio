using Godot;
using System;

internal partial class CampusView
{
    // All five recipes share this immutable seating jig. Do not allocate per actor or per frame.
    private static readonly StudioArtSeat[] StudioSeatJig =
        [StudioLocalSeat(1), StudioLocalSeat(2), StudioLocalSeat(3), StudioLocalSeat(4), StudioLocalSeat(5)];

    internal static ReadOnlySpan<StudioArtSeat> GetUnitSeatLocalOffsets(BonusRoom type) => StudioSeatJig;

    // One entry point for all five themes. A door suppresses hanging equipment, not the floor pattern.
    private void BuildStudioTheme(Transform3D pose, BonusRoom type, int openEdgeMask, int doorMask,
        int equippedMask, int presentMask)
    {
        // Rear displays project into the room above the desks. Do not span a rear door.
        int clearEdges = openEdgeMask | (doorMask & StudioNorth);
        StudioUnitArt(pose, type, clearEdges, equippedMask, presentMask);
        var saved = _frame;
        try
        {
            _frame = pose;
            bool active = presentMask != 0;
            switch (type)
            {
                case BonusRoom.AudioLab:
                    // Patch points over the rack in the front left equipment bay.
                    Bevel(-2.314f, 1.038f, 1.65f, .82f, .074f, .61f, "292d44");
                    for (int channel = 0; channel < 5; ++channel)
                    {
                        float x = -2.59f + channel * .138f;
                        Disc(x, 1.091f, 1.805f, .071f, .034f, .071f, "a8a1be");
                        Box(x, 1.082f, 1.551f, .067f, .015f, .281f,
                            (presentMask & (1 << channel)) != 0 ? "5ef3d4" : "595279");
                    }
                    break;
                case BonusRoom.ArtStudio:
                    // Suspended painting lights face the back gallery, never a removed partition.
                    if ((clearEdges & StudioNorth) != 0) break;
                    Box(-1.7f, 2.276f, -2.064f, 2.031f, .049f, .06f, "886450");
                    for (int i = -1; i <= 1; ++i)
                    {
                        float x = -1.7f + i * .72f;
                        Box(x, 2.227f, -2.064f, .033f, .062f, .034f, "725748");
                        Piece(Form.Column, x, 2.16f, -2.078f, .116f, .114f, .116f, "ede1ce", 0, 28);
                        Piece(Form.Column, x, 2.1f, -2.11f, .096f, .022f, .096f, active ? "fffac6" : "dbc39e", 0, 28);
                    }
                    break;
                case BonusRoom.ServerRoom:
                    // Colour-coded external coolant returns on the aisle ends of the three rack banks.
                    for (int bank = 0; bank < 3; ++bank)
                    {
                        float x = bank == 1 ? -2.34f : 2.34f;
                        float z = bank == 0 ? -.764f : .764f;
                        for (int s = -1; s <= 1; s += 2)
                        {
                            Disc(x + s * .126f, .879f, z, .065f, 1.71f, .065f, s < 0 ? "3a9ee0" : "45b8aa");
                            Disc(x + s * .126f, 1.714f, z, .098f, .087f, .098f, "9baeb7");
                        }
                    }
                    break;
                case BonusRoom.MeetingRoom:
                    // Video bar and camera centred over the presentation screen.
                    if ((clearEdges & StudioNorth) != 0) break;
                    Bevel(-1.7f, 2.24f, -2.309f, .524f, .062f, .081f, "393239");
                    Piece(Form.Column, -1.7f, 2.237f, -2.255f, .081f, .039f, .081f, "192632", 0, 90);
                    Piece(Form.Column, -1.7f, 2.237f, -2.231f, .042f, .012f, .042f, active ? "70f8c1" : "637076", 0, 90);
                    break;
                case BonusRoom.Lounge:
                    // A small cantilever sofa table on the free end of the drink cabinet.
                    Disc(-2.34f, .214f, .879f, .066f, .415f, .066f, "795132");
                    Disc(-2.34f, .427f, .879f, .438f, .046f, .438f, "b27b4e");
                    Disc(-2.34f, .457f, .879f, .366f, .018f, .366f, "edc99d");
                    Disc(-2.34f, .526f, .879f, .116f, .122f, .116f, "fff2de");
                    if (((openEdgeMask | doorMask) & StudioWest) != 0) break;
                    _frame = pose * At(-2.811f, 1.709f, 1.55f, 90);
                    Bevel(0, 0, 0, 1.389f, .758f, .064f, "303139");
                    Box(0, 0, .037f, 1.321f, .691f, .012f, active ? "719cbc" : "243542");
                    if (active)
                    {
                        Piece(Form.Column, -.32f, .13f, .054f, .284f, .014f, .284f, "f9ce85", 0, 90);
                        Piece(Form.Wedge, .219f, -.114f, .077f, .018f, .387f, .831f, "327868", 90);
                        Box(0, -.265f, .102f, 1.31f, .138f, .013f, "254e68");
                    }
                    break;
            }
        }
        finally { _frame = saved; }
    }
}
