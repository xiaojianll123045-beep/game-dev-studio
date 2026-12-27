using Godot;

internal partial class CampusView
{
    // Three equipment bays outside the central cross and the five occupied chair envelopes.
    private void StudioMixRoom(string lamp)
    {
        var saved = _frame;
        _frame *= At(2.32f, 0, 1.51f, 180);
        Bevel(0, .366f, 0, .90f, .732f, 1.03f, "644235");
        var console = _frame;
        _frame *= new Transform3D(new Basis(Vector3.Right, .223f), new(0, .89f, 0));
        Bevel(0, 0, 0, .994f, .095f, 1.09f, "262c39");
        for (int i = 0; i < 9; ++i)
        {
            float x = (i - 4) * .095f;
            Box(x, .051f, .18f, .024f, .011f, .45f, "121826");
            Box(x, .071f, .045f + (i * 5 % 7) * .047f, .066f, .032f, .064f, "ebddc4");
            Disc(x, .069f, -.159f, .055f, .047f, .055f, i % 3 == 0 ? "ef7265" : "8976c9");
            Box(x, .053f, -.35f, .054f, .012f, .075f + (i * 3 % 5) * .033f, lamp);
        }
        _frame = console;
        for (int s = -1; s <= 1; s += 2)
        {
            float x = s * .304f;
            Bevel(x, 1.257f, -.64f, .306f, .523f, .247f, "171d28");
            Piece(Form.Column, x, 1.20f, -.509f, .203f, .027f, .203f, "ecd077", 0, 90);
            Piece(Form.Column, x, 1.20f, -.487f, .093f, .025f, .093f, "262b3d", 0, 90);
            Piece(Form.Column, x, 1.389f, -.51f, .084f, .026f, .084f, "939bb4", 0, 90);
            Box(x, .50f, -.675f, .086f, 1, .093f, "333345");
        }
        _frame = saved * At(2.32f, 0, -1.53f);
        Bevel(0, .039f, 0, 1.015f, .078f, 1.46f, "675377");
        for (int s = -1; s <= 1; s += 2)
        {
            for (int t = -1; t <= 1; t += 2) Box(s * .487f, 1, t * .703f, .044f, 2, .044f, "40384a");
            Piece(Form.DisplayGlass, s * .487f, 1.01f, 0, .021f, 1.85f, 1.36f, "8ed6e5");
            Box(s * .487f, 1.974f, 0, .05f, .06f, 1.45f, lamp);
        }
        Piece(Form.DisplayGlass, 0, 1, .701f, .927f, 1.85f, .018f, "a8ede9");
        Box(0, 1, -.701f, .92f, 1.856f, .046f, "373046");
        Box(0, 1.975f, .70f, .944f, .063f, .047f, "ab72ec");
        Bevel(.37f, 1.01f, .727f, .027f, .285f, .033f, "dfc6a8");
        Disc(0, .109f, 0, .40f, .062f, .40f, "212631");
        Disc(0, .736f, 0, .048f, 1.20f, .048f, "303447");
        Bevel(0, 1.437f, 0, .119f, .24f, .11f, "e5c995");
        Piece(Form.Column, 0, 1.39f, .15f, .212f, .024f, .212f, "29283a", 0, 90);
        _frame = saved;
        Bevel(-2.314f, .50f, 1.65f, .91f, 1, .76f, "242434");
        for (int i = 0; i < 5; ++i) Box(-2.314f, .19f + i * .161f, 1.264f, .78f, .054f, .021f, i % 2 == 0 ? lamp : "ab72ec");
    }
}
