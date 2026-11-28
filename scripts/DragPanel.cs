using Godot;

/// <summary>
/// 可拖动、可缩放的 Panel。
/// 拖拽区域：顶部 36px（避开按钮等交互控件）。
/// 缩放：拖拽边缘和四角。
/// </summary>
public partial class DragPanel : Panel
{
    /// <summary>切换管理页面或批量关闭时保留此窗口。面板可自行绑定关闭操作。</summary>
    public bool Protected { get; set; }

    private bool _dragging;
    private Vector2 _dragOffset;
    private Vector2 _gesturePointer;
    private bool _resizing;
    private Vector2 _resizeStartSize;
    private Vector2 _resizeStartPos;
    private Vector2 _resizeStartMouse;
    private int _resizeEdge;

    private const float ResizeMargin = 6f;
    public Vector2 MinimumWindowSize { get; set; } = new(300, 200);
    public event System.Action Activated;

    private float _scale = 1f;
    private bool _ready;

    public void SetScale(float s) => _scale = s;

    /// <summary>自定义拖拽条高度（默认36）</summary>
    public float DragZoneHeight { get; set; } = 36f;

    public override void _Ready()
    {
        _ready = true;
        MouseFilter = MouseFilterEnum.Stop;
        GuiInput += OnPanelInput;
        if (ClipContents)
        {
            Draw += DrawResizeGrip;
            Resized += QueueRedraw;
        }
    }

    private void DrawResizeGrip()
    {
        var color = new Color("83949a");
        for (int inset = 8; inset <= 16; inset += 4)
            DrawLine(Size - new Vector2(inset, 4) * _scale, Size - new Vector2(4, inset) * _scale, color, 1);
    }

    public override void _Input(InputEvent input)
    {
        if (!_ready || !IsVisibleInTree() || IsQueuedForDeletion()) return;
        if (input is InputEventMouseMotion motion && (_dragging || _resizing))
            _gesturePointer = GetCanvasTransform().AffineInverse() * motion.Position;
        if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
        var hovered = GetViewport().GuiGetHoveredControl();
        if (hovered == this || (hovered != null && IsAncestorOf(hovered))) BringToFront();
    }

    private void BringToFront()
    {
        if (Activated != null) { Activated.Invoke(); return; }
        var p = GetParent();
        if (p != null && p.GetChildCount() > 0 && p.GetChild(p.GetChildCount() - 1) != this)
            p.MoveChild(this, p.GetChildCount() - 1);
    }

    private void OnPanelInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            if (mb.Pressed)
            {
                var localPos = mb.Position;
                _gesturePointer = GetGlobalTransform() * localPos;

                // 边缘缩放优先
                _resizeEdge = GetResizeEdge(localPos);
                if (_resizeEdge != 0)
                {
                    _resizing = true;
                    _dragging = false;
                    _resizeStartSize = Size;
                    _resizeStartPos = GlobalPosition;
                    _resizeStartMouse = _gesturePointer;
                    BringToFront();
                    AcceptEvent();
                    return;
                }

                // 顶部区域拖拽
                float barH = DragZoneHeight * _scale;
                if (localPos.Y >= 0 && localPos.Y <= barH)
                {
                    _dragging = true;
                    _resizing = false;
                    _dragOffset = _gesturePointer - GlobalPosition;
                    BringToFront();
                    AcceptEvent();
                }
            }
            else
            {
                _dragging = false;
                _resizing = false;
                _resizeEdge = 0;
            }
        }
    }

    private int GetResizeEdge(Vector2 localPos)
    {
        var s = Size;
        float margin = ResizeMargin * _scale;
        if (localPos.X < 0 || localPos.X > s.X || localPos.Y < 0 || localPos.Y > s.Y)
            return 0;
        var bottomRight = s - localPos;
        if (ClipContents && bottomRight.X + bottomRight.Y <= 22 * _scale) return 2 | 8;
        int edge = 0;
        if (localPos.X <= margin) edge |= 1;
        if (localPos.X >= s.X - margin) edge |= 2;
        if (localPos.Y <= margin) edge |= 4;
        if (localPos.Y >= s.Y - margin) edge |= 8;
        return edge;
    }

    private static CursorShape GetEdgeCursor(int edge)
    {
        return edge switch
        {
            1 | 4 or 2 | 8 => CursorShape.Fdiagsize,
            2 | 4 or 1 | 8 => CursorShape.Bdiagsize,
            1 or 2 => CursorShape.Hsize,
            4 or 8 => CursorShape.Vsize,
            _ => CursorShape.Arrow
        };
    }

    public override void _Process(double delta)
    {
        var args = ModMethodOverride.Args(("delta", delta));
        ModMethodOverride.CallVoid("dragpanel_process", args, () =>
        {
            if (!_ready) return;

            var vpSize = GetViewport().GetVisibleRect().Size;
            var mousePos = _gesturePointer;

            if (!_resizing && !_dragging)
            {
                var localPos = GetLocalMousePosition();
                float sX = Size.X, sY = Size.Y;
                bool mouseInside = localPos.X >= 0 && localPos.X <= sX && localPos.Y >= 0 && localPos.Y <= sY;
                MouseDefaultCursorShape = mouseInside ? GetEdgeCursor(GetResizeEdge(localPos)) : CursorShape.Arrow;
            }

            if (_dragging)
            {
                var newPos = mousePos - _dragOffset;
                newPos.X = Mathf.Clamp(newPos.X, 0, Mathf.Max(0, vpSize.X - Size.X));
                newPos.Y = Mathf.Clamp(newPos.Y, 0, Mathf.Max(0, vpSize.Y - Size.Y));
                GlobalPosition = newPos;
            }

            if (_resizing)
            {
                var mouseDelta = mousePos - _resizeStartMouse;
                var newSize = _resizeStartSize;
                var newPos = _resizeStartPos;
                var minSize = MinimumWindowSize.Min(vpSize);
                var farEdge = _resizeStartPos + _resizeStartSize;

                if ((_resizeEdge & 2) != 0)
                    newSize.X = Mathf.Clamp(_resizeStartSize.X + mouseDelta.X, minSize.X, Mathf.Max(minSize.X, vpSize.X - newPos.X));
                if ((_resizeEdge & 8) != 0)
                    newSize.Y = Mathf.Clamp(_resizeStartSize.Y + mouseDelta.Y, minSize.Y, Mathf.Max(minSize.Y, vpSize.Y - newPos.Y));
                if ((_resizeEdge & 1) != 0)
                {
                    float dx = Mathf.Clamp(mouseDelta.X, -_resizeStartPos.X, Mathf.Max(-_resizeStartPos.X, farEdge.X - minSize.X - _resizeStartPos.X));
                    newSize.X = _resizeStartSize.X - dx;
                    newPos.X = _resizeStartPos.X + dx;
                }
                if ((_resizeEdge & 4) != 0)
                {
                    float dy = Mathf.Clamp(mouseDelta.Y, -_resizeStartPos.Y, Mathf.Max(-_resizeStartPos.Y, farEdge.Y - minSize.Y - _resizeStartPos.Y));
                    newSize.Y = _resizeStartSize.Y - dy;
                    newPos.Y = _resizeStartPos.Y + dy;
                }

                Size = newSize;
                GlobalPosition = newPos;
            }
        });
    }

    public override void _ExitTree()
    {
        if (_ready)
        {
            GuiInput -= OnPanelInput;
        }
    }
}
