using System;
using Godot;

internal static class FirstLaunchNotice
{
    internal static void Show(Node menu, Action resume)
    {
        var window = menu.GetWindow();
        window.ContentScaleFactor = GlobalSettings.SelectedUiScalePercent() / 100f;
        UiTheme.Attach(window);
        var layer = new CanvasLayer { Name = "FirstLaunchNotice", Layer = 200 };
        menu.AddChild(layer);
        var screen = new ColorRect { Color = StudioMenuHome.Canvas };
        layer.AddChild(screen);
        screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var mark = new TextureRect {
            Texture = GD.Load<Texture2D>("res://assets/boot/studio_mark.png"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
        };
        screen.AddChild(mark);
        mark.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var veil = new ColorRect { Color = new Color(StudioMenuHome.Deep, .46f), MouseFilter = Control.MouseFilterEnum.Stop };
        screen.AddChild(veil);
        veil.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var card = new PanelContainer();
        var paper = StudioMenuHome.Box(StudioMenuHome.Paper, StudioMenuHome.Line);
        paper.BorderWidthTop = 5;
        paper.BorderColor = StudioMenuHome.Forest;
        paper.ShadowColor = new Color(StudioMenuHome.Deep, .23f);
        paper.ShadowSize = 12;
        paper.ShadowOffset = new Vector2(0, 5);
        paper.ContentMarginLeft = paper.ContentMarginRight = 26;
        paper.ContentMarginTop = paper.ContentMarginBottom = 22;
        card.AddThemeStyleboxOverride("panel", paper);
        veil.AddChild(card);
        void Fit()
        {
            card.Size = (veil.Size * .9f).Min(new Vector2(760, 460)).Floor();
            card.Position = ((veil.Size - card.Size) / 2).Round();
        }
        veil.Resized += Fit;
        Fit();

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 14);
        card.AddChild(column);
        var scroll = new ScrollContainer {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, FollowFocus = true
        };
        column.AddChild(scroll);
        var content = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 14);
        scroll.AddChild(content);
        var title = new Label { Text = Loc.Tr("boot.ea_notice.title"), AutowrapMode = TextServer.AutowrapMode.WordSmart };
        title.AddThemeFontSizeOverride("font_size", 27);
        title.AddThemeColorOverride("font_color", StudioMenuHome.Forest);
        content.AddChild(title);
        content.AddChild(new ColorRect { Color = StudioMenuHome.Gold, CustomMinimumSize = new Vector2(0, 2) });
        var body = new Label { Text = Loc.Tr("boot.ea_notice.body"), AutowrapMode = TextServer.AutowrapMode.WordSmart };
        body.AddThemeColorOverride("font_color", StudioMenuHome.Ink);
        body.AddThemeFontSizeOverride("font_size", 19);
        body.AddThemeConstantOverride("line_spacing", 5);
        content.AddChild(body);

        var actions = new GridContainer();
        actions.AddThemeConstantOverride("h_separation", 10);
        actions.AddThemeConstantOverride("v_separation", 8);
        content.AddChild(actions);
        actions.Resized += () => actions.Columns = Mathf.Clamp((int)(actions.Size.X / 210), 1, 3);
        void CopyButton(string key, string value)
        {
            string caption = Loc.Tr(key);
            var button = new Button {
                Text = caption, AutowrapMode = TextServer.AutowrapMode.WordSmart,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 44)
            };
            actions.AddChild(button);
            var reset = new Timer { OneShot = true, WaitTime = 1.5 };
            button.AddChild(reset);
            reset.Timeout += () => button.Text = caption;
            button.Pressed += () =>
            {
                DisplayServer.ClipboardSet(value);
                button.Text = Loc.Tr("boot.ea_notice.copied");
                reset.Start();
            };
        }
        CopyButton("boot.ea_notice.copy_email", "qw123045@qq.com");
        CopyButton("boot.ea_notice.copy_qq", "1099155831");
        CopyButton("boot.ea_notice.copy_group", "1126305461");

        var confirm = new Button {
            Text = Loc.Tr("boot.ea_notice.confirm"), CustomMinimumSize = new Vector2(0, 48),
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        column.AddChild(confirm);
        confirm.Pressed += () =>
        {
            if (confirm.Disabled) return;
            confirm.Disabled = true;
            GlobalSettings.FirstLaunchEaNoticeSeen = true;
            GlobalSettings.Save();
            veil.Hide();
            layer.QueueFree();
            Callable.From(resume).CallDeferred();
        };
        confirm.GrabFocus();
    }
}
