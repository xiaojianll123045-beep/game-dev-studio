using Godot;
using System;

/// <summary>Recognize a long press on controls with secondary actions. Ordinary GUI controls keep native touch behavior.</summary>
public partial class TouchContextInput : Node
{
    private const double HoldSeconds = 0.5;
    private const float DragThreshold = 10;
    private readonly Godot.Timer _timer = new() { OneShot = true, IgnoreTimeScale = true };
    private Control _target;
    private Action<InputEvent> _handler;
    private Vector2 _start, _last;
    private bool _dragging, _rightDrag, _doubleTap;

    public override void _Ready()
    {
        AddChild(_timer);
        _timer.Timeout += Hold;
        GetWindow().FocusExited += Cancel;
    }

    public override void _ExitTree() => GetWindow().FocusExited -= Cancel;

    // Pass the original surface to GDScript so a swipe stays bound to its starting cell.
    public void BindSurface(Control target, Callable handler, bool rightDrag) =>
        Bind(target, input => handler.Call(target, input), rightDrag);

    internal void Bind(Control target, Action<InputEvent> handler, bool rightDrag = false)
    {
        target.GuiInput += input =>
        {
            // Godot sends a mouse stream with native GUI capture for the primary touch.
            if (input is not InputEventMouse mouse || mouse.Device != InputEvent.DeviceIdEmulation)
            {
                handler(input);
                return;
            }
            if (mouse is InputEventMouseButton { ButtonIndex: MouseButton.Left } click)
            {
                if (click.Canceled) { Cancel(); return; }
                if (click.Pressed)
                {
                    Cancel();
                    _target = target;
                    _handler = handler;
                    _start = _last = click.Position;
                    _rightDrag = rightDrag;
                    _doubleTap = click.DoubleClick;
                    _timer.Start(HoldSeconds);
                }
                else if (_target == target)
                {
                    if (_dragging) Button(MouseButton.Right, false, click.Position);
                    else if (click.Position.DistanceTo(_start) < DragThreshold)
                    {
                        Button(MouseButton.Left, true, click.Position);
                        Button(MouseButton.Left, false, click.Position);
                    }
                    Clear();
                }
            }
            else if (mouse is InputEventMouseMotion motion && _target == target)
            {
                if (!_dragging && motion.Position.DistanceTo(_start) < DragThreshold) return;
                _timer.Stop();
                if (!_rightDrag) { Clear(); return; }
                if (!_dragging) Button(MouseButton.Right, true, _start);
                _dragging = true;
                using var drag = new InputEventMouseMotion { Device = (int)InputEvent.DeviceIdEmulation,
                    Position = motion.Position, GlobalPosition = motion.GlobalPosition,
                    Relative = motion.Position - _last, ButtonMask = MouseButtonMask.Right };
                _last = motion.Position;
                handler(drag);
            }
        };
    }

    private bool Active => IsInstanceValid(_target) && _target.IsVisibleInTree() && !_target.IsQueuedForDeletion();

    private void Button(MouseButton button, bool pressed, Vector2 position)
    {
        if (!Active) return;
        using var click = new InputEventMouseButton { Device = (int)InputEvent.DeviceIdEmulation, Position = position,
            GlobalPosition = _target.GetGlobalTransformWithCanvas() * position, ButtonIndex = button, Pressed = pressed,
            DoubleClick = button == MouseButton.Left && pressed && _doubleTap,
            ButtonMask = !pressed ? 0 : button == MouseButton.Right ? MouseButtonMask.Right : MouseButtonMask.Left };
        _handler(click);
    }

    private void Hold()
    {
        Button(MouseButton.Right, true, _start);
        Button(MouseButton.Right, false, _start);
        Clear();
    }

    private void Cancel()
    {
        if (_dragging) Button(MouseButton.Right, false, _last);
        Clear();
    }

    private void Clear()
    {
        _timer.Stop();
        _target = null;
        _handler = default;
        _dragging = false;
    }
}
