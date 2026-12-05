using Godot;

internal static class StudioBootIntro
{
    private const string Background = "res://assets/boot/library_hero.png";
    private static readonly Color Backdrop = new("152b35");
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

        var art = new TextureRect {
            Texture = GD.Load<Texture2D>(Background), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore
        };
        screen.AddChild(art);
        art.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        Control logo;
        if (Loc.CurrentLangCode is not ("zh" or "en"))
        {
            var title = new Label {
                Text = Loc.Tr("menu.title"), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            title.AddThemeFontSizeOverride("font_size", 42);
            title.AddThemeConstantOverride("outline_size", 6);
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
        logo.AnchorTop = .135f;
        logo.AnchorBottom = .34f;

        var tween = layer.CreateTween();
        tween.TweenProperty(logo, "modulate:a", 1f, .28).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
        tween.TweenInterval(.36);
        tween.TweenProperty(screen, "modulate:a", 0f, .32).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        tween.TweenCallback(Callable.From(layer.QueueFree));
    }
}

// This layer belongs to the root window so the first boot frame survives the scene switch.
internal partial class StudioCareerBoot : ColorRect
{
    private CanvasLayer _layer;
    private readonly ColorRect[] _lights = new ColorRect[5];
    private double _elapsed;
    private bool _readyToReveal;
    private const string LayerName = "StudioCareerStartup";

    internal static bool Active(SceneTree tree) => tree.Root.GetNodeOrNull<CanvasLayer>(LayerName) != null;

    internal static async void Start(Node menu, System.Func<bool> enter)
    {
        var tree = menu.GetTree();
        if (Active(tree)) return;
        var layer = new CanvasLayer { Name = LayerName, Layer = 190, ProcessMode = ProcessModeEnum.Always };
        var screen = new StudioCareerBoot { Name = "BootScreen", Color = new Color("172e38"), _layer = layer };
        tree.Root.AddChild(layer);
        layer.AddChild(screen);
        screen.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        menu.GetViewport().GuiReleaseFocus();
        if (DisplayServer.GetName() != "headless")
            await screen.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Callable.From(() =>
        {
            if (!IsInstanceValid(menu) || !menu.IsInsideTree() || tree.CurrentScene != menu || !enter()) layer.QueueFree();
        }).CallDeferred();
    }

    internal static void Finish(SceneTree tree, bool failed = false)
    {
        if (tree.Root.GetNodeOrNull<CanvasLayer>(LayerName) is not { } layer) return;
        if (failed) layer.QueueFree();
        else layer.GetNode<StudioCareerBoot>("BootScreen")._readyToReveal = true;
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
        stack.AddChild(icon);
        foreach (var (text, size, color) in new[] { ("StudioOS", 32, Colors.White), (Loc.Tr("ui.loading_game"), 15, new Color("b9d6cc")) })
        {
            var label = WorkspaceUi.Text(text, size, color);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            if (text == "StudioOS") label.AutowrapMode = TextServer.AutowrapMode.Off;
            stack.AddChild(label);
        }
        var lights = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, LayoutDirection = LayoutDirectionEnum.Ltr };
        stack.AddChild(lights);
        for (int i = 0; i < _lights.Length; i++)
        {
            _lights[i] = new ColorRect { CustomMinimumSize = new(12, 4), Color = new Color("8ed9c0") };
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
        if (!_readyToReveal || _elapsed < 1.3) return;
        Modulate = new Color(1, 1, 1, Mathf.Clamp((float)((1.5 - _elapsed) / .2), 0, 1));
        if (_elapsed >= 1.5) _layer.QueueFree();
    }

    public override void _Input(InputEvent e) => GetViewport().SetInputAsHandled();
}
