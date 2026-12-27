using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record TreeTechnology(string Id, string Title, string Branch, string[] Parents,
    string State, string Caption, string[] Filters);

// Graph coordinates are stable during navigation. No scene nodes per vertex or edge.
public partial class ResearchTreeCanvas : Control
{
    private const float Width = 218, Pitch = 288;
    private const TextServer.LineBreakFlag Wrap = TextServer.LineBreakFlag.Mandatory |
        TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.Adaptive;
    private readonly Dictionary<string, Rect2> _boxes = new();
    private readonly Dictionary<string, float> _captions = new();
    private readonly List<(Rect2 Area, string Name)> _lanes = new();
    private readonly List<(string From, string To, Vector2[] Path, Rect2 Bounds)> _edges = new();
    private readonly HashSet<string> _chain = new();
    private Dictionary<string, TreeTechnology> _items = new();
    private Vector2 _extent, _press, _startPan, _previous;
    private MouseButton _button;
    private bool _drag, _fit;
    private Font _font;
    internal event Action<string> Chosen;
    internal event Action Inspect;
    internal string SelectedId { get; private set; } = "";
    internal float Zoom { get; private set; } = 1;
    internal Vector2 Pan { get; private set; }
    internal int MatchCount => _boxes.Count;
    internal Rect2 NodeBounds(string id) => _boxes.TryGetValue(id, out var box)
        ? new Rect2(Pan + box.Position * Zoom, box.Size * Zoom) : default;

    public override void _Ready()
    {
        ClipContents = true;
        FocusMode = FocusModeEnum.All;
        MouseFilter = MouseFilterEnum.Stop;
        MouseForcePassScrollEvents = false;
        FocusEntered += QueueRedraw;
        FocusExited += QueueRedraw;
        Resized += () => {
            if (_fit) Fit();
            else if (_previous.X > 0 && _previous.Y > 0) Pan += (Size - _previous) / 2;
            else Center();
            _previous = Size;
            QueueRedraw();
        };
    }

    internal void Display(IEnumerable<TreeTechnology> data, string preferred, bool preserve = false)
    {
        var old = _items;
        _items = data.ToDictionary(n => n.Id);
        bool changed = !old.Keys.SequenceEqual(_items.Keys);
        if (changed || _font == null || _items.Values.Any(n => old[n.Id].Title != n.Title)) LayoutGraph();
        else foreach (var n in _items.Values)
        {
            if (old[n.Id].Caption == n.Caption) continue;
            float h = _font.GetMultilineStringSize(n.Caption, HorizontalAlignment.Left, Width - 30, 13, brkFlags: Wrap).Y;
            if (h != _captions[n.Id]) { LayoutGraph(); break; }
        }
        string id = _items.ContainsKey(preferred) ? preferred : _boxes.Keys.FirstOrDefault() ?? "";
        Choose(id);
        if (_fit && preserve) Fit();
        else if (!preserve || changed) Locate(id);
    }

    private void LayoutGraph()
    {
        _boxes.Clear(); _edges.Clear(); _lanes.Clear(); _captions.Clear();
        _font = GetThemeFont("font", "Label");
        float Height(string text, int size, float width) => _font.GetMultilineStringSize(text,
            HorizontalAlignment.Left, width, size, brkFlags: Wrap).Y;
        var depth = new Dictionary<string, int>();
        int Column(string id)
        {
            if (depth.TryGetValue(id, out var known)) return known;
            depth[id] = 0; // also bound unexpected cyclic mod references
            return depth[id] = _items[id].Parents.Where(_items.ContainsKey).Select(p => Column(p) + 1).DefaultIfEmpty().Max();
        }
        float y = 12, right = 0;
        foreach (var branch in _items.Values.GroupBy(n => n.Branch))
        {
            float top = y;
            y += Height(branch.Key, 16, 420) + 25;
            // Spread large cohorts over several columns, keeping later levels to their right.
            int shift = 0;
            float bottom = y;
            foreach (var level in branch.GroupBy(n => Column(n.Id)).OrderBy(g => g.Key))
            {
                int count = Math.Max(1, (level.Count() + 4) / 5);
                var cursors = Enumerable.Repeat(y, count).ToArray();
                int i = 0;
                foreach (var n in level)
                {
                    int slot = i++ % count;
                    _captions[n.Id] = Height(n.Caption, 13, Width - 30);
                    float height = 30 + Height(n.Title, 16, Width - 30) + _captions[n.Id];
                    float x = 35 + (shift + level.Key + slot) * Pitch;
                    _boxes[n.Id] = new Rect2(x, cursors[slot], Width, height);
                    cursors[slot] += height + 26;
                    bottom = Math.Max(bottom, cursors[slot]);
                    right = Math.Max(right, x + Width + 35);
                }
                shift += count - 1;
            }
            _lanes.Add((new Rect2(8, top, Math.Max(right, 460) - 16, bottom - top), branch.Key));
            y = bottom + 12;
        }
        _extent = new Vector2(Math.Max(right, 460), y);
        foreach (var n in _items.Values)
        foreach (string parent in n.Parents)
        {
            if (!_boxes.TryGetValue(parent, out var src)) continue;
            var dst = _boxes[n.Id];
            var a = new Vector2(src.End.X, src.GetCenter().Y);
            var b = new Vector2(dst.Position.X, dst.GetCenter().Y);
            float rail = src.End.Y + 12;
            Vector2[] points = b.X - a.X == Pitch - Width
                ? [a, new(a.X + 35, a.Y), new(a.X + 35, b.Y), b]
                : [a, new(a.X + 19, a.Y), new(a.X + 19, rail), new(b.X - 19, rail), new(b.X - 19, b.Y), b];
            _edges.Add((parent, n.Id, points, new Rect2(a, Vector2.Zero).Expand(b).Expand(new(a.X, rail)).Grow(24)));
        }
    }

    private void Choose(string id)
    {
        SelectedId = id;
        _chain.Clear();
        void Trace(string key)
        {
            if (!_items.TryGetValue(key, out var item) || !_chain.Add(key)) return;
            foreach (string parent in item.Parents) Trace(parent);
        }
        Trace(id);
        AccessibilityName = _items.TryGetValue(id, out var current) ? current.Title + " · " + current.Caption : Loc.Tr("research_tree.empty");
        QueueRedraw();
        Chosen?.Invoke(id);
    }

    private void Center()
    {
        if (_boxes.TryGetValue(SelectedId, out var box)) Pan = Size / 2 - box.GetCenter() * Zoom;
        QueueRedraw();
    }

    internal void Locate(string id)
    {
        if (!_boxes.ContainsKey(id)) return;
        if (id != SelectedId) Choose(id);
        _fit = false;
        Zoom = Math.Max(.9f, Zoom);
        Center();
    }

    internal void Fit()
    {
        if (Size.X <= 0 || Size.Y <= 0 || MatchCount == 0) return;
        _fit = true;
        Zoom = Math.Min(1.2f, Math.Min(Size.X / _extent.X, Size.Y / _extent.Y));
        Pan = (Size - _extent * Zoom) / 2;
        QueueRedraw();
    }

    internal void ScaleAt(Vector2 cursor, float factor)
    {
        _fit = false;
        float next = Math.Clamp(Zoom * factor, Math.Min(.15f, Zoom), 2.2f);
        Pan = cursor - (cursor - Pan) * (next / Zoom);
        Zoom = next;
        QueueRedraw();
    }

    private string Hit(Vector2 pos)
    {
        var point = (pos - Pan) / Zoom;
        foreach (var pair in _boxes) if (pair.Value.HasPoint(point)) return pair.Key;
        return "";
    }
    public override string _GetTooltip(Vector2 atPosition) => _items.TryGetValue(Hit(atPosition), out var n)
        ? n.Title + " · " + n.Caption : Loc.Tr("research_tree.help");

    public override void _GuiInput(InputEvent input)
    {
        if (input is InputEventMouseButton e)
        {
            if (e.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
            {
                if (e.Pressed) ScaleAt(e.Position, e.ButtonIndex == MouseButton.WheelUp ? 1.18f : 1 / 1.18f);
                AcceptEvent();
            }
            else if (e.ButtonIndex is MouseButton.Left or MouseButton.Middle)
            {
                if (e.Pressed)
                {
                    GrabFocus(); _press = e.Position; _startPan = Pan; _drag = false; _button = e.ButtonIndex;
                }
                else if (_button == e.ButtonIndex)
                {
                    _button = MouseButton.None;
                    if (!_drag && e.ButtonIndex == MouseButton.Left && Hit(e.Position) is { Length: > 0 } id)
                    {
                        if (Zoom < .5f) Locate(id); else Choose(id);
                    }
                }
                AcceptEvent();
            }
        }
        else if (input is InputEventMouseMotion motion && _button != MouseButton.None)
        {
            if (_drag || motion.Position.DistanceTo(_press) > 4)
            {
                _drag = true; _fit = false; Pan = _startPan + motion.Position - _press; QueueRedraw();
            }
            AcceptEvent();
        }
        else if (input is InputEventKey { Pressed: true } key && MatchCount > 0)
        {
            switch (key.Keycode)
            {
                case Key.Home: Fit(); break;
                case Key.End: Locate(SelectedId); break;
                case Key.Enter: case Key.KpEnter: Inspect?.Invoke(); break;
                case Key.Equal: case Key.Plus: case Key.KpAdd: ScaleAt(Size / 2, 1.2f); break;
                case Key.Minus: case Key.KpSubtract: ScaleAt(Size / 2, 1 / 1.2f); break;
                case Key.Left: case Key.Right: case Key.Up: case Key.Down:
                    var dir = key.Keycode switch { Key.Left => Vector2.Left, Key.Right => Vector2.Right,
                        Key.Up => Vector2.Up, _ => Vector2.Down };
                    var center = _boxes[SelectedId].GetCenter();
                    var nearest = _boxes.Select(pair => (pair.Key, Delta: pair.Value.GetCenter() - center))
                        .Where(p => p.Delta.Dot(dir) > 1)
                        .OrderBy(p => p.Delta.Length() + 2 * Math.Abs(dir.Cross(p.Delta))).FirstOrDefault();
                    if (nearest.Key != null) Locate(nearest.Key);
                    break;
                default: return;
            }
            AcceptEvent();
        }
    }

    internal static Color Tint(string state) => state switch {
        "owned" => new("176448"), "usable" => new("126683"), "ready" => new("80511c"),
        "active" or "priority" => new("6944a2"), "world" => new("405c97"), _ => new("586373") };

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), new Color("dee6e4"));
        if (_font == null) return;
        var view = new Rect2(-Pan / Zoom, Size / Zoom);
        DrawSetTransform(Pan, 0, Vector2.One * Zoom);
        void Text(string title, Vector2 at, int size, float width, Color color) =>
            DrawMultilineString(_font, at + Vector2.Down * _font.GetAscent(size), title,
                HorizontalAlignment.Left, width, size, -1, color, Wrap);
        int number = 0;
        foreach (var (area, name) in _lanes)
        {
            number++;
            if (!view.Intersects(area)) continue;
            DrawRect(area, new Color(number % 2 == 0 ? "eef3ee" : "f5f6f1"));
            if (Zoom >= .32f) Text(name, new(Math.Max(area.Position.X, view.Position.X) + 12, area.Position.Y + 8),
                16, 420, new Color("344956"));
        }
        for (int pass = 0; pass < 2; pass++)
        foreach (var edge in _edges)
        {
            if (!edge.Bounds.Intersects(view)) continue;
            bool hot = _chain.Contains(edge.To) || edge.From == SelectedId;
            if (hot != (pass == 1) || (!hot && (Zoom < .36f || _items[edge.From].Branch != _items[edge.To].Branch))) continue;
            Color color = new(hot ? "008675" : "9aafae");
            DrawPolyline(edge.Path, color, hot ? 3 : 1.5f, true);
            Vector2 end = edge.Path[^1];
            DrawColoredPolygon(new[] { end, end + new Vector2(-9, -5), end + new Vector2(-9, 5) }, color);
        }
        foreach (var (id, box) in _boxes)
        {
            if (!view.Intersects(box.Grow(5))) continue;
            var n = _items[id];
            bool selected = id == SelectedId;
            Color tint = Tint(n.State);
            if (_chain.Contains(id)) DrawRect(box.Grow(selected ? 5 : 2), new Color(selected ? "063e48" : "009687"));
            DrawRect(box, Zoom < .48f ? tint : new Color(selected ? "dcfff3" : "ffffff"));
            if (Zoom < .48f) continue;
            DrawRect(new Rect2(box.Position, new Vector2(6, box.Size.Y)), tint);
            Text(n.Title, box.Position + new Vector2(15, 9), 16, Width - 30, new Color("182e39"));
            float h = _captions[id];
            Text(n.Caption, box.Position + new Vector2(15, box.Size.Y - h - 9), 13, Width - 30, tint);
        }
        DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        if (HasFocus()) DrawRect(new Rect2(Vector2.Zero, Size).Grow(-1), new Color("007668"), false, 2);
    }
}
