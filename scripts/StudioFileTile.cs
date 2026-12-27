using Godot;
using System;

internal readonly record struct StudioFileDrag(string[] Ids, bool ShortcutsOnly = false)
{
    private const string ShortcutKey = "studio_shortcut";

    internal static Variant Shortcut(string id) => new Godot.Collections.Dictionary { [ShortcutKey] = id };

    internal static bool TryRead(Variant data, out StudioFileDrag drag)
    {
        if (data.VariantType == Variant.Type.PackedStringArray)
        {
            drag = new(data.AsStringArray());
            return drag.Ids.Length > 0;
        }
        if (data.VariantType == Variant.Type.Dictionary && data.AsGodotDictionary().TryGetValue(ShortcutKey, out var id) && id.VariantType == Variant.Type.String)
        {
            drag = new(new[] { id.AsString() }, true);
            return true;
        }
        drag = default;
        return false;
    }
}

internal partial class StudioFileTile : Button
{
    internal string FileId;
    internal Action OpenItem;
    internal bool OpenOnSingleClick;
    internal Action<Vector2> Context;
    internal Action<bool, bool, bool> SelectItem;
    internal Func<string, string[]> DragSelection;
    internal StyleBox IdleStyle, HoverStyle, SelectedStyle;
    internal bool Picked;
    internal Func<Texture2D, int, Control> DragPreview;
    private bool _pickedOnPress, _toggleOnRelease;
    internal Func<StudioFileDrag, bool> CanDrop;
    internal Action<StudioFileDrag> Drop;
    private ulong _touchStart;
    private Vector2 _touchPoint;
    private bool _held;
    private bool _openOnMouseRelease;
    private int _tapToOpen = -1;
    public override void _Process(double delta)
    {
        if (_touchStart == 0 || Time.GetTicksMsec() - _touchStart < 550)
            return;
        _touchStart = 0;
        _held = true;
        SelectItem?.Invoke(false, false, true);
        Context?.Invoke(GetGlobalTransformWithCanvas() * _touchPoint);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventScreenTouch t)
        {
            bool openTap = OpenOnSingleClick && !t.Pressed && !t.Canceled &&
                _tapToOpen == t.Index && _touchStart != 0 &&
                t.Position.DistanceTo(_touchPoint) <= 10 && new Rect2(Vector2.Zero, Size).HasPoint(t.Position);
            _touchStart = t.Pressed ? Time.GetTicksMsec() : 0;
            _touchPoint = t.Position;
            if (OpenOnSingleClick)
                _tapToOpen = t.Pressed && !t.DoubleTap ? t.Index : -1;
            if (t.Pressed)
            {
                _held = false;
                if (!Input.EmulateMouseFromTouch)
                {
                    SelectItem?.Invoke(false, false, false);
                    GrabFocus();
                }
                if (!OpenOnSingleClick && t.DoubleTap)
                {
                    _touchStart = 0;
                    AcceptEvent();
                    OpenItem?.Invoke();
                }
            }
            if (openTap)
            {
                AcceptEvent();
                OpenItem?.Invoke();
            }
            return;
        }

        if (e is InputEventScreenDrag drag && drag.Position.DistanceTo(_touchPoint) > 10)
            _touchStart = 0;
        if (e is InputEventMouseButton { Pressed: true } m)
        {
            if (m.ButtonIndex is not (MouseButton.Left or MouseButton.Right)) return;
            if (m.Device != InputEvent.DeviceIdEmulation) _held = false;
            _pickedOnPress = m.ButtonIndex == MouseButton.Left && !m.CtrlPressed && !m.ShiftPressed;
            _toggleOnRelease = m.ButtonIndex == MouseButton.Left && m.CtrlPressed && !m.ShiftPressed && Picked;
            if (!_toggleOnRelease) SelectItem?.Invoke(m.CtrlPressed, m.ShiftPressed, !m.CtrlPressed && !m.ShiftPressed);
            GrabFocus();
            if (m.ButtonIndex == MouseButton.Right)
            {
                Context?.Invoke(GetGlobalTransformWithCanvas() * m.Position);
                AcceptEvent();
            }

            if (m.Device != InputEvent.DeviceIdEmulation && m.ButtonIndex == MouseButton.Left)
            {
                if (OpenOnSingleClick)
                    _openOnMouseRelease = _pickedOnPress && !m.DoubleClick;
                else if (m.DoubleClick)
                {
                    OpenItem?.Invoke();
                    AcceptEvent();
                }
            }
        }

        if (e is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left } released)
        {
            if (_pickedOnPress || _toggleOnRelease)
            {
                SelectItem?.Invoke(_toggleOnRelease, false, false);
                _pickedOnPress = _toggleOnRelease = false;
            }
            if (OpenOnSingleClick && released.Device != InputEvent.DeviceIdEmulation)
            {
                bool openClick = _openOnMouseRelease && !released.Canceled &&
                    new Rect2(Vector2.Zero, Size).HasPoint(released.Position);
                _openOnMouseRelease = false;
                if (openClick)
                {
                    AcceptEvent();
                    OpenItem?.Invoke();
                }
            }
        }
        if (UiContextMenu.IsShortcut(e))
        {
            SelectItem?.Invoke(false, false, true);
            Context?.Invoke(GetGlobalTransformWithCanvas() * (Size / 2));
            AcceptEvent();
            return;
        }
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter })
        {
            OpenItem?.Invoke();
            AcceptEvent();
        }
    }

    public override Variant _GetDragData(Vector2 pos)
    {
        _touchStart = 0;
        if (_held)
            return default;
        _pickedOnPress = _toggleOnRelease = _openOnMouseRelease = false;
        var ids = DragSelection(FileId);
        if (ids.Length == 0) return default;
        SetDragPreview(DragPreview(Icon, ids.Length));
        return ids;
    }

    public override bool _CanDropData(Vector2 p, Variant data) => StudioFileDrag.TryRead(data, out var drag) && CanDrop?.Invoke(drag) == true;
    public override void _DropData(Vector2 p, Variant data)
    {
        if (StudioFileDrag.TryRead(data, out var drag)) Drop?.Invoke(drag);
    }
}

internal partial class StudioFileGrid : Control
{
    internal Action<Vector2, StudioFileDrag> Dropped;
    internal Func<StudioFileDrag, bool> AcceptDrop;
    internal Action<Vector2> Held;
    private ulong _touchStart;
    private int _finger = -1;
    private Vector2 _origin;

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventScreenTouch touch)
        {
            if (touch.Pressed && _finger == -1)
            {
                _finger = touch.Index;
                _origin = touch.Position;
                _touchStart = Time.GetTicksMsec();
            }
            else if (!touch.Pressed || touch.Index != _finger)
                _finger = -1;
        }
        if (e is InputEventScreenDrag drag && drag.Index == _finger && drag.Position.DistanceTo(_origin) > 10)
            _finger = -1;
    }

    public override void _Process(double delta)
    {
        if (_finger < 0 || Time.GetTicksMsec() - _touchStart < 550) return;
        _finger = -1;
        if (IsVisibleInTree()) Held?.Invoke(GetGlobalTransformWithCanvas() * _origin);
    }

    public override bool _CanDropData(Vector2 p, Variant data) => StudioFileDrag.TryRead(data, out var drag) && AcceptDrop?.Invoke(drag) == true;
    public override void _DropData(Vector2 p, Variant data)
    {
        if (StudioFileDrag.TryRead(data, out var drag)) Dropped?.Invoke(p, drag);
    }
}

internal partial class StudioFileTree : Tree
{
    internal Action<StudioFileDrag, string> Dropped;
    internal Func<Texture2D, int, Control> DragPreview;
    internal Func<string, string[]> DragSelection;
    internal Func<StudioFileDrag, string, bool> AcceptDrop;
    internal Action<Vector2> Context;
    private ulong _touchStart;
    private Vector2 _touchPoint;
    private string _pressedId;
    private string[] _pressedGroup;

    public override void _Input(InputEvent e)
    {
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left } button) return;
        _pressedId = null;
        _pressedGroup = null;
        if (!button.Pressed || !IsVisibleInTree() || GetViewport().GuiGetHoveredControl() != this) return;
        // Tree toggles the clicked row before asking for drag data on a Ctrl-drag.
        _pressedId = GetItemAtPosition(MakeCanvasPositionLocal(button.Position))?.GetMetadata(0).AsString();
        if (_pressedId != null) _pressedGroup = DragSelection?.Invoke(_pressedId);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (UiContextMenu.IsShortcut(e) && GetSelected() is { } selected)
        {
            Context?.Invoke(GetItemAreaRect(selected, 0).GetCenter());
            AcceptEvent();
            return;
        }
        if (e is InputEventScreenTouch t)
        {
            _touchStart = t.Pressed ? Time.GetTicksMsec() : 0;
            _touchPoint = t.Position;
            if (t.Pressed && (t.DoubleTap || !Input.EmulateMouseFromTouch) && GetItemAtPosition(t.Position) is { } item)
            {
                GrabFocus();
                if (GetSelected() != item || !item.IsSelected(0))
                {
                    DeselectAll();
                    SetSelected(item, 0);
                }
                if (t.DoubleTap)
                {
                    _touchStart = 0;
                    AcceptEvent();
                    EmitSignal(SignalName.ItemActivated);
                }
            }
            return;
        }

        if (e is InputEventScreenDrag drag && drag.Position.DistanceTo(_touchPoint) > 10)
            _touchStart = 0;
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } m)
        {
            Context?.Invoke(m.Position);
            AcceptEvent();
        }
    }

    public override void _Process(double delta)
    {
        if (_touchStart != 0 && Time.GetTicksMsec() - _touchStart >= 550)
        {
            _touchStart = 0;
            Context?.Invoke(_touchPoint);
        }
    }

    public override Variant _GetDragData(Vector2 p)
    {
        _touchStart = 0;
        if (DragSelection == null || DragPreview == null || GetItemAtPosition(p) is not { } item)
            return default;
        string id = item.GetMetadata(0).AsString();
        var ids = id == _pressedId && _pressedGroup is { Length: > 1 } ? _pressedGroup : DragSelection(id);
        if (ids.Length == 0) return default;
        SetDragPreview(DragPreview(item.GetIcon(0), ids.Length));
        return ids;
    }

    public override bool _CanDropData(Vector2 p, Variant data) => StudioFileDrag.TryRead(data, out var drag) && AcceptDrop?.Invoke(drag, GetItemAtPosition(p)?.GetMetadata(0).AsString()) == true;
    public override void _DropData(Vector2 p, Variant data)
    {
        if (StudioFileDrag.TryRead(data, out var drag)) Dropped?.Invoke(drag, GetItemAtPosition(p)?.GetMetadata(0).AsString());
    }
}
