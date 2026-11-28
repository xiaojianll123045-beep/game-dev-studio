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
        string language = Loc.CurrentLang == 0 ? "schinese" : "english";
        var logo = new TextureRect {
            Texture = GD.Load<Texture2D>($"res://assets/boot/library_logo_{language}.png"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore, Modulate = new Color(1, 1, 1, 0)
        };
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
