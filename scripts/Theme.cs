using Godot;
using System;
using System.Collections.Generic;

/// <summary>统一亮色主题 — 所有 UI 颜色和样式集中管理</summary>
public static class Theme
{
    // ── 基础色板 ──
    public static readonly Color White = new(1f, 1f, 1f);
    public static readonly Color Black = new(0f, 0f, 0f);

    // ── 背景色系 ──
    public static readonly Color BgScreen   = new(0.965f, 0.945f, 0.922f); // #F6F1EB 暖灰
    public static readonly Color BgPanel    = new(0.972f, 0.961f, 0.945f); // #F8F5F1 面板
    public static readonly Color BgCard     = new(1f, 1f, 1f);             // #FFFFFF 卡片
    public static readonly Color BgHover    = new(0.941f, 0.925f, 0.902f); // #F0ECE6 悬停
    public static readonly Color BgPressed  = new(0.902f, 0.882f, 0.859f); // #E6E1DB 按下
    public static readonly Color BgNav      = new(0.976f, 0.969f, 0.957f, 0.92f);
    public static readonly Color BgSelected = new(0.878f, 0.910f, 0.957f); // #E0E8F4 选中
    public static readonly Color BgInput    = new(1f, 1f, 1f);
    public static readonly Color BgDark     = new(0.176f, 0.192f, 0.220f); // #2D3138 深色
    public static readonly Color BgHint     = new(0.98f, 0.976f, 0.97f);   // #FAF9F6 提示

    // ── 文字色系 ──
    public static readonly Color TextPrimary   = new(0.176f, 0.204f, 0.220f); // #2D3438
    public static readonly Color TextSecondary = new(0.471f, 0.498f, 0.522f); // #787F85
    public static readonly Color TextMuted     = new(0.620f, 0.639f, 0.655f); // #9EA3A7
    public static readonly Color TextOnDark    = new(1f, 1f, 1f);
    public static readonly Color TextAccent    = new(0.357f, 0.498f, 0.800f); // #5B7FCC
    public static readonly Color TextLink      = new(0.314f, 0.451f, 0.761f); // #5073C2
    public static readonly Color TextTitle     = new(0.141f, 0.169f, 0.188f); // #242B30
    public static readonly Color TextDisabled  = new(0.6f, 0.6f, 0.6f);

    // ── 强调色 (提高对比度) ──
    public static readonly Color Accent        = new(0.259f, 0.416f, 0.710f); // #426AB5
    public static readonly Color AccentHover   = new(0.310f, 0.467f, 0.761f); // #4F77C2
    public static readonly Color AccentPressed = new(0.200f, 0.357f, 0.651f); // #335BA6
    public static readonly Color AccentLight   = new(0.878f, 0.910f, 0.957f); // #E0E8F4
    public static readonly Color AccentDark    = new(0.169f, 0.290f, 0.522f); // #2B4A85

    // ── 语义色 ──
    public static readonly Color Success   = new(0.271f, 0.718f, 0.416f);   // #45B76A
    public static readonly Color SuccessBg = new(0.929f, 0.976f, 0.929f);   // #EDF9ED
    public static readonly Color Warning   = new(0.953f, 0.612f, 0.071f);   // #F39C12
    public static readonly Color WarningBg = new(1f, 0.953f, 0.894f);       // #FFF3E4
    public static readonly Color Danger    = new(0.906f, 0.298f, 0.235f);   // #E74C3C
    public static readonly Color DangerBg  = new(0.988f, 0.925f, 0.922f);   // #FCECEB
    public static readonly Color Info      = new(0.204f, 0.596f, 0.859f);   // #3498DB
    public static readonly Color InfoBg    = new(0.922f, 0.953f, 0.984f);   // #EBF3FB
    public static readonly Color Gold      = new(0.957f, 0.804f, 0.145f);   // #F4CD25

    // ── 边框 ──
    public static readonly Color BorderSubtle = new(0.875f, 0.863f, 0.847f); // #DFDCD8
    public static readonly Color BorderLight  = new(0.737f, 0.718f, 0.698f); // #BCB7B2
    public static readonly Color BorderAccent = new(0.357f, 0.498f, 0.800f, 0.35f);

    // ── 分数等级色 ──
    public static readonly Color GradeSS = new(0.957f, 0.804f, 0.145f);   // Gold
    public static readonly Color GradeS  = new(0.729f, 0.333f, 0.827f);   // Purple
    public static readonly Color GradeA  = new(0.271f, 0.718f, 0.416f);   // Green
    public static readonly Color GradeB  = new(0.357f, 0.498f, 0.800f);   // Blue
    public static readonly Color GradeC  = new(0.953f, 0.612f, 0.071f);   // Orange
    public static readonly Color GradeD  = new(0.906f, 0.298f, 0.235f);   // Red
    public static readonly Color GradeF  = new(0.631f, 0.208f, 0.153f);   // Dark Red

    // ── 技能色 ──
    public static readonly Color SkillProg    = new(0.251f, 0.541f, 0.902f); // #408AE6
    public static readonly Color SkillArt     = new(0.953f, 0.612f, 0.071f); // #F39C12
    public static readonly Color SkillDesign  = new(0.541f, 0.282f, 0.796f); // #8A48CB
    public static readonly Color SkillSound   = new(0.173f, 0.675f, 0.616f); // #2CAC9D
    public static readonly Color SkillBiz     = new(0.835f, 0.412f, 0.118f); // #D5691E

    // ── 样式构建器 ──

    /// <summary>标准面板样式（带可选阴影）</summary>
    public static StyleBoxFlat Panel(Color? bg = null, Color? border = null, int radius = 8, float borderW = 0, int shadowSize = 0)
    {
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
            sb.ShadowColor = new Color(0, 0, 0, 0.12f);
            sb.ShadowSize = shadowSize;
            sb.ShadowOffset = new(0, 2);
        }
        return sb;
    }

    /// <summary>卡片样式（白底 + 阴影）</summary>
    public static StyleBoxFlat Card(int radius = 10, int shadowSize = 4)
    {
        return Panel(White, null, radius, 0, shadowSize);
    }

    /// <summary>按钮各状态样式</summary>
    public static (StyleBoxFlat normal, StyleBoxFlat hover, StyleBoxFlat pressed, StyleBoxFlat disabled)
        ButtonStates(Color? bg = null, Color? border = null, int radius = 6)
    {
        var n = new StyleBoxFlat
        {
            BgColor = bg ?? new Color(0.92f, 0.91f, 0.88f),
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            BorderColor = border ?? new Color(0.70f, 0.70f, 0.70f, 0.4f),
            CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
        };
        var h = new StyleBoxFlat
        {
            BgColor = new Color(0.85f, 0.84f, 0.80f),
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            BorderColor = new Color(0.55f, 0.55f, 0.55f, 0.5f),
            CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
        };
        var p = new StyleBoxFlat
        {
            BgColor = new Color(0.78f, 0.77f, 0.73f),
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            BorderColor = new Color(0.45f, 0.45f, 0.45f, 0.5f),
            CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
        };
        var d = new StyleBoxFlat
        {
            BgColor = new Color(0.95f, 0.94f, 0.92f),
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            BorderColor = new Color(0.6f, 0.6f, 0.6f, 0.3f),
            CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
        };
        return (n, h, p, d);
    }

    /// <summary>快速给 Button 应用主题样式，并确保字体为深色</summary>
    public static void ApplyButton(Button btn, Color? bg = null, Color? border = null, int radius = 6)
    {
        var (n, h, p, d) = ButtonStates(bg, border, radius);
        btn.AddThemeStyleboxOverride("normal", n);
        btn.AddThemeStyleboxOverride("hover", h);
        btn.AddThemeStyleboxOverride("pressed", p);
        btn.AddThemeStyleboxOverride("disabled", d);
        btn.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        ApplyButtonTextColor(btn, TextPrimary);
    }

    /// <summary>填充按钮（主色）</summary>
    public static void ApplyPrimaryButton(Button btn, int radius = 6)
    {
        var n = new StyleBoxFlat { BgColor = Accent, CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius, CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius };
        var h = new StyleBoxFlat { BgColor = AccentHover, CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius, CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius };
        var p = new StyleBoxFlat { BgColor = AccentPressed, CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius, CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius };
        btn.AddThemeStyleboxOverride("normal", n);
        btn.AddThemeStyleboxOverride("hover", h);
        btn.AddThemeStyleboxOverride("pressed", p);
        ApplyButtonTextColor(btn, White);
    }

    internal static void ApplyButtonTextColor(Button button, Color color)
    {
        button.AddThemeColorOverride("font_color", color);
        button.AddThemeColorOverride("font_hover_color", color);
        button.AddThemeColorOverride("font_pressed_color", color);
        button.AddThemeColorOverride("font_hover_pressed_color", color);
        button.AddThemeColorOverride("font_focus_color", color);
    }

    private static Texture2D _uncheckedBox, _checkedBox, _uncheckedBoxDisabled, _checkedBoxDisabled;

    private static Texture2D CheckboxIcon(bool checkedState, bool disabled)
    {
        // Keep a strong outline even when selected or rendered on a light card.
        using var image = Image.CreateEmpty(22, 22, false, Image.Format.Rgba8);
        Color border = new(disabled ? "8d9895" : checkedState ? "16493e" : "526760");
        Color fill = new(disabled ? (checkedState ? "7b8e86" : "eef0ea") : checkedState ? "217461" : "fffdf7");
        for (int y = 2; y < 20; y++)
        for (int x = 2; x < 20; x++)
        {
            bool horizontalEdge = x < 4 || x >= 18;
            bool verticalEdge = y < 4 || y >= 18;
            if ((x == 2 || x == 19) && (y == 2 || y == 19)) continue;
            image.SetPixel(x, y, horizontalEdge || verticalEdge ? border : fill);
        }
        if (checkedState)
        {
            for (int x = 6; x <= 15; x++)
            {
                int y = x < 10 ? x + 5 : 22 - x;
                for (int offset = 0; offset < 3; offset++) image.SetPixel(x, y + offset, Colors.White);
            }
        }
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>浅色面板上的复选框和开关，共用文字颜色与键盘焦点样式。</summary>
    internal static void StyleToggle(Button toggle, Color? ink = null)
    {
        ApplyButtonTextColor(toggle, ink ?? TextPrimary);
        if (toggle is CheckBox checkBox)
        {
            checkBox.AddThemeIconOverride("unchecked", _uncheckedBox ??= CheckboxIcon(false, false));
            checkBox.AddThemeIconOverride("checked", _checkedBox ??= CheckboxIcon(true, false));
            checkBox.AddThemeIconOverride("unchecked_disabled", _uncheckedBoxDisabled ??= CheckboxIcon(false, true));
            checkBox.AddThemeIconOverride("checked_disabled", _checkedBoxDisabled ??= CheckboxIcon(true, true));
            checkBox.AddThemeConstantOverride("h_separation", 8);
        }
        toggle.AddThemeColorOverride("font_disabled_color", TextSecondary);
        var focus = Panel(Colors.Transparent, Accent, 4, 2);
        focus.DrawCenter = false;
        focus.SetExpandMarginAll(2);
        toggle.AddThemeStyleboxOverride("focus", focus);
        toggle.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
    }

    /// <summary>给 Label 应用文字样式</summary>
    public static void ApplyLabel(Label label, int size = 14, Color? color = null)
    {
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color ?? TextPrimary);
    }

    /// <summary>给 Panel 应用面板样式</summary>
    public static void ApplyPanel(Panel panel, Color? bg = null, Color? border = null, int radius = 8, float borderW = 0, int shadowSize = 0)
    {
        // ClipContents crops the outer shadow at the control's rectangular bounds.
        panel.AddThemeStyleboxOverride("panel", Panel(bg, border, radius, borderW, panel.ClipContents ? 0 : shadowSize));
    }

    /// <summary>给 Panel 应用卡片样式</summary>
    public static void ApplyCard(Panel panel, int radius = 10, int shadowSize = 4)
    {
        panel.AddThemeStyleboxOverride("panel", Card(radius, shadowSize));
    }

    /// <summary>给 ProgressBar 应用样式</summary>
    public static void ApplyProgressBar(ProgressBar bar, Color? fill = null, Color? bg = null, int radius = 4, Color? fontColor = null)
    {
        bar.AddThemeStyleboxOverride("background", Panel(bg ?? new Color(0.702f, 0.741f, 0.773f, 0.3f), null, radius));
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
        btn.AddThemeFontSizeOverride("font_size", 13);
        if (primary) { ApplyPrimaryButton(btn); }
        else { ApplyButton(btn); }
        if (onClick != null) btn.Pressed += onClick;
        return btn;
    }

    /// <summary>现代化 OptionButton</summary>
    public static void StyleOptionButton(OptionButton opt)
    {
        opt.AddThemeFontSizeOverride("font_size", 11);
        var n = new StyleBoxFlat
        {
            BgColor = new Color(0.153f, 0.173f, 0.212f),
            CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
        };
        opt.AddThemeStyleboxOverride("normal", n);
        opt.AddThemeColorOverride("font_color", White);
    }

    /// <summary>工具提示面板样式</summary>
    public static void ApplyTooltip(Panel panel)
    {
        panel.AddThemeStyleboxOverride("panel", Panel(new Color(0.97f, 0.96f, 0.94f, 0.95f), new Color(0.357f, 0.498f, 0.800f, 0.35f), 6, 1, 3));
    }
}
