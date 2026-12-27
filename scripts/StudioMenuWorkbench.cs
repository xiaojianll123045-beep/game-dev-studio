using System.Text.Json;
using Godot;

// A spot illustration of a cover disk, printed directly inside the feature entry.
public partial class StudioMenuWorkbench : Control
{
    private static readonly JsonElement Layout = LoadLayout();
    internal static float Metric(string key) => Layout.GetProperty(key).GetSingle();
    private static JsonElement LoadLayout()
    {
        using var document = JsonDocument.Parse(FileAccess.GetFileAsString("res://assets/ui/menu_layout.json"));
        return document.RootElement.Clone();
    }
    public override void _Ready() => Resized += QueueRedraw;
    public override void _Draw()
    {
        float scale = Mathf.Min(Size.X, Size.Y) / 80;
        if (scale <= 0) return;
        DrawSetTransform(new Vector2(4, 8) * scale, -.1f, Vector2.One * scale);
        var ink = UiTheme.Color("ink");
        var paper = UiTheme.Color("paper");
        var ochre = UiTheme.Color("warning_bg");
        DrawColoredPolygon(new Vector2[] { new(0,0), new(57,0), new(68,11), new(68,66), new(0,66) }, ink);
        DrawRect(new(10,0,39,23), UiTheme.Color("rule"));
        DrawRect(new(33,3,9,16), ink);
        DrawRect(new(8,31,52,35), paper);
        DrawRect(new(8,31,52,8), ochre);
        for (int y = 45; y < 62; y += 7) DrawLine(new(14,y),new(52,y),UiTheme.Color("rule"));
        DrawRect(new(2,58,4,5), paper);
        DrawRect(new(62,58,4,5), paper);
    }
}
