using Godot;
using System;

/// <summary>统一亮色主题 — 所有 UI 颜色和样式集中管理</summary>
public static class Theme
{
    public static Color White => UiTheme.Color("white");
    public static Color Black => UiTheme.Color("black");
    public static Color BgScreen => UiTheme.Color("canvas");
    public static Color BgPanel => UiTheme.Color("canvas");
    public static Color BgCard => UiTheme.Color("paper");
    public static Color BgHover => UiTheme.Color("hover");
    public static Color BgPressed => UiTheme.Color("pressed");
    public static Color BgNav => UiTheme.Color("paper");
    public static Color BgSelected => UiTheme.Color("well");
    public static Color BgInput => UiTheme.Color("paper");
    public static Color BgDark => UiTheme.Color("ink");
    public static Color BgHint => UiTheme.Color("paper");
    public static Color TextPrimary => UiTheme.Color("ink");
    public static Color TextSecondary => UiTheme.Color("muted");
    public static Color TextMuted => UiTheme.Color("muted");
    public static Color TextOnDark => UiTheme.Color("on_accent");
    public static Color TextAccent => UiTheme.Color("accent");
    public static Color TextLink => UiTheme.Color("accent");
    public static Color TextTitle => UiTheme.Color("ink");
    public static Color TextDisabled => UiTheme.Color("muted");
    public static Color Accent => UiTheme.Color("accent");
    public static Color AccentHover => UiTheme.Color("primary_hover");
    public static Color AccentPressed => UiTheme.Color("primary_pressed");
    public static Color AccentLight => UiTheme.Color("well");
    public static Color AccentDark => UiTheme.Color("primary_pressed");
    public static Color Success => UiTheme.Color("positive");
    public static Color SuccessBg => UiTheme.Color("success_bg");
    public static Color Warning => UiTheme.Color("warning");
    public static Color WarningBg => UiTheme.Color("warning_bg");
    public static Color Danger => UiTheme.Color("danger");
    public static Color DangerBg => UiTheme.Color("danger_bg");
    public static Color Info => UiTheme.Color("accent");
    public static Color InfoBg => UiTheme.Color("info_bg");
    public static Color Gold => UiTheme.Color("gold");
    public static Color BorderSubtle => UiTheme.Color("rule");
    public static Color BorderLight => UiTheme.Color("rule");
    public static Color BorderAccent => UiTheme.Color("accent");
    public static Color GradeSS => UiTheme.Color("gold");
    public static Color GradeS => UiTheme.Color("purple");
    public static Color GradeA => UiTheme.Color("positive");
    public static Color GradeB => UiTheme.Color("blue");
    public static Color GradeC => UiTheme.Color("warning");
    public static Color GradeD => UiTheme.Color("danger");
    public static Color GradeF => UiTheme.Color("brown");
    public static Color SkillProg => UiTheme.Color("blue");
    public static Color SkillArt => UiTheme.Color("warning");
    public static Color SkillDesign => UiTheme.Color("purple");
    public static Color SkillSound => UiTheme.Color("teal");
    public static Color SkillBiz => UiTheme.Color("brown");

    // ── 样式构建器 ──

    /// <summary>标准面板样式（带可选阴影）</summary>
    public static StyleBoxFlat Panel(Color? bg = null, Color? border = null, int radius = -1, float borderW = 0, int shadowSize = 0)
    {
        if (radius < 0) radius = UiTheme.Metric("radius_card");
        var sb = new StyleBoxFlat
        {
            BgColor = bg ?? BgPanel,
            CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
        };
        if (borderW > 0 && border.HasValue)
        {
            sb.BorderWidthLeft = sb.BorderWidthTop = sb.BorderWidthRight = sb.BorderWidthBottom = (int)borderW;
            sb.BorderColor = border.Value;
        }
        if (shadowSize > 0)
        {
            sb.ShadowColor = UiTheme.Color("shadow");
            sb.ShadowSize = shadowSize;
            sb.ShadowOffset = new(0, 2);
        }
        return sb;
    }

    /// <summary>卡片样式（白底 + 阴影）</summary>
    public static StyleBoxFlat Card(int radius = -1, int shadowSize = 0)
    {
        return Panel(BgCard, BorderSubtle, radius < 0 ? UiTheme.Metric("radius_control") : radius, UiTheme.Metric("hairline"), shadowSize);
    }

    /// <summary>按钮各状态样式</summary>
    public static (StyleBoxFlat normal, StyleBoxFlat hover, StyleBoxFlat pressed, StyleBoxFlat disabled)
        ButtonStates(Color? bg = null, Color? border = null, int radius = -1)
    {
        StyleBoxFlat State(string state)
        {
            var box = (StyleBoxFlat)UiTheme.Current.GetStylebox(state, "Button").Duplicate();
            if (radius >= 0) box.SetCornerRadiusAll(radius);
            if (state == "normal" && bg.HasValue) box.BgColor = bg.Value;
            if (border.HasValue)
            {
                box.BorderColor = border.Value;
                box.SetBorderWidthAll(UiTheme.Metric("hairline"));
            }
            return box;
        }
        return (State("normal"), State("hover"), State("pressed"), State("disabled"));
    }

    public static void ApplyButton(Button btn, Color? bg = null, Color? border = null, int radius = -1)
    {
        UiTheme.Button(btn, "Button", radius);
        if (bg.HasValue || border.HasValue)
        {
            var (normal, hover, pressed, disabled) = ButtonStates(bg, border, radius);
            btn.AddThemeStyleboxOverride("normal", normal);
            btn.AddThemeStyleboxOverride("hover", hover);
            btn.AddThemeStyleboxOverride("pressed", pressed);
            btn.AddThemeStyleboxOverride("hover_pressed", pressed);
            btn.AddThemeStyleboxOverride("disabled", disabled);
        }
    }

    public static void ApplyPrimaryButton(Button btn, int radius = -1) => UiTheme.Button(btn, "UiPrimaryButton", radius);

    internal static void ApplyButtonTextColor(Button button, Color color)
    {
        button.AddThemeColorOverride("font_color", color);
        button.AddThemeColorOverride("font_hover_color", color);
        button.AddThemeColorOverride("font_pressed_color", color);
        button.AddThemeColorOverride("font_hover_pressed_color", color);
        button.AddThemeColorOverride("font_focus_color", color);
        if (button.HasMeta("ui_line_icon")) UiIcons.Ink(button, color);
    }

    internal static void StyleToggle(Button toggle, Color? ink = null)
    {
        var text = ink ?? TextPrimary;
        if (toggle is CheckBox or CheckButton)
        {
            string variant = text.SrgbToLinear().Luminance > .25f ? "UiDarkButton" : toggle.GetClass();
            UiTheme.Button(toggle, variant);
            UiIcons.Toggle(toggle, text);
        }
        else toggle.AddThemeStyleboxOverride("focus", UiTheme.Box("focus", "Button"));
        ApplyButtonTextColor(toggle, text);
        toggle.AddThemeColorOverride("font_disabled_color", TextSecondary);
        toggle.AddThemeConstantOverride("h_separation", UiTheme.Metric("control_gap"));
        toggle.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
    }

    /// <summary>给 Label 应用文字样式</summary>
    public static void ApplyLabel(Label label, int size = -1, Color? color = null)
    {
        label.AddThemeFontSizeOverride("font_size", size < 0 ? UiTheme.Size("action") : size);
        label.AddThemeColorOverride("font_color", color ?? TextPrimary);
    }

    /// <summary>给 Panel 应用面板样式</summary>
    public static void ApplyPanel(Panel panel, Color? bg = null, Color? border = null, int radius = -1, float borderW = 0, int shadowSize = 0)
    {
        // ClipContents crops the outer shadow at the control's rectangular bounds.
        panel.AddThemeStyleboxOverride("panel", Panel(bg, border, radius, borderW, panel.ClipContents ? 0 : shadowSize));
    }

    /// <summary>给 Panel 应用卡片样式</summary>
    public static void ApplyCard(Panel panel, int radius = -1, int shadowSize = 0)
    {
        panel.AddThemeStyleboxOverride("panel", Card(radius, shadowSize));
    }

    /// <summary>给 ProgressBar 应用样式</summary>
    public static void ApplyProgressBar(ProgressBar bar, Color? fill = null, Color? bg = null, int radius = 4, Color? fontColor = null)
    {
        bar.AddThemeStyleboxOverride("background", Panel(bg ?? UiTheme.Color("well"), null, radius));
        bar.AddThemeStyleboxOverride("fill", Panel(fill ?? Success, null, radius));
        if (fontColor.HasValue)
            bar.AddThemeColorOverride("font_color", fontColor.Value);
    }

    /// <summary>水平分隔线（返回 Control 以便布局使用）</summary>
    public static MarginContainer Divider(float w = 1, Color? color = null, float marginV = 6)
    {
        var p = new Panel { CustomMinimumSize = new(0, w) };
        p.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = color ?? BorderSubtle });
        var m = new MarginContainer();
        m.AddChild(p);
        m.AddThemeConstantOverride("margin_top", (int)marginV);
        m.AddThemeConstantOverride("margin_bottom", (int)marginV);
        return m;
    }

    /// <summary>现代化按钮（圆角 + 悬停变色）</summary>
    public static Button CreateButton(string text, Action onClick = null, bool primary = false)
    {
        var btn = new Button { Text = text ?? "" };
        btn.AddThemeFontSizeOverride("font_size", UiTheme.Size("body"));
        if (primary) { ApplyPrimaryButton(btn); }
        else { ApplyButton(btn); }
        if (onClick != null) btn.Pressed += onClick;
        return btn;
    }

    /// <summary>现代化 OptionButton</summary>
    public static void StyleOptionButton(OptionButton opt)
    {
        UiTheme.Button(opt, "OptionButton");
        opt.AddThemeFontSizeOverride("font_size", UiTheme.Size("action"));
    }

    /// <summary>工具提示面板样式</summary>
    public static void ApplyTooltip(Panel panel)
    {
        panel.AddThemeStyleboxOverride("panel", UiTheme.Box("panel", "TooltipPanel"));
    }
}
