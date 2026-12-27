using Godot;

internal static class StudioBootIntro
{
    private static Color Backdrop => StudioMenuHome.Canvas;
    private static bool _played;

    internal static void PlayOnce(Node host)
    {
        if (_played || DisplayServer.GetName() == "headless") return;
        _played = true;
        var layer = new CanvasLayer { Name = "StudioBootIntro", Layer = 180 };
        host.AddChild(layer);
        var screen = new ColorRect { Color = Backdrop, MouseFilter = Control.MouseFilterEnum.Ignore };
        layer.AddChild(screen);
        screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        Control logo;
        if (Loc.CurrentLangCode is not ("zh" or "en"))
        {
            var title = new Label {
                Text = Loc.Tr("menu.title"), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            title.AddThemeFontSizeOverride("font_size", 42);
            title.AddThemeColorOverride("font_color", StudioMenuHome.Deep);
            title.AddThemeColorOverride("font_outline_color", Backdrop);
            logo = title;
        }
        else logo = new TextureRect {
            Texture = GD.Load<Texture2D>($"res://assets/boot/library_logo_{(Loc.CurrentLang == 0 ? "schinese" : "english")}.png"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        logo.MouseFilter = Control.MouseFilterEnum.Ignore;
        logo.Modulate = new Color(1, 1, 1, 0);
        screen.AddChild(logo);
        logo.AnchorLeft = .27f;
        logo.AnchorRight = .73f;
        logo.AnchorTop = .38f;
        logo.AnchorBottom = .62f;

        var tween = layer.CreateTween();
        tween.TweenProperty(logo, "modulate:a", 1f, .28).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
        tween.TweenInterval(.36);
        tween.TweenProperty(screen, "modulate:a", 0f, .32).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        tween.TweenCallback(Callable.From(layer.QueueFree));
    }
}

internal enum BootPaintOutcome { Painted, Headless, FrameBudgetExhausted, ContextLost }

// Shared bounded paint acknowledgement for the menu boot layer and the main-scene init gate.
// It waits for an actual post-draw notification only while the engine keeps pumping process frames;
// if rendering is paused (for example minimized/occluded) the frame budget expires and callers continue.
internal static class StudioBootPaint
{
    internal const int DefaultFrameBudget = 3;

    internal static async System.Threading.Tasks.Task<BootPaintOutcome> WaitAsync(SceneTree tree, Node owner, int maxFrames = DefaultFrameBudget)
    {
        if (tree == null || owner == null || !GodotObject.IsInstanceValid(tree) || !GodotObject.IsInstanceValid(owner) || !owner.IsInsideTree())
            return BootPaintOutcome.ContextLost;
        if (DisplayServer.GetName() == "headless")
        {
            // Headless has no post-draw event, but still yields one real engine frame so menu preparation
            // and main-scene initialization cannot collapse into the same frame during automated runs.
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            return GodotObject.IsInstanceValid(tree) && GodotObject.IsInstanceValid(owner) && owner.IsInsideTree()
                ? BootPaintOutcome.Headless : BootPaintOutcome.ContextLost;
        }
        bool painted = false;
        void OnPaint() => painted = true;
        RenderingServer.FramePostDraw += OnPaint;
        try
        {
            int frames = System.Math.Max(1, maxFrames);
            for (int i = 0; i < frames && !painted; i++)
            {
                if (!GodotObject.IsInstanceValid(tree) || !GodotObject.IsInstanceValid(owner) || !owner.IsInsideTree())
                    return BootPaintOutcome.ContextLost;
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                if (!painted && (!GodotObject.IsInstanceValid(owner) || !owner.IsInsideTree()))
                    return BootPaintOutcome.ContextLost;
            }
            if (painted) return BootPaintOutcome.Painted;
            GD.Print($"[Boot] FramePostDraw not observed within {frames} process frames; continuing without paint acknowledgement.");
            return BootPaintOutcome.FrameBudgetExhausted;
        }
        finally
        {
            RenderingServer.FramePostDraw -= OnPaint;
        }
    }
}

// This layer belongs to the root window so the first boot frame survives the scene switch.
internal partial class StudioCareerBoot : ColorRect
{
    private CanvasLayer _layer;
    private readonly ColorRect[] _lights = new ColorRect[5];
    private double _elapsed;
    private bool _readyToReveal;
    private double _holdUntil;
    private Label _systemName;
    private TextureRect _systemMark;
    private const string LayerName = "StudioCareerStartup";

    internal static bool Active(SceneTree tree) => tree.Root.GetNodeOrNull<CanvasLayer>(LayerName) != null;

    private static void Dismiss(CanvasLayer layer)
    {
        if (layer == null || !IsInstanceValid(layer) || layer.IsQueuedForDeletion()) return;
        layer.Visible = false;
        layer.ProcessMode = ProcessModeEnum.Disabled;
        layer.QueueFree();
    }

    internal static async void Start(Node menu, System.Func<bool> enter)
    {
        CanvasLayer layer = null;
        try
        {
            if (menu == null || !IsInstanceValid(menu)) return;
            var tree = menu.GetTree();
            if (tree == null || Active(tree)) return;
            layer = new CanvasLayer { Name = LayerName, Layer = 190, ProcessMode = ProcessModeEnum.Always };
            var screen = new StudioCareerBoot { Name = "BootScreen", Color = StudioMenuHome.Canvas, _layer = layer };
            tree.Root.AddChild(layer);
            layer.AddChild(screen);
            screen.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            menu.GetViewport().GuiReleaseFocus();
            var outcome = await StudioBootPaint.WaitAsync(tree, menu);
            if (outcome == BootPaintOutcome.ContextLost || !IsInstanceValid(tree) || !IsInstanceValid(menu) || !menu.IsInsideTree() || tree.CurrentScene != menu)
            {
                Dismiss(layer);
                return;
            }
            Callable.From(() =>
            {
                bool entered = false;
                try
                {
                    if (IsInstanceValid(menu) && menu.IsInsideTree() && tree.CurrentScene == menu) entered = enter();
                }
                catch (System.Exception error)
                {
                    // A failed preparation or scene switch must never leave the input-blocking boot layer behind.
                    GD.PushError($"[Boot] Career start failed: {error}");
                }
                finally
                {
                    if (!entered) Dismiss(layer);
                }
            }).CallDeferred();
        }
        catch (System.Exception error)
        {
            GD.PushError($"[Boot] Career start wait failed: {error}");
            Dismiss(layer);
        }
    }

    internal static void Finish(SceneTree tree, bool failed = false, string desktopBrand = "")
    {
        if (tree == null || !IsInstanceValid(tree)) return;
        if (tree.Root.GetNodeOrNull<CanvasLayer>(LayerName) is not { } layer) return;
        if (failed) Dismiss(layer);
        else
        {
            var screen = layer.GetNode<StudioCareerBoot>("BootScreen");
            if (!string.IsNullOrEmpty(desktopBrand))
            {
                screen._systemName.Text = desktopBrand;
                screen._systemMark.Texture = StudioOsIdentity.Mark(desktopBrand);
                screen._holdUntil = screen._elapsed;
            }
            screen._readyToReveal = true;
        }
    }

    public override void _Ready()
    {
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var stack = WorkspaceUi.Stack(12);
        center.AddChild(stack);
        stack.CustomMinimumSize = new(300, 0);
        var icon = new TextureRect {
            CustomMinimumSize = new(72, 72), StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = new AtlasTexture { Atlas = GD.Load<Texture2D>("res://assets/icons/studio-desktop.svg"), Region = new Rect2(0, 48, 48, 48) }
        };
        _systemMark = icon;
        stack.AddChild(icon);
        foreach (var (text, size, color) in new[] { ("StudioOS", 32, StudioMenuHome.Deep), (Loc.Tr("ui.loading_game"), 15, StudioMenuHome.Forest) })
        {
            var label = WorkspaceUi.Text(text, size, color);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            if (text == "StudioOS")
            {
                _systemName = label;
                label.Name = "BootSystemName";
                label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            }
            stack.AddChild(label);
        }
        var lights = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, LayoutDirection = LayoutDirectionEnum.Ltr };
        stack.AddChild(lights);
        for (int i = 0; i < _lights.Length; i++)
        {
            _lights[i] = new ColorRect { CustomMinimumSize = new(12, 4), Color = StudioMenuHome.Forest };
            lights.AddChild(_lights[i]);
        }
    }

    public override void _Process(double delta)
    {
        _elapsed += delta;
        for (int i = 0; i < _lights.Length; i++)
        {
            float wave = Mathf.Cos((float)_elapsed * 7 - i * .85f);
            _lights[i].Modulate = new Color(1, 1, 1, .55f + .45f * wave);
        }
        if (!_readyToReveal || _elapsed < _holdUntil) return;
        Modulate = new Color(1, 1, 1, Mathf.Clamp((float)((_holdUntil + .2 - _elapsed) / .2), 0, 1));
        if (_elapsed >= _holdUntil + .2) _layer.QueueFree();
    }

    public override void _Input(InputEvent e) => GetViewport().SetInputAsHandled();
}
