using Godot;
using System;

public partial class IndustryDesktopBackdrop : Control
{
    private static readonly Color Ground = new("122e38");
    private static readonly Color Trace = new("39605e");

    public override void _Draw()
    {
        DrawRect(new(Vector2.Zero, Size), Ground);
        Color line = Trace;
        for (int x = 16; x < Size.X; x += 32)
            for (int y = 16; y < Size.Y; y += 32) DrawRect(new(x, y, 1, 1), line);
        // Etched routing traces sit below file icons and scale with the desktop.
        var corner = new Vector2(Size.X * .81f, Size.Y * .82f);
        float span = Math.Min(Size.X, Size.Y) * .24f;
        for (int i = 0; i < 7; i++)
        {
            var via = corner + new Vector2(i * 10, i * 10);
            var bend = via + new Vector2(span * .34f, -span * .34f);
            var lead = bend + new Vector2(span, 0);
            DrawPolyline(new[] { via, bend, lead }, new Color(line, .55f), 1, true);
            DrawArc(via, 3, 0, Mathf.Tau, 12, line, 1, true);
        }
    }
}
