using Godot;
using System.Collections.Generic;
using MouseFilterEnum = Godot.Control.MouseFilterEnum;

// Decorations live on the original canvas items, so native clipping, layering,
// opacity and input routing stay intact. Only the explanation uses a top layer.
internal partial class TermHover : CanvasLayer
{
    private const ulong DelayMs = 800;
    private readonly Dictionary<Control, Source> _sources = new();
    private readonly Dictionary<Node, HashSet<Source>> _targets = new();
    private Window _window;
    private PanelContainer _card;
    private Label _title, _description;
    private Vector2 _pointer;
    private bool _tracking;
    private int _version;
    private ulong _since;
    private Source _active;
    private TermLexicon.Match _match;
    private Rect2 _anchor;

    public override void _Ready()
    {
        Layer = 250;
        ProcessMode = ProcessModeEnum.Always;
        _window = GetTree().Root;
        _window.MouseExited += Cancel;
        _window.FocusExited += Cancel;
        _window.SizeChanged += Cancel;
        _version = TermLexicon.Version;
        GetTree().NodeAdded += Watch;
        GetTree().NodeRemoved += Forget;
        foreach (var node in _window.FindChildren("*", "Control", owned: false)) Watch(node);
    }

    public override void _ExitTree()
    {
        GetTree().NodeAdded -= Watch;
        GetTree().NodeRemoved -= Forget;
        _window.MouseExited -= Cancel;
        _window.FocusExited -= Cancel;
        _window.SizeChanged -= Cancel;
        foreach (var source in _sources.Values) source.Owner.Draw -= source.Paint;
        _sources.Clear();
        _targets.Clear();
    }

    private void Watch(Node node)
    {
        if (node is not (Label or Button or RichTextLabel) || node is not Control c ||
            c.GetViewport() != _window || IsAncestorOf(c) || c.Name == "HudHover") return;
        var source = new Source(this, c);
        _sources.Add(c, source);
        c.Draw += source.Paint;
        c.QueueRedraw();
    }

    private void Forget(Node node)
    {
        if (node is not Control c || !_sources.Remove(c, out var source)) return;
        c.Draw -= source.Paint;
        source.Route(null);
        if (_active == source) Cancel();
    }

    // Labels normally ignore the mouse. Index them by the control which Godot
    // actually picks, without placing invisible buttons over the text.
    private Node Receiver(Control c)
    {
        while (c != null && c.GetMouseFilterWithOverride() == MouseFilterEnum.Ignore)
            c = c.GetParentControl();
        return (Node)c ?? _window;
    }

    private sealed class Source(TermHover host, Control owner)
    {
        internal readonly Control Owner = owner;
        internal readonly List<Rect2> Lines = new();
        internal readonly List<TermLexicon.Match> Words = new();
        private Node _receiver;

        internal void Route(Node next)
        {
            if (_receiver == next) return;
            if (_receiver != null && host._targets.TryGetValue(_receiver, out var previous))
            {
                previous.Remove(this);
                if (previous.Count == 0) host._targets.Remove(_receiver);
            }
            _receiver = next;
            if (next == null) return;
            if (!host._targets.TryGetValue(next, out var group)) host._targets.Add(next, group = new());
            group.Add(this);
        }

        internal void Paint()
        {
            Lines.Clear();
            Words.Clear();
            if (Owner is HoverHintText && Owner.TooltipText.Length != 0 ||
                Owner is RichTextLabel rich && !rich.IsFinished()) { Route(null); return; }
            string text = TermTextLayout.GetText(Owner);
            var matches = TermLexicon.Find(text);
            if (matches.Count == 0) { Route(null); return; }
            using var layout = TermTextLayout.Create(Owner, text);
            var clip = new Rect2(Vector2.Zero, Owner.Size);
            foreach (var match in matches)
            {
                foreach (var line in layout.Measure(match.Start, match.Length))
                {
                    var part = line.Intersection(clip);
                    if (!part.HasArea()) continue;
                    Lines.Add(part);
                    Words.Add(match);
                }
            }
            Route(Lines.Count == 0 ? null : host.Receiver(Owner));
            if (Lines.Count > 0) HoverHintText.DrawLines(Owner, Lines, false);
        }
    }

    public override void _Input(InputEvent input)
    {
        if (input is InputEventMouseMotion motion && motion.ButtonMask == 0)
        {
            _pointer = motion.Position;
            _tracking = true;
        }
        else if (input is InputEventMouseButton or InputEventMouseMotion or InputEventGesture or InputEventKey)
            Cancel();
    }

    private void Cancel()
    {
        _tracking = false;
        _active = null;
        _card?.Hide();
    }

    public override void _Process(double delta)
    {
        int version = TermLexicon.Version;
        if (version != _version)
        {
            _version = version;
            Cancel();
            foreach (var c in _sources.Keys) c.QueueRedraw();
        }
        if (!_tracking) return;
        var hovered = _window.GuiGetHoveredControl();
        if (_window.GuiIsDragging() || !_targets.TryGetValue((Node)hovered ?? _window, out var group))
        {
            Cancel();
            return;
        }
        Source hit = null;
        Rect2 anchor = default;
        TermLexicon.Match match = default;
        foreach (var source in group)
        {
            var c = source.Owner;
            if (!c.IsVisibleInTree() || c.IsQueuedForDeletion()) continue;
            var transform = c.GetGlobalTransformWithCanvas();
            if (Mathf.IsZeroApprox(transform.Determinant())) continue;
            var point = transform.AffineInverse() * _pointer;
            if (!new Rect2(Vector2.Zero, c.Size).HasPoint(point)) continue;
            if (hit != null && UiEscape.Frontmost(hit.Owner, c) != c) continue;
            for (int i = 0; i < source.Lines.Count; i++)
            {
                if (!source.Lines[i].HasPoint(point)) continue;
                if (!Exposed(c)) break;
                hit = source;
                match = source.Words[i];
                anchor = transform * source.Lines[i];
                break;
            }
        }
        if (hit == null) { Cancel(); return; }
        ulong now = Time.GetTicksMsec();
        if (_active != hit || _match != match || _anchor != anchor)
        {
            _card?.Hide();
            _active = hit;
            _match = match;
            _anchor = anchor;
            _since = now;
        }
        else if (now - _since >= DelayMs && _card?.Visible != true) ShowCard();
        else if (_card?.Visible == true && now >= _nextLine)
        {
            int last = _description.GetLineCount() - _description.MaxLinesVisible;
            _description.LinesSkipped = _description.LinesSkipped < last ? _description.LinesSkipped + 1 : 0;
            _nextLine = last <= 0 ? ulong.MaxValue : now +
                (_description.LinesSkipped == 0 || _description.LinesSkipped == last ? 4500UL : 2500UL);
        }
    }

    private ulong _nextLine;

    private bool Exposed(Control owner)
    {
        bool checkTooltip = true;
        for (var c = owner; c != null; c = c.GetParentControl())
        {
            if (c.IsQueuedForDeletion() || c.Modulate.A <= .01f) return false;
            if (c.ClipContents && !new Rect2(Vector2.Zero, c.Size).HasPoint(
                c.GetGlobalTransformWithCanvas().AffineInverse() * _pointer)) return false;
            // Respect existing help and disabled-reason tooltips, including inherited ones.
            if (!checkTooltip) continue;
            var filter = c.GetMouseFilterWithOverride();
            if (filter != MouseFilterEnum.Ignore && c.TooltipText.Length != 0) return false;
            if (filter == MouseFilterEnum.Stop) checkTooltip = false;
        }
        return true;
    }

    private void ShowCard()
    {
        if (_card == null)
        {
            _card = new PanelContainer { Name = "TermHoverCard", Visible = false, MouseFilter = MouseFilterEnum.Ignore };
            var paper = Theme.Panel(WorkspaceUi.Paper, WorkspaceUi.Accent, 7, 1, 4);
            paper.SetContentMarginAll(12);
            _card.AddThemeStyleboxOverride("panel", paper);
            _card.Resized += PlaceCard;
            AddChild(_card);
            // Keep stale child minimum sizes out of the reusable panel on its first frame.
            var content = new Control { MouseFilter = MouseFilterEnum.Ignore, ClipContents = true };
            _card.AddChild(content);
            _title = WorkspaceUi.Text("", 17, WorkspaceUi.Accent);
            _title.Name = "TermTitle";
            _description = WorkspaceUi.Text("", 15);
            _description.Name = "TermDescription";
            _description.AddThemeConstantOverride("line_spacing", 3);
            _title.MouseFilter = _description.MouseFilter = MouseFilterEnum.Ignore;
            content.AddChild(_title);
            content.AddChild(_description);
        }
        var safe = _window.GetVisibleRect().Grow(-10);
        float width = Mathf.Clamp(safe.Size.X - 24, 1, 330);
        // Set wrapping width before assigning text: a hidden container has not sorted yet.
        _title.CustomMinimumSize = _description.CustomMinimumSize = new(width, 0);
        _title.Size = _description.Size = new(width, 1);
        _title.Text = _match.Title;
        _description.Text = _match.Description;
        _title.MaxLinesVisible = 2;
        _description.LinesSkipped = 0;
        float room = Mathf.Max(_anchor.Position.Y - safe.Position.Y, safe.End.Y - _anchor.End.Y) - 9;
        float titleHeight = _title.GetMinimumSize().Y;
        float lineHeight = _description.GetLineHeight() + 3;
        int capacity = Mathf.Max(1, Mathf.FloorToInt((room - 29 - titleHeight) / lineHeight));
        _description.MaxLinesVisible = capacity;
        float bodyHeight = Mathf.Min(capacity, _description.GetLineCount()) * lineHeight - 3;
        _title.Size = new(width, titleHeight);
        _description.Position = new(0, titleHeight + 5);
        _description.Size = new(width, bodyHeight);
        _nextLine = Time.GetTicksMsec() + 4500;
        _card.Size = new(width + 24, 29 + titleHeight + bodyHeight);
        _card.Show();
        PlaceCard();
    }

    private void PlaceCard()
    {
        if (_card?.Visible != true) return;
        var safe = _window.GetVisibleRect().Grow(-10);
        var size = _card.Size;
        float y = _anchor.Position.Y - size.Y - 9;
        if (y < safe.Position.Y) y = _anchor.End.Y + 9;
        var start = new Vector2(_anchor.GetCenter().X - size.X / 2, y);
        var limit = safe.End - size;
        limit.X = Mathf.Max(safe.Position.X, limit.X);
        limit.Y = Mathf.Max(safe.Position.Y, limit.Y);
        _card.Position = start.Clamp(safe.Position, limit).Round();
    }
}
