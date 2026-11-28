using Godot;
using System;

internal partial class PixelFrame
{
    private void EmptyOffice()
    {
        Room("475868", "928678", "534950", 166);
        Window(36, 21, 287, 96, 4, true);
        Box(343, 37, 95, 41, Walnut);
        Box(346, 40, 89, 35, "997b63");
        for (int i = 0; i < 5; i++)
        {
            int x = 354 + i * 16;
            Box(x, 47, 8, 3, Paper);
            Line(x + 4, 57, x + 4, 64, Ink);
            Box(x + 2, 63, 3, 1, Cream);
        }
        for (int i = 0; i < 3; i++)
        {
            int x = 31 + 142 * i;
            Desk(x, 147, 131, 31, "71615c");
            Screen(x + 19, 116, 66, 38, Slate, 0, false);
            if (((int)(Age + i) % 4) < 2) Box(x + 83, 154, 2, 1, Amber);
            Box(x + 19, 169, 50, 4, Indigo);
            for (int key = 0; key < 12; key++) Box(x + 20 + 4 * key, 170, 2, 1, Slate);
            // The final chair slowly rolls back from the desk.
            int seat = x + 37 + (i == 2 ? (int)(11 * After(1, 5)) : 0);
            Box(seat, 174, 31, 23, BlueBlack);
            Box(seat + 3, 176, 25, 15, "526469");
            Box(seat - 2, 199, 37, 5, Indigo);
            Box(seat + 15, 204, 4, 14, Slate);
            Line(seat + 17, 216, seat - 1, 222, Ink, 2);
            Line(seat + 17, 216, seat + 33, 222, Ink, 2);
        }
        int drift = (int)(18 * After(0, 12));
        for (int i = 0; i < 4; i++)
        {
            int x = 36 + i * 69 + drift;
            Poly(new Color(ColorOf(Amber), .17f), (x, 193), (x + 49, 193), (x + 120, 269), (x + 71, 269));
        }
        Plant(448, 192, 26);
        Specks(89, 94, 203, 86, 18, 14, new Color(ColorOf(Light), .54f), true);
    }

    private void ClosedStudio()
    {
        LastLight();
        Box(137, 173, 39, 25, "a88368");
        Box(137, 173, 39, 3, Paper);
        Box(140, 181, 18, 2, Rose);
        Box(140, 186, 29, 1, Walnut);
        Box(140, 190, 24, 1, Walnut);
        Box(97, 213, 45, 27, "725647");
        Box(97, 211, 45, 6, "a5836c");
        Box(115, 216, 9, 13, "c8aa7f");
        Box(283, 212, 37, 23, "725647");
        Box(283, 210, 37, 5, "a5836c");
        Box(296, 213, 8, 11, "c8aa7f");
    }

    private void LastLight()
    {
        Room("242e47", "3e4a61", "4c3d4b", 178, 268);
        Window(22, 28, 251, 118, 3, false, true);
        Box(0, 19, 286, 4, Ink);
        for (int x = 29; x < 270; x += 14)
            Box(x, 21, 1, 7 + Seed(x, 6, 4), Slate);
        Box(305, 35, 98, 93, Ink);
        Box(310, 39, 88, 84, "5e4d58");
        Box(314, 43, 80, 75, "816c64");
        for (int i = 0; i < 8; i++)
        {
            int x = 318 + i % 4 * 18, y = 49 + i / 4 * 34 + Seed(i, 8, 6);
            Box(x + 1, y + 2, 12, 22, Walnut);
            Box(x, y, 12, 20, i % 3 == 1 ? Paper : "ac907f");
            Box(x + 5, y - 1, 3, 2, Rose);
            for (int row = 4; row < 17; row += 3) Box(x + 2, y + row, 4 + Seed(row, i, 5), 1, "7a6570");
        }
        Box(416, 26, 61, 174, Ink);
        Bands(421, 31, 52, 163, "4f3548", "2b2b42");
        Box(427, 37, 39, 114, "392c41");
        Box(430, 39, 33, 106, "4b3949");
        Box(435, 82, 16, 18, Paper);
        Box(438, 86, 10, 1, Walnut);
        Box(439, 89, 6, 1, Walnut);
        Box(431, 123, 6, 2, Amber);
        Box(398, 121, 6, 9, "8c7a82");
        Box(400, 123, 2, 4, Cream);
        Desk(22, 150, 296, 39);
        Screen(39, 127, 59, 37, Slate, 0, false);
        Screen(204, 135, 58, 30, "4b4e61", 0, false);
        Box(35, 178, 74, 5, BlueBlack);
        for (int i = 0; i < 16; i++) Box(38 + i * 4, 178, 2, 1, Slate);
        PaperStack(137, 174, 48, true);
        PaperStack(254, 179, 33);
        Box(190, 165, 10, 10, "dad2ba");
        Box(200, 166, 5, 6, "9c9c98");
        Box(200, 168, 3, 3, Walnut);
        Lamp(147, 127, Age < 10.7);
        if (Age < 10.7) Specks(119, 143, 55, 37, 13, 92, new Color(ColorOf(Light), .45f), true);
        Plant(310, 166, 19);
        Box(63, 205, 40, 39, "2a2b3b");
        Box(69, 210, 32, 13, Slate);
        Box(70, 224, 29, 6, Indigo);
        int walking = (int)(33 * After(7.1f, 3.6f));
        Person(352 + walking, 221, 2, "458580", "bf8068", "292637", 1, walking > 26 && Age < 11.7,
            Age > 7.1 && Age < 10.5 ? (int)(Math.Sin(Age * 13) * 2) : 0);
        if (Age >= 10.7) Box(0, 0, Width, Height, new Color(ColorOf("192741"), .2f));
        Plant(16, 267, 37, true);
        Box(0, 260, 110, 10, "111726");
        Box(443, 244, 37, 26, "161a29");
        Box(442, 243, 38, 3, "2f2b40");
    }

    private void OpenSource()
    {
        Room("35595e", "657c74", "454b53", 181, 244);
        Window(15, 25, 132, 112, 2, true);
        Box(166, 18, 183, 91, "273940");
        Box(169, 21, 177, 85, "a7aa95");
        Box(172, 23, 171, 81, "d2c5a4");
        for (int i = 0; i < 5; i++)
        {
            int x = 182 + i * 30, y = 41 + Seed(i, 81, 34);
            Box(x, y, 20, 10, i % 2 == 0 ? "7aab96" : "b2857e");
            Box(x + 3, y + 4, 12, 2, "e4d9b4");
            if (i > 0) Line(x - 9, y + 4, x, y + 4, "677d70");
        }
        Box(180, 87, 89, 1, "9f856d");
        Box(180, 92, 69, 1, "aaa385");
        Box(286, 88, 47, 7, "a0a88a");
        Box(167, 105, 181, 3, Slate);
        Box(366, 30, 103, 127, "304047");
        for (int row = 0; row < 3; row++)
        {
            Books(373, 63 + row * 37, 11, row + 35);
            Box(369, 63 + row * 37, 96, 3, "877765");
        }
        Lamp(282, 34, true, true);
        Desk(22, 150, 413, 42, "69524c");
        Screen(43, 106, 88, 56, "9f9485", 2);
        Screen(161, 106, 138, 62, "8b8e81", 0);
        Screen(330, 118, 69, 48, "667b78", 0);
        Box(173, 182, 114, 5, Indigo);
        for (int i = 0; i < 22; i++) Box(176 + i * 4, 183, 2, 1, "889990");
        PaperStack(310, 181, 56);
        Plant(419, 161, 18);
        Box(151, 166, 4, 13, "e8c091");
        bool shipped = Age >= 7.8;
        int progress = (int)(106 * After(1.2f, 6.3f));
        Box(169, 150, 116, 13, "162930");
        Box(174, 154, 106, 3, "3a4b4a");
        Box(174, 154, progress, 3, shipped ? Light : Teal);
        if (shipped)
        {
            int pulse = (int)((Age - 7.8) * 34) % 56;
            for (int i = 0; i < 4; i++)
            {
                int x = 293 + (pulse + 13 * i) % 56;
                Box(x, 145 - 5 * (i % 2), 5, 3, i % 2 == 0 ? Light : Teal);
            }
            Glint(373, 143, (int)(Age * 4) % 4 + 2, Light);
        }
        Person(130, 233, 2, "80608d", "b37462", "252839", 1, Math.Sin(Age * 8) > .3 && !shipped);
        Person(295, 239, 2, "477d82", "dd9d77", "57333a", -1, shipped);
        Box(66, 201, 35, 39, "464759");
        Box(62, 205, 34, 26, "314451");
        Box(61, 231, 37, 4, Slate);
        Poly(new Color(ColorOf("ffce99"), .14f), (14, 152), (147, 154), (227, 270), (73, 270));
        Books(12, 263, 6, 71);
        Box(0, 263, 88, 7, Ink);
    }

    private void PublisherStage()
    {
        Bands(0, 0, Width, Height, "201c35", "61434f");
        Box(91, 26, 302, 131, "2d2543");
        for (int i = 0; i < 13; i++)
        {
            int x = i * 39;
            Box(x, 0, 3, 226, "674050");
            Box(x + 4, 0, 2, 226, "99606a");
        }
        Poly("592d45", (0, 0), (111, 0), (95, 80), (74, 143), (80, 204), (0, 223));
        Poly("592d45", (365, 0), (480, 0), (480, 223), (401, 209), (405, 140), (378, 77));
        for (int i = 0; i < 6; i++)
        {
            int x = 7 + 10 * i;
            Line(x + 12, 0, x, 135, i % 2 == 0 ? "7f4256" : "a25866", 3);
            Line(x, 135, x + 13, 216, "793c52", 2);
            Line(480 - x - 12, 0, 480 - x, 138, i % 2 == 0 ? "7f4256" : "a25866", 3);
            Line(480 - x, 138, 469 - x, 219, "793c52", 2);
        }
        Box(110, 21, 258, 94, "463652");
        Box(115, 26, 248, 84, "65516b");
        Box(120, 30, 238, 76, "322943");
        for (int i = 0; i < 44; i++)
        {
            int x = 123 + i * 5, height = 6 + Seed(i, 37, 50);
            Box(x, 98 - height, 4, height, i % 4 == 0 ? "ad7680" : "79546e");
        }
        Poly("bd9068", (223, 68), (244, 43), (265, 68), (244, 88));
        Poly("f0c08a", (233, 68), (244, 53), (255, 68), (244, 79));
        FloorStage();
        int spot = 214 + (int)(83 * After(4.4f, 4));
        Poly(new Color(ColorOf(Light), .18f), (198, 0), (213, 0), (spot + 55, 210), (spot - 55, 210));
        Poly(new Color(ColorOf(Light), .13f), (203, 0), (210, 0), (spot + 32, 210), (spot - 32, 210));
        int presenterX = 176 + (int)(25 * After(2, 3)) - (int)(65 * After(7, 4));
        int developerX = 244 + (int)(21 * After(8, 3));
        Person(presenterX, 206, 2, "765476", "c99273", "2f2739", 1, !Closing);
        Person(developerX, 208, 2, "40677a", "ab6d59", "282a3a", -1, Closing);
        float handoff = After(5.1f, 3.4f);
        int micX = (int)Mathf.Lerp(presenterX + 43, developerX + 44, handoff);
        int micY = 121 - (int)(9 * After(8, 2));
        Line(micX - 4, micY + 9, micX + 2, micY, Ink, 3);
        Box(micX - 1, micY - 3, 8, 5, Slate);
        Box(micX, micY - 3, 6, 1, Paper);
        Person(332, 205, 1, "a97475", "d99774", "553044", -1);
        Desk(308, 161, 39, 13, "603b45");
        Glint(335, 156, 3, Light);
        Trophy(334, 160, 1);
        for (int i = 0; i < 18; i++)
        {
            int x = i * 29 - 5, y = 232 + Seed(i, 5, 22);
            Poly(i % 4 == 0 ? "322b45" : Ink, (x - 11, 270), (x - 10, y + 10), (x - 5, y + 7), (x - 5, y - 5), (x + 6, y - 7), (x + 9, y + 7), (x + 13, y + 12), (x + 17, 270));
            if (Closing && (i == 3 || i == 13 || i == 9))
            {
                Box(x + 2, y - 13, 9, 6, "92a6ac");
                if (Seed(i + (int)(Age * 17), 11, 5) == 1) Glint(x + 6, y - 10, 9, Light);
            }
        }
    }

    private void FloorStage()
    {
        Bands(0, 172, Width, Height - 172, "a16b68", "472d43");
        for (int y = 177; y < 270; y += 7) Box(0, y, Width, 1, "6b424f");
        for (int x = -60; x < Width + 60; x += 44) Line(239 + (x - 240) / 3, 172, x, 270, "714650");
        Box(0, 225, Width, 3, "e0a17b");
        for (int x = 12; x < Width - 3; x += 29) Box(x, 229, 5, 2, "c38170");
    }

    private void Boardroom()
    {
        Room("415767", "718784", "574e56", 170, 277);
        Window(35, 24, 289, 105, 4, true);
        Box(21, 15, 320, 3, Slate);
        Box(350, 26, 116, 110, Ink);
        Box(353, 28, 110, 104, "84968a");
        Box(358, 33, 100, 93, "d1c1a5");
        Box(366, 41, 86, 74, "b2a389");
        for (int x = 370; x < 450; x += 11) Box(x, 44, 1, 61, "c5b497");
        for (int y = 47; y < 107; y += 10) Box(370, y, 82, 1, "c5b497");
        Line(373, 99, 388, 91, "608678", 2);
        Line(388, 91, 405, 96, "608678", 2);
        Line(405, 96, 430, 64, "608678", 2);
        Line(430, 64, 445, 53, "698f77", 2);
        Box(367, 113, 47, 2, "857666");
        Lamp(104, 22, true, true);
        Lamp(281, 22, true, true);
        Plant(33, 177, 26);
        Plant(450, 186, 26);
        for (int i = 0; i < 4; i++)
        {
            int x = 128 + i * 61;
            Box(x - 16, 121, 32, 54, "3b4e5e");
            Box(x - 14, 123, 27, 35, "718a83");
            Box(x - 12, 125, 22, 1, "a3aa93");
            Person(x, 182 - i % 2 * 3, 1, i % 2 == 0 ? "826279" : "355e6d", i % 3 == 0 ? "a66a57" : "d59770", i % 2 == 0 ? "492e44" : Ink, i < 2 ? 1 : -1);
        }
        Poly("49343d", (117, 157), (322, 157), (435, 226), (52, 226));
        Poly("905f51", (121, 151), (320, 151), (434, 219), (54, 219));
        Box(53, 218, 382, 5, "a6745e");
        Box(121, 224, 10, 32, Ink);
        Box(359, 224, 10, 32, Ink);
        Poly("7b544d", (133, 156), (310, 156), (390, 211), (98, 211));
        PaperStack(132, 167, 41);
        PaperStack(213, 183, 57, true);
        PaperStack(320, 193, 45);
        for (int i = 0; i < 5; i++)
        {
            int x = 123 + i * 49, y = 176 + Seed(i, 21, 22);
            Box(x + 1, y + 6, 11, 2, Walnut);
            Box(x, y, 8, 7, "d5c6a9");
            Box(x + 1, y, 6, 2, "88a4a2");
        }
        float sign = After(7.1f, 3.2f);
        int py = 250 - (int)(sign * 64);
        Person(91, 263, 2, "5a7d7a", "cf8c63", "382b3c", 1, Closing);
        Person(380, 260, 2, "8a606b", "b47e62", "26263a", -1);
        Box(163, py - 3, 149, 31, Ink);
        Box(166, py, 142, 25, "54374a");
        Box(170, py + 3, 134, 19, "785361");
        Poly(Light, (178, py + 12), (188, py + 5), (198, py + 12), (188, py + 19));
        Box(209, py + 7, 81, 2, Cream);
        Box(210, py + 12, 70, 2, Paper);
        Box(210, py + 17, 52, 1, Paper);
    }

    private void ServerNight()
    {
        Bands(0, 0, Width, 170, "121e32", "344863");
        Poly("39405d", (0, 46), (204, 102), (279, 102), (480, 46), (480, 0), (0, 0));
        Poly("1b2944", (0, 33), (200, 87), (278, 87), (480, 37), (480, 0), (0, 0));
        Box(201, 94, 78, 92, "121c31");
        Box(205, 100, 69, 86, "263e56");
        Box(212, 107, 55, 70, "34596b");
        Box(215, 109, 49, 63, "416d79");
        Box(218, 115, 20, 53, "35596c");
        Box(242, 115, 18, 53, "35596c");
        Box(238, 110, 4, 64, Ink);
        for (int i = 0; i < 10; i++) Box(216 + Seed(i, 26, 47), 117 + Seed(i, 41, 43), 3, 2, "5d7c88");
        Bands(0, 181, Width, 89, "39495e", "171f36");
        for (int x = -70; x < Width + 80; x += 52) Line(231 + (x - 231) / 7, 181, x, 269, "4c5a6f");
        for (int y = 185; y < 270; y += 5 + (y - 181) / 5) Box(0, y, Width, 1, "4c5a6b");
        for (int i = 0; i < 3; i++)
        {
            int x = 41 + i * 71;
            int y = 22 + 21 * i;
            Line(x, y, 242, 91, "75969e", 3);
            Line(480 - x, y, 241, 91, "75969e", 3);
        }
        for (int index = 3; index >= 0; index--)
        {
            int x = 13 + 46 * index, y = 42 + 18 * index, w = 76 - 13 * index, h = 185 - 35 * index;
            Rack(x, y, w, h, index);
            Rack(Width - x - w, y, w, h, index + 5);
        }
        Poly(new Color(ColorOf("68c2be"), .15f), (219, 182), (260, 182), (297, 270), (183, 270));
        for (int i = 0; i < 11; i++)
        {
            int offset = ((int)(Age * 16) + i * 15) % 84;
            int width = 3 + offset / 7;
            Box(231 - offset / 3, 185 + offset, width, 2, i % 3 == 0 ? "79a9a5" : "52818b");
        }
        Person(257, 239, 1, "5a778a", "c78c71", "292c42", -1, Closing);
        Box(236, 201, 15, 11, Ink);
        Box(237, 202, 13, 8, "558687");
        Box(239, 204, 8, 1, Light);
    }

    private void Rack(int x, int y, int w, int h, int seed)
    {
        Poly(Ink, (x, y), (x + w - 8, y - 4), (x + w + 2, y + 2), (x + w + 2, y + h), (x + w - 6, y + h + 8), (x, y + h));
        Box(x + 2, y + 1, w - 6, h - 1, "48576e");
        Box(x + 5, y + 3, w - 12, h - 8, "253750");
        Box(x + w - 6, y + 6, 5, h - 9, "19253e");
        int units = 7;
        int step = (h - 17) / units;
        for (int unit = 0; unit < units; unit++)
        {
            int row = y + 7 + unit * step;
            Box(x + 6, row, w - 14, step - 3, "15243b");
            Box(x + 8, row + 1, w - 18, 2, "465b73");
            Box(x + 8, row + step - 5, w - 18, 1, "617386");
            for (int dx = 12; dx < w - 18; dx += 5)
            {
                bool bright = Seed(seed * 12 + dx + unit, (int)(Age * (Closing ? 9 : 3)), 9) < (Closing ? 6 : 3);
                Box(x + dx, row + 4, 3, 2, !bright ? "355b73" : (dx % 3 == 0 ? Amber : "7be2c2"));
            }
        }
        if (seed % 5 == 0)
            for (int i = 0; i < 3; i++) Line(x + 7 + i * 4, y + h, x + 13 + i * 4, y + h + 24, i % 2 == 0 ? "987477" : "48677f", 2);
    }

    private void Trophy(int x, int baseY, int size)
    {
        Box(x - 9 * size, baseY - 3 * size, 18 * size, 3 * size, Walnut);
        Box(x - 5 * size, baseY - 7 * size, 10 * size, 4 * size, Amber);
        Box(x - size, baseY - 15 * size, 3 * size, 8 * size, Amber);
        Poly(Amber, (x - 11 * size, baseY - 29 * size), (x + 11 * size, baseY - 29 * size), (x + 8 * size, baseY - 19 * size), (x + 2 * size, baseY - 14 * size), (x - 3 * size, baseY - 14 * size), (x - 9 * size, baseY - 19 * size));
        Box(x - 10 * size, baseY - 29 * size, 20 * size, 2 * size, Light);
        Line(x - 7 * size, baseY - 26 * size, x - 4 * size, baseY - 19 * size, Light, size);
        Line(x - 11 * size, baseY - 25 * size, x - 16 * size, baseY - 25 * size, Copper, 2 * size);
        Line(x - 16 * size, baseY - 25 * size, x - 10 * size, baseY - 19 * size, Copper, 2 * size);
        Line(x + 11 * size, baseY - 25 * size, x + 15 * size, baseY - 25 * size, Copper, 2 * size);
        Line(x + 15 * size, baseY - 25 * size, x + 10 * size, baseY - 19 * size, Copper, 2 * size);
    }
}
