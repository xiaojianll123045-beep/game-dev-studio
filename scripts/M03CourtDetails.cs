using Godot;
using System;
using System.Linq;

internal partial class CampusView
{
    // These finishes are shallow inlays in the supplied room polygons. Exclude
    // shafts, fitted rooms and non-rectangular plans rather than painting across them.
    private void M03Inlays(string id,CampusSurveyView view,CampusPoint origin)
    {
        if(id=="BP23")return;
        var openings=view.Doors.Concat(view.PassingLifts)
            .Where(o=>o.Kind!="skybridge" && !CampusConstructionProjection.In(o.Kind,CampusConstructionProjection.Doors))
            .Select(o=>o.At).Distinct().ToArray();
        foreach(var room in view.Spaces) {
            if(room.Outline.Length!=4 || room.Cutouts.Length>0 || room.Color!="ivory")continue;
            double x0=room.Outline.Min(p=>p.X),x1=room.Outline.Max(p=>p.X),z0=room.Outline.Min(p=>p.Z),z1=room.Outline.Max(p=>p.Z);
            if(room.Outline.Any(p=>(p.X!=x0 && p.X!=x1)||(p.Z!=z0 && p.Z!=z1)))continue;
            float w=(float)(x1-x0),d=(float)(z1-z0),cx=(float)((x0+x1)/2-origin.X),cz=(float)((z0+z1)/2-origin.Z);
            if(w<3 || d<2.5f)continue;
            void Inlay(float x,float z,float width,float depth,string tint,float elevation=.039f){
                if(openings.Any(p=>Math.Abs(p.X-origin.X-x)<width/2+2.7 && Math.Abs(p.Z-origin.Z-z)<depth/2+2.7))return;
                Box(x,elevation,z,width,.011f,depth,tint);
            }
            // Dedicated margin on one long edge of each room. The player still
            // sees the original plan deck, partition lines and furniture anchors.
            float edge=cz+d/2-.73f;
            switch(id){
                case "BP21":
                    for(int j=0;j<4;j++){
                        float x=cx-w*.36f+j*w*.24f;
                        Inlay(x,cz,w*.19f,d*.70f,"a2a496");Inlay(x,cz-d*.31f,w*.19f,.16f,"d4ad69",.052f);
                    }break;
                case "BP22":
                    for(int j=0;j<6;j++)Inlay(cx+(j-2.5f)*w/6,edge,w*.15f,.93f,j%2==0?"bb9a7c":"a9866e");break;
                case "BP24":
                    Inlay(cx,cz,w*.82f,d*.67f,"a89a8e");
                    for(int j=-1;j<=1;j++)Inlay(cx,cz+j*d*.19f,w*.8f,.09f,"c6b7a0",.052f);break;
                case "BP25":
                    for(int j=0;j<4;j++)for(int k=0;k<2;k++)
                        Inlay(cx+(j-1.5f)*w*.225f,cz+(k-.5f)*d*.38f,w*.219f,d*.35f,(j+k)%2==0?"9aa8a1":"aab5aa");break;
                case "BP26":
                    for(int j=0;j<6;j++)Inlay(cx,cz+(j-2.5f)*d*.14f,w*.86f,d*.13f,j%3==0?"bcaa83":"ceba95");break;
                case "BP27":
                    for(int j=0;j<5;j++){float x=cx+(j-2)*w*.18f;Inlay(x,cz,w*.169f,d*.68f,"b3987c");Inlay(x,cz+d*.28f,w*.16f,.10f,"d4bc94",.052f);}break;
                case "BP28":
                    for(int j=0;j<5;j++)Inlay(cx+(j-2)*w*.18f,cz,w*.17f,d*.71f,j%2==0?"c0a17d":"ccad85");break;
                case "BP29":
                    Inlay(cx,cz,w*.85f,d*.75f,"869797");Inlay(cx-w*.34f,cz,.17f,d*.73f,"c5a376",.052f);break;
                case "BP30":
                    for(int j=0;j<3;j++){float x=cx+(j-1)*w*.29f;Inlay(x,cz,w*.268f,d*.71f,"9fa9a0");Inlay(x,cz+d*.29f,w*.24f,.19f,"caa369",.052f);}break;
            }
        }
    }
    private void M03StreetFurniture(string id,float w,float d,float h,bool ground,CampusLevelPlan level)
    {
        float x=w/2,z=d/2;
        switch(id){
            case "BP21": {
                // A partial travelling bridge occupies the first structural bay.
                float rear=-z+.88f;
                Box(0,h+.38f,rear,w+.25f,.54f,.55f,"b18c50");
                for(int j=-1;j<=1;j+=2)Box(j*(x-.20f),h*.51f,rear,.49f,h,.62f,"a06a49");
                Box(-x*.47f,h+.02f,rear,1.4f,.48f,.81f,Iron);
                Box(-x*.47f,h-.55f,rear,.12f,1.02f,.12f,"625f51");
                Box(-x*.47f,h-1.10f,rear,.51f,.24f,.30f,"b18c50");break;
            }
            case "BP22":
                if(ground && level.Voids.Length==1){
                    var court=level.Voids[0];float width=(float)(court.Max(p=>p.X)-court.Min(p=>p.X)),depth=(float)(court.Max(p=>p.Z)-court.Min(p=>p.Z));
                    float cx=(float)(court.Average(p=>p.X)-level.Outline.Average(p=>p.X)),cz=(float)(court.Average(p=>p.Z)-level.Outline.Average(p=>p.Z));
                    Box(cx,-.12f,cz,width*.98f,.17f,depth*.97f,"c3b696");M03Trough(cx-width*.26f,.22f,cz,width*.25f,depth*.36f,1);
                    M03Grove(cx-width*.26f,cz,1.23f,1);Box(cx+width*.20f,.06f,cz,width*.28f,.19f,depth*.29f,"809993");
                }break;
            case "BP24": {
                // Three stone loggias at differing heights frame the media suites.
                for(int j=-1;j<=1;j++){
                    float px=j*w*.28f;float y=h*(.69f+.12f*j);
                    Box(px,y,-z,w*.24f,.27f,2.13f,"ac8d73");
                    for(int k=-1;k<=1;k+=2)Box(px+k*w*.108f,y*.51f,-z+.61f,.33f,y,.39f,"907563");
                    M03Trough(px,.25f,-z+.32f,w*.20f,.72f,j+1);
                }break;
            }
            case "BP25": {
                // Casings along the service yard, with the fan openings on top so
                // the bank is legible from the survey camera on all storeys.
                for(int j=-1;j<=1;j++){
                    float px=j*w*.26f,pz=-z-.60f;
                    Bevel(px,h*.61f,pz,w*.22f,h*1.22f,2.38f,"6f8383");
                    for(int k=-1;k<=1;k+=2)RoofFan(px+k*w*.052f,h*1.24f,pz,1.58f);
                    for(int k=0;k<4;k++)Box(px,h*(.19f+k*.13f),pz+1.22f,w*.185f,.13f,.13f,"a0aba0");
                }
                Box(0,h*.22f,-z-1.79f,w*.82f,.35f,.39f,"ac9d7c");break;
            }
            case "BP26":
                if(ground)for(int j=-1;j<=1;j++){float px=j*w*.28f;M03Trough(px,.18f,z+.78f,w*.22f,.98f,j+1);}
                break;
            case "BP27": {
                // Street-facing former dispatch booth; the clock is above the
                // rear wall where the hands remain visible from the cutaway.
                float px=-w*.23f;
                Box(px,h*.71f,-z,2.71f,h*1.42f,1.53f,"9b664f");
                Piece(Form.Column,px,h*1.06f,-z+.81f,1.57f,.13f,1.57f,"dec39c",0,90);
                Box(px,h*1.11f,-z+.90f,.10f,.58f,.09f,Iron);Box(px+.20f,h*1.06f,-z+.90f,.45f,.095f,.09f,Iron);
                Piece(Form.Wedge,px,h*1.43f+.33f,-z,3.11f,.81f,2.08f,"687b71");break;
            }
            case "BP28":
                for(int j=-1;j<=1;j++){
                    float px=j*w*.29f;Box(px,.06f,-z-.44f,w*.26f,.24f,2.18f,"a88b65");M03Trough(px,.23f,-z-.58f,w*.23f,1.62f,j+1);
                    M03Grove(px,-z-.58f,1.54f,j+1,.43f);
                    Beam(new(px,.17f,-z+.43f),new(px-w*.092f,h*1.11f,-z+.43f),.45f,.41f,"a57549");
                    Beam(new(px,.17f,-z+.43f),new(px+w*.092f,h*1.11f,-z+.43f),.45f,.41f,"b58653");
                }break;
            case "BP29":
                for(int j=-1;j<=1;j++){
                    float px=j*w*.29f;
                    Beam(new(px-w*.12f,.18f,-z+.25f),new(px+w*.12f,h,-z+.25f),.27f,.30f,"b68b5e");
                }break;
            case "BP30": {
                float wall=-z-.66f;
                for(int j=0;j<3;j++){
                    float px=-x*.61f+j*1.72f;
                    Disc(px,h*.85f,wall,1.12f,h*1.70f,1.12f,"ad8255");
                    Disc(px,h*1.71f,wall,1.49f,.29f,1.49f,"756f5f");Disc(px,h*1.76f,wall,.88f,.17f,.88f,Iron);
                    Box(px,h*.89f,wall+.68f,.69f,.70f,1.46f,"959780");
                }
                Box(x*.23f,h*.49f,wall,w*.36f,h*.98f,1.74f,"87978f");
                for(int j=-1;j<=1;j++)RoofFan(x*.23f+j*w*.105f,h,wall,1.43f);break;
            }
        }
    }
}
