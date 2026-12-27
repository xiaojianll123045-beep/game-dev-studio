using Godot;
using System;
using System.Linq;

internal partial class CampusView
{
    private const string M01Slate="52676b", M01Copper="aa5940", M01Sage="628778", M01Stone="d7c4a3";

    // A prism with an offset ridge: long rain slope on the farmhouse, vertical northlight on the mill.
    private static Mesh M01Prism(float ridge)
    {
        using var st=new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 a=new(-.5f,-.5f,-.5f), b=new(.5f,-.5f,-.5f), c=new(.5f,-.5f,.5f), d=new(-.5f,-.5f,.5f);
        Vector3 e=new(-.5f,.5f,ridge), f=new(.5f,.5f,ridge);
        void Face(params Vector3[] pts){var normal=(pts[1]-pts[0]).Cross(pts[2]-pts[0]).Normalized();for(int i=1;i+1<pts.Length;i++)foreach(var p in new[]{pts[0],pts[i+1],pts[i]}){st.SetNormal(normal);st.AddVertex(p);}}
        Face(a,b,c,d); Face(a,e,f,b); Face(d,c,f,e); Face(a,d,e); Face(b,f,c); return st.Commit();
    }

    // The same set of roof assemblies can sit over an entire shell or a shallow strip of a cutaway.
    private void M01Roof(string id,float y,float w,float d,string roof,int wing=0)
    {
        string coping=roof=="pitched"?M01Slate:"7c877f";
        Box(0,y,0,w,.14f,d,coping);
        switch(id){
        case "BP01":
            Custom("m01.saltbox",()=>M01Prism(.23f),0,y+.61f,0,w,1.20f,d,M01Slate);
            Box(-w*.28f,y+.98f,d*.07f,.48f,1.65f,.46f,M01Copper); Box(-w*.28f,y+1.81f,d*.07f,.57f,.12f,.55f,"75594d");break;
        case "BP02":
            Box(0,y+.24f,d*.45f,w,.58f,.22f,M01Copper); Box(0,y+.47f,d*.45f,w+.08f,.14f,.36f,M01Stone);
            Box(0,y+.64f,d*.45f,w*.36f,.27f,.24f,M01Stone);break;
        case "BP03":
            Piece(Form.Wedge,0,y+.47f,0,d,.94f,w,"738273",90);
            Box(0,y+.96f,0,.14f,.08f,d,M01Slate);break;
        case "BP04":
            foreach(int side in new[]{-1,1}){Box(0,y+.23f,side*(d/2-.12f),w,.48f,.24f,"965e4d");Box(side*(w/2-.12f),y+.23f,0,.24f,.48f,d,"965e4d");}
            Box(-w*.26f,y+.52f,0,w*.26f,.93f,d*.50f,"99634e"); Box(-w*.26f,y+1,0,w*.29f,.13f,d*.55f,M01Stone);break;
        case "BP05":
            Box(0,y+.38f,0,w*.78f,.73f,d*.63f,"89998f");
            foreach(float x in new[]{-.26f,-.04f}) RoofFan(x*w,y+.74f,0,Math.Min(1.38f,d*.50f));break;
        case "BP06":
            Piece(Form.Block,0,y+.27f,0,w,.19f,d,"82918a",0,6);
            Disc(-w*.33f,y+.60f,-d*.23f,.27f,1.18f,.27f,Iron);Disc(-w*.33f,y+1.2f,-d*.23f,.43f,.11f,.43f,Iron);break;
        case "BP07":
            Piece(Form.Wedge,0,y+.37f,0,w,.72f,d,"798c80");
            break;
        case "BP08":
            for(int i=0;i<3;i++){float z=(i-1)*d/3;Custom("m01.northlight",()=>M01Prism(.49f),0,y+.47f,z,w,.92f,d/3,M01Sage);
                Piece(Form.Pane,0,y+.45f,z+d*.164f,w*.95f,.69f,.045f,"91b5ad");if(_lod>0)for(int j=-2;j<=2;j++)Box(j*w/5,y+.47f,z+d*.168f,.06f,.83f,.07f,Iron);}
            break;
        case "BP09": Box(0,y+.12f,0,w,.21f,d,"8b826c");Box(0,y+.25f,0,w*.96f,.08f,d*.95f,M01Slate);break;
        case "BP10":
            if(wing==2){for(int i=-1;i<=1;i++)Piece(Form.Wedge,i*w*.27f,y+.29f,0,d*.72f,.53f,w*.20f,"8eaea5",90);}
            else if(wing==1){Box(0,y+.33f,0,w*.54f,.66f,d*.55f,"84948b");RoofFan(0,y+.67f,0,Math.Min(1.3f,d*.5f));}
            else{Box(0,y+.24f,0,w*.67f,.44f,d*.60f,M01Sage);Box(0,y+.5f,0,w*.70f,.12f,d*.65f,M01Stone);}break;
        }
    }

    private void M01Canopy(string id,float x,float y,float z,float w,float d)
    {
        string color=id switch{"BP01"=>M01Slate,"BP02" or "BP07"=>M01Sage,"BP06"=>M01Copper,"BP09"=>Iron,_=>M01Stone};
        if(id is "BP01" or "BP07") Piece(Form.Wedge,x,y+.22f,z,d,.44f,w,color,90);
        else Piece(Form.Block,x,y,z,w,.16f,d,color,0,id=="BP02"?12:0);
        if(id=="BP02" && _lod>0)for(int j=-2;j<=2;j++)Piece(Form.Block,x+j*w*.18f,y+.089f,z,w*.075f,.015f,d,Cream,0,12);
    }

    private bool PresetAExterior(string id,CampusBlock block)
    {
        if(id is not ("BP01" or "BP02" or "BP03" or "BP04" or "BP05" or "BP06" or "BP07" or "BP08" or "BP09" or "BP10"))return false;
        float w=id switch{"BP01"=>6.4f,"BP02"=>5.5f,"BP03"=>5.8f,"BP07"=>7.2f,_=>8.0f};
        float d=id is "BP02" or "BP03"?5.9f:5.35f;
        int floors=Math.Max(1,block.Floors),wing=0;
        if(id=="BP10" && floors==1){
            // The catalogue orders office, laboratory and workshop. Estate floor IDs can start at any value.
            int index=Array.IndexOf(_snapshot.Blocks,block);
            wing=index>0 && _snapshot.Blocks[index-1] is {PresetId:"BP10",Floors:1}?2:1;
        }
        string skin=block.Wall switch{"brick"=>id=="BP04"?"945847":"b57458","timber"=>id=="BP01"?"cfb692":"b3b99c","precast"=>"c7c2af","stone"=>"b4a68e","curtain"=>"51676b",_=>"a8a396"};
        Bevel(0,-.14f,0,w+.55f,.34f,d+.65f,block.Structure=="slab"?"888e80":M01Slate);
        for(int i=0;i<floors;i++){
            float y=i*1.87f;Box(0,y+.925f,0,w,1.85f,d,skin);
            bool quiet=i<block.QuietFloors.Length&&block.QuietFloors[i];var pane=quiet?Form.Block:Form.Pane;
            string tint=quiet?"374747":block.Glass switch{"triple"=>"63858f","double"=>"769d9e",_=>"86a7a0"};
            int bays=id switch{"BP01" or "BP02"=>3,"BP03" or "BP06"=>2,"BP04" or "BP08"=>5,_=>4};
            bool ribbon=id is "BP05" or "BP09" or "BP10";
            float h=block.Window=="full_height"?1.45f:ribbon?.83f:1.04f;
            foreach(int side in new[]{-1,1}){
                float z=side*(d/2+.03f);for(int j=0;j<bays;j++){
                    float x=((j+.5f)/bays-.5f)*w; float bw=w/bays*(ribbon?.95f:.66f);
                    Piece(pane,x,y+1,z,bw,h,.08f,tint);
                    if(_lod>0 && !ribbon){Box(x,y+.99f,z+side*.055f,.065f,h,.07f,Iron);Box(x,y+.47f,z,bw+.17f,.09f,.24f,M01Stone);}
                    if(id=="BP04")Box(x,y+1.61f,z,bw+.18f,.15f,.25f,M01Stone);
                }
                Piece(pane,side*(w/2+.03f),y+.99f,0,.08f,h,d*.86f,tint);
                for(int k=-1;k<=1;k++)Box(side*(w/2+.07f),y+.99f,k*d*.28f,.15f,h+.2f,ribbon?.10f:.32f,skin);
            }
            if(id is "BP05" or "BP09" or "BP10" or "BP04")Box(0,y+1.80f,0,w+.23f,.15f,d+.23f,id=="BP09"?"928567":M01Stone);
        }
        float top=floors*1.87f;float front=d/2+.12f;
        float entry=id is "BP02" or "BP05"?-w*.29f:0;
        bool shut=block.QuietFloors.Length>0&&block.QuietFloors[0];
        Box(entry,.84f,front,1.17f,1.68f,.14f,Iron);Piece(shut?Form.Block:Form.Pane,entry,1.04f,front+.085f,.89f,1.13f,.055f,shut?"374747":"7b9b92");
        switch(id){
        case "BP01": case "BP07":
            float aw=id=="BP07"?3.35f:4.50f;M01Canopy(id,0,1.85f,front+.19f,aw,.94f);
            foreach(int side in new[]{-1,1}){Box(side*aw*.44f,.91f,front+.56f,.16f,1.82f,.17f,id=="BP01"?Cedar:M01Stone);Box(side*aw*.44f,.24f,front+.56f,.29f,.48f,.28f,M01Stone);}
            Box(0,.07f,front+.28f,aw,.14f,.95f,M01Stone);break;
        case "BP02":M01Canopy(id,0,1.77f,front+.22f,w+.05f,.81f);break;
        case "BP03": case "BP06":
            int doors=id=="BP03"?1:2;for(int n=0;n<doors;n++){
                float x=(n-(doors-1)*.5f)*w*.45f;float dw=w*(doors==1?.69f:.39f);
                Box(x,.85f,front,dw+.16f,1.73f,.20f,Iron);Box(x,.82f,front+.14f,dw,1.56f,.10f,id=="BP03"?"a69171":"718680");
                if(_lod>0)for(int row=0;row<4;row++)Box(x,.28f+row*.32f,front+.21f,dw*.97f,.035f,.05f,Iron);
                for(int j=-1;j<=1;j++)Piece(shut?Form.Block:Form.Pane,x+j*dw*.27f,1.35f,front+.22f,dw*.21f,.23f,.04f,shut?"374747":Glazing);
            } if(id=="BP06")Box(0,1.75f,front+.19f,w+.15f,.24f,.72f,M01Copper);break;
        case "BP05":for(int j=0;j<6;j++)Box((j-1.2f)*.76f,top*.52f,front,.16f,top*.92f,.45f,M01Stone);M01Canopy(id,entry,1.70f,front+.15f,2.15f,.72f);break;
        case "BP08":foreach(int side in new[]{-1,1})for(int j=-1;j<=1;j++)Box(j*w*.33f,1.0f,side*front,.23f,1.98f,.27f,"935c48");break;
        case "BP10":Box(-w*.35f,top*.5f,front,.55f,top,.34f,wing==0?M01Sage:wing==1?M01Copper:Brass);M01Canopy(id,entry,1.72f,front+.15f,2.7f,.82f);break;
        default:M01Canopy(id,entry,1.72f,front+.15f,2.08f,.72f);break;
        }
        M01Roof(id,top+.04f,w+.27f,d+.28f,block.Roof,wing);
        M01Landmark(id,w,d,top,wing,block);return true;
    }

    private void PresetASignature(string id,CampusSurveyView v,Func<CampusPoint,double,Vector3> at)
    {
        if(v.Work>0)return;
        var l=v.Level;var ring=l.Outline;double x0=ring.Min(p=>p.X),x1=ring.Max(p=>p.X),z0=ring.Min(p=>p.Z),z1=ring.Max(p=>p.Z);
        double width=x1-x0,depth=z1-z0;float scale=at(ring[0],1).Y-at(ring[0],0).Y;
        var original=_frame;void Frame(double x,double z,float yaw=0){var p=at(new(x,z),0);_frame=original*At(p.X,p.Y,p.Z,yaw,scale);}
        int top=id switch{"BP01" or "BP02" or "BP05" or "BP07"=>1,"BP04" or "BP09"=>2,"BP10" when width>=23=>1,_=>0};
        int wing=id=="BP10"?(width>=23?0:width>=19?1:2):0;
        bool isGround=l.Storey==0;
        foreach(var edge in CampusBoundary.Edges(ring)){
            double dx=edge.B.X-edge.A.X,dz=edge.B.Z-edge.A.Z,length=Math.Sqrt(dx*dx+dz*dz);
            if(length<.2)continue;
            // Positive local Z faces away from this (counter-clockwise) plan rectangle.
            double midX=(edge.A.X+edge.B.X)/2,midZ=(edge.A.Z+edge.B.Z)/2;
            float yaw=(float)(-Math.Atan2(dz,dx)*180/Math.PI)+180;
            bool far=midZ<z0+.1 || midX<x0+.1;
            float h=(float)l.Height*(far?.86f:.50f);
            var gaps=v.Doors.Where(o=>o.To==0 || o.Kind=="skybridge")
                .SelectMany(o=>o.Kind=="skybridge" && o.Far is {} other ? new[]{(o.At,o.Width),(At:other,o.Width)} : new[]{(o.At,o.Width)})
                .Where(o=>CampusBoundary.On(edge.A,edge.B,o.At))
                .Concat((l.FittedWindows??[]).Where(w=>CampusBoundary.On(edge.A,edge.B,w.At)).Select(w=>(w.At,Width:1.2)))
                .OrderBy(o=>(o.At.X-edge.A.X)*dx+(o.At.Z-edge.A.Z)*dz);
            void Bays(double from,double to){
                double span=to-from;if(span<.40)return;
                int n=Math.Clamp((int)Math.Round(span/(id=="BP09"?2.6:3.4)),1,14);
                for(int i=0;i<n;i++){double t=(from+span*(i+.5)/n)/length;
                    Frame(edge.A.X+dx*t,edge.A.Z+dz*t,yaw);M01SurveyBay(id,0,(float)(span/n),h,far,l.Storey,wing);}
            }
            double start=0;
            foreach(var gap in gaps){double t=((gap.At.X-edge.A.X)*dx+(gap.At.Z-edge.A.Z)*dz)/length;
                double half=Math.Max(.69,gap.Width/2+.12);Bays(start,t-half);start=Math.Max(start,t+half);}
            Bays(start,length);
            if(isGround)foreach(var door in v.Doors.Where(o=>o.To==0 && CampusBoundary.On(edge.A,edge.B,o.At))){
                Frame(door.At.X,door.At.Z,yaw);M01Portal(id,(float)door.Width,(float)l.Height*.87f,wing);}
        }
        _frame=original;
        M01FloorInlays(id,v,at);
        Frame((x0+x1)/2,z0+Math.Min(1.10,depth*.07));
        if(l.Storey==top){
            float strip=(float)Math.Min(3.6,depth*.25), roofY=(float)l.Height*.91f;
            if(id=="BP08"){
                int teeth=Math.Clamp((int)(width/6),3,7);float pitch=(float)width/teeth;
                for(int i=0;i<teeth;i++){float x=(i+.5f-teeth*.5f)*pitch;
                    Custom("m01.northlight",()=>M01Prism(.49f),x,roofY+.86f,0,strip,1.72f,pitch,M01Sage,90);
                    Piece(Form.Pane,x+pitch*.49f,roofY+.87f,0,.08f,1.46f,strip*.93f,"8aa99d");}
            }else M01Roof(id,roofY,(float)width+.31f,strip,l.Roof,wing);
            if(id=="BP01")M01Dormer(0,roofY+.60f,strip*.28f,1.2f);
            if(id=="BP04")M01Tank((float)width*.25f,roofY+.19f,0,1.26f);
            if(id=="BP05")M01CoolingPlant((float)width*.27f,roofY+.83f,0,1.60f);
            if(id=="BP07")M01ClockTower(0,roofY+.13f,0,1.10f);
        }
        _frame=original;
    }
}
