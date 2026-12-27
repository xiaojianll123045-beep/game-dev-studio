using Godot;
using System;
using System.Linq;

internal partial class CampusView
{
    // Wall colours are material fallbacks, with stained timber and two local brick blends.
    private static string M02Wall(string wall, string id) => wall switch {
        "curtain" => "456d73", "timber" when id=="BP16" => "9f503b", "timber" => "aa8057",
        "brick" when id=="BP12" => "925e50", "brick" => "ac7258", "precast" => "bebdad", _ => "a09f93" };

    private void PresetBSignature(string id, CampusSurveyView v, Func<CampusPoint,double,Vector3> at)
    {
        var level=v.Level;
        if(v.Work>0 || level.Outline.Length<3) return;
        int top=id switch { "BP12" or "BP13"=>1,"BP14"=>7,"BP15"=>3,"BP17"=>2,"BP19"=>17,"BP20"=>4,_=>0 };
        M02SurveyShell(id,v,at,top);
        M02SpecialPlan(id,v,at);
        M02FloorFinish(id,v,at);
    }

    // Closed prism swept along Z. Coordinates describe a convex roof section in the XY plane.
    private static Mesh M02Prism(Vector2[] section) {
        using var surface=new SurfaceTool();surface.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 P(int i,float z)=>new(section[i].X,section[i].Y,z);
        void Face(Vector3 a,Vector3 b,Vector3 c){var n=(b-a).Cross(c-a).Normalized();foreach(var p in new[]{a,c,b}){surface.SetNormal(n);surface.AddVertex(p);}}
        for(int i=0;i<section.Length;i++){int j=(i+1)%section.Length;Face(P(i,-.5f),P(j,-.5f),P(j,.5f));Face(P(i,-.5f),P(j,.5f),P(i,.5f));}
        for(int i=1;i<section.Length-1;i++){Face(P(0,.5f),P(i,.5f),P(i+1,.5f));Face(P(0,-.5f),P(i+1,-.5f),P(i,-.5f));}return surface.Commit();
    }
    private void M02Barn(float y,float w,float d){
        Custom("m02.gambrel",()=>M02Prism([new(-.5f,0),new(.5f,0),new(.34f,.70f),new(0,1),new(-.34f,.70f)]),0,y,0,w,1.65f,d,"626e67");
        foreach(int s in new[]{-1,1}){float z=s*d*.5f;foreach(int side in new[]{-1,1}){var knee=new Vector3(side*w*.34f,y+1.155f,z);Beam(new(side*w*.5f,y,z),knee,.09f,.11f,Cream);Beam(knee,new(0,y+1.65f,z),.09f,.11f,Cream);}}
        Box(0,y+1.65f,0,.18f,.08f,d,"b8b3a0");
    }
    private bool PresetBExterior(string id,CampusBlock block) {
        int floors=Math.Clamp(block.Floors,1,40);float h=floors*1.87f;
        float w=id switch {"BP11"=>6,"BP14"=>5.9f,"BP17"=>4.9f,"BP19"=>6.3f,_=>7.85f};
        float d=id=="BP18"?4.35f:5.55f;
        string wall=M02Wall(block.Wall,id), roof=block.Roof=="green_roof"?"879471":"758780";
        string glass=block.Glass switch {"triple"=>"507988","double"=>"689698",_=>id=="BP14"?"558b93":"749a97"};
        Bevel(0,-.15f,0,w+.55f,.37f,d+.55f,block.Structure=="tower"?"778780":"899184");
        Box(0,h*.5f,0,w,h,d,wall);
        for(int i=0;i<floors;i++) {
            float y=i*1.87f;bool quiet=i<block.QuietFloors.Length && block.QuietFloors[i];
            Form pane=quiet?Form.Block:Form.Pane;string tint=quiet?"34484b":glass;
            float wh=block.Window=="full_height"?1.58f:1.06f;
            foreach(int side in new[]{-1,1}) {
                float z=side*(d*.5f+.022f);
                if(id is "BP11" or "BP16") {Piece(pane,side*w*.34f,y+1.10f,z,1.12f,.72f,.08f,tint);Box(side*w*.34f,y+.72f,z,1.28f,.12f,.15f,Cream);}
                else Piece(pane,0,y+.98f,z,w-.42f,wh,.09f,tint);
                Piece(pane,side*(w*.5f+.028f),y+1.07f,0,.09f,id=="BP13"?.62f:wh,d-.76f,tint);
                if(id is "BP12" or "BP17")for(int j=-1;j<=1;j++)Box(j*w*.31f,y+1,z,.40f,1.64f,.22f,wall);
                if(id=="BP20")for(int j=-1;j<=1;j++)Box(j*2.6f,y+.85f,z,.47f,1.70f,.32f,wall);
                if(id=="BP13")for(int j=-1;j<=1;j++)Box(j*2.55f,y+.94f,z,.27f,1.85f,.30f,"909c94");
            }
            if(id is "BP12" or "BP15" or "BP17" or "BP20")Box(0,y+1.81f,0,w+.25f,.18f,d+.25f,id=="BP15"?"9d6951":Cream);
            if(id=="BP19" && i%3==2)Box(0,y+1.80f,0,w+.17f,.16f,d+.17f,"94a59d");
        }
        Box(0,h+.055f,0,w+.18f,.11f,d+.18f,roof);
        float front=d*.5f+.09f;
        switch(id){
            case "BP11":
                Piece(Form.Block,0,h+.44f,0,w+.55f,.22f,d+.56f,roof,0,0,-7);
                Custom("m02.lean",()=>M02Prism([new(-.5f,0),new(.5f,0),new(-.5f,1)]),0,h,0,w,.74f,d,wall);
                Box(-.55f,.81f,front,2.75f,1.62f,.14f,"6a7d72");for(int k=0;k<5;k++)Box(-.55f,.28f+k*.27f,front+.10f,2.58f,.065f,.07f,"aeb8a4");
                Bevel(2.30f,1.74f,front+.20f,1.5f,.17f,.72f,Cedar);Box(2.30f,.77f,front,1.05f,1.54f,.15f,"805f42");break;
            case "BP12":
                Box(0,h+.27f,front,w,.5f,.32f,wall);Box(0,h+.57f,front,w+.18f,.12f,.43f,Cream);
                for(int j=-3;j<=3;j++){float x=j*.60f;Box(x,h+.50f,front,.36f,1.05f-.19f*Math.Abs(j),.39f,"ba8469");}
                Box(0,1.7f,front+.25f,5.10f,.24f,.83f,"527369");Box(0,.77f,front,1.45f,1.53f,.22f,Iron);
                for(int j=0;j<5;j++)Box(-2.8f+j*.22f,.9f,front+.12f,.12f,1.35f,.18f,Cedar);
                Bevel(.4f,h+.29f,-.72f,2.7f,.5f,1.1f,"687971");break;
            case "BP13":
                for(int j=-1;j<=1;j++){float x=j*2.42f;Custom("m02.northlight",()=>M02Prism([new(-.5f,0),new(.5f,0),new(.5f,1)]),x,h+.10f,0,2.37f,.89f,d-.22f,roof);Box(x+1.19f,h+.55f,0,.07f,.65f,d-.6f,"94baba");}
                Box(-1.4f,.86f,front,3.4f,1.72f,.20f,Iron);for(int k=0;k<5;k++)Box(-1.4f,.2f+k*.30f,front+.12f,3.15f,.21f,.08f,"88978f");
                Box(-1.4f,1.82f,front+.15f,3.75f,.16f,.55f,Brass);break;
            case "BP14":
                foreach(int side in new[]{-1,1})for(int j=-2;j<=2;j++){Box(j*w*.225f,h*.5f,side*front,.11f,h,.18f,j%2==0?Brass:Iron);Box(side*(w*.5f+.08f),h*.5f,j*d*.22f,.18f,h,.11f,Iron);}
                Bevel(0,h+.23f,0,w-.22f,.45f,d-.25f,Iron);Bevel(0,h+.57f,0,w-1.3f,.29f,d-1.2f,"b8ac8d");Box(0,1.77f,front+.23f,3.6f,.14f,.76f,Brass);break;
            case "BP15":
                // Two lanterns align the long glazed nave with the actual bridge landing.
                Piece(Form.Wedge,0,h+.52f,0,w-.55f,.94f,2.26f,"83abab");
                for(int j=-3;j<=3;j++){float x=j*1.08f;Beam(new(x,h+.08f,-1.14f),new(x,h+1,0),.10f,.12f,Cream);Beam(new(x,h+1,0),new(x,h+.08f,1.14f),.10f,.12f,Cream);}
                foreach(int side in new[]{-1,1})for(int i=0;i<floors;i+=2){float y=i*1.87f,span=Math.Min(2,floors-i)*1.87f;Beam(new(-w*.47f,y,side*front),new(0,y+span,side*front),.18f,.19f,"a96f50");Beam(new(0,y+span,side*front),new(w*.47f,y,side*front),.18f,.19f,"a96f50");}break;
            case "BP16":
                M02Barn(h+.08f,w+.45f,d+.38f);Box(0,.83f,front,3.36f,1.66f,.23f,Cedar);
                Box(0,1.73f,front+.12f,3.94f,.12f,.13f,Iron);for(int j=-1;j<=1;j+=2){float x=j*.83f;Beam(new(x-.72f,.14f,front+.15f),new(x+.72f,1.52f,front+.15f),.09f,.10f,Cream);Beam(new(x+.72f,.14f,front+.15f),new(x-.72f,1.52f,front+.15f),.09f,.10f,Cream);}
                Box(0,h+1.99f,-.8f,1.14f,.70f,.88f,"a5987c");Piece(Form.Wedge,0,h+2.48f,-.8f,1.35f,.32f,1.15f,roof);break;
            case "BP17":
                Bevel(0,h+.18f,0,w+.46f,.28f,d+.44f,Cream);Box(0,h+.45f,front,w,.42f,.29f,wall);
                for(int j=-1;j<=1;j++){float x=j*w*.34f;Box(x,h+.35f,front,.36f,.87f,.42f,Cream);}
                for(int i=1;i<floors;i++){float y=i*1.87f;Bevel(w*.31f,y+.9f,front+.18f,1.6f,1.27f,.58f,"57786f");Box(w*.31f,y+.94f,front+.49f,1.15f,.85f,.07f,i<block.QuietFloors.Length&&block.QuietFloors[i]?"34484b":glass);Bevel(w*.31f,y+1.55f,front+.18f,1.74f,.15f,.7f,Cream);}
                Piece(Form.Block,-.68f,1.59f,front+.24f,2.70f,.14f,.88f,"688678",0,12);break;
            case "BP18":
                Piece(Form.Block,0,h+.25f,0,w+.76f,.2f,d+1.55f,"b3bca1",0,-4);
                for(int j=-2;j<=2;j++){float x=j*w*.24f;foreach(int side in new[]{-1,1}){Box(x,.95f,side*(d*.5f+.64f),.11f,1.9f,.11f,Cedar);Beam(new(x,1.25f,side*front),new(x,1.91f,side*(d*.5f+.66f)),.11f,.11f,Cedar);}}
                for(int j=-2;j<=2;j++)Box(j*1.52f,h+.48f,-.62f,1.27f,.11f,.94f,"7f9686");break;
            case "BP19":
                foreach(int side in new[]{-1,1}){Box(side*w*.42f,h*.5f,front,.42f,h,.28f,"bbc0ae");Box(side*(w*.5f+.09f),h*.5f,-.37f,.28f,h,1.18f,"a8b2a6");}
                Bevel(-.3f,h+.51f,0,w-.94f,.88f,d-.78f,"84958e");Bevel(-.63f,h+1.17f,0,w-2.2f,.55f,d-2.16f,Iron);
                Box(0,1.02f,front,4.27f,1.93f,.22f,"485b59");Box(0,1.94f,front+.16f,4.65f,.24f,.58f,Cream);for(int s=-1;s<=1;s+=2){Box(s*2.05f,.78f,front+.16f,.22f,1.52f,.34f,Brass);Box(s*2.05f,.78f,front+.35f,.24f,.20f,.06f,Iron);}break;
            case "BP20":
                foreach(int s in new[]{-1,1}){float x=s*2;Bevel(x,h+.41f,-.6f,2.38f,.72f,2.5f,"8b9c90");RoofFan(x,h+.78f,-.68f,1.61f);Disc(x,h+.74f,1.54f,.41f,1.43f,.41f,Iron);Disc(x,h+1.46f,1.54f,.62f,.14f,.62f,"a7b3a5");}
                for(int i=0;i<floors;i++){float y=i*1.87f;Box(1.85f,y+1,front,2.15f,1.46f,.25f,Iron);for(int j=0;j<(_lod>0?4:2);j++)Box(1.85f,y+.46f+j*(_lod>0?.32f:.64f),front+.17f,2.30f,.16f,.22f,"9ead9f");}break;
            default:return false;
        }
        M02ExteriorFinish(id,block,w,d,h);
        return true;
    }
}
