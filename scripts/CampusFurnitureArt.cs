using Godot;

internal partial class CampusView
{
    private void Bench(float w,float d,string surface)
    {
        for (int side = -1; side <= 1; side += 2) {
            float x = side * (w / 2 - .10f);
            Box(x, .195f, 0, .11f, .07f, d - .12f, Iron);
            for (int end = -1; end <= 1; end += 2)
                Box(x, .51f, end * (d / 2 - .11f), .07f, .62f, .07f, Iron);
        }
        Box(0, .81f, 0, w - .09f, .11f, d - .08f, "4a5651");
        Bevel(0, .90f, 0, w, .14f, d, surface);
    }
    private void Chair(float x,float z,float yaw,string fabric)
    {
        var previous = _frame;
        _frame *= At(x, 0, z, yaw);
        for (int i = 0; i < 3; i++) Box(0, .23f, 0, .48f, .055f, .06f, Iron, i * 60);
        Disc(0, .37f, 0, .094f, .31f, .094f, Iron);
        Bevel(0, .55f, 0, .44f, .13f, .43f, fabric);
        Box(0, .69f, .178f, .10f, .33f, .064f, Iron);
        Piece(Form.Bevel, 0, .84f, .182f, .44f, .26f, .083f, fabric, 0, 6);
        _frame = previous;
    }
    private void Instrument(float x,float z,bool monitor,bool modern)
    {
        if (modern) {
            Bevel(x, .998f, z, .35f, .056f, .23f, Iron);
            Box(x, 1.11f, z - .035f, .094f, .20f, .083f, "8b9e97");
            Bevel(x, 1.36f, z, .68f, .39f, .075f, Iron);
            Box(x, 1.37f, z + .041f, .62f, .32f, .018f, "63898a");
            return;
        }
        // A deep cabinet and a proud bezel give the CRT its silhouette from the back as well.
        Bevel(x, 1.02f, z, .51f, .10f, .33f, "7a7b69");
        Bevel(x, 1.26f, z - .065f, .47f, .36f, .37f, monitor ? "b2aa8f" : "70847b");
        Bevel(x, 1.29f, z + .10f, .62f, .46f, .19f, monitor ? Cream : "99aba0");
        float screenX = monitor ? x : x - .06f;
        Bevel(screenX, 1.31f, z + .201f, monitor ? .50f : .40f, .32f, .040f, "2c4542");
        Box(screenX, 1.32f, z + .225f, monitor ? .43f : .34f, .25f, .019f, "507971");
        if (!monitor) {
            for (int i = 0; i < 2; i++)
                Piece(Form.Column, x + .221f, 1.22f + i * .14f, z + .20f, .087f, .056f, .087f, Iron, 0, 90);
        }
        if (_lod == 0) return;
        if (monitor) {
            for (int i = 0; i < 3; i++)
                Box(screenX - .06f, 1.38f - i * .052f, z + .238f, i == 1 ? .22f : .13f, .015f, .009f, "afc398");
        } else {
            float face = z + .238f;
            var trace = new Vector3(screenX - .14f, 1.32f, face);
            for (int i = 0; i < 4; i++) {
                var next = new Vector3(trace.X + .067f, i % 2 == 0 ? 1.38f : 1.28f, face);
                Beam(trace, next, .014f, .010f, "b4cf98");
                trace = next;
            }
        }
    }
    private void DeskKeyboard(float x, float z, float width, string casing)
    {
        Bevel(x, .998f, z, width, .056f, .20f, casing);
        for (int row = 0; row < 3; row++)
            Box(x - width * .06f, 1.032f, z - .058f + row * .045f, width * .67f, .016f, .024f, "68716b");
        Box(x + width * .37f, 1.032f, z, width * .12f, .016f, .12f, "758079");
    }
    private void CircuitBoard(float x, float z, float width, float depth)
    {
        Box(x, .995f, z, width, .05f, depth, "507d68");
        Bevel(x - width * .12f, 1.051f, z, width * .38f, .062f, depth * .38f, Iron);
        Box(x, 1.023f, z + depth * .41f, width * .62f, .015f, depth * .12f, Brass);
        for (int i = -1; i <= 1; i += 2)
            Disc(x + width * .31f, 1.066f, z + i * depth * .22f, .062f, .095f, .062f, "a3b1a9");
    }
    private void MicroscopeStation()
    {
        Bench(.80f, .76f, "b3beb1");
        Bevel(0, 1.02f, 0, .40f, .10f, .42f, Iron);
        Beam(new(0, 1.06f, -.12f), new(0, 1.52f, -.17f), .11f, .11f, "77928a");
        Box(0, 1.24f, .017f, .35f, .055f, .24f, Iron);
        Box(0, 1.279f, .035f, .16f, .018f, .071f, Cream);
        Beam(new(0, 1.54f, -.17f), new(0, 1.54f, .025f), .13f, .13f, "77928a");
        Beam(new(0, 1.38f, .06f), new(0, 1.66f, -.038f), .105f, .105f, Cream);
        Beam(new(0, 1.64f, -.031f), new(0, 1.73f, -.064f), .085f, .085f, Iron);
        Piece(Form.Column, .078f, 1.43f, -.15f, .13f, .07f, .13f, Iron, 0, 0, 90);
    }
    private void PenDisplayStation()
    {
        Bench(.80f, .76f, "a77d5a");
        Bevel(0, 1.07f, -.14f, .42f, .20f, .19f, Iron);
        Piece(Form.Bevel, 0, 1.125f, 0, .67f, .07f, .46f, Iron, 0, 24);
        Piece(Form.Block, 0, 1.164f, .017f, .59f, .018f, .37f, "779d97", 0, 24);
        Beam(new(-.19f, .991f, .28f), new(.16f, .991f, .245f), .027f, .027f, Iron);
    }
    private void Furniture(CampusProp p)
    {
        _frame=At(p.X,0,p.Z,p.Angle).ScaledLocal(CampusPieces.FurnitureScale(p));
        var kind=CampusPieces.Art(p);
        if(_lod==0 && CampusPieces.IsWorkstation(p)) {
            bool catalog=CampusPieces.CatalogSeat(p);
            var seat=CampusPieces.SeatSurface(p);
            Bevel(0,.57f,catalog?-.236f:0,catalog?1.08f:1.36f,.70f,catalog?.64f:.83f,"9b8268");
            Bevel(0,seat.Y-.06f,seat.Z,.44f,.12f,.43f,"506e65");
            _frame=Transform3D.Identity; return;
        }
        if(p.ComputerSeat!=null) {
            M10ComputerFurniture(p.ComputerModel);
            M10Computer(p.ComputerModel, p.FlatDisplay);
            _frame=Transform3D.Identity; return;
        }
        if(M10CatalogPiece(p.VisualId == OfficeFurniture.WorkstationId ? p.VisualId : kind) || DrawCatalogFacility(kind)){_frame=Transform3D.Identity;return;}
        switch(kind) {
            case "desk": case "Office":
                Bench(1.36f, .83f, "b78a60");
                Instrument(-.11f, -.15f, true, _snapshot?.Year >= 2000);
                DeskKeyboard(-.10f, .23f, .53f, Cream);
                Bevel(.31f, 1.012f, .23f, .10f, .078f, .16f, "6c7972");
                Disc(.50f, 1.06f, -.16f, .12f, .18f, .12f, "af6548");
                Chair(0, .64f, 0, "506e65");
                break;
            case "debug_terminal":
                Bench(.80f, .78f, "9aa99e");
                Instrument(0, -.105f, true, false);
                DeskKeyboard(0, .255f, .54f, Cream);
                break;
            case "microscope": MicroscopeStation(); break;
            case "pen_display": PenDisplayStation(); break;
            case "test_bench":
                Bench(.80f, .78f, "a4b1a5");
                Instrument(0, -.10f, false, false);
                CircuitBoard(0, .26f, .49f, .21f);
                break;
            case "Lab":
                Bench(1.52f, .91f, "b6c5bd");
                Instrument(-.32f, -.12f, false, false);
                CircuitBoard(.36f, .04f, .52f, .43f);
                break;
            case "tea_stand": case "token_table": case "map_table": case "light_table": case "Collaboration":Bench(1.54f,.78f,"ac7954");Chair(0,.54f,0,"a97c4d");Chair(0,-.54f,180,"a97c4d");Box(.24f,.987f,.04f,.33f,.023f,.22f,Cream,-12);break;
            case "lounge_chair": case "Amenity":
                Bevel(0,.32f,0,1.38f,.24f,.68f,Iron);for(int i=-1;i<=1;i+=2){Bevel(i*.30f,.52f,0,.56f,.21f,.59f,"81a18b");Bevel(i*.62f,.63f,0,.16f,.41f,.68f,"52786b");}Bevel(0,.79f,-.26f,1.24f,.47f,.19f,"628b79");break;
            case "arcade_cabinet": case "jukebox": case "claw_machine": case "arcade":
                Bevel(0,.66f,0,.79f,1.0f,.73f,"475367");Piece(Form.Bevel,0,1.36f,-.10f,.81f,.82f,.56f,"394752",0,-8);
                Piece(Form.Block,0,1.40f,.20f,.55f,.41f,.06f,"7aa79b",0,-8);Box(0,1.90f,-.06f,.87f,.24f,.68f,"b47747");Box(0,1.07f,.27f,.81f,.12f,.35f,Iron);Disc(.16f,1.16f,.28f,.07f,.09f,.07f,Brass);break;
            case "synth_keys": case "keyboard":
                Bench(1.22f,.55f,"936f53");Box(0,1.09f,0,1.05f,.19f,.46f,Iron);for(int i=0;i<12;i++){Box(-.47f+i*.085f,1.205f,.05f,.076f,.044f,.26f,Cream);if(i%7 is not (2 or 6))Box(-.43f+i*.085f,1.242f,-.015f,.043f,.055f,.13f,Iron);}break;
            case "studio_easel": case "pin_board": case "art":
                Beam(new(-.4f,.16f,.21f),new(-.16f,1.82f,-.13f),.085f,.085f,Cedar);Beam(new(.4f,.16f,.21f),new(.16f,1.82f,-.13f),.085f,.085f,Cedar);Beam(new(0,.16f,-.46f),new(0,1.62f,-.12f),.08f,.08f,Cedar);
                Bevel(0,1.24f,.02f,.92f,1.10f,.12f,Cream);Piece(Form.Column,.13f,1.40f,.10f,.44f,.035f,.44f,Brass,0,90);Box(-.13f,1.06f,.11f,.36f,.19f,.035f,"527f76");break;
            case "monitor":
                Bevel(0,.57f,0,.72f,.80f,.45f,Cedar);Instrument(0,-.04f,true,_snapshot.Year>=2000);break;
            case "partition":
                for(int side=-1;side<=1;side+=2){Box(side*.58f,.23f,0,.13f,.12f,.44f,Iron);Box(side*.58f,.96f,0,.07f,1.43f,.07f,Iron);}
                Bevel(0,1.02f,0,1.35f,1.17f,.11f,"6e9086");break;
            case "keyboard_wall":
                Bevel(0,.22f,0,1.38f,.12f,.44f,Iron);Bevel(0,1.13f,0,1.35f,1.77f,.15f,Cedar);
                for(int row=0;row<3;row++){
                    float y=.61f+row*.49f;Bevel(0,y,.09f,1.13f,.34f,.08f,Iron);
                    for(int line=0;line<3;line++)for(int key=0;key<10;key++)Box(-.48f+key*.105f,y-.098f+line*.095f,.15f,.088f,.074f,.06f,key<2?Brass:Cream);
                }break;
            case "sculpture":
                Bevel(0,.42f,0,.78f,.5f,.73f,Cedar);Disc(0,.72f,0,.62f,.12f,.60f,Iron);
                Piece(Form.Crown,0,1.12f,0,.61f,.79f,.56f,Brass,37,14);Piece(Form.Crown,.10f,1.65f,0,.37f,.51f,.41f,Glazing,-27,-17);break;
            case "hologram":
                Bench(1.58f,1.06f,Iron);Piece(Form.Pane,0,1.01f,0,1.43f,.06f,.93f,"76c4c0");
                for(int i=0;i<8;i++){float h=.18f+(i*5%7)*.08f;Piece(Form.Pane,-.52f+i%4*.33f,1.10f+h/2,-.21f+i/4*.39f,.21f,h,.21f,"73beb4");}break;
            case "plant":PotPlant();break;
            default: CatalogObject(kind);break;
        }
        _frame=Transform3D.Identity;
    }
}
