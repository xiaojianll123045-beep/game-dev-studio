using Godot;
using static TalentReel;

/// <summary>A batch of employee dossiers passing through a desktop reader. The host owns the clock.</summary>
public partial class TalentBulkArtwork : Control
{
    private const float PlateWidth = 316, PlateHeight = 84;
    private static readonly Color CardEdge = new("a69f88"), Portrait = new("cf9d7b");
    private float _progress;

    public TalentBulkArtwork()
    {
        CustomMinimumSize = new Vector2(0, 96);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
    }

    /// <summary>Seek directly to any frame, including the stationary completed frame at 1.</summary>
    public void SetProgress(float progress)
    {
        if (!float.IsFinite(progress)) return;
        progress = Mathf.Clamp(progress, 0, 1);
        if (_progress == progress) return;
        _progress = progress;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (Size.X <= 0 || Size.Y <= 0) return;
        DrawRect(new Rect2(Vector2.Zero, Size), Rail);
        float scale = Mathf.Min(Mathf.Min(Size.X / PlateWidth, Size.Y / PlateHeight), 1.5f);
        Vector2 origin = ((Size - new Vector2(PlateWidth, PlateHeight) * scale) / 2).Round();
        DrawSetTransform(origin, 0, Vector2.One * scale);

        // Paper travels beneath the reader arch and behind the lip of the output tray.
        Box(12, 56, 292, 6, Shell);
        Box(14, 56, 288, 1, Muted);
        int arrival = Mathf.FloorToInt(_progress * 6);
        for (int i = 0; i < 5 - arrival; i++) Slip(24 + i, 30 - 2 * i, i);
        for (int i = 0; i < arrival; i++) Slip(255 + i, 30 - 2 * i, i);
        if (_progress < 1) {
            float phase = _progress * 6 - arrival;
            float travel = phase * phase * (3 - 2 * phase);
            Slip(Mathf.Lerp(29 - arrival, 255 + arrival, travel),
                Mathf.Lerp(20 + 2 * arrival, 30 - 2 * arrival, travel), arrival);
        }
        Box(19, 51, 54, 8, Perforation);
        Box(249, 51, 55, 8, Perforation);
        Box(249, 51, 55, 2, _progress == 1 ? Foil : Muted);

        Box(141, 14, 34, 8, Shell);
        Box(141, 14, 34, 2, Brass);
        Box(168, 21, 7, 36, Shell);
        Box(156, 22, 2, 31, _progress == 1 ? Muted : Foil);
        Box(138, 54, 40, 6, Shell);
        if (_progress == 1) {
            DrawLine(new Vector2(275, 9), new Vector2(279, 13), Foil, 2);
            DrawLine(new Vector2(279, 13), new Vector2(287, 5), Foil, 2);
        }
        // Each brass segment represents one tenth of the batch.
        for (int i = 0; i < 10; i++) {
            Box(84 + i * 15, 70, 12, 3, Perforation);
            float fill = Mathf.Round(12 * Mathf.Clamp(_progress * 10 - i, 0, 1));
            if (fill > 0) Box(84 + i * 15, 70, fill, 3, Brass);
        }
    }

    private void Slip(float x, float y, int index)
    {
        x = Mathf.Round(x);
        y = Mathf.Round(y);
        Box(x, y + 2, 35, 22, CardEdge);
        Box(x, y, 35, 21, Paper);
        Box(x + 3, y + 3, 12, 15, Muted);
        Box(x + 6, y + 5, 6, 8, Portrait);
        Box(x + 5, y + 4, 8, 3, Ink);
        Box(x + 4, y + 14, 10, 4, Ink);
        Box(x + 18, y + 5, 12, 2, Ink);
        Box(x + 18, y + 10, 7 + index % 4, 2, CardEdge);
        Box(x + 18, y + 15, 9, 2, CardEdge);
    }

    private void Box(float x, float y, float width, float height, Color color) =>
        DrawRect(new Rect2(x, y, width, height), color);
}
