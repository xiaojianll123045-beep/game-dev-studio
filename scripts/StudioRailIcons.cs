using Godot;

public partial class GameManager
{
    private static Color RailImpactColor(string impact) => impact switch
    {
        "good" => new Color("187953"),
        "bad" => new Color("bd4142"),
        "warning" => new Color("a26009"),
        "opportunity" => new Color("6952ac"),
        _ => new Color("526e85")
    };

    private Button CreateRailIcon(RailItem item)
    {
        Color accent = RailImpactColor(item.Impact);
        var button = new Button
        {
            CustomMinimumSize = new(40, 40),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            FocusMode = Control.FocusModeEnum.All,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            AccessibilityName = item.Title,
            AccessibilityDescription = Loc.Tr("rail." + item.Kind) + " · " + Loc.Tr("rail." + item.Impact)
        };

        StyleBoxFlat Tile(float tint, int border = 1)
        {
            var box = new StyleBoxFlat
            {
                BgColor = new Color("fffdf6").Lerp(accent, tint),
                BorderColor = border == 1 ? accent.Lerp(Colors.White, .48f) : accent,
                DrawCenter = tint > 0
            };
            box.SetCornerRadiusAll(8);
            box.SetBorderWidthAll(border);
            return box;
        }
        button.AddThemeStyleboxOverride("normal", Tile(.06f));
        button.AddThemeStyleboxOverride("hover", Tile(.14f, 2));
        button.AddThemeStyleboxOverride("pressed", Tile(.25f, 2));
        button.AddThemeStyleboxOverride("focus", Tile(0, 2));
        Texture2D icon = RailIconTexture(item.Kind);
        button.Draw += () => DrawRailIcon(button, item, accent, icon);

        void Preview()
        {
            if (item.Valid?.Invoke() != false) ShowRailPreview(button, item);
        }
        button.MouseEntered += Preview;
        button.FocusEntered += Preview;
        button.MouseExited += () => DeferHideRailPreview(button);
        button.FocusExited += () => DeferHideRailPreview(button);
        button.Pressed += () =>
        {
            if (item.Valid?.Invoke() == false) return;
            HideRailPreview();
            item.Open();
        };
        if (!item.Decision && item.Dismiss != null)
        {
            button.GuiInput += input =>
            {
                if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }) return;
                button.AcceptEvent();
                if (item.Valid?.Invoke() == false) return;
                HideRailPreview();
                item.Dismiss();
            };
        }
        return button;
    }

    // White masks share one texture per category across all five impact colors.
    private readonly System.Collections.Generic.Dictionary<string, Texture2D> _railIconCache = new();

    private Texture2D RailIconTexture(string kind)
    {
        kind ??= "report";
        if (_railIconCache.TryGetValue(kind, out var texture)) return texture;
        string art = kind switch
        {
            "finance" => "<path d='M3 7L16 2L18 7M21 10V9Q21 7 19 7H5Q3 7 3 9V18Q3 21 6 21H19Q21 21 21 19V17'/>" +
                         "<path d='M22 11H16A3 3 0 0 0 16 17H22Z'/><circle cx='16.5' cy='14' r='.5'/>",
            "talent" => "<circle cx='9' cy='7' r='4'/><path d='M2 21V19C2 12 16 12 16 19V21M19 6V12M16 9H22'/>",
            "market" => "<path d='M3 13L9 7L13 10L21 3M15 3H21V9'/>" +
                        "<path d='M5 20V17M12 20V15M19 20V13' stroke-width='3.5'/>",
            "law" => "<path d='M12 3V21M7 21H17M3 6H21M2 14L5.5 6L9 14A3.5 3.5 0 0 1 2 14Z" +
                     "M15 14L18.5 6L22 14A3.5 3.5 0 0 1 15 14Z'/>",
            "tech" => "<rect x='5' y='5' width='14' height='14' rx='3'/><rect x='9' y='9' width='6' height='6' rx='1'/>" +
                      "<path d='M9 2V5M15 2V5M9 19V22M15 19V22M2 9H5M2 15H5M19 9H22M19 15H22'/>",
            "company" => "<path d='M2 21H22M4 21V4Q4 3 5 3H14V21M14 9H19Q20 9 20 10V21M8 7H10M8 11H10M8 21V16H10V21'/>",
            "advisor" => "<circle cx='12' cy='12' r='10'/><path d='M17 7L14 14L7 17L10 10Z'/>" +
                         "<path d='M17 7L14 14L10 10Z' fill='#fff' stroke='none'/>",
            "report" => "<path d='M5 2H14L20 8V20Q20 22 18 22H6Q4 22 4 20V3Q4 2 5 2ZM14 2V8H20M8 12H16M8 16H14'/>",
            _ => null
        };
        if (art == null) return RailIconTexture("report");
        string svg = "<svg xmlns='http://www.w3.org/2000/svg' width='48' height='48' viewBox='0 0 24 24'>" +
                     $"<g fill='none' stroke='#fff' stroke-width='2' stroke-linecap='round' stroke-linejoin='round'>{art}</g></svg>";
        using var image = new Godot.Image();
        if (image.LoadSvgFromString(svg) != Error.Ok)
            return _railIconCache[kind] = kind == "report" ? null : RailIconTexture("report");
        return _railIconCache[kind] = ImageTexture.CreateFromImage(image);
    }

    private static void DrawRailIcon(Button b, RailItem item, Color accent, Texture2D icon)
    {
        bool rtl = b.IsLayoutRtl();
        bool grouped = item.Count > 1;
        float stripe = rtl ? 35 : 5;
        b.DrawLine(new(stripe, 10), new(stripe, 30), accent, 3, true);
        float side = grouped ? 20 : 24;
        var rect = new Rect2((rtl ? 18 : 22) - side / 2, grouped ? 4 : 8, side, side);
        if (icon != null) b.DrawTextureRect(icon, rect, false, accent);
        if (grouped) DrawRailCount(b, item.Count, rtl, accent);
    }

    private static void DrawRailCount(Button b, int count, bool rtl, Color accent)
    {
        // Seven-segment digits keep the badge independent of fonts and text scaling.
        System.ReadOnlySpan<byte> digits = [0x3f, 0x06, 0x5b, 0x4f, 0x66, 0x6d, 0x7d, 0x07, 0x7f, 0x6f];
        string text = count > 99 ? "99+" : count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        float width = text.Length * 7 + 5;
        float x = rtl ? 2 : 38 - width;
        b.DrawCircle(new(x + 6, 31.5f), 6.5f, accent, true, -1, true);
        if (text.Length > 1)
        {
            b.DrawRect(new Rect2(x + 6, 25, width - 12, 13), accent);
            b.DrawCircle(new(x + width - 6, 31.5f), 6.5f, accent, true, -1, true);
        }
        x += 4;
        foreach (char digit in text)
        {
            void Segment(float dx, float dy, float w, float h) =>
                b.DrawRect(new Rect2(x + dx, 27 + dy, w, h), Colors.White);
            if (digit == '+')
            {
                Segment(0, 4, 5, 1.5f);
                Segment(2, 2, 1.5f, 5);
            }
            else
            {
                int mask = digits[digit - '0'];
                if ((mask & 1) != 0) Segment(0, 0, 5, 1.5f);
                if ((mask & 2) != 0) Segment(3.5f, 0, 1.5f, 5);
                if ((mask & 4) != 0) Segment(3.5f, 4, 1.5f, 5);
                if ((mask & 8) != 0) Segment(0, 7.5f, 5, 1.5f);
                if ((mask & 16) != 0) Segment(0, 4, 1.5f, 5);
                if ((mask & 32) != 0) Segment(0, 0, 1.5f, 5);
                if ((mask & 64) != 0) Segment(0, 4, 5, 1.5f);
            }
            x += 7;
        }
    }
}
