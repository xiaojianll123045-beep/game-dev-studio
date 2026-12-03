using Godot;
using System;
using System.Collections.Generic;

// Paint at the same 480 × 270 design resolution as the vacation film.
internal partial class PixelFrame : Control
{
    internal const int Width = 480, Height = 270;
    private static readonly Dictionary<string, Color> Palette = new();
    internal string EndingId;
    internal double Age;
    private const string Ink = "101624", BlueBlack = "191f34", Indigo = "293653", Slate = "43536a",
        Amber = "efaa62", Light = "ffe4a8", Teal = "6db7a6", Sage = "87a998", Copper = "a15f50",
        Walnut = "623e3c", Cream = "f2d9ba", Paper = "c7ae8f", Rose = "be7078", Lilac = "827ca9";
    private bool Closing => Age >= 8;
    private float After(float time, float length) => Mathf.SmoothStep(0, 1, (float)Math.Clamp((Age - time) / length, 0, 1));

    public override void _Draw()
    {
        float scale = Mathf.Min(Size.X / Width, Size.Y / Height);
        if (scale <= 0) return;
        DrawSetTransform(((Size - new Vector2(Width, Height) * scale) / 2).Round(), 0, Vector2.One * scale);
        switch (EndingId)
        {
            case VictoryManager.FranchiseIndependent: FranchiseWall(); break;
            case VictoryManager.FranchiseMedia: FranchisePremiere(); break;
            case VictoryManager.FranchiseReturn: FranchiseHomecoming(); break;
            case VictoryManager.Comeback: LastLight(); break;
            case VictoryManager.Bankruptcy: ClosedStudio(); break;
            case VictoryManager.EmptyOffice: EmptyOffice(); break;
            case VictoryManager.Research: OpenSource(); break;
            case VictoryManager.Publisher: PublisherStage(); break;
            case VictoryManager.Takeover: Boardroom(); break;
            case VictoryManager.Hosting: ServerNight(); break;
            case "ending_hall_of_fame": HallOfFame(); break;
            case "ending_industry_giant": MarketTower(); break;
            case "ending_tech_pioneer": PrototypeLab(); break;
            case "ending_100m_copies": Fulfillment(); break;
            case "ending_legendary_studio": ReleaseWall(); break;
            case "ending_eternal": FirstKey(); break;
        }
        Edge();
    }

    private static Color ColorOf(string hex)
    {
        if (!Palette.TryGetValue(hex, out var color)) Palette[hex] = color = new Color(hex);
        return color;
    }

    private void Box(float x, float y, float w, float h, string color) => Box(x, y, w, h, ColorOf(color));
    private void Box(float x, float y, float w, float h, Color color)
    {
        if (w > 0 && h > 0) DrawRect(new Rect2(Mathf.Round(x), Mathf.Round(y), Mathf.Round(w), Mathf.Round(h)), color);
    }
    private void Poly(string color, params (int X, int Y)[] vertices) => Poly(ColorOf(color), vertices);
    private void Poly(Color color, params (int X, int Y)[] vertices)
    {
        var points = new Vector2[vertices.Length];
        for (int i = 0; i < vertices.Length; i++) points[i] = new Vector2(vertices[i].X, vertices[i].Y);
        DrawColoredPolygon(points, color);
    }
    private void Line(int x1, int y1, int x2, int y2, string color, float width = 1) =>
        DrawLine(new Vector2(x1, y1), new Vector2(x2, y2), ColorOf(color), width, false);

    private static int Seed(int x, int salt, int limit)
    {
        uint n = unchecked((uint)(x + salt * 373) * 2654435761u);
        return (int)((n ^ (n >> 13)) % (uint)limit);
    }

    private void Bands(int x, int y, int w, int h, string top, string bottom)
    {
        var start = ColorOf(top);
        var end = ColorOf(bottom);
        for (int row = 0; row < h; row += 3)
            Box(x, y + row, w, Math.Min(3, h - row), start.Lerp(end, (float)row / h));
    }

    private void Edge()
    {
        var shade = ColorOf(Ink);
        for (int i = 0; i < 6; i++)
        {
            var step = new Color(shade, .26f * (1 - i / 6f));
            Box(i, i, Width - 2 * i, 1, step);
            Box(i, Height - 1 - i, Width - 2 * i, 1, step);
            Box(i, i, 1, Height - 2 * i, step);
            Box(Width - 1 - i, i, 1, Height - 2 * i, step);
        }
    }

    private void Specks(int x, int y, int w, int h, int count, int seed, Color tint, bool moving = false)
    {
        int drift = moving ? (int)(Age * 4) : 0;
        for (int i = 0; i < count; i++)
        {
            int dx = (Seed(i, seed, w) + drift) % w;
            int dy = (Seed(i, seed + 21, h) + drift / (2 + i % 3)) % h;
            Box(x + dx, y + dy, i % 11 == 0 ? 3 : 1, 1, tint);
        }
    }

    private void Glint(int x, int y, int size, string color)
    {
        Box(x - size, y, size * 2 + 1, 1, color);
        Box(x, y - size, 1, size * 2 + 1, color);
    }

    private void Skyline(int x, int y, int w, int h, bool sunset, bool rain = false)
    {
        string sky = sunset ? "57465d" : "172741", glow = sunset ? "eeb277" : "425e72";
        Bands(x, y, w, h, sky, glow);
        if (sunset)
        {
            int sx = x + w * 3 / 4, sy = y + h / 2;
            for (int r = 24; r >= 14; r -= 5)
                DrawCircle(new Vector2(sx, sy), r, ColorOf(r > 14 ? "ffc187" : "fff1b0").Lerp(ColorOf("d78b72"), (r - 14) / 25f));
        }
        for (int n = 0; n < 17; n++)
        {
            int cloudX = x + Seed(n, 22, w - 22), cloudY = y + Seed(n, 19, h / 2);
            int length = Math.Min(6 + Seed(n, 23, 50), x + w - cloudX);
            Box(cloudX, cloudY, length, 1 + n % 2, sunset ? "aa7180" : "33485d");
            Box(cloudX + 2, cloudY + 2, Math.Max(1, length - 6), 1, sunset ? "df9d83" : "455e70");
        }
        // The distant blocks sit behind the readable skyline and twilight between windows.
        for (int i = 0, offset = 0; offset < w; i++)
        {
            int blockWidth = Math.Min(w - offset, 5 + Seed(i, 81, 13));
            int blockHeight = h / 3 + Seed(i, 72, h / 4);
            Box(x + offset, y + h - blockHeight, blockWidth - 1, blockHeight, sunset ? "a47e85" : "3a4f67");
            if (i % 3 == 2) Box(x + offset + 1, y + h - blockHeight + 5, 3, 1, sunset ? "ca9d8a" : "6a8290");
            offset += blockWidth;
        }
        for (int i = 0, dx = 0; dx < w; i++)
        {
            int bw = Math.Min(w - dx, 8 + Seed(i, 5, 17));
            int bh = h / 5 + Seed(i, 11, h / 3);
            int bx = x + dx, by = y + h - bh;
            Box(bx, by, bw, bh, sunset ? "675369" : "263951");
            Box(bx + 1, by, bw - 3, 1, sunset ? "97727a" : "52667c");
            if (i % 4 == 0) Box(bx + bw / 2, by - 5, 1, 5, "635571");
            for (int col = 3; col < bw - 2; col += 4)
                for (int row = 4; row < bh; row += 6)
                    if (Seed(i * 41 + row + col, 71, 8) < 3)
                        Box(bx + col, by + row, 2, 2, sunset ? "ceae88" : (i % 3 == 0 ? "d49874" : "758c9b"));
            dx += bw + 2;
        }
        // Tiny lights follow a street between the buildings instead of switching at random.
        int traffic = (int)(Age * 13);
        for (int i = 0; i < 7; i++)
        {
            int px = (Seed(i, 30, w) + (i % 2 == 0 ? traffic : 2 * w - traffic)) % w;
            Box(x + px, y + h - 4 - i % 3, Math.Min(3, w - px), 1, i % 2 == 0 ? Amber : "d9918c");
        }
        if (rain)
        {
            int fall = (int)(Age * 51);
            for (int i = 0; i < 140; i++)
            {
                int px = x + 2 + (Seed(i, 83, w - 5) + fall / 5) % (w - 5);
                int py = y + (Seed(i, 46, h - 5) + fall * (i % 2 + 1)) % (h - 5);
                Line(px, py, px - 1, py + 3 + i % 3, i % 8 == 0 ? "7e8d9d" : "4a6277");
            }
        }
    }

    private void Window(int x, int y, int w, int h, int panes, bool sunset, bool rain = false)
    {
        Box(x - 5, y - 6, w + 10, h + 16, Ink);
        Skyline(x, y, w, h, sunset, rain);
        for (int pane = 1; pane < panes; pane++)
        {
            int mullion = x + pane * w / panes;
            Box(mullion - 1, y, 3, h, BlueBlack);
            Box(mullion + 2, y, 1, h, Slate);
        }
        Box(x, y + h * 3 / 4, w, 2, BlueBlack);
        for (int i = 0; i < panes; i++)
        {
            int bx = x + i * w / panes, paneWidth = w / panes;
            Poly(new Color(ColorOf("c4c7b7"), .09f), (bx + 3, y), (bx + 13, y), (bx + paneWidth - 4, y + h / 2), (bx + paneWidth - 4, y + h / 2 + 9));
        }
        Box(x - 7, y + h, w + 14, 3, sunset ? "a36956" : Slate);
        Box(x - 6, y + h + 3, w + 12, 5, sunset ? Walnut : BlueBlack);
    }

    private void Room(string top, string bottom, string floor, int horizon, int vanish = 244, bool wood = true)
    {
        Bands(0, 0, Width, horizon, top, bottom);
        Box(0, horizon - 12, Width, 2, new Color(ColorOf(Slate), .45f));
        Box(0, horizon - 3, Width, 4, Ink);
        Bands(0, horizon + 1, Width, Height - horizon - 1, floor, Ink);
        var line = new Color(ColorOf(wood ? Copper : Slate), .34f);
        for (int dy = 4; dy < Height - horizon; dy = Math.Max(dy + 3, (int)(dy * 1.4f)))
            Box(0, horizon + dy, Width, 1, line);
        for (int end = -250; end < Width + 270; end += wood ? 28 : 66)
            DrawLine(new Vector2(vanish + (end - vanish) * .11f, horizon + 1), new Vector2(end, Height), line, 1, false);
    }

    private void Desk(int x, int y, int w, int depth, string wood = Walnut)
    {
        Box(x + 4, y + depth + 3, 6, 35, Ink);
        Box(x + w - 9, y + depth + 3, 6, 35, Ink);
        Poly(wood, (x, y + depth), (x + 16, y), (x + w - 5, y), (x + w + 12, y + depth));
        Box(x, y + depth, w + 12, 3, Copper);
        Box(x + 1, y + depth + 3, w + 10, 6, "4a3035");
        for (int j = 0; j < 8; j++) Box(x + 20 + Seed(j, 52, w - 26), y + 3 + Seed(j, 53, Math.Max(depth - 3, 1)), 6 + j % 4, 1, new Color(ColorOf(Amber), .22f));
    }

    private void Books(int x, int y, int count, int seed)
    {
        string[] bindings = ["96585d", "544d71", "497170", "af7c60", "728696", "563c48"];
        for (int i = 0; i < count; i++)
        {
            int w = 3 + Seed(i, seed + 5, 5), h = 9 + Seed(i, seed, 14);
            Box(x, y - h, w + 1, h, Ink);
            Box(x, y - h, w, h, bindings[Seed(i, seed + 11, bindings.Length)]);
            Box(x + 1, y - h + 3, w - 2, 1, Paper);
            if (i % 3 == 1) Box(x + 1, y - 4, w - 2, 2, Walnut);
            x += w + 2;
        }
    }

    private void Plant(int x, int y, int size, bool silhouette = false)
    {
        var stem = silhouette ? BlueBlack : "35584e";
        for (int i = 0; i < 12; i++)
        {
            int dx = (Seed(i, 23, size * 2) - size), dy = size / 2 + Seed(i, 45, size);
            Line(x, y - 9, x + dx, y - dy, stem, 1);
            int leafX = x + dx, leafY = y - dy;
            Poly(silhouette ? BlueBlack : (i % 3 == 0 ? Sage : "527d67"),
                (leafX - 5, leafY - 1), (leafX - 1, leafY - 4), (leafX + 5, leafY - 3),
                (leafX + 2, leafY + 2), (leafX - 2, leafY + 3));
        }
        Poly(silhouette ? Ink : Copper, (x - 9, y - 9), (x + 9, y - 9), (x + 6, y), (x - 6, y));
        Box(x - 10, y - 10, 20, 2, silhouette ? BlueBlack : "c28b71");
    }

    private void PaperStack(int x, int y, int w, bool envelope = false)
    {
        Poly("422c37", (x, y + 5), (x + 6, y), (x + w, y + 1), (x + w + 1, y + 8), (x + 1, y + 9));
        Poly(Cream, (x, y + 5), (x + 5, y), (x + w, y), (x + w, y + 6));
        if (envelope)
        {
            Line(x + 5, y, x + w / 2, y + 4, "ae8473");
            Line(x + w / 2, y + 4, x + w - 2, y + 1, "ae8473");
            Box(x + w / 2, y + 3, 3, 2, Rose);
        }
        else
        {
            Box(x + 7, y + 2, w / 2, 1, "ad9687");
            Box(x + 5, y + 4, w / 3, 1, "ad9687");
        }
    }

    private void Lamp(int x, int y, bool on, bool hanging = false)
    {
        if (hanging) Box(x - 1, 0, 2, y + 1, Ink);
        else
        {
            Line(x + 4, y, x + 14, y + 19, Ink, 4);
            Line(x + 14, y + 19, x + 9, y + 35, Copper, 3);
            Box(x + 2, y + 35, 16, 3, Ink);
        }
        Poly(Ink, (x - 8, y - 2), (x + 8, y - 2), (x + 17, y + 8), (x - 17, y + 8));
        Poly(on ? Copper : Slate, (x - 7, y - 1), (x + 5, y - 1), (x + 11, y + 7), (x - 14, y + 7));
        Box(x - 13, y + 7, 26, 2, on ? Light : BlueBlack);
        if (on)
        {
            Poly(new Color(ColorOf(Amber), .13f), (x - 12, y + 9), (x + 12, y + 9), (x + 43, y + 57), (x - 43, y + 57));
            Poly(new Color(ColorOf(Light), .11f), (x - 5, y + 9), (x + 5, y + 9), (x + 26, y + 52), (x - 26, y + 52));
        }
    }

    private void Screen(int x, int y, int w, int h, string trim, int pattern, bool lit = true)
    {
        Poly(Ink, (x - 3, y + 2), (x + 2, y - 4), (x + w + 2, y - 4), (x + w + 8, y), (x + w + 8, y + h + 2), (x + w + 2, y + h + 6), (x - 1, y + h + 6));
        Box(x - 1, y, w + 4, h + 3, trim);
        Box(x + 2, y + 2, w - 2, h - 1, "111d2a");
        Box(x + w / 2 - 2, y + h + 5, 5, 8, Ink);
        Box(x + w / 2 - 9, y + h + 12, 19, 2, trim);
        if (!lit) return;
        Bands(x + 3, y + 3, w - 4, h - 3, "203748", "294451");
        Box(x + 4, y + 4, w - 7, 3, "4e6877");
        Box(x + w + 1, y + h, 1, 1, Teal);
        if (pattern == 0)
        {
            for (int row = 9, i = 0; row < h - 2; row += 3, i++)
            {
                int width = 5 + Seed(i, 42, w - 16);
                Box(x + 6, y + row, width, 1, i % 3 == 0 ? Amber : Teal);
                if (i % 3 == 1) Box(x + 9, y + row + 1, width / 3, 1, "547992");
            }
        }
        else if (pattern == 1)
        {
            for (int i = 0; i < 12; i++)
            {
                int bar = 3 + Seed(i, 19, Math.Max(5, h - 14));
                Box(x + 5 + i * (w - 7) / 12, y + h - 2 - bar, Math.Max(1, (w - 7) / 12 - 1), bar, i % 4 == 0 ? Amber : "57968e");
            }
        }
        else
        {
            for (int i = 0; i < 23; i++)
            {
                int px = x + 5 + Seed(i, 53, w - 10), py = y + 9 + Seed(i, 17, h - 11);
                Box(px, py, i % 5 == 0 ? 3 : 1, 1, i % 3 == 0 ? Amber : Teal);
            }
        }
    }

    private void Person(int x, int feet, int scale, string clothes, string skin, string hair, int facing = 0, bool arm = false, int stride = 0)
    {
        // Character coordinates share a pivot at the ground for seated and walking compositions.
        int X(int value) => x + value * scale;
        int Y(int value) => feet + value * scale;
        void Pixel(int px, int py, int w, int h, string c) => Box(X(px), Y(py), w * scale, h * scale, c);
        void Shape(string c, params (int X, int Y)[] points)
        {
            for (int i = 0; i < points.Length; i++) points[i] = (X(points[i].X), Y(points[i].Y));
            Poly(c, points);
        }
        Shape("141a29", (-14, -1), (10, -1), (15, 2), (-10, 3));
        Shape(BlueBlack, (-8, -23), (8, -23), (8 + stride, -2), (2 + stride, -2), (0, -16), (-3, -4), (-8 - stride, -4));
        Pixel(-9 - stride, -5, 7, 3, Slate);
        Pixel(-11 - stride, -3, 9, 3, Ink);
        Pixel(2 + stride, -2, 9, 2, Ink);
        Shape(Ink, (-7, -42), (6, -42), (13, -35), (10, -22), (-10, -22), (-13, -35));
        Shape(clothes, (-7, -41), (6, -41), (11, -35), (9, -23), (-9, -23), (-11, -35));
        Pixel(-6, -37, 2, 12, new Color(ColorOf(Cream), .17f).ToHtml());
        Pixel(-5, -25, 13, 2, new Color(ColorOf(Ink), .32f).ToHtml());
        Pixel(-4, -45, 8, 6, skin);
        Shape(hair, (-7, -55), (-3, -58), (5, -57), (8, -54), (8, -44), (-6, -44), (-8, -47));
        if (facing != 0)
        {
            int direction = Math.Sign(facing);
            Pixel(direction > 0 ? -3 : -7, -52, 10, 8, skin);
            Pixel(direction > 0 ? 6 : -8, -49, 2, 3, skin);
            Pixel(direction > 0 ? 3 : -5, -50, 1, 1, Ink);
            Pixel(-5, -53, 9, 2, hair);
            Pixel(direction > 0 ? -4 : 3, -48, 2, 2, Copper);
        }
        else Pixel(-6, -48, 2, 3, skin);
        Shape(clothes, (-10, -37), (-6, -35), (-9, -28), (-12, -26), (-14, -28));
        Pixel(-13, -28, 3, 3, skin);
        if (arm)
        {
            Shape(clothes, (7, -39), (10, -35), (16, -37), (22, -43), (24, -40), (17, -31), (10, -31));
            Pixel(22, -44, 4, 4, skin);
        }
        else
        {
            Shape(clothes, (7, -39), (11, -36), (14, -26), (10, -24), (7, -29));
            Pixel(11, -26, 3, 3, skin);
        }
    }
}
