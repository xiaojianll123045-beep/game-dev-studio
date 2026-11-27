using Godot;
using System;

internal partial class PixelFrame
{
    private void HallOfFame()
    {
        Room("443248", "7b5664", "80615c", 168, 245);
        Box(0, 20, Width, 5, "a97a77");
        Box(0, 28, Width, 4, "593850");
        Box(185, 36, 108, 125, "493349");
        Box(188, 38, 101, 123, "6b4855");
        Box(196, 48, 85, 110, "432f45");
        Box(234, 48, 4, 110, "8b5b61");
        for (int x = 11; x < Width; x += 154)
        {
            Box(x, 27, 15, 138, "57374b");
            Box(x + 3, 33, 6, 125, "976768");
            Box(x - 3, 161, 21, 7, "b78274");
        }
        GalleryPoster(39, 46, 47, 64, 0);
        GalleryPoster(105, 54, 43, 59, 1);
        GalleryPoster(312, 55, 43, 58, 2);
        GalleryPoster(376, 37, 62, 75, 3);
        GalleryPoster(219, 59, 41, 60, 4);
        Lamp(66, 29, true, true);
        Lamp(406, 23, true, true);
        Poly("6f3d51", (204, 171), (284, 171), (359, 270), (131, 270));
        Line(206, 172, 139, 267, "a56268", 2);
        Line(281, 172, 352, 267, "a56268", 2);
        for (int i = 0; i < 4; i++)
        {
            int x = 34 + i * 126, y = 156 + i % 2 * 21;
            Box(x, y, 37, 19, "8f6465");
            Box(x - 2, y - 2, 41, 4, "bd8b7c");
            Box(x, y - 16, 37, 14, new Color(ColorOf("b2c7bc"), .25f));
            Box(x + 1, y - 16, 35, 1, "c7b2a1");
            Box(x + 5, y - 12, 18, 8, "50374e");
            Box(x + 6, y - 11, 10, 3, i % 2 == 0 ? Teal : Amber);
            Box(x + 13, y + 4, 13, 3, Amber);
        }
        Box(216, 170, 49, 33, "55394a");
        Box(214, 167, 53, 5, "bf8d7b");
        Box(222, 177, 37, 13, "734b5b");
        Box(230, 182, 23, 3, "bc916d");
        Trophy(242, 167, 2);
        Plant(452, 203, 24);
        int camera = (int)(30 * After(3, 5));
        Person(174 + camera, 252, 2, "6a8590", "cf9277", "423245", 0, Closing,
            Age is > 3 and < 8 ? (int)(2 * Math.Sin(Age * 14)) : 0);
        Person(318, 230, 1, "a57173", "b17965", "4c3443", -1);
        if (Closing)
        {
            Glint(254, 122, 2 + (int)(Age * 4) % 4, Light);
            Specks(191, 45, 98, 118, 18, 87, new Color(ColorOf(Light), .32f), true);
        }
    }

    private void GalleryPoster(int x, int y, int w, int h, int i)
    {
        Box(x - 3, y - 3, w + 6, h + 6, "3d273f");
        Box(x, y, w, h, "b38578");
        Box(x + 3, y + 3, w - 6, h - 6, "d3b49a");
        string[] colors = ["4c596f", "5e706a", "754b66", "9d6c65", "4d676f"];
        Box(x + 6, y + 7, w - 12, h - 20, colors[i]);
        int middle = x + w / 2;
        if (i == 0)
        {
            DrawCircle(new Vector2(x + w * .69f, y + 18), 5, ColorOf(Light));
            Poly("44394f", (x + 6, y + h - 15), (x + w / 3, y + h / 3), (middle, y + h / 2), (x + w - 6, y + h / 3 + 4), (x + w - 6, y + h - 15));
        }
        else if (i == 1)
        {
            for (int tile = 0; tile < 5; tile++) Box(x + 8 + tile * 5, y + 28 - tile * 2, 5, 2, "a1baa5");
            Poly("e1ccb1", (middle - 7, y + 19), (middle + 6, y + 19), (middle + 6, y + 25), (middle - 7, y + 25));
            Box(middle - 5, y + 21, 1, 2, Slate);
            Box(middle + 3, y + 21, 1, 2, Slate);
        }
        else if (i == 2)
        {
            Specks(x + 8, y + 8, w - 16, h - 22, 16, 42, ColorOf(Cream));
            Poly("d7b2ae", (middle, y + 17), (middle + 8, y + 34), (middle, y + 31), (middle - 8, y + 34));
            Box(middle - 1, y + 31, 3, 6, "c47477");
        }
        else if (i == 3)
        {
            Box(middle - 14, y + 35, 28, 14, "694665");
            Box(middle - 9, y + 27, 18, 23, "694665");
            Poly(Cream, (middle - 16, y + 20), (middle, y + 12), (middle + 16, y + 20), (middle + 14, y + 23), (middle - 14, y + 23));
            Box(middle - 2, y + 29, 4, 12, Amber);
        }
        else
        {
            Poly("d5bc9c", (middle - 12, y + 20), (middle + 11, y + 20), (middle + 14, y + 33), (middle + 8, y + 35), (middle + 3, y + 29), (middle - 4, y + 29), (middle - 10, y + 35), (middle - 15, y + 33));
            Glint(middle - 6, y + 25, 2, Slate);
            Box(middle + 7, y + 24, 2, 2, Copper);
        }
        Box(x + 8, y + h - 10, w - 16, 2, "8b706e");
    }

    private void MarketTower()
    {
        Room("353a56", "62657c", "393a51", 182, 290, false);
        Window(22, 17, 435, 147, 5, true);
        for (int i = 0; i < 5; i++)
        {
            int x = 36 + i * 90, height = 34 + Seed(i, 18, 47);
            Box(x, 162 - height, 2, height, "9d7f8b");
        }
        Box(24, 73, 430, 17, "212c43");
        Box(25, 75, 428, 1, "65768a");
        int motion = (int)(Age * 19) % 26;
        for (int i = 0; i < 17; i++)
        {
            int x = 27 + i * 26 - motion;
            if (x < 27 || x + 15 > 449) continue;
            Box(x, 80, 7 + Seed(i, 15, 7), 2, i % 4 == 0 ? Rose : Teal);
            Box(x + 1, 83, 3, 1, "6d8292");
        }
        Poly("2c3146", (76, 140), (396, 140), (441, 208), (29, 208));
        Poly("40485d", (76, 139), (398, 139), (438, 200), (34, 200));
        Box(33, 200, 406, 4, "705b69");
        Box(49, 205, 16, 30, Ink);
        Box(391, 205, 17, 28, Ink);
        Screen(104, 123, 74, 45, "687482", 1);
        Screen(197, 105, 109, 66, "687b87", 1);
        Screen(326, 125, 68, 43, "586c80", 0, !Closing);
        int lineX = 205 + (int)(89 * After(1, 8));
        Line(204, 162, 217, 150, Light, 2);
        Line(218, 150, 237, 155, Light, 2);
        if (lineX > 238) Line(237, 155, lineX, 154 - (lineX - 238) / 2, Light, 2);
        if (Closing) Glint(lineX, 154 - (lineX - 238) / 2, 4, Light);
        PaperStack(80, 180, 32);
        PaperStack(323, 187, 51);
        Box(262, 189, 67, 5, "252e43");
        Box(267, 189, 57, 1, Slate);
        Plant(440, 214, 19, true);
        Person(175, 259, 2, "566686", "ca896f", "3a2b42", 0, Age > 10);
        Person(372 + (int)(45 * After(6, 4)), 245, 1, "926370", "a16a5b", "232a3e", 1, false, Closing ? 2 : 0);
        Poly(new Color(ColorOf("ecbb92"), .13f), (70, 165), (194, 165), (277, 270), (92, 270));
        Box(0, 257, 104, 13, "161e32");
    }

    private void PrototypeLab()
    {
        Room("23384a", "477068", "435764", 177, 233, false);
        Box(15, 28, 157, 101, Ink);
        Box(20, 32, 147, 91, "6d8b83");
        Box(23, 35, 140, 85, "325160");
        for (int x = 29; x < 160; x += 9) Box(x, 36, 1, 81, "3d6770");
        for (int y = 40; y < 116; y += 9) Box(26, y, 134, 1, "3d6770");
        for (int i = 0; i < 6; i++)
        {
            int x = 37 + i % 3 * 41, y = 49 + i / 3 * 35;
            Box(x, y, 20, 13, "76999b");
            Box(x + 2, y + 2, 16, 9, "385b68");
            if (i % 3 != 2) Line(x + 20, y + 7, x + 39, y + 7, "759695", 2);
            if (i < 3) Line(x + 10, y + 13, x + 10, y + 34, "759695");
        }
        Box(194, 19, 122, 134, "202e40");
        Window(201, 27, 107, 111, 2, false);
        Box(339, 23, 121, 122, "273d46");
        for (int i = 0; i < 3; i++)
        {
            int y = 52 + 36 * i;
            Box(337, y + 10, 127, 3, "819087");
            for (int j = 0; j < 4; j++)
            {
                int x = 343 + 29 * j, r = Seed(j, 19 + i, 8);
                Box(x, y - 6 - r, 24, 16 + r, i % 2 == 0 ? "526976" : "6d6e7d");
                Box(x + 2, y - 4 - r, 19, 3, "839889");
                Box(x + 2, y + 4, 7, 2, i % 2 == 1 ? Amber : Teal);
                Box(x + 15, y, 7, 7, "2b3a49");
            }
        }
        Lamp(251, 22, true, true);
        Desk(35, 155, 395, 45, "667a72");
        Screen(67, 129, 66, 40, "89958c", 0);
        Screen(336, 122, 69, 48, "789091", 1);
        Box(175, 176, 120, 12, "273c48");
        Poly("35766b", (179, 174), (191, 154), (278, 154), (294, 174));
        Box(197, 163, 20, 7, "43616b");
        Box(224, 153, 24, 19, "233348");
        Box(228, 156, 16, 12, "626682");
        for (int wire = 0; wire < 7; wire++)
        {
            int x = 187 + wire * 14;
            Line(x, 174, x + 7, 161, "a7b18a");
            Box(x, 175, 8, 1, "acc194");
        }
        Line(138, 179, 164, 178, "e69b71", 2);
        Line(164, 178, 173, 166, "e69b71", 2);
        Line(315, 178, 294, 169, "9ccdb0", 2);
        PaperStack(295, 188, 57);
        PaperStack(104, 181, 41);
        int shift = (int)(22 * After(7.6f, 4));
        Person(163 + shift, 250, 2, "9a887e", "b77c62", "352a3e", 1, Age > 5 && Age < 10.4);
        Person(309, 252, 2, "466d84", "d99373", "593740", -1);
        if (Closing)
        {
            int sweep = (int)((Age - 8) * 36) % 109;
            Poly(new Color(ColorOf(Teal), .2f), (201, 158), (233, 104), (269, 157));
            Glint(236, 157, 4 + (int)(Age * 5) % 4, "dff2af");
            Box(74 + sweep % 57, 160, 4, 2, "cdeda9");
        }
        Box(0, 254, 59, 16, Ink);
        Box(0, 252, 60, 3, "667477");
        Books(10, 254, 5, 51);
    }

    private void Fulfillment()
    {
        Room("6c4849", "a57a60", "635255", 183, 235);
        for (int i = 0; i < 4; i++)
        {
            int x = 15 + i * 119;
            Box(x, 12, 100, 135, "4c3e46");
            Box(x + 4, 15, 92, 129, "54464c");
            Box(x + 2, 17, 4, 129, "937368");
            Box(x + 90, 17, 4, 129, "937368");
            for (int shelf = 0; shelf < 3; shelf++)
            {
                int y = 48 + shelf * 39;
                for (int carton = 0; carton < 3; carton++)
                {
                    int xx = x + 9 + carton * 27;
                    Carton(xx, y, 19 + Seed(carton + shelf, i, 8), 11 + Seed(carton + shelf, i + 6, 10));
                }
                Box(x + 5, y + 3, 91, 3, "7f625d");
            }
        }
        Lamp(103, 29, true, true);
        Lamp(368, 28, true, true);
        Box(133, 11, 211, 52, Ink);
        Box(139, 16, 199, 42, "533e4b");
        Box(143, 19, 191, 35, "282633");
        string sales = Age < 7.7 ? (99_999_964 + Math.Min(35, (int)(Age * 4.6))).ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "100,000,000";
        NumberDisplay(151, 25, sales, 4, Age < 7.7 ? "f2aa73" : "fbe2a3");
        Box(41, 158, 393, 10, "443747");
        Box(46, 156, 385, 4, "9c8278");
        for (int i = 6; i >= 0; i--)
        {
            int x = 51 + ((int)(Age * 15) + i * 52) % 374;
            Carton(x, 156, 22, 14);
        }
        Poly("765b58", (0, 211), (33, 184), (447, 184), (480, 214));
        Box(0, 210, Width, 9, "52454e");
        Box(0, 208, Width, 2, "c3987c");
        for (int i = 0; i < 37; i++)
        {
            int x = (i * 15 + (int)(Age * 27)) % Width;
            Line(x, 190, x + 8, 207, "5e4a50");
        }
        for (int i = 0; i < 4; i++)
        {
            int x = 34 + ((int)(Age * 26) + i * 107) % 416;
            if (x < 420) Carton(x, 205, 37 + i % 3 * 6, 23);
        }
        Person(148, 258, 2, "5e7f7e", "c48a6f", "392c3b", 1, Closing);
        Person(338, 257, 2, "916168", "ae765c", "342b3c", -1);
        if (Closing)
        {
            Glint(323, 67, 5, Light);
            Box(242, 224, 43, 13, Paper);
            Box(247, 227, 9, 7, "527974");
            Box(261, 229, 16, 2, Copper);
        }
        Carton(7, 268, 58, 33);
        Carton(401, 269, 60, 27);
    }

    private void Carton(int x, int y, int w, int h)
    {
        Poly("906958", (x, y - h), (x + 8, y - h - 5), (x + w + 8, y - h - 5), (x + w, y - h));
        Box(x, y - h, w, h, "b78a66");
        Box(x, y - 1, w, 1, "795345");
        Poly("83594d", (x + w, y - h), (x + w + 8, y - h - 5), (x + w + 8, y - 4), (x + w, y));
        Box(x + w / 2 - 2, y - h, 5, h - 2, "d0a778");
        Box(x + 3, y - h + 3, 8, 4, "dac5a1");
        Box(x + 4, y - h + 4, 5, 1, "a18976");
        Box(x + w - 7, y - 4, 3, 2, "71554e");
    }

    private void NumberDisplay(int x, int y, string text, int unit, string color)
    {
        int[] masks = [63, 6, 91, 79, 102, 109, 125, 7, 127, 111];
        foreach (char c in text)
        {
            if (c == ',') { Box(x + 1, y + 5 * unit, unit - 1, unit, color); x += 2 * unit; continue; }
            int bits = masks[c - '0'];
            if ((bits & 1) != 0) Box(x, y, 3 * unit, 2, color);
            if ((bits & 2) != 0) Box(x + 3 * unit - 2, y + 2, 2, 2 * unit - 2, color);
            if ((bits & 4) != 0) Box(x + 3 * unit - 2, y + 3 * unit, 2, 2 * unit, color);
            if ((bits & 8) != 0) Box(x, y + 5 * unit, 3 * unit, 2, color);
            if ((bits & 16) != 0) Box(x, y + 3 * unit, 2, 2 * unit, color);
            if ((bits & 32) != 0) Box(x, y + 2, 2, 2 * unit - 2, color);
            if ((bits & 64) != 0) Box(x, y + 2 * unit, 3 * unit, 2, color);
            x += 4 * unit;
        }
    }

    private void ReleaseWall()
    {
        Room("74515b", "9f7768", "674f57", 184, 248);
        Window(344, 25, 120, 126, 2, true);
        Box(22, 28, 301, 130, "4e3b4d");
        Box(27, 32, 291, 121, "8a6c67");
        Box(33, 37, 279, 111, "a37c6d");
        int marked = Math.Min(10, 1 + (int)(Age * .9));
        for (int i = 0; i < 10; i++)
        {
            int x = 42 + (i % 5) * 53, y = 44 + i / 5 * 50 + Seed(i, 17, 5);
            Box(x + 2, y + 2, 40, 39, "785858");
            Box(x, y, 39, 37, i % 3 == 0 ? "eed2a1" : "d8c5ad");
            Box(x, y, 39, 5, i % 2 == 0 ? "925c6f" : "627f79");
            Box(x + 18, y - 2, 4, 4, "cf9777");
            for (int row = 0; row < 4; row++)
                for (int col = 0; col < 5; col++)
                    Box(x + 4 + col * 7, y + 10 + row * 6, 3, 2, "ac9692");
            if (i < marked)
            {
                int xx = x + 5 + Seed(i, 41, 4) * 7, yy = y + 12 + Seed(i, 77, 4) * 5;
                Line(xx - 2, yy, xx, yy + 2, "a13450", 2);
                Line(xx, yy + 2, xx + 5, yy - 3, "a13450", 2);
            }
        }
        Desk(18, 169, 291, 26, "74545b");
        Screen(37, 145, 57, 32, "96837f", 0);
        Books(109, 181, 6, 88);
        Box(167, 181, 36, 4, "45415d");
        PaperStack(239, 183, 45);
        Lamp(260, 126, true);
        Plant(438, 191, 28);
        Person(306 - (int)(43 * After(5, 6)), 247, 2, "6a6b8a", "d39a7f", "3d3044", -1, Closing);
        Box(351, 214, 67, 25, "543f50");
        Box(348, 211, 74, 5, "946968");
        Books(363, 209, 5, 39);
        Poly(new Color(ColorOf(Light), .17f), (345, 146), (460, 148), (480, 194), (480, 258), (393, 242));
        Specks(349, 149, 112, 52, 34, 89, new Color(ColorOf(Light), .3f), true);
    }

    private void FirstKey()
    {
        Room("5e465f", "967064", "685258", 171, 280);
        Window(164, 19, 287, 135, 3, true);
        Box(18, 34, 105, 113, "574052");
        Box(22, 38, 98, 105, "8f6760");
        Box(25, 41, 92, 99, "573c4e");
        for (int row = 0; row < 3; row++)
        {
            int y = 67 + 32 * row;
            Books(30, y, 8, 77 + row);
            Box(27, y, 89, 3, "bb8a71");
        }
        Box(142, 50, 13, 25, "a98877");
        Box(146, 54, 5, 14, "66556c");
        Desk(53, 151, 339, 51, "865c53");
        Screen(76, 109, 79, 51, "ae9d8d", 0, false);
        Box(76, 163, 128, 22, "583e46");
        Box(81, 168, 120, 13, "9a7b71");
        Box(84, 170, 114, 2, "ce9e83");
        PaperStack(210, 177, 59);
        Box(277, 169, 11, 12, "c3b0a3");
        Box(287, 171, 5, 6, "ae958a");
        Box(288, 172, 3, 3, "7e635f");
        Plant(370, 165, 22);
        Lamp(195, 118, true);
        Poly(new Color(ColorOf("ffc789"), .23f), (227, 155), (307, 155), (398, 269), (253, 269));
        Specks(228, 145, 133, 56, 42, 83, new Color(ColorOf(Light), .46f), true);
        int drawer = (int)(25 * After(5, 3.5f));
        Box(105, 199, 103, 52, "513a45");
        for (int i = 0; i < 3; i++)
        {
            int y = 204 + i * 15;
            Box(111, y, 89, 11, "6f4d51");
            Box(143, y + 3, 25, 2, "a17869");
        }
        if (drawer > 0)
        {
            Poly("5c434d", (103, 207 + drawer), (113, 202), (197, 202), (214, 207 + drawer));
            Poly("92655b", (104, 207 + drawer), (213, 207 + drawer), (212, 218 + drawer), (108, 218 + drawer));
            Box(150, 211 + drawer, 20, 3, "d2a684");
            int y = 203 + drawer / 2;
            Box(144, y, 7, 6, Amber);
            Box(146, y + 2, 3, 2, "745258");
            Box(151, y + 3, 13, 2, Light);
            Box(158, y + 5, 2, 3, Amber);
            Box(162, y + 5, 2, 2, Amber);
            if (Closing) Glint(151, y, 2 + (int)(Age * 5) % 4, Light);
        }
        Person(237 - (int)(22 * After(3, 4)), 258, 2, "577c75", "b78168", "493145", -1, drawer > 19);
        Box(0, 251, 66, 19, "322639");
        Plant(18, 259, 31, true);
    }
}
