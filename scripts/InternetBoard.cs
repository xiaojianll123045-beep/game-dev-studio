using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

// One column per region. IDs are local to this view and match the partner list below it.
internal partial class InternetBoard : Control
{
    internal record Site(string Id, string Region, bool Live, bool Player, string Description);
    internal record Route(string A, string B, bool Live);
    private Site[] _sites = [];
    private Route[] _routes = [];
    private string[] _regions = [];
    private string _focus;
    private readonly Dictionary<string, Vector2> _points = new();
    private float _step;
    internal Action<string> SelectSite;

    internal void Bind(Site[] sites, Route[] routes, string[] regions, string focus)
    {
        Name = "InternetBoard";
        _sites = sites;
        _routes = routes;
        _regions = regions;
        _focus = focus;
        _step = Math.Max(44, UiTheme.Size("body") * 2.6f);
        CustomMinimumSize = new(0, _step * (1 + Math.Max(1, sites.GroupBy(n => n.Region).Select(g => g.Count()).DefaultIfEmpty().Max())));
        MouseFilter = MouseFilterEnum.Pass;
        Resized += QueueRedraw;
    }

    public override void _Draw()
    {
        if (_regions.Length == 0) return;
        var font = GetThemeFont("font", "Label");
        float width = Size.X / _regions.Length;
        int size = Math.Min(UiTheme.Size("body"), Math.Max(10, (int)(width / 2.5f)));
        void Caption(Vector2 at, string text, Color color) => DrawString(font,
            at + new Vector2(-width / 2, (font.GetAscent(size) - font.GetDescent(size)) / 2),
            text, HorizontalAlignment.Center, width, size, color);
        _points.Clear();
        for (int i = 0; i < _regions.Length; i++)
        {
            var region = _regions[i];
            float x = width * (i + .5f);
            DrawRect(new Rect2(i * width + 1, 0, width - 2, Size.Y), WorkspaceUi.Soft);
            Caption(new(x, _step / 2), region, WorkspaceUi.Ink);
            int row = 1;
            foreach (var node in _sites.Where(n => n.Region == region))
                _points[node.Id] = new(x, (row++ + .5f) * _step);
        }
        float radius = Math.Min(width * .36f, _step * .36f);
        foreach (var edge in _routes.OrderBy(e => e.A == _focus || e.B == _focus))
        {
            if (!_points.TryGetValue(edge.A, out var a) || !_points.TryGetValue(edge.B, out var b)) continue;
            bool selected = edge.A == _focus || edge.B == _focus;
            var color = selected ? WorkspaceUi.Accent : WorkspaceUi.Muted;
            void Segment(Vector2 from, Vector2 to)
            {
                if (edge.Live) DrawLine(from, to, color, selected ? 3 : 1.5f, true);
                else DrawDashedLine(from, to, WorkspaceUi.Warn, 1.5f, 5);
            }
            // Bend long spans around intervening nodes rather than implying extra hops.
            if (a.X == b.X && Math.Abs(a.Y - b.Y) > _step * 1.1f)
            {
                var offset = new Vector2(width * .44f, 0);
                Segment(a, a + offset); Segment(a + offset, b + offset); Segment(b + offset, b);
            }
            else if (Math.Abs(a.X - b.X) > width * 1.1f)
            {
                var mid = new Vector2((a.X + b.X) / 2, Math.Min(a.Y, b.Y) - _step * .5f);
                Segment(a, mid); Segment(mid, b);
            }
            else Segment(a, b);
        }
        for (int i = 0; i < _sites.Length; i++)
        {
            var node = _sites[i];
            if (!_points.TryGetValue(node.Id, out var point)) continue;
            var ink = !node.Live ? WorkspaceUi.Warn : node.Player ? WorkspaceUi.Accent : WorkspaceUi.Ink;
            DrawCircle(point, radius, WorkspaceUi.Paper, true, -1, true);
            DrawCircle(point, radius, ink, false, node.Player ? 3 : 1.25f, true);
            if (node.Id == _focus) DrawCircle(point, radius + 4, WorkspaceUi.Accent, false, 2, true);
            Caption(point, (i + 1).ToString(), ink);
        }
    }

    private Site Hit(Vector2 pos) => _sites.FirstOrDefault(site => _points.TryGetValue(site.Id, out var point) &&
        point.DistanceTo(pos) <= Math.Min(Size.X / _regions.Length, _step) * .46f);

    public override string _GetTooltip(Vector2 atPosition) => Hit(atPosition)?.Description ?? "";
    public override void _GuiInput(InputEvent input)
    {
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click && Hit(click.Position) is { } site)
        {
            AcceptEvent();
            SelectSite?.Invoke(site.Id);
        }
    }
}
