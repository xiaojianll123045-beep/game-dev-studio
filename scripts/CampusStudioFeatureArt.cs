using Godot;
using System;

internal partial class CampusView
{
    private void StudioPainting(float x, float y, float z, float scale)
    {
        var saved = _frame;
        _frame *= At(x, y, z, 0, scale);
        Bevel(0, 0, 0, 1.84f, .94f, .05f, "f8ead1");
        Box(0, 0, .028f, 1.75f, .85f, .013f, "75cbd2");
        Piece(Form.Column, .43f, .15f, .045f, .41f, .016f, .41f, "ffe17c", 0, 90);
        Piece(Form.Wedge, -.28f, -.105f, .068f, .025f, .59f, 1.17f, "8959a0", 90);
        Piece(Form.Wedge, .22f, -.19f, .097f, .024f, .45f, 1.19f, "ef745e", 90);
        Box(0, -.329f, .119f, 1.74f, .173f, .014f, "244d73");
        _frame = saved;
    }

    private void StudioArtRoom(bool active)
    {
        for (int s = -1; s <= 1; s += 2)
            Piece(Form.Block, 2.33f + .198f * s, .817f, -1.49f, .056f, 1.657f, .058f, "ae6838", 0, 0, s * 12);
        Box(2.33f, .879f, -1.41f, .96f, .078f, .17f, "db9050");
        Box(2.33f, 1.773f, -1.49f, .977f, .06f, .07f, "74503b");
        for (int j = -1; j <= 1; j++) Disc(2.33f + j * .33f, 1.711f, -1.49f, .117f, .09f, .117f, active ? "fff5b6" : "d5b98c");
        StudioPainting(2.33f, 1.17f, -1.4f, .531f);
        Bevel(-2.32f, .354f, 1.55f, .91f, .708f, 1.14f, "ecc38c");
        for (int i = 0; i < 6; i++)
        {
            float z = 1.112f + .17f * i;
            Box(-2.32f, .728f, z, .84f, .038f, .15f, StudioPigments[i]);
            Disc(-2.62f, .814f, z, .123f, .14f, .123f, StudioPigments[5 - i]);
            Bevel(2.34f, .12f + i * .148f, 1.58f, .83f, .141f, .86f, StudioPigments[5 - i]);
        }
        Box(2.34f, .964f, 1.58f, .907f, .066f, .92f, active ? "fff9cb" : "efe4d6");
    }

    private void StudioMachineRoom(string lamp)
    {
        var saved = _frame;
        for (int bay = 0; bay < 3; ++bay)
        {
            _frame = saved * At(bay == 1 ? -2.34f : 2.34f, 0, bay == 0 ? -1.54f : 1.54f, bay == 1 ? 90 : -90);
            for (int i = -1; i <= 1; i++)
            {
                float x = i * .485f;
                Bevel(x, .886f, 0, .469f, 1.77f, .73f, "1f3049");
                Box(x, .89f, .369f, .388f, 1.58f, .025f, "101d30");
                for (int row = 0; row < 6; row++)
                {
                    float y = .238f + .248f * row;
                    Box(x, y, .388f, .35f, .116f, .021f, "39536c");
                    Box(x - .061f, y, .403f, .17f, .037f, .013f, row % 3 == 0 ? "367cb4" : lamp);
                }
                Disc(x, 1.785f, 0, .37f, .044f, .37f, "101f35");
                for (int k = -1; k <= 1; k++) Box(x + k * .086f, 1.814f, 0, .034f, .015f, .29f, "63849b");
            }
            Bevel(0, 1.87f, -.282f, 1.433f, .192f, .163f, "8ca2af");
            Box(0, 1.974f, -.282f, 1.37f, .018f, .07f, lamp);
        }
        _frame = saved;
    }

    private void StudioBoardroom(string lamp)
    {
        // Join the rear pair into a continuous collaboration bench with a recessed brass spine.
        Box(-1.745f, .716f, -1.84f, .039f, .076f, .625f, "ce9853");
        Bevel(-1.745f, .74f, -2.219f, 2.06f, .084f, .106f, "513329");
        Bevel(2.32f, .375f, -1.61f, .85f, .75f, 1.24f, "805038");
        Box(2.32f, .784f, -1.61f, .94f, .068f, 1.37f, "cf9951");
        for (int i = 0; i < 3; ++i) Box(2.34f, .831f, -2.017f + i * .38f, .47f, .025f, .286f, i == 1 ? "296965" : "f2e2bd", i * 4);
        for (int s = -1; s <= 1; s += 2)
        {
            Bevel(s * 2.36f, .329f, 1.77f, .826f, .659f, .744f, "694133");
            Disc(s * 2.36f, .938f, 1.77f, .042f, .56f, .042f, "cf9951");
            Piece(Form.Crown, s * 2.36f, 1.27f, 1.77f, .48f, .32f, .48f, lamp);
        }
        // Support the board independently of any adjoining wall.
        for (int s = -1; s <= 1; s += 2) Box(2.36f + s * .32f, .965f, -2.28f, .035f, .35f, .036f, Brass);
        Box(2.36f, 1.52f, -2.28f, .91f, .804f, .053f, "faedda");
        for (int i = 0; i < 3; ++i) Box(2.22f, 1.32f + .17f * i, -2.244f, .439f, .046f, .02f, StudioPigments[i]);
    }

    private void StudioCafe(string lamp)
    {
        Bevel(2.34f, .43f, -1.55f, .85f, .86f, 1.25f, "b67e4f");
        Bevel(2.34f, .912f, -1.55f, .947f, .105f, 1.41f, "f0ce98");
        Bevel(2.34f, 1.239f, -1.899f, .605f, .54f, .51f, "34594b");
        Box(2.34f, 1.385f, -1.562f, .565f, .209f, .19f, "d3d3b7");
        Disc(2.340f, 1.053f, -1.49f, .158f, .175f, .158f, "f7e4b9");
        Box(2.34f, 1.413f, -1.455f, .318f, .049f, .026f, lamp);
        Bevel(-2.34f, .618f, 1.66f, .879f, 1.236f, .91f, "507e6d");
        for (int i = -1; i <= 1; i++)
        {
            Box(-2.34f + i * .223f, .715f, 1.198f, .157f, .38f, .021f, StudioPigments[i + 1]);
            Disc(-2.34f + i * .223f, 1.331f, 1.59f, .117f, .19f, .117f, "fbe0ac");
        }
        Piece(Form.DisplayGlass, -2.34f, .753f, 1.166f, .737f, .74f, .029f, "bdede3");
        Bevel(2.36f, .337f, 1.71f, .877f, .49f, 1.03f, "498069");
        Bevel(2.704f, .696f, 1.71f, .198f, .615f, 1.039f, "386750");
        Bevel(2.45f, .745f, 1.975f, .29f, .304f, .344f, "f6b957");
        Disc(2.735f, .04f, .918f, .167f, .08f, .167f, "664e3a");
        Disc(2.735f, .805f, .918f, .035f, 1.54f, .035f, "b48b4c");
        Piece(Form.Crown, 2.735f, 1.67f, .918f, .231f, .32f, .239f, lamp);
        Disc(2.29f, .169f, .953f, .315f, .338f, .315f, "e7aa76");
        for (int i = 0; i < 7; i++)
        {
            float a = i * Mathf.Tau / 7;
            Piece(Form.Crown, 2.29f + .103f * Mathf.Cos(a), .717f + .048f * (i % 3), .953f + .091f * Mathf.Sin(a),
                .176f, .92f, .167f, i % 2 == 0 ? "488457" : "83b94b", i * 51, 0, 9);
        }
    }

    private void StudioFeature(BonusRoom type, string lamp)
    {
        if (type == BonusRoom.ArtStudio) { StudioPainting(0, 1.749f, 0, 1.043f); return; }
        if (type == BonusRoom.Lounge)
        {
            Box(0, 1.609f, 0, 1.99f, .114f, .157f, "89522e");
            for (int i = -2; i <= 2; i++) Piece(Form.Crown, i * .369f, 1.834f, 0, .35f, .405f, .19f, i % 2 == 0 ? "397859" : "8eb552");
            return;
        }
        Bevel(0, 1.777f, 0, 2.074f, .869f, .087f, "202637");
        if (type == BonusRoom.AudioLab)
        {
            for (int i = -9; i <= 9; ++i)
            {
                float h = .09f + .61f * MathF.Abs(MathF.Sin(i * 1.82f) * MathF.Cos(i * .336f));
                Box(i * .099f, 1.777f, .057f, .059f, h, .025f, i < 0 ? "bb74ed" : lamp);
            }
            return;
        }
        Box(0, 1.777f, .048f, 1.97f, .76f, .014f, type == BonusRoom.MeetingRoom ? "f4ebce" : "153452");
        for (int i = 0; i < 8; i++)
        {
            float h = .15f + (i * 5 % 8) * .061f;
            Box(-.815f + i * .226f, 1.464f + h / 2, .061f, .144f, h, .01f,
                type == BonusRoom.MeetingRoom ? (i < 4 ? "277471" : "cc7648") : lamp);
        }
    }
}
