using Godot;
using System;

public static class LUI
{
    // ═══════════════════════ 布局 ═══════════════════════

    public static LinearLayout VBox(float spacing = 0)
    {
        return new LinearLayout { Orientation = LinearLayout.Orient.Vertical, Spacing = spacing };
    }

    public static LinearLayout HBox(float spacing = 0)
    {
        return new LinearLayout { Orientation = LinearLayout.Orient.Horizontal, Spacing = spacing };
    }

    public static RelativeLayout Relative()
    {
        return new RelativeLayout();
    }

    public static ScrollContainer Scroll(Control content)
    {
        var sc = new ScrollContainer();
        sc.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        sc.AddChild(content);
        return sc;
    }

    // ═══════════════════════ 基础组件 ═══════════════════════

    public static Label Label(string text, int fontSize = 14, Color? color = null, float minH = 0)
    {
        var l = new Label { Text = text ?? "" };
        Theme.ApplyLabel(l, fontSize, color);
        if (minH > 0) l.CustomMinimumSize = new(0, minH);
        return l;
    }

    /// <summary>带 Loc.Tr 的标签</summary>
    public static Label TrLabel(string key, int fontSize = 14, Color? color = null, float minH = 0)
    {
        return Label(Loc.Tr(key), fontSize, color, minH);
    }

    /// <summary>带 Loc.TrF 的标签（格式化）</summary>
    public static Label TrFLabel(string key, int fontSize = 14, Color? color = null, params object[] args)
    {
        return Label(Loc.TrF(key, args), fontSize, color);
    }

    public static Button Button(string text, Action onClick = null, bool flat = false)
    {
        var b = new Button { Text = text ?? "", Flat = flat };
        b.AddThemeFontSizeOverride("font_size", 13);
        if (onClick != null) b.Pressed += onClick;
        return b;
    }

    /// <summary>带 Loc.Tr 及主题样式的按钮</summary>
    public static Button TrButton(string key, Action onClick = null, bool flat = false)
    {
        var b = Button(Loc.Tr(key), onClick, flat);
        if (!flat) Theme.ApplyButton(b);
        return b;
    }

    /// <summary>主色调按钮</summary>
    public static Button PrimaryButton(string text, Action onClick = null)
    {
        var b = new Button { Text = text ?? "" };
        Theme.ApplyPrimaryButton(b);
        if (onClick != null) b.Pressed += onClick;
        return b;
    }

    /// <summary>成功/确认按钮</summary>
    public static Button SuccessButton(string text, Action onClick = null)
    {
        var b = new Button { Text = text ?? "" };
        b.AddThemeFontSizeOverride("font_size", 14);
        b.AddThemeColorOverride("font_color", Theme.White);
        var n = new StyleBoxFlat { BgColor = Theme.Success, CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 };
        var h = new StyleBoxFlat { BgColor = new Color(0.25f, 0.75f, 0.35f), CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 };
        var p = new StyleBoxFlat { BgColor = new Color(0.15f, 0.60f, 0.25f), CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 };
        b.AddThemeStyleboxOverride("normal", n);
        b.AddThemeStyleboxOverride("hover", h);
        b.AddThemeStyleboxOverride("pressed", p);
        if (onClick != null) b.Pressed += onClick;
        return b;
    }

    /// <summary>危险/删除按钮</summary>
    public static Button DangerButton(string text, Action onClick = null)
    {
        var b = new Button { Text = text ?? "" };
        b.AddThemeFontSizeOverride("font_size", 14);
        b.AddThemeColorOverride("font_color", Theme.White);
        var n = new StyleBoxFlat { BgColor = Theme.Danger, CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 };
        var h = new StyleBoxFlat { BgColor = new Color(0.95f, 0.35f, 0.25f), CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 };
        var p = new StyleBoxFlat { BgColor = new Color(0.80f, 0.20f, 0.15f), CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 };
        b.AddThemeStyleboxOverride("normal", n);
        b.AddThemeStyleboxOverride("hover", h);
        b.AddThemeStyleboxOverride("pressed", p);
        if (onClick != null) b.Pressed += onClick;
        return b;
    }

    public static LineEdit Input(string text = "", string placeholder = "", float width = 180)
    {
        return new LineEdit { Text = text, PlaceholderText = placeholder, CustomMinimumSize = new(width, 0) };
    }

    public static Panel Card(Color? bg = null)
    {
        var p = new Panel();
        Theme.ApplyCard(p, 6);
        return p;
    }

    // ═══════════════════════ 高级组件 ═══════════════════════

    /// <summary>标题面板（带标题栏的内容区域）</summary>
    public static Panel GroupBox(string title, Control content, int width = 0, int height = 0)
    {
        var panel = new Panel();
        var vb = VBox(4);
        vb.SetPadding(8, 6, 8, 8);
        var titleLbl = Label(title, 15, Theme.TextTitle);
        vb.AddChild(titleLbl);
        vb.AddChild(content);
        panel.AddChild(vb);
        if (width > 0) panel.CustomMinimumSize = new(width, 0);
        if (height > 0) panel.CustomMinimumSize = new(panel.CustomMinimumSize.X, height);
        return panel;
    }

    /// <summary>带 Loc.Tr 的组合框</summary>
    public static Panel TrGroupBox(string titleKey, Control content, int width = 0, int height = 0)
    {
        return GroupBox(Loc.Tr(titleKey), content, width, height);
    }

    /// <summary>分割线</summary>
    public static MarginContainer Hr(float marginV = 4, Color? color = null)
    {
        var sep = new Panel();
        sep.CustomMinimumSize = new(0, 1);
        sep.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = color ?? Theme.BorderSubtle });
        var m = new MarginContainer();
        m.AddChild(sep);
        m.AddThemeConstantOverride("margin_top", (int)marginV);
        m.AddThemeConstantOverride("margin_bottom", (int)marginV);
        return m;
    }

    /// <summary>小徽章</summary>
    public static Label Badge(string text, Color? bg = null, Color? fg = null)
    {
        var l = new Label { Text = text ?? "" };
        var b = bg ?? Theme.Accent;
        l.AddThemeFontSizeOverride("font_size", 11);
        l.AddThemeColorOverride("font_color", fg ?? Theme.White);
        l.AddThemeStyleboxOverride("normal", new StyleBoxFlat
        {
            BgColor = b,
            CornerRadiusTopLeft = 3, CornerRadiusTopRight = 3,
            CornerRadiusBottomLeft = 3, CornerRadiusBottomRight = 3
        });
        l.CustomMinimumSize = new(0, 18);
        return l;
    }

    /// <summary>带 Loc.Tr 的徽章</summary>
    public static Label TrBadge(string key, Color? bg = null, Color? fg = null)
    {
        return Badge(Loc.Tr(key), bg, fg);
    }

    /// <summary>空状态占位</summary>
    public static Label EmptyHint(string text)
    {
        return Label(text, 13, Theme.TextMuted, 40);
    }

    /// <summary>提示标签（次要文本）</summary>
    public static Label Hint(string text, int fontSize = 12)
    {
        return Label(text, fontSize, Theme.TextSecondary);
    }

    /// <summary>状态标签（带颜色）</summary>
    public static Label StatusLabel(string text, Color color, int fontSize = 13)
    {
        return Label(text, fontSize, color);
    }

    /// <summary>状态标签：成功</summary>
    public static Label SuccessLabel(string text, int fontSize = 13)
    {
        return Label(text, fontSize, Theme.Success);
    }

    /// <summary>状态标签：警告</summary>
    public static Label WarningLabel(string text, int fontSize = 13)
    {
        return Label(text, fontSize, Theme.Warning);
    }

    /// <summary>状态标签：危险</summary>
    public static Label DangerLabel(string text, int fontSize = 13)
    {
        return Label(text, fontSize, Theme.Danger);
    }

    // ═══════════════════════ 边距简写 ═══════════════════════

    public static void Margins(Control c, float all) => LinearLayout.SetMargins(c, all, all, all, all);
    public static void Margins(Control c, float l, float t, float r, float b) => LinearLayout.SetMargins(c, l, t, r, b);
    public static void Weight(Control c, float w) => LinearLayout.SetWeight(c, w);

    // ═══════════════════════ 添加到布局 ═══════════════════════

    public static T Add<T>(this LinearLayout ll, T child, float weight = 0) where T : Control
    {
        ll.AddChild(child);
        if (weight > 0) LinearLayout.SetWeight(child, weight);
        return child;
    }

    public static T Add<T>(this LinearLayout ll, T child, float mL, float mT, float mR, float mB) where T : Control
    {
        ll.AddChild(child);
        LinearLayout.SetMargins(child, mL, mT, mR, mB);
        return child;
    }

    public static T AddTo<T>(this T child, LinearLayout ll, float weight = 0) where T : Control
    {
        ll.AddChild(child);
        if (weight > 0) LinearLayout.SetWeight(child, weight);
        return child;
    }

    // ═══════════════════════ RelativeLayout 规则 ═══════════════════════

    public static T Align<T>(this T c, RelativeLayout.Rule rule, Control target = null) where T : Control
    {
        RelativeLayout.AddRule(c, rule, target);
        return c;
    }
}
