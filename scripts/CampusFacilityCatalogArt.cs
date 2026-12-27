using Godot;

internal partial class CampusView
{
    private bool DrawCatalogFacility(string art)
    {
        if (CampusFacilityCatalog.FindArt(art) is not {} facility) return false;
        switch (facility.Id) {
            case "garage_desk":
                Bench(1.38f, .88f, Cedar);
                Instrument(-.15f, -.16f, true, false);
                Box(-.12f, 1.02f, .23f, .59f, .07f, .25f, Cream);
                for (int i = 0; i < 3; i++) Box(.48f, 1.01f + .052f * i, .12f, .22f, .048f, .31f, i == 1 ? Brass : Iron);
                Chair(0, .63f, 0, "866148");
                if (_lod > 0) { CircuitBoard(.42f, -.12f, .31f, .24f); }
                break;
            case "open_studio":
                Bench(1.56f, .90f, "c7aa7d");
                for (int i = -1; i <= 1; i += 2) Instrument(i * .37f, -.14f, true, _snapshot.Year >= 2000);
                Box(0, 1.02f, .24f, .60f, .06f, .23f, Iron);
                Chair(0, .62f, 0, "2a827e");
                if (_lod > 0) { DeskKeyboard(0, .23f, .62f, Iron); Bevel(.53f,1.005f,.23f,.11f,.065f,.15f,"698a78"); }
                break;
            case "quiet_code":
                Bench(1.44f, .88f, "708b87");
                Box(0, 1.16f, -.43f, 1.52f, 1.66f, .11f, "344966");
                for (int side = -1; side <= 1; side += 2) Box(side * .71f, 1.10f, -.03f, .10f, 1.50f, .81f, "465e77");
                for (int i = 0; i < 6; i++) Box(-.56f + i * .22f, 1.78f, -.36f, .12f, .27f, .05f, "53677e");
                Instrument(-.05f, -.09f, true, _snapshot.Year >= 2000);
                Chair(0, .62f, 0, "415267");
                if (_lod > 0) { DeskKeyboard(-.05f, .21f, .53f, Iron); }
                break;
            case "legal_wing":
                Bench(1.53f, .87f, "77513f");
                Bevel(-.51f, 1.20f, -.13f, .38f, .44f, .34f, "5e473d");
                for (int i = 0; i < 4; i++) Box(-.64f + i * .082f, 1.28f, .04f, .068f, .35f, .07f, i % 2 == 0 ? "813f43" : "b49b74");
                Disc(.36f, 1.04f, -.08f, .39f, .09f, .30f, Brass);
                Box(.36f, 1.32f, -.08f, .048f, .53f, .05f, Brass);
                Box(.36f, 1.51f, -.08f, .54f, .045f, .045f, Brass);
                for (int i = -1; i <= 1; i += 2) {
                    Box(.36f + i * .22f, 1.40f, -.08f, .021f, .20f, .02f, Brass);
                    Disc(.36f + i * .22f, 1.29f, -.08f, .22f, .045f, .19f, Brass);
                }
                Box(.02f, 1.006f, .24f, .38f, .032f, .25f, Cream, -10);
                Chair(0, .62f, 0, "73453b");
                if (_lod > 0) { Box(-.02f,1.034f,.24f,.28f,.032f,.18f,"945d49",-10); Box(.18f,1.024f,.28f,.13f,.023f,.027f,Brass,18); }
                break;
            case "war_room":
                Bench(1.55f, .91f, "875a42");
                Box(0, 1.38f, -.44f, 1.49f, .89f, .072f, "324856");
                for (int i = 0; i < 5; i++) Box(-.48f + i * .22f, 1.62f - (i % 3) * .19f, -.39f, .29f, .075f, .025f, i % 2 == 0 ? Brass : "9dc3a1");
                Box(0, 1.01f, .11f, 1.06f, .035f, .46f, "8fa9a0", -4);
                for (int i = -1; i <= 1; i += 2) Chair(i * .43f, .53f, 0, "89664d");
                if (_lod > 0) { for(int k=0;k<5;k++) Disc(-.35f+k*.16f,1.055f,.08f+(k%2)*.10f,.085f,.062f,.085f,k<3?Cedar:Iron); }
                break;
            case "review_board":
                for (int i = -1; i <= 1; i += 2) {
                    Box(i * .64f, .23f, 0, .11f, .10f, .61f, Iron);
                    Box(i * .64f, .98f, -.06f, .065f, 1.45f, .07f, Iron);
                }
                Bevel(0, 1.43f, -.07f, 1.58f, .96f, .11f, Iron);
                Box(0, 1.44f, 0, 1.48f, .82f, .042f, "ece8cd");
                Box(-.42f, 1.58f, .026f, .35f, .19f, .025f, "548982");
                Box(.05f, 1.58f, .026f, .59f, .035f, .025f, Iron);
                Box(.38f, 1.46f, .026f, .16f, .26f, .025f, "ba7158");
                Box(0, 1.01f, .07f, 1.43f, .042f, .15f, Iron);
                if (_lod > 0) { for(int k=0;k<3;k++) Box(-.4f+k*.17f,1.045f,.094f,.12f,.033f,.038f,k==1?Brass:"547c79"); }
                break;
            case "atrium":
                Bevel(0, .21f, 0, 1.62f, .15f, 1.27f, "dabfa0");
                for (int side = -1; side <= 1; side += 2) {
                    for (int end = -1; end <= 1; end += 2) Box(side * .70f, 1.24f, end * .51f, .10f, 2.05f, .10f, Cream);
                    Piece(Form.Pane, side * .37f, 2.35f, 0, .80f, .06f, 1.26f, "92c5c1", 0, 0, -side * 18);
                    Box(side * .71f, 2.23f, 0, .09f, .08f, 1.26f, Brass);
                }
                Box(0, 2.47f, 0, .075f, .075f, 1.29f, Cream);
                Disc(0, .32f, 0, .75f, .14f, .63f, Iron);
                Disc(0, .40f, 0, .64f, .035f, .53f, "7db5b4");
                if (_lod > 0) { Disc(0,.50f,0,.14f,.19f,.14f,Brass); Piece(Form.Lens,0,.61f,0,.42f,.09f,.38f,"80ada1"); }
                break;
            case "scope_lab":
                Bench(1.50f, .90f, "a6b9ac");
                Bevel(-.17f, 1.32f, -.09f, .92f, .64f, .50f, "a0b1a0");
                Box(-.27f, 1.34f, .175f, .59f, .43f, .04f, "163f3b");
                for (int k = 0; k < 6; k++) {
                    float x = -.52f + k * .083f;
                    float y = k % 2 == 0 ? 1.27f : 1.40f;
                    Beam(new(x, y, .20f), new(x + .083f, 2.67f - y, .20f), .021f, .022f, "a2df78");
                }
                for (int i = 0; i < 3; i++) Piece(Form.Column, .20f, 1.14f + i * .14f, .19f, .082f, .06f, .082f, Cream, 0, 90);
                Box(.48f, 1.03f, .09f, .31f, .075f, .43f, "48735e");
                if (_lod > 0) { for(int k=0;k<3;k++) Box(.42f+k*.069f,1.088f,.10f,.042f,.045f,.16f,Iron); }
                break;
            case "mocap_stage":
                Bevel(0, .21f, 0, 1.65f, .10f, 1.35f, "3c444a");
                for (int side = -1; side <= 1; side += 2) {
                    float x = .60f * side, z = -.46f * side;
                    Beam(new(x, .28f, z), new(x, 1.72f, z), .054f, .054f, Iron);
                    for (int foot = -1; foot <= 1; foot += 2) Beam(new(x, .56f, z), new(x + foot * .18f, .27f, z + .09f), .045f, .045f, Iron);
                    Box(x, 1.79f, z, .30f, .19f, .24f, "242f39", -side * 28);
                    Piece(Form.Lens, x, 1.79f, z + .12f, .13f, .10f, .13f, "a2bad0", 0, 90);
                }
                Box(0, .273f, 0, .58f, .024f, .048f, "d8b752");
                Box(0, .274f, 0, .047f, .024f, .57f, "d8b752");
                // Suspended studio microphone above the marked capture area.
                Beam(new(-.60f, 1.56f, .46f), new(-.06f, 1.96f, .04f), .036f, .036f, Iron);
                Piece(Form.Lens, -.06f, 1.86f, .04f, .11f, .24f, .11f, "9ba3a3");
                if (_lod > 0) { for(int k=0;k<4;k++) Disc((k%2-.5f)*1.16f,.274f,(k/2-.5f)*.86f,.10f,.016f,.10f,Cream); }
                break;
            case "thermal_chamber":
                Bevel(0, 1.06f, -.05f, 1.34f, 1.77f, .87f, "7e999e");
                Bevel(-.15f, 1.12f, .40f, .85f, 1.30f, .11f, "566973");
                Box(-.15f, 1.28f, .47f, .61f, .53f, .04f, "8dbcc3");
                Box(.33f, .97f, .49f, .07f, .35f, .12f, Cream);
                for (int i = 0; i < 2; i++) Box(.49f, 1.50f - i * .18f, .41f, .19f, .11f, .05f, i == 0 ? "e37e54" : "7dbdcf");
                if (_lod > 0) { for(int k=0;k<4;k++) Box(-.14f,.69f+k*.058f,.464f,.51f,.026f,.027f,Iron); }
                break;
            case "eda_suite":
                for (int i = -1; i <= 1; i += 2) {
                    float x = i * .36f;
                    Bevel(x, 1.13f, 0, .67f, 1.90f, .91f, "384858");
                    for (int u = 0; u < 6; u++) {
                        float y = .44f + u * .245f;
                        Box(x, y, .47f, .51f, .15f, .04f, "61727c");
                        Box(x - .17f, y, .498f, .056f, .038f, .025f, u % 2 == 0 ? "90cba4" : Brass);
                    }
                }
                if (_lod > 0) { for(int k=0;k<2;k++) Disc(-.36f+k*.72f,2.096f,0,.37f,.045f,.37f,Iron); }
                break;
            case "materials_pilot":
                Bench(1.54f, .92f, "d0d2bd");
                Bevel(0, 1.17f, -.05f, 1.22f, .29f, .74f, "849b97");
                for (int i = -1; i <= 1; i += 2) {
                    Disc(i * .36f, 1.58f, -.06f, .40f, .55f, .40f, "b9c6bc");
                    Disc(i * .36f, 1.88f, -.06f, .49f, .09f, .49f, Brass);
                    Disc(i * .36f, 1.99f, -.06f, .10f, .19f, .10f, Iron);
                    Piece(Form.Column, i * .36f, 1.58f, .15f, .22f, .06f, .22f, "548c9a", 0, 90);
                }
                Box(0, 2.07f, -.06f, .82f, .08f, .08f, Iron);
                if (_lod > 0) { for(int k=0;k<2;k++) Beam(new(-.40f+k*.72f,1.54f,.187f),new(-.32f+k*.72f,1.64f,.187f),.025f,.018f,Cream); }
                break;
            case "canteen":
                Bevel(0, .65f, 0, 1.53f, .91f, .83f, "b38657");
                Box(0, 1.13f, 0, 1.60f, .11f, .95f, "a9b8aa");
                for (int i = -1; i <= 1; i++) {
                    Box(i * .43f, 1.21f, .08f, .37f, .06f, .44f, Iron);
                    Box(i * .43f, 1.25f, .08f, .30f, .04f, .36f, i == 0 ? "78945e" : "c78d4f");
                }
                for (int i = -1; i <= 1; i += 2) Box(i * .70f, 1.42f, -.30f, .035f, .58f, .04f, Iron);
                Piece(Form.Pane, 0, 1.67f, -.08f, 1.55f, .045f, .55f, "a1c6ba", 0, 14);
                if (_lod > 0) { for(int k=0;k<6;k++) Piece(Form.Lens,(k/2-1)*.43f+(k%2-.5f)*.14f,1.30f,.08f,.125f,.064f,.19f,k/2==1?"77895a":"bf8254"); }
                break;
            case "coffee_bar":
                Bevel(0, .66f, 0, 1.43f, .92f, .81f, "69483a");
                Box(0, 1.16f, 0, 1.47f, .11f, .91f, Cream);
                Bevel(-.18f, 1.60f, -.10f, .85f, .38f, .49f, "a75e46");
                for (int i = -1; i <= 1; i += 2) {
                    float x = -.18f + i * .23f;
                    Box(x, 1.38f, .05f, .07f, .17f, .12f, Iron);
                    Disc(x, 1.28f, .10f, .17f, .14f, .17f, Cream);
                }
                Disc(.52f, 1.38f, -.09f, .24f, .34f, .24f, Iron);
                Piece(Form.Lens, .52f, 1.67f, -.09f, .31f, .31f, .31f, "977554");
                if (_lod > 0) { Piece(Form.Column,-.18f,1.62f,.152f,.14f,.025f,.14f,Cream,0,90); Box(-.18f,1.635f,.173f,.021f,.068f,.018f,Iron,-12); }
                break;
            case "gym":
                Bevel(0, .34f, 0, 1.48f, .21f, .90f, "587b88");
                Box(0, .46f, 0, 1.28f, .045f, .68f, "33464b");
                for (int i = -1; i <= 1; i += 2) {
                    Beam(new(.39f, .42f, i * .39f), new(.58f, 1.26f, i * .39f), .07f, .07f, Iron);
                    Beam(new(.58f, 1.25f, i * .39f), new(-.06f, 1.14f, i * .39f), .055f, .055f, Iron);
                }
                Piece(Form.Bevel, .54f, 1.30f, 0, .32f, .13f, .84f, "88a5a5", 0, 0, 12);
                if (_lod > 0) { for(int k=0;k<6;k++) Box(-.51f+k*.16f,.487f,0,.023f,.014f,.57f,"617471"); }
                break;
            case "daycare":
                Bevel(0, .23f, 0, 1.58f, .11f, 1.17f, "a6bf96");
                for (int side = -1; side <= 1; side += 2) {
                    float x = side * .43f;
                    Box(x, .68f, -.25f, .43f, .77f, .48f, side == 1 ? "d8ac64" : "739db4");
                    for (int roof = -1; roof <= 1; roof += 2) Piece(Form.Block, x + roof * .12f, 1.12f, -.25f, .30f, .09f, .58f, "bf695b", 0, 0, -roof * 28);
                }
                Box(0, .76f, -.25f, .51f, .14f, .29f, Cream);
                Piece(Form.Bevel, .43f, .55f, .16f, .33f, .08f, .78f, "e0bd63", 0, 32);
                if (_lod > 0) { for(int k=0;k<3;k++) Box(-.43f,.37f+k*.17f,.021f,.29f,.04f,.08f,Cream); }
                break;
            case "central_green":
                Bevel(0, .22f, 0, 1.66f, .15f, 1.31f, "72965f");
                var planterFrame = _frame;
                _frame *= At(0, .77f, 0);
                Tree(-.29f, -.15f, .36f, 2);
                _frame = planterFrame;
                for (int side = -1; side <= 1; side += 2) Box(.34f + side * .24f, .37f, .34f, .063f, .24f, .18f, Iron);
                Bevel(.34f, .51f, .34f, .72f, .09f, .27f, Cedar);
                Box(.34f, .67f, .23f, .72f, .21f, .065f, Cedar);
                if (_lod > 0) { for(int k=0;k<4;k++) Box(.08f+k*.17f,.561f,.34f,.146f,.021f,.26f,"ad7752"); }
                break;
            case "shuttle_stop":
                Bevel(0, .23f, 0, 1.64f, .13f, 1.06f, "aaa596");
                for (int i = -1; i <= 1; i += 2) Box(i * .70f, 1.09f, -.38f, .06f, 1.70f, .06f, "23787b");
                Piece(Form.Pane, -.24f, 1.15f, -.39f, .86f, 1.29f, .05f, "a7cbcb");
                Box(0, 1.97f, 0, 1.72f, .13f, 1.12f, "3d8786");
                Box(.47f, 1.42f, -.32f, .35f, .63f, .06f, Cream);
                for (int i = 0; i < 4; i++) Box(.46f, 1.59f - .11f * i, -.28f, .24f - i * .027f, .028f, .018f, "478988");
                Bevel(-.16f, .55f, .02f, .89f, .14f, .29f, Cedar);
                for (int i = -1; i <= 1; i += 2) Box(-.16f + i * .34f, .39f, .02f, .08f, .27f, .15f, Iron);
                if (_lod > 0) { for(int k=0;k<3;k++) Box(-.48f+k*.31f,.79f,-.14f,.27f,.27f,.074f,"ad7959"); }
                break;
            default:
                return false;
        }
        M10FacilityArchitecture(facility.Id);
        return true;
    }
}
