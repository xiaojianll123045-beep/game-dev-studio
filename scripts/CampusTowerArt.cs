using Godot;
using System;

internal partial class CampusView
{
    // One closed polygonal annulus per course, including the courtyard return and soffit.
    private static Mesh M05RingMesh()
    {
        var st=new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
        void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 normal){
            if((b-a).Cross(c-a).Dot(normal)>0)(b,d)=(d,b);
            M05Triangle(st,a,b,c,normal); M05Triangle(st,a,c,d,normal);
        }
        for(int i=0;i<16;i++) {
            float a=i*Mathf.Tau/16,b=(i+1)*Mathf.Tau/16;
            Vector3 p=new(Mathf.Sin(a)*.5f,-.5f,Mathf.Cos(a)*.5f),q=new(Mathf.Sin(b)*.5f,-.5f,Mathf.Cos(b)*.5f);
            Vector3 r=new(p.X*.60f,-.5f,p.Z*.60f),s=new(q.X*.60f,-.5f,q.Z*.60f),up=Vector3.Up;
            var n=new Vector3(p.X+q.X,0,p.Z+q.Z).Normalized();
            Face(p,q,q+up,p+up,n); Face(r,s,s+up,r+up,-n);
            Face(p,q,s,r,-up); Face(p+up,q+up,s+up,r+up,up);
        }
        return st.Commit();
    }
    private void M05Ring(float y,float diameter,float height,string color) => Custom("m05.ring",M05RingMesh,0,y,0,diameter,height,diameter,color);

    private void CourtyardTower(int floors,bool solar,CampusBlock block)
    {
        var original=_frame;
        string wall=M05Wall(block),skin=M05Skin(block),accent=M05Accent(block),roof=M05RoofKind(block);
        float diameter=block.Region=="EA"?6.69f:7.08f, top=diameter;
        int entry=(block.Variant>>4)%3, cadence=2+(block.Variant>>6)%3;
        Bevel(0,-.18f,0,8.05f,.51f,8.05f,"869582");
        Disc(0,.12f,0,diameter+.39f,.18f,diameter+.39f,"b2b49a");
        Disc(0,.25f,0,diameter*.51f,.16f,diameter*.51f,"88996b");
        Tree(0,.29f,0,2);
        for(int k=0;k<floors;k++) {
            bool quiet=k<block.QuietFloors.Length?block.QuietFloors[k]:_snapshot.Layoffs;
            float y=k*1.87f,wh=M05WindowHeight(block),d=top=diameter;
            if(block.Structure is "terrace" or "tower" or "podium" && k>0 && k>=floors/2)d=top=diameter-.51f;
            M05Ring(y+.935f,d,1.87f,skin);
            M05Ring(y+.96f,d-.035f,wh,quiet?"344748":M05Glass(block));
            M05Ring(y+.96f,d+.035f,wh,quiet?"344748":M05Glass(block));
            M05Ring(y+1.79f,d+(k%cadence==0?.40f:.17f),k%cadence==0?.18f:.11f,k%cadence==0?Cream:"a6b3a6");
            if(_snapshot.Night && !quiet){
                for(int i=0;i<16;i++){
                    if((i+k+entry)%4==0)continue;
                    float angle=(i+.5f)*Mathf.Tau/16;
                    _frame=original*At(Mathf.Sin(angle)*d*.493f,0,Mathf.Cos(angle)*d*.493f,(i+.5f)*22.5f);
                    Piece(Form.Pane,0,y+.95f,.017f,d*.163f,wh*.78f,.045f,(i+k)%3==0?"bea982":"d6bd97");
                }
                _frame=original;
            }
            // Vertical external fins group several storeys at macro distance.
            int height=_lod==0?Math.Min(cadence,floors-k):1;
            if(_lod==0 && k%cadence!=0)continue;
            for(int i=0;i<16;i+=_lod==0?2:1){
                float angle=i*Mathf.Tau/16;
                _frame=original*At(Mathf.Sin(angle)*d/2,0,Mathf.Cos(angle)*d/2,i*22.5f);
                bool strong=(i+entry)%4==0;
                Box(0,y+height*.935f,0,strong?.22f:wall=="curtain"?.074f:.19f,height*1.87f,strong?.40f:.17f,strong?accent:skin);
                if(k%cadence==0 && (i+entry)%4<2 && block.Region=="EA") {
                    Bevel(0,y+1.76f,.12f,1.22f,.14f,.64f,Cream);
                    Box(0,y+1.94f,.38f,1.13f,.25f,.08f,"829d90");
                }
                if(_lod==2 && strong)Box(0,y+.93f,-d*.20f,.15f,1.86f,.19f,skin);
            }
            _frame=original;
        }
        float h=floors*1.87f;
        M05Ring(h+.11f,top+.25f,.26f,roof=="green_roof"?"83986c":"b5b6a0");
        for(int i=0;i<16;i++) {
            if(block.Region!="EA" && i%4==entry%4 && roof is "flat" or "pv" or "green_roof"){
                _frame=original;
                M05RingPavilion(block,h,top,i);
                continue;
            }
            float angle=(i+.5f)*Mathf.Tau/16;
            _frame=original*At(Mathf.Sin(angle)*top*.397f,0,Mathf.Cos(angle)*top*.397f,(i+.5f)*22.5f);
            // A folded roof canopy rises in two unequal arcs around the open courtyard.
            float lift=.30f+.86f*(.5f+.5f*Mathf.Cos(angle*2+entry)) + .34f*Mathf.Sin(angle+.72f);
            if(roof=="pv" || roof=="skylight") {
                Box(0,h+lift/2+.25f,-.37f,.14f,lift+.12f,.17f,accent);
                Piece(Form.Block,0,h+lift+.27f,0,1.24f,.15f,1.58f,Cream,0,-8);
                _frame=_frame*At(0,lift+.20f,0);
            }
            if(roof=="pv" || roof=="skylight" || roof=="pitched") {
                if(roof=="pitched" || roof=="skylight")Piece(Form.Wedge,0,h+.46f,0,1.19f,.47f,1.32f,roof=="pitched"?"a26b52":"86aaa8");
                else {
                    Piece(Form.Block,0,h+.19f,0,1.10f,.10f,1.39f,"355b6b",0,-8);
                    if(_lod==2)Piece(Form.Block,0,h+.26f,0,.035f,.03f,1.38f,"9fb4ad",0,-8);
                }
            }else if((i+entry)%4==0){
                if(roof=="green_roof")Bevel(0,h+.31f,0,1.07f,.25f,1.04f,"72885e");
                else Bevel(0,h+.43f,0,1.02f,.46f,.81f,accent);
            }
        }
        // Paired diagonal ribs define four large bays, including at the macro detail level.
        for(int k=0;k<floors;k+=3){
            int count=Math.Min(3,floors-k); float low=k*1.87f, high=(k+count)*1.87f;
            float radius=(block.Structure is "terrace" or "tower" or "podium" && k>=floors/2?top:diameter)*.5f+.14f;
            _frame=original;
            for(int i=0;i<4;i++){
                float a=(i*4+entry+.5f)*Mathf.Tau/16;
                Vector3 V(float ang,float y)=>new(Mathf.Sin(ang)*radius,y,Mathf.Cos(ang)*radius);
                var foot=V(a,low+.16f);
                for(int s=-1;s<=1;s+=2){
                    Beam(foot,V(a+s*.31f,high-.13f),.17f,.21f,"b9aa87");
                }
            }
        }
        float doorAngle=entry*22.5f;
        _frame=original*At(Mathf.Sin(Mathf.DegToRad(doorAngle))*diameter/2,0,Mathf.Cos(Mathf.DegToRad(doorAngle))*diameter/2,doorAngle);
        Box(0,.83f,.09f,1.52f,1.62f,.19f,Iron);
        for(int s=-1;s<=1;s+=2)Box(s*.32f,.84f,.20f,.56f,1.41f,.09f,M05Glass(block));
        Bevel(0,1.74f,.20f,1.96f,.18f,.82f,accent);
        _frame=original;
    }
}
