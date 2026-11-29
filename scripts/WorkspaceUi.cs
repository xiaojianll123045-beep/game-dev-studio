using Godot;
using System;

internal static class WorkspaceUi
{
    internal static readonly Color Ink = new("1d303b"), Muted = new("52646a"),
        Accent = new("176b5e"), Warn = new("8e411f"), Paper = new("fffcf5"), Soft = new("e6eee8");

    internal static VBoxContainer Stack(int gap = 10)
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", gap);
        return box;
    }

    internal static VBoxContainer Body(Panel window)
    {
        var body = Stack();
        window.AddChild(body);
        body.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        body.OffsetLeft = 15;
        body.OffsetRight = -15;
        body.OffsetTop = 50;
        body.OffsetBottom = -14;
        return body;
    }

    internal static VBoxContainer SheetBody(DragPanel panel, string title, Action close,
        out ScrollContainer scroll, CanvasItem backdrop = null)
    {
        Theme.ApplyPanel(panel, new Color("f4f2eb"), Ink, 10, 1, 5);
        var header = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        var band = Theme.Panel(Ink, null, 10);
        band.CornerRadiusBottomLeft = band.CornerRadiusBottomRight = 0;
        header.AddThemeStyleboxOverride("panel", band);
        panel.AddChild(header);
        header.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        header.OffsetBottom = 46;
        var label = Text(title, 19, Colors.White);
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.MouseFilter = Control.MouseFilterEnum.Ignore;
        label.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(label);
        label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        label.OffsetLeft = 17;
        label.OffsetRight = -88;
        var dismiss = panel.AddTitleButtons(title, close, backdrop);
        Theme.ApplyButtonTextColor(dismiss, Colors.White);
        Theme.ApplyButtonTextColor(panel.GetNode<Button>("WindowMinimize"), Colors.White);

        scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        panel.AddChild(scroll);
        scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        scroll.OffsetLeft = 15;
        scroll.OffsetRight = -15;
        scroll.OffsetTop = 56;
        scroll.OffsetBottom = -14;
        var body = Stack();
        scroll.AddChild(body);
        return body;
    }

    internal static HFlowContainer Actions()
    {
        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", 8);
        flow.AddThemeConstantOverride("v_separation", 6);
        return flow;
    }

    internal static Label Text(string text, int size = 13, Color? color = null)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        Theme.ApplyLabel(label, size, color ?? Ink);
        return label;
    }

    internal static VBoxContainer Card(Container parent, Color? fill = null, Color? rail = null)
    {
        // Decorative card surfaces should pass clicks to their enclosing list; action buttons still consume their own input.
        var card = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        var style = Theme.Panel(fill ?? Paper, new Color("d7dfd8"), 8, 1);
        style.ContentMarginLeft = style.ContentMarginRight = 14;
        style.ContentMarginTop = style.ContentMarginBottom = 12;
        if (rail.HasValue)
        {
            style.BorderColor = rail.Value;
            style.BorderWidthLeft = 3;
            style.BorderWidthRight = style.BorderWidthTop = style.BorderWidthBottom = 0;
        }
        card.AddThemeStyleboxOverride("panel", style);
        var content = Stack(7);
        card.AddChild(content);
        parent.AddChild(card);
        return content;
    }

    internal static void Heading(Container parent, string title, string subtitle = null)
    {
        var box = Stack(3);
        box.AddChild(Text(title, 19));
        if (!string.IsNullOrEmpty(subtitle)) box.AddChild(Text(subtitle, 13, Muted));
        parent.AddChild(box);
    }

    internal static void ButtonStyle(Button button, bool primary = false, bool caution = false)
    {
        Color surface = primary ? Accent : caution ? new Color("f3e4dc") : Soft;
        Color ink = primary ? Colors.White : caution ? Warn : Ink;
        StyleBoxFlat State(Color color)
        {
            var style = Theme.Panel(color, null, 6);
            style.ContentMarginLeft = style.ContentMarginRight = 12;
            style.ContentMarginTop = style.ContentMarginBottom = 6;
            return style;
        }
        button.AddThemeStyleboxOverride("normal", State(surface));
        button.AddThemeStyleboxOverride("hover", State(surface.Lerp(ink, .09f)));
        button.AddThemeStyleboxOverride("pressed", State(surface.Lerp(ink, .18f)));
        button.AddThemeStyleboxOverride("disabled", State(new Color("eceee9")));
        var focus = Theme.Panel(Colors.Transparent, new Color("a66728"), 6, 2);
        focus.DrawCenter = false;
        button.AddThemeStyleboxOverride("focus", focus);
        Theme.ApplyButtonTextColor(button, ink);
        button.AddThemeColorOverride("font_disabled_color", Muted);
        button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        button.CustomMinimumSize = new(button.CustomMinimumSize.X, Mathf.Max(34, button.CustomMinimumSize.Y));
    }

    internal static Button ActionButton(string text, Action click, bool primary = false, bool caution = false)
    {
        var button = new Button { Text = text };
        button.AddThemeFontSizeOverride("font_size", 13);
        ButtonStyle(button, primary, caution);
        button.Pressed += click;
        return button;
    }

    internal static ProgressBar Progress(double ratio)
    {
        var bar = new ProgressBar { Value = Mathf.Clamp(ratio, 0, 1) * 100, ShowPercentage = false,
            CustomMinimumSize = new(0, 7), MouseFilter = Control.MouseFilterEnum.Ignore };
        bar.AddThemeStyleboxOverride("background", Theme.Panel(new Color("dfe8e2"), null, 3));
        bar.AddThemeStyleboxOverride("fill", Theme.Panel(Accent, null, 3));
        return bar;
    }

    // Replacing a pressed control before input is released drops its Pressed signal.
    internal static bool HasPendingButtonPress(Control content) => Input.IsMouseButtonPressed(MouseButton.Left) ||
        content.GetViewport().GuiGetFocusOwner() is BaseButton { ToggleMode: false } button &&
        content.IsAncestorOf(button) && button.GetDrawMode() == BaseButton.DrawMode.Pressed;

    internal static void Clear(Container content)
    {
        foreach (var child in content.GetChildren())
        {
            content.RemoveChild(child);
            child.QueueFree();
        }
    }
}
