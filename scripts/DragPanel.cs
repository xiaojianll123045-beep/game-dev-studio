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
    public bool Resizable { get; set; } = true;
    public Vector2 MinimumWindowSize { get; set; } = new(300, 200);
    public event System.Action Activated;

    internal bool UseTaskbar { get; set; }
    internal Control WorkspaceTaskbar { get; set; }
    private bool _taskbarMinimized;
    private DragPanel _compactCard;
    private bool _compact;
    internal bool IsCompactCard => _compact;
    public bool IsMinimized => _taskbarMinimized || IsInstanceValid(_compactCard) && !_compactCard.IsQueuedForDeletion();
    public event System.Action PresentationChanged;

    private float _scale = 1f;
    // -1 pins to the near edge, +1 to the far edge in the parent's coordinates.
    private int _dockX, _dockY;
    private float _deskOpacity = 1;
    private Tween _openingFade;
    public bool PresentationSettled => !IsMinimized && (_openingFade == null || !_openingFade.IsRunning());

    internal void CopyDeskPresentation(DragPanel previous)
    {
        (_dockX, _dockY, _deskOpacity) = (previous._dockX, previous._dockY, previous._deskOpacity);
        Modulate = new Color(Modulate, _deskOpacity);
    }

    internal void FadeIntoDesk()
    {
        Modulate = new Color(Modulate, .68f);
        _openingFade = CreateTween();
        _openingFade.TweenProperty(this, "modulate:a", _deskOpacity, .16).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
    }

    private bool _ready;

    public void SetScale(float s) => _scale = s;

    /// <summary>自定义拖拽条高度（默认36）</summary>
    public float DragZoneHeight { get; set; } = 36f;

    // Reuse the window's existing close action for the title bar and the compact card.
    // A sibling card keeps the original content laid out at its original size, even when hidden.
    public Button AddMinimizeButton(string title, Button close, CanvasItem backdrop = null)
    {
        if (!IsInGroup(UiEscape.Pages)) UiEscape.Bind(this, close);
        var button = new Button { Name = "WindowMinimize", Text = "−", Flat = close.Flat,
            FocusMode = close.FocusMode, MouseDefaultCursorShape = CursorShape.PointingHand,
            TooltipText = Loc.CurrentLang == 0 ? "最小化" : Loc.Inline("Minimize"),
            CustomMinimumSize = close.CustomMinimumSize, SizeFlagsVertical = close.SizeFlagsVertical };
        foreach (string style in new[] { "normal", "hover", "pressed", "disabled", "focus" })
            if (close.HasThemeStyleboxOverride(style)) button.AddThemeStyleboxOverride(style, close.GetThemeStylebox(style));
        foreach (string color in new[] { "font_color", "font_hover_color", "font_pressed_color" })
            if (close.HasThemeColorOverride(color)) button.AddThemeColorOverride(color, close.GetThemeColor(color));
        button.AddThemeFontSizeOverride("font_size", close.GetThemeFontSize("font_size"));
        button.AccessibilityName = button.TooltipText;
        UiIcons.ForButton(button, "minimize");
        var bar = (Control)close.GetParent();
        bar.AddChild(button);
        bar.MoveChild(button, close.GetIndex());
        if (bar is not Container)
        {
            float width = Mathf.Max(26 * _scale, close.Size.X);
            button.AnchorLeft = button.AnchorRight = close.AnchorLeft;
            button.AnchorTop = close.AnchorTop;
            button.AnchorBottom = close.AnchorBottom;
            button.OffsetRight = close.OffsetLeft - 4 * _scale;
            button.OffsetLeft = button.OffsetRight - width;
            button.OffsetTop = close.OffsetTop;
            button.OffsetBottom = close.OffsetBottom;
        }
        // Flat title buttons still use the normal style margins to position their icon.
        foreach (var action in new[] { button, close })
        {
            action.IconAlignment = HorizontalAlignment.Center;
            foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
            {
                var box = (StyleBox)action.GetThemeStylebox(state).Duplicate();
                box.ContentMarginLeft = box.ContentMarginRight = box.ContentMarginTop = box.ContentMarginBottom = 0;
                action.AddThemeStyleboxOverride(state, box);
            }
        }
        _minimizeAction = button;
        _closeAction = close;
        button.Pressed += () => Minimize(title, close, backdrop);
        return button;
    }

    public Button AddTitleButtons(string title, System.Action close, CanvasItem backdrop = null)
    {
        var button = new Button { Name = "WindowClose", Text = "×", Flat = true,
            MouseDefaultCursorShape = CursorShape.PointingHand,
            TooltipText = Loc.CurrentLang == 0 ? "关闭" : Loc.Inline("Close") };
        button.AccessibilityName = button.TooltipText;
        global::Theme.ApplyButtonTextColor(button, UiTheme.Color("on_accent"));
        UiIcons.ForButton(button, "close");
        button.Pressed += close;
        AddChild(button);
        button.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight);
        button.OffsetLeft = -38 * _scale;
        button.OffsetRight = -8 * _scale;
        button.OffsetTop = 6 * _scale;
        button.OffsetBottom = 34 * _scale;
        AddMinimizeButton(title, button, backdrop);
        return button;
    }

    internal void SetWorkspaceTitle(string title)
    {
        GetNode<Label>("WindowTitle").Text = title;
        SetMeta("desk_page_title", title);
        if (IsInstanceValid(_compactCard)) _compactCard.GetNode<Label>("WindowTitle").Text = title;
        PresentationChanged?.Invoke();
    }

    private void Minimize(string title, Button close, CanvasItem backdrop)
    {
        if (!IsVisibleInTree() || IsMinimized || IsQueuedForDeletion()) return;
        if (UseTaskbar)
        {
            _taskbarMinimized = true;
            _restoreBackdrop = IsInstanceValid(backdrop) && backdrop.Visible ? backdrop : null;
            _restoreBackdrop?.Hide();
            Hide();
            PresentationChanged?.Invoke();
            return;
        }
        var card = new DragPanel { Name = "MinimizedWindow", _compact = true, DragZoneHeight = 40 };
        _compactCard = card;
        card.SetScale(_scale);
        card.AddThemeStyleboxOverride("panel", ThemePanel());
        card.Size = new Vector2(290, 40) * _scale;

        var label = new Label { Name = "WindowTitle", Text = GetMeta("desk_page_title", title).AsString(), MouseFilter = MouseFilterEnum.Ignore,
            VerticalAlignment = VerticalAlignment.Center, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        label.AddThemeColorOverride("font_color", UiTheme.Color("paper"));
        label.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(15 * _scale));
        card.AddChild(label);
        label.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        label.OffsetLeft = 12 * _scale;
        label.OffsetRight = -80 * _scale;

        bool hadBackdrop = IsInstanceValid(backdrop) && backdrop.Visible;
        var restore = card.CompactButton("▣", Loc.CurrentLang == 0 ? "恢复窗口" : Loc.Inline("Restore window"), 70,
            () => RestoreWindow());
        restore.Name = "WindowRestore";
        void Dismiss()
        {
            if (close.Disabled) return;
            close.EmitSignal(BaseButton.SignalName.Pressed);
            // Close actions can hide a reusable window instead of freeing it.
            if (!IsQueuedForDeletion()) RemoveCompactCard();
        }
        var cardClose = card.CompactButton("×", Loc.CurrentLang == 0 ? "关闭" : Loc.Inline("Close"), 36, Dismiss);
        cardClose.Name = "WindowClose";
        UiEscape.Bind(card, Dismiss);
        if (HasMeta("menu_dismissible")) card.SetMeta("menu_dismissible", true);
        _restoreBackdrop = hadBackdrop ? backdrop : null;
        var position = Position;
        _dragging = _resizing = false;
        _resizeEdge = 0;
        Hide();
        if (hadBackdrop) backdrop.Hide();
        GetParent().AddChild(card);
        card.PlaceWithinViewport(position);
        PresentationChanged?.Invoke();
    }

    private CanvasItem _restoreBackdrop;

    public void ShowOrRestore()
    {
        if (IsMinimized) RestoreWindow();
        else Show();
    }

    public void RestoreWindow()
    {
        if (!IsMinimized) return;
        var position = _taskbarMinimized ? Position : _compactCard.Position;
        _taskbarMinimized = false;
        if (IsInstanceValid(_restoreBackdrop)) _restoreBackdrop.Show();
        RemoveCompactCard();
        PlaceWithinViewport(position);
        Show();
        BringToFront();
        PresentationChanged?.Invoke();
    }

    private void RemoveCompactCard()
    {
        if (IsInstanceValid(_compactCard)) { _compactCard.Hide(); _compactCard.QueueFree(); }
        _compactCard = null;
        _restoreBackdrop = null;
    }

    private void PlaceWithinViewport(Vector2 position)
    {
        Rect2 bounds = ParentViewportBounds();
        Position = position.Clamp(bounds.Position, (bounds.End - Size).Max(bounds.Position));
    }

    private static StyleBoxFlat ThemePanel() => new()
    {
        BgColor = UiTheme.Color("ink"), BorderColor = UiTheme.Color("rule"),
        BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
        CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8,
        ShadowColor = new Color(0, 0, 0, .24f), ShadowSize = 4
    };

    private Button CompactButton(string icon, string tooltip, float right, System.Action action)
    {
        var button = new Button { Text = icon, Flat = true, TooltipText = tooltip,
            MouseDefaultCursorShape = CursorShape.PointingHand };
        button.AddThemeColorOverride("font_color", UiTheme.Color("paper"));
        button.AddThemeColorOverride("font_hover_color", Colors.White);
        button.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(17 * _scale));
        AddChild(button);
        button.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight);
        button.OffsetLeft = -right * _scale;
        button.OffsetRight = (28 - right) * _scale;
        button.OffsetTop = 5 * _scale;
        button.OffsetBottom = 35 * _scale;
        button.Pressed += action;
        return button;
    }

    public override void _Ready()
    {
        _ready = true;
        MouseFilter = MouseFilterEnum.Stop;
        GuiInput += OnPanelInput;
        Callable.From(RestoreLayout).CallDeferred();
        GetViewport().SizeChanged += FitAfterViewportResize;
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
            _gesturePointer = ViewportToParent() * motion.Position;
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
        if (!_compact && @event is InputEventMouseButton { Pressed: true } title && title.Position.Y <= DragZoneHeight * _scale)
        {
            if (title.ButtonIndex == MouseButton.Right) { TitleMenu(title.Position); AcceptEvent(); return; }
            if (title.ButtonIndex == MouseButton.Left && title.DoubleClick) { ToggleMaximized(); AcceptEvent(); return; }
        }
        if (_maximized) return;
        if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            if (mb.Pressed)
            {
                var localPos = mb.Position;
                _gesturePointer = GetTransform() * localPos;

                // 边缘缩放优先
                _resizeEdge = GetResizeEdge(localPos);
                if (_resizeEdge != 0)
                {
                    _dockX = _dockY = 0;
                    _resizing = true;
                    _dragging = false;
                    _resizeStartSize = Size;
                    _resizeStartPos = Position;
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
                    _dragOffset = _gesturePointer - Position;
                    BringToFront();
                    AcceptEvent();
                }
            }
            else
            {
                if ((_dragging || _resizing) && !WindowLayoutStability.Ready(this)) {
                    _dragging = _resizing = false;
                    return;
                }
                if (_dragging && UseTaskbar) {
                    // The release may precede the next process frame after the final mouse motion.
                    PlaceWithinViewport(GetTransform() * mb.Position - _dragOffset);
                    var bounds = ParentViewportBounds();
                    float snap = 14 * _scale;
                    _dockX = Position.X - bounds.Position.X < snap ? -1 : bounds.End.X - Position.X - Size.X < snap ? 1 : 0;
                    _dockY = Position.Y - bounds.Position.Y < snap ? -1 : bounds.End.Y - Position.Y - Size.Y < snap ? 1 : 0;
                    FitToAvailableBounds();
                }
                if (_dragging || _resizing) RememberLayout();
                _dragging = false;
                _resizing = false;
                _resizeEdge = 0;
            }
        }
    }

    private int GetResizeEdge(Vector2 localPos)
    {
        if (_compact || !Resizable) return 0;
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
        const string method = "dragpanel_process";
        if (ModMethodOverride.HasHooks(method))
            ModMethodOverride.CallVoid(method, ModMethodOverride.Args(("delta", delta)), ProcessWindow);
        else
            ProcessWindow();
    }

    private void ProcessWindow()
    {
        if (!_ready) return;
        if ((_dragging || _resizing) && !WindowLayoutStability.Ready(this))
        {
            _dragging = _resizing = false;
            return;
        }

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
            PlaceWithinViewport(mousePos - _dragOffset);
        }

        if (_resizing)
        {
            var mouseDelta = mousePos - _resizeStartMouse;
            var newSize = _resizeStartSize;
            var newPos = _resizeStartPos;
            var bounds = ParentViewportBounds();
            var minSize = MinimumWindowSize.Min(bounds.Size);
            var farEdge = _resizeStartPos + _resizeStartSize;

            if ((_resizeEdge & 2) != 0)
                newSize.X = Mathf.Clamp(_resizeStartSize.X + mouseDelta.X, minSize.X, Mathf.Max(minSize.X, bounds.End.X - newPos.X));
            if ((_resizeEdge & 8) != 0)
                newSize.Y = Mathf.Clamp(_resizeStartSize.Y + mouseDelta.Y, minSize.Y, Mathf.Max(minSize.Y, bounds.End.Y - newPos.Y));
            if ((_resizeEdge & 1) != 0)
            {
                float dx = Mathf.Clamp(mouseDelta.X, bounds.Position.X - _resizeStartPos.X, Mathf.Max(bounds.Position.X - _resizeStartPos.X, farEdge.X - minSize.X - _resizeStartPos.X));
                newSize.X = _resizeStartSize.X - dx;
                newPos.X = _resizeStartPos.X + dx;
            }
            if ((_resizeEdge & 4) != 0)
            {
                float dy = Mathf.Clamp(mouseDelta.Y, bounds.Position.Y - _resizeStartPos.Y, Mathf.Max(bounds.Position.Y - _resizeStartPos.Y, farEdge.Y - minSize.Y - _resizeStartPos.Y));
                newSize.Y = _resizeStartSize.Y - dy;
                newPos.Y = _resizeStartPos.Y + dy;
            }

            Size = newSize;
            Position = newPos;
        }
    }

    // Position and Size belong to the parent, even for a scaled desk or a CanvasLayer.
    private Transform2D ViewportToParent() => GetTransform() * GetGlobalTransformWithCanvas().AffineInverse();
    private Rect2 ParentViewportBounds()
    {
        var bounds = GetViewport().GetVisibleRect();
        if (IsInstanceValid(WorkspaceTaskbar) && WorkspaceTaskbar.IsVisibleInTree())
        {
            float barTop = WorkspaceTaskbar.GetGlobalTransformWithCanvas().Origin.Y;
            bounds.Size = new(bounds.Size.X, Mathf.Clamp(barTop - bounds.Position.Y, 0, bounds.Size.Y));
        }
        return ViewportToParent() * bounds;
    }

    internal void FitInitialContentHeight(float preferredHeight)
    {
        if (_compact || _maximized || IsMinimized || _dragging || _resizing) return;
        var bounds = ParentViewportBounds();
        if (!bounds.HasArea()) return;
        float limit = bounds.Size.Y * .86f;
        float height = Mathf.Min(limit, Mathf.Max(MinimumWindowSize.Y, Mathf.Ceil(preferredHeight)));
        Size = new(Size.X, height);
        Position = new(Position.X, bounds.Position.Y + (bounds.Size.Y - Size.Y) * .5f);
        FitToAvailableBounds();
    }

    internal void FitToAvailableBounds()
    {
        var bounds = ParentViewportBounds();
        if (!bounds.HasArea()) return;
        if (_maximized) { Position = bounds.Position; Size = bounds.Size; return; }
        if (!_compact && Resizable && ClipContents) Size = Size.Min(bounds.Size);
        var position = Position;
        if (_dockX != 0) position.X = _dockX < 0 ? bounds.Position.X : bounds.End.X - Size.X;
        if (_dockY != 0) position.Y = _dockY < 0 ? bounds.Position.Y : bounds.End.Y - Size.Y;
        PlaceWithinViewport(position);
    }

    private bool _workspaceFitQueued;

    internal void QueueWorkspaceFit()
    {
        if (_workspaceFitQueued || !WindowLayoutStability.Ready(this, QueueWorkspaceFit)) return;
        _workspaceFitQueued = true;
        // A size/DPI notification can precede the taskbar's bottom-anchor layout.
        Callable.From(() =>
        {
            _workspaceFitQueued = false;
            if (!IsInstanceValid(this) || !IsInsideTree() || IsQueuedForDeletion() ||
                !WindowLayoutStability.Ready(this, QueueWorkspaceFit)) return;
            _dragging = _resizing = false;
            FitToAvailableBounds();
        }).CallDeferred();
    }

    private void FitAfterViewportResize()
    {
        if (UseTaskbar) { QueueWorkspaceFit(); return; }
        if (!WindowLayoutStability.Ready(this, FitAfterViewportResize)) return;
        _dragging = _resizing = false;
        FitToAvailableBounds();
    }

    public override void _ExitTree()
    {
        if (_ready)
        {
            GuiInput -= OnPanelInput;
            GetViewport().SizeChanged -= FitAfterViewportResize;
            RemoveCompactCard();
        }
    }
}
