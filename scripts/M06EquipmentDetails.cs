using Godot;

internal partial class CampusView
{
    private void M06EquipmentDetails(string kind)
    {
        // Put identifying parts on upper faces as well as fronts: the floor camera sees both.
        switch(kind){
        case "desk":
            Bevel(-.30f,1.0f,-.12f,.33f,.065f,.24f,"687e73");Box(-.28f,1.042f,-.12f,.27f,.018f,.20f,Cream);
            Beam(new(.32f,.985f,-.14f),new(.32f,1.27f,-.14f),.042f,.042f,Iron);Piece(Form.Wedge,.27f,1.28f,-.14f,.22f,.11f,.17f,"66877c");break;
        case "meeting_table":
            Bevel(0,.905f,0,.49f,.035f,.17f,Iron);for(int s=-1;s<=1;s+=2)Box(s*.47f,.91f,0,.21f,.024f,.16f,Cream,s*10);break;
        case "chair":
            Bevel(0,1.02f,.185f,.31f,.13f,.093f,"58736f");Box(0,.94f,.185f,.085f,.15f,.055f,Iron);break;
        case "cabinet":
            Box(0,1.16f,0,.82f,.055f,.47f,"6a8178");Box(0,.12f,.253f,.63f,.078f,.024f,"63756c");break;
        case "parts_cabinet":
            for(int s=-1;s<=1;s+=2)Box(s*.37f,.97f,-.08f,.061f,.20f,.27f,"8d856a");
            Box(0,1.045f,-.18f,.76f,.059f,.076f,Cedar);break;
        case "locker":
            Piece(Form.Wedge,0,1.80f,0,.49f,.16f,.48f,"68888a");Box(.095f,1.20f,.28f,.12f,.066f,.015f,Cream);break;
        case "network":
            for(int j=0;j<3;j++){
                float x=-.27f+j*.15f,y=.57f+j*.23f;
                Beam(new(x,y+.20f,.29f),new(x+.033f,y,.33f),.033f,.035f,j==1?"c19153":"5c8689");
                Beam(new(x+.033f,y,.33f),new(x+.15f,y+.11f,.29f),.033f,.035f,j==1?"c19153":"5c8689");
            }
            Box(0,1.75f,0,.79f,.069f,.46f,"465e64");for(int i=0;i<3;i++)Box(0,1.79f,-.14f+i*.13f,.52f,.018f,.037f,"86a09a");break;
        case "build_rack":
            for(int s=-1;s<=1;s+=2){Disc(s*.17f,1.39f,0,.26f,.04f,.26f,"34484e");Disc(s*.17f,1.415f,0,.085f,.025f,.085f,"91a39a");Box(s*.37f,.65f,.276f,.04f,1.14f,.035f,"a29d82");}break;
        case "bookshelf":
            Box(0,1.59f,0,.90f,.065f,.48f,"ad885f");Piece(Form.Block,.25f,1.43f,.025f,.10f,.24f,.27f,"7a9585",0,0,-17);break;
        case "water_cooler":
            for(int i=0;i<2;i++)Disc(0,.99f+i*.15f,0,.375f,.032f,.375f,"88b3bc");Box(0,.415f,.214f,.275f,.037f,.066f,"849589");break;
        case "coat_rack":
            Piece(Form.Bevel,-.11f,1.28f,.05f,.23f,.43f,.095f,"697e87",0,0,13);Box(-.12f,1.13f,.055f,.25f,.06f,.10f,"828e8b");break;
        case "microphone":
            // A shock-mount hoop on the boom and a separate windscreen.
            Piece(Form.Column,.18f,1.43f,.01f,.16f,.040f,.16f,Brass,0,90);Piece(Form.Lens,.29f,1.56f,0,.145f,.13f,.145f,"415458");break;
        case "debug_terminal":
            Box(.28f,1.105f,.192f,.18f,.078f,.025f,"486762");Box(.29f,1.071f,.212f,.085f,.017f,.015f,"c5ba7b");break;
        case "monitors":
            Bevel(0,.994f,.18f,.53f,.034f,.137f,"47585b");Bevel(.37f,.99f,.18f,.085f,.042f,.13f,"5a6b69");break;
        case "devkit":
            for(int j=0;j<4;j++)Box(.20f,1.19f,-.11f+j*.055f,.26f,.017f,.024f,"333f43");
            Bevel(-.255f,1.15f,-.13f,.15f,.34f,.19f,"6b7b76");Box(-.255f,1.27f,-.024f,.088f,.037f,.023f,Brass);break;
        case "extinguisher":
            Piece(Form.Column,.049f,.633f,.045f,.086f,.036f,.086f,Cream,0,90);Box(-.04f,.61f,.07f,.043f,.075f,.022f,Brass);break;
        case "detector":
            for(int i=0;i<5;i++){float a=i*Mathf.Tau/5;Box(.091f*Mathf.Cos(a),.183f,.091f*Mathf.Sin(a),.04f,.018f,.022f,Iron,-Mathf.RadToDeg(a));}break;
        case "sprinkler":
            for(int i=0;i<4;i++)Box(0,.225f,0,.18f,.023f,.024f,Brass,45*i);break;
        case "generator":
            for(int i=0;i<4;i++)Box(.16f,.31f+i*.045f,.193f,.33f,.027f,.039f,"414f4c");Disc(.20f,.70f,.06f,.124f,.039f,.124f,Iron);
            Piece(Form.Column,-.21f,.49f,-.10f,.10f,.29f,.10f,"525d59",0,0,90);break;
        case "ups":
            Box(0,.755f,0,.35f,.035f,.42f,"6b807b");for(int j=0;j<3;j++)Box(0,.779f,-.12f+j*.086f,.24f,.014f,.030f,Iron);break;
        case "exhaust":
            for(int s=-1;s<=1;s+=2)Box(s*.26f,.32f,.194f,.023f,.49f,.031f,"788a82");
            Piece(Form.Column,0,.33f,-.18f,.47f,.16f,.47f,"98a89c",0,90);break;
        case "filter":
            Box(0,.69f,0,.68f,.061f,.34f,"b1b399");for(int s=-1;s<=1;s+=2)Box(s*.27f,.36f,.175f,.031f,.51f,.022f,Iron);break;
        case "recovery":
            Piece(Form.Block,0,.29f,.28f,.45f,.034f,.030f,Cream,0,0,27);Box(0,.42f,.281f,.28f,.035f,.031f,"a6b49a");break;
        case "printer":
            Piece(Form.Block,.03f,.46f,-.15f,.32f,.17f,.024f,Cream,0,-16);Box(.235f,.394f,.115f,.10f,.022f,.07f,Glazing);break;
        case "copier":
            Box(-.047f,1.012f,-.018f,.36f,.028f,.18f,"586e69");Box(-.047f,1.03f,-.002f,.26f,.014f,.15f,Cream);break;
        case "fax":
            Box(.123f,.29f,-.04f,.14f,.028f,.058f,Glazing);Box(.037f,.14f,.23f,.32f,.043f,.028f,Iron);break;
        case "alarm_panel":
            Piece(Form.Lens,0,.61f,-.02f,.16f,.13f,.16f,"ad5847");Box(.20f,.29f,.194f,.025f,.21f,.033f,Brass);break;
        }
    }
}
