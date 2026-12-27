using Godot;
using System;

internal partial class CampusView
{
    // Same desk-local coordinates as StudioWorktop; suited to computer picking and overlays.
    // Zero-based art index, yaw in radians. Desktop surface is .716 + .078/2 above the floor.
    internal static (Vector3 Desktop, Vector3 Screen, float Yaw) StudioComputerLocalPose(BonusRoom kind, int seatIndex)
    {
        var seat = GetUnitSeatLocalOffsets(kind)[seatIndex];
        float height = kind switch
        {
            BonusRoom.ArtStudio => .938f,
            BonusRoom.MeetingRoom or BonusRoom.Lounge => .927f,
            _ => 1.047f
        };
        return (seat.Desk + Vector3.Up * .755f,
            seat.Desk + new Vector3(0, height, -.098f).Rotated(Vector3.Up, seat.Yaw), seat.Yaw);
    }

    // One call per unit at scene publication. Inputs are ordered by seat number (1..5), not team rank.
    // The server banks, presentation wall and coffee bar stay installed even without assigned staff.
    // Individual desktop devices and task lighting remain independent of the permanent equipment.
    internal void DrawStudioFacilityArt(Transform3D modulePose, BonusRoom kind, int openEdgeMask, int doorMask,
        ReadOnlySpan<bool> computers, ReadOnlySpan<bool> occupants)
    {
        if (computers.Length != 5 || occupants.Length != 5)
            throw new ArgumentException("Expected five equipment and five attendance flags per studio module.");
        int equipment = 0, present = 0;
        for (int i = 0; i < 5; ++i)
        {
            if (computers[i]) equipment |= 1 << i;
            if (occupants[i]) present |= 1 << i;
        }
        BuildStudioTheme(modulePose, kind, openEdgeMask, doorMask, equipment, present);
    }
}
