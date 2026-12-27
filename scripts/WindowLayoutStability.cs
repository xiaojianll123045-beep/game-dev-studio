using Godot;
using System;
using System.Collections.Generic;

// One root window per career. Sample on notifications and only subscribe to frames
// while settling. A resize may arrive before Windows reports the focus loss.
internal sealed class WindowLayoutStability
{
    private readonly record struct Geometry(Window.ModeEnum Mode, Vector2I Pixels, Vector2 View,
        int Screen, int Dpi, float Factor, Window.ContentScaleModeEnum Stretch, Vector2I Design);

    private static WindowLayoutStability _active;
    private readonly Window _window;
    private readonly SceneTree _tree;
    private readonly Action _refit;
    private readonly Dictionary<Action, Node> _pending = new();
    private Geometry? _stable, _candidate;
    private bool _waiting, _sampling;

    private WindowLayoutStability(Window window, Action refit)
    {
        _window = window;
        _tree = window.GetTree();
        _refit = refit;
        window.FocusExited += Suspend;
        window.FocusEntered += Resume;
        window.SizeChanged += Observe;
        window.DpiChanged += Observe;
        if (TrySample(out var initial)) _stable = initial;
        else Resume();
    }

    internal static void Attach(Node owner, Action refit)
    {
        var window = owner.GetWindow();
        if (OS.GetName() != "Windows" || DisplayServer.GetName() == "headless")
        {
            window.DpiChanged += refit;
            owner.TreeExiting += () => window.DpiChanged -= refit;
            return;
        }
        var guard = new WindowLayoutStability(window, refit);
        _active = guard;
        owner.TreeExiting += guard.Detach;
        // Some Windows drivers do not emit DpiChanged on monitor changes.
        var timer = new Godot.Timer { WaitTime = .5, ProcessMode = Node.ProcessModeEnum.Always };
        owner.AddChild(timer);
        timer.Timeout += guard.Observe;
        timer.TreeExiting += () => timer.Timeout -= guard.Observe;
        timer.Start();
    }

    private void Detach()
    {
        if (_active == this) _active = null;
        StopSampling();
        _window.FocusExited -= Suspend;
        _window.FocusEntered -= Resume;
        _window.SizeChanged -= Observe;
        _window.DpiChanged -= Observe;
        _pending.Clear();
    }

    private static bool Full(Window.ModeEnum mode) =>
        mode is Window.ModeEnum.Fullscreen or Window.ModeEnum.ExclusiveFullscreen;

    private bool TrySample(out Geometry value)
    {
        value = default;
        var mode = _window.Mode;
        if (mode == Window.ModeEnum.Minimized || !_window.HasFocus()) return false;
        var pixels = _window.Size;
        var view = _window.GetVisibleRect().Size;
        int screen = _window.CurrentScreen;
        if (pixels.X <= 0 || pixels.Y <= 0 || view.X <= 0 || view.Y <= 0 ||
            screen < 0 || screen >= DisplayServer.GetScreenCount()) return false;
        if (Full(mode))
        {
            var display = DisplayServer.ScreenGetSize(screen);
            if (pixels.X < display.X * .75f || pixels.Y < display.Y * .75f) return false;
        }
        int dpi = DisplayServer.ScreenGetDpi(screen);
        if (dpi <= 0) return false;
        value = new(mode, pixels, view, screen, dpi, _window.ContentScaleFactor,
            _window.ContentScaleMode, _window.ContentScaleSize);
        return true;
    }

    private void Suspend()
    {
        _waiting = true;
        _candidate = null;
        StopSampling();
    }

    private void Resume()
    {
        _waiting = true;
        if (_sampling) return;
        _sampling = true;
        _tree.ProcessFrame += SampleFrame;
    }

    private void StopSampling()
    {
        if (_sampling) _tree.ProcessFrame -= SampleFrame;
        _sampling = false;
    }

    private void Observe()
    {
        if (_waiting && !_window.HasFocus()) return;
        if (!TrySample(out var next)) { Suspend(); return; }
        if (!_waiting && _stable is Geometry old)
        {
            if (old == next) return;
            // Keep manual window resizing and explicit UI scaling synchronous.
            if (old.Mode == next.Mode && old.Screen == next.Screen && old.Dpi == next.Dpi &&
                (!Full(next.Mode) || old.Pixels == next.Pixels &&
                 (old.Factor != next.Factor || old.Stretch != next.Stretch || old.Design != next.Design)))
            {
                _stable = next;
                return;
            }
        }
        Resume();
    }

    private void SampleFrame()
    {
        if (!TrySample(out var next)) { Suspend(); return; }
        if (_candidate != next) { _candidate = next; return; }
        StopSampling();
        _waiting = false;
        _candidate = null;
        bool changed = _stable != next;
        _stable = next;
        if (!changed) { _pending.Clear(); return; }
        var work = new List<KeyValuePair<Action, Node>>(_pending);
        _pending.Clear();
        _refit();
        foreach (var pair in work)
            if (GodotObject.IsInstanceValid(pair.Value) && pair.Value.IsInsideTree() && !pair.Value.IsQueuedForDeletion())
                pair.Key();
    }

    internal static bool Ready(Node owner, Action retry = null)
    {
        var guard = _active;
        if (guard == null || owner.GetWindow() != guard._window) return true;
        var window = guard._window;
        // Also cover child Resized callbacks emitted before root SizeChanged.
        if (!guard._waiting && (!window.HasFocus() || guard._stable is not Geometry old ||
            window.Mode != old.Mode || window.Size != old.Pixels || window.GetVisibleRect().Size != old.View))
            guard.Observe();
        if (!guard._waiting) return true;
        if (retry != null) guard._pending[retry] = owner;
        return false;
    }
}
