using System.Collections.Generic;
using Godot;

// Shared line icons on a 24-unit grid. Texture colors follow each control state.
internal static class UiIcons
{
    private static readonly Dictionary<(string, Color, int, bool), Texture2D> Cache = new();

    internal static Texture2D Get(string name, Color ink, int raster = -1, bool badge = false)
    {
        int size = raster < 0 ? UiTheme.Metric("icon_size") : raster;
        var key = (name, ink, size, badge);
        if (Cache.TryGetValue(key, out var cached)) return cached;
        string art = name switch
        {
            "close" => "<path d='M6 6l12 12M18 6L6 18'/>",
            "minimize" => "<path d='M5 16h14'/>",
            "plus" => "<path d='M5 12h14M12 5v14'/>",
            "minus" => "<path d='M5 12h14'/>",
            "play" => "<path d='M8 5l11 7-11 7z'/>",
            "down" => "<path d='M5 9l7 7 7-7'/>",
            "up" => "<path d='M5 15l7-7 7 7'/>",
            "folder" => "<path d='M4 7h6l2 2h8v11H4z'/>",
            "text" => "<path d='M6 3h8l4 4v14H6zM14 3v5h4M9 12h6M9 16h6'/>",
            "office" => "<path d='M4 21V9l8-5v17m0-14h8v14M3 21h18M7 12h2m-2 4h2m6-4h2m-2 4h2'/>",
            "dev" => "<path d='M9 7l-5 5 5 5m6-10l5 5-5 5M13 5l-2 14'/>",
            "library" => "<path d='M4 5h4v15H4zM8 5h5v15H8zM13 6l4-1 3 14-4 1z'/>",
            "bank" => "<path d='M3 8l9-5 9 5H3zm3 4v6m6-6v6m6-6v6M3 21h18'/>",
            "people" => "<circle cx='9' cy='8' r='3'/><path d='M3 20v-2a6 6 0 0 1 12 0v2M16 5a3 3 0 1 1 0 6m2 3a5 5 0 0 1 3 5'/>",
            "pc" => "<path d='M3 5h18v13H3zM12 18v3m-4 0h8'/>",
            "trash" => "<path d='M4 7h16M6 7l1 14h10l1-14m-9 0V4h6v3m-5 4v6m4-6v6'/>",
            "disk" => "<path d='M4 4h13l3 3v13H4zM8 4v6h8V4M8 20v-6h8v6'/>",
            "locked" => "<rect x='5' y='10' width='14' height='11' rx='2'/><path d='M8 10V7a4 4 0 0 1 8 0v3m-4 4v3'/>",
            "market" => "<path d='M4 4v16h16M7 16l4-5 3 2 5-7m-4 0h4v4'/>",
            "game" => "<path d='M6 8h12l3 8-3 2-4-3h-4l-4 3-3-2zM7 12h4m-2-2v4m7-2h1'/>",
            "social" => "<path d='M3 5h18v11h-8l-5 5v-5H3zM7 9h10m-10 4h6'/>",
            "search" => "<circle cx='10.5' cy='10.5' r='5.5'/><path d='M15 15l5 5'/>",
            "home" => "<path d='M3 11l9-8 9 8M5 10v10h14V10M10 20v-6h4v6'/>",
            "project" => "<path d='M4 7h5l2 2h9v10H4zM8 14h8'/>",
            "tools" => "<path d='M14 5l5-1-1 5-4 2-8 9-2-2 9-8z'/>",
            "research" => "<path d='M9 3h6M10 3v7l-5 8q-1 3 2 3h10q3 0 2-3l-5-8V3M8 15h8'/>",
            "list" => "<path d='M5 6h14M5 12h14M5 18h14'/>",
            "hardware" => "<path d='M4 5h16v12H4zM12 17v4M8 21h8'/>",
            "checked" => "<rect x='3' y='3' width='18' height='18' rx='3'/><path d='M7 12l3 3 7-7'/>",
            "unchecked" => "<rect x='3' y='3' width='18' height='18' rx='3'/>",
            "mixed" => "<rect x='3' y='3' width='18' height='18' rx='3'/><path d='M7 12h10'/>",
            "radio_checked" => "<circle cx='12' cy='12' r='8'/><circle cx='12' cy='12' r='3'/>",
            "radio_unchecked" => "<circle cx='12' cy='12' r='8'/>",
            "switch_on" => "<rect x='2' y='6' width='20' height='12' rx='6'/><circle cx='16' cy='12' r='3'/>",
            "switch_off" => "<rect x='2' y='6' width='20' height='12' rx='6'/><circle cx='8' cy='12' r='3'/>",
            "knob" => "<circle cx='12' cy='12' r='7'/><circle cx='12' cy='12' r='2'/>",
            "sun" => "<circle cx='12' cy='12' r='4'/><path d='M12 2v3m0 14v3M2 12h3m14 0h3M5 5l2 2m10 10 2 2M5 19l2-2M17 7l2-2'/>",
            "moon" => "<path d='M20 15A9 9 0 0 1 9 4a9 9 0 1 0 11 11z'/>",
            "globe" => "<circle cx='12' cy='12' r='9'/><path d='M3 12h18M12 3q-8 9 0 18 8-9 0-18z'/>",
            "refresh" => "<path d='M20 10a8 8 0 0 0-15-2L4 10m0-5v5h5m-5 4a8 8 0 0 0 15 2l1-2m0 5v-5h-5'/>",
            "idea" => "<path d='M9 17c0-4-4-4-4-8a7 7 0 0 1 14 0c0 4-4 4-4 8zM10 21h4'/>",
            "award" => "<path d='M7 4h10v5a5 5 0 0 1-10 0zM7 6H3q0 6 5 6m9-6h4q0 6-5 6m-4 2v5m-4 1h8'/>",
            "coffee" => "<path d='M4 9h13v5q0 6-6 6h-1q-6 0-6-6zM17 10h2a3 3 0 0 1 0 6h-2M8 3v3m5-3v3'/>",
            "sound" => "<path d='M3 9h5l5-5v16l-5-5H3zM16 9q3 3 0 6m3-9q5 6 0 12'/>",
            "mute" => "<path d='M3 9h5l5-5v16l-5-5H3zM17 10l5 5m-5 0 5-5'/>",
            "alert" => "<path d='M12 3l10 17H2zM12 9v4m0 3v1'/>",
            "pause" => "<path d='M7 5h3v14H7zM14 5h3v14h-3z'/>",
            "stop" => "<rect x='5' y='5' width='14' height='14' rx='2'/>",
            "next" => "<path d='M3 6l8 6-8 6zM12 6l8 6-8 6z'/>",
            "back" => "<path d='M21 6l-8 6 8 6zM12 6l-8 6 8 6z'/>",
            "star" => "<path d='M12 2l3 7 7 1-5 5 1 6-6-3-6 3 1-6-5-5 7-1z'/>",
            "calendar" => "<rect x='3' y='5' width='18' height='16' rx='2'/><path d='M7 3v5m10-5v5M3 11h18M8 15h2m4 0h2'/>",
            "mail" => "<rect x='3' y='5' width='18' height='14' rx='2'/><path d='M4 7l8 6 8-6'/>",
            "scale" => "<path d='M12 3v17m-5 0h10M3 7l9-2 9 2M6 7l-4 8h8zm12 0-4 8h8z'/>",
            "unlocked" => "<rect x='5' y='10' width='14' height='11' rx='2'/><path d='M8 10V7a4 4 0 0 1 8 0m-4 7v3'/>",
            "gear" => "<circle cx='12' cy='12' r='3'/><path d='M10 3h4l1 3 3-1 2 3-2 4 2 4-2 3-3-1-1 3h-4l-1-3-3 1-2-3 2-4-2-4 2-3 3 1z'/>",
            "rocket" => "<path d='M7 13Q12 3 21 3q0 9-10 14zM8 10H4l-2 4h5m7 2v4l-4 2v-5M6 18l-3 3'/><circle cx='15' cy='9' r='1.5'/>",
            "heart" => "<path d='M12 20L4 12C-2 5 8 1 12 7c4-6 14-2 8 5z'/>",
            "pin" => "<path d='M12 22Q5 14 5 9a7 7 0 0 1 14 0q0 5-7 13z'/><circle cx='12' cy='9' r='2'/>",
            "bell" => "<path d='M4 17l2-4V9a6 6 0 0 1 12 0v4l2 4zM10 20q2 2 4 0'/>",
            "edit" => "<path d='M3 21l1-5L17 3l4 4-13 13zM14 6l4 4'/>",
            "clock" => "<circle cx='12' cy='12' r='9'/><path d='M12 7v5l4 2'/>",
            "eye" => "<path d='M2 12Q12-2 22 12 12 26 2 12z'/><circle cx='12' cy='12' r='3'/>",
            _ => throw new System.ArgumentOutOfRangeException(nameof(name), name, null)
        };
        using var image = new Image();
        var stroke = UiTheme.Metric("icon_stroke");
        string background = badge ? $"<rect x='0.5' y='0.5' width='23' height='23' rx='4' fill='#{UiTheme.Color("paper").ToHtml(false)}' stroke='#{UiTheme.Color("rule").ToHtml(false)}'/>" : "";
        string transform = badge ? " transform='translate(3 3) scale(.75)'" : "";
        var result = image.LoadSvgFromString($"<svg xmlns='http://www.w3.org/2000/svg' width='{size}' height='{size}' viewBox='0 0 24 24'>{background}<g{transform} fill='none' stroke='#{ink.ToHtml(false)}' stroke-width='{stroke}' stroke-linecap='round' stroke-linejoin='round'>{art}</g></svg>");
        if (result != Error.Ok) throw new System.InvalidOperationException($"UI icon {name}: {result}");
        var texture = ImageTexture.CreateFromImage(image);
        Cache.Add(key, texture);
        return texture;
    }

    internal static Texture2D File(string symbol) => Get(symbol switch
    {
        "folder" or "text" or "office" or "dev" or "project" or "library" or "bank" or "people" or
        "pc" or "trash" or "disk" or "locked" or "market" or "tools" or "game" or "social" => symbol,
        _ => "folder"
    }, UiTheme.Color("ink"), UiTheme.Metric("desktop_icon_size"), badge: true);

    internal static void ForButton(Button button, string icon, string caption = null)
    {
        button.Icon = Get(icon, Colors.White);
        button.SetMeta("ui_line_icon", true);
        button.Text = caption ?? "";
        button.AddThemeConstantOverride("icon_max_width", UiTheme.Metric("icon_size"));
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "focus", "disabled" })
        {
            string suffix = state == "normal" ? "" : "_" + state;
            string font = state == "normal" ? "font_color" : $"font{suffix}_color";
            button.AddThemeColorOverride($"icon{suffix}_color", button.GetThemeColor(font));
        }
    }

    internal static void Ink(Button button, Color ink)
    {
        foreach (string suffix in new[] { "", "_hover", "_pressed", "_hover_pressed", "_focus" })
            button.AddThemeColorOverride($"icon{suffix}_color", ink);
    }

    internal static void Toggle(Button button, Color ink)
    {
        string type = button.GetClass();
        foreach (var key in ThemeDB.GetDefaultTheme().GetIconList(type))
            if (ToggleTexture(type, key, ink) is Texture2D icon) button.AddThemeIconOverride(key, icon);
    }

    private static Texture2D ToggleTexture(string type, string key, Color ink)
    {
        if (key.Contains("disabled")) ink = UiTheme.Color("muted");
        bool checkedState = !key.Contains("unchecked");
        if (type == "CheckButton")
        {
            if (!key.StartsWith("checked") && !key.StartsWith("unchecked")) return null;
            bool knobRight = checkedState != key.Contains("mirrored");
            return Get(knobRight ? "switch_on" : "switch_off", ink);
        }
        if (key.StartsWith("radio")) return Get(checkedState ? "radio_checked" : "radio_unchecked", ink);
        if (key.StartsWith("indeterminate")) return Get("mixed", ink);
        if (key.StartsWith("checked") || key.StartsWith("unchecked")) return Get(checkedState ? "checked" : "unchecked", ink);
        return null;
    }

    internal static void Install(Godot.Theme theme)
    {
        var ink = UiTheme.Color("ink");
        foreach (var type in new[] { "CheckBox", "CheckButton", "PopupMenu" })
            foreach (var key in ThemeDB.GetDefaultTheme().GetIconList(type))
                if (ToggleTexture(type, key, ink) is Texture2D icon) theme.SetIcon(key, type, icon);
        theme.SetIcon("arrow", "OptionButton", Get("down", ink));
        foreach (var type in new[] { "HSlider", "VSlider" })
        {
            theme.SetIcon("grabber", type, Get("knob", UiTheme.Color("accent")));
            theme.SetIcon("grabber_highlight", type, Get("knob", ink));
            theme.SetIcon("grabber_disabled", type, Get("knob", UiTheme.Color("muted")));
        }
    }
}
