using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal partial class CampusView
{
    private static readonly Lazy<System.Text.Json.JsonElement> GarageStyle = new(() =>
        System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(Godot.FileAccess.GetFileAsString("res://assets/ui/starter_garage.json")));
    private static float GarageMetric(string key) => GarageStyle.Value.GetProperty(key).GetSingle();
    private void StarterGarageGrounds()
    {
        var style = GarageStyle.Value;
        var rules = GameManager.OfficeSpaceRules;
        float w = rules.StarterWidth, d = rules.StarterDepth;
        foreach (var part in style.GetProperty("parts").EnumerateArray())
        {
            string tint = part[0].GetString()=="slab" ? M07Concrete[M07Decade] : style.GetProperty(part[7].GetString()).GetString();
            Box(part[1].GetSingle()*w, part[2].GetSingle(), part[3].GetSingle()*d,
                part[4].GetSingle()*w, part[5].GetSingle(), part[6].GetSingle()*d, tint);
        }
        // Adapt the original Garage's masonry, glazed sash, shutter and cedar king-post trusses to one bay.
        var masonry = style.GetProperty("masonry");
        float course = masonry.GetProperty("courseHeight").GetSingle(), brick = masonry.GetProperty("brickLength").GetSingle();
        float mortar = masonry.GetProperty("mortar").GetSingle(), relief = masonry.GetProperty("relief").GetSingle();
        var tones = masonry.GetProperty("tones");
        var parts = style.GetProperty("parts");
        float wallHeight = parts[2][5].GetSingle();
        void Bond(float length, bool back)
        {
            for (int row = 0; (row+1)*course <= wallHeight; row++)
                for (float start = -(row%2)*brick/2; start < length; start += brick)
                {
                    float lo = Math.Max(0,start), hi = Math.Min(length,start+brick);
                    if (hi-lo <= mortar) continue;
                    float u=(lo+hi)/2, y=(row+.5f)*course;
                    string tone=tones[(row*2+(int)((start+brick)/brick))%tones.GetArrayLength()].GetString();
                    if (back) Box(u,y,parts[2][6].GetSingle()*d/2,hi-lo-mortar,course-mortar,relief,tone);
                    else Box(parts[3][4].GetSingle()*w/2,y,u,relief,course-mortar,hi-lo-mortar,tone);
                }
        }
        Bond(w,true); Bond(d,false);
        var sash=style.GetProperty("sash");
        Sash(w*sash[0].GetSingle(),sash[1].GetSingle(),d*sash[2].GetSingle(),sash[3].GetSingle(),sash[4].GetSingle());
        var door=parts[9];
        float dx=door[1].GetSingle()*w, dy=door[2].GetSingle(), dz=(door[3].GetSingle()+door[6].GetSingle()/2)*d;
        float dw=door[4].GetSingle()*w, dh=door[5].GetSingle();
        int leaves=style.GetProperty("shutter").GetProperty("leaves").GetInt32();
        for (int i=0;i<leaves;i++) Box(dx,dy-dh/2+(i+.5f)*dh/leaves,dz,dw,dh/leaves-mortar,relief,i%2==0?style.GetProperty("Metal").GetString():style.GetProperty("LightMetal").GetString());
        int lights=style.GetProperty("shutter").GetProperty("lights").GetInt32();
        for (int i=0;i<lights;i++) Box(dx+dw*((i+.5f)/lights-.5f),dy+dh/4,dz+relief,dw/(lights+2),dh/leaves,relief,Glazing);
        var truss=style.GetProperty("truss");
        float eave=truss.GetProperty("eave").GetSingle(), ridge=truss.GetProperty("ridge").GetSingle(), beam=truss.GetProperty("beam").GetSingle();
        foreach(var station in truss.GetProperty("stations").EnumerateArray())
        {
            float z=station.GetSingle()*d;
            Vector3 left=new(0,eave,z), right=new(w,eave,z), peak=new(w/2,ridge,z);
            Beam(left,peak,beam,beam,Cedar); Beam(peak,right,beam,beam,Cedar); Beam(left,right,beam,beam,Cedar);
            Beam(new(w/2,eave,z),peak,beam,beam,Cedar);
            foreach(float x in new[]{0f,w}) Box(x,eave/2,z,beam,eave,beam,Cedar);
        }
        var roof=style.GetProperty("roof");
        float pitch=Mathf.RadToDeg(Mathf.Atan2(ridge-eave,w/2)), slope=new Vector2(w/2,ridge-eave).Length();
        float cover=roof.GetProperty("depthFraction").GetSingle()*d;
        for(int side=0;side<2;side++) Piece(Form.Block,w*(.25f+side*.5f),(ridge+eave)/2+beam/2,cover/2,slope,beam,cover,M07RoofMetal[M07Decade],0,0,side==0?pitch:-pitch);
        var lamp=style.GetProperty("lamp");
        float drop=lamp.GetProperty("drop").GetSingle(), span=lamp.GetProperty("length").GetSingle(), lampZ=truss.GetProperty("stations")[1].GetSingle()*d;
        for(int side=-1;side<=1;side+=2) Beam(new(w/2+span*side/3,eave,lampZ),new(w/2+span*side/3,eave-drop,lampZ),mortar,mortar,Iron);
        Bevel(w/2,eave-drop,lampZ,span,beam,beam*2,Iron);
        Box(w/2,eave-drop-beam/2,lampZ,span-beam,mortar,beam,Cream);
        M07ServiceBay(w,d,dx,dz,dw);
        M07GarageFitout(w,d,dx,dz,dw,eave,ridge,cover);
    }

    private void M07ServiceBay(float w,float d,float door,float face,float width)
    {
        int era=Math.Clamp((_snapshot.BuiltYear-1970)/10,0,5);
        string accent=era switch {0=>"986035",1=>"908550",2=>"777f92",3=>"466f78",4=>"506b62",_=>"365c66"};
        // Everything above slab height stays on the perimeter. Leave the door and window clear.
        for(int i=1;i<3;i++) Box(w*i/3,.058f,d/2,.018f,.005f,d-.16f,"91897d");
        Box(w/2,.058f,d*.55f,w-.16f,.005f,.019f,"91897d");
        Box(door,2.32f,face,width+.16f,.20f,.23f,accent);
        for(int side=-1;side<=1;side+=2) Box(door+side*width*.51f,1.13f,face+.026f,.082f,2.17f,.10f,Iron);
        float z=d*.62f;
        Box(.21f,.83f,z,.40f,.115f,1.66f,Cedar);
        Box(.16f,.45f,z+.47f,.28f,.64f,.60f,accent);
        Box(.16f,.45f,z-.68f,.16f,.70f,.11f,Iron);
        Box(.11f,1.64f,z+.32f,.10f,.86f,.93f,"7a624c");
        // Each period has a different silhouette on the same cantilever bench.
        float machine=z-.44f;
        void Case(float y,float depth,float height,float length,string tone)=>Bevel(.20f,y,machine,depth,height,length,tone);
        void Face(float y,float along,float height,float length,string tone,float x=.376f)=>Box(x,y,machine+along,.032f,height,length,tone);
        switch(era){
            case 0: // Wood-cased reel deck, two exposed spools.
                Case(1.20f,.34f,.60f,.66f,"996942");
                for(int i=-1;i<=1;i+=2) Piece(Form.Column,.39f,1.30f,machine+i*.155f,.22f,.045f,.22f,"c5bd9a",0,0,90);
                Face(1.03f,0,.07f,.39f,Iron);break;
            case 1: // Luggable computer with a recessed phosphor screen and floppy slot.
                Case(1.14f,.34f,.49f,.69f,"d0bc8e");Face(1.17f,-.09f,.26f,.32f,"3b6052");Face(1.18f,.20f,.05f,.16f,Iron);break;
            case 2: // Horizontal desktop and a separate deep CRT.
                Case(.98f,.37f,.16f,.68f,Cream);Case(1.27f,.33f,.42f,.46f,"b5b8ac");Face(1.28f,0,.28f,.32f,"536d82");break;
            case 3: // Flat LCD on a pedestal, paired with a small upright tower.
                Case(.94f,.31f,.08f,.32f,Iron);Case(1.07f,.06f,.23f,.09f,Iron);Case(1.32f,.085f,.35f,.49f,Iron);Face(1.33f,0,.28f,.43f,Glazing,.25f);Bevel(.19f,1.10f,machine+.39f,.30f,.40f,.16f,"a6afac");break;
            case 4: // Open portable with a low keyboard deck.
                Case(.93f,.36f,.06f,.60f,"a7b4ab");Piece(Form.Bevel,.10f,1.11f,machine,.045f,.35f,.59f,Iron,0,0,8);Face(1.12f,0,.25f,.48f,"688e90",.14f);break;
            default: // Open-frame desktop printer and its suspended print head.
                Case(.94f,.35f,.10f,.58f,Iron);
                for(int side=-1;side<=1;side+=2)Box(.20f,1.23f,machine+side*.25f,.06f,.53f,.065f,accent);
                Box(.20f,1.48f,machine,.08f,.08f,.56f,accent);Box(.20f,1.34f,machine+.05f,.14f,.19f,.12f,Iron);Bevel(.23f,1.04f,machine,.18f,.12f,.20f,"c98750");break;
        }
        if(_lod<2)return;
        for(int i=0;i<4;i++){
            float u=z+.03f+i*.18f;float top=1.85f-i%2*.09f;
            Box(.18f,top-.12f,u,.045f,.27f,.045f,Cream);
            Bevel(.19f,top-.30f,u,.07f,.13f,.079f,i%2==0?accent:"aa5d3e");
            Box(.317f,.32f+.12f*i,z+.47f,.025f,.035f,.22f,Iron);
        }
        for(int i=0;i<2;i++){
            float u=d*.26f;Box(.17f,1.28f+i*.42f,u,.27f,.07f,.91f,Cedar);
            for(int k=0;k<3;k++)Bevel(.15f,1.42f+i*.42f,u-.31f+k*.28f,.20f,.22f+k*.04f,.23f,k==1?accent:Cream);
        }
        Beam(new(.14f,2.32f,d*.19f),new(.14f,2.15f,d*.42f),.037f,.037f,Iron);
        Beam(new(.14f,2.15f,d*.42f),new(.14f,2.32f,d*.72f),.037f,.037f,Iron);
        Disc(.73f,.062f,z,.40f,.006f,.24f,"a49a87");Disc(.97f,.063f,z+.13f,.12f,.006f,.10f,"a49a87");
    }
    private void Garage()
    {
        bool timber = _snapshot.Facade == "wood";
        string backing = timber ? "75553e" : "aa8265";
        Box(12,1.54f,-.10f,24.3f,2.85f,.35f,backing);Box(-.16f,1.54f,7,.37f,2.85f,14.4f,backing);
        if (timber) {
            for (int row = 0; row < 9; row++) {
                float y = .34f + row * .30f;
                string board = row % 3 == 0 ? "af855e" : "ba926c";
                Box(12, y, .10f, 24.1f, .276f, .07f, board);
                Box(.045f, y, 7, .07f, .276f, 14.1f, board);
            }
        } else if (_lod > 0) {
            for(int row=0;row<8;row++) {
                for(int i=0;i<24;i++){float x=.49f+i+(row%2)*.48f;if(x>23.7f || M07BrickCovered(x,.36f+row*.30f))continue;Box(x,.36f+row*.30f,.103f,.95f,.256f,.06f,(i+row*2)%5==0?"ba8667":(i+row)%3==0?"a46b50":"b47654");}
                for(int i=0;i<14;i++){float z=.49f+i+(row%2)*.48f;if(z<13.8f)Box(.052f,.36f+row*.30f,z,.07f,.256f,.95f,(row+i)%4==0?"a66d52":"b7825c");}
            }
        }
        for(int i=0;i<5;i++) {float x=2+i*4.15f;if(i==3)continue;Sash(x,1.78f,.22f,2.64f,1.30f);}
        for(int i=0;i<=4;i++){float x=.2f+5.9f*i;Box(x,1.75f,.24f,.23f,3.18f,.34f,"704d38");}
        Box(12,3.30f,-.05f,24.64f,.25f,.64f,Iron);
        Box(-.12f,3.3f,7,.57f,.26f,14.5f,Iron);
        for(int i=0;i<3;i++) {
            float z=.16f+i*2.60f;
            Beam(new(-.2f,3.22f,z),new(2.96f,4.54f,z),.15f,.18f,Cedar);
            Beam(new(2.96f,4.54f,z),new(6.12f,3.22f,z),.15f,.18f,Cedar);
            Beam(new(-.1f,3.23f,z),new(6.08f,3.23f,z),.12f,.16f,Cedar);
            Beam(new(2.96f,3.23f,z),new(2.96f,4.48f,z),.13f,.15f,Cedar);
        }
        for(int i=0;i<2;i++){
            float x=-.1f+i*6.16f;
            Box(x,1.71f,5.36f,.19f,3.06f,.22f,"75503b");
            Beam(new(x,2.71f,5.36f),new(x+(i==0?.46f:-.46f),3.24f,5.36f),.12f,.15f,Cedar);
        }
        Box(.09f,1.79f,2.71f,.22f,1.1f,1.70f,"604c3c");
        for(int i=0;i<5;i++){
            float z=2.09f+i*.30f;
            Box(.235f,1.78f,z,.075f,.41f,.064f,i%2==0?"d1bfa3":"9eaaa3");
            Box(.248f,1.57f,z,.09f,.15f,.094f,i%2==0?"b86640":"526863");
        }
        Beam(new(2.96f,4.53f,-.24f),new(2.96f,4.53f,5.5f),.13f,.19f,Iron);
        Piece(Form.Block,1.34f,3.92f,.55f,3.57f,.13f,1.9f,"506f6b",0,0,23);
        Piece(Form.Block,4.56f,3.92f,.55f,3.57f,.13f,1.9f,"597976",0,0,-23);
        M07LegacyWorkshop();
        // Enamel sign: a rising sun and three dark mountain peaks cut from sheet metal.
        Box(14.2f,1.94f,.25f,3.95f,2.0f,.23f,Iron);Box(14.2f,1.94f,.39f,3.78f,1.81f,.07f,"ebcf94");
        Piece(Form.Column,14.73f,2.12f,.45f,1.05f,.055f,1.05f,"c47743",0,90);
        for(int i=0;i<3;i++){Beam(new(12.42f+i*.80f,1.38f,.50f),new(13.12f+i*.80f,2.14f,.50f),.14f,.08f,Iron);Beam(new(13.12f+i*.80f,2.14f,.50f),new(13.82f+i*.80f,1.38f,.50f),.14f,.08f,Iron);}
        Box(20.8f,1.51f,.24f,4.32f,2.75f,.26f,Iron);
        for(int i=0;i<9;i++)Box(20.8f,.37f+i*.281f,.41f,4.04f,.253f,.12f,i%2==0?"8a9a91":"9eaaa0");
        for(int i=0;i<3;i++)Box(19.81f+i,2.06f,.49f,.76f,.23f,.06f,"486568");
        // An enamel task lamp, service counter and test equipment are fixed to the shell.
        Box(.32f,.97f,4.68f,.56f,.15f,1.66f,"a67b56");
        for(int k=0;k<2;k++)Beam(new(.08f,.52f,4.02f+k*1.29f),new(.56f,.90f,4.02f+k*1.29f),.085f,.085f,Iron);
        Bevel(.31f,1.27f,4.51f,.40f,.42f,.56f,"b5b6a2");Box(.53f,1.30f,4.46f,.041f,.27f,.33f,Iron);
        Box(.556f,1.31f,4.47f,.015f,.17f,.23f,Glazing);
        Disc(.36f,1.17f,5.15f,.19f,.26f,.19f,Cream);Disc(.36f,1.31f,5.15f,.14f,.018f,.14f,"6b4a36");
        for(int k=0;k<2;k++)Disc(2.23f+k*1.4f,3.02f,2.76f,.032f,.55f,.032f,Iron);
        Bevel(2.93f,2.73f,2.76f,1.90f,.11f,.24f,"596d62");Box(2.93f,2.66f,2.76f,1.78f,.047f,.16f,"f5dbab");
        // Fittings along the masonry keep the garage's usable floor clear.
        Box(.21f,1.59f,8.07f,.28f,1.73f,1.21f,Iron); Box(.38f,1.59f,8.07f,.09f,1.55f,1.07f,"62897d");
        for(int i=0;i<6;i++)Box(.441f,1.08f+i*.15f,8.07f,.026f,.045f,.73f,Iron);
        Beam(new(.28f,2.49f,8.09f),new(.28f,2.76f,8.09f),.08f,.08f,Iron);
        Beam(new(.28f,2.76f,8.09f),new(.28f,2.76f,2.10f),.08f,.08f,Iron);
        Box(4.03f,1.84f,.25f,.97f,1.30f,.16f,Iron); Box(4.03f,1.84f,.36f,.84f,1.14f,.08f,"e2cfa6");
        Piece(Form.Column,4.04f,2.02f,.42f,.52f,.035f,.52f,"b86c4a",0,90);
        for(int i=0;i<3;i++)Box(4.03f,1.65f-i*.09f,.42f,.50f-i*.08f,.025f,.03f,Iron);
        // Narrow archive shelves mount directly to the side wall.
        for(int bay=0;bay<2;bay++){
            float z=6.12f+bay*4.19f;
            for(int tier=0;tier<3;tier++){
                float y=.55f+tier*.53f;
                Box(.22f,y,z,.43f,.083f,1.55f,Cedar);
                for(int k=0;k<5;k++){
                    float h=.22f+(k*3+tier)%4*.055f;
                    Box(.195f,y+.05f+h*.5f,z-.56f+k*.24f,.30f,h,.178f,(k+tier)%3==0?"5b7975":(k+tier)%3==1?"cea46d":"a76347");
                    Box(.35f,y+.14f,z-.56f+k*.24f,.018f,.045f,.12f,Cream);
                }
            }
        }
        // Wall-mounted fittings remain beyond the playable grid.
        for(int i=0;i<4;i++){float z=3.0f+i*3.0f;Box(.09f,1.26f,z,.34f,.15f,2.15f,"58483c");for(int k=0;k<4;k++)Bevel(.10f,1.51f,z-.65f+k*.43f,.24f,.39f,.34f,k%2==0?"b29460":"476e6a");}
    }
    private void Sash(float x,float y,float z,float w,float h)
    {
        Box(x,y,z,w,h,.18f,Iron);Piece(Form.Pane,x,y,z+.11f,w-.17f,h-.17f,.055f,Glazing);
        Box(x,y,z+.18f,.065f,h,.08f,Iron);Box(x,y+.13f*h,z+.18f,w,.055f,.08f,Iron);
        Box(x,y-.51f*h,z+.08f,w+.24f,.105f,.45f,Cream);
    }
    private void WorkshopApron()
    {
        M07LoadingLane();
        // The original garage is a small timber bay inside the expandable floor.
        for(int j=0;j<11;j++){
            float z=.28f+j*.48f;
            for(int k=0;k<3;k++)Box(1.0f+k*1.94f,.172f,z,1.918f,.025f,.462f,(j+2*k)%4==0?"bc9271":(j+k)%3==0?"c6a17d":"cfaa87");
        }
        // Loading apron behind the garage with stacked delivery crates and a small service canopy.
        Box(15,-.25f,-2.15f,14,.32f,3.62f,"a5a18c");
        for(int i=0;i<5;i++){
            float x=10.3f+i%3*1.50f,z=-2.95f+i/3*1.36f;float h=i==2?1.44f:.91f;
            Bevel(x,h*.5f-.06f,z,1.35f,h,1.12f,"a88058");
            for(int k=0;k<2;k++)Box(x-.42f+k*.84f,h-.04f,z,.084f,.052f,1.17f,"52665b");
            Beam(new(x-.6f,.01f,z+.57f),new(x+.6f,h-.15f,z+.57f),.075f,.06f,"c39e71");
        }
        for(int i=0;i<3;i++){float x=17+i*1.75f;Box(x,1.02f,-3.1f,.14f,2.2f,.14f,Iron);}
        Piece(Form.Block,18.75f,2.16f,-2.48f,4.14f,.15f,1.60f,"6a817a",0,7);
        Box(18.75f,2.05f,-3.22f,4.20f,.12f,.12f,Iron);
        for(int i=0;i<3;i++){
            float x=17+i*1.75f;
            Beam(new(x,1.55f,-3.1f),new(x,2.16f,-2.43f),.09f,.09f,Iron);
            Box(x,.26f,-3.10f,.21f,.55f,.21f,"bd914d");
        }
        // Service drums sit under the canopy, clear of the delivery lane.
        for(int i=0;i<3;i++){
            float x=17.47f+i*.82f;float z=-2.60f+i%2*.30f;
            Disc(x,.38f,z,.62f,.91f,.62f,i==1?"aa6447":"4c746a");
            if(_lod>0){for(int j=0;j<2;j++)Disc(x,.19f+j*.41f,z,.65f,.052f,.65f,Iron);
                Disc(x+.14f,.849f,z,.09f,.03f,.09f,Brass);}
        }
        if(_lod>0){
            for(int i=0;i<7;i++)Piece(Form.Block,17.02f+i*.58f,2.251f,-2.48f,.04f,.045f,1.59f,"89a097",0,7);
            for(int i=0;i<5;i++){
                float x=10.3f+i%3*1.5f,z=-2.95f+i/3*1.36f;
                for(int k=0;k<2;k++)Box(x-.31f+k*.62f,.014f,z-.563f,.42f,.145f,.035f,"4c5046");
            }
            for(int i=0;i<4;i++)Piece(Form.Block,15.06f,.181f,1.32f+i*.47f,.21f,.018f,.43f,"aa9876",27);
        }
    }
}
