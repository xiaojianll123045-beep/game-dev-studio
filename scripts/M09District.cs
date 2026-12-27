using Godot;
using System;

internal partial class CampusView
{
    private static Mesh M09Frond()
    {
        var st=new SurfaceTool();st.Begin(Mesh.PrimitiveType.Triangles);
        void Leaf(Vector3 a,Vector3 b,Vector3 c){var n=(b-a).Cross(c-a).Normalized();if(n.Y<0){(b,c)=(c,b);n=-n;}foreach(var v in new[]{a,c,b}){st.SetNormal(n);st.AddVertex(v);}}
        Vector3 Rib(float f)=>new(1.61f*f,.34f*MathF.Sin(f*Mathf.Pi)-.55f*f*f,0);
        for(int i=0;i<9;i++) {
            float f=i/9f,next=(i+1)/9f,span=.025f+.21f*MathF.Sin((f+.05f)*Mathf.Pi);
            var a=Rib(f);var b=Rib(next);
            for(int side=-1;side<=1;side+=2){var tip=Rib(Math.Min(1,f+.18f))+new Vector3(.04f,-.07f,side*span);Leaf(a,b,tip);}
        }
        st.Index();var mesh=st.Commit();st.Dispose();return mesh;
    }
    private void M09StreetTree(string region,int variant)
    {
        switch(region) {
            case "EM":
                // Date palm: a bent, segmented stem and radial folded blades.
                Beam(new(0,.04f,0),new(.10f,1.54f,.04f),.23f,.23f,"947557");
                Beam(new(.10f,1.47f,.04f),new(-.16f,2.99f,0),.19f,.19f,"ad906e");
                for(int i=0;i<7;i++){
                    float yaw=i*51+variant*19;
                    Custom("m09.date.frond",M09Frond,-.16f,2.99f+(i%2)*.055f,0,1,.9f,1,i%2==0?"73905a":"567854",yaw,0,i%2==0?8:-4);

                }break;
            case "EU":
                Disc(0,1.23f,0,.29f,2.51f,.29f,"93836a");
                for(int i=0;i<3;i++){
                    float a=i*2.1f;float x=.63f*MathF.Cos(a),z=.63f*MathF.Sin(a);
                    Beam(new(0,1.49f,0),new(x,2.15f,z),.18f,.18f,"978568");
                    Piece(Form.Crown,x,2.51f,z,1.76f,1.56f,1.67f,i==0?"9da66d":"78965f",i*36);
                }
                Piece(Form.Crown,0,3.11f,0,2.11f,1.46f,1.98f,"94a265",16);break;
            case "AU":
                Beam(new(0,0,0),new(.10f,1.9f,-.10f),.27f,.25f,"b6a58a");
                for(int i=0;i<4;i++){
                    float a=i*2.37f, x=MathF.Cos(a)*(.95f-i*.12f),z=MathF.Sin(a)*.68f,top=2.45f+i*.36f;
                    Beam(new(.07f,1.23f+i*.24f,0),new(x,top,z),.147f,.136f,"beaf95");
                    Piece(Form.Crown,x,top+.16f,z,1.22f,1.13f,1.08f,i%2==0?"7f9c88":"9ba98e",i*31,9,17);
                }break;
            default:
                Disc(0,1.40f,0,.27f,2.8f,.27f,"796147");
                for(int i=0;i<4;i++) {
                    float span=2.25f-i*.46f;
                    Custom("m09.fir",()=>Profile(7,(-.5f,.37f,0),(-.38f,.5f,.1f),(.5f,.025f,0)),0,1.34f+i*.60f,0,span,1.49f,span,i%2==0?"416e60":"5c846b",i*24);
                }break;
        }
    }
    private void M09Boundary(float rear)
    {
        string r=M09Region; const float x=-15.45f; float depth=16-rear;
        string stone=r switch {"EU"=>"a86f52","EM"=>"c39368","EA"=>"c5b898","AU"=>"aa8862",_=>"899691"};
        Box(x,-.22f,(16+rear)/2,.39f,.37f,depth,stone);
        for(float a=rear;a<16;a+=3.2f) {
            float span=Math.Min(3.2f,16-a),z=a+span/2;
            Bevel(x,.10f,a+.12f,.43f,1.03f,.46f,stone);
            if(r=="AU") {
                foreach(float y in new[]{.13f,.43f}) Box(x,y,z,.128f,.122f,span,"927250");
                Beam(new(x,.05f,a+.16f),new(x,.48f,a+span-.13f),.072f,.072f,"b19a73");
            } else if(r=="NA" || r=="EU") {
                Box(x,r=="EU"?.064f:-.035f,z,.25f,r=="EU"?.38f:.18f,span,stone);
                Box(x,.52f,z,.083f,.082f,span,Iron);
                for(int j=0;j<5;j++)Box(x,.31f,a+(j+.5f)*span/5,.067f,.49f,.065f,Iron);
                if(r=="EU")Piece(Form.Lens,x,.72f,a+.12f,.36f,.27f,.36f,"cbb898");
            } else {
                Box(x,.10f,z,.27f,.60f,span,stone);
                if(r=="EA")Piece(Form.Wedge,x,.53f,z,span+.045f,.30f,.51f,"596760",90);
                else for(int j=0;j<3;j++) Bevel(x,.55f,a+(j+.5f)*span/3,.31f,.31f,.41f,stone);
            }
        }
    }
    private void M09GatePier(float x,int year)
    {
        string region=M09Region;
        string baseColor=region switch {"EU"=>"a66e53","EM"=>"bf9670","EA"=>"aeab93","AU"=>"92775c",_=>"738784"};
        Bevel(x,.40f,14.76f,.51f,.56f,.46f,baseColor);
        if(year<1985) {
            Bevel(x,.72f,14.76f,.58f,.09f,.54f,"cebda0");
            Piece(Form.Lens,x,.86f,14.76f,.29f,.23f,.29f,"e0c28b");
        } else if(region=="EA" || region=="EU") {
            Box(x,.80f,14.76f,.31f,.33f,.29f,"e2caa0");
            foreach(float dx in new[]{-.14f,.14f})Box(x+dx,.81f,14.76f,.034f,.33f,.32f,Iron);
            Piece(Form.Wedge,x,1.04f,14.76f,.49f,.17f,.46f,Iron);
        } else {
            Bevel(x,.76f,14.76f,.38f,.21f,.36f,Iron);
            Box(x,.77f,14.951f,.28f,.088f,.022f,"e9d5a1");
        }
    }
    private void M09Lamp(float x,int year)
    {
        var prev=_frame;_frame*=At(x,-.46f,17.08f);string r=M09Region;
        string metal=r=="EM"?"947247":r=="AU"?"917c61":"465b57";float height=year<1985?2.37f:2.68f;
        Disc(0,.19f,0,.255f,.38f,.255f,metal);Disc(0,height/2,0,.134f,height,.134f,metal);
        if(r=="EU" || r=="EA") {
            int sides=r=="EU" && year>=1985?2:1;
            for(int j=0;j<sides;j++) {
                float dx=sides==2?(j-.5f)*.88f:0;
                if(sides==2)Beam(new(0,height-.42f,0),new(dx,height,0),.089f,.093f,metal);
                if(r=="EA") {
                    Box(dx,height+.32f,0,.57f,.08f,.50f,metal);Bevel(dx,height+.09f,0,.34f,.40f,.33f,"e9c081");
                    Box(dx,height-.13f,0,.43f,.07f,.40f,metal);
                } else {
                    Piece(Form.Lens,dx,height+.10f,0,.39f,.43f,.39f,"ecd6a5");
                    Piece(Form.Wedge,dx,height+.39f,0,.49f,.20f,.49f,metal);
                }
            }
        } else if(r=="EM") {
            Beam(new(0,height-.17f,0),new(0,height+.18f,.52f),.094f,.10f,metal);
            Piece(Form.Lens,0,height-.05f,.53f,.47f,.49f,.47f,"e3b567");Disc(0,height+.17f,.53f,.51f,.092f,.51f,metal);
        } else {
            Beam(new(0,height-.42f,0),new(0,height+.11f,.71f),.104f,.09f,metal);
            Piece(Form.Bevel,0,height+.075f,.86f,.33f,.135f,.66f,metal);Box(0,height-.004f,.88f,.265f,.035f,.49f,Cream);
            if(r=="AU" && year>=1990) Piece(Form.Bevel,0,height+.21f,.06f,.62f,.071f,.82f,"526c73",0,15);
        }
        _frame=prev;
    }
    private string M09RoadTone(int year) => (M09Region,year<1985) switch {
        ("EU",true)=>"86786c",("EU",false)=>"696966",("EM",true)=>"a18a6a",("EM",false)=>"887c69",
        ("AU",true)=>"978170",("AU",false)=>"776e64",("EA",true)=>"797d70",("EA",false)=>"515f65",
        (_,true)=>"817968",_=>"586261"};
    private void M09Pavement(float center,float width,int year)
    {
        string r=M09Region;
        string curb=r switch {"EU"=>"b67f60","EA"=>"888f87","EM"=>"c29c72","AU"=>"b59d80",_=>"adb0a1"};
        Box(center,-.279f,17.52f,width,.06f,.91f,curb);
        Box(center,-.236f,17.95f,width,.074f,.12f,"d2c4a7");
        if(r=="NA")Box(center,-.443f,20.17f,width,.016f,.075f,"e6c47f");
        if(r=="AU")Box(center,-.444f,18.24f,width,.014f,.073f,"ded3b9");
        if(_lod==0)return;
        for(float x=-17;x<center+width/2;x+=r=="EU"?1.14f:2.21f) Box(x,-.241f,17.53f,.047f,.016f,.76f,"938d7e");
        if(r=="EA" && year>=1990)Box(center,-.238f,17.36f,width,.021f,.15f,"d8b56c");
    }
}
