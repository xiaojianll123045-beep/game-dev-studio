using System;
using System.Collections.Generic;
using Godot;

internal static class UiTheme
{
    private const string DefaultPath = "res://assets/ui/themes/B_fieldnotes.tres";
    private const string Roles = "Fieldnotes";
    private const string ThemeRoots = "studio_ui_theme_roots";
    private static Godot.Theme _profile;
    private static readonly Dictionary<string, Godot.Theme> LocaleThemes = new();
    private static readonly Dictionary<string, FontFile> Fonts = new();
    // Keep locale and bundled glyphs first. Each SystemFont selects just one installed family.
    private static readonly Lazy<Font[]> SymbolFaces = new(() =>
    {
        var faces = new List<Font>();
        var installed = OS.GetSystemFonts();
        foreach (string family in new[] { "Segoe UI Symbol", "Segoe UI Emoji", "Cambria Math", "Noto Sans Symbols", "Noto Color Emoji", "Apple Symbols", "Apple Color Emoji" })
            if (Array.IndexOf(installed, family) >= 0)
                faces.Add(new SystemFont { FontNames = new[] { family }, AllowSystemFallback = false });
        return faces.ToArray();
    });

    internal static Godot.Theme Profile => _profile ??= GD.Load<Godot.Theme>(
        ProjectSettings.GetSetting("interface/theme_profile", DefaultPath).AsString())
        ?? GD.Load<Godot.Theme>(DefaultPath) ?? throw new InvalidOperationException($"Missing UI theme at {DefaultPath}");
    internal static Color Color(StringName role) => Profile.GetColor(role, Roles);
    internal static int Metric(StringName role) => Profile.GetConstant(role, Roles);
    internal static int Size(StringName role) => Profile.GetFontSize(role, Roles);
    internal static Font Body => Current.DefaultFont;
    internal static Font Heading => Current.GetFont("font", "UiHeading");

    internal static Godot.Theme Current
    {
        get
        {
            var language = Loc.CurrentLangCode;
            if (!LocaleThemes.TryGetValue(language, out var theme))
                LocaleThemes.Add(language, theme = Build(language));
            return theme;
        }
    }

    internal static void Attach(Window window)
    {
        window.SetMeta("studio_ui_theme", true);
        window.Theme = Current;
        var tree = window.GetTree();
        if (tree.HasMeta(ThemeRoots)) return;
        tree.SetMeta(ThemeRoots, true);
        tree.Root.CallDeferred(Node.MethodName.AddChild, new TermHover { Name = "TermHover" });
        tree.NodeAdded += AttachThemeRoot;
        foreach (var node in window.FindChildren("*", "Control", owned: false)) AttachThemeRoot(node);
        foreach (var node in window.FindChildren("*", "Window", owned: false)) AttachThemeRoot(node);
    }

    // A Node or CanvasLayer between two Controls interrupts Godot's theme inheritance.
    private static void AttachThemeRoot(Node node)
    {
        UiPictograms.Attach(node);
        // Pointer focus otherwise leaves the focus ring over subsequent hover states.
        // Defer until BaseButton has finished dispatching the release and Pressed.
        if (node is Button button && !button.HasMeta("studio_pointer_focus"))
        {
            button.SetMeta("studio_pointer_focus", true);
            button.GuiInput += input => {
                if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } &&
                    !button.ToggleMode && button.HasFocus())
                    Callable.From(() => {
                        // Pressed may have rebuilt the view and detached this button.
                        if (GodotObject.IsInstanceValid(button) && button.IsInsideTree() &&
                            !button.IsQueuedForDeletion() && button.HasFocus()) button.ReleaseFocus();
                    }).CallDeferred();
            };
        }
        switch (node)
        {
            case Control control when control.Theme == null && control.GetParent() is not (Control or Window):
                control.Theme = Current;
                break;
            case AcceptDialog dialog when dialog.Theme == null:
                dialog.Theme = Current;
                if (dialog is ConfirmationDialog && dialog.GetOkButton().ThemeTypeVariation.IsEmpty)
                    dialog.GetOkButton().ThemeTypeVariation = "UiPrimaryButton";
                dialog.AboutToPopup += () => StyleFieldCaptions(dialog);
                break;
            default:
                return;
        }
        node.AddToGroup(ThemeRoots);
    }

    private static void StyleFieldCaptions(AcceptDialog dialog)
    {
        foreach (var node in dialog.FindChildren("*", "VBoxContainer", owned: false))
        {
            for (int i = 1; i < node.GetChildCount(); i++)
            {
                if (node.GetChild(i) is not Control field || node.GetChild(i - 1) is not Label caption) continue;
                if (caption.Text.Length > 0 && field.AccessibilityName == caption.Text && caption.ThemeTypeVariation.IsEmpty)
                    caption.ThemeTypeVariation = "UiFieldCaption";
            }
        }
    }

    internal static void RefreshLanguage(Window window)
    {
        if (!window.HasMeta("studio_ui_theme")) return;
        var previous = window.Theme;
        window.Theme = Current;
        foreach (var node in window.GetTree().GetNodesInGroup(ThemeRoots))
        {
            if (node is Control control && control.Theme == previous) control.Theme = Current;
            else if (node is Window dialog && dialog.Theme == previous) dialog.Theme = Current;
        }
    }

    private static FontFile FontAsset(string name)
    {
        if (!Fonts.TryGetValue(name, out var font))
        {
            font = GD.Load<FontFile>($"res://assets/ui/fonts/{name}.ttf")
                ?? throw new InvalidOperationException($"Missing UI font {name}");
            font.AllowSystemFallback = false;
            Fonts.Add(name, font);
        }
        return font;
    }

    private static Godot.Theme Build(string language)
    {
        var theme = (Godot.Theme)Profile.Duplicate();
        var localFace = language switch
        {
            "ja" or "meow_ja" => "NotoSansCJKJP",
            "ko" => "NotoSansCJKKR",
            "zh_TW" or "lzh" => "NotoSansCJKTC",
            "ar" => "NotoSansArabic",
            "th" => "NotoSansThai",
            _ => "NotoSansCJKSC"
        };
        long weightAxis = TextServerManager.GetPrimaryInterface().NameToTag("wght");
        var fallbackFaces = new Dictionary<(string, float), Font>();
        FontVariation Weighted(string name, float weight) => new() { BaseFont = FontAsset(name),
            VariationOpentype = new Godot.Collections.Dictionary { [weightAxis] = weight } };
        FontVariation Face(string baseFace, float weight)
        {
            var fallbacks = new Godot.Collections.Array<Font>();
            foreach (string name in new[] { localFace, "NotoSansCJKSC", "NotoSansSymbols2" })
            {
                if (name == baseFace) continue;
                if (!fallbackFaces.TryGetValue((name, weight), out var fallback))
                    fallbackFaces[(name, weight)] = fallback = name == "NotoSansSymbols2" ? FontAsset(name) : Weighted(name, weight);
                if (!fallbacks.Contains(fallback)) fallbacks.Add(fallback);
            }
            var face = Weighted(baseFace, weight);
            foreach (var symbols in SymbolFaces.Value) fallbacks.Add(symbols);
            face.Fallbacks = fallbacks;
            return face;
        }
        theme.DefaultFont = Face("NotoSans", 400);
        var heading = Face("NotoSerif", 550);
        theme.SetFont("font", "UiHeading", heading);
        theme.SetTypeVariation("UiFieldCaption", "Label");
        theme.SetFont("font", "UiFieldCaption", Face("NotoSans", 500));
        theme.SetFont("title_font", "Window", heading);
        theme.SetFontSize("title_font_size", "Window", Size("section"));
        theme.SetFont("bold_font", "RichTextLabel", Face("NotoSans", 650));
        theme.SetFont("normal_font", "RichTextLabel", theme.DefaultFont);
        theme.SetFont("italics_font", "RichTextLabel", Face("NotoSansItalic", 400));
        theme.SetFont("bold_italics_font", "RichTextLabel", Face("NotoSansItalic", 650));
        theme.SetFont("mono_font", "RichTextLabel", Face("NotoSansMono", 400));
        UiIcons.Install(theme);
        InstallControls(theme);
        return theme;
    }

    private static void InstallControls(Godot.Theme theme)
    {
        var dialog = Box("panel", "AcceptDialog");
        dialog.ContentMarginLeft = dialog.ContentMarginRight = Metric("window_inset");
        dialog.ContentMarginTop = dialog.ContentMarginBottom = Metric("pad_card_y");
        theme.SetStylebox("panel", "AcceptDialog", dialog);
        theme.SetConstant("buttons_separation", "AcceptDialog", Metric("action_gap_x"));

        // Use neutral arrow masks: OptionButton and SpinBox tint them for each draw state.
        theme.SetIcon("arrow", "OptionButton", UiIcons.Get("down", Colors.White));
        var entry = Box("normal", "LineEdit");
        entry.BgColor = Color("paper");
        entry.BorderWidthBottom = Metric("focus_width");
        entry.SetCornerRadiusAll(Metric("radius_small"));
        theme.SetStylebox("normal", "LineEdit", entry);
        foreach (var direction in new[] { "up", "down" })
        {
            var arrow = UiIcons.Get(direction, Colors.White, Size("action"));
            foreach (var suffix in new[] { "", "_hover", "_pressed", "_disabled" })
                theme.SetIcon(direction + suffix, "SpinBox", arrow);
        }
        theme.SetTypeVariation("SpinBoxInnerLineEdit", "LineEdit");
        foreach (var state in new[] { "normal", "read_only", "focus" })
            theme.SetStylebox(state, "SpinBoxInnerLineEdit", theme.GetStylebox(state, "LineEdit"));

        foreach (string variant in new[] { "Button", "UiPrimaryButton", "UiDarkButton", "UiDangerButton", "OptionButton" })
        {
            foreach (var state in ButtonStates)
            {
                var box = ButtonBox(state, variant);
                theme.SetStylebox(state, variant, box);
                if (variant == "OptionButton" && state != "focus") theme.SetStylebox(state + "_mirrored", variant, box);
            }
        }
        foreach (var type in new[] { "CheckBox", "CheckButton" })
        {
            // Opaque backing keeps an unstyled toggle legible on both paper and dark parent panels.
            foreach (var state in ButtonStates)
            {
                if (state == "focus") continue;
                var box = ButtonBox(state, "Button");
                box.ContentMarginLeft = box.ContentMarginRight = Metric("pad_input_y");
                box.ContentMarginTop = box.ContentMarginBottom = Metric("gap_tight");
                theme.SetStylebox(state, type, box);
            }
        }
    }

    private static readonly string[] ButtonStates = { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" };

    private static StyleBoxFlat ButtonBox(string state, string variant)
    {
        if (state == "focus") return Box(state, variant == "UiPrimaryButton" ? "UiDarkButton" : variant);
        var box = Box(state, variant);
        box.SetCornerRadiusAll(Metric("radius_small"));
        box.SetBorderWidthAll(Metric("hairline"));
        box.BorderColor = state switch
        {
            "disabled" => Color("rule"),
            "hover" or "pressed" or "hover_pressed" => Color(variant == "UiDarkButton" ? "on_accent" : "ink"),
            _ => Color(variant == "UiPrimaryButton" ? "primary_pressed" : "rule")
        };
        if ((variant is "Button" or "OptionButton") && state == "normal") box.BgColor = Color("paper");
        if (state is "pressed" or "hover_pressed") box.BorderWidthBottom = Metric("focus_width");
        return box;
    }

    // Read and copy a box before callers adjust margins or corners on one control.
    internal static StyleBoxFlat Box(StringName state, StringName type) =>
        (StyleBoxFlat)Profile.GetStylebox(state, type).Duplicate();

    internal static void Button(Button button, string variant, int radius = -1)
    {
        foreach (var state in ButtonStates)
        {
            var box = (StyleBoxFlat)Current.GetStylebox(state, variant).Duplicate();
            if (radius >= 0) box.SetCornerRadiusAll(radius);
            button.AddThemeStyleboxOverride(state, box);
            if (button is OptionButton && state != "focus") button.AddThemeStyleboxOverride(state + "_mirrored", box);
        }
        global::Theme.ApplyButtonTextColor(button, Profile.GetColor("font_color", variant));
        button.AddThemeColorOverride("font_disabled_color", Color("muted"));
        if (button.HasMeta("ui_line_icon")) button.AddThemeColorOverride("icon_disabled_color", Color("muted"));
        button.AddThemeConstantOverride("icon_max_width", Metric("icon_size"));
    }
}
