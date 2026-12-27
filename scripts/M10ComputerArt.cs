using Godot;

internal partial class CampusView
{
    private void M10ComputerFurniture(string model)
    {
        // The desk height, facing, chair centre and seat surface stay on the original anchors.
        bool lab=model is "kit" or "graphics" or "rack";
        bool period=model is "terminal" or "business" or "home" or "luggable";
        Bench(1.36f,.83f,lab ? "909e93" : period ? "a57b51" : "bbae91");
        if (period) {
            Bevel(-.43f,.55f,-.06f,.37f,.68f,.62f,"896245");
            for(int drawer=0;drawer<2;drawer++) {
                Box(-.43f,.43f+drawer*.24f,.26f,.31f,.20f,.035f,"b28a61");
                Box(-.43f,.47f+drawer*.24f,.288f,.12f,.026f,.025f,Brass);
            }
            Box(.18f,.67f,-.32f,.71f,.31f,.055f,Cedar);
        } else if(lab) {
            Box(0,.34f,-.17f,1.11f,.07f,.39f,Iron);
            Bevel(.34f,.48f,-.16f,.34f,.23f,.30f,"738982");
            Box(.34f,.49f,.006f,.18f,.052f,.023f,Brass);
        } else {
            Box(0,.72f,-.31f,1.12f,.13f,.17f,"586b68");
            for(int side=-1;side<=1;side+=2) {
                Box(side*.54f,.49f,-.04f,.10f,.51f,.14f,"92a19b");
                Box(side*.54f,.23f,-.04f,.14f,.075f,.61f,Iron);
            }
        }
        Chair(0,.64f,0,lab ? "637b84" : period ? "897052" : "537971");
        if (period) {
            Box(0,.86f,.866f,.38f,.12f,.045f,"a38360");
        } else {
            for(int side=-1;side<=1;side+=2) {
                Box(side*.22f,.65f,.65f,.032f,.19f,.04f,Iron);
                Bevel(side*.22f,.74f,.64f,.066f,.05f,.18f,Iron);
            }
            if(!lab) Bevel(0,1.012f,.843f,.30f,.15f,.075f,"5d8178");
        }
    }

    private void M10Computer(string model, bool flat)
    {
        if (model == null) return;
        const string graphite = "455356", phosphor = "91b29a", ivory = "c0b399";
        switch (model) {
            case "kit":
                // Removable lid laid open, upright cards exposed on the rear bus.
                for(int card=0; card<3; card++) {
                    float x=(card-1)*.18f;
                    Box(x,1.34f,-.09f,.036f,.22f,.19f,"668969");
                    Box(x+.023f,1.36f,-.08f,.018f,.08f,.12f,Iron);
                }
                Bevel(0,1.12f,0,.67f,.30f,.44f,"587c84");
                Box(0,1.12f,.22f,.60f,.22f,.025f,Iron);
                for(int i=0;i<8;i++) {
                    Box(-.24f+i*.068f,1.16f,.239f,.030f,.028f,.016f,i%3==0?Brass:"b36450");
                    if(_lod>0) Piece(Form.Block,-.24f+i*.068f,1.066f,.25f,.018f,.065f,.024f,Cream,0,i%3==0?22:-22);
                }
                return;
            case "clamshell":
                for(int row=0;row<3;row++) Box(0,1.046f,-.043f+.049f*row,.43f,.012f,.030f,graphite);
                Bevel(.42f,1.003f,.06f,.18f,.06f,.22f,"996f55");
                Box(.42f,1.04f,.065f,.13f,.018f,.15f,ivory);
                Bevel(0,1.001f,.04f,.58f,.058f,.40f,graphite);
                Box(0,1.034f,.012f,.49f,.018f,.18f,"788882");
                Box(0,1.035f,.158f,.13f,.014f,.075f,Iron);
                Piece(Form.Bevel,0,1.197f,-.18f,.58f,.36f,.035f,graphite,0,-12);
                Piece(Form.Block,0,1.20f,-.158f,.51f,.286f,.016f,"779da0",0,-12);
                return;
            case "luggable":
                Bevel(0,1.21f,-.08f,.70f,.47f,.40f,"a69a7d");
                Bevel(-.14f,1.22f,.127f,.34f,.28f,.035f,Iron);
                Box(-.14f,1.22f,.15f,.27f,.21f,.017f,phosphor);
                for(int i=0;i<2;i++)Box(.19f,1.15f+i*.11f,.13f,.17f,.036f,.025f,Iron);
                foreach(int side in new[]{-1,1}) {
                    Box(side*.14f,1.51f,-.08f,.045f,.13f,.055f,Iron);
                    Box(side*.32f,1.22f,.13f,.039f,.40f,.04f,Cream);
                }
                Box(0,1.576f,-.08f,.32f,.045f,.055f,Iron);
                break;
            case "terminal":
                // Continuous hood above the green glass, with flared side cheeks.
                Box(0,1.536f,.09f,.61f,.057f,.26f,"766d54");
                for(int side=-1;side<=1;side+=2) Piece(Form.Bevel,side*.263f,1.36f,.13f,.055f,.32f,.14f,ivory,0,8);
                Bevel(0,1.08f,0,.61f,.20f,.52f,ivory);
                Bevel(0,1.34f,-.06f,.56f,.37f,.36f,ivory);
                Bevel(0,1.35f,.13f,.46f,.28f,.05f,"293e36");
                if(_lod>0)Box(-.11f,1.40f,.157f,.11f,.022f,.014f,phosphor);
                if (_lod>0) {
                    Box(-.02f,1.365f,.163f,.23f,.012f,.012f,"93b583");
                    Box(-.07f,1.328f,.163f,.14f,.012f,.012f,"93b583");
                }
                break;
            case "integrated":
                Bevel(0,1.09f,-.03f,.58f,.23f,.48f,"8d9b8d");
                Bevel(0,1.52f,-.14f,.48f,.075f,.29f,ivory);
                Box(0,1.562f,-.15f,.18f,.015f,.061f,graphite);
                Piece(Form.Column,-.16f,1.09f,.219f,.055f,.024f,.055f,Brass,0,90);
                Bevel(0,1.24f,-.09f,.54f,.54f,.39f,"9cac9d");
                Bevel(0,1.31f,.116f,.43f,.30f,.043f,Iron);
                Box(0,1.32f,.143f,.355f,.234f,.02f,phosphor);
                Box(-.06f,1.35f,.157f,.13f,.085f,.011f,"b1c9b5");
                Box(-.06f,1.381f,.166f,.13f,.015f,.010f,graphite);
                Box(.095f,1.073f,.218f,.22f,.028f,.025f,graphite);
                break;
            case "home":
                Instrument(-.095f,-.18f,true,flat);
                Bevel(.46f,1.035f,.08f,.27f,.125f,.35f,"875f43");
                Box(.46f,1.103f,.01f,.20f,.018f,.14f,graphite);
                for(int key=0;key<4;key++) Box(.375f+key*.055f,1.11f,.176f,.044f,.023f,.05f,Cream);
                Bevel(0,1.025f,.21f,.65f,.11f,.26f,"ad9578");
                if(_lod>0) Box(0,1.082f,.22f,.52f,.016f,.15f,"64554a");
                return;
            case "rack":
                for(int side=-1;side<=1;side+=2) {
                    Box(side*.45f,1.22f,-.025f,.04f,.50f,.62f,Iron);
                    Box(side*.445f,1.48f,-.025f,.09f,.036f,.62f,"7c9086");
                }
                for(int unit=0;unit<3;unit++) {
                    float y=1.04f+unit*.135f;
                    Bevel(0,y,-.06f,.84f,.13f,.56f,graphite);
                    Box(-.17f,y,.23f,.33f,.07f,.02f,"73827d");
                    Box(.29f,y,.23f,.046f,.043f,.02f,phosphor);
                }
                return;
            case "business":
                // A full-width horizontal system unit carries the CRT.
                Bevel(0,1.06f,-.105f,1.03f,.17f,.44f,ivory);
                var deskFrame=_frame;
                _frame*=At(0,.15f,0);
                Instrument(-.16f,-.15f,true,flat);
                _frame=deskFrame;
                Box(.37f,1.10f,.157f,.28f,.038f,.022f,Iron);
                Box(.34f,1.035f,.123f,.16f,.026f,.02f,graphite);
                break;
            case "graphics":
                Bevel(.39f,1.52f,-.08f,.39f,.085f,.45f,"5f526a");
                for(int side=-1;side<=1;side+=2) Box(.39f+side*.15f,1.23f,.15f,.045f,.43f,.055f,"897292");
                Bevel(.29f,1.012f,.26f,.22f,.075f,.22f,Iron);
                Piece(Form.Crown,.29f,1.074f,.26f,.14f,.10f,.14f,"a77b5b");
                Bevel(.39f,1.23f,-.08f,.35f,.51f,.43f,"76667d");
                for(int i=0;i<4;i++)Box(.39f,1.13f+i*.06f,.145f,.23f,.018f,.023f,Iron);
                if(flat) Instrument(-.18f,-.14f,true,true);
                else {
                    // Broad 4:3 CAD tube, deeper rear shell and front sunshade.
                    Bevel(-.19f,1.02f,-.15f,.47f,.10f,.31f,Iron);
                    Bevel(-.19f,1.31f,-.17f,.63f,.46f,.44f,"736b78");
                    Bevel(-.19f,1.33f,.06f,.73f,.50f,.10f,"625d6b");
                    Box(-.19f,1.34f,.12f,.60f,.38f,.03f,"45656c");
                    if(_lod>0) {
                        Beam(new(-.41f,1.21f,.142f),new(-.23f,1.44f,.142f),.022f,.015f,"99c5b3");
                        Beam(new(-.23f,1.44f,.142f),new(.036f,1.23f,.142f),.022f,.015f,"99c5b3");
                        Beam(new(.036f,1.23f,.142f),new(-.41f,1.21f,.142f),.022f,.015f,"99c5b3");
                    }
                }
                break;
            case "tower":
                Bevel(.40f,1.25f,.147f,.31f,.52f,.07f,"a1967f");
                Piece(Form.Column,.40f,1.18f,.193f,.18f,.023f,.18f,Iron,0,90);
                Piece(Form.Column,.40f,1.18f,.212f,.093f,.018f,.093f,"7e8a80",0,90);
                Bevel(.40f,1.28f,-.07f,.29f,.60f,.42f,ivory);
                Box(.40f,1.44f,.15f,.22f,.063f,.025f,Iron);
                Instrument(-.16f,-.14f,true,flat);
                break;
            case "thin":
                Bevel(.37f,1.09f,-.12f,.085f,.24f,.22f,graphite);
                Box(-.09f,1.14f,-.18f,.065f,.31f,.075f,Iron);
                Bevel(-.09f,.998f,-.16f,.34f,.05f,.24f,Iron);
                Bevel(-.09f,1.43f,-.15f,.91f,.46f,.042f,graphite);
                Box(-.09f,1.43f,-.121f,.85f,.385f,.016f,"779ea0");
                break;
            default: Instrument(-.11f,-.15f,true,flat); break;
        }
        DeskKeyboard(-.07f,.25f,.51f,model is "graphics" or "thin" ? graphite : Cream);
    }
}
