using Godot;

internal partial class PixelFrame
{
    private void FranchiseWall()
    {
        Room("303d55", "77757a", "6d4b48", 192);
        Window(22, 37, 112, 123, 3, true);
        Box(154, 44, 300, 122, Walnut);
        Box(157, 47, 294, 116, "625357");
        string[] covers = [Teal, Copper, Lilac, Amber];
        for (int i = 0; i < covers.Length; i++)
        {
            int x = 171 + i * 70;
            FranchisePoster(x, 64, 52, 76, covers[i], i);
            Box(x + 8, 146, 36, 4, i == 3 && Closing ? Light : Paper);
        }
        Desk(18, 181, 185, 23);
        Books(43, 192, 8, 28);
        Lamp(174, 181, true);
        Plant(438, 221, 3);
        Person(284 + (int)(After(0, 5) * 48), 242, 3, BlueBlack, Cream, Ink, 1, Closing);
        Specks(147, 30, 292, 186, 58, 29, new Color(ColorOf(Light), .25f), true);
    }

    private void FranchisePremiere()
    {
        Room("1b2139", "573548", "5b3d52", 179, 237, false);
        Box(86, 25, 308, 134, Walnut);
        Box(91, 30, 298, 124, Ink);
        Bands(97, 36, 286, 111, "53426d", "a95d73");
        Poly("e7a973", (97, 122), (159, 84), (188, 112), (237, 62), (284, 111), (322, 71), (382, 126));
        Poly("30576a", (97, 140), (175, 107), (230, 136), (288, 95), (382, 140), (382, 147), (97, 147));
        for (int i = 0; i < 7; i++)
        {
            Box(17 + i * 69, 5, 6, 171, "653850");
            if (i is 0 or 6) Lamp(29 + i * 69, 98, Closing, true);
        }
        for (int i = 0; i < 8; i++)
        {
            int x = 22 + i * 58;
            Box(x, 207 + i % 2 * 14, 44, 41, Ink);
            Box(x + 2, 209 + i % 2 * 14, 40, 24, "974d64");
            if (i != 3) Person(x + 19, 227 + i % 2 * 15, 2, i % 2 == 0 ? Slate : Walnut, Paper, Ink, 0);
        }
        FranchisePoster(47, 105, 26, 41, Teal, 1);
        FranchisePoster(407, 105, 26, 41, Amber, 2);
        Specks(100, 42, 278, 94, 28, 15, new Color(ColorOf(Cream), Closing ? .56f : .22f), true);
    }

    private void FranchiseHomecoming()
    {
        Room("2a3544", "63636d", "533f46", 174);
        Window(256, 32, 201, 119, 4, false, true);
        Box(26, 66, 166, 100, BlueBlack);
        for (int i = 0; i < 3; i++)
        {
            Box(29, 92 + i * 29, 160, 3, Copper);
            Books(35, 91 + i * 29, 16, i + 8);
        }
        Desk(62, 178, 332, 45);
        Poly("9d6d53", (118, 182), (183, 182), (196, 205), (104, 205));
        Box(104, 206, 92, 29, Walnut);
        PaperStack(210, Closing ? 190 : 195, 66);
        FranchisePoster(283, 165, 36, 51, Amber, 3);
        Lamp(353, 174, true);
        Person(410, 253, 3, Indigo, Cream, Ink, -1, Closing);
        Plant(23, 231, 2);
        Specks(62, 95, 296, 112, 44, 61, new Color(ColorOf(Amber), .26f), true);
    }

    private void FranchisePoster(int x, int y, int w, int h, string glow, int seed)
    {
        Box(x + 2, y + 3, w, h, Ink);
        Box(x, y, w, h, Cream);
        Box(x + 3, y + 3, w - 6, h - 6, Indigo);
        Box(x + 6, y + h / 5, w - 12, h / 4, glow);
        Poly(Slate, (x + 4, y + h * 3 / 4), (x + w / 3, y + h / 2), (x + w / 2, y + h * (7 + seed) / 16), (x + w - 4, y + h / 2), (x + w - 4, y + h * 4 / 5));
        Box(x + 6, y + h - 10, w / 2, 2, Cream);
        Box(x + 6, y + h - 7, w / 3, 1, Paper);
    }
}
