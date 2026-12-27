using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

internal partial class CampusView
{
    // The outline is a cutaway. Keep the tall envelope on the two distant sides,
    // step the nearer sill down, and leave each plan opening at its actual station.
    private void M03Envelope(string id, CampusSurveyView v, CampusPoint origin, float width, float depth, bool top)
    {
        var perimeter=_frame;
        float height=(float)Math.Min(v.Level.Height,4.4);
        if(id=="BP23") {
            M03CircularGallery(v,origin,width/2,height,top);
            return;
        }
        foreach(var edge in CampusBoundary.Edges(v.Level.Outline)) {
            var a=new Vector2((float)(edge.A.X-origin.X),(float)(edge.A.Z-origin.Z));
            var b=new Vector2((float)(edge.B.X-origin.X),(float)(edge.B.Z-origin.Z));
            Vector2 axis=(b-a).Normalized(), normal=new(-axis.Y,axis.X);
            // Local +Z always points out of the room.
            if(normal.Dot((a+b)/2)<0){(a,b)=(b,a);axis=-axis;normal=-normal;}
            float length=a.DistanceTo(b), angle=-Mathf.RadToDeg(Mathf.Atan2(axis.Y,axis.X));
            bool distant=normal.X<-.5f || normal.Y<-.5f;
            var gaps=new List<(float Start,float End)>();
            void Gap(CampusPoint point,float half){
                if(!CampusBoundary.On(edge.A,edge.B,point))return;
                var p=new Vector2((float)(point.X-origin.X),(float)(point.Z-origin.Z));
                float u=(p-a).Dot(axis);gaps.Add((u-half,u+half));
            }
            foreach(var door in v.Doors){
                if(door.To==0)Gap(door.At,Math.Max(1.4f,(float)door.Width*.5f+.4f));
                if(door.Kind=="skybridge"){Gap(door.At,(float)door.Width/2+.2f);if(door.Far is {} far)Gap(far,(float)door.Width/2+.2f);}
            }
            foreach(var window in v.Level.FittedWindows??[])Gap(window.At,.72f);
            void Strip(float start,float end){
                float span=end-start;if(span<.5f)return;
                Vector2 center=a+axis*((start+end)/2);
                _frame=perimeter*At(center.X,0,center.Y,angle);
                M03WallRun(id,span,height,distant,top,v.Level.Storey);
            }
            float cursor=0;
            foreach(var cut in gaps.OrderBy(g=>g.Start)){Strip(cursor,Math.Min(cut.Start,length));cursor=Math.Max(cursor,cut.End);}
            Strip(cursor,length);
        }
        _frame=perimeter;
        if(v.Level.Storey==0)foreach(var door in v.Doors.Where(o=>o.To==0 && CampusConstructionProjection.In(o.Kind,CampusConstructionProjection.Doors))) {
            float x=(float)(door.At.X-origin.X), z=(float)(door.At.Z-origin.Z);
            if(Math.Abs(x)<width*.48f)continue;
            _frame=perimeter*At(x,0,z,x>0?90:-90);
            M03Threshold(id,height);
        }
        _frame=perimeter;
    }

    private void M03WallRun(string id,float span,float h,bool rear,bool top,int storey)
    {
        float height=rear?h*.94f:h*.49f;
        string masonry=M03Accent(id);
        int count=Math.Max(1,(int)Math.Round(span/(id=="BP27"?5:4)));
        float bay=span/count;
        for(int i=0;i<count;i++) {
            float x=-span/2+(i+.5f)*bay;
            switch(id) {
                case "BP21": // Corrugated lower panels with galvanized ribs and a clerestory.
                    Box(x,height*.35f,.12f,bay-.08f,height*.70f,.27f,i%3==1?"70827a":"89978b");
                    for(int j=-1;j<=1;j++)Box(x+j*bay*.29f,height*.35f,.29f,.08f,height*.63f,.14f,"a9ab96");
                    Box(x-bay*.47f,height*.5f,.02f,.25f,height,.46f,masonry);
                    Piece(Form.Pane,x,height*.84f,0,bay-.3f,height*.22f,.11f,"87a99e");break;
                case "BP22": // Stretcher bond beneath pale sandstone imposts.
                    Box(x,height*.44f,.05f,bay,height*.88f,.36f,"ab6752");
                    Piece(Form.Pane,x,height*.59f,.26f,bay*.66f,height*.52f,.09f,"567c78");
                    Box(x,height*.27f,.29f,bay*.78f,.15f,.34f,"dfbd92");
                    for(int j=0;j<3;j++){float px=x+(j-1)*bay*.32f;Box(px,.25f,.25f,bay*.29f,.31f,.14f,j%2==0?"c38867":"99614e");}
                    Box(x,height*.90f,.23f,bay,.18f,.43f,"d2aa84");break;
                case "BP24": // Travertine plinth, acoustic fins, and staggered balcony planting.
                    Box(x,height*.23f,.08f,bay-.06f,height*.46f,.46f,i%2==0?"b39b83":"d0b69a");
                    for(int j=-1;j<=1;j++)Piece(Form.Block,x+j*bay*.28f,height*.70f,.04f,.23f,height*.57f,.62f,"95715c",22);
                    if(!rear && storey>0)M03Trough(x,.57f,.55f,bay*.81f,.7f,i);break;
                case "BP25": // Data hall perimeter. Recessed intake stacks above a precast kicker.
                    Box(x,height*.52f,.05f,bay-.10f,height,.40f,"a8aca1");
                    Box(x,height*.59f,.29f,bay*.80f,height*.61f,.10f,"374f55");
                    for(int j=0;j<4;j++)Box(x,height*(.38f+j*.135f),.36f,bay*.75f,.11f,.21f,"809698");
                    Box(x-bay*.46f,height*.54f,.24f,.23f,height*1.06f,.50f,"61787b");break;
                case "BP26": // Timber shutters, alternating open glass and slatted leaves.
                    Piece(Form.Pane,x,height*.48f,.04f,bay-.16f,height*.89f,.13f,"83a39a");
                    for(int j=0;j<4;j++)Box(x-bay*.44f+j*bay*.13f,height*.53f,.22f,bay*.085f,height,.25f,j%2==0?"ae8352":"936e47");
                    Box(x,height*.12f,.20f,bay,.22f,.39f,"946e48");break;
                case "BP27": // Thick brick piers and recessed fanlights under the train-shed arches.
                    Box(x-bay*.44f,height*.5f,.02f,bay*.17f,height,.55f,"995740");
                    Piece(Form.Pane,x,height*.5f,-.02f,bay*.84f,height*.92f,.13f,"6f8c82");
                    M03Arch(x,height*.57f,.21f,bay*.90f,height*.44f,.38f,"d2a277");
                    Box(x,height*.57f,.25f,bay*.77f,.15f,.23f,"6a5a49");break;
                case "BP28": // Exposed paired glulam posts and external floor-edge beams.
                    Piece(Form.Pane,x,height*.51f,-.05f,bay-.35f,height*.87f,.12f,"839f91");
                    for(int j=-1;j<=1;j+=2)Box(x-bay*.41f+j*.17f,height*.52f,.16f,.20f,height,.42f,"a26b42");
                    Beam(new(x-bay*.34f,height*.95f,.19f),new(x+bay*.39f,.25f,.19f),.19f,.28f,"b98251");
                    Box(x,height*.13f,.22f,bay,.32f,.48f,"936942");break;
                case "BP29": // Deep blue shadow boxes alternating with full-height glazing.
                    Piece(Form.Pane,x,height*.51f,.05f,bay-.12f,height,.18f,i%3==0?"466877":"688e98");
                    Box(x-bay*.47f,height*.53f,.24f,.17f,height*1.05f,.47f,"c9975c");
                    Box(x,height*.72f,.15f,bay,.12f,.24f,"354e59");
                    if(i%3==1)Box(x,height*.27f,.19f,bay*.83f,height*.38f,.11f,"435863");break;
                case "BP30": // Insulated sandwich panels with punched horizontal strip windows.
                    Box(x,height*.5f,0,bay-.06f,height,.37f,i%2==0?"aaa99b":"b8b8a8");
                    Piece(Form.Pane,x,height*.63f,.22f,bay*.79f,height*.32f,.07f,"54767a");
                    Box(x-bay*.43f,height*.52f,.23f,.25f,height,.42f,"788783");
                    Box(x,height*.40f,.25f,bay*.85f,.15f,.29f,"889a92");break;
            }
        }
        string edge=id switch {"BP21"=>"87503c","BP26" or "BP28"=>"ba905d","BP29"=>"577681","BP30"=>"929989",_=>masonry};
        Box(0,height+.04f,.10f,span,.18f,rear?.72f:.53f,edge);
        if(top && rear)M03RoofEdge(id,span,height);
    }

    private void M03Trough(float x,float y,float z,float width,float depth,int variant)
    {
        Bevel(x,y,z,width,.46f,depth,"a49b80");
        Bevel(x,y+.31f,z,width*.93f,.29f,depth*.86f,variant%2==0?"758658":"899463");
        for(int i=-1;i<=1;i++)Piece(Form.Crown,x+i*width*.27f,y+.48f,z,width*.30f,.45f,depth*.72f,i==0?"98a36c":"687d58",i*24);
    }
    private void M03RoofEdge(string id,float span,float h)
    {
        int count=Math.Max(1,(int)Math.Round(span/4));float bay=span/count;
        for(int i=0;i<count;i++) {
            float x=(i+.5f)*bay-span/2;
            switch(id){
                case "BP21":Piece(Form.Wedge,x,h+.54f,.26f,2.24f,.98f,bay,"995d47",90);break;
                case "BP22":Piece(Form.Block,x,h+.23f,.24f,bay,.25f,1.35f,"ad7059",0,12);break;
                case "BP24":Piece(Form.Wedge,x,h+.41f,.17f,bay-.19f,.80f,1.58f,"91a4a0");break;
                case "BP25":Bevel(x,h+.43f,.04f,bay*.86f,.79f,1.38f,"586f74");RoofFan(x,h+.85f,.04f,1.12f);break;
                case "BP26":Piece(Form.Block,x,h+.23f,.46f,bay,.19f,2.36f,"808c70",0,15);break;
                case "BP27":Piece(Form.Wedge,x,h+.59f,.15f,bay,1.18f,2.31f,"8b5142");break;
                case "BP28":M03Trough(x,h+.15f,.10f,bay,1.27f,i);break;
                case "BP29":if(i%2==0)Piece(Form.Block,x,h+.68f,.09f,bay*.88f,1.22f,.38f,"628693",0,-13);break;
                case "BP30":if(i%2==0){Bevel(x,h+.28f,.18f,bay*.81f,.52f,1.58f,"697c7b");RoofFan(x,h+.57f,.18f,1.27f);}break;
            }
        }
    }

    private void M03Threshold(string id,float h)
    {
        // Local Z is the exterior. Flat paving and side-mounted detail leave the
        // centre of the accessible route at the same grade as the editable floor.
        float w=id is "BP21" or "BP27" or "BP30"?5.8f:4.6f;
        Box(0,-.13f,1.10f,w,.23f,2.3f,"979987");
        switch(id){
            case "BP21":
                M03Crane(0,0,1.65f,w-1,h-.2f);
                for(int j=-1;j<=1;j+=2)Box(j*w*.35f,.015f,1.1f,.16f,.03f,2.1f,"d7ad65");break;
            case "BP22":
                M03Arch(0,h*.52f,1.48f,w-.32f,h*.42f,.55f,"c99e74");
                for(int j=-1;j<=1;j+=2)Box(j*w*.44f,h*.26f,1.48f,.47f,h*.52f,.55f,"a0654c");break;
            case "BP24":
                Piece(Form.Block,0,h*.81f,1.07f,w,.19f,2.17f,"859c98",0,-8);
                M03Trough(-w*.43f,.21f,1.04f,.74f,1.74f,1);break;
            case "BP25":
                for(int j=-1;j<=1;j+=2){Box(j*1.73f,h*.37f,1.26f,.65f,h*.74f,1.73f,"546e72");Box(j*1.73f,h*.69f,1.26f,.72f,.18f,1.82f,"c4ad7f");}
                Box(0,h*.77f,1.26f,4.19f,.29f,1.76f,"698085");break;
            case "BP26":
                for(int j=0;j<6;j++)Box((j-2.5f)*.68f,h*.68f,1.07f,.27f,.27f,2.28f,"a37a4f");
                Box(0,h*.63f,2.08f,4.37f,.20f,.21f,"826144");break;
            case "BP27":
                Piece(Form.Wedge,0,h*.73f,1.10f,w,.66f,2.35f,"844f40");
                for(int j=-1;j<=1;j+=2){Box(j*2.43f,h*.34f,1.84f,.23f,h*.66f,.23f,"595e52");Beam(new(j*2.43f,h*.41f,1.84f),new(j*1.85f,h*.62f,1.84f),.15f,.14f,"595e52");}break;
            case "BP28":
                for(int j=-1;j<=1;j+=2){Beam(new(j*1.82f,0,1.26f),new(j*1.20f,h*.78f,1.26f),.39f,.39f,"a7774e");Beam(new(j*1.82f,0,1.26f),new(j*2.11f,h*.78f,1.26f),.29f,.39f,"b58657");}
                Box(0,h*.8f,1.16f,w,.28f,2.45f,"839263");break;
            case "BP29":
                Piece(Form.Block,0,h*.78f,1.2f,w,.22f,2.58f,"c6a371",0,-8);
                for(int j=-1;j<=1;j+=2)Piece(Form.Pane,j*1.82f,h*.34f,.8f,.16f,h*.68f,1.29f,"74939c");break;
            case "BP30":
                for(int j=-1;j<=1;j+=2)for(int k=0;k<2;k++){float x=j*2.2f,z=.65f+k*1.18f;Disc(x,.52f,z,.27f,1.04f,.27f,"c18a4a");Disc(x,.69f,z,.29f,.23f,.29f,Iron);}
                Box(0,h*.75f,1.10f,w,.28f,2.4f,"738384");break;
        }
    }

    private void M03Crane(float x,float y,float z,float width,float h)
    {
        for(int j=-1;j<=1;j+=2){
            float px=x+j*width*.50f;Box(px,y+h*.50f,z,.19f,h,.27f,"ad8246");Box(px,y+.10f,z,.44f,.20f,.77f,Iron);
            Beam(new(px,y+h*.66f,z),new(px-j*.56f,y+h,z),.14f,.15f,"c79853");
        }
        Box(x,y+h,z,width+.51f,.27f,.32f,"c09752");Box(x-width*.26f,y+h-.22f,z,.50f,.28f,.38f,Iron);
        Box(x-width*.26f,y+h-.56f,z,.075f,.55f,.075f,"525950");Bevel(x-width*.26f,y+h-.87f,z,.25f,.18f,.20f,"917b52");
    }

    private void M03CircularGallery(CampusSurveyView v,CampusPoint origin,float radius,float h,bool top)
    {
        var saved=_frame; const int sectors=64;
        float inner=v.Level.Voids.Length==0?radius*.61f:(float)v.Level.Voids[0].Max(p=>p.X-origin.X);
        for(int j=0;j<sectors;j++){
            float a=(j+.5f)*Mathf.Tau/sectors,cs=Mathf.Cos(a),sn=Mathf.Sin(a);
            bool rear=cs*.5f+sn*.86f<0;
            float height=rear?h:h*.54f;
            bool door=v.Doors.Any(o=>o.To==0 && Math.Abs(o.At.X-origin.X-cs*radius)<3 && Math.Abs(o.At.Z-origin.Z-sn*radius)<3);
            if(door){_frame=saved*At(cs*radius,0,sn*radius,90-Mathf.RadToDeg(a));Box(0,h+.15f,0,5.45f,.43f,4.13f,"d0c3a3");}
            for(int loop=0;loop<2;loop++){
                float r=loop==0?radius:inner,bay=2*r*Mathf.Tan(Mathf.Pi/sectors);
                _frame=saved*At(cs*r,0,sn*r,90-Mathf.RadToDeg(a));
                if(loop==0 && !door){Piece(Form.Pane,0,height*.53f,0,bay+.025f,height*.94f,.28f,"669398");Box(-bay*.47f,height*.52f,0,.37f,height,.48f,"536d72");}
                float y=loop==0?height:1.55f;
                Box(0,y,0,bay+.08f,loop==0?.41f:.26f,(top?1.85f:1.1f),"ddd1ae");
                if(loop==1 && j%4==0)Box(0,.73f,0,.30f,1.46f,.31f,"677f75");
            }
        }
        _frame=saved;
        // Shade canopies cantilever over the void. Their radial bays expose the
        // annular plan even on upper storeys where the ground courtyard is hidden.
        for(int i=0;i<16;i++) {
            float angle=i*Mathf.Tau/16, cs=Mathf.Cos(angle),sn=Mathf.Sin(angle);
            _frame=saved*At(cs*inner,0,sn*inner,90-Mathf.RadToDeg(angle));
            Box(0,h*.76f,-.86f,inner*.33f,.30f,2.47f,"b1c1b3");
            for(int side=-1;side<=1;side+=2)Beam(new(side*inner*.13f,1.04f,0),new(side*inner*.13f,h*.74f,-1.92f),.17f,.20f,"728b84");
        }
        _frame=saved;
        if(top){
            for(int i=0;i<8;i++){
                float yaw=i*45;float diameter=radius*2;
                Custom("m03.ring-sunshade",()=>M03Arc(8,Mathf.Pi*.24f,.469f),0,h+.20f,0,diameter,.43f,diameter,i%2==0?"829e98":"d6ccb0",yaw);
            }
        }
        {
            // A storey cutaway sees the same ground garden through the atrium.
            _frame=saved*At(0,-v.Level.Storey*(float)v.Level.Height,0);
            // The grass and island planting live inside the actual courtyard void.
            Disc(0,-.17f,0,inner*1.94f,.24f,inner*1.94f,"889b68");Disc(0,-.025f,0,inner*1.42f,.10f,inner*1.42f,"bdad87");
            Disc(0,.07f,0,inner*1.21f,.12f,inner*1.21f,"719b93");
            for(int j=0;j<8;j++){float a=(j+.5f)*Mathf.Tau/8;M03Grove(Mathf.Cos(a)*inner*.84f,Mathf.Sin(a)*inner*.84f,2.15f,j);}
            _frame=saved;
        }
    }
    private void M03Grove(float x,float z,float size,int variant,float y=0)
    {
        Disc(x,y+.68f*size,z,.18f*size,1.36f*size,.18f*size,"795e45");
        Piece(Form.Crown,x,y+1.56f*size,z,1.48f*size,1.53f*size,1.35f*size,variant%2==0?"72845b":"637c58",variant*32);
        Piece(Form.Crown,x-.32f*size,y+1.37f*size,z+.18f*size,.94f*size,1.12f*size,1.04f*size,"92a26e",variant*47);
    }
}
