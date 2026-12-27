using Godot;
using System;

internal static class WorkspaceUi
{
    internal static Godot.Theme Profile => UiTheme.Profile;
    internal static Color Ink => UiTheme.Color("ink");
    internal static Color Muted => UiTheme.Color("muted");
    internal static Color Accent => UiTheme.Color("accent");
    internal static Color Warn => UiTheme.Color("danger");
    internal static Color Paper => UiTheme.Color("paper");
    internal static Color Soft => UiTheme.Color("well");

    internal static VBoxContainer Stack(int gap = -1)
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", gap < 0 ? UiTheme.Metric("gap") : gap);
        return box;
    }

    internal static VBoxContainer Body(Panel window)
    {
        var body = Stack();
        window.AddChild(body);
        body.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        body.OffsetLeft = UiTheme.Metric("window_inset");
        body.OffsetRight = -UiTheme.Metric("window_inset");
        body.OffsetTop = 50;
        body.OffsetBottom = -UiTheme.Metric("window_bottom");
        return body;
    }

    internal static VBoxContainer SheetBody(DragPanel panel, string title, Action close,
        out ScrollContainer scroll, CanvasItem backdrop = null)
    {
        panel.AddThemeStyleboxOverride("panel", UiTheme.Box("panel", "Panel"));
        var header = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        var band = UiTheme.Box("band", "Fieldnotes");
        band.CornerRadiusBottomLeft = band.CornerRadiusBottomRight = 0;
        band.BorderWidthBottom = UiTheme.Metric("focus_width");
        band.BorderColor = Accent;
        header.AddThemeStyleboxOverride("panel", band);
        panel.AddChild(header);
        header.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        header.OffsetBottom = UiTheme.Metric("header_height");
        var label = Title(title, UiTheme.Color("on_accent"), "title");
        label.MouseFilter = Control.MouseFilterEnum.Ignore;
        label.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(label);
        label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        label.OffsetLeft = 17;
        label.OffsetRight = -88;
        var dismiss = panel.AddTitleButtons(title, close, backdrop);
        foreach (var button in new[] { dismiss, panel.GetNode<Button>("WindowMinimize") })
        {
            // Preserve the compact title-button bounds while adding dark hover and light focus states.
            foreach (var state in new[] { "hover", "pressed", "hover_pressed", "disabled", "focus" })
            {
                var box = UiTheme.Box(state, "UiDarkButton");
                box.ContentMarginLeft = box.ContentMarginRight = box.ContentMarginTop = box.ContentMarginBottom = 0;
                button.AddThemeStyleboxOverride(state, box);
            }
            Theme.ApplyButtonTextColor(button, Theme.White);
            button.AddThemeColorOverride("font_disabled_color", Muted);
            button.AddThemeColorOverride("icon_disabled_color", Muted);
        }

        scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        panel.AddChild(scroll);
        scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        scroll.OffsetLeft = UiTheme.Metric("window_inset");
        scroll.OffsetRight = -UiTheme.Metric("window_inset");
        scroll.OffsetTop = UiTheme.Metric("window_scroll_top");
        scroll.OffsetBottom = -UiTheme.Metric("window_bottom");
        var contentScroll = scroll;
        void FitTitle()
        {
            if (label.Size.X <= 0) return;
            float standard = UiTheme.Metric("header_height");
            float height = Mathf.Max(standard, label.GetMinimumSize().Y + 2 * UiTheme.Metric("pad_y"));
            if (Mathf.IsEqualApprox(header.OffsetBottom, height)) return;
            header.OffsetBottom = height;
            contentScroll.OffsetTop = height + UiTheme.Metric("window_scroll_top") - standard;
        }
        label.MinimumSizeChanged += FitTitle;
        label.Resized += FitTitle;
        FitTitle();
        var body = Stack();
        scroll.AddChild(body);
        return body;
    }

    internal static HFlowContainer Actions()
    {
        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", UiTheme.Metric("action_gap_x"));
        flow.AddThemeConstantOverride("v_separation", UiTheme.Metric("action_gap_y"));
        return flow;
    }

    internal static Label Text(string text, int size = -1, Color? color = null)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        Theme.ApplyLabel(label, size < 0 ? UiTheme.Size("action") : size, color ?? Ink);
        if (size >= UiTheme.Size("heading")) label.ThemeTypeVariation = "UiHeading";
        return label;
    }

    internal static HoverHintText HintText(string text, string hint, int size = -1, Color? color = null)
    {
        var label = new HoverHintText { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        Theme.ApplyLabel(label, size < 0 ? UiTheme.Size("action") : size, color ?? Ink);
        if (size >= UiTheme.Size("heading")) label.ThemeTypeVariation = "UiHeading";
        label.SetHint(hint);
        return label;
    }

    internal static Control CreateHintTooltip(Control owner, string text)
    {
        // Use the theme's TooltipPanel, including its paper margins and border, only once.
        var tip = Text(text, 15, Ink);
        tip.MouseFilter = Control.MouseFilterEnum.Ignore;
        tip.AddThemeConstantOverride("line_spacing", 3);
        float cap = Mathf.Clamp(owner.GetViewportRect().Size.X - 48, 1, 350);
        var font = owner.GetThemeFont("font", "Label");
        float width = 1;
        foreach (var line in text.Split('\n'))
            width = Mathf.Max(width, font.GetStringSize(line, fontSize: 15).X + 2);
        tip.CustomMinimumSize = new(Mathf.Min(cap, Mathf.Ceil(width)), 0);
        return tip;
    }

    internal static Label Title(string text, Color? color = null, string size = "heading")
    {
        var label = Text(text, UiTheme.Size(size), color);
        label.ThemeTypeVariation = "UiHeading";
        return label;
    }

    internal static VBoxContainer Card(Container parent, Color? fill = null, Color? rail = null)
    {
        // Decorative card surfaces should pass clicks to their enclosing list; action buttons still consume their own input.
        var card = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        var style = UiTheme.Box("card", "Fieldnotes");
        style.SetCornerRadiusAll(UiTheme.Metric("radius_small"));
        style.ContentMarginTop = style.ContentMarginBottom = UiTheme.Metric("gap");
        if (fill.HasValue) style.BgColor = fill.Value;
        if (rail.HasValue)
        {
            style.BorderColor = rail.Value;
            style.SetBorderWidthAll(0);
            if (parent.IsLayoutRtl()) style.BorderWidthRight = UiTheme.Metric("gap_tight");
            else style.BorderWidthLeft = UiTheme.Metric("gap_tight");
        }
        card.AddThemeStyleboxOverride("panel", style);
        var content = Stack(UiTheme.Metric("gap_card"));
        card.AddChild(content);
        parent.AddChild(card);
        return content;
    }

    internal static void Heading(Container parent, string title, string subtitle = null)
    {
        var box = Stack(UiTheme.Metric("gap_tight"));
        box.AddChild(Title(title, size: "section"));
        if (!string.IsNullOrEmpty(subtitle)) box.AddChild(Text(subtitle, UiTheme.Size("body"), Muted));
        parent.AddChild(box);
    }

    internal static void ButtonStyle(Button button, bool primary = false, bool caution = false)
    {
        UiTheme.Button(button, primary ? "UiPrimaryButton" : caution ? "UiDangerButton" : "Button");
        button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        button.CustomMinimumSize = new(button.CustomMinimumSize.X, Mathf.Max(UiTheme.Metric("action_height"), button.CustomMinimumSize.Y));
    }

    internal static Button ActionButton(string text, Action click, bool primary = false, bool caution = false)
    {
        var button = new Button { Text = text };
        button.AddThemeFontSizeOverride("font_size", UiTheme.Size("body"));
        ButtonStyle(button, primary, caution);
        button.Ready += () => IndustryWorkspaceTheme.FitAction(button);
        button.Pressed += click;
        return button;
    }

    internal static ProgressBar Progress(double ratio)
    {
        var bar = new ProgressBar { Value = Mathf.Clamp(ratio, 0, 1) * 100, ShowPercentage = false,
            CustomMinimumSize = new(0, 7), MouseFilter = Control.MouseFilterEnum.Ignore };
        bar.AddThemeStyleboxOverride("background", UiTheme.Box("background", "ProgressBar"));
        bar.AddThemeStyleboxOverride("fill", UiTheme.Box("fill", "ProgressBar"));
        return bar;
    }

    // Replacing a pressed control before input is released drops its Pressed signal.
    internal static bool HasPendingButtonPress(Control content) => Input.IsMouseButtonPressed(MouseButton.Left) ||
        content.GetViewport().GuiGetFocusOwner() is BaseButton { ToggleMode: false } button &&
        content.IsAncestorOf(button) && button.GetDrawMode() == BaseButton.DrawMode.Pressed;

    internal static void Clear(Control content)
    {
        foreach (var child in content.GetChildren())
        {
            content.RemoveChild(child);
            child.QueueFree();
        }
    }
}
