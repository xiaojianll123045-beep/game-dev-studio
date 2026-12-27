using Godot;
using System;
using System.Linq;

// Values are in the original unit, independent of the map’s relative colour domain.
internal partial class WorldMapTrendChart : Control
{
    internal readonly record struct Point(int Year, double? Value, bool Estimated, string Caption);
    internal Point[] Points = [];
    internal int Selected;
    internal Action<int> Seek;
    private int hover = -1;

    public override void _Ready()
    {
        CustomMinimumSize = new(0, 124);
        MouseDefaultCursorShape = CursorShape.PointingHand;
        MouseExited += () => { hover = -1; QueueRedraw(); };
    }

    private float X(int i) => Points.Length <= 1 ? Size.X / 2 : 10 + (Size.X - 20) * i / (Points.Length - 1);
    private int Index(float x) => Math.Clamp(Mathf.RoundToInt((x - 10) / Mathf.Max(1, Size.X - 20) * (Points.Length - 1)), 0, Points.Length - 1);

    public override void _GuiInput(InputEvent input)
    {
        if (Points.Length == 0) return;
        if (input is InputEventMouseMotion motion)
        {
            hover = Index(motion.Position.X);
            QueueRedraw();
        }
        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click)
        {
            Seek?.Invoke(Index(click.Position.X));
            AcceptEvent();
        }
    }

    public override void _Draw()
    {
        if (Size.X < 32 || Points.Length == 0) return;
        var values = Points.Where(p => p.Value.HasValue).Select(p => p.Value.Value).ToArray();
        if (values.Length == 0) return;
        double lo = values.Min(), hi = values.Max();
        float bottom = Size.Y - 24;
        int focus = Math.Clamp(hover < 0 ? Selected : hover, 0, Points.Length - 1);
        var ink = new Color("146660");
        var font = GetThemeFont("font", "Label");
        for (int i = 0; i <= 2; i++)
        {
            float y = Mathf.Lerp(30, bottom, i / 2f);
            DrawLine(new(8, y), new(Size.X - 8, y), new Color("d7d3c3"));
        }
        DrawLine(new(X(focus), 25), new(X(focus), bottom + 3), new Color("bd823c"), 1.5f);
        Vector2 previous = default;
        for (int i = 0; i < Points.Length; i++)
        {
            var sample = Points[i];
            if (sample.Value is not double v) continue;
            var pos = new Vector2(X(i), Mathf.Lerp(bottom, 30, hi == lo ? .5f : (float)((v - lo) / (hi - lo))));
            if (i > 0 && Points[i - 1].Value.HasValue && sample.Year - Points[i - 1].Year <= 1)
            {
                if (sample.Estimated || Points[i - 1].Estimated)
                    DrawDashedLine(previous, pos, ink, 1.6f, 3, false);
                else DrawLine(previous, pos, ink, 2, true);
            }
            if (i == focus || Points.Length < 28 || i == 0 || !Points[i - 1].Value.HasValue || i == Points.Length - 1 || !Points[i + 1].Value.HasValue)
                DrawCircle(pos, i == focus ? 4.5f : 2.3f, i == focus ? WorkspaceUi.Accent : ink, true, -1, true);
            previous = pos;
        }
        DrawString(font, new(0, 16), Points[focus].Caption, HorizontalAlignment.Center, Size.X, 13, WorkspaceUi.Ink);
        DrawString(font, new(4, Size.Y - 4), Points[0].Year.ToString(U01Numbers.Culture), fontSize: 12, modulate: WorkspaceUi.Muted);
        if (Points[^1].Year != Points[0].Year)
            DrawString(font, new(0, Size.Y - 4), Points[^1].Year.ToString(U01Numbers.Culture), HorizontalAlignment.Right, Size.X - 4, 12, WorkspaceUi.Muted);
    }
}

internal partial class WorldMapDecades : Control
{
    internal int[] Years = [];
    public override void _Draw()
    {
        var font = GetThemeFont("font", "Label");
        float last = -50;
        for (int i = 0; i < Years.Length; i++)
        {
            if (Years[i] % 10 != 0 || Size.X < 40) continue;
            float x = 8 + (Size.X - 16) * i / Math.Max(1, Years.Length - 1);
            float start = Mathf.Clamp(x - 18, 0, Size.X - 36);
            if (start - last < 40) continue;
            DrawLine(new(x, 0), new(x, 3), WorkspaceUi.Muted);
            DrawString(font, new(start, 15), Years[i].ToString(U01Numbers.Culture), HorizontalAlignment.Center, 36, 11, WorkspaceUi.Muted);
            last = start;
        }
    }
}
