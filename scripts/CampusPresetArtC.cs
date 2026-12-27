using Godot;
using System;
using System.Linq;

internal partial class CampusView
{
    // Sweep an annular section through the XZ plane. The same masonry section,
    // turned on its side, makes a round-headed opening with an actual soffit.
    private static Mesh M03Arc(int count, float angle, float inner)
    {
        using var s = new SurfaceTool();
        s.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 Point(int i, float radius, float y) => new(Mathf.Cos(i*angle/count)*radius,y,Mathf.Sin(i*angle/count)*radius);
        void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal) {
            if ((b-a).Cross(c-a).Dot(normal)>0) (b,d)=(d,b);
            foreach(var p in new[]{a,b,c,a,c,d}) {s.SetNormal(normal.Normalized());s.AddVertex(p);}
        }
        for(int i=0;i<count;i++) {
            Vector3 a=Point(i,.5f,-.5f), b=Point(i+1,.5f,-.5f), c=Point(i+1,inner,-.5f), d=Point(i,inner,-.5f);
            var u=Vector3.Up;var radial=new Vector3(a.X+b.X,0,a.Z+b.Z);
            Face(a,b,b+u,a+u,radial); Face(c,d,d+u,c+u,-radial); Face(a,b,c,d,-u);Face(a+u,b+u,c+u,d+u,u);
            if(angle<Mathf.Tau && i==0)Face(a,d,d+u,a+u,Vector3.Forward);
            if(angle<Mathf.Tau && i==count-1)Face(b,c,c+u,b+u,new(-Mathf.Sin(angle),0,Mathf.Cos(angle)));
        }
        return s.Commit();
    }
    private void M03Arch(float x,float spring,float z,float span,float rise,float thickness,string stone) =>
        Custom("m03.arch",()=>M03Arc(12,Mathf.Pi,.38f),x,spring,z,span,thickness,rise*2,stone,0,-90);
    private void M03Ring(float y,float width,float height,float depth,string tint) =>
        Custom("m03.annulus",()=>M03Arc(48,Mathf.Tau,.3056f),0,y,0,width,height,depth,tint);
    private static string M03Wall(string wall)=>wall switch {
        "brick"=>"a35e46","stone"=>"aaa18a","timber"=>"af8054","curtain"=>"436775","block"=>"9a9c89",_=>"b0b0a0"};
    private static string M03Accent(string id)=>id switch {
        "BP21"=>"8c4b36","BP22"=>"cdac80","BP23"=>"e5d5b7","BP24"=>"9c6d51","BP25"=>"546e75",
        "BP26"=>"8a5e37","BP27"=>"81463b","BP28"=>"975e39","BP29"=>"c18c54",_=>"b47742"};

    private bool PresetCExterior(string id,CampusBlock block)
    {
        int floors=Math.Max(1,block.Floors);float roof=floors*1.87f;
        string wall=M03Wall(block.Wall), accent=M03Accent(id);
        string glazing=block.Glass=="triple"?"547787":block.Window=="full_height"?"6096a0":"759a98";
        string coping=block.Roof=="green_roof"?"70865d":"697a74";
        if(id!="BP23")Bevel(0,-.15f,0,8.6f,.34f,6.65f,"878a78");
        for(int i=0;i<floors;i++) {
            float y=i*1.87f;bool quiet=i<block.QuietFloors.Length && block.QuietFloors[i];
            string glass=quiet?"374c50":glazing;
            void Wing(float x,float z,float w,float d) {
                Box(x,y+.91f,z,w,1.82f,d,wall);
                float band=block.Window=="full_height"?1.45f:1.06f;
                for(int side=-1;side<=1;side+=2){
                    Piece(quiet?Form.Block:Form.Pane,x,y+.97f,z+side*d*.5f,w-.28f,band,.05f,glass);
                    Piece(quiet?Form.Block:Form.Pane,x+side*w*.5f,y+.97f,z,.05f,band,d-.28f,glass);
                }
                Box(x,y+1.79f,z,w+.14f,.16f,d+.14f,coping);
            }
            switch(id) {
                case "BP22": // Four inhabited bars around the open brick court.
                    Wing(0,-2.15f,7.8f,1.65f);Wing(0,2.15f,7.8f,1.65f);
                    Wing(-3,0,1.8f,2.64f);Wing(3,0,1.8f,2.64f);
                    for(int j=-2;j<=2;j++){float x=j*1.44f;Box(x-.65f,y+.52f,3.02f,.17f,1.04f,.16f,accent);M03Arch(x,y+.98f,3.02f,1.45f,.58f,.18f,accent);}break;
                case "BP23":
                    M03Ring(y+.9f,8,1.8f,6.4f,glass);M03Ring(y+1.77f,8.43f,.22f,6.76f,accent);
                    int bays=_lod==0?12:24;for(int j=0;j<bays;j++){float a=j*Mathf.Tau/bays;Box(4*Mathf.Cos(a),y+.84f,3.2f*Mathf.Sin(a),.085f,1.68f,.09f,Iron);}break;
                case "BP24": {
                    float step=Math.Min(i,5)*.76f;Wing(-step/2,0,8-step,5.8f);
                    if(i>0 && i<=5){float x=4-step+.43f;Box(x,y+.13f,0,.56f,.28f,5.5f,accent);Box(x,y+.37f,0,.46f,.25f,5.34f,"7e905e");}break;}
                case "BP25":
                    Wing(0,0,7.7f,5.5f);
                    for(int j=-2;j<=2;j++)Box(j*1.46f,y+.92f,2.9f,.38f,1.81f,.36f,accent);break;
                case "BP26": Wing(0,-.38f,7.8f,4.85f);break;
                case "BP27":
                    Wing(0,0,7.95f,5.5f);
                    for(int j=-1;j<=1;j++){float x=j*2.52f;Box(x,y+.56f,2.81f,1.92f,1.12f,.1f,quiet?glass:"526863");M03Arch(x,y+1,2.86f,2.15f,.65f,.25f,"daae83");}break;
                case "BP28":
                    Wing(0,0,7.65f,5.5f);
                    for(int j=-2;j<2;j++)Beam(new(j*1.85f,y+.08f,2.84f),new((j+1)*1.85f,y+1.76f,2.84f),.22f,.22f,accent);
                    for(int side=-1;side<=1;side+=2)Box(side*3.86f,y+.9f,0,.16f,1.8f,.26f,accent);break;
                case "BP29": {
                    bool cap=i>=floors-3 && floors>4;Wing(cap?-.75f:0,0,cap?5.6f:7.1f,5.35f);
                    if(_lod>0){for(int j=-2;j<=2;j++)Box((cap?-.75f:0)+j*(cap?.96f:1.22f),y+.92f,2.71f,.07f,1.62f,.08f,Iron);}
                    if(i%4==0)Box(cap?-.75f:0,y+.16f,0,cap?5.9f:7.4f,.27f,5.64f,accent);break;}
                case "BP30":
                    Wing(-.42f,0,7.05f,5.7f);
                    Box(3.35f,y+.91f,-.26f,1.42f,1.88f,4.84f,"818780");Box(3.36f,y+1.36f,2.18f,1.2f,.29f,.1f,accent);
                    for(int j=-1;j<=1;j++)Box(j*2.2f-.4f,y+.92f,2.9f,.42f,1.84f,.21f,wall);break;
                default:Wing(0,0,7.9f,5.8f);break;
            }
        }
        switch(id){
            case "BP21":
                for(int j=-1;j<=1;j++){float z=j*1.94f;Piece(Form.Wedge,0,roof+.41f,z,8.23f,.88f,1.95f,accent);Box(0,roof+.83f,z,7.75f,.19f,.28f,"a6bbaf");}
                for(int j=-1;j<=1;j++){float x=j*2.55f;Box(x,.77f,2.99f,2.07f,1.54f,.13f,Iron);if(_lod>0)for(int k=1;k<5;k++)Box(x,k*.29f,3.08f,1.88f,.047f,.06f,"8e998b");}break;
            case "BP22": Box(0,.07f,0,4.18f,.15f,2.6f,"81946c");break;
            case "BP23": M03Ring(roof+.08f,8.03f,.13f,6.47f,coping);break;
            case "BP24": Piece(Form.Wedge,-1.95f,roof+.32f,0,3.8f,.68f,4.9f,"789799");break;
            case "BP25":
                for(int j=-1;j<=1;j++){float x=j*2.25f;Bevel(x,roof+.34f,0,1.85f,.65f,3.5f,accent);RoofFan(x,roof+.68f,.55f,1.2f);}break;
            case "BP26":
                Piece(Form.Block,0,roof+.35f,-.35f,8.55f,.22f,5.65f,"7c8878",0,8);
                for(int j=-5;j<=5;j++)Piece(Form.Block,j*.74f,roof+.06f,2.64f,.39f,.13f,1.45f,accent,0,8);
                for(int j=-2;j<=2;j++)Box(j*1.97f,.9f,3.14f,.14f,1.8f,.14f,accent);Box(0,1.8f,3.14f,8.22f,.17f,.2f,accent);break;
            case "BP27":
                Piece(Form.Wedge,0,roof+.49f,0,8.26f,1,5.94f,accent);Box(0,roof+1.06f,0,5.8f,.36f,.76f,"677976");Piece(Form.Wedge,0,roof+1.33f,0,6.1f,.25f,1.12f,coping);Box(0,1.67f,3.02f,7.85f,.13f,.76f,Iron);break;
            case "BP28":
                Box(0,roof+.07f,0,7.41f,.16f,5.28f,"819565");for(int j=-1;j<=1;j++){Box(j*2.28f,roof+.21f,-.5f,1.94f,.23f,3.75f,j==0?"9aab72":"708658");}break;
            case "BP29":
                for(int side=-1;side<=1;side+=2){Box(-3.28f,roof*.5f,side*2.76f,.28f,roof,.22f,accent);Box(-2.84f,roof*.5f,side*2.76f,.09f,roof,.22f,accent);}
                Bevel(-1.35f,roof+.67f,0,3.7f,1.32f,3.78f,Iron);Box(-2.5f,roof+2.1f,-.5f,.13f,2.16f,.13f,accent);break;
            case "BP30":
                for(int j=-1;j<=1;j++){float z=j*1.63f;Disc(3.96f,roof*.51f,z,.38f,roof*1.02f,.38f,accent);Disc(3.96f,roof+.37f,z,.55f,.52f,.55f,Iron);}
                for(int j=-1;j<=1;j++)RoofFan(j*2.12f-.5f,roof+.08f,0,1.62f);break;
        }
        if(id is not ("BP23" or "BP21" or "BP27")){
            float face=id switch {"BP24"=>2.9f,"BP26"=>2.045f,"BP29"=>2.675f,"BP30"=>2.85f,_=>2.75f};
            Box(-2.2f,.75f,face+.04f,1.34f,1.49f,.14f,Iron);
            if(_lod>0)for(int side=-1;side<=1;side+=2)Box(-2.2f+side*.31f,.85f,face+.122f,.5f,1.04f,.035f,block.QuietFloors.FirstOrDefault()?"374c50":glazing);
            Bevel(-2.2f,1.56f,face+.23f,1.81f,.14f,.67f,accent);
        }
        M03ExteriorFinish(id,block,roof);
        return true;
    }

    private void PresetCSignature(string id, CampusSurveyView v, Func<CampusPoint,double,Vector3> at)
    {
        if(v.Work>0)return;
        var level=v.Level;var outline=level.Outline;
        double left=outline.Min(p=>p.X),right=outline.Max(p=>p.X),near=outline.Min(p=>p.Z),far=outline.Max(p=>p.Z);
        CampusPoint origin=new((left+right)/2,(near+far)/2);Vector3 center=at(origin,0);
        float scale=at(origin,1).DistanceTo(center), w=(float)(right-left),d=(float)(far-near);
        float z=d/2,x=w/2;var saved=_frame;_frame=saved*At(center.X,center.Y,center.Z,0,scale);
        string accent=M03Accent(id),wall=M03Wall(level.Wall); bool baseLevel=level.Storey==0;
        // Keep the occupied floor exposed. Roof samples sit over the outermost bay only.
        int storeys=id switch {"BP22"=>2,"BP23"=>4,"BP24"=>6,"BP25"=>w>30?3:4,"BP27"=>w>24?2:1,"BP28"=>3,"BP29"=>16,"BP30"=>8,_=>1};
        bool top=level.Storey==storeys-1;
        float head=(float)Math.Clamp(level.Height*.73,2.65,3.8);
        M03Envelope(id,v,origin,w,d,top);
        M03Inlays(id,v,origin);
        M03StreetFurniture(id,w,d,head,baseLevel,level);
        switch(id){
            case "BP21":
                for(int j=-2;j<=2;j++){
                    float px=j*w*.205f;Box(px,head*.5f,z-.18f,.22f,head,.33f,accent);
                    Beam(new(px,head,z-.18f),new(px,head+.7f,z-2.4f),.19f,.21f,accent);
                    Beam(new(px,head-.72f,z-.18f),new(px,head+.23f,z-1.53f),.12f,.14f,Iron);
                }
                Piece(Form.Block,0,head+.37f,z-1.3f,w*.87f,.16f,2.48f,"989e89",0,17);break;
            case "BP22":
                foreach(var cut in level.Voids){float cx=(float)(cut.Average(p=>p.X)-origin.X),cz=(float)(cut.Max(p=>p.Z)-origin.Z),span=(float)(cut.Max(p=>p.X)-cut.Min(p=>p.X))/4;
                    for(int j=0;j<4;j++){float px=cx+(j-1.5f)*span;M03Arch(px,1.65f,cz,span,1,.35f,accent);Box(px-span*.46f,.84f,cz,.21f,1.68f,.32f,wall);}
                    Box(cx,2.74f,cz,span*4,.17f,top?.95f:.46f,wall);
                }break;
            case "BP24":
                for(int j=-1;j<=1;j++){float pz=j*d*.28f;Box(x-.38f,.57f,pz,.77f,1.14f,d*.246f,accent);Bevel(x-.38f,1.24f,pz,.68f,.37f,d*.22f,"768c5c");}
                Box(x-.46f,head,-z+2.25f,1,.2f,4.5f,top?"7e9c98":accent);break;
            case "BP25":
                for(int j=-2;j<=2;j++){float px=j*w*.174f;Box(px,head*.52f,z-.27f,.52f,head, .54f,accent);Beam(new(px,head,z-.27f),new(px,head,z-1.3f),.28f,.28f,accent);}
                for(int k=0;k<(top?4:2);k++)Box(0,head-k*.31f,z-.27f,w*.73f,.16f,.27f,Iron);break;
            case "BP26":
                // Wrap the existing north canopy with a brise-soleil along its fascia.
                for(int j=-7;j<=7;j++)Piece(Form.Block,j*w*.057f,2.69f,-z-.55f,.42f,.15f,1.32f,accent,0,14);
                for(int j=-2;j<=2;j++){float px=j*w*.22f;Beam(new(px,0,z-.15f),new(px,2.68f,z-.72f),.18f,.2f,accent);}
                Piece(Form.Block,0,2.75f,z-.74f,w*.93f,.17f,1.46f,"90977e",0,10);break;
            case "BP27":
                for(int j=-2;j<=2;j++){float px=j*w*.18f,span=w*.18f;M03Arch(px,1.48f,z-.18f,span,1.22f,.38f,"d4ad84");Box(px-span*.46f,.75f,z-.18f,.29f,1.5f,.38f,wall);}
                if(top)Piece(Form.Wedge,0,head+.32f,z-.76f,w*.94f,.72f,1.51f,accent);break;
            case "BP28":
                for(int j=0;j<5;j++){float a=-x+j*w/5,b=a+w/5;Beam(new(a,0,z-.18f),new(b,head,z-.18f),.31f,.3f,accent);Box(a,head/2,z-.18f,.28f,head,.32f,accent);}
                Box(0,head,z-.21f,w,.28f,.45f,accent);if(top)Box(0,head+.24f,z-.37f,w-.25f,.25f,.76f,"7c925f");break;
            case "BP29":
                for(int side=-1;side<=1;side+=2)for(int j=0;j<3;j++)Box(side*(x-.3f-j*.79f),head/2,z-.18f,.3f,head+(top?.8f:0),.52f,accent);
                if(level.Storey%4==0||top)Box(0,head,z-.18f,w,.22f,.62f,Iron);break;
            case "BP30":
                for(int j=-1;j<=1;j++){float pz=z*.61f+j*1.23f;Disc(x-.38f,head/2,pz,.62f,head,.62f,accent);Disc(x-.38f,head,pz,.86f,.35f,.86f,Iron);}
                Box(x-.29f,.68f,z*.61f,.7f,.18f,3.87f,Iron);
                if(top)RoofFan(x-1.52f,1.22f,-z+1.62f,2.35f);break;
        }
        _frame=saved;
    }
}
